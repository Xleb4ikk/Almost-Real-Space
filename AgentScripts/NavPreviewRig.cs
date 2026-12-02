using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Galilego.Events;
using Galilego.Tablet;
using Galilego.Universe;
using UnityEngine;
using UnityEngine.UIElements;

namespace Galilego.AgentScripts
{
    /// <summary>
    /// Renders the navigation tablet into its own 1280x720 texture so the screen can be
    /// checked without a capsule (and without the game's IMGUI HUD painting over it).
    /// Play mode only; lives outside Assets, so it never triggers a domain reload.
    /// See Docs/NavTablet.md.
    /// </summary>
    public static class NavPreviewRig
    {
        private static GameObject go;
        private static NavTabletView view;
        private static NavMapRenderer renderer;
        private static RenderTexture target;
        private static Texture2D readback;
        private static PanelSettings previewPanel;
        private static PlannerController planner;
        private static GamePlannerWorld plannerWorld;

        public static string Build()
        {
            Shutdown();

            var runner = Object.FindAnyObjectByType<SimulationRunner>();
            if (runner == null || runner.SystemState == null)
            {
                return "no runner/system";
            }

            PanelSettings panelAsset = Resources.Load<PanelSettings>("NavTablet/NavTabletPanelSettings");
            VisualTreeAsset tree = Resources.Load<VisualTreeAsset>("NavTablet/NavTablet");
            VisualTreeAsset card = Resources.Load<VisualTreeAsset>("NavTablet/ManeuverCard");
            if (panelAsset == null || tree == null || card == null)
            {
                return "missing resources: panel=" + (panelAsset != null) + " tree=" + (tree != null) + " card=" + (card != null);
            }

            target = new RenderTexture(1280, 720, 0, RenderTextureFormat.ARGB32);
            target.Create();
            previewPanel = Object.Instantiate(panelAsset);
            previewPanel.name = panelAsset.name + " (preview)";
            previewPanel.targetTexture = target;

            go = new GameObject("NavPreviewUI");
            go.SetActive(false);
            var doc = go.AddComponent<UIDocument>();
            doc.panelSettings = previewPanel;
            doc.visualTreeAsset = tree;
            doc.sortingOrder = 100;
            view = go.AddComponent<NavTabletView>();
            view.Configure(doc, card);
            go.SetActive(true);

            if (!view.Bound)
            {
                return "view did not bind";
            }

            IReadOnlyList<OrbitingBody> all = runner.SystemState.AllBodies;
            var names = new string[all.Count];
            var orbit = new bool[all.Count];
            for (int i = 0; i < all.Count; i++)
            {
                names[i] = (all[i].Name ?? "?").ToUpperInvariant();
                orbit[i] = all[i].Parent != null;
            }

            view.SetBodies(names, orbit);

            int dominant = -1;
            for (int i = 0; i < all.Count; i++)
            {
                if (ReferenceEquals(all[i], runner.DominantBody)) { dominant = i; break; }
            }

            if (dominant < 0) { dominant = 0; }
            view.State.SetFrame(dominant);
            view.State.SetCenter(dominant);
            view.MissionSeconds = runner.TimeSeconds;
            view.UniverseSeconds = runner.TimeSeconds;
            view.ShipMassKg = runner.Ship != null ? runner.Ship.Mass : 14000d;
            view.ThrustN = runner.MainThrustNewtons > 0d ? runner.MainThrustNewtons : 40000d;
            view.IspS = 330d;

            // Two burns, one at 15 min and one at 1 h, so the plan page has cards to show.
            view.State.Plan.Add(dominant, 900d);
            view.State.Plan.SetDv(0, 0, 120d);
            view.State.Plan.SetDv(0, 1, 25d);
            view.State.Plan.SetDv(0, 2, -15d);
            view.State.Plan.Add(dominant, 3600d);
            view.State.Plan.SetDv(1, 0, 60d);
            view.State.Plan.SetDv(1, 1, -10d);
            view.State.Plan.SetDv(1, 2, 40d);

            plannerWorld = new GamePlannerWorld(runner.SystemState, () => runner.TimeSeconds, () => runner.Ship,
                () => runner.Regime == VesselRegime.Flying);
            var physics = new GamePlannerPropagator(runner.SystemState, () => plannerWorld.ShipMass);
            planner = new PlannerController { World = plannerWorld, Propagator = physics };
            view.AttachPlanner(planner, () => 5200d);
            view.ShowTab(NavTab.Plan);

            // Match the map view's pixel aspect (1002 x 451 UI at 1.25 = 1253 x 564), so the
            // preview does not stretch the map the way a mismatched texture would.
            renderer = new NavMapRenderer(1253, 564, false);
            DrawMap(runner);
            MethodInfo rebuild = typeof(NavTabletView).GetMethod("RebuildCards", BindingFlags.Instance | BindingFlags.NonPublic);
            if (rebuild != null) { rebuild.Invoke(view, null); }
            view.Tick(0.25f, 0d);

            var sb = new StringBuilder();
            sb.AppendLine("bodies=" + all.Count + " dominant=" + dominant + " (" + all[dominant].Name + ")");
            sb.AppendLine("plan=" + view.State.Plan.Count + " forecast=" + view.State.ForecastS + " history=" + view.State.HistoryS);
            sb.AppendLine("map hud: title='" + renderer.Hud.Title + "' legend=" + renderer.Hud.Legend.Count + " note='" + renderer.Hud.Note + "'");
            sb.AppendLine("panel=" + previewPanel.referenceResolution + " target=" + target.width + "x" + target.height);
            return sb.ToString();
        }

