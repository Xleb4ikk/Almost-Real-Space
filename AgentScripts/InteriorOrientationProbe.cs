using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Galilego.Building;
using UnityEngine;

/// <summary>
/// Play-mode probe for the interior orientation policy:
///   * only the wall-bound kinds (Shelf, Floor, Ladder, Tv) follow the ring wall;
///   * the M-09 chair is global: its yaw is identical at every wall angle and from
///     every camera side, MMB turns its yaw in place (never its ring position),
///     and its rotated footprint stays inside the bore;
///   * a placed chair keeps the global rotation through blueprints.
/// Run with:
///   unity command run_script --file AgentScripts/InteriorOrientationProbe.cs --entry InteriorOrientationProbe.Run --mode ephemeral
/// </summary>
public static class InteriorOrientationProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly StringBuilder Log = new StringBuilder();
    private static int failures;

    public static async Task<string> Run()
    {
        Log.Clear();
        failures = 0;

        SpacecraftBuilder builder = Object.FindAnyObjectByType<SpacecraftBuilder>();
        Camera camera = Camera.main;
        if (builder == null || builder.Zone == null || camera == null)
        {
            return "no builder/zone/camera";
        }

        for (int i = 0; i < 200 && !builder.Zone.Ready; i++)
        {
            await Task.Delay(50);
        }

        if (!builder.Zone.Ready)
        {
            return "zone never ready";
        }

        Vector3 previousPosition = camera.transform.position;
        Quaternion previousRotation = camera.transform.rotation;
        PartPreset previousPreset = builder.SelectedPreset;

        // ─── 1. Policy table ──────────────────────────────────────────────
        Check("Shelf wall", PartCatalog.FollowsRingWall(PartKind.Shelf));
        Check("Floor wall", PartCatalog.FollowsRingWall(PartKind.Floor));
        Check("Ladder wall", PartCatalog.FollowsRingWall(PartKind.Ladder));
        Check("Tv wall", PartCatalog.FollowsRingWall(PartKind.Tv));
        Check("Chair global", !PartCatalog.FollowsRingWall(PartKind.Chair));
        Check("RCS not a ring interior", !PartCatalog.FollowsRingWall(PartKind.RcsBlock));
        float wallAngle = 0.7f;
        Check("wall yaw follows the wall angle",
            Mathf.Abs(PartCatalog.InteriorYawDegrees(PartKind.Tv, wallAngle, 90f)
                - (-wallAngle * Mathf.Rad2Deg + 90f)) < 1e-3f);
        Check("global yaw ignores the wall angle",
            Mathf.Abs(PartCatalog.InteriorYawDegrees(PartKind.Chair, wallAngle, 90f) - 90f) < 1e-3f);

        // ─── 2. Chair wall placement at four wall angles ───────────────────
        builder.ClearAll();
        Vector3 basePoint = builder.Zone.VesselSpawnLocal;
        PlacedPart ring = builder.AddPart(
            PartKind.HullRing, PartCatalog.MeasureHullRing(1.5f, 5f, false), basePoint, -1, false);
        const int ringIndex = 0;
        float inner = ring.Metrics.Radius - PartCatalog.HullRingWallThickness(ring.Kind);

        PartPreset preset = builder.SelectedPreset;
        preset.Kind = PartKind.Chair;
        builder.SelectedPreset = preset;

        MethodInfo updateChair = typeof(SpacecraftBuilder).GetMethod(
            "UpdateChairPlacement", Flags);
        MethodInfo placeChair = typeof(SpacecraftBuilder).GetMethod(
            "PlaceChair", Flags);
        MethodInfo snapVisual = typeof(SpacecraftBuilder).GetMethod(
            "SnapRotationVisualToStrict", Flags);
        FieldInfo validField = typeof(SpacecraftBuilder).GetField("chairCandidateValid", Flags);
        FieldInfo pivotField = typeof(SpacecraftBuilder).GetField("chairCandidatePivot", Flags);
        FieldInfo yawField = typeof(SpacecraftBuilder).GetField("chairCandidateYaw", Flags);

        float baseYaw = 0f;
        for (int i = 0; i < 4; i++)
        {
            float angle = i * Mathf.PI * 0.5f;
            SetPending(builder, snapVisual, 0f);
            AimAtWall(builder, camera, ring, angle, inner, 1.4f);
            updateChair.Invoke(builder, null);
            bool valid = (bool)validField.GetValue(builder);
            Vector3 pivot = (Vector3)pivotField.GetValue(builder);
            float yaw = (float)yawField.GetValue(builder);
            float pivotAngle = Mathf.Atan2(pivot.z - ring.Pivot.z, pivot.x - ring.Pivot.x);
            float aimDeg = Mathf.Repeat(angle * Mathf.Rad2Deg, 360f);
            float gotDeg = Mathf.Repeat(pivotAngle * Mathf.Rad2Deg, 360f);
            Check("wall angle " + i.ToString("F0") + " valid", valid, "reason=" + builder.Aim.Reason);
            Check("wall angle " + i.ToString("F0") + " yaw global",
                Mathf.Abs(Mathf.DeltaAngle(yaw, baseYaw)) < 0.05f, "yaw=" + yaw.ToString("F2"));
            Check("wall angle " + i.ToString("F0") + " stays at aimed wall spot",
                Mathf.Abs(Mathf.DeltaAngle(aimDeg, gotDeg)) < 0.5f,
                aimDeg.ToString("F1") + " vs " + gotDeg.ToString("F1"));
            Check("wall angle " + i.ToString("F0") + " footprint inside bore",
                FootprintInside(ring, pivot, yaw, inner), FootprintStats(ring, pivot, yaw, inner));
        }

        // ─── 3. MMB on a wall-mounted chair turns it in place ───────────────
        SetPending(builder, snapVisual, 90f);
        float testAngle = Mathf.PI * 0.5f;
        AimAtWall(builder, camera, ring, testAngle, inner, 1.4f);
        updateChair.Invoke(builder, null);
        bool turnValid = (bool)validField.GetValue(builder);
        Vector3 turnPivot = (Vector3)pivotField.GetValue(builder);
        float turnYaw = (float)yawField.GetValue(builder);
        float turnPivotAngle = Mathf.Atan2(turnPivot.z - ring.Pivot.z, turnPivot.x - ring.Pivot.x);
        Check("chair still valid after MMB 90", turnValid, "reason=" + builder.Aim.Reason);
        Check("MMB changes the chair's global yaw to 90",
            Mathf.Abs(Mathf.DeltaAngle(turnYaw, 90f)) < 0.05f, turnYaw.ToString("F2"));
        Check("MMB does not walk the chair around the ring",
            Mathf.Abs(Mathf.DeltaAngle(turnPivotAngle * Mathf.Rad2Deg, 90f)) < 0.5f,
            (turnPivotAngle * Mathf.Rad2Deg).ToString("F1"));
        Check("turned wall chair footprint inside bore",
            FootprintInside(ring, turnPivot, turnYaw, inner), FootprintStats(ring, turnPivot, turnYaw, inner));

        int beforePlace = builder.Parts.Count;
        placeChair.Invoke(builder, null);
        Check("wall chair installs", builder.Parts.Count == beforePlace + 1);
        PlacedPart placed = builder.Parts[builder.Parts.Count - 1];
        float placedYaw = Yaw(placed.Rotation);
        Check("installed chair keeps global yaw 90",
            Mathf.Abs(Mathf.DeltaAngle(placedYaw, 90f)) < 0.05f, placedYaw.ToString("F2"));

        ShipBlueprint bp = builder.CaptureBlueprint("Interior orientation probe", null);
        float savedYaw = YawFromBlueprint(bp, PartKind.Chair);
        builder.ClearAll();
        builder.ApplyBlueprint(bp);
        float loadedYaw = -1f;
        for (int i = 0; i < builder.Parts.Count; i++)
        {
            if (builder.Parts[i].Kind == PartKind.Chair)
            {
                loadedYaw = Yaw(builder.Parts[i].Rotation);
                break;
            }
        }
        Check("blueprint keeps chair global yaw",
            Mathf.Abs(Mathf.DeltaAngle(savedYaw, 90f)) < 0.05f
            && Mathf.Abs(Mathf.DeltaAngle(loadedYaw, 90f)) < 0.05f,
            savedYaw.ToString("F2") + " / " + loadedYaw.ToString("F2"));

        // ─── 4. Chair deck placement does not face the camera ───────────────
        builder.ClearAll();
        ring = builder.AddPart(
            PartKind.HullRing, PartCatalog.MeasureHullRing(1.5f, 5f, false), basePoint, -1, false);
        const float hole = 0.3f;
        Vector3 floorPivot = new Vector3(ring.Pivot.x, ring.Pivot.y + 1.0f, ring.Pivot.z);
        builder.AddPart(PartKind.Floor, PartCatalog.MeasureFloor(inner, hole), floorPivot,
            ringIndex, false, radial: true, floorHole: hole);
        preset = builder.SelectedPreset;
        preset.Kind = PartKind.Chair;
        builder.SelectedPreset = preset;

        Vector3 aimPoint = new Vector3(ring.Pivot.x + 0.35f, floorPivot.y, ring.Pivot.z + 0.15f);
        SetPending(builder, snapVisual, 0f);
        AimDownAt(builder, camera, aimPoint, new Vector3(-0.25f, 0f, -0.25f));
        updateChair.Invoke(builder, null);
        bool deckValidA = (bool)validField.GetValue(builder);
        Vector3 deckPivotA = (Vector3)pivotField.GetValue(builder);
        float deckYawA = (float)yawField.GetValue(builder);

        AimDownAt(builder, camera, aimPoint, new Vector3(0.25f, 0f, 0.25f));
        updateChair.Invoke(builder, null);
        bool deckValidB = (bool)validField.GetValue(builder);
        Vector3 deckPivotB = (Vector3)pivotField.GetValue(builder);
        float deckYawB = (float)yawField.GetValue(builder);
        Check("deck chair valid from both camera sides", deckValidA && deckValidB,
            "reason=" + builder.Aim.Reason);
        Check("deck chair yaw is global, not facing the camera",
            Mathf.Abs(Mathf.DeltaAngle(deckYawA, 0f)) < 0.05f
            && Mathf.Abs(Mathf.DeltaAngle(deckYawB, 0f)) < 0.05f,
            deckYawA.ToString("F2") + " / " + deckYawB.ToString("F2"));
        Check("deck chair stays at the aim point",
            (deckPivotA - deckPivotB).sqrMagnitude < 1e-6f
            && Mathf.Abs(deckPivotA.y - floorPivot.y) < 0.01f,
            deckPivotA.ToString("F3"));
        Check("deck chair footprint inside bore",
            FootprintInside(ring, deckPivotA, deckYawA, inner), FootprintStats(ring, deckPivotA, deckYawA, inner));

        SetPending(builder, snapVisual, 90f);
        AimDownAt(builder, camera, aimPoint, new Vector3(0.25f, 0f, 0.25f));
        updateChair.Invoke(builder, null);
        float deckYaw90 = (float)yawField.GetValue(builder);
        Check("deck MMB rotates in place to 90",
            Mathf.Abs(Mathf.DeltaAngle(deckYaw90, 90f)) < 0.05f, deckYaw90.ToString("F2"));

        // ─── Cleanup ────────────────────────────────────────────────────────
        builder.ClearAll();
        builder.SelectedPreset = previousPreset;
        SetPending(builder, snapVisual, 0f);
        camera.transform.position = previousPosition;
        camera.transform.rotation = previousRotation;
        Log.Insert(0, failures == 0 ? "PASS\n" : "FAIL (" + failures + ")\n");
        return Log.ToString();
    }

    private static void SetPending(SpacecraftBuilder builder, MethodInfo snapVisual, float deg)
    {
        typeof(SpacecraftBuilder).GetField("rotatePendingDeg", Flags).SetValue(builder, deg);
        typeof(SpacecraftBuilder).GetField("rotatePendingPitchDeg", Flags).SetValue(builder, 0f);
        snapVisual.Invoke(builder, null);
    }

    private static void AimAtWall(SpacecraftBuilder builder, Camera camera, PlacedPart ring,
        float angle, float inner, float height)
    {
        Vector3 eye = ring.Pivot + new Vector3(0f, height, 0f);
        Vector3 target = ring.Pivot + new Vector3(
            Mathf.Cos(angle) * inner, height, Mathf.Sin(angle) * inner);
        Vector3 dir = (target - eye).normalized;
        camera.transform.position = builder.Zone.SiteToRender(eye);
        camera.transform.rotation = Quaternion.LookRotation(
            builder.Zone.transform.TransformDirection(dir), builder.Zone.transform.up);
    }

    private static void AimDownAt(SpacecraftBuilder builder, Camera camera,
        Vector3 target, Vector3 offset)
    {
        Vector3 eye = target + offset + new Vector3(0f, 2f, 0f);
        Vector3 dir = (target - eye).normalized;
        camera.transform.position = builder.Zone.SiteToRender(eye);
        camera.transform.rotation = Quaternion.LookRotation(
            builder.Zone.transform.TransformDirection(dir), builder.Zone.transform.up);
    }

    private static bool FootprintInside(PlacedPart ring, Vector3 pivot, float yawDeg, float inner)
    {
        return MaxFootprintRadius(ring, pivot, yawDeg) <= inner - PartCatalog.ChairWallGap + 0.003f;
    }

    private static string FootprintStats(PlacedPart ring, Vector3 pivot, float yawDeg, float inner)
    {
        float max = MaxFootprintRadius(ring, pivot, yawDeg);
        float limit = inner - PartCatalog.ChairWallGap;
        return "max=" + max.ToString("F3") + " limit=" + limit.ToString("F3");
    }

    private static float MaxFootprintRadius(PlacedPart ring, Vector3 pivot, float yawDeg)
    {
        PartCatalog.ChairTemplate chair = PartCatalog.Chair;
        float halfWidth = chair != null ? chair.Width * 0.5f : 0.36f;
        float rear = chair != null ? chair.RearReach : PartCatalog.ChairFallbackRadius;
        float front = chair != null ? chair.FrontReach : 0.36f;
        Quaternion rotation = Quaternion.Euler(0f, yawDeg, 0f);
        float max = 0f;
        for (int ix = -1; ix <= 1; ix += 2)
        {
            for (int iz = 0; iz < 2; iz++)
            {
                Vector3 local = new Vector3(ix * halfWidth, 0f, iz == 0 ? -rear : front);
                Vector3 world = pivot + (rotation * local);
                float dx = world.x - ring.Pivot.x;
                float dz = world.z - ring.Pivot.z;
                max = Mathf.Max(max, Mathf.Sqrt((dx * dx) + (dz * dz)));
            }
        }

        return max;
    }

    private static float Yaw(Quaternion q)
    {
        return q.eulerAngles.y;
    }

    private static float YawFromBlueprint(ShipBlueprint bp, PartKind kind)
    {
        for (int i = 0; i < bp.Parts.Length; i++)
        {
            BlueprintPart p = bp.Parts[i];
            if (p.Kind == (int)kind)
            {
                Quaternion q = new Quaternion(p.Qx, p.Qy, p.Qz, p.Qw);
                return q.eulerAngles.y;
            }
        }

        return -1f;
    }

    private static void Check(string name, bool ok, string detail = null)
    {
        if (!ok)
        {
            failures++;
        }

        Log.Append(ok ? "ok   " : "FAIL ").Append(name);
        if (!string.IsNullOrEmpty(detail))
        {
            Log.Append("  [").Append(detail).Append(']');
        }

        Log.Append('\n');
    }
}
