using System;
using System.Collections.Generic;

namespace Galilego.Universe
{
    /// <summary>
    /// Physical-ish quantities of the cloud/weather state at one point on the planet.
    /// Cover/Depth/Cluster/Type are the RAW (not yet rank-equalised) values behind the
    /// four channels of the cloud weather cubemap; Precipitation and the wind are for
    /// gameplay/visual systems (rain, sail/drag, ...).
    /// </summary>
    public struct CloudWeatherSample
    {
        /// <summary>Cloud potential 0..1 (1 - Π(1 - c_i) over every cloud-producing process).</summary>
        public float Cover;

        /// <summary>Vertical development / cloud-top height potential 0..1.</summary>
        public float Depth;

        /// <summary>Mesoscale clumping field 0..1 (breaks cloud edges into clusters).</summary>
        public float Cluster;

        /// <summary>0 = smooth stratiform deck, 1 = cellular cumulus.</summary>
        public float Type;

        /// <summary>Precipitation potential 0..1 (frontal bands, storm cores, convective towers, orographic rain).</summary>
        public float Precipitation;

        /// <summary>Cloud-level wind, m/s, eastward component.</summary>
        public float WindEastMps;

        /// <summary>Cloud-level wind, m/s, northward component.</summary>
        public float WindNorthMps;
    }

    /// <summary>Tunable parameters of the weather model (a plain copy of the CloudProfile fields).</summary>
    internal sealed class CloudWeatherSettings
    {
        public int Seed = 1337;
        public double WeatherSpeed = 1d;
        public double StormIntensity = 1d;
        public double FrontStrength = 1d;
        public double TropicalCyclones = 1d;
        public double ItczStrength = 1d;
        public double SeasonStrength = 1d;
        public double LandSeaContrast = 1d;
        public double JetSpeedMps = 18d;
        public double StormRadiusKm = 1300d;
        public double HadleyEdgeDegrees = 30d;
        public double PolarFrontDegrees = 58d;
        public double StormsPerTrack = 5d;
        public double LongitudeOffsetDegrees;

        /// <summary>Spin rate of the body, rad/s (0 = no rotation, so no Coriolis spiral).</summary>
        public double SpinRadPerSec = 7.2921e-5;

        public CloudWeatherSettings Clone()
        {
            return (CloudWeatherSettings)MemberwiseClone();
        }
    }

    /// <summary>One moving weather system (extratropical cyclone, tropical cyclone or convective cluster).</summary>
    internal struct Vortex
    {
        public WVec3 C;          // centre (unit vector)
        public WVec3 E;          // east tangent at the centre
        public WVec3 N;          // north tangent at the centre
        public double CosCull;   // cos of the influence radius
        public double A;         // pattern radius, radians of arc
        public double H;         // +1 northern, -1 southern hemisphere
        public double Env;       // life-cycle intensity 0..1 (already includes strength and land decay)
        public double Age01;     // 0..1 through the life cycle
        public double TiltC;
        public double TiltS;
        public double Rot;       // rotation dominance 0..1 (spiral strength; 0 = no Coriolis organisation)
        public double Phase;     // spiral phase
        public double Vmax;      // peak circulation speed, m/s
        public double Aspect;    // E-W elongation (convective clusters)
        public uint Seed;
        public int Kind;         // 0 extratropical, 1 tropical cyclone, 2 convective cluster
    }

    /// <summary>
    /// Immutable snapshot of the weather at one instant: every moving system's state is a
    /// pure function of (time, seed), so a frame is cheap to build and can be sampled from
    /// any number of threads at once.
    /// </summary>
    internal sealed class WeatherFrame
    {
        public double Time;
        public double Delta;       // sub-solar latitude (season), radians
        public double SunLon;      // sub-solar longitude, radians
        public double PhiTe;       // thermal-equator (ITCZ) latitude, radians
        public Vortex[] Vortices = new Vortex[0];
        public int VortexCount;
        public double[] WaveAmp = new double[3];
        public double[] WavePhase = new double[3];
        public int[] WaveK = new int[] { 3, 4, 5 };
        public double DriftX;
        public double DriftY;
        public double DriftZ;
    }

    /// <summary>
    /// Deterministic, time-warp-safe model of planetary weather that produces the
    /// four cloud channels (cover / depth / cluster / type) plus precipitation and wind.
    ///
    /// Why this exists: the previous weather field was ONE static cubemap rotated rigidly by
    /// the wind, so cloud systems never met, merged, wound up or died. Real cloud scenes come
    /// from a hierarchy of processes, which this model reproduces explicitly:
    ///
    ///  1. General circulation (latitude bands): equatorial convergence zone (ITCZ), trade
    ///     cumulus, subtropical highs (clear, dry, with stratocumulus decks on the eastern side
    ///     of oceans), mid-latitude westerlies and the polar front, polar highs. Bands migrate
    ///     with the sub-solar latitude (seasons) and meander with planetary (Rossby) waves.
    ///  2. Extratropical cyclones on two storm tracks, each with a life cycle (birth, mature,
    ///     occlusion, decay), steered by the jet, drifting poleward, with a spiral comma head,
    ///     a warm-front stratiform shield, a narrow cold-front line of deep convection, dry slot
    ///     and cold-air open-cell cumulus behind. Systems overlap and merge on their own.
    ///  3. Tropical cyclones in the summer hemisphere over warm water only: eyewall, spiral
    ///     rain-bands, cirrus canopy, recurving track, decay over land.
    ///  4. Tropical convective clusters riding the easterlies along the ITCZ.
    ///  5. Surface forcing from the terrain: afternoon convection over land (follows the sun),
    ///     orographic lift on windward slopes and rain shadows in the lee, maritime vs
    ///     continental moisture, polar stratus.
    ///
    /// Everything scales with the body: lengths from the real-Earth values times R/R_earth
    /// (so systems keep their proportions to the planet), speeds in m/s, lifetimes from
    /// size/speed. Rotation sets how strongly systems organise into spirals (Rossby number).
    /// </summary>
    internal sealed class CloudWeatherModel
    {
        private const double EarthRadius = 6371000d;
        private static readonly double[] WaveFactors = { 5.5, 4.0, 2.8 };