        private static void DrawMap(SimulationRunner runner)
        {
            var history = new List<NavShipSample>();
            var model = new NavMapModel();
            model.Rebuild(
                runner.SystemState,
                runner.Ship,
                runner.TimeSeconds,
                view.State.FrameIndex,
                view.State.CenterIndex,
                view.State.OrbitVisible,
                view.State.ForecastS,
                view.State.HistoryS,
                history,
                true,
                false,
                view.State.Plan,
                330d);

            var info = new NavMapInfo { Connected = true, Status = "Предпросмотр планшета" };
            renderer.Draw(model, view.State, info);
            view.SetMapTexture(renderer.Texture);
            view.SetHud(renderer.Hud);
        }

        public static string Status()
        {
            if (!Resolve()) { return "rig not built"; }
            VisualElement root = go.GetComponent<UIDocument>().rootVisualElement;
            Label mission = root.Q<Label>("mission");
            var sb = new StringBuilder();
            sb.AppendLine("bound=" + view.Bound + " tab=" + view.CurrentTab);
            sb.AppendLine("root=" + root.resolvedStyle.width + "x" + root.resolvedStyle.height
                + " map=" + root.Q("map-view").resolvedStyle.width + "x" + root.Q("map-view").resolvedStyle.height
                + " windows=" + root.Q("windows").resolvedStyle.width + "x" + root.Q("windows").resolvedStyle.height);
            sb.AppendLine("mission='" + mission.text + "' size=" + mission.resolvedStyle.fontSize);
            sb.AppendLine("unityFont=" + (mission.resolvedStyle.unityFont != null ? mission.resolvedStyle.unityFont.name : "null")
                + " style=" + mission.resolvedStyle.unityFontStyleAndWeight);
            return sb.ToString();
        }

        public static Task<string> ShootPlan() { return Shoot(NavTab.Plan, "AgentScripts/out/nav-plan.png"); }
        public static Task<string> ShootFrames() { return Shoot(NavTab.Frames, "AgentScripts/out/nav-frames.png"); }
        public static Task<string> ShootPlanner() { return Shoot(NavTab.Planner, "AgentScripts/out/nav-planner.png"); }

