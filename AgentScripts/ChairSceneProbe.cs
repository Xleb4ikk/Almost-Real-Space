using System.Text;
using Galilego.Building;
using UnityEngine;

/// <summary>
/// Read-only dump of the live build: every part with its metrics and parent,
/// the player eye in site space, and the chair clearance each ring offers.
/// </summary>
public static class ChairSceneProbe
{
    public static string Dump()
    {
        SpacecraftBuilder builder = Object.FindAnyObjectByType<SpacecraftBuilder>();
        if (builder == null)
        {
            return "no builder";
        }

        var sb = new StringBuilder();
        sb.AppendLine("zone=" + (builder.Zone != null ? builder.Zone.name : "null"));

        var parts = builder.Parts;
        sb.AppendLine("parts=" + parts.Count);
        for (int i = 0; i < parts.Count; i++)
        {
            PlacedPart p = parts[i];
            sb.Append(i).Append(' ').Append(p.Kind)
              .Append(" parent=").Append(p.ParentIndex)
              .Append(" pivot=").Append(p.Pivot.ToString("F3"))
              .Append(" R=").Append(p.Metrics.Radius.ToString("F3"))
              .Append(" Rt=").Append(p.Metrics.TopRadius.ToString("F3"))
              .Append(" H=").Append(p.Metrics.Height.ToString("F3"))
              .Append(" bot=").Append(p.Metrics.Bottom.ToString("F3"))
              .Append(" top=").Append(p.Metrics.Top.ToString("F3"))
              .Append(" radial=").Append(p.Radial)
              .Append(" arc=").Append(p.ShelfArc.ToString("F3"))
              .Append(" depth=").Append(p.ShelfDepth.ToString("F3"))
              .Append(" shelfAngle=").Append(p.ShelfAngle.ToString("F3"))
              .Append(" hole=").Append(p.FloorHole.ToString("F3"))
              .Append(" topOcc=").Append(p.TopOccupied)
              .AppendLine();
        }

        Camera camera = Camera.main;
        if (camera != null && builder.Zone != null)
        {
            Vector3 eye = builder.Zone.RenderToSite(camera.transform.position);
            Vector3 fwd = builder.Zone.transform.InverseTransformDirection(camera.transform.forward);
            sb.AppendLine("eyeSite=" + eye.ToString("F3") + " fwd=" + fwd.ToString("F3"));
        }

        // Clearance each hull ring offers above each of its own floors.
        for (int i = 0; i < parts.Count; i++)
        {
            PlacedPart ring = parts[i];
            if (!PartCatalog.IsHullRing(ring.Kind))
            {
                continue;
            }

            float baseY = ring.Pivot.y + ring.Metrics.Bottom;
            float top = ring.Pivot.y + ring.Metrics.Top;
            float inner = ring.Metrics.Radius - PartCatalog.HullRingWallThickness(ring.Kind);
            sb.Append("ring ").Append(i)
              .Append(": baseY=").Append(baseY.ToString("F3"))
              .Append(" top=").Append(top.ToString("F3"))
              .Append(" height=").Append(ring.Metrics.Height.ToString("F3"))
              .Append(" inner=").Append(inner.ToString("F3"))
              .Append(" minBore=").Append(PartCatalog.ChairMinBoreRadius.ToString("F3"))
              .Append(" needHeadroom=").Append(PartCatalog.ChairMinRingHeight.ToString("F3"))
              .AppendLine();

            for (int j = 0; j < parts.Count; j++)
            {
                PlacedPart p = parts[j];
                if (p.ParentIndex != i || (p.Kind != PartKind.Floor && p.Kind != PartKind.Shelf))
                {
                    continue;
                }

                sb.Append("   deck ").Append(j).Append(' ').Append(p.Kind)
                  .Append(" topY=").Append(p.Pivot.y.ToString("F3"))
                  .Append(" headroom=").Append((top - p.Pivot.y).ToString("F3"))
                  .AppendLine();
            }
        }

        PartCatalog.ChairTemplate chair = PartCatalog.Chair;
        if (chair != null)
        {
            sb.AppendLine("chair: h=" + chair.Metrics.Height.ToString("F3")
                + " base=" + chair.BaseRadius.ToString("F3")
                + " rear=" + chair.RearReach.ToString("F3")
                + " radius=" + chair.Metrics.Radius.ToString("F3"));
        }

        return sb.ToString();
    }
}