        private readonly CloudWeatherSettings s;
        private readonly double radius;
        private readonly WeatherSurfaceMap surface;
        private readonly uint seed;

        private readonly double stormA;
        private readonly double hadley;
        private readonly double polarFront;
        private readonly double jetLat;
        private readonly double jet;
        private readonly double stormTrackLat;

        private readonly uint seedClump;
        private readonly uint seedCluster;
        private readonly uint seedSc;
        private readonly uint seedCirrus;

        public CloudWeatherSettings Settings
        {
            get { return s; }
        }

        public CloudWeatherModel(CloudWeatherSettings settings, double planetRadiusMeters, WeatherSurfaceMap surfaceMap)
        {
            s = settings.Clone();
            radius = Math.Max(1000d, planetRadiusMeters);
            surface = surfaceMap ?? WeatherSurfaceMap.Neutral();
            seed = unchecked((uint)s.Seed);

            stormA = (s.StormRadiusKm * 1000d) / EarthRadius;
            hadley = WeatherMath.Clamp(s.HadleyEdgeDegrees, 12d, 60d) * WeatherMath.Deg;
            polarFront = WeatherMath.Clamp(s.PolarFrontDegrees, 35d, 80d) * WeatherMath.Deg;
            jetLat = 0.78d * polarFront;
            stormTrackLat = 0.82d * polarFront;
            jet = Math.Max(0d, s.JetSpeedMps);

            seedClump = WeatherMath.Hash(seed, 11u, 0u, 0u);
            seedCluster = WeatherMath.Hash(seed, 12u, 0u, 0u);
            seedSc = WeatherMath.Hash(seed, 13u, 0u, 0u);
            seedCirrus = WeatherMath.Hash(seed, 14u, 0u, 0u);
        }

        // ------------------------------------------------------------------
        // Climate
        // ------------------------------------------------------------------

        /// <summary>Cloud-level zonal wind, m/s (+ = eastward). Trades, mid-latitude jet, polar easterlies.</summary>
        public double ZonalWind(double phi, double phiTe)
        {
            double a = Math.Abs(phi - (0.35d * phiTe));
            double u = jet * WeatherMath.Gauss(a - jetLat, 15d * WeatherMath.Deg);
            u -= 0.32d * jet * WeatherMath.Gauss(a - (0.4d * hadley), 10d * WeatherMath.Deg);
            u -= 0.20d * jet * WeatherMath.Gauss(a - (80d * WeatherMath.Deg), 9d * WeatherMath.Deg);
            return u;
        }

        /// <summary>Subsidence (subtropical highs) 0..1.</summary>
        private double Subsidence(double phi, double phiTe)
        {
            double centre = 0.93d * hadley;
            double shift = 0.8d * phiTe;
            double z = WeatherMath.Gauss(phi - (shift + centre), 8.5d * WeatherMath.Deg)
                     + WeatherMath.Gauss(phi - (shift - centre), 8.5d * WeatherMath.Deg);
            return z > 1d ? 1d : z;
        }

        private static double MoistureFromTemperature(double phi, double phiTe)
        {
            double c = Math.Cos(phi - (0.5d * phiTe));
            return 0.30d + (0.70d * c * c);
        }

        // ------------------------------------------------------------------
        // Time-dependent frame
        // ------------------------------------------------------------------

        public WeatherFrame BuildFrame(double timeSeconds, WVec3 sunDirBody)
        {
            var f = new WeatherFrame();
            double tw = timeSeconds * Math.Max(0d, s.WeatherSpeed);
            f.Time = tw;

            WVec3 sun = sunDirBody.Normalized;
            f.Delta = Math.Asin(WeatherMath.Clamp(sun.Y, -1d, 1d));
            f.SunLon = Math.Atan2(-sun.Z, sun.X);
            f.PhiTe = WeatherMath.Clamp(0.45d * s.SeasonStrength * f.Delta, -0.5d, 0.5d);

            // Planetary waves: phase speed ~ 8 m/s eastward, so meanders drift around the globe.
            double uRef = Math.Max(1d, 0.45d * jet);
            double rWave = radius * Math.Cos(45d * WeatherMath.Deg);
            for (int i = 0; i < 3; i++)
            {
                int k = f.WaveK[i];
                double cPhase = (0.5d + (0.12d * i)) * uRef;
                f.WaveAmp[i] = WaveFactors[i] * WeatherMath.Deg;
                double psi = WeatherMath.Rand(seed, k, 0, 901) * WeatherMath.TwoPi;
                f.WavePhase[i] = ((k * cPhase * tw / rWave) - psi) % WeatherMath.TwoPi;
            }

            double drift = tw / Math.Max(3600d, 4d * StormAdvectiveTime());
            f.DriftX = 0.9d * drift;
            f.DriftY = 0.4d * drift;
            f.DriftZ = 0.6d * drift;

            var list = new List<Vortex>(64);
            GenerateExtratropical(tw, f, list);
            GenerateTropicalCyclones(tw, f, list);
            GenerateClusters(tw, f, list);
            f.Vortices = list.ToArray();
            f.VortexCount = f.Vortices.Length;
            return f;
        }

