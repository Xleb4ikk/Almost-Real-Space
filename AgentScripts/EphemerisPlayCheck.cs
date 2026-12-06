using System;
using System.Globalization;
using System.Text;
using Galilego.Core;
using Galilego.Universe;
using UnityEngine;

// Play-mode probe: proves the running SimulationRunner attached the baked product to every
// body, that the product is the one evaluated (baked vs Kepler offset at 100 y differs),
// and that the whole 1024-year horizon evaluates without an exception.
//
//   unity command run_script --file AgentScripts/EphemerisPlayCheck.cs --entry EphemerisPlayCheck.Run
public static class EphemerisPlayCheck
{
    const double YearSeconds = 365d * 86400d;

    public static string Run()
    {
        SimulationRunner runner = UnityEngine.Object.FindAnyObjectByType<SimulationRunner>();
        if (runner == null)
        {
            throw new InvalidOperationException("SimulationRunner не найден в сцене Play.");
        }

        StarSystem sys = runner.SystemState;
        if (sys == null)
        {
            throw new InvalidOperationException("SimulationRunner.SystemState == null (домен ещё не собран?).");
        }

        var sb = new StringBuilder();
        sb.Append("playTime=").Append(runner.TimeSeconds.ToString("F3", CultureInfo.InvariantCulture))
          .Append(" s; bodies=").Append(sys.AllBodies.Count)
          .Append("; bakedEnd=").Append((sys.BakedEndSeconds() / YearSeconds).ToString("F3", CultureInfo.InvariantCulture)).Append(" y; ");
        string mismatch = sys.DescribeEphemerisRailMismatch();
        sb.Append("railMismatch=").Append(mismatch ?? "none").Append("; ");

        int baked = 0;
        int rail = 0;
        foreach (OrbitingBody body in sys.AllBodies)
        {
            if (body.Parent == null)
            {
                sb.Append("root=").Append(body.Name).Append(body.Baked == null ? "(no eph, ok)" : "(HAS eph!)").Append("; ");
                continue;
            }

            if (body.Baked == null)
            {
                rail++;
                sb.Append(body.Name).Append("=RAIL!; ");
                continue;
            }

            baked++;
            double t = body.Baked.EndSeconds * 0.5d;
            bool ok = body.Baked.TryEvaluate(t, out Vector3d p, out Vector3d v) && p.IsFinite && v.IsFinite;
            body.EvaluateKeplerOffset(100d * YearSeconds, out Vector3d railP, out _);
            body.Baked.TryEvaluate(100d * YearSeconds, out Vector3d bakedP, out _);
            double divergence = (bakedP - railP).Magnitude;
            sb.Append(body.Name)
              .Append(": segs=").Append(body.Baked.SegmentCount)
              .Append(" end=").Append((body.Baked.EndSeconds / YearSeconds).ToString("F3", CultureInfo.InvariantCulture)).Append(" y")
              .Append(" midFinite=").Append(ok)
              .Append(" baked-vs-rail@100y=").Append((divergence / 1e3d).ToString("F1", CultureInfo.InvariantCulture)).Append(" km; ");
        }

        // Full-horizon evaluation through the public body path, not just the raw file:
        // inside the product, and just past its end through the Keplerian continuation.
        double end = sys.BakedEndSeconds();
        string horizon = "";
        foreach (OrbitingBody body in sys.AllBodies)
        {
            if (body.Parent == null)
            {
                continue;
            }

            foreach (double years in new[] { 1d, 100d, 512d, 1023d })
            {
                double t = years * YearSeconds;
                body.EvaluateWorldState(t, out Vector3d p, out Vector3d v);
                if (!p.IsFinite || !v.IsFinite)
                {
                    horizon += body.Name + "@" + years.ToString("F0", CultureInfo.InvariantCulture) + "y NONFINITE; ";
                }
            }

            body.EvaluateWorldState(end - 0.25d, out Vector3d beforeEnd, out Vector3d beforeEndV);
            body.EvaluateWorldState(end + 0.25d, out Vector3d afterEnd, out Vector3d afterEndV);
            if (!beforeEnd.IsFinite || !beforeEndV.IsFinite || !afterEnd.IsFinite || !afterEndV.IsFinite)
            {
                horizon += body.Name + " boundary NONFINITE; ";
            }
        }

        sb.Append("baked=").Append(baked).Append(" rail=").Append(rail)
          .Append("; horizonSamples=").Append(horizon.Length == 0 ? "finite" : horizon)
          .Append("; gameTime=").Append(Time.time.ToString("F2", CultureInfo.InvariantCulture));
        return sb.ToString();
    }
}
