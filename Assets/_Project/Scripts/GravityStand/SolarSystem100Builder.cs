using System;
using System.Collections.Generic;
using System.Globalization;
using Galilego.Core;
using Galilego.Universe;

namespace Galilego.Stand
{
    /// <summary>
    /// Builds the game's <see cref="StarSystem"/> from the 100-body JPL epoch states.
    ///
    /// The ephemeris baker (<see cref="EphemerisBaker"/>) takes the Keplerian rails at
    /// t=0 and then applies its rigid-subtree barycentric correction before the n-body
    /// run. To make the integrated initial state equal the JPL body-centre states R_i,
    /// the rails must be Jacobi coordinates: every body's local rail offset is its
    /// SUBTREE BARYCENTRE B_i minus its parent's centre R_parent. The baker's correction
    /// then produces p_i = R_i (up to one common translation, which gravity cannot see).
    ///
    /// Everything here is pure C# (no UnityEngine) so the console probe and the Unity
    /// stand run the exact same construction.
    /// </summary>
    public sealed class SolarSystem100Build
    {
        public SolarSystemDataset Dataset;
        public SystemBlueprint Blueprint;
        public double[] SubtreeMu;
        public double[] SemiMajorAxisMeters;
        public double[] Eccentricity;
        public double[] OrbitalPeriodSeconds;
        public double MaxRailRoundTripErrorMeters;
        public double MaxRailRoundTripErrorMps;
        public string[] RailWarnings;

        public StarSystem BuildSystem()
        {
            return Blueprint.Build(StarSystemValidationMode.RealSolarSystemStand);
        }
    }

    public static class SolarSystem100Builder
    {
        public static SolarSystem100Build Build(SolarSystemDataset data)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            data.Validate();
            SolarBodyRecord[] bodies = data.bodies;
            int n = bodies.Length;
            int root = -1;
            for (int i = 0; i < n; i++)
            {
                if (bodies[i].parentIndex < 0)
                {
                    root = i;
                    break;
                }
            }

            double[] mu = new double[n];
            double[][] r = new double[n][];
            double[][] v = new double[n][];
            for (int i = 0; i < n; i++)
            {
                mu[i] = bodies[i].gmM3S2;
                r[i] = bodies[i].stateEpoch.p;
                v[i] = bodies[i].stateEpoch.v;
            }

            // Subtree mass and barycentre (mass weights = μ weights).
            double[] mSub = new double[n];
            double[][] bNumPos = new double[n][];
            double[][] bNumVel = new double[n][];
            for (int i = 0; i < n; i++)
            {
                mSub[i] = mu[i];
                bNumPos[i] = new double[] { mu[i] * r[i][0], mu[i] * r[i][1], mu[i] * r[i][2] };
                bNumVel[i] = new double[] { mu[i] * v[i][0], mu[i] * v[i][1], mu[i] * v[i][2] };
            }

            // Parents always have a lower rank than children in this dataset; assert it,
            // then accumulate leaf-first.
            for (int i = 0; i < n; i++)
            {
                int p = bodies[i].parentIndex;
                if (p >= 0 && p >= i)
                {
                    throw new InvalidOperationException(
                        "Родитель тела " + bodies[i].name + " должен идти раньше него в датасете (parentIndex=" + p + ", i=" + i + ").");
                }
            }

            for (int i = n - 1; i >= 1; i--)
            {
                int p = bodies[i].parentIndex;
                if (p < 0)
                {
                    continue;
                }

                mSub[p] += mSub[i];
                for (int k = 0; k < 3; k++)
                {
                    bNumPos[p][k] += bNumPos[i][k];
                    bNumVel[p][k] += bNumVel[i][k];
                }
            }

            double[][] baryPos = new double[n][];
            double[][] baryVel = new double[n][];
            for (int i = 0; i < n; i++)
            {
                baryPos[i] = new double[] { bNumPos[i][0] / mSub[i], bNumPos[i][1] / mSub[i], bNumPos[i][2] / mSub[i] };
                baryVel[i] = new double[] { bNumVel[i][0] / mSub[i], bNumVel[i][1] / mSub[i], bNumVel[i][2] / mSub[i] };
            }

            var blueprint = new SystemBlueprint();
            var semiMajor = new double[n];
            var ecc = new double[n];
            var period = new double[n];
            var warnings = new List<string>();
            double maxPosErr = 0d;
            double maxVelErr = 0d;

