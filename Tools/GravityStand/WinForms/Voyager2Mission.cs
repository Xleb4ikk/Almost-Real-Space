using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Galilego.Core;
using Galilego.Stand;

namespace GravityStand.Win
{
    /// <summary>
    /// Voyager 2 mission data for the Gravity Stand: dated events from the
    /// mission reference document and the real JPL Horizons flight path
    /// (heliocentric ecliptic J2000, km and km/s).
    /// </summary>
    internal sealed class Voyager2Mission
    {
        public const double AuKm = 149597870.7d;

        [Serializable]
#pragma warning disable CS0649 // fields are populated by System.Text.Json
        public sealed class EventRecord
        {
            public string id;
            public string utc;
            public string utcEnd;
            public string utcDisplay;
            public string dateShort;
            public string title;
            public string category;
            public string categoryLabel;
            public string flybyBody;
            [JsonPropertyName("params")]
            public string parameters;
            public string description;
            public string[] reliability;
            public bool approximate;
            public bool map;
            public string mapLabel;
#pragma warning restore CS0649

            [JsonIgnore] public int Index;
            [JsonIgnore] public double UtcJd;
            [JsonIgnore] public double Seconds;
            [JsonIgnore] public double EndSeconds;
            [JsonIgnore] public string ReliabilityText;

            public bool HasReliability(string tag)
            {
                if (reliability == null) return false;
                for (int i = 0; i < reliability.Length; i++)
                {
                    if (string.Equals(reliability[i], tag, StringComparison.OrdinalIgnoreCase)) return true;
                }

                return false;
            }
        }

        [Serializable]
#pragma warning disable CS0649 // fields are populated by System.Text.Json
        public sealed class MissionFile
        {
            public int schema;
            public string title;
            public string source;
            public string trajectoryFile;
            public string[] facts;
            public string[] notFound;
            public EventRecord[] events;
        }

        public sealed class ParkingOrbitMeta
        {
            public int schema;
            public string format;
            public string frame;
            public string units;
            public string body;
            public double altitudeNmi;
            public double altitudeKm;
            public double refRadiusKm;
            public double semiMajorAxisKm;
            public double eccentricity;
            public double inclinationDeg;
            public double raanDeg;
            public double obliquityJ2000Arcsec;
            public double periodSeconds;
            public double periodMinutes;
            public double meanMotionRadS;
            public double speedKmS;
            public double uInsertionDeg;
            public double uManeuverDeg;
            public double arcDegrees;
            public double coastSeconds;
            public int sampleCount;
            public double stepSeconds;
            public string epochInsertionUtc;
            public string epochManeuverUtc;
            public string epochMeco2Utc;
            public double insertionTdbJd;
            public double maneuverTdbJd;
            public string model;
            public string phaseAnchor;
            public string[] sources;

            [JsonIgnore] public double InsertionSeconds;
            [JsonIgnore] public double ManeuverSeconds;
        }
#pragma warning restore CS0649

        private readonly double[] timesSeconds;
        private readonly double[] pxKm;
        private readonly double[] pyKm;
        private readonly double[] pzKm;
        private readonly double[] vxKmS;
        private readonly double[] vyKmS;
        private readonly double[] vzKmS;

        private double[] parkingTimesSeconds;
        private double[] parkingPxKm;
        private double[] parkingPyKm;
        private double[] parkingPzKm;
        private double[] parkingVxKmS;
        private double[] parkingVyKmS;
        private double[] parkingVzKmS;
        private GravityStandClock clockRef;

        public MissionFile File { get; private set; }
        public EventRecord[] Events { get; private set; }
        public ParkingOrbitMeta ParkingOrbit { get; private set; }
        public int SampleCount => timesSeconds != null ? timesSeconds.Length : 0;
        public double StartSeconds => SampleCount > 0 ? timesSeconds[0] : 0d;
        public double EndSeconds => SampleCount > 0 ? timesSeconds[timesSeconds.Length - 1] : 0d;
        public string TrajectoryPath { get; private set; }
        public bool HasParkingOrbit => ParkingOrbit != null && parkingTimesSeconds != null && parkingTimesSeconds.Length >= 2;
        public int ParkingSampleCount => parkingTimesSeconds != null ? parkingTimesSeconds.Length : 0;

