using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>Full-ring shelf as a part: centroid on the axis and cylinder inertia.</summary>
public static class ShelfFullRingProbe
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
        builder.AddPart(PartKind.HullRing, PartCatalog.MeasureHullRing(1.5f, 1f, false),
            basePoint, -1, false);
        float inner = 1.5f - PartCatalog.HullRingWallThickness(PartKind.HullRing);
        float arc = 2f * Mathf.PI * inner;
        float depth = PartCatalog.ShelfMaxDepth(inner);
        PlacedPart shelf = builder.AddPart(PartKind.Shelf, PartCatalog.MeasureShelf(inner, arc, depth),
            basePoint + new Vector3(0f, 0.5f, 0f), 0, false, null, default,
            radial: true, shelfArc: arc, shelfDepth: depth, shelfAngle: 0.4f);

        PartDefinition[] defs = BuildMath.ToPartDefinitions(builder.Parts);
        PartDefinition d = defs != null && defs.Length > 1 ? defs[1] : null;
        string result = shelf != null
            ? "arc=" + shelf.ShelfArc.ToString("F2") + " depth=" + shelf.ShelfDepth.ToString("F2")
                + " phys=" + shelf.PhysicsCenterLocal + " mass=" + shelf.Metrics.MassKg.ToString("F0")
                + " verts=" + shelf.Visual.Root.GetComponent<MeshFilter>().sharedMesh.vertexCount
            : "shelf failed";
        if (d != null)
        {
            result += " shape=" + d.Shape + " dims=" + d.Dimensions + " offset=" + d.Offset
                + " inertiaOnly=" + d.InertiaOnly;
        }

        builder.ClearAll();
        return result;
    }
}