            for (int i = 0; i < n; i++)
            {
                SolarBodyRecord rec = bodies[i];
                var bp = new BodyBlueprint
                {
                    Name = rec.name,
                    StandardGravitationalParameter = rec.gmM3S2,
                    Radius = rec.radiusMeters,
                    J2 = rec.j2,
                    J4 = rec.j4,
                    J6 = rec.j6,
                    C22 = rec.c22,
                    J2ReferenceRadius = rec.j2ReferenceRadiusMeters > 0d ? rec.j2ReferenceRadiusMeters : rec.radiusMeters,
                    De441SmallBodySolution = rec.kind == "asteroid" || rec.kind == "tno"
                        || (rec.kind == "dwarf" && rec.name != "Pluto"),
                    De441CollapseSatelliteSystem = (rec.kind == "planet" && rec.name != "Earth")
                        || rec.name == "Pluto",
                    ParentIndex = rec.parentIndex,
                    EpochTimeSeconds = 0d
                };

                if (rec.polarAxisEcliptic != null && rec.polarAxisEcliptic.Length == 3)
                {
                    double px = rec.polarAxisEcliptic[0];
                    double py = rec.polarAxisEcliptic[1];
                    double pz = rec.polarAxisEcliptic[2];
                    double pn = Math.Sqrt((px * px) + (py * py) + (pz * pz));
                    if (pn > 0d)
                    {
                        bp.NorthPoleX = px / pn;
                        bp.NorthPoleY = py / pn;
                        bp.NorthPoleZ = pz / pn;
                    }
                    else
                    {
                        bp.NorthPoleX = 0d;
                        bp.NorthPoleY = 0d;
                        bp.NorthPoleZ = 1d;
                    }
                }
                else
                {
                    // Physical convention of OrbitingBody: +Z is the north pole in the
                    // astrodynamics frame. Old BodyBlueprint default (0,1,0) is not used
                    // for bodies without a dataset pole.
                    bp.NorthPoleX = 0d;
                    bp.NorthPoleY = 0d;
                    bp.NorthPoleZ = 1d;
                }

                if (rec.parentIndex >= 0)
                {
                    int p = rec.parentIndex;
                    // Jacobi rail: subtree barycentre B_i relative to the parent's centre R_parent.
                    double ox = baryPos[i][0] - r[p][0];
                    double oy = baryPos[i][1] - r[p][1];
                    double oz = baryPos[i][2] - r[p][2];
                    double ovx = baryVel[i][0] - v[p][0];
                    double ovy = baryVel[i][1] - v[p][1];
                    double ovz = baryVel[i][2] - v[p][2];

                    double muLocal = mu[p] + mSub[i];
                    var relPos = new Vector3d(ox, oy, oz);
                    var relVel = new Vector3d(ovx, ovy, ovz);
                    OrbitalElements el = OrbitalElements.FromState(relPos, relVel, muLocal);
                    if (!el.IsValid || !el.IsBound || double.IsNaN(el.MeanAnomalyDegrees)
                        || double.IsNaN(el.SemiMajorAxis) || double.IsInfinity(el.SemiMajorAxis))
                    {
                        throw new InvalidOperationException(
                            "Тело " + rec.name + ": не удалось построить кеплерову рельсу из состояния (a=" + el.SemiMajorAxis +
                            ", e=" + el.Eccentricity + ", valid=" + el.IsValid + ", bound=" + el.IsBound + ").");
                    }

                    bp.SemiMajorAxis = el.SemiMajorAxis;
                    bp.Eccentricity = el.Eccentricity;
                    bp.InclinationDegrees = el.InclinationDegrees;
                    bp.LongitudeOfAscendingNodeDegrees = el.LongitudeOfAscendingNodeDegrees;
                    bp.ArgumentOfPeriapsisDegrees = el.ArgumentOfPeriapsisDegrees;
                    bp.MeanAnomalyAtEpochDegrees = el.MeanAnomalyDegrees;
                    semiMajor[i] = el.SemiMajorAxis;
                    ecc[i] = el.Eccentricity;
                    period[i] = el.OrbitalPeriodSeconds;

                    // Verify the game's own Kepler rail reproduces the initial state.
                    OrbitingBody tmpChild = MakeBodyForRail(bp);
                    tmpChild.StandardGravitationalParameter = mSub[i]; // rail μ uses the subtree mass
                    OrbitingBody tmpParent = MakeBodyForRail(new BodyBlueprint
                    {
                        Name = "tmpParent",
                        StandardGravitationalParameter = mu[p],
                        Radius = rec.radiusMeters
                    });
                    tmpChild.Parent = tmpParent;
                    tmpChild.EvaluateKeplerOffset(0d, out Vector3d backPos, out Vector3d backVel);
                    double pe = (backPos - relPos).Magnitude;
                    double ve = (backVel - relVel).Magnitude;
                    if (pe > maxPosErr)
                    {
                        maxPosErr = pe;
                    }

                    if (ve > maxVelErr)
                    {
                        maxVelErr = ve;
                    }

                    if (pe > 1e-2d || ve > 1e-7d)
                    {
                        warnings.Add(string.Format(
                            CultureInfo.InvariantCulture,
                            "{0}: rail round-trip Δr={1:E3} м, Δv={2:E3} м/с (e={3:F6}, i={4:F2}°, a={5:F4} а.е.)",
                            rec.name, pe, ve, el.Eccentricity, el.InclinationDegrees, el.SemiMajorAxis / 1.495978707e11));
                    }
                }

                blueprint.Bodies.Add(bp);
            }

            return new SolarSystem100Build
            {
                Dataset = data,
                Blueprint = blueprint,
                SubtreeMu = mSub,
                SemiMajorAxisMeters = semiMajor,
                Eccentricity = ecc,
                OrbitalPeriodSeconds = period,
                MaxRailRoundTripErrorMeters = maxPosErr,
                MaxRailRoundTripErrorMps = maxVelErr,
                RailWarnings = warnings.ToArray()
            };
        }

        private static OrbitingBody MakeBodyForRail(BodyBlueprint bp)
        {
            return new OrbitingBody
            {
                Name = bp.Name,
                StandardGravitationalParameter = bp.StandardGravitationalParameter,
                Radius = bp.Radius,
                J2 = bp.J2,
                J4 = bp.J4,
                J6 = bp.J6,
                C22 = bp.C22,
                J2ReferenceRadius = bp.J2ReferenceRadius,
                NorthPoleDirection = new Vector3d(bp.NorthPoleX, bp.NorthPoleY, bp.NorthPoleZ),
                SemiMajorAxis = bp.SemiMajorAxis,
                Eccentricity = bp.Eccentricity,
                InclinationDegrees = bp.InclinationDegrees,
                LongitudeOfAscendingNodeDegrees = bp.LongitudeOfAscendingNodeDegrees,
                ArgumentOfPeriapsisDegrees = bp.ArgumentOfPeriapsisDegrees,
                MeanAnomalyAtEpochDegrees = bp.MeanAnomalyAtEpochDegrees,
                EpochTimeSeconds = bp.EpochTimeSeconds
            };
        }
    }
}
