using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Galilego.Building;
using Galilego.Core;
using Galilego.Simulation.ContactZone;
using Galilego.Universe;
using UnityEngine;

/// <summary>
/// Play-mode probe of the M-09 operator chair seating: runtime CockpitSeat,
/// aim focus through the real PlayerController.UpdateFocus raycast, highlight
/// collection, sitting/standing, blueprint round-trip, floor hatch avoidance
/// and standing up before the chair part is removed.
/// </summary>
public static class ChairSitProbe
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

        for (int i = 0; i < 200 && !builder.Zone.Ready; i++)
        {
            await Task.Delay(50);
        }

        if (!builder.Zone.Ready)
        {
            return "zone never ready";
        }

        // Let the builder's Start/Update pin the ship at the pad before poking parts.
        await Task.Delay(250);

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
            Vector3 spawn = builder.Zone.VesselSpawnLocal;
            float padTop = builder.Zone.PadTopYAt(new Vector2(spawn.x, spawn.z));
            Vector3 basePoint = new Vector3(spawn.x, padTop, spawn.z);

            // ── 1. Chair on the ring's own bottom flange ────────────────────
            PlacedPart ring = builder.AddPart(PartKind.HullRing,
                PartCatalog.MeasureHullRing(1.5f, 2.5f, false), basePoint, -1, false);
            Check("ring added", ring != null);

            Vector3 chairPivot = basePoint + new Vector3(0.55f, 0f, 0f);
            PlacedPart chair = builder.AddPart(PartKind.Chair, PartCatalog.MeasureChair(),
                chairPivot, 0, false, null, Quaternion.identity, radial: true);
            Check("chair added", chair != null && builder.Parts.Count == 2);
            if (chair == null)
            {
                return Dump("chair add failed");
            }

            GameObject chairGo = chair.Visual.Root;
            CockpitSeat seat = chairGo.GetComponent<CockpitSeat>();
            Check("CockpitSeat attached to placed chair root", seat != null);
            if (seat == null)
            {
                return Dump("no seat");
            }

            Check("Anchor assigned", seat.Anchor != null);
            Check("HighlightRoot is chair root", seat.HighlightRoot == chairGo.transform);
            Check("EyeHeightMeters 1.15", Mathf.Abs(seat.EyeHeightMeters - 1.15f) < 1e-4f,
                seat.EyeHeightMeters.ToString("F3"));
            Check("Anchor local y 1.15", Mathf.Abs(seat.Anchor.localPosition.y - 1.15f) < 1e-4f,
                seat.Anchor.localPosition.ToString("F3"));
            Vector3 up = seat.Anchor.TransformDirection(Vector3.forward);
            Check("Anchor +Z is chair up", Vector3.Dot(up, chairGo.transform.up) > 0.999f, up.ToString("F3"));
            Vector3 look = seat.Anchor.TransformDirection(seat.LocalLookDirection);
            Check("Seat look is chair forward", Vector3.Dot(look, chairGo.transform.forward) > 0.999f,
                look.ToString("F3"));
            Vector3 standRoot = seat.Anchor.TransformDirection(seat.StandOffsetMeters);
            Check("Stand offset horizontal in front of chair",
                Mathf.Abs(Vector3.Dot(standRoot, chairGo.transform.up)) < 1e-3f
                && Vector3.Dot(standRoot, chairGo.transform.forward) > 0.6f,
                standRoot.ToString("F3"));
            standRoot = chairGo.transform.InverseTransformDirection(standRoot);
            float standRho = new Vector2(
                (chairPivot.x + standRoot.x) - basePoint.x,
                (chairPivot.z + standRoot.z) - basePoint.z).magnitude;
            Check("Stand point inside bore", standRho < 1.372f, standRho.ToString("F3"));

            var highlights = new List<Renderer>();
            seat.CollectHighlight(highlights);
            Check("CollectHighlight gathers chair renderers", highlights.Count > 0, "count=" + highlights.Count);

            // Aim from in front of the chair through the REAL UpdateFocus raycast.
            Physics.SyncTransforms();
            Vector3 aimFromSite = chairPivot + new Vector3(0f, 0.9f, 1.2f);
            Vector3 aimAtSite = chairPivot + new Vector3(0f, 0.6f, 0f);
            camera.transform.position = builder.Zone.SiteToRender(aimFromSite);
            camera.transform.rotation = Quaternion.LookRotation(
                builder.Zone.transform.TransformDirection((aimAtSite - aimFromSite).normalized),
                builder.Zone.transform.up);
            MethodInfo updateFocus = typeof(PlayerController).GetMethod("UpdateFocus", Flags);
            Check("UpdateFocus found", updateFocus != null);
            updateFocus.Invoke(player, null);
            Check("Aiming at chair focuses its seat", player.Focused == seat,
                player.Focused != null ? player.Focused.GetType().Name : "null");
            Check("Prompt mentions chair and E", seat.Prompt.Contains("кресл") && seat.Prompt.Contains("(E)"),
                seat.Prompt);
            Check("Available on foot", seat.IsAvailableTo(player));

            // In flight the contact zone puts proxy colliders over the vessel
            // (ContactZone/Part_*). They must not steal the aim ray from the
            // visual chair collider.
            var proxyRoot = new GameObject("ProbeProxy");
            proxyRoot.AddComponent<ContactZoneProxy>();
            var proxyWall = new GameObject("ProbeProxyWall");
            proxyWall.transform.SetParent(proxyRoot.transform, false);
            proxyWall.transform.position = camera.transform.position
                + (camera.transform.forward * 0.5f);
            proxyWall.transform.rotation = Quaternion.LookRotation(
                camera.transform.forward, camera.transform.up);
            var proxyBox = proxyWall.AddComponent<BoxCollider>();
            proxyBox.size = new Vector3(4f, 4f, 0.02f);
            Physics.SyncTransforms();
            updateFocus.Invoke(player, null);
            Check("Contact-zone proxy collider does not steal focus from chair", player.Focused == seat,
                player.Focused != null ? player.Focused.GetType().Name : "null");

            // The same wall WITHOUT the proxy marker must still occlude the chair.
            Object.DestroyImmediate(proxyRoot.GetComponent<ContactZoneProxy>());
            Physics.SyncTransforms();
            updateFocus.Invoke(player, null);
            Check("A real wall in front still blocks the chair", player.Focused == null,
                player.Focused != null ? player.Focused.GetType().Name : "null");
            Object.DestroyImmediate(proxyRoot);
            Physics.SyncTransforms();
            updateFocus.Invoke(player, null);
            Check("Focus restored after removing the wall", player.Focused == seat);

            // InteractHighlighter reads player.Focused and calls CollectHighlight;
            // the seat is the focused target and gathers the chair mesh.
            InteractionHighlighter highlighter = Object.FindAnyObjectByType<InteractionHighlighter>();
            Check("InteractionHighlighter exists", highlighter != null);
            if (highlighter != null && player.Focused == seat)
            {
                MethodInfo rebuild = typeof(InteractionHighlighter).GetMethod("Rebuild", Flags);
                rebuild.Invoke(highlighter, new object[] { seat });
                int count = Field<int>(highlighter, "count");
                Check("Highlighter rebuild picked chair renderers", count > 0, "count=" + count);
            }

            // ── 2. Sit down (the E path calls Focused.Interact) ─────────────
            if (player.Focused != null)
            {
                player.Focused.Interact(player);
            }

            Check("Interact seats the player", player.Seated && player.SeatedSeat == seat);
            Check("Runner reports seated", runner.PlayerSeated);
            Check("Seat unavailable while seated", !seat.IsAvailableTo(player));

            // Let the camera blend onto the anchor and the view turn to chair forward.
            await Task.Delay(600);
            Vector3 anchorWorld = seat.Anchor.position;
            float camDist = Vector3.Distance(camera.transform.position, anchorWorld);
            Check("Seated camera at anchor", camDist < 0.25f,
                "dist=" + camDist.ToString("F3") + " cam=" + camera.transform.position.ToString("F3")
                + " anchor=" + anchorWorld.ToString("F3"));
            Vector3 camFwd = camera.transform.forward;
            Vector3 chairFwd = chairGo.transform.forward;
            Check("Seated view faces chair forward", Vector3.Dot(camFwd, chairFwd) > 0.85f,
                "dot=" + Vector3.Dot(camFwd, chairFwd).ToString("F3"));

            // ── 3. Stand up (E in empty space while seated calls StandUp) ───
            player.StandUp();
            Check("StandUp leaves the seat", !player.Seated && !runner.PlayerSeated);
            await Task.Delay(100);
            Vector3 expectedStand = builder.Zone.SiteToRender(chairPivot + standRoot);
            Vector3 playerRender = FloatingOrigin.ToRender(runner.PlayerPosition);
            float standError = Vector3.Distance(
                new Vector3(playerRender.x, 0f, playerRender.z),
                new Vector3(expectedStand.x, 0f, expectedStand.z));
            Check("Stand-up position matches seat stand offset", standError < 0.15f,
                "error=" + standError.ToString("F3") + " player=" + playerRender.ToString("F3")
                + " expected=" + expectedStand.ToString("F3"));

            // ── 4. Removing the chair while seated stands the player up ─────
            player.EnterSeat(seat);
            Check("Re-seated before removal", player.Seated && player.SeatedSeat == seat);
            builder.RemoveAt(1);
            Check("Removing the chair stands the player up", !player.Seated && !runner.PlayerSeated);
            Check("Chair removed", builder.Parts.Count == 1);

            // ── 5. Blueprint round-trip recreates the seat ──────────────────
            builder.ClearAll();
            PlacedPart ring2 = builder.AddPart(PartKind.HullRing,
                PartCatalog.MeasureHullRing(1.5f, 2.5f, false), basePoint, -1, false);
            float inner = ring2.Metrics.Radius - PartCatalog.HullRingWallThickness(ring2.Kind);
            float deckY = basePoint.y + 0.4f;
            Vector3 floorPivot = new Vector3(basePoint.x, deckY, basePoint.z);
            builder.AddPart(PartKind.Floor, PartCatalog.MeasureFloor(inner, PartCatalog.FloorDefaultHole),
                floorPivot, 0, false, radial: true, floorHole: PartCatalog.FloorDefaultHole);
            // Chair near the wall, facing outward (+X): front exits the bore, so
            // the seat must pick a side or the axis instead.
            Vector3 wallChairPivot = new Vector3(basePoint.x + 0.75f, deckY, basePoint.z);
            PlacedPart wallChair = builder.AddPart(PartKind.Chair, PartCatalog.MeasureChair(),
                wallChairPivot, 0, false, null, Quaternion.Euler(0f, 90f, 0f), radial: true);
            Check("raised-deck chair added", wallChair != null);
            if (wallChair != null)
            {
                CockpitSeat seat2 = wallChair.Visual.Root.GetComponent<CockpitSeat>();
                Check("raised-deck chair has seat", seat2 != null);
                if (seat2 != null)
                {
                    Vector3 stand2 = seat2.Anchor.TransformDirection(seat2.StandOffsetMeters);
                    Vector3 standSite = wallChairPivot + (wallChair.Rotation * stand2);
                    float rho = new Vector2(standSite.x - basePoint.x, standSite.z - basePoint.z).magnitude;
                    float capsule = (float)Galilego.Simulation.Player.PlayerSurfaceController.CapsuleRadius;
                    Check("Stand point inside bore near wall", rho <= inner - capsule - 0.07f,
                        "rho=" + rho.ToString("F3") + " stand=" + stand2.ToString("F3"));
                    Check("Stand point over solid floor (clear of hatch hole)",
                        rho >= PartCatalog.FloorDefaultHole + capsule - 0.001f,
                        "rho=" + rho.ToString("F3") + " hole=" + PartCatalog.FloorDefaultHole);
                    Check("Stand point on floor deck",
                        Mathf.Abs(standSite.y - deckY) < 1e-3f, standSite.ToString("F3"));
                }
            }

            ShipBlueprint bp = builder.CaptureBlueprint("ChairSitProbe", null);
            builder.ClearAll();
            bool applied = builder.ApplyBlueprint(bp);
            Check("blueprint applied", applied && builder.Parts.Count == 3, "count=" + builder.Parts.Count);
            if (builder.Parts.Count == 3)
            {
                CockpitSeat restored = builder.Parts[2].Visual.Root.GetComponent<CockpitSeat>();
                Check("blueprint restored chair has seat", restored != null);
                if (restored != null && restored.Anchor != null)
                {
                    Check("blueprint seat anchor present", restored.Anchor != null
                        && Mathf.Abs(restored.Anchor.localPosition.y - 1.15f) < 1e-4f);
                }
            }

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

            builder.ClearAll();
            builder.HasSelection = false;
        }

        return Dump("chair sit probe");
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

    private static T Field<T>(object target, string name)
    {
        FieldInfo f = target.GetType().GetField(name, Flags);
        return f != null ? (T)f.GetValue(target) : default(T);
    }

    private static string Dump(string header)
    {
        return header + " failures=" + failures + "\n" + Log;
    }
}
