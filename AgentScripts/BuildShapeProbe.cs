using System.Reflection;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>
/// Play-mode check of the new build controls: the RIGHT button only installs,
/// the LEFT button shapes the part in hand (turn in 90° steps / size), the
/// release keeps the shape and installs nothing.
///
/// The real mouse cannot be injected while the Editor window is unfocused (the
/// Input System resets the devices), so the gesture is driven through the same
/// methods the button calls: TryBeginPartDrag is the LEFT press, UpdatePartDrag
/// with the button up is the release, PlaceGhostedPart is the RIGHT click.
///
/// unity command run_script --file AgentScripts/BuildShapeProbe.cs --entry BuildShapeProbe.Run --mode ephemeral
/// </summary>
public static class BuildShapeProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly System.Text.StringBuilder Log = new System.Text.StringBuilder();
    private static int failures;

    public static async System.Threading.Tasks.Task<string> Run()
    {
        Log.Clear();
        failures = 0;

        SpacecraftBuilder builder = Object.FindAnyObjectByType<SpacecraftBuilder>();
        Camera camera = Camera.main;
        if (builder == null || builder.Zone == null || camera == null)
        {
            return "no builder/zone/camera";
        }

        // The scene is not ready on the first frames after entering Play: the zone
        // is not registered and the starter stack has not spawned. Wait for both
        // instead of measuring the mount against a half-built pad.
        for (int i = 0; i < 300 && (!builder.Zone.Ready || builder.Parts.Count == 0); i++)
        {
            await System.Threading.Tasks.Task.Delay(50);
        }

        if (!builder.Zone.Ready)
        {
            return "zone never became ready";
        }

        Vector3 previousPosition = camera.transform.position;
        Quaternion previousRotation = camera.transform.rotation;
        try
        {
            // The aim must be HORIZONTAL IN SITE AXES: the pad's up is the planet
            // normal, so a world-horizontal ray can still dive below the ring.
            Vector3 siteEye = builder.Zone.RenderToSite(camera.transform.position);
            float padTop = builder.Zone.PadTopYAt(new Vector2(siteEye.x, siteEye.z));
            Vector3 siteLook = new Vector3(1f, 0f, 0f);
            camera.transform.position = builder.Zone.SiteToRender(new Vector3(siteEye.x, siteEye.y, siteEye.z));
            camera.transform.rotation = Quaternion.LookRotation(
                builder.Zone.transform.TransformDirection(siteLook), builder.Zone.transform.up);

            Check("floor step is 90°", Mathf.Abs(Const(builder, "FloorTurnStep") - (Mathf.PI * 0.5f)) < 1e-5f);

            // ─── M-07 floor ─────────────────────────────────────────────────
            builder.ClearAll();
            builder.AddPart(PartKind.HullRing, PartCatalog.MeasureHullRing(2.5f, 3f, false),
                new Vector3(siteEye.x, padTop, siteEye.z), -1, false);
            builder.HasSelection = true;
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Floor);
            Invoke(builder, "UpdateFloorPlacement");
            Check("floor ghost mounts on the bore wall", Ghost(builder));
            float baseAngle = Field<float>(builder, "floorCandidateAngle");
            float baseHole = Field<float>(builder, "floorCandidateHole");
            Check("floor hatch starts on the 90° grid",
                Mathf.Abs(Mathf.DeltaAngle(baseAngle * Mathf.Rad2Deg, 0f)) < 0.01f
                || Mathf.Abs(Mathf.DeltaAngle(baseAngle * Mathf.Rad2Deg, 90f)) < 0.01f
                || Mathf.Abs(Mathf.DeltaAngle(baseAngle * Mathf.Rad2Deg, 180f)) < 0.01f
                || Mathf.Abs(Mathf.DeltaAngle(baseAngle * Mathf.Rad2Deg, 270f)) < 0.01f);

            Invoke(builder, "TryBeginPartDrag");
            Check("LEFT press starts the floor drag", Field<object>(builder, "floorDrag") != null);

            // Two turns of the wheel and one hatch step, then the release.
            FieldSet(builder, "floorTurn", 2);
            FieldSet(builder, "floorPendingHole", baseHole + 0.05f);
            Invoke(builder, "UpdatePartDrag");
            Check("release closes the drag", Field<object>(builder, "floorDrag") == null);
            Check("release keeps the turn", Field<int>(builder, "floorTurn") == 2);
            Check("release does NOT install (RMB only)", builder.Parts.Count == 1);

            Invoke(builder, "UpdateFloorPlacement");
            float turned = Field<float>(builder, "floorCandidateAngle");
            float holeNow = Field<float>(builder, "floorCandidateHole");
            Check("ghost shows the 180° turn",
                Mathf.Abs(Mathf.DeltaAngle(turned * Mathf.Rad2Deg,
                    (baseAngle * Mathf.Rad2Deg) + 180f)) < 0.5f);
            Check("ghost shows the grown hatch", Mathf.Abs(holeNow - (baseHole + 0.05f)) < 1e-3f);

            Invoke(builder, "PlaceGhostedPart");
            Check("RIGHT click installs the shaped floor", builder.Parts.Count == 2);
            if (builder.Parts.Count == 2)
            {
                PlacedPart floor = builder.Parts[1];
                Check("installed part is the floor", floor.Kind == PartKind.Floor);
                Check("floor angle = turned ghost",
                    Mathf.Abs(Mathf.DeltaAngle(floor.FloorAngle * Mathf.Rad2Deg,
                        turned * Mathf.Rad2Deg)) < 0.5f);
                Check("floor hatch = dragged size", Mathf.Abs(floor.FloorHole - holeNow) < 1e-3f);
            }

            Check("shape reset after installing the floor", Field<int>(builder, "floorTurn") == 0);

            // ─── M-06 shelf ─────────────────────────────────────────────────
            builder.RemoveLast();
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Shelf);
            Invoke(builder, "UpdateShelfPlacement");
            Check("shelf ghost mounts on the bore wall", Ghost(builder));
            float arc0 = Field<float>(builder, "shelfCandidateArc");
            float depth0 = Field<float>(builder, "shelfCandidateDepth");

            Invoke(builder, "TryBeginPartDrag");
            Check("LEFT press starts the shelf drag", Field<object>(builder, "shelfDrag") != null);
            FieldSet(builder, "shelfPendingArc", arc0 + 0.3f);
            FieldSet(builder, "shelfPendingDepth", depth0 + 0.2f);
            Invoke(builder, "UpdatePartDrag");
            Check("shelf release keeps the arc", Mathf.Abs(Field<float>(builder, "shelfPendingArc") - (arc0 + 0.3f)) < 1e-3f);
            Check("shelf release does NOT install", builder.Parts.Count == 1);

            Invoke(builder, "UpdateShelfPlacement");
            Check("shelf ghost follows the pending arc",
                Mathf.Abs(Field<float>(builder, "shelfCandidateArc") - (arc0 + 0.3f)) < 1e-3f);
            Invoke(builder, "PlaceGhostedPart");
            Check("RIGHT click installs the shaped shelf", builder.Parts.Count == 2);
            if (builder.Parts.Count == 2)
            {
                PlacedPart shelf = builder.Parts[1];
                Check("shelf arc stored", Mathf.Abs(shelf.ShelfArc - (arc0 + 0.3f)) < 1e-2f);
                Check("shelf depth stored", Mathf.Abs(shelf.ShelfDepth - (depth0 + 0.2f)) < 1e-2f);
            }

            // ─── M-05 tube on a ring: height drag, diameter locked ──────────
            builder.ClearAll();
            Vector3 ahead = new Vector3(siteEye.x + 5f, padTop, siteEye.z);
            builder.AddPart(PartKind.HullRing, PartCatalog.MeasureHullRing(2f, 1.4f, false),
                ahead, -1, false);
            builder.SelectedPreset = builder.DefaultPreset(PartKind.HullRing);
            LookSite(builder, camera, (new Vector3(ahead.x, padTop + 1.4f, ahead.z) - siteEye).normalized);
            Invoke(builder, "UpdateHullRingPlacement");
            Check("ring ghost sits on the host ring", Ghost(builder));
            Check("ring diameter inherited and locked",
                builder.HullRingPlacementDiameterLocked && Field<int>(builder, "hullRingCandidateHost") == 0);
            float height0 = Field<float>(builder, "hullRingCandidateHeight");

            Invoke(builder, "TryBeginPartDrag");
            Check("LEFT press starts the ring drag", Field<object>(builder, "hullRingDrag") != null);
            FieldSet(builder, "hullRingPendingHeight", height0 + BuildGrid.Step);
            Invoke(builder, "UpdatePartDrag");
            Check("ring release keeps the height",
                Mathf.Abs(Field<float>(builder, "hullRingPendingHeight") - (height0 + BuildGrid.Step)) < 1e-3f);
            Check("ring release does NOT install", builder.Parts.Count == 1);

            Invoke(builder, "UpdateHullRingPlacement");
            Check("ring ghost follows the pending height",
                Mathf.Abs(Field<float>(builder, "hullRingCandidateHeight") - (height0 + BuildGrid.Step)) < 1e-2f);
            Invoke(builder, "PlaceGhostedPart");
            Check("RIGHT click installs the taller ring", builder.Parts.Count == 2);
            if (builder.Parts.Count == 2)
            {
                PlacedPart ring = builder.Parts[1];
                Check("ring height stored", Mathf.Abs(ring.Metrics.Height - (height0 + BuildGrid.Step)) < 1e-2f);
                Check("locked diameter untouched", Mathf.Abs(ring.Metrics.Radius - 2f) < 1e-3f);
            }

            // ─── M-05 off-ring: the diameter is a real size axis ────────────
            builder.ClearAll();
            builder.SelectedPreset = builder.DefaultPreset(PartKind.HullRing);
            LookSite(builder, camera, new Vector3(0.45f, -1f, 0.2f).normalized);
            Invoke(builder, "UpdateHullRingPlacement");
            Check("free ring ghost on the pad", Ghost(builder));
            if (Ghost(builder))
            {
                float diameter0 = Field<float>(builder, "hullRingCandidateRadius") * 2f;
                Invoke(builder, "TryBeginPartDrag");
                FieldSet(builder, "hullRingPendingDiameter", diameter0 + BuildGrid.Step);
                Invoke(builder, "UpdatePartDrag");
                Invoke(builder, "UpdateHullRingPlacement");
                float diameterNow = Field<float>(builder, "hullRingCandidateRadius") * 2f;
                Check("LEFT sizes the tube diameter",
                    Mathf.Abs(diameterNow - (diameter0 + BuildGrid.Step)) < 1e-2f);
                Invoke(builder, "PlaceGhostedPart");
                Check("RIGHT click installs the wider ring", builder.Parts.Count == 1);
                if (builder.Parts.Count == 1)
                {
                    Check("ring diameter stored",
                        Mathf.Abs((builder.Parts[0].Metrics.Radius * 2f) - diameterNow) < 1e-2f);
                }
            }
        }
        finally
        {
            camera.transform.position = previousPosition;
            camera.transform.rotation = previousRotation;
            builder.ClearAll();
            builder.HasSelection = false;
        }

        Log.Append(failures == 0 ? "RESULT PASS" : "RESULT FAIL " + failures);
        return Log.ToString();
    }

    // ─── Helpers ────────────────────────────────────────────────────────────

    private static void LookSite(SpacecraftBuilder builder, Camera camera, Vector3 siteDirection)
    {
        camera.transform.rotation = Quaternion.LookRotation(
            builder.Zone.transform.TransformDirection(siteDirection), builder.Zone.transform.up);
    }

    private static bool Ghost(SpacecraftBuilder builder)
    {
        return Field<bool>(builder, "ghostVisible") && Field<bool>(builder, "ghostValid");
    }

    private static void Invoke(object target, string method)
    {
        target.GetType().GetMethod(method, Flags)?.Invoke(target, null);
    }

    private static T Field<T>(object target, string name)
    {
        FieldInfo field = target.GetType().GetField(name, Flags);
        object value = field != null ? field.GetValue(target) : null;
        return value is T typed ? typed : default;
    }

    private static void FieldSet(object target, string name, object value)
    {
        target.GetType().GetField(name, Flags)?.SetValue(target, value);
    }

    private static float Const(object target, string name)
    {
        FieldInfo field = target.GetType().GetField(name,
            BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static);
        return field != null ? System.Convert.ToSingle(field.GetRawConstantValue()) : float.NaN;
    }

    private static void Check(string what, bool ok)
    {
        if (!ok)
        {
            failures++;
        }

        Log.Append(ok ? "PASS " : "FAIL ").Append(what).Append('\n');
    }
}
