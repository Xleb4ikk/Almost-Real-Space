using System.Text;
using Galilego.Building;
using Galilego.Spacecraft;
using Galilego.Universe;
using UnityEngine;

/// <summary>Headless check of the M-06 shelf as a real draft part.</summary>
public static class ShelfPartProbe
{
    public static string Run()
    {
        SpacecraftBuilder builder = Object.FindAnyObjectByType<SpacecraftBuilder>();
        if (builder == null || builder.Zone == null)
        {
            return "no builder";
        }

        builder.ClearAll();
        Vector3 basePoint = builder.Zone.VesselSpawnLocal;
        PartMetrics ringMetrics = PartCatalog.MeasureHullRing(1.5f, 1.0f, false);
        PlacedPart ring = builder.AddPart(PartKind.HullRing, ringMetrics, basePoint, -1, false);
        if (ring == null)
        {
            return "ring failed";
        }

        float inner = 1.5f - PartCatalog.HullRingWallThickness(PartKind.HullRing);
        float surface = 0.5f;
        Vector3 pivot = basePoint + new Vector3(0f, surface, 0f);
        PartMetrics shelfMetrics = PartCatalog.MeasureShelf(inner, 2f, 1f);
        PlacedPart shelf = builder.AddPart(
            PartKind.Shelf, shelfMetrics, pivot, 0, false, null, default,
            radial: true, shelfArc: 2f, shelfDepth: 1f, shelfAngle: 0.3f);
        if (shelf == null)
        {
            return "shelf failed";
        }

        var sb = new StringBuilder();
        sb.Append("parts=").Append(builder.Parts.Count);
        sb.Append(" shelfParent=").Append(shelf.ParentIndex);
        sb.Append(" radial=").Append(shelf.Radial);
        sb.Append(" mass=").Append(shelf.Metrics.MassKg.ToString("F1"));
        sb.Append(" arc=").Append(shelf.ShelfArc.ToString("F2"));
        sb.Append(" depth=").Append(shelf.ShelfDepth.ToString("F2"));
        sb.Append(" angle=").Append(shelf.ShelfAngle.ToString("F2"));
        sb.Append(" rotY=").Append(shelf.Rotation.eulerAngles.y.ToString("F1"));
        sb.Append(" physCenter=").Append(shelf.PhysicsCenterLocal);
        sb.Append(" visualPos=").Append(shelf.Visual != null ? shelf.Visual.Root.transform.localPosition.ToString() : "null");
        int colliders = shelf.Visual != null ? shelf.Visual.Root.GetComponentsInChildren<Collider>(true).Length : -1;
        sb.Append(" colliders=").Append(colliders);
        sb.Append(" marker=").Append(shelf.Visual != null && shelf.Visual.Root.GetComponent<VesselPartCollider>() != null);

        PartDefinition[] defs = BuildMath.ToPartDefinitions(builder.Parts);
        if (defs != null && defs.Length == 2)
        {
            sb.Append(" def1Shape=").Append(defs[1].Shape);
            sb.Append(" def1InertiaOnly=").Append(defs[1].InertiaOnly);
            sb.Append(" def1Pass=").Append(defs[1].PlayerPassthrough);
            sb.Append(" def1Dims=").Append(defs[1].Dimensions);
            sb.Append(" def1Offset=").Append(defs[1].Offset);
        }

        // Removing the host ring must remove the shelf too.
        builder.RemoveAt(0);
        sb.Append(" afterRemove=").Append(builder.Parts.Count);

        return sb.ToString();
    }
}
