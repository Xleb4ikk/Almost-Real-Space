using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>
/// Play-mode check of the middle-button rotation wiring: 90° quarter-turn yaw
/// and 90° pitch (the part lies on its side), the ghost staying blue and centred
/// on the reticle while tilted, size/pose preserved by installation, the visual
/// preview/animation (strict pose unchanged), the drag threshold, hull window
/// turn, shelf/RCS host-angle quarter turns and the sequence reset.
///
/// unity command run_script --project-path "C:\MyData\UnityProj\Almost Real Space" --file AgentScripts/RotateProbe.cs --entry RotateProbe.Run --mode ephemeral
/// </summary>
public static class RotateProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags StaticFlags = BindingFlags.NonPublic | BindingFlags.Static;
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

            // ─── Drag threshold + visual preview math ───────────────────────
            MethodInfo commit = typeof(SpacecraftBuilder).GetMethod("CommitRotationSteps", StaticFlags);
            object[] commitArgs = { 0f, 3.9f, 4f };
            int noStep = commit != null ? (int)commit.Invoke(null, commitArgs) : -99;
            float anchor1 = commitArgs[0] is float a1 ? a1 : -1f;
            commitArgs = new object[] { anchor1, 4.1f, 4f };
            int oneStep = commit != null ? (int)commit.Invoke(null, commitArgs) : -99;
            Check("40 px drag commits exactly one 90° step",
                noStep == 0 && Mathf.Abs(anchor1) < 1e-4f && oneStep == 1,
                noStep + "/" + oneStep);

            MethodInfo preview = typeof(SpacecraftBuilder).GetMethod("RotationPreviewAngle", StaticFlags);
            float previewPos = preview != null ? (float)preview.Invoke(null, new object[] { 2f, 4f }) : -99f;
            float previewNeg = preview != null ? (float)preview.Invoke(null, new object[] { -2f, 4f }) : -99f;
            float previewZero = preview != null ? (float)preview.Invoke(null, new object[] { 0.1f, 4f }) : -99f;
            Check("small uncommitted drag leans visually (signed, dead zone)",
                previewPos > 1f && previewPos < 20f && previewNeg < -1f && Mathf.Abs(previewZero) < 1e-4f,
                previewPos.ToString("F1") + "/" + previewNeg.ToString("F1"));

            // ─── Capsule: ghost + placed Rotation, yaw 90° ──────────────────
            builder.ClearAll();
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Capsule);
            Invoke(builder, "UpdatePlacement");
            Check("capsule ghost on pad", Field<bool>(builder, "ghostVisible") && Field<bool>(builder, "ghostValid"),
                builder.Aim.Reason);
            FieldSet(builder, "rotatePendingDeg", 90f);
            Invoke(builder, "SnapRotationVisualToStrict");
            Invoke(builder, "UpdatePlacement");
            Quaternion rot = FieldValue<Quaternion>(builder, "lastRotation");
            Check("capsule ghost takes 90° yaw", Mathf.Abs(Yaw(rot) - 90f) < 0.05f, Yaw(rot).ToString("F1"));
            Invoke(builder, "PlaceGhostedPart");
            Check("capsule installed with Rotation yaw 90°",
                builder.Parts.Count == 1 && Mathf.Abs(Yaw(builder.Parts[0].Rotation) - 90f) < 0.05f,
                builder.Parts.Count == 1 ? Yaw(builder.Parts[0].Rotation).ToString("F1") : "-");
            Check("rotation stays set after placing (next part keeps the quarter)",
                Mathf.Abs(Field<float>(builder, "rotatePendingDeg") - 90f) < 1e-4f
                && Mathf.Abs(Field<float>(builder, "rotatePendingPitchDeg")) < 1e-4f);

            // ─── Tank: custom size + 90/90 tilt, blue & centred, preserved ──
            builder.ClearAll();
            builder.SelectedPreset = builder.DefaultPreset(PartKind.FuelTank);
            FieldSet(builder, "stackPendingRadius", 0.8f);
            FieldSet(builder, "stackPendingHeight", 3.2f);
            FieldSet(builder, "rotatePendingDeg", 270f);
            FieldSet(builder, "rotatePendingPitchDeg", 270f);
            Invoke(builder, "SnapRotationVisualToStrict");
            Invoke(builder, "UpdatePlacement");
            Quaternion tilted = FieldValue<Quaternion>(builder, "lastRotation");
            Check("tank ghost lies on its side",
                Mathf.Abs((tilted * Vector3.up).y) < 0.01f,
                (tilted * Vector3.up).ToString("F3"));
            Check("tilted tank ghost is valid on the pad",
                Field<bool>(builder, "ghostVisible") && Field<bool>(builder, "ghostValid"),
                builder.Aim.Reason);

            PartMetrics tankMetrics = FieldValue<PartMetrics>(builder, "lastMetrics");
            Vector3 tankPivot = FieldValue<Vector3>(builder, "lastPivot");
            Transform tankGhost = GhostRoot(builder);
            Vector3 tankCenterLocal = new Vector3(0f, tankMetrics.Center, 0f);
            Vector3 tankAnchor = tankPivot + (tilted * tankCenterLocal);
            Vector3 ghostCenter = tankGhost != null
                ? tankGhost.localPosition + (tankGhost.localRotation * tankCenterLocal)
                : Vector3.zero;
            Vector3 cell = BuildGrid.SnapXZ(new Vector3(center.x, padTop, center.y));
            Check("tilted tank visual centre stays over the reticle cell",
                tankGhost != null
                && Mathf.Abs(ghostCenter.x - cell.x) < 0.05f
                && Mathf.Abs(ghostCenter.z - cell.z) < 0.05f,
                ghostCenter.ToString("F2") + " vs " + cell.ToString("F2"));
            Check("tilted tank rests on the pad (lowest side at pad top)",
                Mathf.Abs((tankPivot.y + BuildMath.RotatedLocalMinY(tankMetrics, tilted)) - padTop) < 0.06f,
                (tankPivot.y + BuildMath.RotatedLocalMinY(tankMetrics, tilted) - padTop).ToString("F3"));
            Check("ghost stays blue while tilted", GhostIsBlue(builder), GhostMaterials(builder));
            HideGhostRoot(builder);
            Invoke(builder, "UpdatePlacement");
            Check("ghost stays blue after hide/reactivate (procedural rebuild)",
                GhostIsBlue(builder), GhostMaterials(builder));
            tankGhost = GhostRoot(builder);

            Vector3 savedPivot = tankPivot;
            Quaternion savedRotation = tilted;
            PartMetrics savedMetrics = tankMetrics;
            Invoke(builder, "PlaceGhostedPart");
            Check("tank installed with custom size (Ø 1.6, L 3.2)",
                builder.Parts.Count == 1
                && Mathf.Abs(builder.Parts[0].Metrics.Radius - 0.8f) < 1e-3f
                && Mathf.Abs(builder.Parts[0].Metrics.Height - 3.2f) < 1e-3f,
                builder.Parts.Count == 1
                    ? (builder.Parts[0].Metrics.Radius * 2f).ToString("F2") + " x " + builder.Parts[0].Metrics.Height.ToString("F2")
                    : "-");
            Check("tank keeps exact installed pivot and rotation",
                builder.Parts.Count == 1
                && (builder.Parts[0].Pivot - savedPivot).magnitude < 1e-3f
                && Quaternion.Angle(builder.Parts[0].Rotation, savedRotation) < 0.05f,
                builder.Parts.Count == 1 ? builder.Parts[0].Pivot.ToString("F2") : "-");
            Check("installed visual centre matches the ghost centre",
                builder.Parts.Count == 1
                && (builder.Parts[0].Pivot + (builder.Parts[0].Rotation * tankCenterLocal) - ghostCenter).magnitude < 0.02f);
            Invoke(builder, "UpdatePlacement");
            Check("installed part does not change on the next placement frame",
                builder.Parts.Count == 1
                && Mathf.Abs(builder.Parts[0].Metrics.Radius - savedMetrics.Radius) < 1e-4f
                && Mathf.Abs(builder.Parts[0].Metrics.Height - savedMetrics.Height) < 1e-4f
                && (builder.Parts[0].Pivot - savedPivot).magnitude < 1e-4f
                && Quaternion.Angle(builder.Parts[0].Rotation, savedRotation) < 0.05f);

            // ─── Preview is visual only; release/install keeps strict pose ──
            builder.ClearAll();
            builder.SelectedPreset = builder.DefaultPreset(PartKind.FuelTank);
            FieldSet(builder, "stackPendingRadius", 0f);
            FieldSet(builder, "stackPendingHeight", 0f);
            FieldSet(builder, "rotatePendingDeg", 0f);
            FieldSet(builder, "rotatePendingPitchDeg", 0f);
            Invoke(builder, "SnapRotationVisualToStrict");
            FieldSet(builder, "rotateVisualPitchDeg", 12f);
            Invoke(builder, "UpdatePlacement");
            Transform previewGhost = GhostRoot(builder);
            Quaternion strictBeforePlace = FieldValue<Quaternion>(builder, "lastRotation");
            Check("preview leans the ghost visually while strict pose stays identity",
                previewGhost != null
                && Mathf.Abs(Mathf.DeltaAngle(previewGhost.localRotation.eulerAngles.x, 12f)) < 0.2f
                && Quaternion.Angle(strictBeforePlace, Quaternion.identity) < 0.05f,
                previewGhost != null ? previewGhost.localRotation.eulerAngles.x.ToString("F1") : "no ghost");
            Invoke(builder, "PlaceGhostedPart");
            Check("placing during preview installs the strict pose",
                builder.Parts.Count == 1
                && Quaternion.Angle(builder.Parts[0].Rotation, Quaternion.identity) < 0.05f,
                builder.Parts.Count == 1 ? builder.Parts[0].Rotation.eulerAngles.ToString("F1") : "-");

            // ─── Animated settle: 90° commit is not instant ─────────────────
            builder.ClearAll();
            builder.SelectedPreset = builder.DefaultPreset(PartKind.FuelTank);
            FieldSet(builder, "stackPendingRadius", 0f);
            FieldSet(builder, "stackPendingHeight", 0f);
            FieldSet(builder, "rotatePendingDeg", 0f);
            FieldSet(builder, "rotatePendingPitchDeg", 0f);
            Invoke(builder, "SnapRotationVisualToStrict");
            FieldSet(builder, "rotatePendingDeg", 90f);
            Invoke(builder, "AdvanceRotationVisual");
            float firstVisual = Field<float>(builder, "rotateVisualYawDeg");
            for (int i = 0; i < 25; i++)
            {
                await Task.Delay(20);
                Invoke(builder, "AdvanceRotationVisual");
            }

            float settledVisual = Field<float>(builder, "rotateVisualYawDeg");
            Check("90° rotation animates smoothly to the strict pose",
                firstVisual > 0.1f && firstVisual < 80f && Mathf.Abs(Mathf.DeltaAngle(settledVisual, 90f)) < 0.5f,
                firstVisual.ToString("F1") + " -> " + settledVisual.ToString("F1"));

            // ─── Hull window: windows turn with the ring ────────────────────
            builder.ClearAll();
            builder.SelectedPreset = builder.DefaultPreset(PartKind.HullRingWindow);
            FieldSet(builder, "rotatePendingDeg", 90f);
            Invoke(builder, "SnapRotationVisualToStrict");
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

            Check("hull window ghost turned 90°",
                ghostRoot != null && Mathf.Abs(Yaw(ghostRoot.localRotation) - 90f) < 0.05f,
                ghostRoot != null ? Yaw(ghostRoot.localRotation).ToString("F1") : "no root");
            Invoke(builder, "PlaceGhostedPart");
            Check("hull window installed with Rotation yaw 90°",
                builder.Parts.Count == 1 && Mathf.Abs(Yaw(builder.Parts[0].Rotation) - 90f) < 0.05f,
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
            FieldSet(builder, "rotatePendingDeg", 90f);
            Invoke(builder, "SnapRotationVisualToStrict");
            Invoke(builder, "UpdateShelfPlacement");
            float turned = Field<float>(builder, "shelfCandidateAngle") * Mathf.Rad2Deg;
            Check("shelf angle turns -90° (clockwise) on a right drag",
                Mathf.Abs(Mathf.DeltaAngle(baseAngle, turned) + 90f) < 0.05f,
                Mathf.DeltaAngle(baseAngle, turned).ToString("F2"));
            Invoke(builder, "PlaceGhostedPart");
            Check("shelf installed at the turned angle",
                builder.Parts.Count == 2
                && Mathf.Abs(Mathf.DeltaAngle(builder.Parts[1].ShelfAngle * Mathf.Rad2Deg, turned)) < 0.1f);

            // ─── RCS ring: rotation shifts the ring start angle ─────────────
            builder.ClearAll();
            builder.AddPart(PartKind.FuelTank, PartCatalog.Measure(PartKind.FuelTank, 1.5f, 3f, null),
                new Vector3(center.x, padTop, center.y), -1, false);
            // Fresh selection: the pending shelf quarter must not leak into the RCS aim.
            builder.SelectedPreset = builder.DefaultPreset(PartKind.RcsBlock);
            Vector3 sideEye = new Vector3(center.x - 4f, padTop + 1.5f, center.y);
            camera.transform.position = builder.Zone.SiteToRender(sideEye);
            camera.transform.rotation = Quaternion.LookRotation(
                builder.Zone.transform.TransformDirection(Vector3.right), builder.Zone.transform.up);
            builder.SelectedPreset = builder.DefaultPreset(PartKind.RcsBlock);
            Invoke(builder, "UpdateRcsPlacement");
            Check("RCS ghost is valid", Field<bool>(builder, "ghostVisible") && Field<bool>(builder, "ghostValid"),
                builder.Aim.Reason);
            float rcs0 = Field<float>(builder, "rcsAimAngle") * Mathf.Rad2Deg;
            FieldSet(builder, "rotatePendingDeg", 90f);
            Invoke(builder, "SnapRotationVisualToStrict");
            Invoke(builder, "UpdateRcsPlacement");
            float rcs1 = Field<float>(builder, "rcsAimAngle") * Mathf.Rad2Deg;
            Check("RCS ring turns -90° (clockwise) on a right drag",
                Mathf.Abs(Mathf.DeltaAngle(rcs0, rcs1) + 90f) < 0.05f,
                Mathf.DeltaAngle(rcs0, rcs1).ToString("F2"));
            Invoke(builder, "PlaceGhostedPart");
            Check("RCS ring installs blocks and keeps the pending rotation",
                builder.Parts.Count == 5 && Mathf.Abs(Field<float>(builder, "rotatePendingDeg") - 90f) < 1e-4f);

            // ─── Fairing base: ghost + installed rotation ───────────────────
            builder.ClearAll();
            camera.transform.position = builder.Zone.SiteToRender(new Vector3(center.x, padTop + 3.2f, center.y));
            camera.transform.rotation = siteRot * Quaternion.LookRotation(Vector3.down, Vector3.forward);
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Fairing);
            FieldSet(builder, "rotatePendingDeg", 90f);
            Invoke(builder, "SnapRotationVisualToStrict");
            Invoke(builder, "UpdatePlacement");
            Check("fairing ghost on pad", Field<bool>(builder, "ghostVisible") && Field<bool>(builder, "ghostValid"),
                builder.Aim.Reason);
            Invoke(builder, "PlaceGhostedPart");
            Check("fairing installed with Rotation yaw 90°",
                builder.Parts.Count == 1 && Mathf.Abs(Yaw(builder.Parts[0].Rotation) - 90f) < 0.05f,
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

    private static Transform GhostRoot(SpacecraftBuilder builder)
    {
        object ghost = Field<object>(builder, "ghost");
        if (ghost == null)
        {
            return null;
        }

        FieldInfo rootField = ghost.GetType().GetField("Root");
        GameObject root = rootField != null ? rootField.GetValue(ghost) as GameObject : null;
        return root != null ? root.transform : null;
    }

    private static void HideGhostRoot(SpacecraftBuilder builder)
    {
        Transform root = GhostRoot(builder);
        if (root != null)
        {
            root.gameObject.SetActive(false);
        }
    }

    private static bool GhostIsBlue(SpacecraftBuilder builder)
    {
        Transform root = GhostRoot(builder);
        if (root == null)
        {
            return false;
        }

        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
        {
            return false;
        }

        for (int i = 0; i < renderers.Length; i++)
        {
            Material[] mats = renderers[i].sharedMaterials;
            if (mats.Length == 0)
            {
                return false;
            }

            for (int m = 0; m < mats.Length; m++)
            {
                if (mats[m] == null || !mats[m].name.StartsWith("GhostBlue"))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static string GhostMaterials(SpacecraftBuilder builder)
    {
        Transform root = GhostRoot(builder);
        if (root == null)
        {
            return "no ghost";
        }

        Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0 || renderers[0].sharedMaterials.Length == 0)
        {
            return "no renderer";
        }

        return renderers[0].sharedMaterials[0] != null ? renderers[0].sharedMaterials[0].name : "null";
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
