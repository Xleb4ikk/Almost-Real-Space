using System.Reflection;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>Undo/redo round-trip for a ring with two shelves.</summary>
public static class ShelfHistoryProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;

    public static string Run()
    {
        SpacecraftBuilder builder = Object.FindAnyObjectByType<SpacecraftBuilder>();
        if (builder == null || builder.Zone == null)
        {
            return "no builder";
        }

        builder.ClearAll();
        Invoke(builder, "HistoryTick");

        Vector3 basePoint = builder.Zone.VesselSpawnLocal;
        builder.AddPart(PartKind.HullRing, PartCatalog.MeasureHullRing(1.5f, 1f, false),
            basePoint, -1, false);
        float inner = 1.5f - PartCatalog.HullRingWallThickness(PartKind.HullRing);
        builder.AddPart(PartKind.Shelf, PartCatalog.MeasureShelf(inner, 2f, 0.8f),
            basePoint + new Vector3(0f, 0.4f, 0f), 0, false, null, default,
            radial: true, shelfArc: 2f, shelfDepth: 0.8f, shelfAngle: 0.2f);
        builder.AddPart(PartKind.Shelf, PartCatalog.MeasureShelf(inner, 1.2f, 0.6f),
            basePoint + new Vector3(0f, 0.75f, 0f), 0, false, null, default,
            radial: true, shelfArc: 1.2f, shelfDepth: 0.6f, shelfAngle: 2.4f);

        Invoke(builder, "HistoryTick");
        builder.Undo();
        string afterUndo = "afterUndo=" + builder.Parts.Count;
        builder.Redo();
        string afterRedo = " afterRedo=" + builder.Parts.Count;
        if (builder.Parts.Count == 3)
        {
            PlacedPart a = builder.Parts[1];
            PlacedPart b = builder.Parts[2];
            afterRedo += " a=" + a.ShelfArc.ToString("F2") + "/" + a.ShelfDepth.ToString("F2")
                + "/" + a.ShelfAngle.ToString("F2")
                + " b=" + b.ShelfArc.ToString("F2") + "/" + b.ShelfDepth.ToString("F2")
                + "/" + b.ShelfAngle.ToString("F2");
        }

        builder.ClearAll();
        return afterUndo + afterRedo;
    }

    private static void Invoke(object target, string method)
    {
        target.GetType().GetMethod(method, Flags)?.Invoke(target, null);
    }
}