        private Voyager2Mission(MissionFile file, EventRecord[] events, double[] times, double[] px, double[] py, double[] pz,
            double[] vx, double[] vy, double[] vz)
        {
            File = file;
            Events = events;
            timesSeconds = times;
            pxKm = px;
            pyKm = py;
            pzKm = pz;
            vxKmS = vx;
            vyKmS = vy;
            vzKmS = vz;
        }

        public static Voyager2Mission Load(string missionJsonPath, string trajectoryPath, GravityStandClock clock,
            string parkingOrbitPath = null, string parkingOrbitMetaPath = null)
        {
            if (clock == null) throw new ArgumentNullException(nameof(clock));
            if (!System.IO.File.Exists(missionJsonPath))
                throw new FileNotFoundException("Не найден файл событий миссии «Вояджер-2»", missionJsonPath);
            if (!System.IO.File.Exists(trajectoryPath))
                throw new FileNotFoundException("Не найдена трасса «Вояджер-2»", trajectoryPath);

            var options = new JsonSerializerOptions
            {
                IncludeFields = true,
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            };
            MissionFile file = JsonSerializer.Deserialize<MissionFile>(System.IO.File.ReadAllText(missionJsonPath, Encoding.UTF8), options);
            if (file == null || file.events == null || file.events.Length == 0)
                throw new InvalidOperationException("Файл событий миссии «Вояджер-2» пуст.");

            var events = new List<EventRecord>(file.events.Length);
            foreach (EventRecord ev in file.events)
            {
                if (ev == null || string.IsNullOrEmpty(ev.id) || string.IsNullOrEmpty(ev.utc))
                    throw new InvalidOperationException("Событие «Вояджер-2» без id или utc.");
                if (!GravityStandTime.TryParseUtc(ev.utc, out double utcJd))
                    throw new InvalidOperationException("Событие «" + ev.id + "»: не разобрана дата UTC «" + ev.utc + "».");
                ev.UtcJd = utcJd;
                ev.Seconds = clock.UtcJdToSeconds(utcJd);
                ev.EndSeconds = ev.Seconds;
                if (!string.IsNullOrEmpty(ev.utcEnd))
                {
                    if (!GravityStandTime.TryParseUtc(ev.utcEnd, out double endJd))
                        throw new InvalidOperationException("Событие «" + ev.id + "»: не разобрана конечная дата UTC «" + ev.utcEnd + "».");
                    ev.EndSeconds = Math.Max(ev.Seconds, clock.UtcJdToSeconds(endJd));
                }

                if (string.IsNullOrEmpty(ev.categoryLabel))
                    ev.categoryLabel = CategoryLabel(ev.category);
                if (string.IsNullOrEmpty(ev.dateShort))
                    ev.dateShort = ev.utcDisplay ?? ev.utc;
                if (string.IsNullOrEmpty(ev.mapLabel))
                    ev.mapLabel = ev.title;
                ev.ReliabilityText = FormatReliability(ev.reliability);
                events.Add(ev);
            }

            // Keep the list chronological; "около" dates were given representative mid-day UTC values.
            events.Sort((a, b) =>
            {
                int c = a.Seconds.CompareTo(b.Seconds);
                return c != 0 ? c : string.CompareOrdinal(a.id, b.id);
            });
            for (int i = 0; i < events.Count; i++) events[i].Index = i;

            ReadTrajectory(trajectoryPath, clock, out double[] times, out double[] px, out double[] py, out double[] pz,
                out double[] vx, out double[] vy, out double[] vz);

            var mission = new Voyager2Mission(file, events.ToArray(), times, px, py, pz, vx, vy, vz)
            {
                TrajectoryPath = trajectoryPath,
                clockRef = clock
            };
            if (!string.IsNullOrEmpty(parkingOrbitPath) && !string.IsNullOrEmpty(parkingOrbitMetaPath)
                && System.IO.File.Exists(parkingOrbitPath) && System.IO.File.Exists(parkingOrbitMetaPath))
            {
                mission.LoadParkingOrbit(parkingOrbitPath, parkingOrbitMetaPath, clock, options);
            }

            return mission;
        }

