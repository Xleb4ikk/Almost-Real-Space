using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>
/// Play-mode check of the middle-button rotation wiring: yaw on stack parts
/// (ghost + installed Rotation), hull window turn (ghost + Rotation), shelf
/// angle around the ring, and the RCS ring angle offset.
///
/// unity command run_script --file AgentScripts/RotateProbe.cs --entry RotateProbe.Run --mode ephemeral
/// </summary>
public static class RotateProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly StringBuilder Log = new StringBuilder();
    private static int failures;

    public static async Task<string> Run()
    {
        Log.Clear();
        failures = 0;
        SpacecraftBuilder builder = UnityEngine.Object.FindAnyObjectByType<SpacecraftBuilder>();
        Camera camera = Camera.main;
        if (builder == null || builder.Zone == null || camera == null)
        {
            return "no builder/zone/camera";
        }

        for (int i = 0; i < 300 && !builder.Zone.Ready; i++)
        {
            await Task.Delay(50);
        }

        Vector3 savedPos = camera.transform.position;
        Quaternion savedRot = camera.transform.rotation;
        try
        {
            builder.HasSelection = true;
            Vector2 center = BuilderCentre(builder);
            float padTop = builder.Zone.PadTopYAt(center);
            Quaternion siteRot = builder.Zone.transform.rotation;
            camera.transform.position = builder.Zone.SiteToRender(new Vector3(center.x, padTop + 3.2f, center.y));
            camera.transform.rotation = siteRot * Quaternion.LookRotation(Vector3.down, Vector3.forward);

            // ─── Capsule: ghost + placed Rotation ───────────────────────────
            builder.ClearAll();
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Capsule);
            Invoke(builder, "UpdatePlacement");
            Check("capsule ghost on pad", Field<bool>(builder, "ghostVisible") && Field<bool>(builder, "ghostValid"),
                builder.Aim.Reason);
            FieldSet(builder, "rotatePendingDeg", 45f);
            Invoke(builder, "UpdatePlacement");
            Quaternion rot = FieldValue<Quaternion>(builder, "lastRotation");
            Check("capsule ghost takes 45° yaw", Mathf.Abs(Yaw(rot) - 45f) < 0.05f, Yaw(rot).ToString("F1"));
            Invoke(builder, "PlaceGhostedPart");
            Check("capsule installed with Rotation yaw 45°",
                builder.Parts.Count == 1 && Mathf.Abs(Yaw(builder.Parts[0].Rotation) - 45f) < 0.05f,
                builder.Parts.Count == 1 ? Yaw(builder.Parts[0].Rotation).ToString("F1") : "-");
            Check("rotation resets after placing", Mathf.Abs(Field<float>(builder, "rotatePendingDeg")) < 1e-4f);

            // ─── Tank: rotation is stored too ──────────────────────────────
            builder.ClearAll();
            builder.SelectedPreset = builder.DefaultPreset(PartKind.FuelTank);
            FieldSet(builder, "rotatePendingDeg", 90f);
            Invoke(builder, "UpdatePlacement");
            Invoke(builder, "PlaceGhostedPart");
            Check("tank installed with Rotation yaw 90°",
                builder.Parts.Count == 1 && Mathf.Abs(Yaw(builder.Parts[0].Rotation) - 90f) < 0.05f,
                builder.Parts.Count == 1 ? Yaw(builder.Parts[0].Rotation).ToString("F1") : "-");

            // ─── Hull window: windows turn with the ring ────────────────────
            builder.ClearAll();
            builder.SelectedPreset = builder.DefaultPreset(PartKind.HullRingWindow);
            FieldSet(builder, "rotatePendingDeg", 30f);
            Invoke(builder, "UpdatePlacement");
            Check("hull window ghost valid", Field<bool>(builder, "ghostVisible") && Field<bool>(builder, "ghostValid"),
                builder.Aim.Reason);
            Transform ghostRoot = null;
            object ghost = Field<object>(builder, "ghost");
            if (ghost != null)
            {
                FieldInfo rootField = ghost.GetType().GetField("Root");
                GameObject root = rootField != null ? rootField.GetValue(ghost) as GameObject : null;
                ghostRoot = root != null ? root.transform : null;
            }

            Check("hull window ghost turned 30°",
                ghostRoot != null && Mathf.Abs(Yaw(ghostRoot.localRotation) - 30f) < 0.05f,
                ghostRoot != null ? Yaw(ghostRoot.localRotation).ToString("F1") : "no root");
            Invoke(builder, "PlaceGhostedPart");
            Check("hull window installed with Rotation yaw 30°",
                builder.Parts.Count == 1 && Mathf.Abs(Yaw(builder.Parts[0].Rotation) - 30f) < 0.05f,
                builder.Parts.Count == 1 ? Yaw(builder.Parts[0].Rotation).ToString("F1") : "-");

            // ─── Shelf: middle-button rotation shifts its arc around the ring ─
            builder.ClearAll();
            Vector3 siteEye = new Vector3(center.x, padTop + 1.5f, center.y);
            builder.AddPart(PartKind.HullRing, PartCatalog.MeasureHullRing(2.5f, 3f, false),
                new Vector3(center.x, padTop, center.y), -1, false);
            camera.transform.position = builder.Zone.SiteToRender(siteEye);
            camera.transform.rotation = Quaternion.LookRotation(
                builder.Zone.transform.TransformDirection(Vector3.right), builder.Zone.transform.up);
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Shelf);
            Invoke(builder, "UpdateShelfPlacement");
            Check("shelf ghost mounts", Field<bool>(builder, "ghostVisible") && Field<bool>(builder, "ghostValid"),
                builder.Aim.Reason);
            float baseAngle = Field<float>(builder, "shelfCandidateAngle") * Mathf.Rad2Deg;
            FieldSet(builder, "rotatePendingDeg", 30f);
            Invoke(builder, "UpdateShelfPlacement");
            float turned = Field<float>(builder, "shelfCandidateAngle") * Mathf.Rad2Deg;
            Check("shelf angle turns -30° (clockwise) on a right drag",
                Mathf.Abs(Mathf.DeltaAngle(baseAngle, turned) + 30f) < 0.05f,
                Mathf.DeltaAngle(baseAngle, turned).ToString("F2"));
            Invoke(builder, "PlaceGhostedPart");
            Check("shelf installed at the turned angle",
                builder.Parts.Count == 2
                && Mathf.Abs(Mathf.DeltaAngle(builder.Parts[1].ShelfAngle * Mathf.Rad2Deg, turned)) < 0.1f);

            // ─── RCS ring: rotation shifts the ring start angle ─────────────
            builder.ClearAll();
            builder.AddPart(PartKind.FuelTank, PartCatalog.Measure(PartKind.FuelTank, 1.5f, 3f, null),
                new Vector3(center.x, padTop, center.y), -1, false);
            Vector3 sideEye = new Vector3(center.x - 4f, padTop + 1.5f, center.y);
            camera.transform.position = builder.Zone.SiteToRender(sideEye);
            camera.transform.rotation = Quaternion.LookRotation(
                builder.Zone.transform.TransformDirection(Vector3.right), builder.Zone.transform.up);
            builder.SelectedPreset = builder.DefaultPreset(PartKind.RcsBlock);
            Invoke(builder, "UpdateRcsPlacement");
            Check("RCS ghost is valid", Field<bool>(builder, "ghostVisible") && Field<bool>(builder, "ghostValid"),
                builder.Aim.Reason);
            float rcs0 = Field<float>(builder, "rcsAimAngle") * Mathf.Rad2Deg;
            FieldSet(builder, "rotatePendingDeg", 30f);
            Invoke(builder, "UpdateRcsPlacement");
            float rcs1 = Field<float>(builder, "rcsAimAngle") * Mathf.Rad2Deg;
            Check("RCS ring turns -30° (clockwise) on a right drag",
                Mathf.Abs(Mathf.DeltaAngle(rcs0, rcs1) + 30f) < 0.05f,
                Mathf.DeltaAngle(rcs0, rcs1).ToString("F2"));
            Invoke(builder, "PlaceGhostedPart");
            Check("RCS ring installs blocks and resets the pending rotation",
                builder.Parts.Count == 5 && Mathf.Abs(Field<float>(builder, "rotatePendingDeg")) < 1e-4f);

            // ─── Fairing base: ghost + installed rotation ───────────────────
            builder.ClearAll();
            camera.transform.position = builder.Zone.SiteToRender(new Vector3(center.x, padTop + 3.2f, center.y));
            camera.transform.rotation = siteRot * Quaternion.LookRotation(Vector3.down, Vector3.forward);
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Fairing);
            FieldSet(builder, "rotatePendingDeg", 15f);
            Invoke(builder, "UpdatePlacement");
            Check("fairing ghost on pad", Field<bool>(builder, "ghostVisible") && Field<bool>(builder, "ghostValid"),
                builder.Aim.Reason);
            Invoke(builder, "PlaceGhostedPart");
            Check("fairing installed with Rotation yaw 15°",
                builder.Parts.Count == 1 && Mathf.Abs(Yaw(builder.Parts[0].Rotation) - 15f) < 0.05f,
                builder.Parts.Count == 1 ? Yaw(builder.Parts[0].Rotation).ToString("F1") : "-");
        }
        finally
        {
            builder.ClearAll();
            builder.HasSelection = false;
            camera.transform.position = savedPos;
            camera.transform.rotation = savedRot;
        }

        Log.Append(failures == 0 ? "RESULT PASS" : "RESULT FAIL " + failures);
        return Log.ToString();
    }

    private static float Yaw(Quaternion q)
    {
        return Mathf.DeltaAngle(0f, q.eulerAngles.y);
    }

    private static Vector2 BuilderCentre(SpacecraftBuilder builder)
    {
        var polygon = builder.Zone.Polygon;
        if (polygon != null && polygon.Count >= 3)
        {
            Vector2 sum = Vector2.zero;
            for (int i = 0; i < polygon.Count; i++)
            {
                sum += polygon[i];
            }

            return sum / polygon.Count;
        }

        Vector3 spawn = builder.Zone.VesselSpawnLocal;
        return new Vector2(spawn.x, spawn.z);
    }

    private static void Invoke(object target, string method)
    {
        target.GetType().GetMethod(method, Flags)?.Invoke(target, null);
    }

    private static void FieldSet(object target, string name, object value)
    {
        target.GetType().GetField(name, Flags)?.SetValue(target, value);
    }

    private static T Field<T>(object target, string name)
    {
        return FieldValue<T>(target, name);
    }

    private static T FieldValue<T>(object target, string name)
    {
        FieldInfo field = target.GetType().GetField(name, Flags);
        object value = field != null ? field.GetValue(target) : null;
        return value is T typed ? typed : default;
    }

    private static void Check(string what, bool ok, string detail = null)
    {
        if (!ok)
        {
            failures++;
        }

        Log.Append(ok ? "PASS " : "FAIL ").Append(what);
        if (!string.IsNullOrEmpty(detail))
        {
            Log.Append("  [").Append(detail).Append(']');
        }

        Log.Append('\n');
    }
}
