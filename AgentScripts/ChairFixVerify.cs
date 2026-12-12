using System.Reflection;
using System.Text;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>
/// Verifies the chair rule: an open ring's rim is not a ceiling (a chair on a
/// high M-07 floor places), a real lid still rejects it, the auto launch lid is
/// left off a ring with a chair above the rim, and an M-08 on that ring is
/// refused. Play mode only; clears the draft and rebuilds a throw-away scene.
/// </summary>
public static class ChairFixVerify
{
    public static string Run()
    {
        SpacecraftBuilder builder = Object.FindAnyObjectByType<SpacecraftBuilder>();
        Camera camera = Camera.main;
        if (builder == null || camera == null || builder.Zone == null)
        {
            return "no builder/camera/zone";
        }

        var sb = new StringBuilder();
        HullCapMode previousCaps = builder.HullCaps;
        builder.ClearAll();

        Vector3 basePoint = builder.Zone.VesselSpawnLocal;
        PlacedPart ring = builder.AddPart(
            PartKind.HullRing, PartCatalog.MeasureHullRing(3f, 5f, false), basePoint, -1, false);
        const int ringIndex = 0;
        float inner = ring.Metrics.Radius - PartCatalog.HullRingWallThickness(ring.Kind);
        const float hole = 0.976f;
        Vector3 floorPivot = new Vector3(
            ring.Pivot.x, ring.Pivot.y + ring.Metrics.Bottom + 4.036f, ring.Pivot.z);
        builder.AddPart(PartKind.Floor, PartCatalog.MeasureFloor(inner, hole), floorPivot,
            ringIndex, false, radial: true, floorHole: hole);

        // The same view as the report: above the high deck, looking at its centre.
        Vector3 eyeSite = floorPivot + new Vector3(0f, 3f, -1.5f);
        Vector3 lookSite = floorPivot + new Vector3(0f, 0f, 0.4f);
        camera.transform.position = builder.Zone.SiteToRender(eyeSite);
        camera.transform.rotation = Quaternion.LookRotation(
            builder.Zone.transform.TransformDirection((lookSite - eyeSite).normalized),
            builder.Zone.transform.up);

        PartPreset preset = builder.SelectedPreset;
        preset.Kind = PartKind.Chair;
        builder.SelectedPreset = preset;

        MethodInfo updateChair = typeof(SpacecraftBuilder).GetMethod(
            "UpdateChairPlacement", BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo placeChair = typeof(SpacecraftBuilder).GetMethod(
            "PlaceChair", BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo refreshCaps = typeof(SpacecraftBuilder).GetMethod(
            "RefreshHullCaps", BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo checkPlacement = typeof(SpacecraftBuilder).GetMethod(
            "CheckPlacement",
            BindingFlags.Instance | BindingFlags.NonPublic,
            null,
            new[]
            {
                typeof(Vector3), typeof(PartMetrics), typeof(int), typeof(PartKind),
                typeof(string).MakeByRefType(),
            },
            null);
        FieldInfo validField = typeof(SpacecraftBuilder).GetField(
            "chairCandidateValid", BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo aimField = typeof(SpacecraftBuilder).GetField(
            "aim", BindingFlags.Instance | BindingFlags.NonPublic);

        updateChair.Invoke(builder, null);
        bool openValid = (bool)validField.GetValue(builder);
        SpacecraftBuilder.BuildAimInfo aim = (SpacecraftBuilder.BuildAimInfo)aimField.GetValue(builder);
        sb.Append("openFloor valid=").Append(openValid)
          .Append(" reason=").Append(aim.Reason ?? "-");

        int before = builder.Parts.Count;
        placeChair.Invoke(builder, null);
        sb.Append(" placed=").Append(builder.Parts.Count == before + 1);

        // A shoulder-level M-08 on that ring would be inside the backrest.
        float ringTop = ring.Pivot.y + ring.Metrics.Top;
        object[] capArgs =
        {
            new Vector3(ring.Pivot.x, ringTop, ring.Pivot.z),
            PartCatalog.MeasureHullCap(ring.Metrics.TopRadius),
            ringIndex,
            PartKind.HullCap,
            null,
        };
        bool capAllowed = (bool)checkPlacement.Invoke(builder, capArgs);
        sb.Append(" m08Allowed=").Append(capAllowed)
          .Append(" m08Reason=").Append(capArgs[4] ?? "-");

        // The auto launch lid must not be mounted through the chair.
        ProceduralHullRing ringVisual =
            builder.Parts[ringIndex].Visual.Root.GetComponent<ProceduralHullRing>();
        builder.HullCaps = HullCapMode.Always;
        refreshCaps.Invoke(builder, null);
        sb.Append(" launchLidSkipped=").Append(ProceduralHullCap.Find(ringVisual) == null);

        // Removed chair -> the launch lid comes back.
        for (int i = builder.Parts.Count - 1; i >= 0; i--)
        {
            if (builder.Parts[i].Kind == PartKind.Chair)
            {
                builder.RemoveAt(i);
            }
        }

        refreshCaps.Invoke(builder, null);
        sb.Append(" launchLidRestored=").Append(ProceduralHullCap.Find(ringVisual) != null);

        // A real mounted lid is a ceiling again.
        updateChair.Invoke(builder, null);
        bool cappedValid = (bool)validField.GetValue(builder);
        aim = (SpacecraftBuilder.BuildAimInfo)aimField.GetValue(builder);
        sb.Append(" cappedValid=").Append(cappedValid)
          .Append(" cappedReason=").Append(aim.Reason ?? "-");

        builder.HullCaps = previousCaps;
        builder.ClearAll();
        return sb.ToString();
    }
}