        private void LoadParkingOrbit(string binPath, string metaPath, GravityStandClock clock, JsonSerializerOptions options)
        {
            ParkingOrbitMeta meta = JsonSerializer.Deserialize<ParkingOrbitMeta>(
                System.IO.File.ReadAllText(metaPath, Encoding.UTF8), options);
            if (meta == null || !(meta.semiMajorAxisKm > 0d) || !(meta.inclinationDeg >= 0d))
                throw new InvalidOperationException("Файл метаданных парковочной орбиты «Вояджер-2» пуст или некорректен.");
            meta.InsertionSeconds = (meta.insertionTdbJd - clock.EpochTdbJd) * GravityStandTime.SecondsPerDay;
            meta.ManeuverSeconds = (meta.maneuverTdbJd - clock.EpochTdbJd) * GravityStandTime.SecondsPerDay;
            ReadTrajectoryFile(binPath, "GSVGPK01", "Файл парковочной орбиты «Вояджер-2»", clock,
                out double[] ptimes, out double[] ppx, out double[] ppy, out double[] ppz,
                out double[] pvx, out double[] pvy, out double[] pvz);
            ParkingOrbit = meta;
            parkingTimesSeconds = ptimes;
            parkingPxKm = ppx;
            parkingPyKm = ppy;
            parkingPzKm = ppz;
            parkingVxKmS = pvx;
            parkingVyKmS = pvy;
            parkingVzKmS = pvz;
            if (Math.Abs(parkingTimesSeconds[0] - meta.InsertionSeconds) > 1d
                || Math.Abs(parkingTimesSeconds[parkingTimesSeconds.Length - 1] - meta.ManeuverSeconds) > 1d)
                throw new InvalidOperationException("Парковочная орбита «Вояджер-2»: время точек не совпадает с метаданными.");
        }

        private static string CategoryLabel(string category)
        {
            switch (category)
            {
                case "launch": return "Старт";
                case "orbit": return "Орбита";
                case "flyby": return "Пролёт";
                case "maneuver": return "Коррекция";
                case "stage": return "Этап";
                default: return category ?? "";
            }
        }

        private static string FormatReliability(string[] tags)
        {
            if (tags == null || tags.Length == 0) return "—";
            var sb = new StringBuilder();
            for (int i = 0; i < tags.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append('[').Append(tags[i]).Append(']');
            }

            return sb.ToString();
        }

        private static void ReadTrajectory(string path, GravityStandClock clock,
            out double[] times, out double[] px, out double[] py, out double[] pz,
            out double[] vx, out double[] vy, out double[] vz)
        {
            ReadTrajectoryFile(path, "GSVGR201", "Файл трассы «Вояджер-2»", clock,
                out times, out px, out py, out pz, out vx, out vy, out vz);
        }

