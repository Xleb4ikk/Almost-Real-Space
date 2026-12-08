using System.Collections;
using System.Reflection;
using System.Text;
using Galilego.Building;
using UnityEngine;

/// <summary>
/// Where the live camera sits relative to the placed hull ring, and what part of the
/// ring it should see. Ephemeral probe (Play mode), no domain reload.
/// </summary>
public static class LiveRingViewProbe
{
    public static string Run()
    {
        var sb = new StringBuilder();
        var builder = Object.FindAnyObjectByType<SpacecraftBuilder>();
        var partsField = typeof(SpacecraftBuilder).GetField(
            "parts", BindingFlags.NonPublic | BindingFlags.Instance);
        var parts = partsField != null ? partsField.GetValue(builder) as IList : null;
        Camera cam = Camera.main;
        if (parts == null || cam == null)
        {
            return "no parts or camera";
        }

        Galilego.Building.LaunchPadZone zone = builder.Zone;
        Vector3 eyeSite = zone.RenderToSite(cam.transform.position);
        sb.Append("eye (site) = ").Append(eyeSite.ToString("F3"))
          .Append("  fov = ").Append(cam.fieldOfView.ToString("F1")).AppendLine();

        for (int i = 0; i < parts.Count; i++)
        {
            var part = parts[i] as PlacedPart;
            if (part == null || !PartCatalog.IsHullRing(part.Kind))
            {
                continue;
            }

            Vector3 baseCenter = part.Pivot + new Vector3(0f, part.Metrics.Bottom, 0f);
            Vector3 topCenter = part.Pivot + new Vector3(0f, part.Metrics.Top, 0f);
            float dx = eyeSite.x - baseCenter.x;
            float dz = eyeSite.z - baseCenter.z;
            float radial = Mathf.Sqrt((dx * dx) + (dz * dz));
            float eyeAboveBottom = eyeSite.y - baseCenter.y;
            float eyeAboveTop = eyeSite.y - topCenter.y;

            sb.Append("ring ").Append(i).Append(": Ø ").Append((part.Metrics.Radius * 2f).ToString("F2"))
              .Append(" x H ").Append(part.Metrics.Height.ToString("F2"))
              .Append("  bottom y ").Append(baseCenter.y.ToString("F2"))
              .Append("  top y ").Append(topCenter.y.ToString("F2")).AppendLine();
            sb.Append("  eye radial distance from axis = ").Append(radial.ToString("F2"))
              .Append(" m; eye above bottom = ").Append(eyeAboveBottom.ToString("F2"))
              .Append(" m; eye above top = ").Append(eyeAboveTop.ToString("F2")).AppendLine();
            sb.Append("  inside bore = ").Append(radial < part.Metrics.Radius - 0.128f).AppendLine();

            // Angles from the eye to the near rim, the far rim and the bore's near edge.
            float near = Mathf.Max(0.01f, part.Metrics.Radius - radial);
            float far = part.Metrics.Radius + radial;
            sb.Append("  rim angle (top edge, near side) = ")
              .Append((Mathf.Atan2(topCenter.y - eyeSite.y, near) * Mathf.Rad2Deg).ToString("F1"))
              .Append(" deg above the horizon; far side = ")
              .Append((Mathf.Atan2(topCenter.y - eyeSite.y, far) * Mathf.Rad2Deg).ToString("F1"))
              .AppendLine(" deg");
            sb.Append("  pad through the bore, far edge angle = ")
              .Append((Mathf.Atan2(baseCenter.y - eyeSite.y, far) * Mathf.Rad2Deg).ToString("F1"))
              .AppendLine(" deg (negative = below the horizon)");
        }

        // The ship: what is above the ring, for a familiar reference.
        sb.AppendLine("stack parts:");
        for (int i = 0; i < parts.Count; i++)
        {
            var part = parts[i] as PlacedPart;
            if (part == null)
            {
                continue;
            }

            sb.Append("  ").Append(part.Kind).Append(" Ø ").Append((part.Metrics.Radius * 2f).ToString("F2"))
              .Append(" x H ").Append(part.Metrics.Height.ToString("F2"))
              .Append(" pivot.y ").Append(part.Pivot.y.ToString("F2")).AppendLine();
        }

        Debug.Log("[LiveRingViewProbe]\n" + sb);
        return sb.ToString();
    }
}
