using System;
using System.Collections.Generic;
using System.IO;
using Galilego.Core;
using Galilego.Universe;

namespace Galilego.Stand
{
    /// <summary>
    /// Official NASA/JPL Horizons DE441 reference grid loaded from nasa_reference.bin
    /// (magic GSNASA01): 81 yearly epochs 1970-01-01 .. 2050-01-01, heliocentric
    /// ecliptic J2000 positions/velocities for the same 100 bodies, reconstructed
    /// planet centres consistent with DE441 system barycentres.
    /// </summary>
    public sealed class GravityStandNasaReference
    {
        public int BodyCount;
        public int EpochCount;
        public double[] EpochTdbJd;
        public double[] States; // [epoch][body][6]: x,y,z (m), vx,vy,vz (m/s), heliocentric

        public static GravityStandNasaReference Load(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("Нет файла эталона NASA: " + path);
            }

            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var br = new BinaryReader(fs))
            {
                byte[] magic = br.ReadBytes(8);
                string magicText = System.Text.Encoding.ASCII.GetString(magic);
                if (magicText != "GSNASA01")
                {
                    throw new InvalidDataException("Неверный формат эталона NASA: " + magicText);
                }

                int version = br.ReadInt32();
                if (version != 1)
                {
                    throw new InvalidDataException("Неподдерживаемая версия эталона NASA: " + version);
                }

                var r = new GravityStandNasaReference
                {
                    BodyCount = br.ReadInt32(),
                    EpochCount = br.ReadInt32()
                };
                r.EpochTdbJd = new double[r.EpochCount];
                for (int i = 0; i < r.EpochCount; i++)
                {
                    r.EpochTdbJd[i] = br.ReadDouble();
                }

                int total = r.EpochCount * r.BodyCount * 6;
                r.States = new double[total];
                for (int i = 0; i < total; i++)
                {
                    r.States[i] = br.ReadDouble();
                }

                return r;
            }
        }

        public void GetHeliocentric(int epoch, int bodyIndex, out Vector3d position, out Vector3d velocity)
        {
            int o = ((epoch * BodyCount) + bodyIndex) * 6;
            position = new Vector3d(States[o], States[o + 1], States[o + 2]);
            velocity = new Vector3d(States[o + 3], States[o + 4], States[o + 5]);
        }
    }

    /// <summary>Residuals of the stand ephemeris against the NASA reference at one reference epoch.</summary>
    public sealed class GravityStandNasaComparisonEpoch
    {
        public int EpochIndex;
        public double SecondsFromEpoch;
        public double Years;
        public string UtcDate;
        public double[] BodyPosKm;   // per dataset body index
        public double[] BodyVelMps;  // per dataset body index
        public double[] BaryPosKm;   // [Earth, Jupiter, Saturn, Uranus, Neptune]
        public double[] BaryVelMps;  // same order
        public Vector3d[] ModelPos;  // per dataset body index, heliocentric m (program output)
        public Vector3d[] ModelVel;  // heliocentric m/s
        public Vector3d[] RefPos;    // NASA DE441 heliocentric m
        public Vector3d[] RefVel;    // NASA DE441 heliocentric m/s
        public Vector3d[] BaryModelPos; // mass-weighted barycentre, heliocentric m
        public Vector3d[] BaryModelVel;
        public Vector3d[] BaryRefPos;   // NASA DE441 barycentre
        public Vector3d[] BaryRefVel;
    }

    public sealed class GravityStandNasaComparison
    {
        public GravityStandNasaReference Reference;
        public List<GravityStandNasaComparisonEpoch> Epochs = new List<GravityStandNasaComparisonEpoch>();
        public int[] BaryPlanetIndex; // dataset indices for Earth, Jupiter, Saturn, Uranus, Neptune
        public static readonly string[] BaryNames = { "Земля", "Юпитер", "Сатурн", "Уран", "Нептун" };

        public static GravityStandNasaComparison Compute(
            SolarSystemDataset data,
            StarSystem system,
            GravityStandNasaReference reference,
            double spanSeconds,
            GravityStandClock clock)
        {
            var result = new GravityStandNasaComparison { Reference = reference };
            if (data == null || system == null || reference == null)
            {
                return result;
            }

            int n = data.Count;
            if (reference.BodyCount != n)
            {
                throw new InvalidOperationException("NASA-эталон содержит " + reference.BodyCount + " тел, датасет — " + n);
            }

            result.BaryPlanetIndex = new int[5];
            string[] baryPlanets = { "Earth", "Jupiter", "Saturn", "Uranus", "Neptune" };
            for (int k = 0; k < 5; k++)
            {
                result.BaryPlanetIndex[k] = data.FindIndex(baryPlanets[k]);
            }

            var byRank = new OrbitingBody[n];
            var byName = new Dictionary<string, OrbitingBody>(StringComparer.Ordinal);
            foreach (OrbitingBody b in system.AllBodies)
            {
                byName[b.Name] = b;
            }

            for (int i = 0; i < n; i++)
            {
                byName.TryGetValue(data.bodies[i].name, out byRank[i]);
            }

            var oursPos = new Vector3d[n];
            var oursVel = new Vector3d[n];
            var refPos = new Vector3d[n];
            var refVel = new Vector3d[n];

            for (int e = 0; e < reference.EpochCount; e++)
            {
                double t = (reference.EpochTdbJd[e] - data.epochTdbJd) * 86400d;
                if (t < -1d || t > spanSeconds + 1d)
                {
                    continue;
                }

                for (int i = 0; i < n; i++)
                {
                    OrbitingBody body = byRank[i];
                    if (body == null)
                    {
                        oursPos[i] = Vector3d.Zero;
                        oursVel[i] = Vector3d.Zero;
                    }
                    else
                    {
                        body.EvaluateWorldState(t, out oursPos[i], out oursVel[i]);
                    }

                    reference.GetHeliocentric(e, i, out refPos[i], out refVel[i]);
                }

                var row = new GravityStandNasaComparisonEpoch
                {
                    EpochIndex = e,
                    SecondsFromEpoch = t,
                    Years = t / (365d * 86400d),
                    UtcDate = clock != null ? clock.FormatUtcDate(t) : ("эпоха " + e),
                    BodyPosKm = new double[n],
                    BodyVelMps = new double[n],
                    BaryPosKm = new double[5],
                    BaryVelMps = new double[5],
                    ModelPos = (Vector3d[])oursPos.Clone(),
                    ModelVel = (Vector3d[])oursVel.Clone(),
                    RefPos = (Vector3d[])refPos.Clone(),
                    RefVel = (Vector3d[])refVel.Clone(),
                    BaryModelPos = new Vector3d[5],
                    BaryModelVel = new Vector3d[5],
                    BaryRefPos = new Vector3d[5],
                    BaryRefVel = new Vector3d[5]
                };

                for (int i = 0; i < n; i++)
                {
                    Vector3d dp = oursPos[i] - refPos[i];
                    Vector3d dv = oursVel[i] - refVel[i];
                    row.BodyPosKm[i] = dp.Magnitude / 1000d;
                    row.BodyVelMps[i] = dv.Magnitude;
                }

                for (int k = 0; k < 5; k++)
                {
                    int pidx = result.BaryPlanetIndex[k];
                    if (pidx < 0)
                    {
                        row.BaryPosKm[k] = double.NaN;
                        row.BaryVelMps[k] = double.NaN;
                        continue;
                    }

                    double wSum = 0d;
                    Vector3d oursBary = Vector3d.Zero;
                    Vector3d refBary = Vector3d.Zero;
                    Vector3d oursVelBary = Vector3d.Zero;
                    Vector3d refVelBary = Vector3d.Zero;
                    for (int i = 0; i < n; i++)
                    {
                        SolarBodyRecord rec = data.bodies[i];
                        if (rec.parentIndex != pidx)
                        {
                            continue;
                        }

                        double w = rec.gmM3S2;
                        oursBary += oursPos[i] * w;
                        refBary += refPos[i] * w;
                        oursVelBary += oursVel[i] * w;
                        refVelBary += refVel[i] * w;
                        wSum += w;
                    }

                    double pw = data.bodies[pidx].gmM3S2;
                    oursBary += oursPos[pidx] * pw;
                    refBary += refPos[pidx] * pw;
                    oursVelBary += oursVel[pidx] * pw;
                    refVelBary += refVel[pidx] * pw;
                    wSum += pw;
                    if (wSum > 0d)
                    {
                        oursBary *= 1d / wSum;
                        refBary *= 1d / wSum;
                        oursVelBary *= 1d / wSum;
                        refVelBary *= 1d / wSum;
                    }

                    row.BaryModelPos[k] = oursBary;
                    row.BaryModelVel[k] = oursVelBary;
                    row.BaryRefPos[k] = refBary;
                    row.BaryRefVel[k] = refVelBary;
                    row.BaryPosKm[k] = (oursBary - refBary).Magnitude / 1000d;
                    row.BaryVelMps[k] = (oursVelBary - refVelBary).Magnitude;
                }

                result.Epochs.Add(row);
            }

            return result;
        }
    }
}