        /// <summary>Advective time of a mid-latitude storm, seconds: radius / steering speed.</summary>
        private double StormAdvectiveTime()
        {
            double u = Math.Max(4d, 0.75d * jet);
            return (stormA * radius) / u;
        }

        private double RotationFactor(double lat, double lengthRad, double speedMps)
        {
            // Rossby-style organisation: f L / (f L + U). Large where rotation dominates.
            double fCor = 2d * s.SpinRadPerSec * Math.Abs(Math.Sin(lat));
            double fl = fCor * lengthRad * radius;
            return fl / (fl + Math.Max(1d, speedMps));
        }

        private void MakeVortex(ref Vortex v, double lat, double lon, double a, double env, double age01, int kind, uint vseed, double h)
        {
            v.C = WeatherMath.FromLatLon(lat, lon);
            WeatherMath.TangentBasis(lat, lon, out v.E, out v.N);
            v.A = a;
            v.H = h;
            v.Env = env;
            v.Age01 = age01;
            v.Kind = kind;
            v.Seed = vseed;
            v.Aspect = 1d;
            v.Phase = WeatherMath.U01(WeatherMath.Hash(vseed, 77u, 0u, 0u)) * WeatherMath.TwoPi;
            double tilt = (WeatherMath.U01(WeatherMath.Hash(vseed, 78u, 0u, 0u)) - 0.5d) * 0.6d;
            v.TiltC = Math.Cos(tilt);
            v.TiltS = Math.Sin(tilt);
        }

        private void GenerateExtratropical(double tw, WeatherFrame f, List<Vortex> list)
        {
            double aMid = stormA;
            double uMove = Math.Max(4d, 0.75d * jet);
            double life = 4.5d * StormAdvectiveTime();
            double active = Math.Max(1d, s.StormsPerTrack);
            double period = life / active;
            long kHi = (long)Math.Floor(tw / period) + 1;
            long kLo = (long)Math.Floor((tw - (1.5d * life)) / period) - 1;
            double lonOffset = s.LongitudeOffsetDegrees * WeatherMath.Deg;

            for (int hi = 0; hi < 2; hi++)
            {
                double h = hi == 0 ? 1d : -1d;
                for (long k = kLo; k <= kHi; k++)
                {
                    uint ks = unchecked((uint)(k & 0x7fffffff));
                    uint vs = WeatherMath.Hash(seed, ks, (uint)hi, 31u);
                    double lifeScale = 0.75d + (0.5d * WeatherMath.U01(WeatherMath.Hash(vs, 1u, 0u, 0u)));
                    double thisLife = life * lifeScale;
                    double tBirth = (k * period) + ((WeatherMath.U01(WeatherMath.Hash(vs, 2u, 0u, 0u)) - 0.5d) * 0.8d * period);
                    double age = tw - tBirth;
                    if (age < 0d || age > thisLife)
                    {
                        continue;
                    }

                    double tau = age / thisLife;
                    double strength = 0.55d + (0.6d * WeatherMath.U01(WeatherMath.Hash(vs, 3u, 0u, 0u)));
                    double sizeMul = 0.78d + (0.5d * WeatherMath.U01(WeatherMath.Hash(vs, 4u, 0u, 0u)));

                    // Golden-ratio longitude spacing keeps the storms of one track spread out
                    // like a wave train, with random jitter so they are not evenly spaced.
                    double lon = ((k * 0.6180339887d) % 1d) * WeatherMath.TwoPi
                               + ((WeatherMath.U01(WeatherMath.Hash(vs, 5u, 0u, 0u)) - 0.5d) * 0.9d)
                               + (hi * 1.7d) + lonOffset;
                    double lat = h * (stormTrackLat + ((WeatherMath.U01(WeatherMath.Hash(vs, 6u, 0u, 0u)) - 0.5d) * 14d * WeatherMath.Deg))
                               + (0.5d * f.PhiTe);

                    // Steered by the jet, drifting poleward.
                    const int steps = 14;
                    double dt = age / steps;
                    double drift = 0.16d * uMove;
                    for (int i = 0; i < steps; i++)
                    {
                        double uSteer = 0.8d * ZonalWind(lat, f.PhiTe);
                        double cosLat = Math.Max(0.15d, Math.Cos(lat));
                        lon += (uSteer * dt) / (radius * cosLat);
                        lat += h * drift * dt / radius;
                        double abs = Math.Abs(lat);
                        if (abs > 78d * WeatherMath.Deg)
                        {
                            lat = h * 78d * WeatherMath.Deg;
                        }
                        else if (abs < 22d * WeatherMath.Deg)
                        {
                            lat = h * 22d * WeatherMath.Deg;
                        }
                    }

                    double env = WeatherMath.Smooth(0d, 0.28d, tau) * (1d - WeatherMath.Smooth(0.58d, 1d, tau));
                    double a = aMid * sizeMul * (0.65d + (0.55d * WeatherMath.Smooth(0d, 0.5d, tau)));
                    var v = new Vortex();
                    MakeVortex(ref v, lat, lon, a, env * strength * s.StormIntensity, tau, 0, vs, h);
                    v.CosCull = Math.Cos(Math.Min(Math.PI, 2.6d * a));
                    v.Rot = RotationFactor(lat, a, uMove);
                    v.Vmax = 14d * strength * env;
                    list.Add(v);
                }
            }
        }

