using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace Galilego.Tablet
{
    /// <summary>Pages of the side dock.</summary>
    public enum NavTab { Frames = 0, Plan = 1, Planner = 2 }

    /// <summary>
    /// UI Toolkit view of the navigation tablet. Binds <see cref="NavState"/> to NavTablet.uxml / NavTablet.uss.
    ///
    /// Layout rule: docks, not drawers. The stage (top bar, map, line-length bar) never changes; the side dock shows
    /// ONE page at a time (bodies / maneuver plan / planner), picked from an icon rail on the dock's right edge,
    /// so no window is ever opened over another one.
    /// The map HUD (legend, scale, compass, status) is vector UI text in four reserved corners of the map.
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
        }

        // Visual order of the rail. Append a page here and add #tab-<slug> + #page-<slug> to the
        // UXML; binding is by name, not by enum index, so the rail can grow without a switch.
        private static readonly TabDef[] Tabs =
        {
            new TabDef { Id = NavTab.Frames, Slug = "frames", Title = "Тела", Subtitle = "Центр и системы координат" },
            new TabDef { Id = NavTab.Plan, Slug = "plan", Title = "План полёта", Subtitle = "Манёвры и отжиги" },
            new TabDef { Id = NavTab.Planner, Slug = "planner", Title = "Планировщик", Subtitle = "Поиск окон перелёта" },
        };

        private readonly List<Card> cards = new List<Card>();
        private readonly List<FrameRow> frameRows = new List<FrameRow>();
        private readonly Dictionary<NavTab, VisualElement> pages = new Dictionary<NavTab, VisualElement>();
        private readonly Dictionary<NavTab, Button> tabButtons = new Dictionary<NavTab, Button>();
        private readonly Dictionary<NavTab, NavTabIcon> tabIcons = new Dictionary<NavTab, NavTabIcon>();

        private VisualElement root, mapView, side, stage;
        private Label tip, mission, worldDate, sDv, sBurn, sNext, banner, chipCenterV, chipFrameV, sideToggleLabel;
        private Label pageTitle, pageSub, pageIndex, planBadge, railTip;
        private VisualElement planEmpty;
        private ScrollView planList, framesList;
        private TextField fForecast, fHistory;
        private RateSliderElement slForecast, slHistory;
        private DropdownField mFrame;
        private int maneuverFrame;
        private PlannerController plannerController;
        private PlannerView planner;
        private Func<double> plannerShipDv;
        private bool bound;
        private float refreshTimer;
        private Texture lastMapTexture;
        private Label lForecast;
        private bool forecastAvailable = true;
        private NavTab tab = NavTab.Plan;
        private bool sideVisible = true;
        private int bannerConflict = -2;

        // map HUD
        private VisualElement hudLegend, hudRows, hudCompass, hudNoteCard, hudScaleHost, hudScaleBar;
        private Label hudTitle, hudNorth, hudTilt, hudNote, hudScaleText;
        private NavTiltGauge hudGauge;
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

        // ------------------------------------------------------------------ side dock

        /// <summary>The dock page that is on screen.</summary>
        public NavTab CurrentTab { get { return tab; } }

        /// <summary>
        /// Shows a dock page. Leaving the planner page closes the planner view (the map frame it changed is restored);
        /// the page swap never stacks one window on another. Choosing a page also reveals a hidden dock.
        /// </summary>
        public void ShowTab(NavTab target)
        {
            if (target == NavTab.Planner && planner == null) { return; }
            if (bound && !pages.ContainsKey(target)) { return; }
            HideRailTip();
            NavTab old = tab;
            tab = target;
            if (!bound) { return; }

            if (!sideVisible) { SetSideVisible(true); }
            ApplyTabs();
            if (planner == null) { return; }
            if (old == NavTab.Planner && target != NavTab.Planner) { planner.Close(); }
            else if (old != NavTab.Planner && target == NavTab.Planner) { planner.Open(); }
        }

        private void ApplyTabs()
        {
            foreach (KeyValuePair<NavTab, VisualElement> pair in pages)
            {
                if (pair.Value != null) { pair.Value.EnableInClassList("is-hidden", pair.Key != tab); }
            }

            foreach (KeyValuePair<NavTab, Button> pair in tabButtons)
            {
                if (pair.Value == null) { continue; }
                pair.Value.EnableInClassList("tab--on", pair.Key == tab);
                NavTabIcon icon;
                if (tabIcons.TryGetValue(pair.Key, out icon) && icon != null) { icon.MarkDirtyRepaint(); }
            }

            UpdatePageHead();
            UpdateTabBadge();
        }

        private static TabDef FindTab(NavTab id)
        {
            for (int i = 0; i < Tabs.Length; i++)
            {
                if (Tabs[i].Id == id) { return Tabs[i]; }
            }

            return null;
        }

        private static int TabPosition(NavTab id)
        {
            for (int i = 0; i < Tabs.Length; i++)
            {
                if (Tabs[i].Id == id) { return i; }
            }

            return -1;
        }

        /// <summary>
        /// The icon alone says the category; the caption says the page. It also keeps the
        /// rail extensible: a new icon needs no room for a long word next to it.
        /// </summary>
        private void UpdatePageHead()
        {
            TabDef def = FindTab(tab);
            if (def == null) { return; }
            if (pageTitle != null) { pageTitle.text = def.Title; }
            if (pageSub != null) { pageSub.text = def.Subtitle; }
            if (pageIndex != null)
            {
                int at = TabPosition(tab);
                pageIndex.text = (at + 1).ToString("00", CultureInfo.InvariantCulture)
                    + " / " + Tabs.Length.ToString("00", CultureInfo.InvariantCulture);
            }
        }

        /// <summary>The plan keeps its count visible while the page is closed (it used to live in the tab text).</summary>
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
            if (stage != null) { stage.EnableInClassList("stage--wide", !visible); }
            if (sideToggleLabel != null) { sideToggleLabel.text = visible ? "Скрыть панель" : "Показать панель"; }
        }

        // ------------------------------------------------------------------ planner page

        /// <summary>
        /// Подключает планировщик (вызывает станция после создания мира: нужны StarSystem и корабль). Форма строится кодом
        /// при ближайшей возможности и живёт на странице «Планировщик» боковой панели.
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
                () => new[] { State.FrameIndex, State.CenterIndex }, RebuildCards);
            planner.Closed += () => { if (PlannerClosed != null) { PlannerClosed(); } };

            // Committed maneuvers show up on the plan page right away: the player sees what the button did.
            planner.Committed += () => ShowTab(NavTab.Plan);
            VisualElement page;
            if (pages.TryGetValue(NavTab.Planner, out page) && page != null) { page.Add(planner); }
            Button button;
            if (tabButtons.TryGetValue(NavTab.Planner, out button) && button != null) { button.SetEnabled(true); }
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

        /// <summary>Страница планировщика открыта: автовыбор системы отсчёта карты не должен перебивать его вид.</summary>
        /// <summary>The planner page is open AND on screen (a hidden dock does not hold the map frame or throttle the map).</summary>
        public bool PlannerOpen { get { return planner != null && planner.IsOpen && sideVisible; } }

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
            stage = root.Q("stage");
            side = root.Q("side");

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

            // top bar: chips open the bodies page, the toggle hides the dock
            chipCenterV = root.Q<Label>("chip-center-v");
            chipFrameV = root.Q<Label>("chip-frame-v");
            root.Q("chip-center").AddManipulator(new Clickable(() => ShowTab(NavTab.Frames)));
            root.Q("chip-frame").AddManipulator(new Clickable(() => ShowTab(NavTab.Frames)));
            sideToggleLabel = root.Q<Label>("side-toggle-l");
            root.Q("side-toggle").AddManipulator(new Clickable(() => SetSideVisible(!sideVisible)));

            // dock page caption and icon rail
            pageTitle = root.Q<Label>("page-title");
            pageSub = root.Q<Label>("page-sub");
            pageIndex = root.Q<Label>("page-index");
            planBadge = root.Q<Label>("tab-plan-badge");
            railTip = root.Q<Label>("rail-tip");
            pages.Clear();
            tabButtons.Clear();
            tabIcons.Clear();
            for (int i = 0; i < Tabs.Length; i++)
            {
                TabDef def = Tabs[i];
                pages[def.Id] = root.Q("page-" + def.Slug);
                BindTab(def);
            }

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
            hudGauge = root.Q<NavTiltGauge>("hud-tilt-gauge");
            if (hudGauge != null) { hudGauge.style.display = DisplayStyle.None; }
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
            button.clicked += () => ShowTab(def.Id);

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
            if (hudGauge != null)
            {
                SetShown(hudGauge, h.ShowTilt);
                if (h.ShowTilt) { hudGauge.TiltDegrees = h.TiltDegrees; }
            }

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
