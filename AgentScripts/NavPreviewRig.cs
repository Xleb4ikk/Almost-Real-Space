using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Galilego.Events;
using Galilego.Planning;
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

            // Match the map view's pixel aspect at the 1280x720 reference (1262 x 632 UI = 1 px per unit),
            // so the preview does not stretch the map the way a mismatched texture would.
            renderer = new NavMapRenderer(1262, 632, false);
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

        /// <summary>The route window with a real direct transfer built end to end.</summary>
        public static Task<string> ShootRoute() { return ShootRouteResult(false, "AgentScripts/out/nav-route.png"); }

        /// <summary>The route window before any plan exists: the empty-state instructions.</summary>
        public static async Task<string> ShootRouteEmpty()
        {
            if (!Resolve()) { return "rig not built"; }
            view.CloseAllTabs();
            view.ShowTab(NavTab.Route);
            view.Tick(0.2f, 0d);
            await Task.Delay(350);
            return SaveTarget("AgentScripts/out/nav-route-empty.png");
        }

        /// <summary>The route window for a gravity assist: the flyby node selected and the scrub on it.</summary>
        public static Task<string> ShootRouteFlyby() { return ShootRouteResult(true, "AgentScripts/out/nav-route-flyby.png"); }

        /// <summary>Debug helper: put the capsule in a clean 200 km orbit so the planner accepts a plan.</summary>
        public static async Task<string> PrepareOrbit()
        {
            var runner = Object.FindAnyObjectByType<SimulationRunner>();
            var cheat = Object.FindAnyObjectByType<CheatMenu>();
            if (runner == null || cheat == null) { return "no runner/cheat"; }
            cheat.OrbitCapsule();
            for (int frame = 0; frame < 120; frame++)
            {
                await Task.Delay(50);
                if (runner.Regime == VesselRegime.Flying && runner.RawThrottle < 1e-6d) { break; }
            }

            // Let the seat / contact-zone frames settle before the planner samples the ship.
            await Task.Delay(800);
            if (view != null)
            {
                view.ShipMassKg = runner.Ship != null ? runner.Ship.Mass : view.ShipMassKg;
                view.ThrustN = runner.MainThrustNewtons > 0d ? runner.MainThrustNewtons : view.ThrustN;
            }

            return "regime=" + runner.Regime + " throttle=" + runner.RawThrottle
                + " body=" + (runner.DominantBody != null ? runner.DominantBody.Name : "?");
        }

        private static async Task<string> ShootRouteResult(bool flyby, string path)
        {
            if (!Resolve() || planner == null || plannerWorld == null) { return "rig not built"; }
            view.CloseAllTabs();
            view.ShowTab(NavTab.Route);

            int from = plannerWorld.ShipBody();
            int parent = from >= 0 ? plannerWorld.ParentOf(from) : -1;
            int target = -1, via = -1;
            for (int i = 0; i < plannerWorld.BodyCount; i++)
            {
                if (i == from || plannerWorld.ParentOf(i) != parent) { continue; }
                if (target < 0) { via = i; }
                target = i;
            }

            if (target >= 0 && via == target) { via = -1; }
            if (target < 0)
            {
                // The ship may be on a moon: fall back to any body with a common parent.
                for (int i = 0; i < plannerWorld.BodyCount && target < 0; i++)
                {
                    if (i == from || i == parent || plannerWorld.ParentOf(i) < 0) { continue; }
                    target = i;
                }
            }

            if (flyby && via < 0) { return "no third body for a flyby"; }
            if (target < 0) { return "no target body"; }

            planner.Settings.Mode = flyby ? PlannerMode.Flyby : PlannerMode.Transfer;
            planner.Settings.To = target;
            planner.Settings.Vias.Clear();
            if (flyby && via >= 0) { planner.Settings.Vias.Add(via); }
            bool found = planner.Search();
            PlanDraft draft = null;
            if (found && planner.BeginDraft())
            {
                for (int frame = 0; frame < 400 && planner.Busy; frame++)
                {
                    planner.Tick(50d);
                    view.Tick(0.05f, 0d);
                    await Task.Delay(50);
                }

                draft = planner.Draft;
            }

            // A far flyby window can make the n-body refinement throw (a planner-side issue); for the
            // preview, fall back to the patch-conic draft so the route window itself can be checked.
            if (flyby && (draft == null || !draft.Valid) && planner.Routes.Count > 0 && planner.Selected >= 0 && planner.Selected < planner.Routes.Count)
            {
                RouteSolution sel = planner.Routes[planner.Selected];
                RouteSpec rspec = sel.Spec;
                var rq = new RouteRequest
                {
                    From = planner.FromBody, To = planner.Settings.To,
                    Capture = rspec != null ? rspec.Capture : CaptureKind.None,
                    ArrivalAltitudeM = rspec != null ? rspec.ParkRadiusTo - plannerWorld.Radius(rspec.Bodies[rspec.Bodies.Length - 1]) : planner.Settings.ArrivalAltitudeKm * 1e3,
                    CaptureEccentricity = rspec != null ? rspec.CaptureEccentricity : 0d,
                };
                draft = MultiFlybyPlanner.MakeDraft(planner.World, rq, rspec, sel, null);
            }

            var swRoute = new System.Diagnostics.Stopwatch();
            swRoute.Start();
            var route = NavRouteBuilder.Build(planner.World, planner.Propagator, draft, planner.Settings,
                planner.FromBody, view.ShipMassKg, view.ThrustN, view.IspS);
            swRoute.Stop();
            view.SetRoute(route);
            if (route.Valid && route.Nodes.Count > 0)
            {
                int node = flyby ? 2 : route.Nodes.Count - 1;
                view.SelectRouteNode(System.Math.Min(node, route.Nodes.Count - 1));
            }

            view.Tick(0.2f, 0d);
            await Task.Delay(400);
            string saved = SaveTarget(path);
            return saved + " | found=" + found + " status='" + planner.Status + "' route=" + route.Valid
                + " nodes=" + route.Nodes.Count + " path=" + route.Path.Count + " note='" + route.Note
                + "' warn='" + route.Warning + "' buildMs=" + swRoute.ElapsedMilliseconds;
        }

        public static string DiagRoute()
        {
            if (!Resolve() || planner == null || plannerWorld == null) { return "rig not built"; }
            var swBuild = new System.Diagnostics.Stopwatch();
            swBuild.Start();
            var route = NavRouteBuilder.Build(planner.World, planner.Propagator, planner.Draft, planner.Settings,
                planner.FromBody, view.ShipMassKg, view.ThrustN, view.IspS);
            swBuild.Stop();
            const double Au = 1.495978707e11d;
            var sb = new StringBuilder();
            sb.AppendLine("buildMs=" + swBuild.ElapsedMilliseconds + " valid=" + route.Valid + " from=" + route.FromBody
                + " via=" + route.ViaBody + " to=" + route.ToBody
                + " parent=" + route.ParentBody + " flightD=" + (route.FlightSeconds / 86400d).ToString("F3"));
            sb.AppendLine("basis R=" + route.Right + " U=" + route.Up);
            for (int i = 0; i < route.Bodies.Count; i++)
            {
                var b = route.Bodies[i];
                double r0 = b.Orbit.Count > 0 ? b.Orbit[0].Magnitude / Au : 0d;
                double t0 = b.Track.Count > 0 ? b.Track[0].Magnitude / Au : 0d;
                double t1 = b.Track.Count > 0 ? b.Track[b.Track.Count - 1].Magnitude / Au : 0d;
                sb.AppendLine("body " + b.Index + " " + b.Name + " orbit=" + b.Orbit.Count + " r0=" + r0.ToString("F4")
                    + " track=" + b.Track.Count + " t0=" + t0.ToString("F4") + " t1=" + t1.ToString("F4")
                    + " flags=" + (b.IsParent ? "P" : "") + (b.IsFrom ? "F" : "") + (b.IsVia ? "V" : "") + (b.IsTo ? "T" : ""));
            }

            double min = double.MaxValue, max = 0d;
            for (int i = 0; i < route.Path.Count; i++)
            {
                double r = route.Path[i].RelPos.Magnitude / Au;
                min = System.Math.Min(min, r); max = System.Math.Max(max, r);
            }

            sb.AppendLine("path=" + route.Path.Count + " rmin=" + min.ToString("F4") + " rmax=" + max.ToString("F4"));
            if (route.Path.Count > 0)
            {
                sb.AppendLine("path first r=" + (route.Path[0].RelPos.Magnitude / Au).ToString("F4")
                    + " last r=" + (route.Path[route.Path.Count - 1].RelPos.Magnitude / Au).ToString("F4"));
            }

            for (int i = 0; i < route.Nodes.Count; i++)
            {
                var n = route.Nodes[i];
                sb.AppendLine("node " + n.Number + " " + n.Role + " t=" + (n.SinceDepartS / 86400d).ToString("F3")
                    + "d r=" + (n.RelPos.Magnitude / Au).ToString("F4") + " dv=" + n.DvMps.ToString("F0")
                    + " frame=" + n.FrameName);
            }

            if (route.Valid && route.Path.Count > 0)
            {
                int mid = route.Path.Count / 2;
                route.Project(route.Path[mid].RelPos, out double x, out double y);
                sb.AppendLine("mid planar=" + (x / Au).ToString("F4") + "," + (y / Au).ToString("F4"));
            }

            if (go != null)
            {
                var doc = go.GetComponent<UIDocument>();
                var plot = doc != null ? doc.rootVisualElement.Q<NavRoutePlot>("route-plot") : null;
                if (plot != null)
                {
                    sb.AppendLine("plot: " + plot.DebugInfo + " world=" + plot.worldBound);
                }
                else { sb.AppendLine("plot not found"); }
            }

            return sb.ToString();
        }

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
            int parent = from >= 0 ? plannerWorld.ParentOf(from) : -1;
            int destination = -1;
            for (int i = 0; i < plannerWorld.BodyCount; i++)
            {
                if (i == from) { continue; }
                if (parent >= 0 && plannerWorld.ParentOf(i) != parent) { continue; }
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

        /// <summary>Gravity-assist mode before any search: search is the one primary key, build is disabled.</summary>
        public static async Task<string> ShootPlannerFlybyEmpty()
        {
            if (!Resolve() || planner == null || plannerWorld == null) { return "rig not built"; }
            view.CloseAllTabs();
            view.ShowTab(NavTab.Planner);
            view.SetMaximized(NavTab.Planner, true);

            int from = plannerWorld.ParentOf(plannerWorld.ShipBody()) >= 0 ? plannerWorld.ShipBody() : -1;
            int parent = from >= 0 ? plannerWorld.ParentOf(from) : -1;
            int target = -1, aeon = -1;
            for (int i = 0; i < plannerWorld.BodyCount; i++)
            {
                if (plannerWorld.ParentOf(i) != parent) { continue; }
                string n = plannerWorld.BodyName(i) ?? string.Empty;
                if (n.IndexOf("Metus", System.StringComparison.OrdinalIgnoreCase) >= 0) { target = i; }
                if (n.IndexOf("Aeolus", System.StringComparison.OrdinalIgnoreCase) >= 0) { aeon = i; }
            }
            if (target < 0) { return "no target body"; }

            planner.Settings.Mode = PlannerMode.Flyby;
            planner.Settings.To = target;
            planner.Settings.OptimizeOrder = true;
            planner.Settings.LimitFlightTime = false;
            planner.Settings.Vias.Clear();
            if (aeon >= 0) { planner.Settings.Vias.Add(aeon); }
            planner.Clear("Тело пролёта изменено: найдите маршруты заново.");
            view.Tick(0.25f, 0d);
            await Task.Delay(350);
            return SaveTarget("AgentScripts/out/nav-planner-flyby-empty.png");
        }

        public static Task<string> ShootPlannerFlyby() { return ShootPlannerFlybyResult(true, new[] { -1 }, false, 0d, "AgentScripts/out/nav-planner-flyby.png"); }

        public static Task<string> ShootPlannerFlybyNormal() { return ShootPlannerFlybyResult(false, new[] { -1 }, false, 0d, "AgentScripts/out/nav-planner-flyby-normal.png"); }

        public static Task<string> ShootPlannerFlybyLimit() { return ShootPlannerFlybyResult(true, new[] { -1 }, true, 900d, "AgentScripts/out/nav-planner-flyby-limit.png"); }

        public static Task<string> ShootPlannerFlybyTwo() { return ShootPlannerFlybyResult(true, new[] { -2, -1 }, false, 0d, "AgentScripts/out/nav-planner-flyby-two.png"); }

        /// <summary>
        /// Preview of the gravity-assist route planner. viaSpec entries: -1 = Aeolus, -2 = the start body,
        /// any other value = explicit body index.
        /// </summary>
        private static async Task<string> ShootPlannerFlybyResult(bool maximize, int[] viaSpec, bool limit, double maxDays, string path)
        {
            if (!Resolve() || planner == null || plannerWorld == null) { return "rig not built"; }
            view.CloseAllTabs();
            view.ShowTab(NavTab.Planner);
            view.SetMaximized(NavTab.Planner, maximize);

            int from = plannerWorld.ParentOf(plannerWorld.ShipBody()) >= 0 ? plannerWorld.ShipBody() : -1;
            int parent = from >= 0 ? plannerWorld.ParentOf(from) : -1;
            int target = -1, aeon = -1;
            for (int i = 0; i < plannerWorld.BodyCount; i++)
            {
                if (plannerWorld.ParentOf(i) != parent) { continue; }
                string n = plannerWorld.BodyName(i) ?? string.Empty;
                if (n.IndexOf("Metus", System.StringComparison.OrdinalIgnoreCase) >= 0) { target = i; }
                if (n.IndexOf("Aeolus", System.StringComparison.OrdinalIgnoreCase) >= 0) { aeon = i; }
            }

            if (target < 0) { return "no target body"; }
            planner.Settings.Mode = PlannerMode.Flyby;
            planner.Settings.To = target;
            planner.Settings.OptimizeOrder = true;
            planner.Settings.LimitFlightTime = limit;
            planner.Settings.MaxFlightDays = maxDays > 0d ? maxDays : 900d;
            planner.Settings.StayAtBody = true;
            planner.Settings.Vias.Clear();
            foreach (int spec in viaSpec)
            {
                int b = spec == -1 ? aeon : spec == -2 ? from : spec;
                if (b >= 0) { planner.Settings.Vias.Add(b); }
            }

            var sw = System.Diagnostics.Stopwatch.StartNew();
            bool found = planner.Search();
            sw.Stop();
            view.Tick(0.25f, 0d);
            await Task.Delay(350);
            string saved = SaveTarget(path);
            return saved + " | found=" + found + " routes=" + planner.WindowCount + " ms=" + sw.ElapsedMilliseconds
                + " status='" + planner.Status + "'";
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
                if (planner == null)
                {
                    planner = view.PlannerController;
                    plannerWorld = planner != null ? planner.World as GamePlannerWorld : null;
                }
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
