using System.Reflection;
using System.Text;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>
/// Play-mode check of the M-10 ladder gesture through the real builder: the wall
/// aim, the ghost, the RMB press that starts the drag, the commit, the three
/// mounts (skin / bore / deck rim), the host removal and the refusals. The mouse
/// cannot be injected while the Editor window is unfocused, so the gesture is
/// driven through the methods the buttons call.
///
/// The probe builds its own stack on the pad (tank + ring) and pins the camera at
/// it: the player's own spawn may be anywhere in the site, and a drifting eye was
/// what made an earlier version flaky.
///
/// unity command run_script --file AgentScripts/LadderPlayProbe.cs --entry LadderPlayProbe.Run
/// </summary>
public static class LadderPlayProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly StringBuilder Log = new StringBuilder();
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
            // The stack stands on the pad's own spawn point, not at the player's feet.
            Vector3 spawn = builder.Zone.VesselSpawnLocal;
            float padTop = builder.Zone.PadTopYAt(new Vector2(spawn.x, spawn.z));
            Vector3 tankPivot = new Vector3(spawn.x, padTop, spawn.z);
            Vector3 ringPivot = new Vector3(spawn.x, padTop + 3f, spawn.z);
            Vector3 sideEye = new Vector3(ringPivot.x - 4.5f, ringPivot.y + 1.2f, ringPivot.z);
            Log.Append("SETUP spawn=").Append(spawn.ToString("F2"))
                .Append(" pad=").Append(padTop.ToString("F2"))
                .Append(" ring=").Append(ringPivot.ToString("F2"))
                .Append('\n');

            // ─── Exterior: a tank → ring chain, the aim on the ring skin ──
            builder.ClearAll();
            PlacedPart tank = builder.AddPart(PartKind.FuelTank,
                PartCatalog.Measure(PartKind.FuelTank, 1.5f, 3f, null), tankPivot, -1, false);
            PlacedPart ring = builder.AddPart(PartKind.HullRing,
                PartCatalog.MeasureHullRing(1.5f, 2.4f, false), ringPivot, 0, true);

            Pin(camera, builder, sideEye);
            LookSite(builder, camera, (ringPivot + new Vector3(-1.5f, 1.2f, 0f)) - sideEye);
            builder.HasSelection = true;
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Ladder);
            Invoke(builder, "UpdateLadderPlacement");
            Check("exterior aim finds the wall", Field<bool>(builder, "ladderCandidateValid"),
                builder.Aim.Reason);
            Check("exterior ghost is shown", Field<bool>(builder, "ghostVisible"));
            Check("exterior aim is valid", builder.Aim.Valid, builder.Aim.Reason);

            // RMB press → the drag session starts.
            Invoke(builder, "PlaceGhostedPart");
            Check("RMB press starts the ladder drag", Field<object>(builder, "ladderAim") != null);
            Check("drag does not place a part", builder.Parts.Count == 2);

            // Release (the real button-up calls the same method) → commit.
            Invoke(builder, "CommitLadderAim");
            Check("release installs the ladder", builder.Parts.Count == 3);
            if (builder.Parts.Count == 3)
            {
                PlacedPart ladder = builder.Parts[2];
                Check("installed kind is the ladder", ladder.Kind == PartKind.Ladder);
                Check("ladder hangs on the aimed ring", ladder.ParentIndex == 1);
                Check("ladder mode is exterior", ladder.LadderMode == 0);
                Check("ladder is radial furniture", ladder.Radial);
                Check("ladder pivot on the wall",
                    Mathf.Abs(ladder.Pivot.y - (ringPivot.y + 1.2f)) < 0.11f
                    && Mathf.Abs(ladder.Pivot.x - (ringPivot.x - 1.5f)) < 0.02f,
                    ladder.Pivot.ToString("F2"));
                Check("default length = 2.4 below + 0.8 above",
                    Mathf.Abs(ladder.Metrics.Height - 3.2f) < 0.11f,
                    ladder.Metrics.Height.ToString("F2"));
                float footY = ladder.Pivot.y - (ladder.Metrics.Height - ladder.Metrics.Top);
                Check("chain crosses onto the tank below",
                    footY < tankPivot.y + tank.Metrics.Height - 0.5f, footY.ToString("F2"));
                Check("ladder has no stack nodes", ladder.TopOccupied && ladder.BottomOccupied);
                Check("visual is a ProceduralLadder",
                    ladder.Visual != null && ladder.Visual.Root.GetComponent<ProceduralLadder>() != null);
                Check("ladder does not move the vessel bottom",
                    Mathf.Abs(BuildMath.VesselBottom(builder.Parts).y
                        - BuildMath.VesselBottom(new[] { tank, ring }).y) < 1e-4f);
            }

            Check("the aim is released after the commit", Field<object>(builder, "ladderAim") == null);

            // ─── Removing the host removes the ladder ─────────────────────
            builder.RemoveAt(1);
            Check("removing the ring removes its ladder", builder.Parts.Count == 1,
                "left " + builder.Parts.Count);

            // ─── Interior: the eye inside the bore, the aim on the liner ───
            builder.ClearAll();
            ring = builder.AddPart(PartKind.HullRing,
                PartCatalog.MeasureHullRing(2f, 2.4f, false), ringPivot, -1, false);
            Pin(camera, builder, ringPivot + new Vector3(-1.4f, 1.2f, 0f));
            LookSite(builder, camera, new Vector3(3.3f, 0f, 0f));
            Invoke(builder, "UpdateLadderPlacement");
            Check("interior aim finds the bore", Field<bool>(builder, "ladderCandidateValid"),
                builder.Aim.Reason);
            if (Field<bool>(builder, "ladderCandidateValid"))
            {
                object mount = Field<object>(builder, "ladderCandidate");
                Check("interior mount mode",
                    System.Convert.ToInt32(StructField(mount, "Mode")) == 1,
                    StructField(mount, "Mode").ToString());
                Invoke(builder, "PlaceGhostedPart");
                Invoke(builder, "CommitLadderAim");
                Check("interior ladder installed", builder.Parts.Count == 2);
                if (builder.Parts.Count == 2)
                {
                    PlacedPart ladder = builder.Parts[1];
                    Check("interior ladder mode", ladder.LadderMode == 1);
                    float radial = new Vector2(ladder.Pivot.x - ringPivot.x,
                        ladder.Pivot.z - ringPivot.z).magnitude;
                    Check("interior ladder on the bore",
                        Mathf.Abs(radial - (2f - PartCatalog.HullRingWallThickness(PartKind.HullRing))) < 0.02f,
                        radial.ToString("F2"));
                }
            }

            // ─── Any length, both drag directions ─────────────────────────
            builder.ClearAll();
            ring = builder.AddPart(PartKind.HullRing,
                PartCatalog.MeasureHullRing(1.5f, 6f, false), ringPivot, -1, false);
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Ladder);

            // Press low, drag UP: the landing rises to the aim, the foot stays.
            AimLadder(builder, camera, ringPivot, 2f);
            Invoke(builder, "PlaceGhostedPart");
            SetField(Field<object>(builder, "ladderAim"), "AimY", ringPivot.y + 5f);
            Invoke(builder, "RecomputeLadderAim");
            Invoke(builder, "CommitLadderAim");
            Check("drag up installs a ladder", builder.Parts.Count == 2,
                "parts " + builder.Parts.Count);
            if (builder.Parts.Count == 2)
            {
                PlacedPart ladder = builder.Parts[1];
                float foot = ladder.Pivot.y - (ladder.Metrics.Height - ladder.Metrics.Top);
                Check("drag up: landing = the aimed top",
                    Mathf.Abs(ladder.Pivot.y - (ringPivot.y + 5f)) < 0.11f,
                    ladder.Pivot.y.ToString("F2"));
                Check("drag up: foot = the press point",
                    Mathf.Abs(foot - (ringPivot.y + 2f)) < 0.11f, foot.ToString("F2"));
                Check("drag up: 3.0 m below + 0.8 above", Mathf.Abs(ladder.Metrics.Height - 3.8f) < 0.15f,
                    ladder.Metrics.Height.ToString("F2"));
            }

            // Press high, drag DOWN: the landing stays, the foot follows.
            builder.RemoveAt(1);
            AimLadder(builder, camera, ringPivot, 5f);
            Invoke(builder, "PlaceGhostedPart");
            SetField(Field<object>(builder, "ladderAim"), "AimY", ringPivot.y + 1f);
            Invoke(builder, "RecomputeLadderAim");
            Invoke(builder, "CommitLadderAim");
            Check("drag down installs a ladder", builder.Parts.Count == 2,
                "parts " + builder.Parts.Count);
            if (builder.Parts.Count == 2)
            {
                PlacedPart ladder = builder.Parts[1];
                float foot = ladder.Pivot.y - (ladder.Metrics.Height - ladder.Metrics.Top);
                Check("drag down: landing = the press point",
                    Mathf.Abs(ladder.Pivot.y - (ringPivot.y + 5f)) < 0.11f,
                    ladder.Pivot.y.ToString("F2"));
                Check("drag down: foot = the aimed bottom",
                    Mathf.Abs(foot - (ringPivot.y + 1f)) < 0.11f, foot.ToString("F2"));
            }

            // A too-short drag is clamped to the minimum length, not refused.
            builder.RemoveAt(1);
            AimLadder(builder, camera, ringPivot, 5f);
            Invoke(builder, "PlaceGhostedPart");
            SetField(Field<object>(builder, "ladderAim"), "AimY", ringPivot.y + 4.4f);
            Invoke(builder, "RecomputeLadderAim");
            Invoke(builder, "CommitLadderAim");
            Check("a too-short drag clamps to the minimum", builder.Parts.Count == 2,
                "parts " + builder.Parts.Count);
            if (builder.Parts.Count == 2)
            {
                Check("minimum length is 0.9 + 0.8 m",
                    Mathf.Abs(builder.Parts[1].Metrics.Height - 1.7f) < 0.12f,
                    builder.Parts[1].Metrics.Height.ToString("F2"));
            }

            // ─── Deck edge: hung from the rim of a full M-06 deck ─────────
            builder.ClearAll();
            ring = builder.AddPart(PartKind.HullRing,
                PartCatalog.MeasureHullRing(1.5f, 2.6f, false), ringPivot, -1, false);
            float deckBore = 1.5f - PartCatalog.HullRingWallThickness(PartKind.HullRing);
            float arc = 2f * Mathf.PI * deckBore;
            builder.AddPart(PartKind.Shelf, PartCatalog.MeasureShelf(deckBore, arc, 0.55f),
                ringPivot + new Vector3(0f, 1.4f, 0f), 0, false, null, Quaternion.identity,
                true, 0, false, PartCatalog.HullRingWindowShareDefault, arc, 0.55f, 0f);
            builder.AddPart(PartKind.Floor, PartCatalog.MeasureFloor(deckBore, 0.36f),
                ringPivot + new Vector3(0f, 0.12f, 0f), 0, false, null,
                Quaternion.Euler(0f, -90f, 0f), true, 0, false,
                PartCatalog.HullRingWindowShareDefault, 0f, 0f, 0f, 0.36f, Mathf.PI * 0.5f);
            float rim = deckBore - 0.55f;
            Vector3 deckEye = ringPivot + new Vector3(0.4f, 3.4f, -0.9f);
            Pin(camera, builder, deckEye);
            LookSite(builder, camera, (ringPivot + new Vector3(rim, 1.4f, 0f)) - deckEye);
            Invoke(builder, "UpdateLadderPlacement");
            Check("deck-edge aim finds the rim", Field<bool>(builder, "ladderCandidateValid"),
                builder.Aim.Reason);
            if (Field<bool>(builder, "ladderCandidateValid"))
            {
                object mount = Field<object>(builder, "ladderCandidate");
                Check("deck-edge mount mode",
                    System.Convert.ToInt32(StructField(mount, "Mode")) == 2,
                    StructField(mount, "Mode").ToString());
                Invoke(builder, "PlaceGhostedPart");
                Invoke(builder, "CommitLadderAim");
                Check("deck-edge ladder installed", builder.Parts.Count == 4,
                    "parts " + builder.Parts.Count);
                if (builder.Parts.Count == 4)
                {
                    PlacedPart ladder = builder.Parts[3];
                    Check("deck-edge ladder mode", ladder.LadderMode == 2);
                    float radial = new Vector2(ladder.Pivot.x - ringPivot.x,
                        ladder.Pivot.z - ringPivot.z).magnitude;
                    Check("deck-edge ladder on the rim",
                        Mathf.Abs(radial - rim) < 0.02f, radial.ToString("F2"));
                    Check("deck-edge foot on the floor",
                        Mathf.Abs(ladder.Pivot.y - (ladder.Metrics.Height - ladder.Metrics.Top)
                            - (ringPivot.y + 0.12f)) < 0.03f,
                        (ladder.Pivot.y - (ladder.Metrics.Height - ladder.Metrics.Top)).ToString("F2"));
                }
            }

            // ─── Refusal: an engine is not a wall ─────────────────────────
            builder.ClearAll();
            builder.AddPart(PartKind.Engine, PartCatalog.Measure(PartKind.Engine, 0f, 0f,
                builder.DefaultEngine), tankPivot, -1, false);
            Pin(camera, builder, sideEye);
            LookSite(builder, camera, (tankPivot + new Vector3(0f, 0.5f, 0f)) - sideEye);
            Invoke(builder, "UpdateLadderPlacement");
            Check("engine aim is refused", !builder.Aim.Valid && !Field<bool>(builder, "ghostVisible"),
                builder.Aim.Reason);

            // ─── A lost button drops the gesture instead of installing ────
            builder.ClearAll();
            ring = builder.AddPart(PartKind.HullRing,
                PartCatalog.MeasureHullRing(1.5f, 2.4f, false), ringPivot, -1, false);
            Pin(camera, builder, sideEye);
            LookSite(builder, camera, (ringPivot + new Vector3(-1.5f, 1.2f, 0f)) - sideEye);
            Invoke(builder, "UpdateLadderPlacement");
            Invoke(builder, "PlaceGhostedPart");
            Invoke(builder, "UpdateLadderAim");            // no button held in the probe
            Check("lost button cancels the drag", Field<object>(builder, "ladderAim") == null);
            Check("cancelled drag installs nothing", builder.Parts.Count == 1);

            // ─── Blueprint round-trip keeps the mount mode ────────────────
            builder.ClearAll();
            ring = builder.AddPart(PartKind.HullRing,
                PartCatalog.MeasureHullRing(1.5f, 2.4f, false), ringPivot, -1, false);
            float bore = 1.5f - PartCatalog.HullRingWallThickness(PartKind.HullRing);
            builder.AddPart(PartKind.Ladder,
                PartCatalog.MeasureLadder(2.4f, LadderMesh.GrabHeight, bore, LadderMount.Interior),
                ringPivot + new Vector3(bore, 2f, 0f), 0, false, null,
                Quaternion.LookRotation(Vector3.left, Vector3.up), true, 0, false,
                PartCatalog.HullRingWindowShareDefault, 0f, 0f, 0f, 0f, 0f, 1);
            ShipBlueprint bp = builder.CaptureBlueprint("LadderProbe");
            builder.ClearAll();
            bool restored = builder.ApplyBlueprint(bp);
            Check("blueprint restores the ladder", restored && builder.Parts.Count == 2,
                "parts " + builder.Parts.Count);
            if (builder.Parts.Count == 2)
            {
                PlacedPart ladder = builder.Parts[1];
                Check("blueprint keeps the interior mode", ladder.LadderMode == 1);
                Check("blueprint keeps the facing",
                    Vector3.Dot(ladder.Rotation * Vector3.forward, Vector3.left) > 0.99f,
                    (ladder.Rotation * Vector3.forward).ToString("F3"));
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

    private static void Pin(Camera camera, SpacecraftBuilder builder, Vector3 sitePosition)
    {
        camera.transform.position = builder.Zone.SiteToRender(sitePosition);
    }

    /// <summary>Aim the side camera at the ring wall at `height` above the ring pivot.</summary>
    private static void AimLadder(SpacecraftBuilder builder, Camera camera, Vector3 ringPivot,
        float height)
    {
        Vector3 eye = new Vector3(ringPivot.x - 4.5f, ringPivot.y + height, ringPivot.z);
        Pin(camera, builder, eye);
        LookSite(builder, camera, (ringPivot + new Vector3(-1.5f, height, 0f)) - eye);
        Invoke(builder, "UpdateLadderPlacement");
    }

    private static void SetField(object target, string name, object value)
    {
        FieldInfo field = target != null ? target.GetType().GetField(name) : null;
        field?.SetValue(target, value);
    }

    private static void LookSite(SpacecraftBuilder builder, Camera camera, Vector3 siteDirection)
    {
        camera.transform.rotation = Quaternion.LookRotation(
            builder.Zone.transform.TransformDirection(siteDirection.normalized), builder.Zone.transform.up);
    }

    private static void Invoke(object target, string method)
    {
        MethodInfo info = target.GetType().GetMethod(method, Flags);
        if (info != null)
        {
            info.Invoke(target, null);
        }
    }

    private static T Field<T>(object target, string name)
    {
        FieldInfo field = target.GetType().GetField(name, Flags);
        object value = field != null ? field.GetValue(target) : null;
        return value is T typed ? typed : default;
    }

    /// <summary>Field of a boxed struct (LadderMountInfo) by name.</summary>
    private static object StructField(object boxed, string name)
    {
        if (boxed == null)
        {
            return null;
        }

        FieldInfo field = boxed.GetType().GetField(name);
        return field != null ? field.GetValue(boxed) : null;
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
