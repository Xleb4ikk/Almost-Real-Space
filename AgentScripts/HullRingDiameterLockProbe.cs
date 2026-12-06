using System;
using System.Collections.Generic;
using System.Reflection;
using Galilego.Building;
using Galilego.Spacecraft;

/// <summary>
/// Headless check of the ring-on-ring diameter rule: the host ring dictates the
/// diameter and the editor lock, while a non-ring host keeps the preset.
/// Run with: unity command run_script AgentScripts/HullRingDiameterLockProbe.cs
/// </summary>
public static class HullRingDiameterLockProbe
{
    public static string Run()
    {
        var builder = (SpacecraftBuilder)System.Runtime.Serialization.FormatterServices
            .GetUninitializedObject(typeof(SpacecraftBuilder));
        var parts = new List<PlacedPart>();
        typeof(SpacecraftBuilder)
            .GetField("parts", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(builder, parts);

        PartMetrics host = PartCatalog.MeasureHullRingKind(PartKind.HullRing, 2f, 1f, false);
        parts.Add(new PlacedPart { Kind = PartKind.HullRing, Metrics = host });

        MethodInfo on = typeof(SpacecraftBuilder)
            .GetMethod("HullRingMetricsOn", BindingFlags.Instance | BindingFlags.NonPublic);
        PartMetrics preset = PartCatalog.MeasureHullRingKind(PartKind.HullRing, 0.8f, 0.75f, false);

        var inherited = (PartMetrics)on.Invoke(
            builder, new object[] { PartKind.HullRing, 0, true, preset });
        bool ringInherits = Math.Abs(inherited.Radius - 2f) < 1e-3f
            && Math.Abs(inherited.Height - 0.75f) < 1e-3f;

        parts[0] = new PlacedPart { Kind = PartKind.FuelTank };
        var standalone = (PartMetrics)on.Invoke(
            builder, new object[] { PartKind.HullRing, 0, true, preset });
        bool tankKeepsPreset = Math.Abs(standalone.Radius - 0.8f) < 1e-3f;

        typeof(SpacecraftBuilder)
            .GetField("ghostVisible", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(builder, true);
        typeof(SpacecraftBuilder)
            .GetField("ghostKind", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(builder, PartKind.HullRing);
        typeof(SpacecraftBuilder)
            .GetField("hullRingCandidateHost", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(builder, 0);

        PropertyInfo locked = typeof(SpacecraftBuilder)
            .GetProperty("HullRingPlacementDiameterLocked");
        bool tankUnlocked = !(bool)locked.GetValue(builder);

        parts[0] = new PlacedPart { Kind = PartKind.HullRing, Metrics = host };
        bool ringLocked = (bool)locked.GetValue(builder);

        return string.Format(
            "ringInherits={0} tankKeepsPreset={1} ringLocked={2} tankUnlocked={3}",
            ringInherits, tankKeepsPreset, ringLocked, tankUnlocked);
    }
}
