using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>Blueprint round-trip for the M-06 shelf.</summary>
public static class ShelfBlueprintProbe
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
        builder.AddPart(PartKind.HullRing, ringMetrics, basePoint, -1, false);

        float inner = 1.5f - PartCatalog.HullRingWallThickness(PartKind.HullRing);
        PartMetrics shelfMetrics = PartCatalog.MeasureShelf(inner, 3.1f, 0.8f);
        builder.AddPart(PartKind.Shelf, shelfMetrics, basePoint + new Vector3(0f, 0.5f, 0f),
            0, false, null, default, radial: true, shelfArc: 3.1f, shelfDepth: 0.8f, shelfAngle: 1.1f);

        ShipBlueprint bp = builder.CaptureBlueprint("Shelf Probe", null);
        builder.ClearAll();
        bool applied = builder.ApplyBlueprint(bp);
        string result = "applied=" + applied + " parts=" + builder.Parts.Count;
        if (builder.Parts.Count == 2)
        {
            PlacedPart shelf = builder.Parts[1];
            result += " kind=" + shelf.Kind
                + " parent=" + shelf.ParentIndex
                + " arc=" + shelf.ShelfArc.ToString("F2")
                + " depth=" + shelf.ShelfDepth.ToString("F2")
                + " angle=" + shelf.ShelfAngle.ToString("F2")
                + " rotY=" + shelf.Rotation.eulerAngles.y.ToString("F1")
                + " mass=" + shelf.Metrics.MassKg.ToString("F1")
                + " visual=" + (shelf.Visual != null && shelf.Visual.Root != null);
        }

        builder.ClearAll();
        return result;
    }
}