        private static void ReadTrajectoryFile(string path, string expectedMagic, string what, GravityStandClock clock,
            out double[] times, out double[] px, out double[] py, out double[] pz,
            out double[] vx, out double[] vy, out double[] vz)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var br = new BinaryReader(fs, Encoding.ASCII))
            {
                if (fs.Length < 16) throw new InvalidOperationException(what + ": файл слишком короткий.");
                string magic = Encoding.ASCII.GetString(br.ReadBytes(8));
                if (magic != expectedMagic)
                    throw new InvalidOperationException(what + ": неверный формат («" + magic + "»).");
                int version = br.ReadInt32();
                if (version != 1)
                    throw new InvalidOperationException(what + ": неподдерживаемая версия " + version + ".");
                int count = br.ReadInt32();
                if (count < 2 || count > 200000)
                    throw new InvalidOperationException(what + ": некорректное число точек " + count + ".");
                long expectedBytes = 16L + (long)count * 56L;
                if (fs.Length < expectedBytes)
                    throw new InvalidOperationException(what + ": файл обрезан (" + fs.Length + " из " + expectedBytes + " байт).");

                times = new double[count];
                px = new double[count];
                py = new double[count];
                pz = new double[count];
                vx = new double[count];
                vy = new double[count];
                vz = new double[count];
                double epochTdbJd = clock.EpochTdbJd;
                for (int i = 0; i < count; i++)
                {
                    double tdbJd = br.ReadDouble();
                    double x = br.ReadDouble();
                    double y = br.ReadDouble();
                    double z = br.ReadDouble();
                    double vX = br.ReadDouble();
                    double vY = br.ReadDouble();
                    double vZ = br.ReadDouble();
                    if (!double.IsFinite(tdbJd) || !double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z)
                        || !double.IsFinite(vX) || !double.IsFinite(vY) || !double.IsFinite(vZ))
                        throw new InvalidOperationException(what + ": нечисловые данные в точке " + i + ".");
                    double sec = (tdbJd - epochTdbJd) * GravityStandTime.SecondsPerDay;
                    if (i > 0 && !(sec > times[i - 1]))
                        throw new InvalidOperationException(what + ": время не возрастает в точке " + i + ".");
                    times[i] = sec;
                    px[i] = x;
                    py[i] = y;
                    pz[i] = z;
                    vx[i] = vX;
                    vy[i] = vY;
                    vz[i] = vZ;
                }
            }
        }

        public double SampleTime(int index) => timesSeconds[index];
        public double SampleXAu(int index) => pxKm[index] / AuKm;
        public double SampleYAu(int index) => pyKm[index] / AuKm;
        public double SampleZAu(int index) => pzKm[index] / AuKm;

        /// <summary>Index i of the interval [times[i], times[i+1]] containing seconds; -1 outside.</summary>
        public int FindSampleIndex(double seconds)
        {
            int n = timesSeconds.Length;
            if (double.IsNaN(seconds) || seconds < timesSeconds[0] || seconds > timesSeconds[n - 1]) return -1;
            int a = 0, b = n - 1;
            while (b - a > 1)
            {
                int mid = (a + b) >> 1;
                if (timesSeconds[mid] <= seconds) a = mid;
                else b = mid;
            }

            return a;
        }

        /// <summary>
        /// Heliocentric state (relative to Sun centre, ecliptic J2000) at TDB seconds
        /// from the stand epoch, using cubic Hermite interpolation of position and
        /// velocity. Returns false outside the fetched Horizons span.
        /// </summary>
        public bool TryEvaluate(double seconds, out Vector3d positionKm, out Vector3d velocityKmS)
        {
            positionKm = Vector3d.Zero;
            velocityKmS = Vector3d.Zero;
            int i = FindSampleIndex(seconds);
            if (i < 0) return false;
            int j = i + 1;
            double dt = timesSeconds[j] - timesSeconds[i];
            if (!(dt > 0d)) return false;
            double u = (seconds - timesSeconds[i]) / dt;
            double u2 = u * u;
            double u3 = u2 * u;
            double h00 = 2d * u3 - 3d * u2 + 1d;
            double h10 = u3 - 2d * u2 + u;
            double h01 = -2d * u3 + 3d * u2;
            double h11 = u3 - u2;
            positionKm = new Vector3d(
                h00 * pxKm[i] + h10 * dt * vxKmS[i] + h01 * pxKm[j] + h11 * dt * vxKmS[j],
                h00 * pyKm[i] + h10 * dt * vyKmS[i] + h01 * pyKm[j] + h11 * dt * vyKmS[j],
                h00 * pzKm[i] + h10 * dt * vzKmS[i] + h01 * pzKm[j] + h11 * dt * vzKmS[j]);

            double dh00 = 6d * u2 - 6d * u;
            double dh10 = 3d * u2 - 4d * u + 1d;
            double dh01 = -6d * u2 + 6d * u;
            double dh11 = 3d * u2 - 2d * u;
            velocityKmS = new Vector3d(
                (dh00 * pxKm[i] + dh01 * pxKm[j]) / dt + dh10 * vxKmS[i] + dh11 * vxKmS[j],
                (dh00 * pyKm[i] + dh01 * pyKm[j]) / dt + dh10 * vyKmS[i] + dh11 * vyKmS[j],
                (dh00 * pzKm[i] + dh01 * pzKm[j]) / dt + dh10 * vzKmS[i] + dh11 * vzKmS[j]);
            return true;
        }

        public bool TryEvaluateAu(double seconds, out double xAu, out double yAu, out double zAu, out double speedKmS)
        {
            xAu = yAu = zAu = speedKmS = 0d;
            if (!TryEvaluate(seconds, out Vector3d p, out Vector3d v)) return false;
            xAu = p.X / AuKm;
            yAu = p.Y / AuKm;
            zAu = p.Z / AuKm;
            speedKmS = v.Magnitude;
            return true;
        }

        /// <summary>Map position (ecliptic AU) of a dated event. Launch events up to a few hours before the Horizons span clamp to its first point.</summary>
        public bool TryGetEventMapPosition(EventRecord ev, out double xAu, out double yAu)
        {
            xAu = yAu = 0d;
            if (ev == null || SampleCount < 2) return false;
            double t = ev.Seconds;
            if (t < StartSeconds)
            {
                if (StartSeconds - t > 6d * 3600d) return false;
                xAu = SampleXAu(0);
                yAu = SampleYAu(0);
                return true;
            }

            if (t > EndSeconds) return false;
            if (!TryEvaluate(t, out Vector3d p, out _)) return false;
            xAu = p.X / AuKm;
            yAu = p.Y / AuKm;
            return true;
        }

        // ------------------------------------------------------------ parking orbit prelude

        public bool IsInParkingOrbit(double seconds)
        {
            if (!HasParkingOrbit) return false;
            return seconds >= ParkingOrbit.InsertionSeconds - 0.05d && seconds <= ParkingOrbit.ManeuverSeconds + 0.05d;
        }

        public double ParkingSampleTime(int index) => parkingTimesSeconds[index];

        public void GetParkingSample(int index, out Vector3d positionKm, out Vector3d velocityKmS)
        {
            positionKm = new Vector3d(parkingPxKm[index], parkingPyKm[index], parkingPzKm[index]);
            velocityKmS = new Vector3d(parkingVxKmS[index], parkingVyKmS[index], parkingVzKmS[index]);
        }

        /// <summary>Geocentric state (Earth-centred ecliptic J2000, km and km/s) on the temporary parking orbit.</summary>
        public bool TryEvaluateParkingGeocentric(double seconds, out Vector3d positionKm, out Vector3d velocityKmS)
        {
            positionKm = Vector3d.Zero;
            velocityKmS = Vector3d.Zero;
            if (!HasParkingOrbit) return false;
            double t = seconds;
            if (t < parkingTimesSeconds[0] && parkingTimesSeconds[0] - t <= 0.06d) t = parkingTimesSeconds[0];
            if (t > parkingTimesSeconds[parkingTimesSeconds.Length - 1]
                && t - parkingTimesSeconds[parkingTimesSeconds.Length - 1] <= 0.06d)
                t = parkingTimesSeconds[parkingTimesSeconds.Length - 1];
            int i = FindInterval(parkingTimesSeconds, t);
            if (i < 0) return false;
            return HermiteEvaluate(parkingTimesSeconds, parkingPxKm, parkingPyKm, parkingPzKm,
                parkingVxKmS, parkingVyKmS, parkingVzKmS, i, t, out positionKm, out velocityKmS);
        }

        private static int FindInterval(double[] times, double seconds)
        {
            int n = times.Length;
            if (double.IsNaN(seconds) || seconds < times[0] || seconds > times[n - 1]) return -1;
            int a = 0, b = n - 1;
            while (b - a > 1)
            {
                int mid = (a + b) >> 1;
                if (times[mid] <= seconds) a = mid;
                else b = mid;
            }

            return a;
        }

        private static bool HermiteEvaluate(double[] times, double[] px, double[] py, double[] pz,
            double[] vx, double[] vy, double[] vz, int i, double seconds, out Vector3d positionKm, out Vector3d velocityKmS)
        {
            positionKm = Vector3d.Zero;
            velocityKmS = Vector3d.Zero;
            int j = i + 1;
            double dt = times[j] - times[i];
            if (!(dt > 0d)) return false;
            double u = (seconds - times[i]) / dt;
            double u2 = u * u;
            double u3 = u2 * u;
            double h00 = 2d * u3 - 3d * u2 + 1d;
            double h10 = u3 - 2d * u2 + u;
            double h01 = -2d * u3 + 3d * u2;
            double h11 = u3 - u2;
            positionKm = new Vector3d(
                h00 * px[i] + h10 * dt * vx[i] + h01 * px[j] + h11 * dt * vx[j],
                h00 * py[i] + h10 * dt * vy[i] + h01 * py[j] + h11 * dt * vy[j],
                h00 * pz[i] + h10 * dt * vz[i] + h01 * pz[j] + h11 * dt * vz[j]);
            double dh00 = 6d * u2 - 6d * u;
            double dh10 = 3d * u2 - 4d * u + 1d;
            double dh01 = -6d * u2 + 6d * u;
            double dh11 = 3d * u2 - 2d * u;
            velocityKmS = new Vector3d(
                (dh00 * px[i] + dh01 * px[j]) / dt + dh10 * vx[i] + dh11 * vx[j],
                (dh00 * py[i] + dh01 * py[j]) / dt + dh10 * vy[i] + dh11 * vy[j],
                (dh00 * pz[i] + dh01 * pz[j]) / dt + dh10 * vz[i] + dh11 * vz[j]);
            return true;
        }

        private static Vector3d EclToEq(Vector3d w, double epsRad)
        {
            double ce = Math.Cos(epsRad), se = Math.Sin(epsRad);
            return new Vector3d(w.X, w.Y * ce - w.Z * se, w.Y * se + w.Z * ce);
        }

        private static Vector3d EqToEcl(Vector3d w, double epsRad)
        {
            double ce = Math.Cos(epsRad), se = Math.Sin(epsRad);
            return new Vector3d(w.X, w.Y * ce + w.Z * se, -w.Y * se + w.Z * ce);
        }

        /// <summary>Orbit-plane basis in geocentric ecliptic J2000: ascending-node direction, in-plane direction 90° ahead, normal.</summary>
        public bool GetParkingPlaneBasisEcliptic(out Vector3d nodeEcl, out Vector3d mEcl, out Vector3d normalEcl)
        {
            nodeEcl = new Vector3d(1d, 0d, 0d);
            mEcl = new Vector3d(0d, 1d, 0d);
            normalEcl = new Vector3d(0d, 0d, 1d);
            if (!HasParkingOrbit) return false;
            double raan = ParkingOrbit.raanDeg * Math.PI / 180d;
            double inc = ParkingOrbit.inclinationDeg * Math.PI / 180d;
            double eps = ParkingOrbit.obliquityJ2000Arcsec / 3600d * Math.PI / 180d;
            var nodeEq = new Vector3d(Math.Cos(raan), Math.Sin(raan), 0d);
            var hEq = new Vector3d(Math.Sin(inc) * Math.Sin(raan), -Math.Sin(inc) * Math.Cos(raan), Math.Cos(inc));
            var mEq = new Vector3d(-Math.Cos(inc) * Math.Sin(raan), Math.Cos(inc) * Math.Cos(raan), Math.Sin(inc));
            nodeEcl = EqToEcl(nodeEq, eps);
            mEcl = EqToEcl(mEq, eps);
            normalEcl = EqToEcl(hEq, eps);
            return true;
        }

        /// <summary>Sub-spacecraft point on Earth for the modelled parking orbit (geocentric lat/lon, WGS-84/UTC GMST).</summary>
        public bool GetParkingSubpoint(double seconds, out double latDeg, out double lonDeg)
        {
            latDeg = lonDeg = 0d;
            if (!HasParkingOrbit || clockRef == null) return false;
            if (!TryEvaluateParkingGeocentric(seconds, out Vector3d pe, out _)) return false;
            double eps = ParkingOrbit.obliquityJ2000Arcsec / 3600d * Math.PI / 180d;
            Vector3d pq = EclToEq(pe, eps);
            double r = pq.Magnitude;
            if (!(r > 0d)) return false;
            latDeg = Math.Asin(Math.Max(-1d, Math.Min(1d, pq.Z / r))) * 180d / Math.PI;
            double utcJd = clockRef.SecondsToUtcJd(seconds);
            double T = (utcJd - GravityStandTime.J2000Jd) / 36525d;
            double gmst = 280.46061837d + 360.98564736629d * (utcJd - GravityStandTime.J2000Jd)
                + 0.000387933d * T * T - T * T * T / 38710000d;
            gmst %= 360d;
            if (gmst < 0d) gmst += 360d;
            lonDeg = Math.Atan2(pq.Y, pq.X) * 180d / Math.PI - gmst;
            while (lonDeg > 180d) lonDeg -= 360d;
            while (lonDeg < -180d) lonDeg += 360d;
            return true;
        }

        public int FindPreviousEventIndex(double seconds)
        {
            int result = -1;
            for (int i = 0; i < Events.Length; i++)
            {
                if (Events[i].Seconds <= seconds + 0.5d) result = i;
                else break;
            }

            return result;
        }

        public int FindNextEventIndex(double seconds)
        {
            for (int i = 0; i < Events.Length; i++)
            {
                if (Events[i].Seconds > seconds + 0.5d) return i;
            }

            return -1;
        }
    }
}
