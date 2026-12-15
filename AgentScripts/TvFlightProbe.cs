using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Galilego.Building;
using Galilego.Spacecraft;
using Galilego.Tablet;
using Galilego.Universe;
using UnityEngine;

/// <summary>
/// Play-mode probe of the M-12 television after physics launch: both the data
/// screen and the navigation screen are ordinary interactive screens available
/// on foot, focus works, the navigation overlay opens/closes, and the TV is
/// unavailable to E again after returning to build mode.
/// </summary>
public static class TvFlightProbe
{
    private const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly StringBuilder Log = new StringBuilder();
    private static int failures;

    public static async Task<string> Run()
    {
        Log.Clear();
        failures = 0;

        SpacecraftBuilder builder = Object.FindAnyObjectByType<SpacecraftBuilder>();
        SimulationRunner runner = Object.FindAnyObjectByType<SimulationRunner>();
        PlayerController player = Object.FindAnyObjectByType<PlayerController>();
        Camera camera = Camera.main;
        if (builder == null || runner == null || player == null || camera == null)
        {
            return "no builder/runner/player/camera";
        }

        for (int i = 0; i < 200 && !builder.Zone.Ready; i++)
        {
            await Task.Delay(50);
        }

        Vector3 previousPosition = camera.transform.position;
        Quaternion previousRotation = camera.transform.rotation;
        bool previousPaused = runner.Paused;
        runner.Paused = false;
        builder.HasSelection = false;
        builder.UiOpen = false;
        builder.ClearAll();

        try
        {
            Vector3 spawn = builder.Zone.VesselSpawnLocal;
            float padTop = builder.Zone.PadTopYAt(new Vector2(spawn.x, spawn.z));
            Vector3 basePoint = new Vector3(spawn.x, padTop, spawn.z);
            builder.AddPart(PartKind.HullRing, PartCatalog.MeasureHullRing(1.5f, 1.2f, false),
                basePoint, -1, false);

            Aim(builder, camera, basePoint + new Vector3(0f, 0.6f, 0f), Vector3.right);
            builder.HasSelection = true;
            builder.SelectedPreset = builder.DefaultPreset(PartKind.Tv);
            Invoke(builder, "UpdateTvPlacement");
            Invoke(builder, "PlaceGhostedPart");
            builder.HasSelection = false;

            Check("TV built for flight test", builder.Parts.Count == 2);
            if (builder.Parts.Count < 2)
            {
                return Dump();
            }

            PlacedPart tv = builder.Parts[1];
            InteractiveScreen interactive = tv.Visual.Root.GetComponent<InteractiveScreen>();
            TvScreenController controller = tv.Visual.Root.GetComponent<TvScreenController>();
            NavTabletStation nav = tv.Visual.Root.GetComponent<NavTabletStation>();
            Check("parts wired", interactive != null && controller != null && nav != null);

            // Screen ray math: centre, left/right orientation, miss outside.
            float rScreen = TvMesh.ScreenRadius(tv.Metrics.Radius);
            Vector3 localOrigin = new Vector3(0.3f, 0f, 0f);
            bool centreHit = TvMesh.TryRayScreen(localOrigin,
                (new Vector3(rScreen, 0f, 0f) - localOrigin).normalized, tv.Metrics.Radius,
                out float u, out float v, out float dist);
            Check("screen ray centre hit", centreHit && Mathf.Abs(u - 0.5f) < 1e-3f
                && Mathf.Abs(v - 0.5f) < 1e-3f, "u=" + u.ToString("F3") + " v=" + v.ToString("F3"));
            float targetPhi = TvMesh.ScreenHalfAngle(tv.Metrics.Radius) * 0.5f;
            Vector3 leftPoint = new Vector3(rScreen * Mathf.Cos(targetPhi), 0.12f, rScreen * Mathf.Sin(targetPhi));
            bool leftHit = TvMesh.TryRayScreen(localOrigin, (leftPoint - localOrigin).normalized,
                tv.Metrics.Radius, out float uLeft, out float vLeft, out _);
            Check("screen UV left/up orientation", leftHit && uLeft < 0.4f && vLeft > 0.5f,
                "u=" + uLeft.ToString("F3") + " v=" + vLeft.ToString("F3"));
            bool miss = TvMesh.TryRayScreen(localOrigin, new Vector3(-1f, 0f, 0f),
                tv.Metrics.Radius, out _, out _, out _);
            Check("screen ray misses behind", !miss);

            // Build mode: screen is not available to E (RMB toggles it instead).
            Check("not interactable in build mode", !interactive.IsAvailableTo(player));

            // ── Data mode in flight ────────────────────────────────────────
            builder.SetPhysics(true);
            bool flying = await WaitFor(() => !runner.BuildMode && builder.PhysicsOn, 5000);
            Check("physics launched (data mode)", flying);
            if (!flying)
            {
                Log.Append("log tail check needed\n");
                return Dump();
            }

            Check("data screen available on foot in flight", interactive.IsAvailableTo(player));
            bool focused = player.EnterScreenFocus(interactive);
            Check("data screen focus accepted while standing", focused && player.InScreenFocus
                && player.FocusedScreen == interactive);
            await Task.Delay(450);
            Check("focus camera stays on screen", player.InScreenFocus && player.FocusedScreen == interactive);
            player.ExitScreenFocus();
            await Task.Delay(100);
            Check("data screen focus released", !player.InScreenFocus && player.FocusedScreen == null);

            builder.SetPhysics(false);
            bool backToBuild = await WaitFor(() => runner.BuildMode && !builder.PhysicsOn, 3000);
            Check("returned to build mode", backToBuild);
            Check("not interactable in build after return", !interactive.IsAvailableTo(player));

            // ── Navigation mode in flight ──────────────────────────────────
            Check("toggle to navigation", builder.ToggleTvMode(1) && builder.Parts[1].TvMode == 1);
            await Task.Delay(150);
            Check("controller/screen in navigation mode", controller.Mode == 1 && nav.enabled);

            builder.SetPhysics(true);
            bool flyingNav = await WaitFor(() => !runner.BuildMode && builder.PhysicsOn, 5000);
            Check("physics launched (navigation mode)", flyingNav);
            if (!flyingNav)
            {
                return Dump();
            }

            Check("navigation screen available on foot in flight", interactive.IsAvailableTo(player));
            bool navFocus = player.EnterScreenFocus(interactive);
            Check("navigation screen focus accepted while standing", navFocus && player.InScreenFocus);
            bool overlayOpened = await WaitFor(() => NavOverlayState.Open, 3000);
            Check("navigation overlay opens after focus", overlayOpened);
            player.ExitScreenFocus();
            bool overlayClosed = await WaitFor(() => !NavOverlayState.Open, 2000);
            Check("navigation overlay closes on exit", overlayClosed);

            builder.SetPhysics(false);
            bool backAgain = await WaitFor(() => runner.BuildMode && !builder.PhysicsOn, 3000);
            Check("returned to build after navigation flight", backAgain);
            Check("navigation TV stays navigation in build", builder.Parts[1].TvMode == 1
                && controller.Mode == 1 && nav.enabled);
            Check("toggle back to data in build", builder.ToggleTvMode(1) && builder.Parts[1].TvMode == 0
                && controller.Mode == 0 && !nav.enabled);
        }
        finally
        {
            if (!runner.BuildMode)
            {
                builder.SetPhysics(false);
                await Task.Delay(100);
            }

            player.ExitScreenFocus();
            builder.HasSelection = false;
            builder.ClearAll();
            runner.Paused = previousPaused;
            camera.transform.position = previousPosition;
            camera.transform.rotation = previousRotation;
        }

        return Dump();
    }