        private void GenerateTropicalCyclones(double tw, WeatherFrame f, List<Vortex> list)
        {
            if (s.TropicalCyclones <= 0.001d)
            {
                return;
            }

            double aTc = 700d * 1000d / EarthRadius;
            double uTrade = Math.Max(2.5d, 0.32d * jet);
            double life = 6.5d * ((aTc * radius) / uTrade);
            double active = 3.5d * s.TropicalCyclones;
            double period = life / active;
            long kHi = (long)Math.Floor(tw / period) + 1;
            long kLo = (long)Math.Floor((tw - (1.4d * life)) / period) - 1;
            double lonOffset = s.LongitudeOffsetDegrees * WeatherMath.Deg;

            for (int hi = 0; hi < 2; hi++)
            {
                double h = hi == 0 ? 1d : -1d;

                // Tropical cyclones are a warm-season, summer-hemisphere phenomenon.
                double gate = WeatherMath.Smooth(-0.05d, 0.30d, h * f.Delta / (23.4d * WeatherMath.Deg));
                if (gate <= 0.01d)
                {
                    continue;
                }

                for (long k = kLo; k <= kHi; k++)
                {
                    uint ks = unchecked((uint)(k & 0x7fffffff));
                    uint vs = WeatherMath.Hash(seed, ks, (uint)hi, 47u);
                    double thisLife = life * (0.7d + (0.6d * WeatherMath.U01(WeatherMath.Hash(vs, 1u, 0u, 0u))));
                    double tBirth = (k * period) + ((WeatherMath.U01(WeatherMath.Hash(vs, 2u, 0u, 0u)) - 0.5d) * 0.8d * period);
                    double age = tw - tBirth;
                    if (age < 0d || age > thisLife)
                    {
                        continue;
                    }

                    double lon = (WeatherMath.U01(WeatherMath.Hash(vs, 5u, 0u, 0u)) * WeatherMath.TwoPi) + lonOffset;
                    double lat = h * (9d + (8d * WeatherMath.U01(WeatherMath.Hash(vs, 6u, 0u, 0u)))) * WeatherMath.Deg;

                    // Needs warm water: no cyclogenesis over land.
                    if (surface.Land(lat, lon) > 0.5d)
                    {
                        continue;
                    }

                    double tau = age / thisLife;
                    const int steps = 14;
                    double dt = age / steps;
                    double landLoss = 0d;
                    for (int i = 0; i < steps; i++)
                    {
                        double uSteer = ZonalWind(lat, f.PhiTe) * 0.9d;
                        double cosLat = Math.Max(0.15d, Math.Cos(lat));
                        lon += (uSteer * dt) / (radius * cosLat);

                        // Beta drift: poleward, stronger as the storm matures.
                        lat += h * (1.6d + (2.2d * tau)) * dt / radius;
                        if (Math.Abs(lat) > 55d * WeatherMath.Deg)
                        {
                            lat = h * 55d * WeatherMath.Deg;
                        }

                        landLoss += surface.Land(lat, lon) * dt / (0.22d * thisLife);
                    }

                    double env = WeatherMath.Smooth(0d, 0.22d, tau) * (1d - WeatherMath.Smooth(0.7d, 1d, tau));
                    // Cold water poleward of ~30 degrees kills the system.
                    double coldKill = 1d - WeatherMath.Smooth(24d * WeatherMath.Deg, 36d * WeatherMath.Deg, Math.Abs(lat));
                    double strength = 0.6d + (0.5d * WeatherMath.U01(WeatherMath.Hash(vs, 3u, 0u, 0u)));
                    var v = new Vortex();
                    MakeVortex(ref v, lat, lon, aTc * (0.85d + (0.3d * strength)), env * strength * gate * coldKill * Math.Exp(-landLoss) * s.TropicalCyclones, tau, 1, vs, h);
                    v.CosCull = Math.Cos(Math.Min(Math.PI, 2.2d * v.A));
                    v.Rot = Math.Max(0.35d, RotationFactor(Math.Max(Math.Abs(lat), 8d * WeatherMath.Deg), v.A, 20d));
                    v.Vmax = 38d * strength * v.Env;
                    list.Add(v);
                }
            }
        }