        /// <summary>The planner with a real search done: windows table, porkchop map, selected window, optional n-body plan.</summary>
        public static Task<string> ShootPlannerFound() { return ShootPlannerResult(false, false, "AgentScripts/out/nav-planner-found.png"); }

        /// <summary>The same, maximized: the picture the planner is designed for.</summary>
        public static Task<string> ShootPlannerMax() { return ShootPlannerResult(true, false, "AgentScripts/out/nav-planner-max.png"); }

        /// <summary>Maximized, with the n-body refinement finished (plan details and impulses filled in).</summary>
        public static Task<string> ShootPlannerPlan() { return ShootPlannerResult(true, true, "AgentScripts/out/nav-planner-plan.png"); }

        private static async Task<string> ShootPlannerResult(bool maximize, bool draft, string path)
        {
            if (!Resolve() || planner == null || plannerWorld == null) { return "rig not built"; }
            view.CloseAllTabs();
            view.ShowTab(NavTab.Planner);
            view.SetMaximized(NavTab.Planner, maximize);

            // Any body except the one the ship orbits: the first "Mars", otherwise the first other body.
            int from = plannerWorld.ShipBody();
            int destination = -1;
            for (int i = 0; i < plannerWorld.BodyCount; i++)
            {
                if (i == from) { continue; }
                string name = plannerWorld.BodyName(i) ?? string.Empty;
                if (name.IndexOf("mars", System.StringComparison.OrdinalIgnoreCase) >= 0) { destination = i; break; }
                if (destination < 0) { destination = i; }
            }

            if (destination < 0) { return "no target body"; }
            planner.Settings.Mode = PlannerMode.Transfer;
            planner.Settings.To = destination;
            bool found = planner.Search();
            if (found && draft && planner.BeginDraft())
            {
                // The refinement is a coroutine: give it frame budgets until it finishes (at most ~20 s).
                for (int frame = 0; frame < 400 && planner.Busy; frame++)
                {
                    planner.Tick(50d);
                    view.Tick(0.05f, 0d);
                    await Task.Delay(50);
                }
            }

            view.Tick(0.25f, 0d);
            await Task.Delay(300);
            string saved = SaveTarget(path);
            return saved + " | found=" + planner.WindowCount + " status='" + planner.Status + "'";
        }

        /// <summary>All three windows open at once, cascaded: the floating-workspace picture.</summary>
        public static async Task<string> ShootWindows()
        {
            if (!Resolve()) { return "rig not built"; }
            view.CloseAllTabs();
            view.ShowTab(NavTab.Frames);
            view.ShowTab(NavTab.Plan);
            view.ShowTab(NavTab.Planner);
            view.Tick(0.25f, 0d);
            await Task.Delay(250);
            return SaveTarget("AgentScripts/out/nav-windows.png");
        }

        public static async Task<string> ShootPlannerBottom()
        {
            if (!Resolve()) { return "rig not built"; }
            view.CloseAllTabs();
            view.ShowTab(NavTab.Planner);
            await Task.Delay(120);
            // Three columns (settings / map / result) each scroll on their own: take the last one, the result column.
            List<ScrollView> scrolls = go.GetComponent<UIDocument>().rootVisualElement.Query<ScrollView>(className: "planner-scroll").ToList();
            if (scrolls.Count == 0) { return "planner scroll not found"; }
            scrolls[scrolls.Count - 1].scrollOffset = new Vector2(0f, 2000f);
            await Task.Delay(200);
            return SaveTarget("AgentScripts/out/nav-planner-bottom.png");
        }

