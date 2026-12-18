using System;
using System.Collections.Generic;
using Galilego.Core;

namespace Galilego.Stand
{
    /// <summary>One barycentric state sample (metres, metres/second, ecliptic J2000).</summary>
    [Serializable]
    public sealed class SolarState
    {
        public double tdbJd;
        public double[] p;
        public double[] v;
    }

    /// <summary>Reference state used to validate the stand ephemeris against JPL Horizons.</summary>
    [Serializable]
    public sealed class SolarCheckState
    {
        public double tdbJd;
        public string utc;
        public string label;
        public double[] p;
        public double[] v;
    }

    /// <summary>One body of the 100-body real Solar System dataset (JSON populated).</summary>
    [Serializable]
    public sealed class SolarBodyRecord
    {
        public int rank;
        public string name;
        public string kind;
        public string parent;
        public int parentIndex;
        public string horizonsId;
        public string wikiRaw;
        public string wikiType;
        public double radiusKm;
        public double radiusMeters;
        public double gmKm3S2;
        public double gmM3S2;
        public string gmSource;
        public double massKg;
        /// <summary>Unnormalized zonal harmonics at j2ReferenceRadiusMeters (0 = point mass).</summary>
        public double j2;
        public double j4;
        public double j6;
        /// <summary>Unnormalized sectorial C22 at j2ReferenceRadiusMeters (0 = not modelled).</summary>
        public double c22;
        public double j2ReferenceRadiusMeters;
        /// <summary>Unit north-pole / spin-axis vector in ecliptic J2000 (x,y,z).</summary>
        public double[] polarAxisEcliptic;
        public string oblatenessSource;
        public string poleSource;
        public SolarState stateEpoch;
        public SolarCheckState[] checks;
    }

    /// <summary>Root object of Assets/StreamingAssets/GravityStand/solar100_1976.json.</summary>
    [Serializable]
    public sealed class SolarSystemDataset
    {
        public int schema;
        public string title;
        public string epochUtc;
        public double epochTdbJd;
        public string timeScaleNote;
        public string frame;
        public string units;
        public string source;
        public string[] notes;
        public SolarCheckState[] checkEpochs;
        public SolarBodyRecord[] bodies;

        public int Count => bodies == null ? 0 : bodies.Length;

        public int FindIndex(string name)
        {
            if (bodies == null)
            {
                return -1;
            }

            for (int i = 0; i < bodies.Length; i++)
            {
                if (string.Equals(bodies[i].name, name, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return -1;
        }

        public GravityStandClock CreateClock()
        {
            return new GravityStandClock(epochUtc, epochTdbJd);
        }

        /// <summary>Heliocentric (Sun-centre) target state at the epoch from the barycentric JPL vectors.</summary>
        public void GetHeliocentricEpochState(int index, out Vector3d position, out Vector3d velocity)
        {
            int sun = FindIndex("Sun");
            SolarBodyRecord body = bodies[index];
            SolarBodyRecord center = bodies[sun < 0 ? 0 : sun];
            position = new Vector3d(
                body.stateEpoch.p[0] - center.stateEpoch.p[0],
                body.stateEpoch.p[1] - center.stateEpoch.p[1],
                body.stateEpoch.p[2] - center.stateEpoch.p[2]);
            velocity = new Vector3d(
                body.stateEpoch.v[0] - center.stateEpoch.v[0],
                body.stateEpoch.v[1] - center.stateEpoch.v[1],
                body.stateEpoch.v[2] - center.stateEpoch.v[2]);
        }

        public void Validate()
        {
            if (bodies == null || bodies.Length == 0)
            {
                throw new InvalidOperationException("Датасет солнечной системы пуст.");
            }

            var names = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < bodies.Length; i++)
            {
                SolarBodyRecord b = bodies[i];
                if (b == null || string.IsNullOrEmpty(b.name))
                {
                    throw new InvalidOperationException("Тело #" + i + " без имени.");
                }

                if (!names.Add(b.name))
                {
                    throw new InvalidOperationException("Дубликат имени тела в датасете: " + b.name);
                }

                if (b.stateEpoch == null || b.stateEpoch.p == null || b.stateEpoch.p.Length != 3
                    || b.stateEpoch.v == null || b.stateEpoch.v.Length != 3)
                {
                    throw new InvalidOperationException("Тело " + b.name + ": нет начального вектора состояния.");
                }

                if (!(b.gmM3S2 > 0d) || !(b.radiusMeters > 0d))
                {
                    throw new InvalidOperationException("Тело " + b.name + ": μ или радиус не положительны.");
                }

                if (!double.IsFinite(b.j2) || !double.IsFinite(b.j4) || !double.IsFinite(b.j6)
                    || !double.IsFinite(b.c22))
                {
                    throw new InvalidOperationException("Тело " + b.name + ": некорректные гармоники J2/J4/J6/C22.");
                }

                if (b.j2ReferenceRadiusMeters < 0d || !double.IsFinite(b.j2ReferenceRadiusMeters))
                {
                    throw new InvalidOperationException("Тело " + b.name + ": некорректный j2ReferenceRadiusMeters.");
                }

                if (b.polarAxisEcliptic != null)
                {
                    if (b.polarAxisEcliptic.Length != 3)
                    {
                        throw new InvalidOperationException("Тело " + b.name + ": polarAxisEcliptic обязан содержать 3 компоненты.");
                    }

                    double ax = b.polarAxisEcliptic[0];
                    double ay = b.polarAxisEcliptic[1];
                    double az = b.polarAxisEcliptic[2];
                    if (!double.IsFinite(ax) || !double.IsFinite(ay) || !double.IsFinite(az)
                        || !((ax * ax) + (ay * ay) + (az * az) > 0d))
                    {
                        throw new InvalidOperationException("Тело " + b.name + ": polarAxisEcliptic вырожден или не конечен.");
                    }
                }

                if (b.parentIndex >= bodies.Length || b.parentIndex == i)
                {
                    throw new InvalidOperationException("Тело " + b.name + ": некорректный parentIndex " + b.parentIndex);
                }
            }

            int rootCount = 0;
            for (int i = 0; i < bodies.Length; i++)
            {
                if (bodies[i].parentIndex < 0)
                {
                    rootCount++;
                }
                else if (bodies[bodies[i].parentIndex].parentIndex >= 0)
                {
                    // deeper hierarchy (moons) is allowed; nothing to do
                }
            }

            if (rootCount != 1)
            {
                throw new InvalidOperationException("В датасете обязан быть ровно один корень (Солнце), найдено " + rootCount + ".");
            }
        }
    }
}