        private void GenerateClusters(double tw, WeatherFrame f, List<Vortex> list)
        {
            if (s.ItczStrength <= 0.001d)
            {
                return;
            }

            double aMcs = 430d * 1000d / EarthRadius;
            double uTrade = Math.Max(2d, 0.28d * jet);
            double life = 3.0d * ((aMcs * radius) / uTrade);
            double active = 16d * s.ItczStrength;
            double period = life / active;
            long kHi = (long)Math.Floor(tw / period) + 1;
            long kLo = (long)Math.Floor((tw - (1.4d * life)) / period) - 1;
            double lonOffset = s.LongitudeOffsetDegrees * WeatherMath.Deg;

            for (long k = kLo; k <= kHi; k++)
            {
                uint ks = unchecked((uint)(k & 0x7fffffff));
                uint vs = WeatherMath.Hash(seed, ks, 0u, 59u);
                double thisLife = life * (0.6d + (0.8d * WeatherMath.U01(WeatherMath.Hash(vs, 1u, 0u, 0u))));
                double tBirth = (k * period) + ((WeatherMath.U01(WeatherMath.Hash(vs, 2u, 0u, 0u)) - 0.5d) * 0.9d * period);
                double age = tw - tBirth;
                if (age < 0d || age > thisLife)
                {
                    continue;
                }

                double tau = age / thisLife;
                double lon = (((k * 0.6180339887d) % 1d) * WeatherMath.TwoPi)
                           + ((WeatherMath.U01(WeatherMath.Hash(vs, 5u, 0u, 0u)) - 0.5d) * 1.2d) + lonOffset;
                double lat = f.PhiTe + (((WeatherMath.U01(WeatherMath.Hash(vs, 6u, 0u, 0u)) + WeatherMath.U01(WeatherMath.Hash(vs, 7u, 0u, 0u))) - 1d) * 6d * WeatherMath.Deg);

                double cosLat = Math.Max(0.15d, Math.Cos(lat));
                lon += (ZonalWind(lat, f.PhiTe) * age) / (radius * cosLat);

                double env = WeatherMath.Smooth(0d, 0.3d, tau) * (1d - WeatherMath.Smooth(0.55d, 1d, tau));
                double strength = 0.5d + (0.6d * WeatherMath.U01(WeatherMath.Hash(vs, 3u, 0u, 0u)));
                var v = new Vortex();
                MakeVortex(ref v, lat, lon, aMcs * (0.6d + (0.8d * strength)), env * strength, tau, 2, vs, lat >= 0d ? 1d : -1d);
                v.Aspect = 1.5d;
                v.CosCull = Math.Cos(Math.Min(Math.PI, 3.2d * v.A));
                v.Rot = 0d;
                v.Vmax = 0d;
                list.Add(v);
            }
        }

        // ------------------------------------------------------------------
        // Per-point evaluation
        // ------------------------------------------------------------------

        private struct Accum
        {
            public double Keep;
            public double SumC;
            public double SumG;
            public double SumA;
            public double SumP;

            public void Add(double c, double g, double a, double p)
            {
                if (c <= 1e-5d)
                {
                    return;
                }

                if (c > 1d)
                {
                    c = 1d;
                }

                Keep *= 1d - c;
                SumC += c;
                SumG += c * g;
                SumA += c * a;
                SumP += c * p;
            }
        }