        public static async Task<string> ShootDropdown()
        {
            if (!Resolve()) { return "rig not built"; }
            view.CloseAllTabs();
            view.ShowTab(NavTab.Plan);
            await Task.Delay(120);
            var dd = go.GetComponent<UIDocument>().rootVisualElement.Q<DropdownField>("m-frame");
            if (dd == null) { return "m-frame not found"; }
            MethodInfo open = typeof(DropdownField).GetMethod("ShowMenu", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (open == null) { return "ShowMenu not found"; }
            open.Invoke(dd, null);
            await Task.Delay(250);
            return SaveTarget("AgentScripts/out/nav-dropdown.png");
        }

        /// <summary>Shows the rail caption without a real pointer (the event path is code-driven).</summary>
        public static async Task<string> ShootRailTip()
        {
            if (!Resolve()) { return "rig not built"; }
            view.CloseAllTabs();
            view.ShowTab(NavTab.Plan);
            await Task.Delay(120);
            VisualElement root = go.GetComponent<UIDocument>().rootVisualElement;
            Label tip = root.Q<Label>("rail-tip");
            if (tip == null) { return "rail-tip not found"; }
            tip.text = "Планировщик\nПоиск окон перелёта";
            tip.style.top = 136f;
            tip.AddToClassList("rail-tip--on");
            await Task.Delay(150);
            string saved = SaveTarget("AgentScripts/out/nav-rail-tip.png");
            tip.RemoveFromClassList("rail-tip--on");
            return saved;
        }

        public static async Task<string> ShootSideHidden()
        {
            if (!Resolve()) { return "rig not built"; }
            view.CloseAllTabs();
            view.ShowTab(NavTab.Plan);
            MethodInfo setSide = typeof(NavTabletView).GetMethod("SetSideVisible", BindingFlags.Instance | BindingFlags.NonPublic);
            if (setSide == null) { return "SetSideVisible not found"; }
            setSide.Invoke(view, new object[] { false });
            view.Tick(0.2f, 0d);
            await Task.Delay(200);
            string saved = SaveTarget("AgentScripts/out/nav-side-hidden.png");
            setSide.Invoke(view, new object[] { true });
            return saved;
        }

        private static async Task<string> Shoot(NavTab tab, string path)
        {
            if (!Resolve()) { return "rig not built"; }

            view.CloseAllTabs();
            view.ShowTab(tab);
            view.Tick(0.25f, 0d);

            // Two player-loop frames: layout, then the panel render into the target texture.
            await Task.Delay(250);
            return SaveTarget(path);
        }

        private static string SaveTarget(string path)
        {
            if (target == null) { return "no target texture"; }

            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = target;
            if (readback == null || readback.width != target.width || readback.height != target.height)
            {
                if (readback != null) { Object.Destroy(readback); }
                readback = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
            }

            readback.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            readback.Apply();
            RenderTexture.active = previous;

            string full = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllBytes(full, readback.EncodeToPNG());
            return "saved " + full;
        }

        private static bool Resolve()
        {
            if (view != null) { return true; }
            foreach (GameObject candidate in Object.FindObjectsByType<GameObject>())
            {
                if (candidate == null || candidate.name != "NavPreviewUI") { continue; }
                var doc = candidate.GetComponent<UIDocument>();
                var found = candidate.GetComponent<NavTabletView>();
                if (doc == null || found == null) { continue; }
                go = candidate;
                view = found;
                previewPanel = doc.panelSettings;
                target = previewPanel != null ? previewPanel.targetTexture : null;
                return true;
            }

            return false;
        }

        public static string Shutdown()
        {
            if (renderer != null) { renderer.Dispose(); renderer = null; }
            if (go != null) { Object.Destroy(go); go = null; }
            foreach (GameObject old in Object.FindObjectsByType<GameObject>())
            {
                if (old != null && old.name == "NavPreviewUI") { Object.Destroy(old); }
            }

            if (previewPanel != null) { Object.Destroy(previewPanel); previewPanel = null; }
            if (target != null) { target.Release(); Object.Destroy(target); target = null; }
            if (readback != null) { Object.Destroy(readback); readback = null; }
            view = null;
            planner = null;
            plannerWorld = null;
            return "closed";
        }
    }
}
