using System;
using System.Collections.Generic;
using Galilego.Universe;

namespace Galilego.Stand
{
    /// <summary>
    /// The Gravity Stand's bake configuration and per-body Chebyshev segment rule.
    ///
    /// Chebyshev degree 12 over a full or half period is fine for near-circular
    /// orbits but NOT for eccentric ones: a degree-12 interpolant of a Kepler
    /// ellipse over half a period at e = 0.2 (Mercury) is kilometres off, and
    /// Nereid (e = 0.76) needs ~2% of its period per segment. The rule below keeps
    /// interpolation error at (sub-)metre level: the segment is a fraction
    /// f(e)*P of the body's own period plus, for parents, 0.85 of the shortest
    /// descendant period (the Moon/Mimas wobble in the planet's barycentric path).
    /// </summary>
    public static class GravityStandEphemerisPlan
    {
        public const int DefaultDegree = 12;
        public const double DefaultPhasePerStep = 0.08d;
        public const double DefaultMaxStepSeconds = 900d;
        public const double DefaultQuantBudgetMeters = 1d;
        public const double MinSegmentSeconds = 0.05d * 86400d;
        public const double MaxSegmentSeconds = 64d * 86400d;
        public const double ChildWobbleFactor = 0.85d;

        public static double FractionForEccentricity(double e)
        {
            if (e < 0.03d) return 0.5d;
            if (e < 0.06d) return 0.3d;
            if (e < 0.12d) return 0.25d;
            if (e < 0.25d) return 0.2d;
            if (e < 0.40d) return 0.1d;
            if (e < 0.55d) return 0.06d;
            if (e < 0.70d) return 0.03d;
            if (e < 0.80d) return 0.02d;
            if (e < 0.90d) return 0.007d;
            return 0.0015d;
        }

        /// <summary>Segment length (seconds) per non-root body, keyed by body name.</summary>
        public static Dictionary<string, double> ComputeSegmentLengths(SolarSystemDataset data, SolarSystem100Build build)
        {
            int n = data.Count;
            bool[] hasChild = new bool[n];
            double[] subtreeMinPeriod = new double[n];
            for (int i = 0; i < n; i++)
            {
                subtreeMinPeriod[i] = double.PositiveInfinity;
            }

            for (int i = 0; i < n; i++)
            {
                double p = build.OrbitalPeriodSeconds[i];
                int k = i;
                while (k >= 0)
                {
                    if (p > 0d && p < subtreeMinPeriod[k])
                    {
                        subtreeMinPeriod[k] = p;
                    }

                    if (k != i)
                    {
                        hasChild[k] = true;
                    }

                    k = data.bodies[k].parentIndex;
                }
            }

            var result = new Dictionary<string, double>(StringComparer.Ordinal);
            for (int i = 0; i < n; i++)
            {
                if (data.bodies[i].parentIndex < 0)
                {
                    continue;
                }

                double period = build.OrbitalPeriodSeconds[i];
                double e = build.Eccentricity[i];
                double seg = FractionForEccentricity(e) * period;
                if (hasChild[i] && !double.IsInfinity(subtreeMinPeriod[i]))
                {
                    double wobble = ChildWobbleFactor * subtreeMinPeriod[i];
                    if (wobble < seg)
                    {
                        seg = wobble;
                    }
                }

                if (seg > MaxSegmentSeconds)
                {
                    seg = MaxSegmentSeconds;
                }

                if (seg < MinSegmentSeconds)
                {
                    seg = MinSegmentSeconds;
                }

                result[data.bodies[i].name] = seg;
            }

            return result;
        }

        public static Func<OrbitingBody, double> CreateSegmentSelector(SolarSystemDataset data, SolarSystem100Build build)
        {
            Dictionary<string, double> table = ComputeSegmentLengths(data, build);
            return body =>
            {
                if (body == null)
                {
                    return 32d * 86400d;
                }

                if (table.TryGetValue(body.Name, out double seg))
                {
                    return seg;
                }

                return 32d * 86400d;
            };
        }
    }
}