        public void Evaluate(WeatherFrame f, double dx, double dy, double dz, out CloudWeatherSample o)
        {
            double lat = Math.Asin(WeatherMath.Clamp(dy, -1d, 1d));
            double lon = Math.Atan2(-dz, dx);

            double wave = 0d;
            for (int i = 0; i < 3; i++)
            {
                wave += f.WaveAmp[i] * Math.Cos((f.WaveK[i] * lon) - f.WavePhase[i]);
            }

            wave *= WeatherMath.Gauss(Math.Abs(lat) - (45d * WeatherMath.Deg), 28d * WeatherMath.Deg);
            double phiW = lat + wave;

            double land = surface.LandSoft(lat, lon);
            double blur = surface.LandBlur(lat, lon);
            double cont = surface.Continental(lat, lon);
            double ocean = 1d - land;
            double contrast = s.LandSeaContrast;

            double u0 = ZonalWind(phiW, f.PhiTe);
            double zsub = Subsidence(phiW, f.PhiTe);
            double moistT = MoistureFromTemperature(phiW, f.PhiTe);
            double maritime = 1d - WeatherMath.Smooth(0.30d, 0.85d, cont);
            double moist = moistT * (0.45d + (0.55d * maritime));

            // Noise fields (drift slowly in 3D, so patterns boil without any shear wind-up).
            double nClump = WeatherMath.Fbm3((dx * 9d) + f.DriftX, (dy * 9d) + f.DriftY, (dz * 9d) + f.DriftZ, 2, seedClump);
            double nBroad = WeatherMath.Fbm3((dx * 3.2d) + f.DriftY, (dy * 3.2d) + f.DriftZ, (dz * 3.2d) + f.DriftX, 2, seedSc);
            double nCluster = WeatherMath.Fbm3((dx * 13d) + f.DriftZ, (dy * 13d) + f.DriftX, (dz * 13d) + f.DriftY, 2, seedCluster);

            var acc = new Accum { Keep = 1d };
            double windE = u0;
            double windN = 0d;
            double bestC = 0d;
            double bestNoise = 0.5d;
            double cSum0;

            // ---------------- moving systems ----------------
            for (int vi = 0; vi < f.VortexCount; vi++)
            {
                Vortex v = f.Vortices[vi];
                double dot = (dx * v.C.X) + (dy * v.C.Y) + (dz * v.C.Z);
                if (dot < v.CosCull)
                {
                    continue;
                }

                double ang = Math.Acos(dot > 1d ? 1d : dot);
                double vx = dx - (v.C.X * dot);
                double vy = dy - (v.C.Y * dot);
                double vz = dz - (v.C.Z * dot);
                double vl = Math.Sqrt((vx * vx) + (vy * vy) + (vz * vz));
                double sc = vl > 1e-12d ? ang / vl : 0d;
                double ex = ((vx * v.E.X) + (vy * v.E.Y) + (vz * v.E.Z)) * sc;
                double ny = ((vx * v.N.X) + (vy * v.N.Y) + (vz * v.N.Z)) * sc;

                // pattern frame: tilt, mirror for the southern hemisphere, normalise by radius
                double xr = (ex * v.TiltC) + (ny * v.TiltS);
                double yr = (-ex * v.TiltS) + (ny * v.TiltC);
                double X = xr / v.A;
                double Y = (v.H * yr) / v.A;

                double before = acc.SumC;
                double wX = 0d;
                double wY = 0d;
                if (v.Kind == 0)
                {
                    AddExtratropical(ref v, X, Y, ref acc, ref wX, ref wY);
                }
                else if (v.Kind == 1)
                {
                    AddTropicalCyclone(ref v, X, Y, ref acc, ref wX, ref wY);
                }
                else
                {
                    AddCluster(ref v, ex / v.A, yr / v.A, ref acc);
                }

                // circulation wind: un-mirror, un-tilt
                if (wX != 0d || wY != 0d)
                {
                    double wYt = v.H * wY;
                    double we = (wX * v.TiltC) - (wYt * v.TiltS);
                    double wn = (wX * v.TiltS) + (wYt * v.TiltC);
                    windE += we;
                    windN += wn;
                }

                double gained = acc.SumC - before;
                if (gained > bestC)
                {
                    bestC = gained;
                    bestNoise = WeatherMath.Value3((X * 3.5d) + (v.Seed % 97u), (Y * 3.5d) + 11.3d, v.Age01 * 1.7d, seedCluster);
                    bestNoise = 0.5d + ((bestNoise - 0.5d) * 1.4d + (0.5d * (WeatherMath.Value3((X * 8d) + 5.1d, (Y * 8d) + (v.Seed % 53u), 3.7d, seedClump) - 0.5d)));
                }
            }

            cSum0 = acc.SumC;

            // ---------------- ambient climate ----------------
            double absPhi = Math.Abs(phiW);
            double phiItcz = WeatherMath.Clamp(f.PhiTe * (0.65d + (1.0d * (blur - 0.30d))), -0.5d, 0.5d);

            // Equatorial convergence zone: broken, clumpy band of deep convection.
            double itczW = WeatherMath.Gauss(phiW - phiItcz, 5.5d * WeatherMath.Deg * (1d + (0.5d * land * contrast)));
            acc.Add(0.50d * s.ItczStrength * itczW * (0.25d + (1.1d * nClump)) * (0.55d + (0.45d * moist)), 0.82d, 0.85d, 0.45d);

            // Trade-wind cumulus over the tropical oceans.
            double tradeBand = WeatherMath.Gauss(Math.Abs(phiW - (0.5d * f.PhiTe)) - (0.45d * hadley), 8d * WeatherMath.Deg);
            double tradeCu = ocean * 0.40d * tradeBand * WeatherMath.Smooth(0.30d, 0.65d, nClump) * (1d - (0.55d * zsub));
            acc.Add(tradeCu, 0.22d, 1d, 0.02d);

            // Marine stratocumulus on the eastern flank of subtropical oceans (continent to the east).
            double landEast = surface.LandBlur(lat, lon + 0.45d);
            double scZone = zsub * ocean * WeatherMath.Smooth(0.10d, 0.45d, landEast);
            acc.Add(0.85d * scZone * contrast * (0.55d + (0.6d * nBroad)), 0.07d, 0d, 0.03d);

            // Afternoon convection over land: follows the sun (peaks ~2.5 h after local noon).
            double cosZ = (Math.Sin(lat) * Math.Sin(f.Delta))
                        + (Math.Cos(lat) * Math.Cos(f.Delta) * Math.Cos(lon - f.SunLon - 0.65d));
            double dn = cosZ > 0d ? Math.Pow(cosZ, 0.7d) : 0d;
            double landMoist = moistT * (1d - (0.65d * WeatherMath.Smooth(0.35d, 0.9d, cont)));
            double landCu = land * dn * landMoist * (1d - (0.9d * zsub)) * contrast * 0.62d * WeatherMath.Smooth(0.25d, 0.6d, nClump);
            acc.Add(landCu, 0.42d, 1d, dn > 0.6d ? 0.22d : 0.05d);

            // Orographic lift and rain shadows.
            double slopeE;
            double slopeN;
            surface.Slope(lat, lon, out slopeE, out slopeN);
            double lift = (windE * slopeE) + (windN * slopeN);
            double up = WeatherMath.Smooth(0.03d, 0.40d, lift);
            double lee = WeatherMath.Smooth(0.03d, 0.40d, -lift);
            acc.Add(0.80d * up * moist * contrast, 0.58d, 0.30d, 0.55d * up);

            // Mid-latitude background stratus between the storms, polar stratus, jet-stream cirrus.
            double stormBand = WeatherMath.Gauss(absPhi - stormTrackLat, 12d * WeatherMath.Deg);
            acc.Add(0.16d * stormBand * (0.35d + (0.9d * nBroad)) * (1d - (0.4d * lee * contrast)), 0.30d, 0.10d, 0.05d);
            acc.Add(0.28d * WeatherMath.Smooth(55d * WeatherMath.Deg, 75d * WeatherMath.Deg, absPhi) * (0.4d + (0.9d * nBroad)), 0.12d, 0d, 0.02d);

            double cirrusBand = WeatherMath.Gauss(absPhi - (jetLat - (4d * WeatherMath.Deg)), 7d * WeatherMath.Deg);
            if (cirrusBand > 0.03d)
            {
                double stretched = WeatherMath.Value3((dx * 2.4d) + f.DriftX, (dy * 14d) + f.DriftY, (dz * 2.4d) + f.DriftZ, seedCirrus);
                acc.Add(0.30d * cirrusBand * WeatherMath.Smooth(0.45d, 0.72d, stretched), 0.18d, 0d, 0d);
            }

            // Fair-weather floor so the field never plateaus (keeps rank equalisation stable).
            double floor = 0.06d + (0.10d * nBroad);
            acc.Add(floor * (1d - (0.7d * zsub)), 0.2d, 0.5d, 0d);

            // ---------------- assemble ----------------
            double cover = 1d - acc.Keep;
            double sumC = Math.Max(1e-6d, acc.SumC);
            double depth = acc.SumC > 1e-5d ? acc.SumG / sumC : 0.2d;
            double type = acc.SumC > 1e-5d ? acc.SumA / sumC : 0.5d;
            double precip = acc.SumP;

            // Mesoscale clumping: inherit the local noise of the dominating system so clumps travel with it.
            double wSys = WeatherMath.Clamp01(cSum0 > 1e-5d ? bestC / sumC * 1.6d : 0d);
            double cluster = WeatherMath.Lerp(nCluster, bestNoise, wSys);

            o.Cover = (float)WeatherMath.Clamp01(cover);
            o.Depth = (float)WeatherMath.Clamp01(depth);
            o.Cluster = (float)WeatherMath.Clamp01(cluster);
            o.Type = (float)WeatherMath.Clamp01(type);
            o.Precipitation = (float)WeatherMath.Clamp01(precip);
            o.WindEastMps = (float)windE;
            o.WindNorthMps = (float)windN;
        }