    private static async Task<bool> WaitFor(System.Func<bool> condition, int timeoutMs)
    {
        int waited = 0;
        while (!condition() && waited < timeoutMs)
        {
            await Task.Delay(50);
            waited += 50;
        }

        return condition();
    }

    private static void Aim(SpacecraftBuilder builder, Camera camera, Vector3 eyeSite, Vector3 dirSite)
    {
        camera.transform.position = builder.Zone.SiteToRender(eyeSite);
        camera.transform.rotation = Quaternion.LookRotation(
            builder.Zone.transform.TransformDirection(dirSite.normalized), builder.Zone.transform.up);
    }

    private static void Check(string name, bool ok, string detail = null)
    {
        if (!ok)
        {
            failures++;
        }

        Log.Append(ok ? "  ok  " : "  FAIL ").Append(name);
        if (!string.IsNullOrEmpty(detail))
        {
            Log.Append("  [").Append(detail).Append(']');
        }

        Log.Append('\n');
    }

    private static string Dump()
    {
        Log.Append("RESULT ").Append(failures == 0 ? "PASS" : failures + " FAILURES").Append('\n');
        Debug.Log("[TvFlightProbe]\n" + Log);
        return Log.ToString();
    }

    private static void Invoke(object target, string method, params object[] args)
    {
        MethodInfo m = target.GetType().GetMethod(method, Flags);
        m?.Invoke(target, args);
    }
}
