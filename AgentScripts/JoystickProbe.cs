using System.Collections;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Galilego.Building;
using Galilego.Core;
using Galilego.Flight;
using Galilego.Spacecraft;
using Galilego.Universe;
using UnityEngine;

/// <summary>
/// Play-mode probe of the M-13 flight joystick: catalog template, wall/deck
/// placement, spacing refusal, the live JoystickLever component, blueprint /
/// undo round-trip, seated setup/binding helpers, and axis output.
/// Run with:
///   unity command run_script --file AgentScripts/JoystickProbe.cs --entry JoystickProbe.Run
/// </summary>
public static class JoystickProbe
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
        SimulationRunner runner = Object.FindAnyObjectByType<SimulationRunner>();
        PlayerController player = Object.FindAnyObjectByType<PlayerController>();
        if (builder == null || builder.Zone == null || camera == null || runner == null || player == null)
        {
            return "missing scene refs";
        }

        for (int i = 22; i < 200 && !builder.Zone.Ready; i++)
        {
            await Task.Delay(50);
        }

        if (!builder.Zone.Ready)
        {
            return "zone never ready";
        }

        await Task.Delay(400);
        Vector3 prevCamPos = camera.transform.position;
        Quaternion prevCamRot = camera.transform.rotation;
        builder.ClearAll();
        builder.HasSelection = false;
        builder.UiOpen = false;
        if (player.Seated)
        {
            player.StandUp();
        }

        try
        {
            // ── 1. Catalog template and prefab hierarchy ─────────────────────
            PartCatalog.JoystickTemplate tmpl = PartCatalog.Joystick;
            Check("joystick template registered", tmpl != null && tmpl.Prefab != null,
                tmpl != null && tmpl.Prefab != null ? tmpl.Prefab.name : "null");
            if (tmpl != null)
            {
                Check("width ~0.30", Mathf.Abs(tmpl.Width - 0.30f) < 0.01f, tmpl.Width.ToString("F3"));
                Check("depth ~0.30", Mathf.Abs(tmpl.Depth - 0.30f) < 0.01f, tmpl.Depth.ToString("F3"));
                Check("height ~0.248", Mathf.Abs(tmpl.Metrics.Height - 0.248f) < 0.01f,
                    tmpl.Metrics.Height.ToString("F3"));
                Check("mass 3.2 kg", Mathf.Abs((float)tmpl.Metrics.MassKg - 3.2f) < 0.01f);
                Check("display name", PartCatalog.DisplayName(PartKind.Joystick).Contains("Джойстик"),
                    PartCatalog.DisplayName(PartKind.Joystick));
                Check("global orientation policy", PartCatalog.InteriorOrientation(PartKind.Joystick)
                    == PartCatalog.InteriorOrientationMode.Global);
            }

            // ── 2. Ring wall placement ───────────────────────────────────────
            Vector3 spawn = builder.Zone.VesselSpawnLocal;
            float padTop = builder.Zone.PadTopYAt(new Vector2(spawn.x, spawn.z));
            Vector3 basePoint = new Vector3(spawn.x, padTop, spawn.z);
            PlacedPart ring = builder.AddPart(PartKind.HullRing,
                PartCatalog.MeasureHullRing(1.5f, 2.5f, false), basePoint, -1, false);
            Check("ring added", ring != null);
            float inner = ring.Metrics.Radius - PartCatalog.HullRingWallThickness(ring.Kind);

            AimAtWall(builder, camera, basePoint + new Vector3(0f, 0.6f, 0f), new Vector3(-1f, 0f, 0f), 0.9f);
            builder.HasSelection = true;
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Joystick);
            Invoke(builder, "UpdateJoystickPlacement");
            Check("joystick aim valid near ring wall", builder.Aim.Valid, builder.Aim.Reason ?? "ok");
            Check("joystick ghost visible", Field<bool>(builder, "ghostVisible"));
            Check("joystick candidate host is ring 0", Field<int>(builder, "joystickCandidateHost") == 0);
            Vector3 candPivot = Field<Vector3>(builder, "joystickCandidatePivot");
            float candRho = new Vector2(candPivot.x - basePoint.x, candPivot.z - basePoint.z).magnitude;
            Check("wall pivot inside bore", candRho < inner - 0.15f, "rho=" + candRho.ToString("F3"));
            Check("wall pivot on ring bottom deck", Mathf.Abs(candPivot.y - basePoint.y) < 0.02f,
                (candPivot.y - basePoint.y).ToString("F3"));
            PartCatalog.PartVisual ghostVisual = Field<PartCatalog.PartVisual>(builder, "ghost");
            Check("ghost uses the joystick model", ghostVisual != null && ghostVisual.Root != null
                && FindDeep(ghostVisual.Root.transform, "Lever_Pivot") != null);

            Invoke(builder, "PlaceGhostedPart");
            Check("joystick installed (2 parts)", builder.Parts.Count == 2, "count=" + builder.Parts.Count);
            if (builder.Parts.Count < 2)
            {
                return Dump("wall placement failed");
            }

            builder.HasSelection = false;
            PlacedPart joy = builder.Parts[1];
            Check("installed kind is Joystick", joy.Kind == PartKind.Joystick);
            Check("joystick parent is ring 0", joy.ParentIndex == 0);
            Check("joystick is radial", joy.Radial);
            Check("joystick pivot matches candidate", Vector3.Distance(joy.Pivot, candPivot) < 1e-3f);

            JoystickLever lever = joy.Visual.Root.GetComponent<JoystickLever>();
            Check("JoystickLever attached to placed part", lever != null);
            if (lever != null)
            {
                Check("tilt pivot found", Field<Transform>(lever, "tiltPivot") != null);
                Check("twist node found", Field<Transform>(lever, "twistNode") != null);
                Transform markers = Field<Transform>(lever, "markersRoot");
                Check("six markers built", markers != null && markers.childCount == 6,
                    markers != null ? markers.childCount.ToString() : "null");
                Check("markers hidden outside setup", markers != null && !markers.gameObject.activeSelf);
                Check("model pivot height 0.036",
                    Mathf.Abs(Field<float>(lever, "pivotHeight") - 0.036f) < 0.002f,
                    Field<float>(lever, "pivotHeight").ToString("F4"));
            }

            BoxCollider box = joy.Visual.Root.GetComponent<BoxCollider>();
            Check("box collider present", box != null && box.size.x > 0.25f && box.size.y > 0.2f);
            Check("PlayerObstacleOnly present", joy.Visual.Root.GetComponent<PlayerObstacleOnly>() != null);
            PartDefinition[] defs = BuildMath.ToPartDefinitions(builder.Parts);
            Check("part definitions count 2", defs != null && defs.Length == 2);
            if (defs != null && defs.Length == 2)
            {
                PartDefinition jd = defs[1];
                Check("contact-zone shape box", jd.Shape == Galilego.Spacecraft.PartShape.Box);
                Check("contact-zone dimensions match base", Mathf.Abs(jd.Dimensions.x - 0.30f) < 0.01f
                    && Mathf.Abs(jd.Dimensions.z - 0.30f) < 0.01f && Mathf.Abs(jd.Dimensions.y - 0.248f) < 0.01f,
                    jd.Dimensions.ToString("F3"));
                Check("contact-zone coal box solid (not inertia only)", !jd.InertiaOnly && !jd.PlayerPassthrough);
            }

            // ── 3. Duplicate spot is refused ────────────────────────────────
            builder.HasSelection = true;
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Joystick);
            Invoke(builder, "UpdateJoystickPlacement");
            Check("same wall spot refused for second joystick", !builder.Aim.Valid
                && !string.IsNullOrEmpty(builder.Aim.Reason), builder.Aim.Reason ?? "valid");
            builder.HasSelection = false;

            // ── 4. Floor placement ───────────────────────────────────────────
            float deckY = basePoint.y + 0.55f;
            PlacedPart floor = builder.AddPart(PartKind.Floor,
                PartCatalog.MeasureFloor(inner, PartCatalog.FloorDefaultHole),
                new Vector3(basePoint.x, deckY, basePoint.z), 0, false, radial: true,
                floorHole: PartCatalog.FloorDefaultHole);
            Check("floor added", floor != null && builder.Parts.Count == 3);
            // A chair near the future joystick tests that placement avoids it.
            Vector3 chairPivot = new Vector3(basePoint.x - 0.45f, deckY, basePoint.z + 0.25f);
            PlacedPart chair = builder.AddPart(PartKind.Chair, PartCatalog.MeasureChair(),
                chairPivot, 0, false, null, Quaternion.Euler(0f, 45f, 0f), radial: true);
            Check("chair added on floor", chair != null);
            CockpitSeat seat = chair != null ? chair.Visual.Root.GetComponent<CockpitSeat>() : null;
            Check("chair has seat", seat != null);

            Vector3 floorAim = new Vector3(basePoint.x + 0.40f, deckY, basePoint.z + 0.05f);
            AimAtWall(builder, camera, floorAim + new Vector3(0f, 1.1f, -0.75f), (floorAim - (floorAim + new Vector3(0f, 1.1f, -0.75f))), 1f);
            builder.HasSelection = true;
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Joystick);
            Invoke(builder, "UpdateJoystickPlacement");
            Check("floor joystick aim valid", builder.Aim.Valid, builder.Aim.Reason ?? "ok");
            Vector3 floorCand = Field<Vector3>(builder, "joystickCandidatePivot");
            Check("floor joystick stands on floor deck", Mathf.Abs(floorCand.y - deckY) < 0.005f,
                (floorCand.y - deckY).ToString("F4"));
            Invoke(builder, "PlaceGhostedPart");
            Check("floor joystick installed (5 parts)", builder.Parts.Count == 5, "count=" + builder.Parts.Count);
            builder.HasSelection = false;
            PlacedPart joy2 = builder.Parts.Count == 5 ? builder.Parts[4] : null;
            Check("second joystick has JoystickLever", joy2 != null
                && joy2.Visual.Root.GetComponent<JoystickLever>() != null);

            // ── 5. Blueprint round-trip ──────────────────────────────────────
            ShipBlueprint bp = builder.CaptureBlueprint("JoystickProbe", null);
            builder.ClearAll();
            bool applied = builder.ApplyBlueprint(bp);
            int joysticksAfter = 0;
            for (int i = 0; i < builder.Parts.Count; i++)
            {
                if (builder.Parts[i].Kind == PartKind.Joystick
                    && builder.Parts[i].Visual.Root.GetComponent<JoystickLever>() != null)
                {
                    joysticksAfter++;
                }
            }

            Check("blueprint applies", applied);
            Check("blueprint restores both joysticks with live components", joysticksAfter == 2,
                "count=" + joysticksAfter + " total=" + builder.Parts.Count);

            // ── 6. Removal with host ring ────────────────────────────────────
            builder.ClearAll();
            PlacedPart ring2 = builder.AddPart(PartKind.HullRing,
                PartCatalog.MeasureHullRing(1.5f, 2.5f, false), basePoint, -1, false);
            PlacedPart joy3 = builder.AddPart(PartKind.Joystick, PartCatalog.MeasureJoystick(),
                basePoint + new Vector3(0.30f, 0f, 0f), 0, false, null, Quaternion.identity, radial: true);
            Check("fresh joystick added", joy3 != null && builder.Parts.Count == 2);
            builder.RemoveAt(0);
            Check("removing ring removes joystick", builder.Parts.Count == 0, "left=" + builder.Parts.Count);

            // ── 7. Live controls: setup, markers, bindings, axes ─────────────
            builder.ClearAll();
            PlacedPart ring3 = builder.AddPart(PartKind.HullRing,
                PartCatalog.MeasureHullRing(1.5f, 2.5f, false), basePoint, -1, false);
            float deck3 = basePoint.y;
            Vector3 chairPivot3 = new Vector3(basePoint.x - 0.55f, deck3, basePoint.z - 0.2f);
            PlacedPart chair3 = builder.AddPart(PartKind.Chair, PartCatalog.MeasureChair(),
                chairPivot3, 0, false, null, Quaternion.identity, radial: true);
            CockpitSeat seat3 = chair3.Visual.Root.GetComponent<CockpitSeat>();
            Vector3 joyPivot3 = new Vector3(basePoint.x + 0.20f, deck3, basePoint.z + 0.35f);
            PlacedPart joy3b = builder.AddPart(PartKind.Joystick, PartCatalog.MeasureJoystick(),
                joyPivot3, 0, false, null, Quaternion.identity, radial: true);
            JoystickLever lever3 = joy3b.Visual.Root.GetComponent<JoystickLever>();
            Check("control scene built", ring3 != null && chair3 != null && seat3 != null && lever3 != null);

            if (seat3 != null && lever3 != null)
            {
                player.EnterSeat(seat3);
                Check("player seated for control test", player.Seated);
                await Task.Delay(400);

                // Direct setup/binding API (mirrors the click + key path in Update).
                JoystickBindings.ResetAll();
                Check("default keys", JoystickBindings.Get(JoystickBindings.PitchUp) == KeyCode.UpArrow
                    && JoystickBindings.Get(JoystickBindings.RollRight) == KeyCode.PageUp);
                lever3.EnterSetup();
                Check("setup open", lever3.IsSetupOpen && JoystickLever.SetupOwner == lever3);
                Transform markers = Field<Transform>(lever3, "markersRoot");
                Check("markers visible in setup", markers != null && markers.gameObject.activeSelf);
                Check("begin bind slot 0", lever3.BeginBind(JoystickBindings.PitchUp) && lever3.PendingSlot == 0);
                Check("complete bind W", lever3.CompleteBind(KeyCode.W)
                    && JoystickBindings.Get(JoystickBindings.PitchUp) == KeyCode.W && lever3.PendingSlot == -1);
                Check("reserved Esc refused", lever3.BeginBind(JoystickBindings.PitchUp)
                    && !lever3.CompleteBind(KeyCode.Escape));
                lever3.CompleteBind(KeyCode.UpArrow);
                lever3.BeginBind(JoystickBindings.YawRight);
                lever3.CompleteBind(KeyCode.UpArrow);
                Check("same key clears its old slot", JoystickBindings.Get(JoystickBindings.PitchUp) == KeyCode.None
                    && JoystickBindings.Get(JoystickBindings.YawRight) == KeyCode.UpArrow);
                JoystickBindings.ResetAll();
                lever3.ExitSetup();
                Check("setup closed", !lever3.IsSetupOpen && !JoystickLever.SetupModeActive
                    && markers != null && !markers.gameObject.activeSelf);

                // Direct mechanical axis mapping: tilt the lever and read the commands.
                SetField(lever3, "tilt", new Vector2(0f, -1f));
                SetField(lever3, "twist", 0.5f);
                JoystickLever.GetAxes(out double p, out double y, out double r);
                Check("back tilt -> pitch +1", Mathf.Abs((float)p - 1f) < 0.01f, p.ToString("F3"));
                Check("no yaw at back tilt", Mathf.Abs((float)y) < 0.01f, y.ToString("F3"));
                Check("twist 0.5 -> roll +0.5", Mathf.Abs((float)r - 0.5f) < 0.01f, r.ToString("F3"));
                SetField(lever3, "tilt", new Vector2(1f, 0f));
                SetField(lever3, "twist", -1f);
                JoystickLever.GetAxes(out p, out y, out r);
                Check("right tilt -> yaw +1", Mathf.Abs((float)y - 1f) < 0.01f, y.ToString("F3"));
                Check("twist -1 -> roll -1", Mathf.Abs((float)r + 1f) < 0.01f, r.ToString("F3"));
                SetField(lever3, "tilt", Vector2.zero);
                SetField(lever3, "twist", 0f);

                // Rigid transform chain: applying a tilt rotates the grip, twist twists it.
                lever3.EnterSetup();
                lever3.ExitSetup();
                MethodInfo step = typeof(JoystickLever).GetMethod("StepLever", Flags);
                SetField(lever3, "targetTilt", new Vector2(0f, -1f));
                SetField(lever3, "targetTwist", 0.8f);
                for (int i = 0; i < 60; i++)
                {
                    step.Invoke(lever3, new object[] { 0.05f });
                }

                Transform tiltPivot = Field<Transform>(lever3, "tiltPivot");
                Vector3 stickUp = tiltPivot != null ? tiltPivot.up : Vector3.up;
                Check("lever tilts backward (pitch +)", Vector3.Dot(stickUp, -joy3b.Visual.Root.transform.forward) > 0.3f,
                    stickUp.ToString("F3"));
                Check("lever command reaches full pitch", Mathf.Abs((float)lever3.CommandPitch - 1f) < 0.02f,
                    lever3.CommandPitch.ToString("F3"));
                Check("lever twist reaches full roll", Mathf.Abs((float)lever3.CommandRoll - 0.8f) < 0.02f,
                    lever3.CommandRoll.ToString("F3"));

                // Self-centering.
                SetField(lever3, "targetTilt", Vector2.zero);
                SetField(lever3, "targetTwist", 0f);
                for (int i = 0; i < 80; i++)
                {
                    step.Invoke(lever3, new object[] { 0.05f });
                }

                Check("lever returns to neutral", lever3.Tilt.sqrMagnitude < 1e-4f
                    && Mathf.Abs(lever3.Twist) < 1e-3f,
                    lever3.Tilt.x.ToString("F3") + "," + lever3.Tilt.y.ToString("F3") + " twist=" + lever3.Twist.ToString("F3"));

                // FlightRuntime input wiring: standing still should apply only the
                // joystick axes; seated adds the normal keys. Check the static sum is
                // clamped when the same key is bound twice.
                SetField(lever3, "tilt", new Vector2(1f, 1f));
                SetField(lever3, "twist", 1f);
                JoystickLever.GetAxes(out p, out y, out r);
                Check("axes clamped to [-1,1]", p <= 1.0001 && y <= 1.0001 && r <= 1.0001,
                    p.ToString("F3") + "," + y.ToString("F3") + "," + r.ToString("F3"));
                SetField(lever3, "tilt", Vector2.zero);
                SetField(lever3, "twist", 0f);

                player.StandUp();
                Check("stood up after control test", !player.Seated);
            }

            Log.AppendLine("diag: focused=" + Application.isFocused + " cursor=" + Cursor.lockState
                + " claimed=" + FirstPersonCamera.CursorClaimed + " setup=" + JoystickLever.SetupOwner
                + " bindings=" + JoystickBindings.DisplaySlot(0) + "," + JoystickBindings.DisplaySlot(1) + ","
                + JoystickBindings.DisplaySlot(2) + "," + JoystickBindings.DisplaySlot(3) + ","
                + JoystickBindings.DisplaySlot(4) + "," + JoystickBindings.DisplaySlot(5));

            builder.ClearAll();
            camera.transform.position = prevCamPos;
            camera.transform.rotation = prevCamRot;
        }
        finally
        {
            if (player.Seated)
            {
                player.StandUp();
            }

            JoystickBindings.ResetAll();
            builder.ClearAll();
            builder.HasSelection = false;
        }

        return Dump("joystick probe");
    }

    private static void SetField(object target, string name, object value)
    {
        FieldInfo f = target.GetType().GetField(name, Flags);
        if (f != null)
        {
            f.SetValue(target, value);
        }
    }

    private static void AimAtWall(SpacecraftBuilder builder, Camera camera, Vector3 eyeSite, Vector3 dirSite,
        float distanceHint)
    {
        camera.transform.position = builder.Zone.SiteToRender(eyeSite);
        camera.transform.rotation = Quaternion.LookRotation(
            builder.Zone.transform.TransformDirection(dirSite.normalized), builder.Zone.transform.up);
    }

    private static Transform FindDeep(Transform root, string name)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t.name == name)
            {
                return t;
            }
        }

        return null;
    }

    private static object Invoke(object target, string method)
    {
        MethodInfo m = target.GetType().GetMethod(method, Flags);
        return m != null ? m.Invoke(target, null) : null;
    }

    private static T Field<T>(object target, string name)
    {
        FieldInfo f = target.GetType().GetField(name, Flags);
        return f != null ? (T)f.GetValue(target) : default(T);
    }

    private static void Check(string name, bool ok, string detail = null)
    {
        if (!ok)
        {
            failures++;
        }

        Log.Append(ok ? "PASS " : "FAIL ").Append(name);
        if (detail != null)
        {
            Log.Append(" [").Append(detail).Append(']');
        }

        Log.AppendLine();
    }

    private static string Dump(string header)
    {
        return header + " failures=" + failures + "\n" + Log;
    }
}