        // ------------------------------------------------------------------
        // Pattern functions (storm-relative coordinates, normalised by the storm radius,
        // northern-hemisphere convention: +X east/ahead, +Y poleward)
        // ------------------------------------------------------------------

        private void AddExtratropical(ref Vortex v, double X, double Y, ref Accum acc, ref double wX, ref double wY)
        {
            double env = v.Env;
            if (env <= 0.002d)
            {
                return;
            }

            double rho = Math.Sqrt((X * X) + (Y * Y));
            double win = Math.Exp(-Math.Pow(rho / 2.5d, 4d));
            if (win < 0.003d)
            {
                return;
            }

            double fs = s.FrontStrength;
            double th = Math.Atan2(Y, X);
            double rot = v.Rot;

            // circulation: Rankine-like cyclonic vortex (counter-clockwise in NH frame)
            double r0 = 0.55d;
            double vt = v.Vmax * (rho / r0) * Math.Exp(0.5d * (1d - ((rho * rho) / (r0 * r0)))) * win;
            if (rho > 1e-4d)
            {
                wX += -vt * Y / rho;
                wY += vt * X / rho;
            }

            // Dry slot (SW of the centre): wedge of descending dry air between comma tail and cold front.
            double dsx = X + 0.55d;
            double dsy = Y + 0.30d;
            double dry = Math.Exp(-0.5d * (((dsx * dsx) / (0.30d * 0.30d)) + ((dsy * dsy) / (0.22d * 0.22d))));

            // Comma head and spiral bands.
            double hx = X - 0.10d;
            double hy = Y - 0.22d;
            double head = Math.Exp(-((hx * hx) + (hy * hy)) / (2d * 0.42d * 0.42d));
            double spiralK = 0.7d + (1.1d * rot);
            double spiral = 0.5d + (0.5d * Math.Cos((2d * (th + (spiralK * Math.Log(rho + 0.10d)))) - v.Phase));
            double armWindow = Math.Exp(-(rho * rho) / (2d * 1.05d * 1.05d));
            double core = head * (0.72d + (0.28d * spiral));
            double arms = spiral * armWindow * (0.20d + (0.55d * rot)) * WeatherMath.Smooth(0.15d, 0.5d, rho);
            double headCover = (0.95d * core) + arms;
            headCover *= 1d - (0.85d * dry);
            acc.Add(env * headCover * win, 0.88d, 0.12d, 0.75d * head);

            // Cold front: arc of a circle bowing toward the warm sector.
            const double cfCx = -1.70d;
            const double cfCy = 0.40d;
            const double cfR = 1.75d;
            double cdx = X - cfCx;
            double cdy = Y - cfCy;
            double crc = Math.Sqrt((cdx * cdx) + (cdy * cdy));
            double alpha = Math.Atan2(cdy, cdx);
            const double aStart = -0.10d;   // at the low
            const double aEnd = -1.45d;     // at the tail
            double tArc = WeatherMath.Clamp((aStart - alpha) / (aStart - aEnd), 0d, 1d);
            double signedD = crc - cfR;     // + outside (warm sector), - inside (cold air)
            double alphaClamped = aStart - (tArc * (aStart - aEnd));
            double distToArc;
            if (alpha <= aStart && alpha >= aEnd)
            {
                distToArc = Math.Abs(signedD);
            }
            else
            {
                double px = cfCx + (cfR * Math.Cos(alphaClamped));
                double py = cfCy + (cfR * Math.Sin(alphaClamped));
                distToArc = Math.Sqrt(((X - px) * (X - px)) + ((Y - py) * (Y - py)));
            }

            double arcValid = WeatherMath.Smooth(aEnd - 0.25d, aEnd + 0.15d, alpha) * (1d - WeatherMath.Smooth(aStart + 0.1d, aStart + 0.5d, alpha));
            double widthC = 0.075d + (0.05d * tArc);
            double ampC = 1d - (0.50d * tArc);
            double cold = ampC * Math.Exp(-0.5d * (distToArc / widthC) * (distToArc / widthC));
            acc.Add(env * fs * 0.95d * cold * (0.5d + (0.5d * rot)) * win, 0.95d, 0.55d, 0.85d);

            // Post-frontal cold-air cumulus (open cells) inside the arc.
            if (signedD < 0d)
            {
                double behind = -signedD;
                double cu = 0.50d * WeatherMath.Smooth(0.10d, 0.30d, behind) * Math.Exp(-behind / 0.55d) * arcValid * (0.5d + (1.0d * WeatherMath.Value3((X * 6d) + 2.2d, (Y * 6d) + (v.Seed % 71u), 1.3d, seedCluster)));
                acc.Add(env * fs * cu * win, 0.34d, 1d, 0.08d);
            }

            // Warm front: broad stratiform shield on the poleward side of an arc heading east then south-east.
            const double wfCx = 0.20d;
            const double wfCy = -2.20d;
            const double wfR = 2.20d;
            double wdx = X - wfCx;
            double wdy = Y - wfCy;
            double wrc = Math.Sqrt((wdx * wdx) + (wdy * wdy));
            double beta = Math.Atan2(wdy, wdx);
            double sdW = wrc - wfR;         // + poleward of the front
            double wArc = WeatherMath.Smooth(0.55d, 0.85d, beta) * (1d - WeatherMath.Smooth(1.55d, 1.85d, beta));
            double shield = WeatherMath.Smooth(-0.07d, 0.05d, sdW) * Math.Exp(-Math.Max(0d, sdW) / 0.55d) * wArc;
            double tex = 0.65d + (0.7d * WeatherMath.Value3((X * 5d) + (v.Seed % 89u), (Y * 5d) + 3.1d, 7.7d, seedClump));
            shield *= 1d - (0.8d * dry);
            double shieldDepth = 0.55d - (0.28d * WeatherMath.Clamp01(sdW / 1.4d));
            acc.Add(env * fs * 0.62d * shield * tex * win, shieldDepth, 0.0d, 0.5d * Math.Exp(-Math.Max(0d, sdW) / 0.35d));
        }

