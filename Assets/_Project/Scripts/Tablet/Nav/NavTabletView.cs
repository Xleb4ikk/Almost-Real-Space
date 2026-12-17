using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace Galilego.Tablet
{
    /// <summary>Floating windows of the navigation tablet.</summary>
    public enum NavTab { Frames = 0, Plan = 1, Planner = 2, Route = 3 }

    /// <summary>
    /// UI Toolkit view of the navigation tablet. Binds <see cref="NavState"/> to NavTablet.uxml / NavTablet.uss.
    ///
    /// Layout rule: a full-bleed map with floating tool windows over the tablet screen. The stage (top bar, map,
    /// line-length bar) always fills the screen; the map never gives width to a dock. The right-edge rail
    /// toggles each window (bodies / maneuver plan / planner), several windows can be open at once,
    /// they are dragged by their title bar, resized from any edge/corner, keep their last position and size
    /// and stack in the order they were touched. The map HUD (legend, scale, compass, status) is vector UI
    /// in four reserved map corners.
    ///
    /// It does not draw the map: a map renderer produces a texture that is passed to <see cref="SetMapTexture"/>
    /// and its HUD description to <see cref="SetHud"/>; the map controller listens to the Map* events (drag, zoom, hover).
    /// </summary>
    public sealed class NavTabletView : MonoBehaviour
    {
        [SerializeField] private UIDocument document;
        [SerializeField] private VisualTreeAsset maneuverCard;

        public NavState State { get; } = new NavState();

        /// <summary>The view is bound to a live UIDocument and can be ticked.</summary>
        public bool Bound { get { return bound; } }

        /// <summary>Seconds since mission start (shown as T+). Feed it from the simulation clock.</summary>
        public double MissionSeconds;

        /// <summary>Universe seconds from the game epoch (shown as the in-world date via NavState.WorldEpochUtc).</summary>
        public double UniverseSeconds;

        /// <summary>For burn times (rocket equation). Replace with per-stage data from DvTabletAdapter.</summary>
        public double ShipMassKg = 14000d;
        public double ThrustN = 40000d;
        public double IspS = 330d;

        public event Action<int> FrameChanged;
        public event Action<int> CenterChanged;
        public event Action<int> OrbitToggled;
        public event Action<Maneuver> ManeuverDue;
        public event Action<Vector2> MapDragged;         // pixel delta; always a turntable rotation
        public event Action<Vector2, float> MapZoomed;   // cursor position (unused for the pivot), wheel delta
        public event Action<Vector2> MapHovered;         // cursor position in map (for picking planets / markers)
        public event Action MapPointerLeft;
        public event Action PlannerClosed;
        public event Action MapReset;                    // double-click or the "reset view" button: back to the default view

        private sealed class Card
        {
            public Maneuver M;
            public VisualElement Root;   // TemplateContainer returned by Instantiate()
            public VisualElement Box;    // the card itself (.mc) inside it: planner extras and the conflict outline go here
            public Label Num, Title, Dv, Burn;
            public TextField FieldT;
            public readonly TextField[] FieldDv = new TextField[3];
            public RateSliderElement SlT;
            public readonly RateSliderElement[] SlDv = new RateSliderElement[3];

            // Строка манёвра планировщика (создаётся кодом, в карточке UXML её нет): подпись, СК манёвра, «вернуть решение».
            public Label PlannerInfo;
            public VisualElement PlannerRow;
            public DropdownField PlannerFrame;
            public Button PlannerRestore;
        }

        private sealed class FrameRow
        {
            public int Id;
            public bool CanToggle;
            public VisualElement Root, Switch;
            public Button Center, Isk;
        }

        private sealed class TabDef
        {
            public NavTab Id;
            public string Slug;
            public string Title;
            public string Subtitle;
            public float Width;
            public float Height;
            public float MinWidth;
            public float MinHeight;
            public int Cascade;
        }

        // Visual order of the rail. Append a window here and add #tab-<slug> + #win-<slug>
        // (with its #page-<slug>) to the UXML; binding is by name, not by enum index, so the
        // rail can grow without a switch.
        private static readonly TabDef[] Tabs =
        {
            new TabDef { Id = NavTab.Frames, Slug = "frames", Title = "Тела", Subtitle = "Центр и системы координат", Width = 350f, Height = 330f, MinWidth = 300f, MinHeight = 280f, Cascade = 0 },
            new TabDef { Id = NavTab.Plan, Slug = "plan", Title = "План полёта", Subtitle = "Манёвры и отжиги", Width = 390f, Height = 380f, MinWidth = 320f, MinHeight = 300f, Cascade = 1 },
            // The route is the mission diagram: a 2D sheet, a scrubber and the selected burn. It is wider than
            // the plan list because the path needs room to read, but never as large as the planner workspace.
            new TabDef { Id = NavTab.Route, Slug = "route", Title = "Маршрут", Subtitle = "Схема системы и траектория полёта", Width = 700f, Height = 540f, MinWidth = 430f, MinHeight = 400f, Cascade = 2 },
            // The planner is a workspace, not a side panel: it opens large (plot + parameters + result side by side)
            // and starts at the top left of the free area so it does not hide the rail or the other windows' bars.
            new TabDef { Id = NavTab.Planner, Slug = "planner", Title = "Планировщик", Subtitle = "Поиск окон перелёта", Width = 940f, Height = 500f, MinWidth = 560f, MinHeight = 360f, Cascade = 0 },
        };

        private const float WindowMinWidth = 280f;
        private const float WindowMinHeight = 280f;
        private const float ResizeEdgePx = 6f;
        private const float ResizeCornerPx = 13f;
        private const float RailWidth = 36f;

        /// <summary>Gap between a maximized window and the screen edge / the rail.</summary>
        private const float WorkspaceGap = 8f;

        [Flags]
        private enum ResizeSide
        {
            None = 0,
            Left = 1,
            Right = 2,
            Top = 4,
            Bottom = 8,
        }

        /// <summary>A floating window over the map: chrome, remembered position and drag state.</summary>
        private sealed class NavWindow
        {
            public NavTab Tab;
            public VisualElement Element;
            public VisualElement Bar;
            public bool Open;
            public bool Positioned;
            public Vector2 Pos;
            public float Width;
            public float Height;
            public float FittedWidth;
            public float FittedHeight;
            public float MinWidth = WindowMinWidth;
            public float MinHeight = WindowMinHeight;
            public int Cascade;

            /// <summary>Fills the workspace (below the top bar, left of the rail); Pos/size are then derived, not remembered.</summary>
            public bool Maximized;
            public Vector2 RestorePos;
            public Button MaxButton;
            public NavWinGlyph MaxGlyph;
            public Label Sub;
        }

        private readonly List<Card> cards = new List<Card>();
        private readonly List<FrameRow> frameRows = new List<FrameRow>();
        private readonly Dictionary<NavTab, VisualElement> pages = new Dictionary<NavTab, VisualElement>();
        private readonly Dictionary<NavTab, Button> tabButtons = new Dictionary<NavTab, Button>();
        private readonly Dictionary<NavTab, NavTabIcon> tabIcons = new Dictionary<NavTab, NavTabIcon>();
        private readonly Dictionary<NavTab, NavWindow> windows = new Dictionary<NavTab, NavWindow>();

        private VisualElement root, mapView, mapRoot, side, windowsHost, cursorSurface;
        private Label tip, mission, worldDate, sDv, sBurn, sNext, banner, chipCenterV, chipFrameV, sideToggleLabel;
        private Label planBadge, railTip;
        private VisualElement planEmpty;
        private ScrollView planList, framesList;
        private TextField fForecast, fHistory;
        private RateSliderElement slForecast, slHistory;
        private DropdownField mFrame;
        private int maneuverFrame;
        private PlannerController plannerController;
        private PlannerView planner;
        private Func<double> plannerShipDv;

        // Route window (mission diagram). It reads NavRouteModel; it never builds physics itself.
        private NavRoutePlot routePlot;
        private NavScrub routeScrub;
        private Label routeDay, routeDayTotal, routeDaySub, routeDate, routeDateSub, routeEndDay, routeLegend, routePathLegend, routeHint, routeEmptyT;
        private VisualElement routeEmpty, routeCard, routeCardEmpty, routeCardBody;
        private Label routeCardNum, routeCardTitle, routeCardWhen, routeCardDv, routeCardFrame, routeCardBurn, routeCardSpeed, routeCardSub;
        private NavRouteModel routeModel;
        private double routeScrubSeconds;
        private int routeSelected = -1;
        private bool bound;
        private float refreshTimer;
        private Texture lastMapTexture;
        private Label lForecast;
        private bool forecastAvailable = true;
        private NavTab tab = NavTab.Plan;
        private bool sideVisible = true;
        private int bannerConflict = -2;
        private NavWindow focusedWindow;
        private NavWindow draggingWindow;
        private int dragPointerId = -1;
        private NavWindow resizingWindow;
        private ResizeSide resizeSides;
        private int resizePointerId = -1;
        private Vector2 resizeStartPointer;
        private Vector2 resizeStartPos;
        private Vector2 resizeStartSize;

        // map HUD
        private VisualElement hudLegend, hudRows, hudCompass, hudNoteCard, hudScaleHost, hudScaleBar;
        private Label hudTitle, hudNorth, hudTilt, hudNote, hudScaleText;
        private NavHud hudSource;
        private string hudSignature = string.Empty;
        private float hudScalePx = -1f;

        /// <summary>
        /// False when there is nothing to predict (no ship / no support point): the
        /// slider must say so instead of silently changing a value that draws nothing.
        /// A landed craft still has a forecast — its site path over the ephemerides.
        /// </summary>
        public bool ForecastAvailable
        {
            get { return forecastAvailable; }
            set
            {
                if (forecastAvailable == value)
                {
                    return;
                }

                forecastAvailable = value;
                ApplyForecastAvailability();
            }
        }

        /// <summary>Create the view on an inactive object, then activate it (UIDocument builds the tree on enable).</summary>
        public void Configure(UIDocument doc, VisualTreeAsset card)
        {
            document = doc;
            maneuverCard = card;
        }

        private void OnEnable()
        {
            TryBind();
        }

        private void OnDisable()
        {
            NavCursor.Reset();
        }

        private void OnDestroy()
        {
            NavCursor.Reset();
        }

        /// <summary>The tablet overlay is closing or another screen took the cursor: restore the game cursor.</summary>
        public void ResetCursor()
        {
            NavCursor.Reset();
        }

        private void Start()
        {
            TryBind();
        }

        private void Update()
        {
            if (!bound)
            {
                TryBind();
            }

            if (planner != null) { planner.Tick(); }
        }

        // ------------------------------------------------------------------ floating windows

        /// <summary>The window that was touched last (kept for the rail's own state).</summary>
        public NavTab CurrentTab { get { return tab; } }

        /// <summary>Opens a window and brings it to the front. It never closes an open window.</summary>
        public void ShowTab(NavTab target)
        {
            if (target == NavTab.Planner && planner == null) { return; }
            NavWindow window;
            if (!windows.TryGetValue(target, out window)) { return; }
            HideRailTip();
            SetWindowOpen(window, true, true);
        }

        /// <summary>A rail key: shows the window when it is closed, hides it when it is open.</summary>
        public void ToggleTab(NavTab target)
        {
            if (target == NavTab.Planner && planner == null) { return; }
            NavWindow window;
            if (!windows.TryGetValue(target, out window)) { return; }
            HideRailTip();
            SetWindowOpen(window, !window.Open, true);
        }

        /// <summary>Maximizes or restores an open window: the same as the title-bar key or a double click on the bar.</summary>
        public void SetMaximized(NavTab target, bool maximized)
        {
            NavWindow window;
            if (!windows.TryGetValue(target, out window) || !window.Open || window.Maximized == maximized) { return; }
            ToggleMaximize(window);
        }

        /// <summary>Closes every window; their positions are kept for the next opening.</summary>
        public void CloseAllTabs()
        {
            var all = new NavWindow[windows.Count];
            windows.Values.CopyTo(all, 0);
            for (int i = 0; i < all.Length; i++) { SetWindowOpen(all[i], false, false); }
        }

        private void SetWindowOpen(NavWindow window, bool open, bool focus)
        {
            if (window == null) { return; }
            if (open == window.Open)
            {
                if (open && focus) { FocusWindow(window); }
                return;
            }

            if (open)
            {
                if (!sideVisible) { SetSideVisible(true); }
                FitWindowToHost(window);
                if (!window.Positioned)
                {
                    // First opening: a right-aligned cascade. Afterwards the window keeps
                    // wherever the player dragged it, also across closing and reopening.
                    window.Pos = DefaultWindowPos(window);
                    window.Positioned = true;
                }

                window.Pos = ClampWindowPos(window, window.Pos);
                ApplyWindowPos(window);
                window.Element.RemoveFromClassList("is-hidden");
                window.Open = true;
                if (window.Tab == NavTab.Planner && planner != null) { planner.Open(); }
                if (focus) { FocusWindow(window); }
            }
            else
            {
                window.Open = false;
                if (resizingWindow == window) { FinishResize(window); }
                if (window.Tab == NavTab.Planner && planner != null) { planner.Close(); }
                window.Element.AddToClassList("is-hidden");
                if (focusedWindow == window)
                {
                    focusedWindow = null;
                    FocusTopWindow();
                }
            }

            ApplyTabs();
        }

        private void ApplyTabs()
        {
            foreach (KeyValuePair<NavTab, Button> pair in tabButtons)
            {
                if (pair.Value == null) { continue; }
                NavWindow window;
                bool on = windows.TryGetValue(pair.Key, out window) && window.Open;
                pair.Value.EnableInClassList("tab--on", on);
                NavTabIcon icon;
                if (tabIcons.TryGetValue(pair.Key, out icon) && icon != null) { icon.MarkDirtyRepaint(); }
            }

            UpdateTabBadge();
        }

        private void FocusWindow(NavWindow window)
        {
            if (window == null || !window.Open) { return; }
            focusedWindow = window;
            tab = window.Tab;
            VisualElement parent = window.Element.parent;
            if (parent != null && parent.IndexOf(window.Element) != parent.childCount - 1)
            {
                window.Element.BringToFront();
            }

            foreach (KeyValuePair<NavTab, NavWindow> pair in windows)
            {
                if (pair.Value == null) { continue; }
                pair.Value.Element.EnableInClassList("win--focus", pair.Value == window);
                RepaintWindowChrome(pair.Value);
            }
        }

        /// <summary>
        /// The grip and resize marks are Painter2D elements: an inherited <c>color</c> change does
        /// not repaint custom content by itself (the same reason NavTabIcon repaints on rail changes).
        /// </summary>
        private static void RepaintWindowChrome(NavWindow window)
        {
            if (window == null) { return; }
            NavWindowGrip grip = window.Element.Q<NavWindowGrip>();
            if (grip != null) { grip.MarkDirtyRepaint(); }
            NavResizeGrip resize = window.Element.Q<NavResizeGrip>();
            if (resize != null) { resize.MarkDirtyRepaint(); }
            if (window.MaxGlyph != null) { window.MaxGlyph.MarkDirtyRepaint(); }
        }

        private void FocusTopWindow()
        {
            NavWindow top = null;
            if (windowsHost != null)
            {
                for (int i = windowsHost.childCount - 1; i >= 0 && top == null; i--)
                {
                    VisualElement child = windowsHost[i];
                    foreach (NavWindow candidate in windows.Values)
                    {
                        if (candidate.Open && candidate.Element == child) { top = candidate; break; }
                    }
                }
            }

            focusedWindow = null;
            foreach (NavWindow candidate in windows.Values)
            {
                candidate.Element.EnableInClassList("win--focus", candidate == top);
                RepaintWindowChrome(candidate);
            }

            if (top != null) { tab = top.Tab; }
        }

        /// <summary>
        /// The windows host is the map well itself (USS: below the top bar, above the trail bar), so a window can
        /// never cover the clocks or the forecast/history sliders. This is the map's inset inside that host
        /// (about the 1 px map border); 0 until the first layout pass.
        /// </summary>
        private float MapInsetTop()
        {
            if (windowsHost == null || mapView == null || !(mapView.worldBound.height > 1f)) { return 0f; }
            return Mathf.Max(0f, mapView.worldBound.y - windowsHost.worldBound.y);
        }

        private Vector2 DefaultWindowPos(NavWindow window)
        {
            float hostWidth = windowsHost != null ? windowsHost.resolvedStyle.width : 1280f;
            if (!(hostWidth > 1f)) { hostWidth = 1280f; }

            // Start just left of the rail and inside the map well; after that the window is free.
            float x = hostWidth - RailWidth - 12f - (window.Cascade * 26f) - window.FittedWidth;
            float y = WorkspaceGap + (window.Cascade * 24f);
            return new Vector2(x, y);
        }

        /// <summary>
        /// A window has a preferred size, but it must never be larger than the screen:
        /// on a short (ultra-wide) panel the plate shrinks instead of painting off-screen.
        /// </summary>
        private void FitWindowToHost(NavWindow window)
        {
            if (window.Maximized)
            {
                ApplyMaximized(window);
                return;
            }

            float hostWidth = windowsHost != null ? windowsHost.resolvedStyle.width : 0f;
            float hostHeight = windowsHost != null ? windowsHost.resolvedStyle.height : 0f;
            float width = Mathf.Max(window.Width, window.MinWidth);
            float height = Mathf.Max(window.Height, window.MinHeight);
            if (hostWidth > 1f) { width = Mathf.Min(width, hostWidth); }
            // Leave a small margin of map above and below, like the maximized window does.
            if (hostHeight > 1f) { height = Mathf.Min(height, Mathf.Max(WindowMinHeight, hostHeight - (2f * WorkspaceGap))); }
            if (Mathf.Approximately(window.FittedWidth, width) && Mathf.Approximately(window.FittedHeight, height))
            {
                return;
            }

            window.FittedWidth = width;
            window.FittedHeight = height;
            window.Element.style.width = width;
            window.Element.style.height = height;
        }

        private Vector2 ClampWindowPos(NavWindow window, Vector2 pos)
        {
            if (window.Maximized) { return window.Pos; }
            float hostWidth = windowsHost != null ? windowsHost.resolvedStyle.width : 0f;
            float hostHeight = windowsHost != null ? windowsHost.resolvedStyle.height : 0f;
            if (!(hostWidth > 1f) || !(hostHeight > 1f))
            {
                return new Vector2(Mathf.Max(0f, pos.x), Mathf.Max(0f, pos.y));
            }

            float maxX = Mathf.Max(0f, hostWidth - window.FittedWidth);
            float maxY = Mathf.Max(0f, hostHeight - window.FittedHeight);
            return new Vector2(Mathf.Clamp(pos.x, 0f, maxX), Mathf.Clamp(pos.y, 0f, maxY));
        }

        private static void ApplyWindowPos(NavWindow window)
        {
            window.Element.style.left = window.Pos.x;
            window.Element.style.top = window.Pos.y;
        }

        /// <summary>The area a maximized window fills: the whole map well, left of the rail, with a small gap all round.</summary>
        private Rect WorkspaceRect()
        {
            float hostWidth = windowsHost != null ? windowsHost.resolvedStyle.width : 0f;
            float hostHeight = windowsHost != null ? windowsHost.resolvedStyle.height : 0f;
            if (!(hostWidth > 1f)) { hostWidth = 1280f; }
            if (!(hostHeight > 1f)) { hostHeight = 634f; }
            float top = Mathf.Max(WorkspaceGap, MapInsetTop());
            float left = WorkspaceGap;
            float right = hostWidth - RailWidth - WorkspaceGap;
            float bottom = hostHeight - WorkspaceGap;
            return new Rect(left, top, Mathf.Max(WindowMinWidth, right - left), Mathf.Max(WindowMinHeight, bottom - top));
        }

        private void ApplyMaximized(NavWindow window)
        {
            Rect r = WorkspaceRect();
            window.FittedWidth = r.width;
            window.FittedHeight = r.height;
            window.Pos = r.position;
            window.Element.style.width = r.width;
            window.Element.style.height = r.height;
            ApplyWindowPos(window);
        }

        /// <summary>Maximize to the workspace / restore the remembered size and position. Also bound to a double click on the title bar.</summary>
        private void ToggleMaximize(NavWindow window)
        {
            if (window == null || !window.Open) { return; }
            if (resizingWindow == window) { FinishResize(window); }
            if (draggingWindow == window) { draggingWindow = null; dragPointerId = -1; }

            if (!window.Maximized)
            {
                window.RestorePos = window.Pos;
                window.Maximized = true;
                ApplyMaximized(window);
            }
            else
            {
                window.Maximized = false;
                FitWindowToHost(window);
                window.Pos = ClampWindowPos(window, window.RestorePos);
                ApplyWindowPos(window);
            }

            window.Element.EnableInClassList("win--max", window.Maximized);
            UpdateMaxButton(window);
            FocusWindow(window);
            HideRailTip();
        }

        private static void UpdateMaxButton(NavWindow window)
        {
            if (window.MaxButton == null) { return; }
            window.MaxButton.tooltip = window.Maximized
                ? "Вернуть прежний размер"
                : "Развернуть на весь экран (двойной щелчок по заголовку)";
            if (window.MaxGlyph != null) { window.MaxGlyph.Restore = window.Maximized; }
        }

        private void OnWindowBarDown(NavWindow window, PointerDownEvent e)
        {
            if (e.button != 0 || !window.Open) { return; }

            // The bar is the drag handle; a control inside it (the maximize key) must not start a drag.
            var target = e.target as VisualElement;
            if (target != null && (target is Button || target.GetFirstAncestorOfType<Button>() != null)) { return; }

            if (e.clickCount == 2)   // not >= 2: a fast triple click would maximize and then restore
            {
                ToggleMaximize(window);
                e.StopPropagation();
                return;
            }

            FocusWindow(window);
            HideRailTip();
            if (window.Maximized) { return; }   // a maximized window is not dragged
            draggingWindow = window;
            dragPointerId = e.pointerId;
            window.Bar.CapturePointer(e.pointerId);
            e.StopPropagation();
        }

        private void OnWindowBarMove(NavWindow window, PointerMoveEvent e)
        {
            if (draggingWindow != window || dragPointerId != e.pointerId) { return; }
            if (!window.Bar.HasPointerCapture(e.pointerId)) { return; }
            window.Pos = ClampWindowPos(window, window.Pos + (Vector2)e.deltaPosition);
            ApplyWindowPos(window);
            NavCursor.Apply(NavCursorKind.Move);
            e.StopPropagation();
        }

        private void OnWindowBarUp(NavWindow window, PointerUpEvent e)
        {
            if (window.Bar.HasPointerCapture(e.pointerId)) { window.Bar.ReleasePointer(e.pointerId); }
            if (draggingWindow != window) { return; }
            draggingWindow = null;
            dragPointerId = -1;
            window.Pos = ClampWindowPos(window, window.Pos);
            ApplyWindowPos(window);
            UpdateCursor(e.target as VisualElement, e.position);
        }

        /// <summary>
        /// The window root sees the pointer first: it raises the plate on every click and starts
        /// a resize when the pointer is inside the edge band. A child (scrollbar, field, bar)
        /// only gets the event when no resize started.
        /// </summary>
        private void OnWindowPointerDown(NavWindow window, PointerDownEvent e)
        {
            if (window == null) { return; }
            FocusWindow(window);
            if (e.button != 0 || !window.Open || resizingWindow != null) { return; }

            // The maximize key sits close to the top-right corner band: it must stay clickable.
            if (window.MaxButton != null && window.MaxButton.worldBound.Contains(e.position)) { return; }
            ResizeSide sides = HitResizeSide(window, e.position);
            if (sides == ResizeSide.None) { return; }

            resizingWindow = window;
            resizeSides = sides;
            resizePointerId = e.pointerId;
            resizeStartPointer = e.position;
            resizeStartPos = window.Pos;
            resizeStartSize = new Vector2(window.FittedWidth, window.FittedHeight);
            window.Element.CapturePointer(e.pointerId);
            e.StopPropagation();
        }

        private static ResizeSide HitResizeSide(NavWindow window, Vector2 panelPoint)
        {
            if (window.Maximized) { return ResizeSide.None; }
            Rect bounds = window.Element.worldBound;
            bool nearLeft = panelPoint.x <= bounds.xMin + ResizeCornerPx;
            bool nearRight = panelPoint.x >= bounds.xMax - ResizeCornerPx;
            bool nearTop = panelPoint.y <= bounds.yMin + ResizeCornerPx;
            bool nearBottom = panelPoint.y >= bounds.yMax - ResizeCornerPx;

            // The visible 14x14 corner grip is a bigger target than the 7 px edge band.
            if (nearLeft && nearTop) { return ResizeSide.Left | ResizeSide.Top; }
            if (nearRight && nearTop) { return ResizeSide.Right | ResizeSide.Top; }
            if (nearLeft && nearBottom) { return ResizeSide.Left | ResizeSide.Bottom; }
            if (nearRight && nearBottom) { return ResizeSide.Right | ResizeSide.Bottom; }

            ResizeSide sides = ResizeSide.None;
            if (panelPoint.x <= bounds.xMin + ResizeEdgePx) { sides |= ResizeSide.Left; }
            else if (panelPoint.x >= bounds.xMax - ResizeEdgePx) { sides |= ResizeSide.Right; }
            if (panelPoint.y <= bounds.yMin + ResizeEdgePx) { sides |= ResizeSide.Top; }
            else if (panelPoint.y >= bounds.yMax - ResizeEdgePx) { sides |= ResizeSide.Bottom; }
            return sides;
        }

        private void OnWindowResizeMove(NavWindow window, PointerMoveEvent e)
        {
            if (resizingWindow != window || resizePointerId != e.pointerId) { return; }
            if (!window.Element.HasPointerCapture(e.pointerId)) { return; }
            ResizeWindow(window, (Vector2)e.position - resizeStartPointer);
            NavCursor.Apply(CursorForResize(resizeSides));
            e.StopPropagation();
        }

        private void OnWindowResizeUp(NavWindow window, PointerUpEvent e)
        {
            if (resizingWindow != window) { return; }
            FinishResize(window);
            if (window.Element.HasPointerCapture(e.pointerId)) { window.Element.ReleasePointer(e.pointerId); }
            e.StopPropagation();
            UpdateCursor(e.target as VisualElement, e.position);
        }

        private void UpdateCursor(VisualElement target, Vector2 panelPosition)
        {
            if (resizingWindow != null)
            {
                NavCursor.Apply(CursorForResize(resizeSides));
                return;
            }

            if (draggingWindow != null)
            {
                NavCursor.Apply(NavCursorKind.Move);
                return;
            }

            NavWindow window = FindWindow(target);
            if (window != null)
            {
                bool overMax = window.MaxButton != null && window.MaxButton.worldBound.Contains(panelPosition);
                ResizeSide sides = overMax ? ResizeSide.None : HitResizeSide(window, panelPosition);
                if (sides != ResizeSide.None)
                {
                    NavCursor.Apply(CursorForResize(sides));
                    return;
                }

                if (!overMax && !window.Maximized && window.Bar != null && window.Bar.worldBound.Contains(panelPosition))
                {
                    NavCursor.Apply(NavCursorKind.Move);
                    return;
                }
            }

            NavCursor.Apply(CursorForTarget(target));
        }

        private NavWindow FindWindow(VisualElement target)
        {
            for (VisualElement element = target; element != null; element = element.parent)
            {
                foreach (NavWindow window in windows.Values)
                {
                    if (window.Element == element) { return window; }
                }
            }

            return null;
        }

        private static NavCursorKind CursorForResize(ResizeSide sides)
        {
            bool left = (sides & ResizeSide.Left) != 0;
            bool right = (sides & ResizeSide.Right) != 0;
            bool top = (sides & ResizeSide.Top) != 0;
            bool bottom = (sides & ResizeSide.Bottom) != 0;

            if ((left || right) && (top || bottom))
            {
                return (left && top) || (right && bottom)
                    ? NavCursorKind.ResizeNWSE
                    : NavCursorKind.ResizeNESW;
            }

            if (left || right) { return NavCursorKind.ResizeHorizontal; }
            if (top || bottom) { return NavCursorKind.ResizeVertical; }
            return NavCursorKind.Move;
        }

        /// <summary>Which cursor an interactive tablet element deserves. Widgets win over their containers.</summary>
        private NavCursorKind CursorForTarget(VisualElement target)
        {
            for (VisualElement element = target; element != null; element = element.parent)
            {
                if (element is Button) { return NavCursorKind.Hand; }
                if (element is TextField) { return NavCursorKind.Text; }
                if (element is DropdownField) { return NavCursorKind.Hand; }
                if (element is RateSliderElement) { return NavCursorKind.ResizeHorizontal; }
                if (element is NavScrub) { return NavCursorKind.ResizeHorizontal; }
                if (element is Scroller || element is Slider) { return NavCursorKind.ResizeVertical; }

                if (element.ClassListContains("sw")
                    || element.ClassListContains("chip")
                    || element.ClassListContains("side-toggle")
                    || element.ClassListContains("is-node-hot")
                    || element.ClassListContains("planner-heat")
                    || element.ClassListContains("planner-mk")
                    || element.ClassListContains("planner-stay")
                    || element.ClassListContains("unity-base-dropdown__item"))
                {
                    return NavCursorKind.Hand;
                }
            }

            return NavCursorKind.Default;
        }

        private void ResizeWindow(NavWindow window, Vector2 delta)
        {
            float hostWidth = windowsHost != null ? windowsHost.resolvedStyle.width : 0f;
            float hostHeight = windowsHost != null ? windowsHost.resolvedStyle.height : 0f;
            if (!(hostWidth > 1f)) { hostWidth = 1280f; }
            if (!(hostHeight > 1f)) { hostHeight = 634f; }

            float minWidth = Mathf.Min(window.MinWidth, hostWidth);
            float minHeight = Mathf.Min(window.MinHeight, hostHeight);
            float x = resizeStartPos.x;
            float y = resizeStartPos.y;
            float width = resizeStartSize.x;
            float height = resizeStartSize.y;

            if ((resizeSides & ResizeSide.Left) != 0)
            {
                float right = resizeStartPos.x + resizeStartSize.x;
                x = Mathf.Clamp(resizeStartPos.x + delta.x, 0f, Mathf.Max(0f, right - minWidth));
                width = Mathf.Max(minWidth, right - x);
            }
            else if ((resizeSides & ResizeSide.Right) != 0)
            {
                width = Mathf.Clamp(resizeStartSize.x + delta.x, minWidth, Mathf.Max(minWidth, hostWidth - resizeStartPos.x));
            }

            if ((resizeSides & ResizeSide.Top) != 0)
            {
                float bottom = resizeStartPos.y + resizeStartSize.y;
                y = Mathf.Clamp(resizeStartPos.y + delta.y, 0f, Mathf.Max(0f, bottom - minHeight));
                height = Mathf.Max(minHeight, bottom - y);
            }
            else if ((resizeSides & ResizeSide.Bottom) != 0)
            {
                height = Mathf.Clamp(resizeStartSize.y + delta.y, minHeight, Mathf.Max(minHeight, hostHeight - resizeStartPos.y));
            }

            window.Pos = new Vector2(x, y);
            window.FittedWidth = width;
            window.FittedHeight = height;
            window.Element.style.left = x;
            window.Element.style.top = y;
            window.Element.style.width = width;
            window.Element.style.height = height;
        }

        private void FinishResize(NavWindow window)
        {
            if (window == null || resizingWindow != window) { return; }
            resizingWindow = null;
            resizeSides = ResizeSide.None;
            resizePointerId = -1;
            window.Width = window.FittedWidth;
            window.Height = window.FittedHeight;
            window.Pos = ClampWindowPos(window, window.Pos);
            ApplyWindowPos(window);
        }

        private void OnWindowsGeometryChanged(GeometryChangedEvent e)
        {
            // The panel is scale-to-fit and an ultra-wide screen grows the workspace:
            // pull remembered positions and sizes back inside the new bounds.
            foreach (NavWindow window in windows.Values)
            {
                if (!window.Open || resizingWindow == window) { continue; }
                FitWindowToHost(window);
                window.Pos = ClampWindowPos(window, window.Pos);
                ApplyWindowPos(window);
            }
        }

        /// <summary>The plan keeps its count visible while its window is closed.</summary>
        private void UpdateTabBadge()
        {
            if (planBadge == null) { return; }
            int count = State.Plan.Count;
            planBadge.EnableInClassList("is-hidden", count == 0);
            if (count == 0) { return; }
            planBadge.text = count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture);
        }

        private void SetSideVisible(bool visible)
        {
            sideVisible = visible;
            if (side != null) { side.EnableInClassList("side--hidden", !visible); }
            if (mapRoot != null) { mapRoot.EnableInClassList("map--bare", !visible); }
            if (sideToggleLabel != null) { sideToggleLabel.text = visible ? "Скрыть панель" : "Показать панель"; }
        }

        // ------------------------------------------------------------------ planner page

        /// <summary>
        /// Подключает планировщик (вызывает станция после создания мира: нужны StarSystem и корабль). Форма строится кодом
        /// при ближайшей возможности и живёт в отдельном плавающем окне «Планировщик».
        /// </summary>
        public void AttachPlanner(PlannerController controller, Func<double> shipDvAvailable)
        {
            plannerController = controller;
            plannerShipDv = shipDvAvailable;
            EnsurePlanner();
        }

        private void EnsurePlanner()
        {
            if (!bound || plannerController == null || planner != null) { return; }
            planner = new PlannerView(plannerController, () => State.Plan, plannerShipDv, SetViewFrame,
                () => new[] { State.FrameIndex, State.CenterIndex }, RebuildCards,
                universeSeconds => TabletTime.WorldDate(universeSeconds, State.WorldEpochUtc));
            planner.Closed += () => { if (PlannerClosed != null) { PlannerClosed(); } };

            // Committed maneuvers show up in the plan window right away: the player sees what the button did.
            planner.Committed += () => ShowTab(NavTab.Plan);
            VisualElement page;
            if (pages.TryGetValue(NavTab.Planner, out page) && page != null) { page.Add(planner); }
            Button button;
            if (tabButtons.TryGetValue(NavTab.Planner, out button) && button != null) { button.SetEnabled(true); }

            NavWindow window;
            if (windows.TryGetValue(NavTab.Planner, out window) && window.Open) { planner.Open(); }
        }

        /// <summary>
        /// Система отсчёта и центр карты — тем же путём, что и клик «ИСК»/«Центр» на странице тел (события
        /// FrameChanged/CenterChanged доходят до карты). Планировщик переключает вид на родителя общего уровня и
        /// возвращает прежний, если игрок не менял его сам.
        /// </summary>
        public void SetViewFrame(int frameId, int centerId)
        {
            FrameChangeFromPlanner = true;
            try
            {
                State.SetFrame(frameId);
                if (FrameChanged != null) { FrameChanged(frameId); }
                State.SetCenter(centerId);
                if (CenterChanged != null) { CenterChanged(centerId); }
            }
            finally { FrameChangeFromPlanner = false; }

            RefreshFrameRows();
        }

        /// <summary>true на время события FrameChanged, вызванного планировщиком (станция не закрепляет такую СК за игроком).</summary>
        public bool FrameChangeFromPlanner { get; private set; }

        /// <summary>
        /// The planner window is open AND the workspace is visible: the map's automatic frame must not
        /// override the view it chose, and its rebuild is throttled while the n-body refinement runs.
        /// </summary>
        public bool PlannerOpen { get { return planner != null && planner.IsOpen && sideVisible; } }

        /// <summary>The route window is visible: the station may spend time building its n-body path.</summary>
        public bool RouteOpen
        {
            get
            {
                NavWindow window;
                return windows.TryGetValue(NavTab.Route, out window) && window.Open && sideVisible;
            }
        }

        /// <summary>The attached planner controller (null before the station attaches it).</summary>
        public PlannerController PlannerController { get { return plannerController; } }

        // ------------------------------------------------------------------ binding

        private void TryBind()
        {
            if (bound || document == null)
            {
                return;
            }

            VisualElement tree = document.rootVisualElement;
            if (tree == null || tree.childCount == 0)
            {
                return;
            }

            root = tree;
            mapView = root.Q("map-view");
            mapRoot = root.Q("map");
            side = root.Q("side");
            windowsHost = root.Q("windows");
            if (windowsHost != null) { windowsHost.RegisterCallback<GeometryChangedEvent>(OnWindowsGeometryChanged); }

            // The tablet owns the pointer while it is open: update the OS cursor from what is
            // under it, and restore the game cursor when the pointer/overlay leaves. Register
            // on the panel root so the dropdown popup (built outside this tree) is covered too.
            cursorSurface = root.panel != null ? root.panel.visualTree : root;
            cursorSurface.RegisterCallback<PointerMoveEvent>(e => UpdateCursor(e.target as VisualElement, e.position));
            cursorSurface.RegisterCallback<PointerEnterEvent>(e => UpdateCursor(e.target as VisualElement, e.position));
            cursorSurface.RegisterCallback<PointerDownEvent>(e => UpdateCursor(e.target as VisualElement, e.position), TrickleDown.TrickleDown);
            cursorSurface.RegisterCallback<PointerLeaveEvent>(e =>
            {
                if (e.target == cursorSurface) { NavCursor.Reset(); }
            });

            tip = root.Q<Label>("tip");
            mission = root.Q<Label>("mission");
            worldDate = root.Q<Label>("world-date");
            sDv = root.Q<Label>("s-dv");
            sBurn = root.Q<Label>("s-burn");
            sNext = root.Q<Label>("s-next");
            banner = root.Q<Label>("banner");
            planEmpty = root.Q("plan-empty");
            planList = root.Q<ScrollView>("plan-list");
            framesList = root.Q<ScrollView>("frames-list");
            NavUi.KeepStyled(planList);
            NavUi.KeepStyled(framesList);

            // top bar: the chips open the bodies window, the toggle hides the whole workspace
            chipCenterV = root.Q<Label>("chip-center-v");
            chipFrameV = root.Q<Label>("chip-frame-v");
            root.Q("chip-center").AddManipulator(new Clickable(() => ShowTab(NavTab.Frames)));
            root.Q("chip-frame").AddManipulator(new Clickable(() => ShowTab(NavTab.Frames)));
            sideToggleLabel = root.Q<Label>("side-toggle-l");
            root.Q("side-toggle").AddManipulator(new Clickable(() => SetSideVisible(!sideVisible)));

            // floating windows and the icon rail that toggles them
            planBadge = root.Q<Label>("tab-plan-badge");
            railTip = root.Q<Label>("rail-tip");
            pages.Clear();
            tabButtons.Clear();
            tabIcons.Clear();
            windows.Clear();
            for (int i = 0; i < Tabs.Length; i++)
            {
                TabDef def = Tabs[i];
                pages[def.Id] = root.Q("page-" + def.Slug);
                BindTab(def);
                BindWindow(def);
            }

            NavConsoleSkin.Apply(root);

            Button plannerTab;
            if (tabButtons.TryGetValue(NavTab.Planner, out plannerTab) && plannerTab != null)
            {
                plannerTab.SetEnabled(false);   // until the planner exists (needs the simulation)
            }

            // map HUD
            hudLegend = root.Q("hud-legend");
            hudRows = root.Q("hud-rows");
            hudTitle = root.Q<Label>("hud-title");
            hudCompass = root.Q("hud-compass");
            hudNorth = root.Q<Label>("hud-north");
            hudTilt = root.Q<Label>("hud-tilt");
            hudNoteCard = root.Q("hud-note-card");
            hudNote = root.Q<Label>("hud-note");
            hudScaleHost = root.Q("hud-br");
            hudScaleText = root.Q<Label>("hud-scale-text");
            hudScaleBar = root.Q("hud-scale-bar");
            SetShown(hudLegend, false);
            SetShown(hudNoteCard, false);
            SetShown(hudScaleHost, false);
            root.Q<Button>("map-reset").clicked += () =>
            {
                HideTip();
                if (MapReset != null) { MapReset(); }
            };

            // line lengths
            slForecast = root.Q<RateSliderElement>("sl-forecast");
            slHistory = root.Q<RateSliderElement>("sl-history");
            slForecast.Model = State.ForecastSlider;
            slHistory.Model = State.HistorySlider;
            fForecast = root.Q<TextField>("f-forecast");
            fHistory = root.Q<TextField>("f-history");
            lForecast = root.Q<Label>("l-forecast");
            fForecast.RegisterValueChangedCallback(e => { double t; if (TabletTime.TryParse(e.newValue, out t)) { State.SetForecast(t); } });
            fHistory.RegisterValueChangedCallback(e => { double t; if (TabletTime.TryParse(e.newValue, out t)) { State.SetHistory(t); } });

            // maneuver plan
            mFrame = root.Q<DropdownField>("m-frame");
            mFrame.RegisterValueChangedCallback(e => { maneuverFrame = Mathf.Max(0, mFrame.index); State.Plan.SetFrameBody(maneuverFrame); });

            root.Q<Button>("add").clicked += () =>
            {
                State.Plan.Add(maneuverFrame, Math.Max(State.ForecastS / 10d, 600d));
                RebuildCards();
            };

            BindRoute();

            mapView.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.clickCount >= 2)
                {
                    HideTip();
                    if (MapReset != null) { MapReset(); }
                    e.StopPropagation();
                    return;
                }

                mapView.CapturePointer(e.pointerId);
            });
            mapView.RegisterCallback<PointerUpEvent>(e => mapView.ReleasePointer(e.pointerId));
            mapView.RegisterCallback<PointerLeaveEvent>(e => { HideTip(); if (MapPointerLeft != null) { MapPointerLeft(); } });
            mapView.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (mapView.HasPointerCapture(e.pointerId))
                {
                    HideTip();
                    // Both buttons rotate around the selected centre; the centre
                    // body is locked to the screen middle, so there is no pan.
                    if (MapDragged != null) { MapDragged(e.deltaPosition); }
                }
                else if (MapHovered != null)
                {
                    MapHovered(e.localPosition);
                }
            });
            mapView.RegisterCallback<WheelEvent>(e =>
            {
                if (MapZoomed != null) { MapZoomed(e.localMousePosition, e.delta.y); }
                e.StopPropagation();
            });

            bound = true;
            SetSideVisible(true);
            ApplyTabs();
            NavWindow planWindow;
            if (windows.TryGetValue(NavTab.Plan, out planWindow)) { SetWindowOpen(planWindow, true, true); }
            SetBodies(State.BodyNames);
            RebuildCards();
            ApplyForecastAvailability();
            EnsurePlanner();
            Refresh();
        }

        private void BindTab(TabDef def)
        {
            Button button = root.Q<Button>("tab-" + def.Slug);
            if (button == null) { return; }
            tabButtons[def.Id] = button;
            button.clicked += () => ToggleTab(def.Id);

            NavTabIcon icon = button.Q<NavTabIcon>();
            if (icon != null)
            {
                tabIcons[def.Id] = icon;

                // The glyph paints from the inherited USS color. Mark it dirty whenever the
                // key's state may have changed, so hover / press / active never leave a stale icon.
                button.RegisterCallback<PointerDownEvent>(_ => icon.MarkDirtyRepaint());
                button.RegisterCallback<PointerUpEvent>(_ => icon.MarkDirtyRepaint());
            }

            button.RegisterCallback<PointerEnterEvent>(_ =>
            {
                if (icon != null) { icon.MarkDirtyRepaint(); }
                ShowRailTip(def, button);
            });
            button.RegisterCallback<PointerLeaveEvent>(_ =>
            {
                if (icon != null) { icon.MarkDirtyRepaint(); }
                HideRailTip();
            });
            button.RegisterCallback<FocusInEvent>(_ =>
            {
                if (icon != null) { icon.MarkDirtyRepaint(); }
                ShowRailTip(def, button);
            });
            button.RegisterCallback<FocusOutEvent>(_ =>
            {
                if (icon != null) { icon.MarkDirtyRepaint(); }
                HideRailTip();
            });
        }

        /// <summary>
        /// Binds one window shell: its caption, remembered position/size, title-bar drag and
        /// edge/corner resize. The page inside is bound by the existing page code, so a window
        /// is only chrome around it.
        /// </summary>
        private void BindWindow(TabDef def)
        {
            VisualElement element = root.Q("win-" + def.Slug);
            if (element == null) { return; }

            Label title = element.Q<Label>(className: "win-title");
            if (title != null) { title.text = def.Title; }
            Label sub = element.Q<Label>(className: "win-sub");
            if (sub != null) { sub.text = def.Subtitle; }

            var window = new NavWindow
            {
                Tab = def.Id,
                Element = element,
                Bar = element.Q(className: "win-bar"),
                Sub = sub,
                Width = def.Width,
                Height = def.Height,
                FittedWidth = def.Width,
                FittedHeight = def.Height,
                MinWidth = def.MinWidth > 0f ? def.MinWidth : WindowMinWidth,
                MinHeight = def.MinHeight > 0f ? def.MinHeight : WindowMinHeight,
                Cascade = Mathf.Max(0, def.Cascade),
            };

            // Maximize / restore key in the title bar (a double click on the bar does the same).
            Button maxButton = element.Q<Button>("max-" + def.Slug);
            if (maxButton != null)
            {
                window.MaxButton = maxButton;
                window.MaxGlyph = maxButton.Q<NavWinGlyph>();
                maxButton.clicked += () => ToggleMaximize(window);

                // The glyph paints from the inherited colour: repaint it whenever the key's state may change.
                maxButton.RegisterCallback<PointerEnterEvent>(_ => RepaintWindowChrome(window));
                maxButton.RegisterCallback<PointerLeaveEvent>(_ => RepaintWindowChrome(window));
                maxButton.RegisterCallback<PointerDownEvent>(_ => RepaintWindowChrome(window));
                maxButton.RegisterCallback<PointerUpEvent>(_ => RepaintWindowChrome(window));
                UpdateMaxButton(window);
            }

            element.style.width = def.Width;
            element.style.height = def.Height;

            // The window root sees the pointer before any child: it raises the plate and, within
            // the edge band, starts a resize instead of letting a scrollbar or the bar act.
            element.RegisterCallback<PointerDownEvent>(e => OnWindowPointerDown(window, e), TrickleDown.TrickleDown);
            element.RegisterCallback<PointerMoveEvent>(e => OnWindowResizeMove(window, e));
            element.RegisterCallback<PointerUpEvent>(e => OnWindowResizeUp(window, e));
            element.RegisterCallback<PointerCaptureOutEvent>(_ => FinishResize(window));
            // Keyboard focus (Tab) raises it too, so a focused field is never hidden behind another plate.
            element.RegisterCallback<FocusInEvent>(_ => FocusWindow(window));

            if (window.Bar != null)
            {
                window.Bar.RegisterCallback<PointerDownEvent>(e => OnWindowBarDown(window, e));
                window.Bar.RegisterCallback<PointerMoveEvent>(e => OnWindowBarMove(window, e));
                window.Bar.RegisterCallback<PointerUpEvent>(e => OnWindowBarUp(window, e));
                window.Bar.RegisterCallback<PointerCaptureOutEvent>(_ =>
                {
                    if (draggingWindow == window) { draggingWindow = null; dragPointerId = -1; }
                });
            }

            element.EnableInClassList("win--focus", false);
            windows[def.Id] = window;
        }

        // ------------------------------------------------------------------ route window

        private void BindRoute()
        {
            routePlot = root.Q<NavRoutePlot>("route-plot");
            routeScrub = root.Q<NavScrub>("route-scrub");
            routeDay = root.Q<Label>("route-day");
            routeDayTotal = root.Q<Label>("route-day-total");
            routeDaySub = root.Q<Label>("route-day-sub");
            routeDate = root.Q<Label>("route-date");
            routeDateSub = root.Q<Label>("route-date-sub");
            routeEndDay = root.Q<Label>("route-end-day");
            routeLegend = root.Q<Label>("route-legend");
            routePathLegend = root.Q<Label>("route-path-legend");
            routeHint = root.Q<Label>("route-hint");
            routeEmpty = root.Q("route-empty");
            routeEmptyT = root.Q<Label>("route-empty-t");
            routeCard = root.Q("route-card");
            routeCardEmpty = root.Q("route-card-empty");
            routeCardBody = root.Q("route-card-body");
            routeCardNum = root.Q<Label>("route-card-num");
            routeCardTitle = root.Q<Label>("route-card-title");
            routeCardWhen = root.Q<Label>("route-card-when");
            routeCardDv = root.Q<Label>("route-card-dv");
            routeCardFrame = root.Q<Label>("route-card-frame");
            routeCardBurn = root.Q<Label>("route-card-burn");
            routeCardSpeed = root.Q<Label>("route-card-speed");
            routeCardSub = root.Q<Label>("route-card-sub");

            if (routePlot != null) { routePlot.NodeClicked += SelectRouteNode; }
            if (routeScrub != null)
            {
                routeScrub.ValueChanged += seconds =>
                {
                    routeScrubSeconds = seconds;
                    ApplyRouteScrub();
                };
            }

            SetRoute(null);
        }

        /// <summary>
        /// Hands the window the current route (or an empty model with a reason). The model is rebuilt by the
        /// station when the planner's solution changes; the view only scrubs and selects.
        /// </summary>
        public void SetRoute(NavRouteModel model)
        {
            routeModel = model;
            routeSelected = -1;
            routeScrubSeconds = 0d;
            if (routePlot != null) { routePlot.Model = model; }

            bool valid = model != null && model.Valid && model.Path.Count > 1;
            routeScrubSeconds = valid ? model.ScrubMin : 0d;
            if (routeScrub != null)
            {
                routeScrub.Enabled = valid;
                routeScrub.SetRange(valid ? model.ScrubMin : 0d, valid ? Math.Max(model.ScrubMax, model.ScrubMin + 1d) : 1d);
                if (valid)
                {
                    var nodeTimes = new List<double>(model.Nodes.Count);
                    for (int i = 0; i < model.Nodes.Count; i++) { nodeTimes.Add(model.Nodes[i].SinceDepartS); }
                    routeScrub.SetTicks(nodeTimes, -1);
                    routeScrub.Value = routeScrubSeconds;
                }
                else
                {
                    routeScrub.SetTicks(null, -1);
                    routeScrub.Value = 0d;
                }
            }

            if (routeEmpty != null) { routeEmpty.style.display = valid ? DisplayStyle.None : DisplayStyle.Flex; }
            if (routeEmptyT != null)
            {
                routeEmptyT.text = model != null && !string.IsNullOrEmpty(model.Note)
                    ? model.Note
                    : "Откройте «Планировщик», найдите окно перелёта и постройте план — здесь появится схема полёта.";
            }

            if (routeLegend != null)
            {
                bool warn = valid && !string.IsNullOrEmpty(model.Warning);
                routeLegend.text = warn ? model.Warning : string.Empty;
                routeLegend.style.display = warn ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (routePathLegend != null)
            {
                routePathLegend.style.display = valid ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (routeHint != null)
            {
                routeHint.style.display = valid ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (routeCard != null)
            {
                routeCard.style.display = valid ? DisplayStyle.Flex : DisplayStyle.None;
            }

            if (routeDay != null)
            {
                routeDay.EnableInClassList("route-day--empty", !valid);
            }

            UpdateRouteSubtitle();
            UpdateRouteCard();
            ApplyRouteScrub();
        }

        /// <summary>Selects a burn point and moves the scrubber to it. -1 clears. Also used by the preview rig.</summary>
        public void SelectRouteNode(int index)
        {
            if (routeModel == null || !routeModel.Valid || index < 0 || index >= routeModel.Nodes.Count)
            {
                routeSelected = -1;
                if (routePlot != null) { routePlot.SelectedIndex = -1; }
                if (routeScrub != null) { routeScrub.SetTicks(RouteNodeTimes(), -1); }
                UpdateRouteCard();
                return;
            }

            routeSelected = index;
            if (routePlot != null) { routePlot.SelectedIndex = index; }
            NavRouteNode node = routeModel.Nodes[index];
            double seconds = Math.Max(routeModel.ScrubMin, Math.Min(routeModel.ScrubMax, node.SinceDepartS));
            routeScrubSeconds = seconds;
            if (routeScrub != null)
            {
                routeScrub.SetTicks(RouteNodeTimes(), index);
                routeScrub.Value = seconds;
            }

            ApplyRouteScrub();
            UpdateRouteCard();
        }

        private List<double> RouteNodeTimes()
        {
            var times = new List<double>();
            if (routeModel == null || !routeModel.Valid) { return times; }
            for (int i = 0; i < routeModel.Nodes.Count; i++) { times.Add(routeModel.Nodes[i].SinceDepartS); }
            return times;
        }

        private void ApplyRouteScrub()
        {
            if (routeModel == null || !routeModel.Valid) { return; }
            double seconds = Math.Max(routeModel.ScrubMin, Math.Min(routeModel.ScrubMax, routeScrubSeconds));
            routeScrubSeconds = seconds;
            if (routePlot != null) { routePlot.ScrubSeconds = seconds; }
            UpdateRouteReadouts();
        }

        private void UpdateRouteSubtitle()
        {
            NavWindow window;
            if (!windows.TryGetValue(NavTab.Route, out window) || window.Sub == null) { return; }
            if (routeModel == null || !routeModel.Valid)
            {
                window.Sub.text = "Схема системы и траектория полёта";
                return;
            }

            string text = BodyName(routeModel.FromBody);
            bool anyVia = false;
            if (routeModel.ViaBodies != null && routeModel.ViaBodies.Count > 0)
            {
                for (int i = 0; i < routeModel.ViaBodies.Count; i++) { text += " → " + BodyName(routeModel.ViaBodies[i]); }
                anyVia = true;
            }
            else if (routeModel.ViaBody >= 0)
            {
                text += " → " + BodyName(routeModel.ViaBody);
                anyVia = true;
            }

            text += " → " + BodyName(routeModel.ToBody);
            text += " · " + (routeModel.FlightSeconds / TabletTime.Day).ToString("0.#", CultureInfo.InvariantCulture) + " сут";
            if (anyVia) { text += " · гравитационный манёвр"; }
            window.Sub.text = text;
        }

        private string BodyName(int index)
        {
            if (index == State.ShipId) { return "Аппарат"; }
            if (index >= 0 && index < State.BodyNames.Length) { return NavUi.BodyName(State.BodyNames[index]); }
            return "—";
        }

        private void UpdateRouteReadouts()
        {
            if (routeModel == null || !routeModel.Valid)
            {
                if (routeDay != null) { routeDay.text = "—"; }
                if (routeDayTotal != null) { routeDayTotal.text = ""; }
                if (routeDaySub != null) { routeDaySub.text = "—"; }
                if (routeDate != null) { routeDate.text = "—"; }
                if (routeDateSub != null) { routeDateSub.text = "—"; }
                if (routeEndDay != null) { routeEndDay.text = "—"; }
                return;
            }

            double days = routeScrubSeconds / TabletTime.Day;
            double total = routeModel.FlightSeconds / TabletTime.Day;
            if (routeDay != null) { routeDay.text = days.ToString("0.0", CultureInfo.InvariantCulture); }
            if (routeDayTotal != null) { routeDayTotal.text = "из " + total.ToString("0.0", CultureInfo.InvariantCulture) + " сут"; }
            if (routeDaySub != null) { routeDaySub.text = "T+ " + TabletTime.Countdown(routeScrubSeconds); }
            if (routeEndDay != null) { routeEndDay.text = total.ToString("0.0", CultureInfo.InvariantCulture) + " сут"; }
            if (routeDate != null)
            {
                double universe = routeModel.DepartTime + routeScrubSeconds;
                routeDate.text = RouteDateText(universe, "dd.MM.yyyy HH:mm");
            }

            if (routeDateSub != null)
            {
                routeDateSub.text = "прилёт " + RouteDateText(routeModel.ArriveTime, "dd.MM.yyyy");
            }
        }

        private string RouteDateText(double universeSeconds, string format)
        {
            try
            {
                return State.WorldEpochUtc.AddSeconds(universeSeconds).ToString(format, CultureInfo.InvariantCulture);
            }
            catch (ArgumentOutOfRangeException)
            {
                return "—";
            }
        }

        private void UpdateRouteCard()
        {
            if (routeCard == null || routeCardBody == null || routeCardEmpty == null) { return; }
            bool has = routeModel != null && routeModel.Valid && routeSelected >= 0 && routeSelected < routeModel.Nodes.Count;
            routeCard.EnableInClassList("route-card--on", has);
            routeCardEmpty.style.display = has ? DisplayStyle.None : DisplayStyle.Flex;
            routeCardBody.style.display = has ? DisplayStyle.Flex : DisplayStyle.None;
            if (!has) { return; }

            NavRouteNode node = routeModel.Nodes[routeSelected];
            routeCardNum.text = node.Number.ToString("D2", CultureInfo.InvariantCulture);
            routeCardTitle.text = RouteRoleTitle(node.Role);
            routeCardWhen.text = RouteDateText(node.Time, "dd.MM.yyyy HH:mm") + " · T+ " + TabletTime.Countdown(node.SinceDepartS);
            routeCardDv.text = NavRouteFormat.Dv(node.DvMps);
            routeCardFrame.text = NavUi.BodyName(node.FrameName);
            routeCardBurn.text = node.BurnS > 0.5d ? TabletTime.Countdown(node.BurnS) : "—";
            routeCardSpeed.text = NavRouteFormat.Speed(node.SpeedBeforeMps) + " → " + NavRouteFormat.Speed(node.SpeedAfterMps);

            switch (node.Role)
            {
                case NavRouteNodeRole.Departure:
                    routeCardSub.text = "Импульс отлёта с орбиты " + NavUi.BodyName(node.FrameName) + " · "
                        + NavRouteFormat.Distance(node.DistanceM) + " от центра системы";
                    break;
                case NavRouteNodeRole.Flyby:
                    routeCardSub.text = (double.IsFinite(node.FlybyPeriapsisM)
                            ? "Периапсис " + NavRouteFormat.Distance(node.FlybyPeriapsisM) + " над поверхностью · "
                            : "")
                        + "бесплатный поворот вектора скорости в поле тела";
                    break;
                case NavRouteNodeRole.Capture:
                    routeCardSub.text = "Торможение у " + NavUi.BodyName(node.FrameName) + " до орбиты захвата";
                    break;
                case NavRouteNodeRole.Arrival:
                    routeCardSub.text = "Пролёт цели без захвата: аппарат уходит дальше по своей траектории.";
                    break;
                default:
                    routeCardSub.text = "Коррекция траектории · " + NavRouteFormat.Distance(node.DistanceM) + " от центра системы";
                    break;
            }
        }

        private static string RouteRoleTitle(NavRouteNodeRole role)
        {
            switch (role)
            {
                case NavRouteNodeRole.Departure: return "Отлёт";
                case NavRouteNodeRole.Flyby: return "Пролёт у тела";
                case NavRouteNodeRole.Capture: return "Захват";
                case NavRouteNodeRole.Arrival: return "Прибытие";
                default: return "Коррекция";
            }
        }

        /// <summary>Names the key next to the rail; the runtime tooltip cannot be styled from the tablet sheet.</summary>
        private void ShowRailTip(TabDef def, VisualElement key)
        {
            if (railTip == null) { return; }
            railTip.text = def.Title + "\n" + def.Subtitle;
            railTip.style.top = key.layout.y - 1f;
            railTip.AddToClassList("rail-tip--on");
        }

        private void HideRailTip()
        {
            if (railTip != null) { railTip.RemoveFromClassList("rail-tip--on"); }
        }

        private void ApplyForecastAvailability()
        {
            if (!bound)
            {
                return;
            }

            const string Why = "Прогноз недоступен: нет аппарата или опорной точки";
            if (lForecast != null)
            {
                lForecast.text = forecastAvailable ? "Прогноз" : "Прогноз выкл.";
                lForecast.EnableInClassList("tcell-l--warn", !forecastAvailable);
            }

            float opacity = forecastAvailable ? 1f : 0.45f;
            if (slForecast != null)
            {
                slForecast.style.opacity = opacity;
                slForecast.tooltip = forecastAvailable ? null : Why;
            }

            if (fForecast != null)
            {
                fForecast.style.opacity = opacity;
                fForecast.tooltip = forecastAvailable ? null : Why;
            }
        }

        // ------------------------------------------------------------------ public API

        /// <summary>Body list from the simulation (names as the simulation gives them). Call once after the universe is loaded.</summary>
        public void SetBodies(string[] names, bool[] orbitAvailable = null)
        {
            State.SetBodies(names, orbitAvailable);
            if (!bound || mFrame == null)
            {
                return;
            }

            var choices = new List<string>(State.BodyNames.Length);
            for (int i = 0; i < State.BodyNames.Length; i++) { choices.Add(NavUi.BodyName(State.BodyNames[i])); }
            mFrame.choices = choices;
            maneuverFrame = Mathf.Clamp(maneuverFrame, 0, Mathf.Max(0, choices.Count - 1));
            if (choices.Count > 0) { mFrame.SetValueWithoutNotify(choices[maneuverFrame]); }
            RebuildFrames();
            UpdateChips();
        }

        /// <summary>Map camera output.</summary>
        public void SetMapTexture(Texture texture)
        {
            if (mapView == null || ReferenceEquals(texture, lastMapTexture))
            {
                return;
            }

            lastMapTexture = texture;
            if (texture is RenderTexture rt)
            {
                mapView.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(rt));
            }
            else if (texture is Texture2D t2d)
            {
                mapView.style.backgroundImage = new StyleBackground(t2d);
            }
        }

        /// <summary>
        /// What the map HUD says (legend, scale, compass, status). The reference is kept and read at the UI refresh
        /// rate, so it is cheap to call every frame; the renderer owns and refills the object.
        /// </summary>
        public void SetHud(NavHud hud)
        {
            hudSource = hud;
        }

        /// <summary>Current map view size in UI pixels (the texture is stretched to it).</summary>
        public Vector2 MapSize
        {
            get
            {
                if (mapView == null)
                {
                    return Vector2.zero;
                }

                return new Vector2(mapView.resolvedStyle.width, mapView.resolvedStyle.height);
            }
        }

        /// <summary>
        /// Device pixels per UI Toolkit pixel: the panel covers the screen but its
        /// layout size is in UI units, so the ratio is the real scale the map
        /// texture is displayed at. A 1024 px texture stretched onto a smaller panel
        /// is resampled by the GPU (and point filtering drops whole rows), which is
        /// what made the orbit lines look chunky; rendering at this size keeps the
        /// upload 1:1 and the anti-aliased lines smooth.
        /// </summary>
        public float PanelScale
        {
            get
            {
                if (root == null)
                {
                    return 1f;
                }

                float width = root.resolvedStyle.width;
                if (!(width > 1f))
                {
                    return 1f;
                }

                float scale = Screen.width / width;
                return float.IsFinite(scale) && scale >= 0.25f && scale <= 8f ? scale : 1f;
            }
        }

        public void ShowTip(string richText, Vector2 mapPos)
        {
            tip.text = richText;

            // The tip never leaves the map: it is clamped on both axes (it used to run out below the map).
            float maxX = Mathf.Max(0f, mapView.resolvedStyle.width - 232f);
            float maxY = Mathf.Max(0f, mapView.resolvedStyle.height - 72f);
            tip.style.left = Mathf.Min(mapPos.x + 12f, maxX);
            tip.style.top = Mathf.Min(mapPos.y + 12f, maxY);
            tip.AddToClassList("tip--on");
        }

        public void HideTip()
        {
            tip.RemoveFromClassList("tip--on");
        }

        /// <summary>Per-frame update. simDt is simulated time (warp-aware), realDt drives animation and sliders.</summary>
        public void Tick(float realDt, double simDt)
        {
            if (!bound)
            {
                return;
            }

            State.Tick(realDt);

            List<Maneuver> due = State.Plan.AdvanceTime(simDt);
            if (due.Count > 0)
            {
                foreach (Maneuver m in due) { if (ManeuverDue != null) { ManeuverDue(m); } }
                RebuildCards();
            }

            TickCardSliders(realDt);
            State.Plan.ComputeBurns(ShipMassKg, ThrustN, IspS);

            // Text is layout work in UI Toolkit: 10 Hz is indistinguishable from
            // every frame for a clock/readout panel, and leaves the frame budget
            // to the sim and the planet.
            refreshTimer += realDt;
            if (refreshTimer >= 0.1f)
            {
                refreshTimer = 0f;
                Refresh();
            }
        }

        // ------------------------------------------------------------------ top bar

        private string BodyLabel(int index)
        {
            if (index == State.ShipId) { return "Аппарат"; }
            if (index >= 0 && index < State.BodyNames.Length) { return NavUi.BodyName(State.BodyNames[index]); }
            return "—";
        }

        private void UpdateChips()
        {
            if (chipCenterV == null) { return; }
            chipCenterV.text = BodyLabel(State.CenterIndex);
            chipFrameV.text = State.BodyCount > 0 ? BodyLabel(State.FrameIndex) : "—";
        }

        // ------------------------------------------------------------------ map HUD

        private static void SetShown(VisualElement e, bool shown)
        {
            if (e != null) { e.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None; }
        }

        private static string HudSignature(NavHud h)
        {
            var sb = new StringBuilder(160);
            sb.Append(h.Surface ? 'S' : 'O').Append('|').Append(h.Title).Append('|').Append(h.NorthLabel).Append('|');
            sb.Append(h.ShowTilt ? h.TiltDegrees : -999).Append('|').Append(h.Note).Append(h.NoteWarn ? "!" : "").Append('|');
            for (int i = 0; i < h.Legend.Count; i++)
            {
                NavHud.LegendItem it = h.Legend[i];
                sb.Append(it.Text).Append(it.Dashed ? 'd' : 's').Append(it.Warn ? 'w' : 'n')
                    .Append(it.Color.r).Append(',').Append(it.Color.g).Append(',').Append(it.Color.b).Append(';');
            }

            sb.Append('|');
            for (int i = 0; i < h.Readouts.Count; i++) { sb.Append(h.Readouts[i]).Append(';'); }
            return sb.ToString();
        }

        private void ApplyHud()
        {
            NavHud h = hudSource;
            if (h == null || hudRows == null) { return; }

            string signature = HudSignature(h);
            if (!string.Equals(signature, hudSignature, StringComparison.Ordinal))
            {
                hudSignature = signature;
                RebuildHud(h);
            }

            bool hasScale = !string.IsNullOrEmpty(h.ScaleText) && h.ScaleFraction > 0f;
            SetShown(hudScaleHost, hasScale);
            if (!hasScale) { return; }

            hudScaleText.text = h.ScaleText;
            float mapWidth = mapView.resolvedStyle.width;
            if (float.IsNaN(mapWidth) || mapWidth < 8f) { return; }
            float px = Mathf.Max(8f, Mathf.Round(h.ScaleFraction * mapWidth));
            if (Mathf.Abs(px - hudScalePx) >= 1f)
            {
                hudScalePx = px;
                hudScaleBar.style.width = px;
            }
        }

        private void RebuildHud(NavHud h)
        {
            hudRows.Clear();
            bool hasTitle = !string.IsNullOrEmpty(h.Title);
            hudTitle.text = h.Title;
            SetShown(hudTitle, hasTitle);
            for (int i = 0; i < h.Legend.Count; i++) { hudRows.Add(MakeLegendRow(h.Legend[i])); }
            for (int i = 0; i < h.Readouts.Count; i++)
            {
                var readout = new Label(h.Readouts[i]);
                readout.AddToClassList("hud-readout");
                readout.pickingMode = PickingMode.Ignore;
                hudRows.Add(readout);
            }

            SetShown(hudLegend, hasTitle || h.Legend.Count > 0 || h.Readouts.Count > 0);

            hudNorth.text = string.IsNullOrEmpty(h.NorthLabel) ? "Верх" : h.NorthLabel;
            hudTilt.text = h.ShowTilt ? "Наклон " + h.TiltDegrees.ToString(CultureInfo.InvariantCulture) + "°" : string.Empty;
            SetShown(hudTilt, h.ShowTilt);

            bool hasNote = !string.IsNullOrEmpty(h.Note);
            hudNote.text = h.Note;
            hudNote.EnableInClassList("hud-note--warn", h.NoteWarn);
            hudNoteCard.EnableInClassList("hud-card--warn", h.NoteWarn);
            SetShown(hudNoteCard, hasNote);
        }

        private static VisualElement MakeLegendRow(NavHud.LegendItem item)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.AddToClassList("hud-row");

            var sample = new VisualElement { pickingMode = PickingMode.Ignore };
            sample.AddToClassList("hud-sample");
            Color color = (Color)item.Color;
            if (item.Dashed)
            {
                for (int i = 0; i < 3; i++)
                {
                    var dash = new VisualElement { pickingMode = PickingMode.Ignore };
                    dash.AddToClassList("hud-dash");
                    dash.style.backgroundColor = color;
                    if (i == 2) { dash.style.marginRight = 0f; }
                    sample.Add(dash);
                }
            }
            else
            {
                var bar = new VisualElement { pickingMode = PickingMode.Ignore };
                bar.AddToClassList("hud-bar");
                bar.style.backgroundColor = color;
                sample.Add(bar);
            }

            row.Add(sample);
            var text = new Label(item.Text) { pickingMode = PickingMode.Ignore };
            text.AddToClassList("hud-text");
            if (item.Warn) { text.AddToClassList("hud-text--warn"); }
            row.Add(text);
            return row;
        }

        // ------------------------------------------------------------------ bodies page

        /// <summary>Builds the body rows (when the body list changes); everything else only restyles them.</summary>
        private void RebuildFrames()
        {
            if (framesList == null) { return; }
            framesList.Clear();
            frameRows.Clear();
            for (int id = 0; id <= State.ShipId; id++)
            {
                FrameRow row = MakeFrameRow(id);
                frameRows.Add(row);
                framesList.Add(row.Root);
            }

            RefreshFrameRows();
        }

        private FrameRow MakeFrameRow(int id)
        {
            bool ship = id == State.ShipId;
            var fr = new FrameRow
            {
                Id = id,
                CanToggle = id < State.OrbitAvailable.Length && State.OrbitAvailable[id],
            };

            fr.Root = new VisualElement();
            fr.Root.AddToClassList("tr");

            // trail switch: show / hide the body's trail (history and forecast)
            var trail = new VisualElement();
            trail.AddToClassList("tr-trail");
            fr.Switch = new VisualElement();
            fr.Switch.AddToClassList("sw");
            var knob = new VisualElement();
            knob.AddToClassList("sw-knob");
            fr.Switch.Add(knob);
            fr.Switch.tooltip = !fr.CanToggle
                ? "У этого тела нет орбиты вокруг родителя"
                : (ship ? "Показать или спрятать траекторию аппарата" : "Показать или спрятать след (историю и прогноз)");
            if (fr.CanToggle)
            {
                fr.Switch.AddManipulator(new Clickable(() =>
                {
                    State.ToggleOrbit(id);
                    if (OrbitToggled != null) { OrbitToggled(id); }
                    RefreshFrameRows();
                }));
            }

            trail.Add(fr.Switch);
            fr.Root.Add(trail);

            var name = new VisualElement();
            name.AddToClassList("tr-name");
            var nameLabel = new Label(ship ? "Аппарат" : NavUi.BodyName(State.BodyNames[id]));
            nameLabel.AddToClassList("tr-name-l");
            if (ship) { nameLabel.AddToClassList("tr-name--ship"); }
            name.Add(nameLabel);
            fr.Root.Add(name);

            fr.Center = new Button(() =>
            {
                State.SetCenter(id);
                if (CenterChanged != null) { CenterChanged(id); }
                RefreshFrameRows();
            }) { text = "Центр" };
            fr.Center.AddToClassList("btn");
            fr.Center.AddToClassList("tr-b");
            fr.Root.Add(fr.Center);

            if (!ship)
            {
                fr.Isk = new Button(() =>
                {
                    State.SetFrame(id);
                    if (FrameChanged != null) { FrameChanged(id); }
                    RefreshFrameRows();
                }) { text = "ИСК" };
                fr.Isk.AddToClassList("btn");
                fr.Isk.AddToClassList("tr-b");
                fr.Isk.AddToClassList("tr-isk");
                fr.Root.Add(fr.Isk);
            }
            else
            {
                var spacer = new VisualElement();
                spacer.AddToClassList("tr-b");
                spacer.AddToClassList("tr-isk");
                fr.Root.Add(spacer);   // the ship is never a reference frame
            }

            return fr;
        }

        private void RefreshFrameRows()
        {
            for (int i = 0; i < frameRows.Count; i++)
            {
                FrameRow fr = frameRows[i];
                bool on = fr.CanToggle && fr.Id < State.OrbitVisible.Length && State.OrbitVisible[fr.Id];
                fr.Switch.EnableInClassList("sw--on", on);
                fr.Switch.EnableInClassList("sw--na", !fr.CanToggle);
                fr.Root.EnableInClassList("tr--center", State.CenterIndex == fr.Id);
                fr.Center.EnableInClassList("btn--on", State.CenterIndex == fr.Id);
                if (fr.Isk != null) { fr.Isk.EnableInClassList("btn--on", State.FrameIndex == fr.Id); }
            }

            UpdateChips();
        }

        // ------------------------------------------------------------------ maneuver cards

        private void RebuildCards()
        {
            if (planList == null || maneuverCard == null) { return; }
            planList.Clear();
            cards.Clear();
            ManeuverPlan plan = State.Plan;
            for (int i = 0; i < plan.Count; i++)
            {
                cards.Add(MakeCard(plan[i]));
                planList.Add(cards[i].Root);
            }

            if (planEmpty != null) { planEmpty.EnableInClassList("is-hidden", plan.Count > 0); }
            bannerConflict = -2;   // force the banner to be re-evaluated
            UpdateTabBadge();
        }

        private Card MakeCard(Maneuver m)
        {
            var c = new Card { M = m, Root = maneuverCard.Instantiate() };
            VisualElement r = c.Root;
            c.Box = r.Q(className: "mc") ?? r;
            c.Num = r.Q<Label>("num");
            c.Title = r.Q<Label>("title");
            c.Dv = r.Q<Label>("dv");
            c.Burn = r.Q<Label>("burn");
            c.FieldT = r.Q<TextField>("f-t");
            c.SlT = r.Q<RateSliderElement>("sl-t");

            r.Q<Button>("up").clicked += () => { if (State.Plan.MoveUp(State.Plan.Items.IndexOf(m))) { RebuildCards(); } };
            r.Q<Button>("down").clicked += () => { if (State.Plan.MoveDown(State.Plan.Items.IndexOf(m))) { RebuildCards(); } };
            r.Q<Button>("del").clicked += () => { if (State.Plan.Remove(State.Plan.Items.IndexOf(m))) { RebuildCards(); } };

            r.Q<Button>("z-t").clicked += () => State.Plan.ResetTime(State.Plan.Items.IndexOf(m));
            c.FieldT.RegisterValueChangedCallback(e =>
            {
                double t;
                if (TabletTime.TryParse(e.newValue, out t)) { State.Plan.SetTime(State.Plan.Items.IndexOf(m), t); }
            });

            for (int a = 0; a < 3; a++)
            {
                int axis = a;
                c.FieldDv[a] = r.Q<TextField>("f-" + a);
                c.SlDv[a] = r.Q<RateSliderElement>("sl-" + a);
                r.Q<Button>("z-" + a).clicked += () => State.Plan.ResetDv(State.Plan.Items.IndexOf(m), axis);
                c.FieldDv[a].RegisterValueChangedCallback(e =>
                {
                    double v;
                    if (double.TryParse(e.newValue.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                    {
                        State.Plan.SetDv(State.Plan.Items.IndexOf(m), axis, v);
                    }
                });
            }

            if (m.PlannerId != 0) { BuildPlannerRow(c); }
            return c;
        }

        /// <summary>
        /// Манёвр решения планировщика: подпись «решение планировщика / изменён вручную» под заголовком и строка СК манёвра
        /// (выпадающий список) с кнопкой «Вернуть решение». Смена СК здесь пересчитывает T/N/B так, что физический импульс
        /// остаётся прежним (общий селектор СК такие манёвры не трогает). Правка времени и T/N/B обычными полями
        /// работает как у любого манёвра; отклонение от решения помечается в подписи.
        /// </summary>
        private void BuildPlannerRow(Card c)
        {
            c.PlannerInfo = new Label();
            c.PlannerInfo.AddToClassList("mc-sub");
            c.Box.Insert(1, c.PlannerInfo);

            var row = new VisualElement();
            row.AddToClassList("mc-planner");
            var caption = new Label("СК");
            caption.AddToClassList("mc-f-l");
            row.Add(caption);

            var names = new List<string>(State.BodyNames.Length);
            for (int i = 0; i < State.BodyNames.Length; i++) { names.Add(NavUi.BodyName(State.BodyNames[i])); }
            c.PlannerFrame = new DropdownField(names, Mathf.Clamp(c.M.FrameBody, 0, Mathf.Max(0, names.Count - 1)));
            c.PlannerFrame.AddToClassList("dd");
            c.PlannerFrame.tooltip = "СК манёвра (импульс сохраняется)";
            c.PlannerFrame.RegisterValueChangedCallback(e =>
            {
                int idx = State.Plan.Items.IndexOf(c.M);
                int body = c.PlannerFrame.index;
                var bodies = plannerController != null ? plannerController.World as IBodyStateSource : null;
                if (idx < 0 || State.Plan.ReframeManeuver(idx, body, bodies)) { return; }
                c.PlannerFrame.SetValueWithoutNotify(names[Mathf.Clamp(c.M.FrameBody, 0, names.Count - 1)]);   // no node state yet (forecast not built) — roll back
            });
            row.Add(c.PlannerFrame);

            c.PlannerRestore = new Button(() => State.Plan.RestorePlanned(State.Plan.Items.IndexOf(c.M))) { text = "Вернуть решение" };
            c.PlannerRestore.AddToClassList("btn");
            c.PlannerRestore.tooltip = "Вернуть время и импульс решения планировщика";
            row.Add(c.PlannerRestore);

            c.PlannerRow = row;
            c.Box.Add(row);
        }

        private static string RoleTitle(ManeuverRole role)
        {
            switch (role)
            {
                case ManeuverRole.PrepOrbit: return "Подготовка орбиты";
                case ManeuverRole.Departure: return "Отлёт";
                case ManeuverRole.FlybyBurn: return "Периапсис грав. манёвра";
                case ManeuverRole.Capture: return "Захват";
                case ManeuverRole.Correction: return "Коррекция";
                default: return "Манёвр";
            }
        }

        private void TickCardSliders(float dt)
        {
            ManeuverPlan plan = State.Plan;
            foreach (Card c in cards)
            {
                int idx = plan.Items.IndexOf(c.M);
                if (idx < 0) { continue; }

                double ct = c.SlT.Model.Tick(dt);
                if (ct != 0d)
                {
                    double v = RateSlider.AdvanceLinear(c.M.TimeToStartS, ct, Math.Max(State.ForecastS * 0.25d, 600d), dt, ManeuverPlan.MinStartS, 1e12);
                    plan.SetTime(idx, v);
                }

                c.SlT.Sync();
                for (int a = 0; a < 3; a++)
                {
                    double cd = c.SlDv[a].Model.Tick(dt);
                    if (cd != 0d)
                    {
                        plan.SetDv(idx, a, RateSlider.AdvanceLinear(c.M.GetDv(a), cd, Math.Max(160d, Math.Abs(c.M.GetDv(a)) * 0.25d), dt, -ManeuverPlan.MaxDvPerAxis, ManeuverPlan.MaxDvPerAxis));
                    }

                    c.SlDv[a].Sync();
                }
            }

            slForecast.Sync();
            slHistory.Sync();
        }

        // ------------------------------------------------------------------ text refresh

        private void Refresh()
        {
            mission.text = TabletTime.Mission(MissionSeconds);
            worldDate.text = TabletTime.WorldDate(UniverseSeconds, State.WorldEpochUtc);
            RefreshFrameRows();
            ApplyHud();

            SetField(fForecast, TabletTime.Field(State.ForecastS));
            SetField(fHistory, TabletTime.Field(State.HistoryS));

            ManeuverPlan plan = State.Plan;
            int conflict = plan.ConflictIndex;
            for (int i = 0; i < cards.Count; i++)
            {
                Card c = cards[i];
                c.Box.EnableInClassList("mc--bad", i == conflict);
                bool fromPlanner = c.M.PlannerId != 0;
                c.Num.text = (i + 1).ToString("D2", CultureInfo.InvariantCulture);
                c.Title.text = fromPlanner ? RoleTitle(c.M.Role) : "Манёвр";
                if (fromPlanner)
                {
                    bool edited = plan.IsEdited(c.M);
                    c.PlannerInfo.text = edited ? "Изменён вручную" : "Решение планировщика";
                    c.PlannerInfo.EnableInClassList("mc-sub--warn", edited);
                    c.PlannerRestore.SetEnabled(edited);
                    if (c.PlannerFrame.index != c.M.FrameBody && c.M.FrameBody >= 0 && c.M.FrameBody < State.BodyNames.Length)
                    {
                        c.PlannerFrame.SetValueWithoutNotify(NavUi.BodyName(State.BodyNames[c.M.FrameBody]));
                    }
                }

                SetField(c.FieldT, TabletTime.Field(c.M.TimeToStartS));
                for (int a = 0; a < 3; a++) { SetField(c.FieldDv[a], c.M.GetDv(a).ToString("F2", CultureInfo.InvariantCulture)); }
                c.Dv.text = c.M.DvMagnitude.ToString("F2", CultureInfo.InvariantCulture) + " м/с";
                c.Burn.text = c.M.BurnTimeS.ToString("F1", CultureInfo.InvariantCulture) + " с";
            }

            UpdateBanner(plan, conflict);
            sDv.text = plan.TotalDv.ToString("F2", CultureInfo.InvariantCulture) + " м/с";
            sBurn.text = plan.TotalBurnS.ToString("F1", CultureInfo.InvariantCulture) + " с";
            sNext.text = plan.Count > 0 ? TabletTime.Countdown(plan.NextStartS) : TabletFormat.Dash;
        }

        /// <summary>
        /// A maneuver that starts later than the next one cuts the forecast line there. The map only shows a line that
        /// stops, so the plan page says why and what to do about it.
        /// </summary>
        private void UpdateBanner(ManeuverPlan plan, int conflict)
        {
            if (banner == null || conflict == bannerConflict) { return; }
            bannerConflict = conflict;
            if (conflict < 0)
            {
                banner.EnableInClassList("is-hidden", true);
                banner.text = string.Empty;
                return;
            }

            string first = (conflict + 1).ToString(CultureInfo.InvariantCulture);
            string second = (conflict + 2).ToString(CultureInfo.InvariantCulture);
            string used = conflict == 0
                ? "В прогноз «после манёвров» не вошёл ни один манёвр."
                : "В прогноз «после манёвров» вошли только манёвры 1–" + conflict.ToString(CultureInfo.InvariantCulture) + ".";
            banner.text = "Манёвр " + first + " стартует позже манёвра " + second + ". " + used
                + " Поменяйте их местами стрелками ▲▼ или измените время старта.";
            banner.EnableInClassList("is-hidden", false);
        }

        private static void SetField(TextField f, string text)
        {
            if (!IsFocused(f) && f.value != text) { f.SetValueWithoutNotify(text); }
        }

        private static bool IsFocused(VisualElement f)
        {
            var fc = f.panel != null ? f.panel.focusController : null;
            var fe = fc != null ? fc.focusedElement as VisualElement : null;
            return fe != null && (fe == f || f.Contains(fe));
        }
    }
}
