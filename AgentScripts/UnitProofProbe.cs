using System.Text;
using Galilego.Universe;
using UnityEngine;

/// <summary>
/// The SI chain that fixes the length unit: star (real R, km) + planet orbit (AU),
/// planet mass/radius -> surface gravity, spin -> centrifugal term.
/// Ephemeral probe (Play mode), no domain reload.
/// </summary>
public static class UnitProofProbe
{
    private const double AuKm = 149597870.7d;
    private const double G = 6.67430e-11d;
    private const double SunRadiusKm = 695700d;

    public static string Run()
    {
        var sb = new StringBuilder();
        var runner = Object.FindAnyObjectByType<SimulationRunner>();
        if (runner == null || runner.SystemState == null)
        {
            return "no runner/system";
        }

        var system = runner.SystemState;
        sb.Append("root: ").AppendLine(system.Root != null ? system.Root.Name : "null");

        for (int i = 0; i < system.AllBodies.Count; i++)
        {
            OrbitingBody b = system.AllBodies[i];
            double mu = b.StandardGravitationalParameter;
            double r = b.Radius;
            double g = r > 0d ? mu / (r * r) : 0d;
            double volume = (4d / 3d) * System.Math.PI * r * r * r;
            double density = volume > 0d ? b.Mass / volume : 0d;
            double omega = b.SpinAngularSpeed;
            double centrifugal = omega * omega * r;

            sb.Append("body ").Append(b.Name).AppendLine();
            sb.Append("  parent ").Append(b.Parent != null ? b.Parent.Name : "-").AppendLine();
            sb.Append("  mass ").Append(b.Mass.ToString("E4")).Append(" kg")
              .Append("  mu ").Append(mu.ToString("E4")).Append(" m3/s2")
              .Append("  R ").Append(r.ToString("F1")).AppendLine(" m");
            sb.Append("  => surface gravity mu/R^2 = ").Append(g.ToString("F4")).Append(" m/s2")
              .Append("   density = ").Append(density.ToString("F1")).AppendLine(" kg/m3");
            sb.Append("  semi-major axis ").Append(b.SemiMajorAxis.ToString("E4")).Append(" m = ")
              .Append((b.SemiMajorAxis / (AuKm * 1000d)).ToString("F5")).AppendLine(" AU");

            if (b.Parent != null && b.SemiMajorAxis > 0d && b.Parent.StandardGravitationalParameter > 0d)
            {
                double period = 2d * System.Math.PI
                    * System.Math.Sqrt(System.Math.Pow(b.SemiMajorAxis, 3d) / b.Parent.StandardGravitationalParameter);
                sb.Append("  Kepler period = ").Append((period / 86400d).ToString("F4")).AppendLine(" days");
            }

            sb.Append("  rotation period ").Append((b.RotationPeriodSeconds / 3600d).ToString("F4")).Append(" h")
              .Append("  equatorial centrifugal omega^2 R = ").Append(centrifugal.ToString("F4")).AppendLine(" m/s2");

            if (b.Parent == null)
            {
                sb.Append("  star radius = ").Append((r / 1000d).ToString("F1")).Append(" km = ")
                  .Append((r / 1000d / SunRadiusKm).ToString("F4")).AppendLine(" R_sun");
                if (b.Children.Count > 0)
                {
                    OrbitingBody first = b.Children[0];
                    double angular = 2d * System.Math.Atan(r / first.SemiMajorAxis) * Mathf.Rad2Deg;
                    sb.Append("  apparent diameter of the star from '").Append(first.Name).Append("' = ")
                      .Append(angular.ToString("F3")).AppendLine(" deg");
                }
            }
        }

        // The site's latitude, for the centrifugal term of the local weight.
        var site = Object.FindAnyObjectByType<SurfaceSite>();
        if (site != null)
        {
            sb.Append("site '").Append(site.name).Append("' lat ").Append(site.LatitudeDegrees.ToString("F4"))
              .Append(" deg, body ").Append(site.BodyState != null ? site.BodyState.Name : "null").AppendLine();
            if (site.BodyState != null)
            {
                OrbitingBody b = site.BodyState;
                double lat = site.LatitudeDegrees * Mathf.Deg2Rad;
                double omega = b.SpinAngularSpeed;
                double g = b.StandardGravitationalParameter / (b.Radius * b.Radius);
                double lift = omega * omega * b.Radius * System.Math.Cos(lat) * System.Math.Cos(lat);
                sb.Append("  local weight = g - omega^2 R cos^2(lat) = ")
                  .Append((g - lift).ToString("F4")).AppendLine(" m/s2");
            }
        }

        // The player's jump, as the in-game length+time measurement.
        sb.AppendLine("jump: v0 = 5 m/s -> apex h = v^2/(2g) = " +
                      (25d / (2d * 9.81d)).ToString("F3") + " m, airtime = " +
                      (2d * 5d / 9.81d).ToString("F3") + " s (if g = 9.81)");

        Debug.Log("[UnitProofProbe]\n" + sb);
        return sb.ToString();
    }
}