        private void AddTropicalCyclone(ref Vortex v, double X, double Y, ref Accum acc, ref double wX, ref double wY)
        {
            double env = v.Env;
            if (env <= 0.002d)
            {
                return;
            }

            double rho = Math.Sqrt((X * X) + (Y * Y));
            double win = Math.Exp(-Math.Pow(rho / 2.0d, 4d));
            if (win < 0.003d)
            {
                return;
            }

            double th = Math.Atan2(Y, X);
            double r0 = 0.30d;
            double vt = v.Vmax * (rho / r0) * Math.Exp(0.5d * (1d - ((rho * rho) / (r0 * r0)))) * win;
            if (rho > 1e-4d)
            {
                wX += -vt * Y / rho;
                wY += vt * X / rho;
            }

            double eyeHole = 1d - (0.88d * Math.Exp(-(rho * rho) / (2d * 0.075d * 0.075d)));
            double wall = Math.Exp(-0.5d * ((rho - 0.19d) / 0.075d) * ((rho - 0.19d) / 0.075d));
            double bandsSpiral = 0.5d + (0.5d * Math.Cos((3d * (th + ((0.9d + (0.9d * v.Rot)) * Math.Log(rho + 0.10d)))) - v.Phase));
            double bands = bandsSpiral * Math.Exp(-(rho * rho) / (2d * 0.85d * 0.85d)) * WeatherMath.Smooth(0.22d, 0.45d, rho);
            double canopy = Math.Exp(-(rho * rho) / (2d * 0.75d * 0.75d));

            double dense = (wall * 1.0d) + (bands * 0.82d);
            acc.Add(env * dense * win * eyeHole, 1.0d, 0.25d, 1.0d);
            acc.Add(env * 0.62d * canopy * win * eyeHole, 0.55d, 0.0d, 0.15d);
        }

        private void AddCluster(ref Vortex v, double ex, double ey, ref Accum acc)
        {
            double env = v.Env;
            if (env <= 0.002d)
            {
                return;
            }

            // Elongated E-W blob with an anvil trailing eastward (downwind).
            double x = ex / v.Aspect;
            double core = Math.Exp(-((x * x) + (ey * ey)) / (2d * 0.55d * 0.55d));
            double ax = (ex - 1.1d) / (v.Aspect * 1.2d);
            double anvil = Math.Exp(-((ax * ax) + ((ey * ey) / 0.8d)) / (2d * 0.7d * 0.7d));
            acc.Add(env * 0.95d * core, 1.0d, 0.8d, 0.7d);
            acc.Add(env * 0.45d * anvil, 0.55d, 0.05d, 0.15d);
        }

        // ------------------------------------------------------------------
        // Convenience for gameplay code
        // ------------------------------------------------------------------

        public void EvaluateDirection(WeatherFrame f, WVec3 dir, out CloudWeatherSample sample)
        {
            WVec3 d = dir.Normalized;
            Evaluate(f, d.X, d.Y, d.Z, out sample);
        }
    }
}
