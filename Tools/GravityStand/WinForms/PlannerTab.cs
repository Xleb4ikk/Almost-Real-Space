using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Galilego.Core;
using Galilego.Planning;
using Galilego.Stand;
using Galilego.Tablet;
using Galilego.Universe;
using Ship = Galilego.Spacecraft.Spacecraft;

namespace GravityStand.Win
{
    /// <summary>
    /// Gravity Stand «Планировщик» tab: enters the maneuver route here, but the calculation is done by
    /// the game's own planner files (Galilego.Planning + PlannerController + GamePlannerWorld/Propagator).
    /// The stand only supplies the world (the loaded 100-body StarSystem) and a synthetic circular
    /// parking orbit around the chosen start body at the chosen departure epoch.
    /// </summary>
    internal sealed class PlannerTab : IDisposable
    {
        private const double DaySeconds = 86400d;
        private const double AuMeters = 1.495978707e11d;
        private const int RowWidth = 506;
        private const double DefaultMaxFlightDays = 4500d;
        /// <summary>Дольше этого n-body уточнение в стенде слишком долгое — план собирается по патч-коникам.</summary>
        private const double NBodyDraftMaxDays = 1800d;

        // Планеты Солнечной системы для стендового ограничения минимальной высоты пролёта.
        private static readonly string[] MinFlybyPlanetNamesEn =
        {
            "Mercury", "Venus", "Earth", "Mars", "Jupiter", "Saturn", "Uranus", "Neptune"
        };

        private static readonly string[] MinFlybyPlanetNamesRu =
        {
            "Меркурий", "Венера", "Земля", "Марс", "Юпитер", "Сатурн", "Уран", "Нептун"
        };

        private sealed class BodyItem
        {
            public int Index;
            public string Name;
            public override string ToString() { return Name; }
        }

        private readonly MainForm host;
        private readonly MapPanel map;
        private readonly ToolTip tip = new ToolTip();

        // Engine (game code)
        private StarSystem system;
        private GravityStandClock clock;
        private double spanSeconds;
        private PlannerController ctl;
        private GamePlannerWorld world;
        private GamePlannerPropagator propagator;
        private readonly Ship standShip = new Ship(Vector3d.Zero, Vector3d.Zero, 1000d);
        private double plannerNowSeconds;
        private bool ready;

        // UI
        public readonly TabPage Page;
        private FlowLayoutPanel inputFlow;
        private ComboBox modeCombo, fromCombo, toCombo, viaCombo;
        private Panel viaPanel;
        private FlowLayoutPanel viaEditRow;
        private Label autoInfo;
        private ListBox viaList;
        private Button btnViaAdd, btnViaRemove, btnViaUp, btnViaDown;
        private CheckBox chkOrder, chkLimitTime, chkStay, chkUseCurrent, chkMinFlyby;
        private TextBox txtDays, txtOrbitAlt, txtParkPeri, txtParkApo, txtArrivalAlt, txtDepartUtc;
        private Button btnNow, btnSearch, btnBuild, btnCancel, btnCopy, btnFit, btnMinFlybySettings;
        private Label lblStatus;
        private ListView resultsList;
        private TextBox detailsBox;

        // Stand-only per-planet minimum flyby altitude constraint (values edited in FlybyAltitudeDialog).
        private readonly Dictionary<string, double> minFlybyAltitudeKm = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        private readonly int[] minFlybyBodyIndex = { -1, -1, -1, -1, -1, -1, -1, -1 };
        private readonly double[] minFlybyFloorM = new double[8];
        private volatile bool minFlybyEnabled;
        private volatile int constraintStartBody = -1;
        private volatile int constraintTargetBody = -1;
        private IPlannerWorld constrainedWorld;

        private readonly List<BodyItem> allBodies = new List<BodyItem>();
        private readonly List<BodyItem> startItems = new List<BodyItem>();
        private readonly List<BodyItem> targetItems = new List<BodyItem>();
        private readonly List<BodyItem> viaItems = new List<BodyItem>();
        private bool suppressEvents;
        private bool updatingResults;
        private bool disposed;

        private int lastVersion = -1;
        private int lastWindowsVersion = -1;
        private string lastStatus = "";
        private PlanDraft cachedDraft;
        private PlanDraft patchedNoteApplied;
        private bool draftPatchedOnly;
        private NavRouteModel routeModel;
        private PlannerRouteOverlay overlay;
        private string routeLimitNote = "";

        public PlannerTab(MainForm host, MapPanel map)
        {
            this.host = host;
            this.map = map;
            LoadMinFlybySettings();
            Page = new TabPage("Планировщик");
            BuildUi();
        }

        // ------------------------------------------------------------------ UI construction

        private Label Lbl(string text, int right = 4)
        {
            return new Label { Text = text, AutoSize = true, Margin = new Padding(0, 6, right, 0) };
        }

        private FlowLayoutPanel Row(int height)
        {
            return new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.LeftToRight, WrapContents = false, AutoSize = false,
                Height = height, Width = RowWidth, Margin = new Padding(0, 0, 0, 1), Padding = new Padding(0)
            };
        }

        private Button SmallBtn(string text, int width, EventHandler click)
        {
            var b = new Button { Text = text, Width = width, Height = 24, Margin = new Padding(1, 1, 2, 1), Padding = new Padding(0) };
            b.Click += click;
            return b;
        }

        private void BuildUi()
        {
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(3, 3, 3, 3), Margin = Padding.Empty
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 312f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40f));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 114f));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            Page.Controls.Add(root);

            var inputScroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = new Padding(0) };
            root.Controls.Add(inputScroll, 0, 0);
            inputFlow = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Location = new Point(0, 0), Margin = Padding.Empty, Padding = Padding.Empty
            };
            inputScroll.Controls.Add(inputFlow);

            // Row: mode + start
            var r1 = Row(27);
            r1.Controls.Add(Lbl("Режим:"));
            modeCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190, Margin = new Padding(0, 2, 8, 0) };
            modeCombo.Items.AddRange(new object[] { "Прямой перелёт", "Грав. манёвр (маршрут)", "Авто (подбор пролётов)" });
            modeCombo.SelectedIndex = 0;
            modeCombo.SelectedIndexChanged += (s, e) => { if (!suppressEvents) { UpdateModeUi(); OnInputChanged("Режим изменён: найдите окна или маршруты заново."); } };
            modeCombo.Tag = "mode";
            r1.Controls.Add(modeCombo);
            r1.Controls.Add(Lbl("Старт:"));
            fromCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 190, Margin = new Padding(0, 2, 0, 0) };
            fromCombo.SelectedIndexChanged += (s, e) => { if (!suppressEvents) { RefreshTargetAndVia(); OnInputChanged("Тело старта изменено: найдите окна или маршруты заново."); } };
            r1.Controls.Add(fromCombo);
            inputFlow.Controls.Add(r1);

            // Row: target + ship parking orbit altitude (used to synthesize current ship state)
            var r2 = Row(27);
            r2.Controls.Add(Lbl("Цель:"));
            toCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, Margin = new Padding(0, 2, 8, 0) };
            toCombo.SelectedIndexChanged += (s, e) => { if (!suppressEvents) { RefreshTargetAndVia(); OnInputChanged("Цель изменена: найдите окна или маршруты заново."); } };
            r2.Controls.Add(toCombo);
            r2.Controls.Add(Lbl("Орбита старта, км:"));
            txtOrbitAlt = new TextBox { Width = 58, Text = "300", Margin = new Padding(0, 2, 0, 0) };
            txtOrbitAlt.TextChanged += (s, e) => { if (!suppressEvents) OnInputChanged("Орбита старта изменена: найдите окна или маршруты заново."); };
            tip.SetToolTip(txtOrbitAlt, "Высота круговой парковочной орбиты аппарата вокруг тела старта (в игре это текущее состояние корабля).");
            r2.Controls.Add(txtOrbitAlt);
            inputFlow.Controls.Add(r2);

            // Flyby-only route editing panel
            viaPanel = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Width = RowWidth, Margin = new Padding(0), Padding = new Padding(0), Visible = false
            };
            var rVia = Row(27);
            rVia.Controls.Add(Lbl("Пролёт:"));
            viaCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, Margin = new Padding(0, 2, 4, 0) };
            rVia.Controls.Add(viaCombo);
            btnViaAdd = SmallBtn("+", 28, (s, e) => AddViaFromCombo());
            btnViaRemove = SmallBtn("−", 28, (s, e) => RemoveSelectedVia());
            btnViaUp = SmallBtn("↑", 28, (s, e) => MoveSelectedVia(-1));
            btnViaDown = SmallBtn("↓", 28, (s, e) => MoveSelectedVia(1));
            rVia.Controls.Add(btnViaAdd);
            rVia.Controls.Add(btnViaRemove);
            rVia.Controls.Add(btnViaUp);
            rVia.Controls.Add(btnViaDown);
            tip.SetToolTip(btnViaAdd, "Добавить промежуточное тело для гравитационного манёвра (до 4)");
            tip.SetToolTip(btnViaRemove, "Убрать выбранное пролётное тело");
            tip.SetToolTip(btnViaUp, "Переместить выше в порядке обхода");
            tip.SetToolTip(btnViaDown, "Переместить ниже в порядке обхода");
            viaEditRow = rVia;
            viaPanel.Controls.Add(rVia);

            autoInfo = new Label
            {
                Text = "Авто: укажите только старт и цель — промежуточные тела, порядок обхода и даты пролётов планировщик подберёт сам по минимальному ΔV.",
                AutoSize = true, MaximumSize = new Size(RowWidth - 8, 0), Margin = new Padding(0, 2, 0, 2), Visible = false
            };
            viaPanel.Controls.Add(autoInfo);

            viaList = new ListBox
            {
                Width = RowWidth - 4, Height = 46, Font = new Font("Segoe UI", 8.25f), IntegralHeight = false,
                HorizontalScrollbar = false, Margin = new Padding(0, 1, 0, 3)
            };
            viaPanel.Controls.Add(viaList);

            var rOpt = Row(26);
            chkOrder = new CheckBox { Text = "Лучший порядок обхода", AutoSize = true, Checked = true, Margin = new Padding(0, 3, 10, 0) };
            chkOrder.CheckedChanged += (s, e) => { if (!suppressEvents) OnInputChanged("Порядок обхода изменён: найдите маршруты заново."); };
            rOpt.Controls.Add(chkOrder);
            chkLimitTime = new CheckBox { Text = "Свой лимит времени", AutoSize = true, Checked = false, Margin = new Padding(0, 3, 4, 0) };
            tip.SetToolTip(chkLimitTime, "Необязательный жёсткий лимит полного времени полёта (сут). По умолчанию выключен: планировщик сам оценивает разумный горизонт по геометрии маршрута, ранжирует варианты по чистому ΔV и не выходит за конец загруженных эфемерид.");
            chkLimitTime.CheckedChanged += (s, e) =>
            {
                if (suppressEvents) return;
                if (chkLimitTime.Checked && !(ParseDouble(txtDays.Text, out double d) && d > 0d)) txtDays.Text = "4500";
                UpdateModeUi();
                OnInputChanged("Лимит времени изменён: найдите маршруты заново.");
            };
            rOpt.Controls.Add(chkLimitTime);
            txtDays = new TextBox { Width = 48, Text = "4500", Margin = new Padding(0, 2, 3, 0) };
            txtDays.TextChanged += (s, e) => { if (!suppressEvents && chkLimitTime.Checked) OnInputChanged("Лимит времени изменён: найдите маршруты заново."); };
            rOpt.Controls.Add(txtDays);
            rOpt.Controls.Add(Lbl("сут", 0));
            viaPanel.Controls.Add(rOpt);

            var rMinFlyby = Row(27);
            chkMinFlyby = new CheckBox
            {
                Text = "Мин. высота пролёта", AutoSize = true, Checked = false, Margin = new Padding(0, 3, 6, 0)
            };
            tip.SetToolTip(chkMinFlyby, "Ограничить минимальную высоту перицентра при пролёте планет значениями из настроек (кнопка «Настройки…»). Выключено — используется стандартная безопасная высота планировщика.");
            chkMinFlyby.CheckedChanged += (s, e) =>
            {
                if (suppressEvents) return;
                minFlybyEnabled = chkMinFlyby.Checked;
                OnInputChanged("Ограничение мин. высоты пролёта изменено: найдите маршруты заново.");
            };
            rMinFlyby.Controls.Add(chkMinFlyby);
            btnMinFlybySettings = SmallBtn("Настройки…", 96, (s, e) => OnMinFlybySettingsClicked());
            tip.SetToolTip(btnMinFlybySettings, "Задать минимальную высоту пролёта (км) для каждой из 8 планет Солнечной системы");
            rMinFlyby.Controls.Add(btnMinFlybySettings);
            viaPanel.Controls.Add(rMinFlyby);
            inputFlow.Controls.Add(viaPanel);

            // Row: use current orbit
            var r3 = Row(24);
            chkUseCurrent = new CheckBox { Text = "Отлёт с текущей орбиты (снять — «Задать» перицентр/апоцентр)", AutoSize = true, Checked = true, Margin = new Padding(0, 2, 0, 0) };
            chkUseCurrent.CheckedChanged += (s, e) =>
            {
                if (suppressEvents) return;
                UpdateModeUi();
                OnInputChanged("Орбита отлёта изменена: найдите окна заново.");
            };
            r3.Controls.Add(chkUseCurrent);
            inputFlow.Controls.Add(r3);

            var r4 = Row(27);
            r4.Controls.Add(Lbl("Перицентр, км:"));
            txtParkPeri = new TextBox { Width = 62, Text = "300", Margin = new Padding(0, 2, 8, 0), Enabled = false };
            txtParkPeri.TextChanged += (s, e) => { if (!suppressEvents) OnInputChanged("Орбита отлёта изменена: найдите окна заново."); };
            r4.Controls.Add(txtParkPeri);
            r4.Controls.Add(Lbl("Апоцентр, км:"));
            txtParkApo = new TextBox { Width = 62, Text = "300", Margin = new Padding(0, 2, 0, 0), Enabled = false };
            txtParkApo.TextChanged += (s, e) => { if (!suppressEvents) OnInputChanged("Орбита отлёта изменена: найдите окна заново."); };
            r4.Controls.Add(txtParkApo);
            inputFlow.Controls.Add(r4);

            var r5 = Row(24);
            r5.Controls.Add(Lbl("Прибытие, км:"));
            txtArrivalAlt = new TextBox { Width = 58, Text = "300", Margin = new Padding(0, 2, 10, 0) };
            txtArrivalAlt.TextChanged += (s, e) => { if (!suppressEvents) OnInputChanged("Высота прибытия изменена: найдите окна или маршруты заново."); };
            r5.Controls.Add(txtArrivalAlt);
            chkStay = new CheckBox { Text = "Остаться у тела (мин. ΔV)", AutoSize = true, Checked = true, Margin = new Padding(0, 2, 0, 0) };
            chkStay.CheckedChanged += (s, e) => { if (!suppressEvents) OnInputChanged("Прибытие изменено: найдите окна или маршруты заново."); };
            r5.Controls.Add(chkStay);
            inputFlow.Controls.Add(r5);

            var r6 = Row(27);
            r6.Controls.Add(Lbl("База поиска (UTC):"));
            txtDepartUtc = new TextBox { Width = 148, Margin = new Padding(0, 2, 4, 0) };
            tip.SetToolTip(txtDepartUtc, "База поиска дат: планировщик сам находит лучшие даты отлёта и прилёта (окна/маршруты), отсчитывая от этой эпохи + упреждающие 300 сут игры. Пустое поле — берётся время стенда.");
            txtDepartUtc.TextChanged += (s, e) =>
            {
                if (suppressEvents) return;
                OnInputChanged("База поиска дат изменена: найдите окна или маршруты заново.");
            };
            txtDepartUtc.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; OnSearchClicked(); }
            };
            r6.Controls.Add(txtDepartUtc);
            btnNow = SmallBtn("= время стенда", 108, (s, e) =>
            {
                if (clock == null || system == null) return;
                txtDepartUtc.Text = clock.FormatUtc(host.PlannerStandSeconds);
            });
            tip.SetToolTip(btnNow, "Подставить текущее время стенда в поле времени отлёта");
            r6.Controls.Add(btnNow);
            btnFit = SmallBtn("Кадр", 58, (s, e) =>
            {
                if (map.HasPlannerRoute) map.FitPlannerRoute();
                else host.PlannerLog("Маршрут плана ещё не построен.");
            });
            tip.SetToolTip(btnFit, "Кадр маршрута: вписать трассу и точки манёвров в карту");
            r6.Controls.Add(btnFit);
            inputFlow.Controls.Add(r6);

            var r7 = Row(29);
            btnSearch = SmallBtn("Найти окна", 96, (s, e) => OnSearchClicked());
            btnBuild = SmallBtn("Построить план", 108, (s, e) => OnBuildClicked());
            btnCancel = SmallBtn("Отменить", 76, (s, e) => OnCancelClicked());
            btnCopy = SmallBtn("Копировать", 88, (s, e) => host.PlannerCopyToClipboard(detailsBox.Text, "данные планировщика"));
            r7.Controls.Add(btnSearch);
            r7.Controls.Add(btnBuild);
            r7.Controls.Add(btnCancel);
            r7.Controls.Add(btnCopy);
            tip.SetToolTip(btnSearch, "Найти окна прямого перелёта или маршруты с гравитационными манёврами: планировщик сам ищет лучшие даты отлёта/прилёта (расчёт из файлов игры)");
            tip.SetToolTip(btnBuild, "Построить черновик плана с n-body уточнением (GamePlannerPropagator)");
            inputFlow.Controls.Add(r7);

            lblStatus = new Label
            {
                Dock = DockStyle.Fill, AutoSize = false, Text = "Эфемериды не загружены.", Font = new Font("Segoe UI", 8.25f),
                BackColor = SystemColors.ControlLightLight, BorderStyle = BorderStyle.FixedSingle, Padding = new Padding(3, 2, 3, 2),
                Margin = new Padding(0, 2, 0, 2), ForeColor = SystemColors.ControlText
            };
            root.Controls.Add(lblStatus, 0, 1);

            resultsList = new ListView
            {
                Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false,
                Font = new Font("Segoe UI", 8.25f), Margin = new Padding(0, 0, 0, 2), ShowItemToolTips = true
            };
            resultsList.Columns.Add("№", 26);
            resultsList.Columns.Add("Отлёт (UTC)", 126);
            resultsList.Columns.Add("Прилёт (UTC)", 126);
            resultsList.Columns.Add("Через", 76);
            resultsList.Columns.Add("ΔV, м/с", 62);
            resultsList.Columns.Add("Сут", 46);
            resultsList.SelectedIndexChanged += (s, e) => OnResultSelectionChanged();
            resultsList.DoubleClick += (s, e) =>
            {
                if (resultsList.SelectedItems.Count > 0) OnBuildClicked();
            };
            root.Controls.Add(resultsList, 0, 2);

            detailsBox = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
                Font = new Font("Consolas", 8.25f), BackColor = SystemColors.Window, Margin = new Padding(0, 2, 0, 0)
            };
            host.AttachCopyMenuTo(detailsBox, "данные планировщика");
            root.Controls.Add(detailsBox, 0, 3);

            ApplyInputEnabled(false);
            UpdateModeUi();
            RefreshControlStates();
        }

        // ------------------------------------------------------------------ system lifecycle

        public void OnSystemLoaded(StarSystem sys, GravityStandClock standClock, double span)
        {
            ResetEngine();
            system = sys;
            clock = standClock;
            spanSeconds = span;
            ready = sys != null && clock != null;
            if (!ready)
            {
                ApplyInputEnabled(false);
                SetStatus("Эфемериды не загружены.");
                return;
            }

            ctl = new PlannerController();
            world = new GamePlannerWorld(sys, () => plannerNowSeconds, () => standShip);
            propagator = new GamePlannerPropagator(sys, () => 1000d);
            RefreshPlanetMinFlybyTable();
            minFlybyEnabled = chkMinFlyby != null && chkMinFlyby.Checked;
            constrainedWorld = new MinFlybyWorld(world, this);
            ctl.World = constrainedWorld;
            ctl.Propagator = propagator;
            plannerNowSeconds = 0d;
            PopulateBodies();
            suppressEvents = true;
            if (txtDepartUtc != null) txtDepartUtc.Text = clock.FormatUtc(0d);
            suppressEvents = false;
            cachedDraft = null;
            routeModel = null;
            overlay = null;
            lastVersion = -1;
            lastWindowsVersion = -1;
            lastStatus = "";
            ApplyInputEnabled(true);
            UpdateModeUi();
            ctl.Clear("Задайте параметры и нажмите «Найти окна» или «Найти маршруты».");
            SyncNow(false, true);
        }

        public void OnSystemDisposed()
        {
            if (ctl != null)
            {
                try
                {
                    ctl.Cancel();
                    System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                    while (ctl.Searching && sw.ElapsedMilliseconds < 2000)
                    {
                        ctl.Tick(0d);
                        System.Threading.Thread.Sleep(5);
                    }
                }
                catch { }
            }

            ResetEngine();
            system = null;
            clock = null;
            ready = false;
            allBodies.Clear();
            startItems.Clear();
            targetItems.Clear();
            viaItems.Clear();
            suppressEvents = true;
            fromCombo.Items.Clear();
            toCombo.Items.Clear();
            viaCombo.Items.Clear();
            viaList.Items.Clear();
            suppressEvents = false;
            routeModel = null;
            overlay = null;
            cachedDraft = null;
            map.SetPlannerRoute(null);
            host.NotifyPlannerOverlayChanged(false);
            ApplyInputEnabled(false);
            SetStatus("Эфемериды не загружены.");
            resultsList.Items.Clear();
            detailsBox.Clear();
        }

        private void ResetEngine()
        {
            if (ctl != null)
            {
                try { ctl.Cancel(); } catch { }
            }

            ctl = null;
            world = null;
            constrainedWorld = null;
            propagator = null;
            ready = false;
        }

        // ------------------------------------------------------------------ stand min-flyby-altitude constraint

        /// <summary>
        /// Обёртка мира планировщика только для стенда: подменяет SafeAltitude у промежуточных
        /// планет на max(безопасная, заданная в «Настройки…»), не трогая старт (проверка орбиты
        /// корабля) и цель (высота прибытия/захвата). Все файлы игры остаются без изменений.
        /// </summary>
        private sealed class MinFlybyWorld : IPlannerWorld, IPlannerShipState
        {
            private readonly GamePlannerWorld inner;
            private readonly PlannerTab owner;

            public MinFlybyWorld(GamePlannerWorld inner, PlannerTab owner)
            {
                this.inner = inner;
                this.owner = owner;
            }

            public double UniverseNow { get { return inner.UniverseNow; } }
            public int BodyCount { get { return inner.BodyCount; } }
            public string BodyName(int i) { return inner.BodyName(i); }
            public int ParentOf(int i) { return inner.ParentOf(i); }
            public double Mu(int i) { return inner.Mu(i); }
            public double Radius(int i) { return inner.Radius(i); }
            public double SoiRadius(int i) { return inner.SoiRadius(i); }
            public double SafeAltitude(int i) { return owner.StandSafeAltitude(i, inner.SafeAltitude(i)); }
            public bool TryBodyState(int i, double universeTime, out Vector3d position, out Vector3d velocity)
            {
                return inner.TryBodyState(i, universeTime, out position, out velocity);
            }
            public bool TryShipState(out Vector3d position, out Vector3d velocity)
            {
                return inner.TryShipState(out position, out velocity);
            }
            public int ShipBody() { return inner.ShipBody(); }
            public bool ShipIsFreeFlying { get { return inner.ShipIsFreeFlying; } }
            public double ShipMass { get { return inner.ShipMass; } }
        }

        private double StandSafeAltitude(int bodyIndex, double baseSafeM)
        {
            if (!minFlybyEnabled) return baseSafeM;
            // Стартовое тело: оттуда уходит аппарат (проверка орбиты и отлётной гиперболы);
            // тело-цель: туда прибывает план (высота захвата задаётся полем «Прибытие, км»).
            if (bodyIndex == constraintStartBody || bodyIndex == constraintTargetBody) return baseSafeM;
            for (int k = 0; k < minFlybyBodyIndex.Length; k++)
            {
                if (minFlybyBodyIndex[k] == bodyIndex)
                {
                    double floor = minFlybyFloorM[k];
                    return floor > baseSafeM ? floor : baseSafeM;
                }
            }

            return baseSafeM;
        }

        private int PlanetSlot(int bodyIndex)
        {
            for (int k = 0; k < minFlybyBodyIndex.Length; k++)
            {
                if (minFlybyBodyIndex[k] == bodyIndex) return k;
            }

            return -1;
        }

        private void RefreshPlanetMinFlybyTable()
        {
            for (int k = 0; k < MinFlybyPlanetNamesEn.Length; k++)
            {
                int idx = -1;
                if (system != null)
                {
                    for (int i = 0; i < system.AllBodies.Count; i++)
                    {
                        if (string.Equals(system.AllBodies[i].Name, MinFlybyPlanetNamesEn[k], StringComparison.OrdinalIgnoreCase))
                        {
                            idx = i;
                            break;
                        }
                    }
                }

                minFlybyBodyIndex[k] = idx;
                double safeM = idx >= 0 && world != null ? world.SafeAltitude(idx) : 0d;
                double configuredKm = minFlybyAltitudeKm.TryGetValue(MinFlybyPlanetNamesEn[k], out double km) ? km : 0d;
                minFlybyFloorM[k] = Math.Max(safeM, configuredKm > 0d ? configuredKm * 1000d : 0d);
            }
        }

        private void LoadMinFlybySettings()
        {
            minFlybyAltitudeKm.Clear();
            try
            {
                string path = DataPaths.MinFlybySettingsPath;
                if (!File.Exists(path)) return;
                string[] lines = File.ReadAllLines(path);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string name = line.Substring(0, eq).Trim();
                    string valueText = line.Substring(eq + 1).Trim();
                    if (ParseDouble(valueText, out double km) && km >= 0d)
                    {
                        minFlybyAltitudeKm[name] = km;
                    }
                }
            }
            catch
            {
                // Нет/нечитаемый файл настроек — базовые значения 0.
            }
        }

        private void SaveMinFlybySettings()
        {
            try
            {
                string path = DataPaths.MinFlybySettingsPath;
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var sb = new StringBuilder();
                for (int k = 0; k < MinFlybyPlanetNamesEn.Length; k++)
                {
                    double km = minFlybyAltitudeKm.TryGetValue(MinFlybyPlanetNamesEn[k], out double value) && value > 0d ? value : 0d;
                    sb.Append(MinFlybyPlanetNamesEn[k]).Append('=').Append(km.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
                }

                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                host.PlannerLog("Планировщик: не удалось сохранить настройки мин. высоты пролёта: " + ex.Message);
            }
        }

        private string DescribeMinFlyby()
        {
            var sb = new StringBuilder();
            for (int k = 0; k < MinFlybyPlanetNamesRu.Length; k++)
            {
                if (k > 0) sb.Append(", ");
                double km = minFlybyAltitudeKm.TryGetValue(MinFlybyPlanetNamesEn[k], out double configured) && configured > 0d ? configured : 0d;
                sb.Append(MinFlybyPlanetNamesRu[k]).Append(' ')
                    .Append(km.ToString("0.###", CultureInfo.InvariantCulture)).Append(" км");
            }

            return sb.ToString();
        }

        private void OnMinFlybySettingsClicked()
        {
            if (!ready || ctl == null || system == null || world == null) return;
            RefreshPlanetMinFlybyTable();
            int count = MinFlybyPlanetNamesRu.Length;
            var initial = new double[count];
            for (int k = 0; k < count; k++)
            {
                initial[k] = minFlybyAltitudeKm.TryGetValue(MinFlybyPlanetNamesEn[k], out double configured) && configured > 0d
                    ? configured
                    : 0d;
            }

            using (var dlg = new FlybyAltitudeDialog(MinFlybyPlanetNamesRu, initial))
            {
                Form owner = Page != null ? Page.FindForm() : null;
                if (dlg.ShowDialog(owner) != DialogResult.OK) return;
                double[] values = dlg.ValuesKm;
                if (values == null || values.Length != MinFlybyPlanetNamesEn.Length) return;
                for (int k = 0; k < values.Length; k++)
                {
                    minFlybyAltitudeKm[MinFlybyPlanetNamesEn[k]] = values[k];
                }
            }

            SaveMinFlybySettings();
            RefreshPlanetMinFlybyTable();
            host.PlannerLog("Планировщик: заданы мин. высоты пролёта планет: " + DescribeMinFlyby());
            if (chkMinFlyby.Checked)
            {
                OnInputChanged("Минимальные высоты пролёта изменены: найдите маршруты заново.");
            }
            else
            {
                if (detailsBox != null) detailsBox.Text = BuildDetailsText(ctl.Status);
                RefreshControlStates();
            }
        }

        /// <summary>
        /// Догоняющая проверка для случая, когда пролётным телом выбрано само стартовое тело
        /// (обёртка мира вынужденно не поднимает SafeAltitude у старта). Пересчитывает такие
        /// маршруты с поднятым ViaMinPeriapsis, чтобы и они уважали ограничение стенда.
        /// </summary>
        private void EnforceStandConstraintOnRoutes()
        {
            if (!ready || ctl == null || ctl.Routes.Count == 0 || !minFlybyEnabled) return;
            // Сначала поднимаем ViaMinPeriapsis во всех спеках (маршруты одного порядка могут
            // делить один RouteSpec), затем пересчитываем ВСЕ маршруты, иначе часть из них
            // останется со старыми Flybys/ΔV, посчитанными до ограничения.
            bool anyPatched = false;
            for (int ri = 0; ri < ctl.Routes.Count; ri++)
            {
                RouteSolution r = ctl.Routes[ri];
                RouteSpec spec = r != null ? r.Spec : null;
                if (spec == null || spec.Bodies == null || spec.ViaMinPeriapsis == null || spec.ViaRadius == null) continue;
                for (int stop = 1; stop < spec.StopCount - 1; stop++)
                {
                    int slot = PlanetSlot(spec.Bodies[stop]);
                    if (slot < 0) continue;
                    double desiredRp = spec.ViaRadius[stop] + minFlybyFloorM[slot];
                    if (desiredRp > spec.ViaMinPeriapsis[stop] + 1e-6d)
                    {
                        spec.ViaMinPeriapsis[stop] = desiredRp;
                        anyPatched = true;
                    }
                }
            }

            if (!anyPatched) return;
            for (int ri = 0; ri < ctl.Routes.Count; ri++)
            {
                RouteSolution r = ctl.Routes[ri];
                RouteSpec spec = r != null ? r.Spec : null;
                if (spec == null || r.Times == null) continue;
                if (RouteSearch.Evaluate(spec, r.Times, out RouteSolution updated) && updated.Valid)
                {
                    ctl.Routes[ri] = updated;
                }
                else
                {
                    r.Feasible = false;
                }
            }

            ctl.Routes.Sort(RouteSearch.CompareFeasibleFirst);
        }

        public void Dispose()
        {
            disposed = true;
            tip.Dispose();
        }

        private void ApplyInputEnabled(bool enabled)
        {
            if (inputFlow != null) inputFlow.Enabled = enabled;
        }

        private void PopulateBodies()
        {
            allBodies.Clear();
            startItems.Clear();
            suppressEvents = true;
            fromCombo.Items.Clear();
            for (int i = 0; i < system.AllBodies.Count; i++)
            {
                OrbitingBody b = system.AllBodies[i];
                bool isRoot = b.Parent == null;
                var item = new BodyItem { Index = i, Name = b.Name };
                allBodies.Add(item);
                if (!isRoot)
                {
                    startItems.Add(item);
                    fromCombo.Items.Add(item);
                }
            }

            string prevStart = (fromCombo.SelectedItem as BodyItem)?.Name;
            SelectComboByName(fromCombo, startItems, IsUsableName(prevStart) ? prevStart : "Earth");
            suppressEvents = false;
            RefreshTargetAndVia();
            suppressEvents = true;
            // Defaults for a meaningful test on the real solar system: Earth -> Mars.
            string prevTo = (toCombo.SelectedItem as BodyItem)?.Name;
            if (string.IsNullOrEmpty(prevTo) || prevTo == "Earth")
            {
                SelectComboByName(toCombo, targetItems, "Mars");
            }

            suppressEvents = false;
        }

        private static bool IsUsableName(string name)
        {
            return !string.IsNullOrEmpty(name);
        }

        private void RefreshTargetAndVia()
        {
            if (system == null || ctl == null) return;
            BodyItem start = fromCombo.SelectedItem as BodyItem;
            if (start == null) return;
            int parent = world.ParentOf(start.Index);
            string prevTo = (toCombo.SelectedItem as BodyItem)?.Name;
            string prevViaSel = (viaCombo.SelectedItem as BodyItem)?.Name;

            var selectedViaNames = new List<string>();
            for (int i = 0; i < viaList.Items.Count; i++)
            {
                selectedViaNames.Add(viaList.Items[i].ToString());
            }

            suppressEvents = true;
            targetItems.Clear();
            toCombo.Items.Clear();
            for (int i = 0; i < allBodies.Count; i++)
            {
                BodyItem b = allBodies[i];
                if (b.Index == start.Index) continue;
                if (world.ParentOf(b.Index) != parent) continue;
                targetItems.Add(b);
                toCombo.Items.Add(b);
            }

            SelectComboByName(toCombo, targetItems, IsUsableName(prevTo) && prevTo != start.Name ? prevTo : "Mars");
            BodyItem target = toCombo.SelectedItem as BodyItem;
            if (target == null && targetItems.Count > 0)
            {
                toCombo.SelectedIndex = 0;
                target = toCombo.SelectedItem as BodyItem;
            }

            viaItems.Clear();
            viaCombo.Items.Clear();
            for (int i = 0; i < allBodies.Count; i++)
            {
                BodyItem b = allBodies[i];
                if (world.ParentOf(b.Index) != parent) continue;
                if (target != null && b.Index == target.Index) continue;
                viaItems.Add(b);
                viaCombo.Items.Add(b);
            }

            SelectComboByName(viaCombo, viaItems, prevViaSel);

            // Keep only valid vias (same parent, not target), preserve order.
            viaList.BeginUpdate();
            viaList.Items.Clear();
            for (int i = 0; i < selectedViaNames.Count; i++)
            {
                string name = selectedViaNames[i];
                BodyItem found = FindIn(viaItems, name);
                if (found != null) viaList.Items.Add(found);
            }

            if (target != null)
            {
                // also drop selected vias equal to the new target
                for (int i = viaList.Items.Count - 1; i >= 0; i--)
                {
                    BodyItem v = viaList.Items[i] as BodyItem;
                    if (v != null && v.Index == target.Index) viaList.Items.RemoveAt(i);
                }
            }

            viaList.EndUpdate();
            suppressEvents = false;
            UpdateModeUi();
            RefreshControlStates();
        }

        private void SelectComboByName(ComboBox combo, List<BodyItem> items, string preferred)
        {
            bool wasSuppress = suppressEvents;
            suppressEvents = true;
            int pick = -1;
            if (!string.IsNullOrEmpty(preferred))
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i].Name == preferred) { pick = i; break; }
                }
            }

            if (pick < 0 && items.Count > 0) pick = 0;
            combo.SelectedIndex = pick;
            suppressEvents = wasSuppress;
        }

        private static BodyItem FindIn(List<BodyItem> items, string name)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].Name == name) return items[i];
            }

            return null;
        }

        private void UpdateModeUi()
        {
            int mode = modeCombo != null ? modeCombo.SelectedIndex : 0;
            bool routeMode = mode >= 1;          // ручной маршрут или авто-подбор пролётов
            bool manual = mode == 1;
            bool auto = mode == 2;
            if (viaPanel != null) viaPanel.Visible = routeMode;
            if (viaEditRow != null) viaEditRow.Visible = manual;
            if (autoInfo != null) autoInfo.Visible = auto;
            if (viaList != null) viaList.Visible = manual;
            if (btnSearch != null) btnSearch.Text = routeMode ? "Найти маршруты" : "Найти окна";
            if (chkUseCurrent != null)
            {
                chkUseCurrent.Text = routeMode
                    ? "Грав. манёвр: старт только с текущей орбиты аппарата"
                    : "Отлёт с текущей орбиты (снять — задать пери/апо)";
                chkUseCurrent.Enabled = ready && !routeMode;
            }

            bool useCur = chkUseCurrent != null && chkUseCurrent.Checked;

            if (txtParkPeri != null) txtParkPeri.Enabled = ready && !routeMode && !useCur;
            if (txtParkApo != null) txtParkApo.Enabled = ready && !routeMode && !useCur;
            bool limit = routeMode && chkLimitTime != null && chkLimitTime.Checked;
            if (txtDays != null) txtDays.Enabled = ready && limit;
            if (chkOrder != null) { chkOrder.Visible = manual; chkOrder.Enabled = ready && manual; }
            if (chkLimitTime != null) chkLimitTime.Enabled = ready && routeMode;
            bool viaEnabled = ready && manual;
            if (viaList != null) viaList.Enabled = viaEnabled;
            if (viaCombo != null) viaCombo.Enabled = viaEnabled;
            if (btnViaAdd != null) btnViaAdd.Enabled = viaEnabled && viaItems.Count > 0 && viaList.Items.Count < 4;
            if (btnViaRemove != null) btnViaRemove.Enabled = viaEnabled;
            if (btnViaUp != null) btnViaUp.Enabled = viaEnabled;
            if (btnViaDown != null) btnViaDown.Enabled = viaEnabled;
            if (chkMinFlyby != null)
            {
                chkMinFlyby.Visible = routeMode;
                chkMinFlyby.Enabled = ready && routeMode;
            }

            if (btnMinFlybySettings != null)
            {
                btnMinFlybySettings.Visible = routeMode;
                btnMinFlybySettings.Enabled = ready && routeMode;
            }
        }

        private void RefreshControlStates()
        {
            bool loaded = ready && ctl != null;
            bool busy = loaded && ctl.Busy;
            bool searching = loaded && ctl.Searching;
            if (btnSearch != null) btnSearch.Enabled = loaded && !busy;
            if (btnBuild != null) btnBuild.Enabled = loaded && !busy && ctl.WindowCount > 0 && ctl.Selected >= 0;
            if (btnCancel != null) btnCancel.Enabled = busy;
            if (btnCopy != null) btnCopy.Enabled = detailsBox != null && detailsBox.TextLength > 0;
            if (btnFit != null) btnFit.Enabled = map.HasPlannerRoute;
            if (btnNow != null) btnNow.Enabled = loaded;
            if (btnViaAdd != null && ready && modeCombo.SelectedIndex == 1) btnViaAdd.Enabled = viaItems.Count > 0 && viaList.Items.Count < 4;
            if (resultsList != null) resultsList.Enabled = loaded;
            if (txtOrbitAlt != null) txtOrbitAlt.Enabled = loaded;
            if (txtArrivalAlt != null) txtArrivalAlt.Enabled = loaded;
            if (txtDepartUtc != null) txtDepartUtc.Enabled = loaded;
            if (chkStay != null) chkStay.Enabled = loaded;
            if (chkMinFlyby != null) chkMinFlyby.Enabled = loaded && modeCombo != null && modeCombo.SelectedIndex >= 1;
            if (btnMinFlybySettings != null) btnMinFlybySettings.Enabled = loaded && modeCombo != null && modeCombo.SelectedIndex >= 1;
            if (modeCombo != null) modeCombo.Enabled = loaded;
            if (fromCombo != null) fromCombo.Enabled = loaded;
            if (toCombo != null) toCombo.Enabled = loaded;
            if (btnSearch != null && loaded && busy) btnSearch.Enabled = false;
        }

        // ------------------------------------------------------------------ input handling

        private void OnInputChanged(string reason)
        {
            if (suppressEvents || !ready || ctl == null) return;
            ctl.Cancel();
            ctl.Clear(reason);
            draftPatchedOnly = false;
            patchedNoteApplied = null;
            routeModel = null;
            overlay = null;
            cachedDraft = null;
            map.SetPlannerRoute(null);
            host.NotifyPlannerOverlayChanged(false);
            ClearResultsUi(reason);
            SyncNow(false, true);
        }

        private void ClearResultsUi(string status)
        {
            if (resultsList != null)
            {
                updatingResults = true;
                resultsList.BeginUpdate();
                resultsList.Items.Clear();
                resultsList.EndUpdate();
                updatingResults = false;
            }

            if (detailsBox != null)
            {
                detailsBox.Text = BuildDetailsText(status);
            }
        }

        private void SetStatus(string text)
        {
            if (lblStatus != null) lblStatus.Text = text ?? "";
        }

        private void ShowInputError(string message)
        {
            string text = "Ошибка ввода: " + message;
            SetStatus(text);
            lastStatus = ctl != null ? (ctl.Status ?? "") : "";
            if (detailsBox != null) detailsBox.Text = BuildDetailsText(text);
            host.PlannerLog("Планировщик: " + message);
            RefreshControlStates();
        }

        private static bool ParseDouble(string text, out double value)
        {
            value = 0d;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string t = text.Trim().Replace(',', '.');
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
        }

        /// <summary>Пустое поле — не ошибка: планировщик сам подставляет разумное значение по умолчанию.</summary>
        private bool ReadOptionalNumber(TextBox box, string title, double fallback, double min, bool strictlyPositive, out double value, out string error, string unit = "км")
        {
            error = "";
            value = fallback;
            if (box == null || string.IsNullOrWhiteSpace(box.Text))
            {
                if (box != null)
                {
                    bool wasSuppress = suppressEvents;
                    suppressEvents = true;
                    box.Text = fallback.ToString("0.###", CultureInfo.InvariantCulture);
                    suppressEvents = wasSuppress;
                }

                host.PlannerLog("Планировщик: поле «" + title + "» пустое — принято "
                    + fallback.ToString("0.###", CultureInfo.InvariantCulture) + " " + unit + ".");
                return true;
            }

            if (!ParseDouble(box.Text, out value) || (strictlyPositive ? !(value > min) : !(value >= min)))
            {
                error = title + ": нужно " + (strictlyPositive ? "положительное" : "неотрицательное") + " число (" + unit + ").";
                return false;
            }

            return true;
        }

        private bool TryReadUiInputs(out bool flyby, out double orbitAltKm, out double departureSeconds, out string error)
        {
            // flyby = маршрутный режим (ручной список пролётов ИЛИ авто-подбор); auto уточняется ниже.
            int modeIndex = modeCombo.SelectedIndex;
            flyby = modeIndex >= 1;
            bool auto = modeIndex == 2;
            orbitAltKm = 0d;
            departureSeconds = 0d;
            error = "";
            if (system == null || ctl == null || world == null || clock == null)
            {
                error = "Эфемериды ещё не загружены.";
                return false;
            }

            BodyItem from = fromCombo.SelectedItem as BodyItem;
            BodyItem to = toCombo.SelectedItem as BodyItem;
            if (from == null) { error = "Выберите тело старта."; return false; }
            if (to == null) { error = "Выберите цель."; return false; }
            if (from.Index == to.Index) { error = "Старт и цель совпадают."; return false; }

            if (!ReadOptionalNumber(txtOrbitAlt, "Высота орбиты старта", 300d, 0d, true, out orbitAltKm, out error))
            {
                return false;
            }

            if (!ReadOptionalNumber(txtArrivalAlt, "Высота прибытия", 300d, 0d, false, out double arrAlt, out error))
            {
                return false;
            }

            double parkPeri = 0d, parkApo = 0d;
            if (!flyby && !chkUseCurrent.Checked)
            {
                if (!ReadOptionalNumber(txtParkPeri, "Перицентр орбиты отлёта", orbitAltKm, 0d, false, out parkPeri, out error))
                {
                    return false;
                }

                if (!ReadOptionalNumber(txtParkApo, "Апоцентр орбиты отлёта", Math.Max(parkPeri, orbitAltKm), 0d, false, out parkApo, out error))
                {
                    return false;
                }
            }
            else
            {
                parkPeri = orbitAltKm;
                parkApo = orbitAltKm;
            }

            double maxDays = DefaultMaxFlightDays;
            if (flyby && chkLimitTime.Checked)
            {
                if (!ReadOptionalNumber(txtDays, "Максимальное время полёта", DefaultMaxFlightDays, 0d, true, out maxDays, out error, "сут"))
                {
                    return false;
                }
            }

            routeLimitNote = "";

            if (flyby)
            {
                var vias = new List<int>();
                for (int i = 0; i < viaList.Items.Count; i++)
                {
                    BodyItem v = viaList.Items[i] as BodyItem;
                    if (v != null) vias.Add(v.Index);
                }

                if (!auto)
                {
                    if (vias.Count == 0)
                    {
                        error = "Добавьте промежуточное тело для гравитационного манёвра кнопкой «+» (или включите режим «Авто (подбор пролётов)»).";
                        return false;
                    }

                    if (vias.Count > 4)
                    {
                        error = "Слишком много промежуточных тел (до 4).";
                        return false;
                    }
                }

                ctl.Settings.Vias.Clear();
                if (!auto) { ctl.Settings.Vias.AddRange(vias); }
            }
            else
            {
                ctl.Settings.Vias.Clear();
            }

            string utcText = txtDepartUtc.Text;
            if (string.IsNullOrWhiteSpace(utcText))
            {
                departureSeconds = Math.Max(0d, Math.Min(spanSeconds, host.PlannerStandSeconds));
                bool wasSuppress = suppressEvents;
                suppressEvents = true;
                txtDepartUtc.Text = clock.FormatUtc(departureSeconds);
                suppressEvents = wasSuppress;
                host.PlannerLog("Планировщик: поле «База поиска (UTC)» пустое — взято время стенда: "
                    + clock.FormatUtc(departureSeconds) + " UTC.");
            }
            else if (!GravityStandTime.TryParseUtc(utcText, out double utcJd))
            {
                error = "Не удалось разобрать время отлёта «" + utcText + "». Формат: ДД.ММ.ГГГГ[ ЧЧ:ММ[:СС]] или ГГГГ-ММ-ДД[ ЧЧ:ММ[:СС]] (UTC).";
                return false;
            }
            else
            {
                departureSeconds = clock.UtcJdToSeconds(utcJd);
                if (departureSeconds < -0.5d || departureSeconds > spanSeconds + 0.5d)
                {
                    error = "Время отлёта " + clock.FormatUtc(departureSeconds) + " вне загруженного интервала эфемерид ["
                        + clock.FormatUtc(0d) + "; " + clock.FormatUtc(spanSeconds) + "].";
                    return false;
                }

                departureSeconds = Math.Max(0d, Math.Min(spanSeconds, departureSeconds));
            }

            // Жёсткая граница стенда — конец загруженных эфемерид: за ним тела идут только
            // кеплеровым продолжением, и «маршрут» на десятки лет превращается в маразм на карте.
            double allowedDays = Math.Max(0d, (spanSeconds - departureSeconds) / DaySeconds);
            if (flyby && allowedDays < 1d)
            {
                error = "До конца интервала эфемерид (" + clock.FormatUtc(spanSeconds) + " UTC) осталось меньше суток — маршрут не помещается. Сдвиньте базу поиска раньше.";
                return false;
            }

            if (flyby)
            {
                string fmt = "0.##";
                if (chkLimitTime.Checked)
                {
                    ctl.Settings.LimitFlightTime = true;
                    double clamped = Math.Max(0d, Math.Min(maxDays, allowedDays));
                    ctl.Settings.MaxFlightDays = clamped;
                    ctl.Settings.AutoMaxFlightDays = 0d;
                    routeLimitNote = "лимит " + clamped.ToString(fmt, CultureInfo.InvariantCulture) + " сут";
                    if (maxDays > allowedDays + 1e-9d)
                    {
                        routeLimitNote += " (урезан до конца эфемерид)";
                    }
                }
                else
                {
                    ctl.Settings.LimitFlightTime = false;
                    ctl.Settings.MaxFlightDays = maxDays;
                    ctl.Settings.AutoMaxFlightDays = 0d;
                    routeLimitNote = "";
                }
            }
            else
            {
                ctl.Settings.LimitFlightTime = false;
                ctl.Settings.MaxFlightDays = DefaultMaxFlightDays;
                ctl.Settings.AutoMaxFlightDays = 0d;
            }

            ctl.Settings.HorizonS = spanSeconds > 0d ? Math.Max(0d, spanSeconds - 1d) : 0d;
            ctl.Settings.SearchSpanS = flyby ? Math.Max(0d, spanSeconds - departureSeconds) : 0d;
            ctl.Settings.Mode = auto ? PlannerMode.Auto : (flyby ? PlannerMode.Flyby : PlannerMode.Transfer);
            ctl.Settings.To = to.Index;
            ctl.Settings.OptimizeOrder = chkOrder.Checked;
            ctl.Settings.UseCurrentOrbit = flyby ? true : chkUseCurrent.Checked;
            ctl.Settings.ParkAltitudeKm = parkPeri;
            ctl.Settings.ParkApoapsisKm = Math.Max(parkApo, parkPeri);
            ctl.Settings.ArrivalAltitudeKm = arrAlt;
            ctl.Settings.StayAtBody = chkStay.Checked;
            // Снимок стендового ограничения для фонового потока поиска: обёртка мира читает
            // только эти поля, без обращения к контролам WinForms из Task.Run.
            minFlybyEnabled = chkMinFlyby.Checked;
            constraintStartBody = from.Index;
            constraintTargetBody = to.Index;
            return true;
        }

        /// <summary>Synthesizes the ship's circular parking orbit around the selected start body at epoch t0.</summary>
        private bool PrepareStandShip(int fromBody, double orbitAltKm, double t0, out string error)
        {
            error = "";
            if (system == null || fromBody < 0 || fromBody >= system.AllBodies.Count)
            {
                error = "Некорректное тело старта.";
                return false;
            }

            OrbitingBody body = system.AllBodies[fromBody];
            OrbitingBody parent = body.Parent;
            if (parent == null)
            {
                error = "Тело старта без родителя: планировщик строит перелёты между телами одного родителя.";
                return false;
            }

            try
            {
                system.EvaluateBodyState(body, t0, out Vector3d bp, out Vector3d bv);
                system.EvaluateBodyState(parent, t0, out Vector3d pp, out Vector3d pv);
                Vector3d relR = bp - pp;
                Vector3d relV = bv - pv;
                Vector3d normal = Vector3d.Cross(relR, relV);
                if (!(normal.SqrMagnitude > 1e-18d * relR.SqrMagnitude * Math.Max(1d, relV.SqrMagnitude)))
                    normal = new Vector3d(0d, 0d, 1d);
                normal = normal.Normalized;
                Vector3d radial = relR.Normalized;
                if (!(radial.SqrMagnitude > 0.5d)) radial = new Vector3d(1d, 0d, 0d);
                // prograde circular orbit in the start body's orbital plane (same normal as TransferSpec/RouteSpec)
                Vector3d tangent = Vector3d.Cross(normal, radial).Normalized;
                double r = body.Radius + orbitAltKm * 1000d;
                double mu = body.ResolveStandardGravitationalParameter();
                if (!(r > 0d) || !(mu > 0d))
                {
                    error = "Некорректные радиус или GM тела старта.";
                    return false;
                }

                double vCirc = Math.Sqrt(mu / r);
                standShip.Position = bp + radial * r;
                standShip.Velocity = bv + tangent * vCirc;
                standShip.Mass = 1000d;
                return true;
            }
            catch (Exception ex)
            {
                error = "Не удалось получить состояние тела старта на эпоху отлёта: " + ex.Message;
                return false;
            }
        }

        // ------------------------------------------------------------------ actions

        private void OnSearchClicked()
        {
            if (!ready || ctl == null)
            {
                host.PlannerLog("Планировщик: эфемериды ещё не загружены.");
                return;
            }

            if (ctl.Busy || ctl.Searching)
            {
                host.PlannerLog("Планировщик: предыдущий расчёт ещё выполняется — отмените его или дождитесь завершения.");
                return;
            }

            if (!TryReadUiInputs(out bool flyby, out double orbitAltKm, out double departureSeconds, out string error))
            {
                ShowInputError(error);
                return;
            }

            BodyItem from = fromCombo.SelectedItem as BodyItem;
            if (!PrepareStandShip(from.Index, orbitAltKm, departureSeconds, out error))
            {
                ShowInputError(error);
                return;
            }

            plannerNowSeconds = departureSeconds;
            cachedDraft = null;
            patchedNoteApplied = null;
            draftPatchedOnly = false;
            routeModel = null;
            overlay = null;
            map.SetPlannerRoute(null);
            host.NotifyPlannerOverlayChanged(false);

            bool autoMode = ctl.Settings.Mode == PlannerMode.Auto;
            host.PlannerLog("Планировщик: старт " + from.Name + " (круговая орбита " + orbitAltKm.ToString("0.###", CultureInfo.InvariantCulture)
                + " км), база поиска " + clock.FormatUtc(departureSeconds) + " UTC; "
                + (autoMode
                    ? "авто-подбор маршрутов с грав. манёврами (промежуточные тела, порядок и даты ищет планировщик"
                        + (string.IsNullOrEmpty(routeLimitNote) ? ", авто-горизонт по геометрии маршрута" : ", " + routeLimitNote) + ")…"
                    : flyby ? "поиск маршрутов с грав. манёврами (даты отлёта ищет планировщик"
                        + (string.IsNullOrEmpty(routeLimitNote) ? ", авто-горизонт по геометрии маршрута" : ", " + routeLimitNote) + ")…"
                        : "поиск окон перелёта (даты отлёта ищет планировщик)…"));
            bool started = ctl.Search();
            if (!started && !ctl.Searching)
            {
                host.PlannerLog("Планировщик: " + ctl.Status);
            }

            SyncNow(false, true);
        }

        private void OnBuildClicked()
        {
            if (!ready || ctl == null) return;
            if (ctl.Busy || ctl.Searching)
            {
                host.PlannerLog("Планировщик: идёт расчёт — дождитесь завершения или нажмите «Отменить».");
                return;
            }

            if (ctl.WindowCount <= 0 || ctl.Selected < 0)
            {
                SetStatus("Сначала найдите окна/маршруты и выберите строку.");
                lastStatus = ctl.Status ?? "";
                host.PlannerLog("Планировщик: сначала найдите окна/маршруты и выберите строку.");
                return;
            }

            cachedDraft = null;
            patchedNoteApplied = null;
            routeModel = null;
            overlay = null;
            map.SetPlannerRoute(null);
            host.NotifyPlannerOverlayChanged(false);
            double flightS = SelectedFlightSeconds();
            draftPatchedOnly = double.IsFinite(flightS) && flightS > NBodyDraftMaxDays * DaySeconds;
            if (draftPatchedOnly)
            {
                host.PlannerLog("Планировщик: перелёт " + (flightS / DaySeconds).ToString("F0", CultureInfo.InvariantCulture)
                    + " сут > " + NBodyDraftMaxDays.ToString("F0", CultureInfo.InvariantCulture)
                    + " сут — n-body уточнение в стенде пропущено, план по патч-коникам (ориентировочный).");
            }

            // Итератор захватывает propagator при вызове MakeDraftCo/MakeTransferDraftCo; null — штатный
            // патч-кониковый путь самого планировщика без n-body выстрелов.
            ctl.Propagator = draftPatchedOnly ? null : propagator;
            bool begun = ctl.BeginDraft();
            ctl.Propagator = propagator;
            if (!begun)
            {
                draftPatchedOnly = false;
                SetStatus(ctl.Status);
                host.PlannerLog("Планировщик: " + ctl.Status);
                return;
            }

            host.PlannerLog("Планировщик: построение плана"
                + (draftPatchedOnly ? " по патч-коникам…" : " с n-body уточнением…"));
            SyncNow(false, false);
            // Advance one small slice immediately so the UI has something to show even before the timer fires.
            ctl.Tick(40d);
            bool finishedNow = !ctl.Busy;
            SyncNow(finishedNow && ctl.Draft != null && ctl.Draft.Valid, false);
            if (finishedNow && ctl.Draft != null && ctl.Draft.Valid)
            {
                host.PlannerLog("Планировщик: план готов — " + ctl.Draft.Impulses.Count.ToString(CultureInfo.InvariantCulture)
                    + " импульсов, ΔV " + ctl.Draft.TotalDv.ToString("F1", CultureInfo.InvariantCulture) + " м/с.");
            }
        }

        private double SelectedFlightSeconds()
        {
            if (ctl == null || ctl.Selected < 0) return double.NaN;
            if (ctl.Settings.Mode == PlannerMode.Transfer)
            {
                return ctl.Selected < ctl.Windows.Count ? ctl.Windows[ctl.Selected].Tof : double.NaN;
            }

            return ctl.Selected < ctl.Routes.Count ? ctl.Routes[ctl.Selected].FlightS : double.NaN;
        }

        private void OnCancelClicked()
        {
            if (ctl == null || !ctl.Busy) return;
            ctl.Cancel();
            host.PlannerLog("Планировщик: отменено.");
            SyncNow(false, false);
        }

        private void OnResultSelectionChanged()
        {
            if (updatingResults || ctl == null || !ready) return;
            if (resultsList.SelectedItems.Count == 0) return;
            if (!(resultsList.SelectedItems[0].Tag is int idx)) return;
            if (idx == ctl.Selected && ctl.Draft == null) return;
            cachedDraft = null;
            patchedNoteApplied = null;
            draftPatchedOnly = false;
            routeModel = null;
            overlay = null;
            ctl.Select(idx);
            map.SetPlannerRoute(null);
            host.NotifyPlannerOverlayChanged(false);
            SyncNow(false, true);
        }

        private void AddViaFromCombo()
        {
            if (!ready || modeCombo.SelectedIndex != 1) return;
            if (viaList.Items.Count >= 4) return;
            BodyItem pick = viaCombo.SelectedItem as BodyItem;
            if (pick == null) return;
            viaList.Items.Add(new BodyItem { Index = pick.Index, Name = pick.Name });
            OnInputChanged("Список пролётных тел изменён: найдите маршруты заново.");
        }

        private void RemoveSelectedVia()
        {
            if (viaList.SelectedIndex < 0) return;
            viaList.Items.RemoveAt(viaList.SelectedIndex);
            OnInputChanged("Список пролётных тел изменён: найдите маршруты заново.");
        }

        private void MoveSelectedVia(int delta)
        {
            int i = viaList.SelectedIndex;
            int j = i + delta;
            if (i < 0 || j < 0 || j >= viaList.Items.Count) return;
            object item = viaList.Items[i];
            viaList.Items.RemoveAt(i);
            viaList.Items.Insert(j, item);
            viaList.SelectedIndex = j;
            OnInputChanged("Порядок пролётных тел изменён: найдите маршруты заново.");
        }

        // ------------------------------------------------------------------ ticking / syncing

        public void Tick()
        {
            if (!ready || ctl == null || disposed) return;
            bool busyBefore = ctl.Busy;
            if (ctl.Busy || ctl.Searching)
            {
                try { ctl.Tick(40d); }
                catch (Exception ex)
                {
                    host.PlannerLog("Планировщик: ошибка расчёта: " + ex.Message);
                }

                EnforceStandConstraintOnRoutes();
            }

            string st = ctl.Status ?? "";
            if (st != lastStatus)
            {
                lastStatus = st;
                SetStatus(st);
                RefreshControlStates();
            }

            if (ctl.Searching && ctl.SearchProgressTotal > 0)
            {
                SetStatus(st + " · этап " + ctl.SearchProgressDone.ToString(CultureInfo.InvariantCulture)
                    + "/" + ctl.SearchProgressTotal.ToString(CultureInfo.InvariantCulture));
            }

            if (ctl.Busy && !ctl.Searching && ctl.Shots > 0 && !draftPatchedOnly)
            {
                SetStatus(st + " · выстрелов: " + ctl.Shots.ToString(CultureInfo.InvariantCulture));
            }

            bool busyAfter = ctl.Busy;
            if (ctl.WindowsVersion != lastWindowsVersion)
            {
                SyncNow(false, true);
            }
            else if (busyBefore && !busyAfter)
            {
                bool draftReady = ctl.Draft != null && ctl.Draft.Valid;
                SyncNow(draftReady, true);
                if (draftReady)
                {
                    host.PlannerLog("Планировщик: план готов — " + (ctl.Draft != null ? ctl.Draft.Impulses.Count.ToString(CultureInfo.InvariantCulture) : "0")
                        + " импульсов, ΔV " + (ctl.Draft != null ? ctl.Draft.TotalDv.ToString("F1", CultureInfo.InvariantCulture) : "—") + " м/с.");
                }
            }

            if (ctl.Version != lastVersion) lastVersion = ctl.Version;
        }

        private void SyncNow(bool allowDraftFit, bool rebuildResults)
        {
            if (ctl == null) return;
            lastVersion = ctl.Version;
            lastWindowsVersion = ctl.WindowsVersion;
            lastStatus = ctl.Status ?? "";
            SetStatus(lastStatus);
            if (rebuildResults) RefreshResultsList();
            RefreshDetailsAndOverlay(allowDraftFit);
            RefreshControlStates();
        }

        private void RefreshResultsList()
        {
            if (resultsList == null || ctl == null) return;
            updatingResults = true;
            resultsList.BeginUpdate();
            resultsList.Items.Clear();
            int selectIndex = ctl.Selected;
            if (ctl.Settings.Mode == PlannerMode.Transfer)
            {
                for (int i = 0; i < ctl.Windows.Count; i++)
                {
                    TransferSolution w = ctl.Windows[i];
                    var item = new ListViewItem((i + 1).ToString(CultureInfo.InvariantCulture));
                    item.SubItems.Add(clock.FormatUtc(w.T0));
                    item.SubItems.Add(clock.FormatUtc(w.T1));
                    item.SubItems.Add("—");
                    item.SubItems.Add(w.Total.ToString("F1", CultureInfo.InvariantCulture));
                    item.SubItems.Add((w.Tof / DaySeconds).ToString("F1", CultureInfo.InvariantCulture));
                    item.Tag = i;
                    item.ToolTipText = "Окно " + (i + 1) + ": " + clock.FormatUtc(w.T0) + " → " + clock.FormatUtc(w.T1)
                        + " · ΔV " + w.Total.ToString("F1", CultureInfo.InvariantCulture) + " м/с";
                    resultsList.Items.Add(item);
                }
            }
            else
            {
                for (int i = 0; i < ctl.Routes.Count; i++)
                {
                    RouteSolution r = ctl.Routes[i];
                    var item = new ListViewItem((i + 1).ToString(CultureInfo.InvariantCulture));
                    item.SubItems.Add(clock.FormatUtc(r.Times[0]));
                    item.SubItems.Add(clock.FormatUtc(r.Times[r.Times.Length - 1]));
                    var viaNames = new List<string>();
                    for (int k = 1; k < r.Bodies.Length - 1; k++) viaNames.Add(world.BodyName(r.Bodies[k]));
                    item.SubItems.Add(viaNames.Count > 0 ? string.Join(" → ", viaNames) : "—");
                    item.SubItems.Add(r.Total.ToString("F1", CultureInfo.InvariantCulture) + (r.Feasible ? "" : " !"));
                    item.SubItems.Add((r.FlightS / DaySeconds).ToString("F1", CultureInfo.InvariantCulture));
                    item.Tag = i;
                    string fullSeq = SequenceText(r.Bodies);
                    item.ToolTipText = fullSeq + " · ΔV " + r.Total.ToString("F1", CultureInfo.InvariantCulture) + " м/с"
                        + (r.Feasible ? "" : " · недобор поворота");
                    resultsList.Items.Add(item);
                }
            }

            if (selectIndex >= 0 && selectIndex < resultsList.Items.Count)
            {
                resultsList.Items[selectIndex].Selected = true;
                resultsList.Items[selectIndex].Focused = true;
                resultsList.EnsureVisible(selectIndex);
            }

            resultsList.EndUpdate();
            updatingResults = false;
        }

        private string SequenceText(int[] bodies)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < bodies.Length; i++)
            {
                if (i > 0) sb.Append(" → ");
                sb.Append(world.BodyName(bodies[i]));
            }

            return sb.ToString();
        }

        private void RefreshDetailsAndOverlay(bool allowFit)
        {
            if (ctl == null) return;
            bool hasDraft = ctl.Draft != null && ctl.Draft.Valid;
            if (hasDraft)
            {
                if (draftPatchedOnly && ctl.Draft.Valid && !ReferenceEquals(patchedNoteApplied, ctl.Draft))
                {
                    string add = "Дуга длиннее " + NBodyDraftMaxDays.ToString("F0", CultureInfo.InvariantCulture)
                        + " сут: n-body уточнение в стенде пропущено, план — по патч-коникам (ориентировочный).";
                    ctl.Draft.Note = string.IsNullOrEmpty(ctl.Draft.Note) ? add : ctl.Draft.Note + " " + add;
                    patchedNoteApplied = ctl.Draft;
                }

                if (!ReferenceEquals(cachedDraft, ctl.Draft))
                {
                    cachedDraft = ctl.Draft;
                    try
                    {
                        routeModel = NavRouteBuilder.Build(world, draftPatchedOnly ? null : propagator, ctl.Draft, ctl.Settings, ctl.FromBody, 1000d, 0d, 0d);
                    }
                    catch (Exception ex)
                    {
                        routeModel = NavRouteModel.Empty("Ошибка построения трассы: " + ex.Message);
                        host.PlannerLog("Планировщик: " + ex.Message);
                    }

                    overlay = BuildOverlay(routeModel, ctl.Draft);
                }

                if (overlay != null && overlay.Valid)
                {
                    map.SetPlannerRoute(overlay);
                    host.NotifyPlannerOverlayChanged(true);
                    if (allowFit)
                    {
                        map.FitPlannerRoute();
                    }
                }
                else
                {
                    map.SetPlannerRoute(null);
                    host.NotifyPlannerOverlayChanged(false);
                }
            }
            else
            {
                cachedDraft = null;
                routeModel = null;
                overlay = null;
                map.SetPlannerRoute(null);
                host.NotifyPlannerOverlayChanged(false);
            }

            string text = BuildDetailsText(ctl.Status);
            if (detailsBox != null)
            {
                int selStart = detailsBox.SelectionStart;
                detailsBox.Text = text;
                if (selStart >= 0 && selStart <= detailsBox.TextLength) detailsBox.SelectionStart = selStart;
            }
        }

        // ------------------------------------------------------------------ details text

        private string BodyName(int index)
        {
            if (world == null || index < 0 || index >= world.BodyCount) return "?";
            return world.BodyName(index);
        }

        private string BuildDetailsText(string status)
        {
            var sb = new StringBuilder();
            sb.AppendLine("ПЛАНИРОВЩИК ГРАВИТАЦИОННЫХ МАНЁВРОВ · расчёт из файлов игры (Galilego.Planning / таблица планшета)");
            if (!ready || ctl == null || system == null || clock == null)
            {
                sb.AppendLine();
                sb.AppendLine("Эфемериды не загружены — сгенерируйте или загрузите интервал.");
                return sb.ToString();
            }

            BodyItem from = fromCombo.SelectedItem as BodyItem;
            BodyItem to = toCombo.SelectedItem as BodyItem;
            bool flyby = ctl.Settings.Mode == PlannerMode.Flyby;
            bool auto = ctl.Settings.Mode == PlannerMode.Auto;
            bool routeMode = flyby || auto;
            sb.AppendLine("База поиска дат (лучшие даты отлёта/прилёта планировщик ищет сам): " + clock.FormatUtc(plannerNowSeconds) + " UTC · T+ "
                + GravityStandClock.FormatElapsed(plannerNowSeconds));
            sb.AppendLine("Интервал эфемерид: " + clock.FormatUtc(0d) + " — " + clock.FormatUtc(spanSeconds) + " UTC");
            sb.AppendLine("Режим: " + (auto ? "гравитационный манёвр (авто: промежуточные тела подбирает планировщик)"
                : flyby ? "гравитационный манёвр (маршрут)" : "прямой перелёт"));
            if (from != null)
            {
                OrbitingBody fb = system.AllBodies[from.Index];
                double r = fb.Radius + Math.Max(0d, ParseDoubleOrZero(txtOrbitAlt.Text)) * 1000d;
                sb.AppendLine("Старт: " + from.Name + " · условная круговая орбита аппарата "
                    + ParseDoubleOrZero(txtOrbitAlt.Text).ToString("0.###", CultureInfo.InvariantCulture) + " км (r = "
                    + (r / 1000d).ToString("N1", CultureInfo.InvariantCulture) + " км, μ = "
                    + (fb.ResolveStandardGravitationalParameter() / 1e9).ToString("F3", CultureInfo.InvariantCulture) + " км³/с²)");
            }

            if (to != null)
            {
                sb.AppendLine("Цель: " + to.Name + " · высота прибытия " + ParseDoubleOrZero(txtArrivalAlt.Text).ToString("0.###", CultureInfo.InvariantCulture)
                    + " км · " + (chkStay.Checked ? "остаться у тела (минимальный захват, эллипс до SOI)" : "пролёт без захвата"));
            }

            if (routeMode)
            {
                sb.AppendLine("Мин. высота пролёта планет: " + (chkMinFlyby != null && chkMinFlyby.Checked
                    ? "ограничение включено · " + DescribeMinFlyby()
                    : "стандартная безопасная (ограничение выключено)"));
                var viaNames = new List<string>();
                if (!auto)
                {
                    for (int i = 0; i < viaList.Items.Count; i++) viaNames.Add(viaList.Items[i].ToString());
                }

                string limitText;
                if (!string.IsNullOrEmpty(routeLimitNote))
                {
                    limitText = routeLimitNote;
                }
                else if (chkLimitTime.Checked)
                {
                    limitText = "лимит " + ctl.EffectiveMaxFlightDays.ToString("0.##", CultureInfo.InvariantCulture) + " сут";
                }
                else if (ctl.AutoFlightLimitApplied && ctl.EffectiveMaxFlightDays > 0d)
                {
                    limitText = "автолимит " + ctl.EffectiveMaxFlightDays.ToString("0.##", CultureInfo.InvariantCulture)
                        + " сут (авто по геометрии маршрута)";
                }
                else
                {
                    limitText = "без лимита времени";
                }

                if (auto)
                {
                    sb.AppendLine("Пролётные тела: подбираются автоматически по минимальному ΔV (порядок обхода — тоже) · " + limitText);
                }
                else
                {
                    sb.AppendLine("Пролётные тела: " + (viaNames.Count > 0 ? string.Join(" → ", viaNames) : "(не заданы)")
                        + " · " + (chkOrder.Checked ? "лучший порядок обхода" : "порядок как в списке")
                        + " · " + limitText);
                }
            }
            else
            {
                sb.AppendLine("Орбита отлёта: " + (chkUseCurrent.Checked
                    ? "текущая (круговая орбита аппарата у старта)"
                    : "задать: перицентр " + txtParkPeri.Text.Trim() + " км, апоцентр " + txtParkApo.Text.Trim() + " км"));
            }

            sb.AppendLine("СТАТУС: " + (string.IsNullOrEmpty(status) ? "—" : status));

            if (ctl.Settings.Mode == PlannerMode.Transfer)
            {
                AppendTransferSolutions(sb);
            }
            else
            {
                AppendRouteSolutions(sb);
            }

            if (ctl.Draft != null && (ctl.Draft.Valid || !string.IsNullOrEmpty(ctl.Draft.Note)))
            {
                AppendDraft(sb, ctl.Draft, flyby);
            }

            return sb.ToString();
        }

        private static double ParseDoubleOrZero(string s)
        {
            return ParseDouble(s, out double v) ? v : 0d;
        }

        private void AppendTransferSolutions(StringBuilder sb)
        {
            if (ctl.Windows.Count == 0)
            {
                sb.AppendLine();
                sb.AppendLine("ОКНА ПЕРЕЛЁТА: нет данных. Нажмите «Найти окна».");
                return;
            }

            sb.AppendLine();
            sb.AppendLine("ОКНА ПЕРЕЛЁТА (найдено " + ctl.Windows.Count + "):");
            int sel = ctl.Selected;
            if (sel >= 0 && sel < ctl.Windows.Count)
            {
                TransferSolution w = ctl.Windows[sel];
                sb.AppendLine("ВЫБРАНО ОКНО №" + (sel + 1) + " из " + ctl.Windows.Count + ":");
                sb.AppendLine("  Отлёт:  " + clock.FormatUtc(w.T0) + " UTC  (T+ " + (w.T0 / DaySeconds).ToString("F2", CultureInfo.InvariantCulture) + " сут от эпохи)");
                sb.AppendLine("  Прилёт: " + clock.FormatUtc(w.T1) + " UTC  (полёт " + (w.Tof / DaySeconds).ToString("F3", CultureInfo.InvariantCulture) + " сут)");
                sb.AppendLine("  ΔV идеальное: отлёт " + w.DepDv.ToString("F1", CultureInfo.InvariantCulture)
                    + " + прибытие " + w.ArrDv.ToString("F1", CultureInfo.InvariantCulture)
                    + " = " + w.Total.ToString("F1", CultureInfo.InvariantCulture) + " м/с");
                sb.AppendLine("  v∞ отлёта " + (w.VInfDep.Magnitude / 1000d).ToString("F3", CultureInfo.InvariantCulture)
                    + " км/с (C3 = " + (w.C3 / 1e6).ToString("F3", CultureInfo.InvariantCulture) + " км²/с²) · v∞ прибытия "
                    + (w.VInfArr.Magnitude / 1000d).ToString("F3", CultureInfo.InvariantCulture) + " км/с");
                sb.AppendLine("  мин. радиус дуги " + (w.ArcMinRadius / AuMeters).ToString("F5", CultureInfo.InvariantCulture) + " а.е.");
            }

            int listed = Math.Min(ctl.Windows.Count, 8);
            sb.AppendLine("Список (первые " + listed + "):");
            for (int i = 0; i < listed; i++)
            {
                TransferSolution w = ctl.Windows[i];
                sb.AppendLine("  " + (i + 1).ToString().PadLeft(2) + ") " + clock.FormatUtc(w.T0) + " → " + clock.FormatUtc(w.T1)
                    + " · " + (w.Tof / DaySeconds).ToString("F1", CultureInfo.InvariantCulture) + " сут · ΔV "
                    + w.Total.ToString("F1", CultureInfo.InvariantCulture) + " м/с");
            }
        }

        private void AppendRouteSolutions(StringBuilder sb)
        {
            if (ctl.Routes.Count == 0)
            {
                sb.AppendLine();
                sb.AppendLine("МАРШРУТЫ С ГРАВ. МАНЁВРАМИ: нет данных. Нажмите «Найти маршруты».");
                return;
            }

            sb.AppendLine();
            sb.AppendLine("МАРШРУТЫ С ГРАВИТАЦИОННЫМИ МАНЁВРАМИ (найдено " + ctl.Routes.Count + "):");
            int sel = ctl.Selected;
            if (sel >= 0 && sel < ctl.Routes.Count)
            {
                RouteSolution r = ctl.Routes[sel];
                sb.AppendLine("ВЫБРАН МАРШРУТ №" + (sel + 1) + " из " + ctl.Routes.Count + ": " + SequenceText(r.Bodies));
                sb.AppendLine("  Отлёт:  " + clock.FormatUtc(r.Times[0]) + " UTC  (T+ " + (r.Times[0] / DaySeconds).ToString("F2", CultureInfo.InvariantCulture) + " сут от эпохи)");
                sb.AppendLine("  Прилёт: " + clock.FormatUtc(r.Times[r.Times.Length - 1]) + " UTC  (полёт "
                    + (r.FlightS / DaySeconds).ToString("F3", CultureInfo.InvariantCulture) + " сут)");
                sb.AppendLine("  ΔV: отлёт " + r.DepDv.ToString("F1", CultureInfo.InvariantCulture)
                    + " + пролёты " + r.FlybyDv.ToString("F1", CultureInfo.InvariantCulture)
                    + " + недобор " + r.DeficitDv.ToString("F1", CultureInfo.InvariantCulture)
                    + " + прибытие " + r.ArrDv.ToString("F1", CultureInfo.InvariantCulture)
                    + " = " + r.Total.ToString("F1", CultureInfo.InvariantCulture) + " м/с"
                    + " · допустим: " + (r.Feasible ? "да" : "НЕТ (недобор поворота)"));
                for (int k = 0; k + 1 < r.Times.Length; k++)
                {
                    double dt = r.Times[k + 1] - r.Times[k];
                    sb.AppendLine("  Участок " + (k + 1) + ": " + BodyName(r.Bodies[k]) + " → " + BodyName(r.Bodies[k + 1])
                        + " · " + (dt / DaySeconds).ToString("F2", CultureInfo.InvariantCulture) + " сут");
                }

                for (int k = 0; k < r.Flybys.Length; k++)
                {
                    RouteFlyby fl = r.Flybys[k];
                    double rpKm = fl.Flyby.PeriapsisRadius / 1000d;
                    double altKm = fl.Altitude / 1000d;
                    double rad2deg = 180d / Math.PI;
                    sb.AppendLine("  Пролёт " + (k + 1) + " · " + BodyName(fl.Body) + " · " + clock.FormatUtc(fl.Time) + " UTC:");
                    sb.AppendLine("    перицентр r = " + rpKm.ToString("N2", CultureInfo.InvariantCulture) + " км · высота "
                        + (altKm >= 0d ? altKm.ToString("N2", CultureInfo.InvariantCulture) : "(" + altKm.ToString("F1", CultureInfo.InvariantCulture) + ")")
                        + " км над телом (R = " + (fl.BodyRadius / 1000d).ToString("N1", CultureInfo.InvariantCulture) + " км)");
                    sb.AppendLine("    поворот: нужно " + (fl.Flyby.TurnNeeded * rad2deg).ToString("F3", CultureInfo.InvariantCulture)
                        + "° · макс " + (fl.Flyby.TurnMax * rad2deg).ToString("F3", CultureInfo.InvariantCulture)
                        + "° · мин " + (fl.Flyby.TurnMin * rad2deg).ToString("F3", CultureInfo.InvariantCulture) + "°");
                    sb.AppendLine("    v∞ вход " + (fl.VInfIn.Magnitude / 1000d).ToString("F3", CultureInfo.InvariantCulture)
                        + " → выход " + (fl.VInfOut.Magnitude / 1000d).ToString("F3", CultureInfo.InvariantCulture)
                        + " км/с (изменение " + (fl.Flyby.VelocityChange / 1000d).ToString("F3", CultureInfo.InvariantCulture) + " км/с)");
                    sb.AppendLine("    импульс в перицентре " + fl.Flyby.PoweredDv.ToString("F1", CultureInfo.InvariantCulture)
                        + " м/с · недобор " + fl.Flyby.DeficitDv.ToString("F1", CultureInfo.InvariantCulture)
                        + " м/с · " + (fl.Trailing ? "позади тела (разгон)" : "впереди тела (торможение)"));
                }
            }

            int listed = Math.Min(ctl.Routes.Count, 12);
            sb.AppendLine("Список (первые " + listed + "):");
            for (int i = 0; i < listed; i++)
            {
                RouteSolution r = ctl.Routes[i];
                sb.AppendLine("  " + (i + 1).ToString().PadLeft(2) + ") " + SequenceText(r.Bodies) + " · "
                    + clock.FormatUtc(r.Times[0]) + " → " + clock.FormatUtc(r.Times[r.Times.Length - 1]) + " · "
                    + (r.FlightS / DaySeconds).ToString("F1", CultureInfo.InvariantCulture) + " сут · ΔV "
                    + r.Total.ToString("F1", CultureInfo.InvariantCulture) + " м/с" + (r.Feasible ? "" : " · недобор"));
            }
        }

        private void AppendDraft(StringBuilder sb, PlanDraft d, bool flyby)
        {
            sb.AppendLine();
            sb.AppendLine("ЧЕРНОВИК ПЛАНА (n-body уточнение через GamePlannerPropagator / SpacecraftPhysics игры):");
            sb.AppendLine("  Валиден: " + (d.Valid ? "да" : "нет") + " · уточнён n-body: " + (d.Refined ? "да" : "нет")
                + " · ориентировочный (Preliminary): " + (d.Preliminary ? "да" : "нет"));
            sb.AppendLine("  ΔV: идеал " + d.IdealDv.ToString("F1", CultureInfo.InvariantCulture)
                + " · патч-коники " + d.PatchedDv.ToString("F1", CultureInfo.InvariantCulture)
                + " · n-body " + d.RefinedDv.ToString("F1", CultureInfo.InvariantCulture)
                + " · сумма импульсов " + d.TotalDv.ToString("F1", CultureInfo.InvariantCulture) + " м/с");
            sb.AppendLine("  Промах: до коррекции " + FormatDistance(d.MissBeforeM) + " · после " + FormatDistance(d.MissAfterM));
            sb.AppendLine("  Отлёт плана: " + clock.FormatUtc(d.DepartTime) + " UTC · прилёт: " + clock.FormatUtc(d.ArriveTime)
                + " UTC · полёт " + ((d.ArriveTime - d.DepartTime) / DaySeconds).ToString("F3", CultureInfo.InvariantCulture) + " сут");
            if (!string.IsNullOrEmpty(d.Note)) sb.AppendLine("  Примечание: " + d.Note);

            // Per-flyby periapsis radii from the route model nodes (in order).
            var flybyAltitudes = new List<double>();
            if (routeModel != null && routeModel.Valid)
            {
                for (int i = 0; i < routeModel.Nodes.Count; i++)
                {
                    NavRouteNode n = routeModel.Nodes[i];
                    if (n.Role == NavRouteNodeRole.Flyby && double.IsFinite(n.FlybyPeriapsisM)) flybyAltitudes.Add(n.FlybyPeriapsisM);
                }
            }

            sb.AppendLine("  ИМПУЛЬСЫ (" + d.Impulses.Count + "):");
            int flybyOrdinal = 0;
            for (int idx = 0; idx < d.Impulses.Count; idx++)
            {
                PlannedImpulse imp = d.Impulses[idx];
                string role = RoleRu(imp.Role);
                string label = string.IsNullOrEmpty(imp.Label) ? role : imp.Label;
                double before = 0d, after = 0d;
                try
                {
                    if (world.TryBodyState(imp.FrameBody, imp.Time, out _, out Vector3d bv))
                    {
                        before = (imp.WorldVel - bv).Magnitude / 1000d;
                        after = (imp.WorldVel + imp.DvWorld - bv).Magnitude / 1000d;
                    }
                    else
                    {
                        before = imp.WorldVel.Magnitude / 1000d;
                        after = (imp.WorldVel + imp.DvWorld).Magnitude / 1000d;
                    }
                }
                catch
                {
                    before = imp.RelVel.Magnitude / 1000d;
                    after = (imp.RelVel + imp.DvWorld).Magnitude / 1000d;
                }

                sb.AppendLine();
                sb.AppendLine("  " + (idx + 1) + ". " + label + " [" + role + "] · " + clock.FormatUtc(imp.Time) + " UTC");
                sb.AppendLine("     T+ от эпохи " + (imp.Time / DaySeconds).ToString("F3", CultureInfo.InvariantCulture)
                    + " сут · от отлёта " + ((imp.Time - d.DepartTime) / DaySeconds).ToString("F3", CultureInfo.InvariantCulture) + " сут");
                sb.AppendLine("     ΔV = " + imp.DvWorld.Magnitude.ToString("F2", CultureInfo.InvariantCulture) + " м/с ("
                    + imp.DvWorld.X.ToString("F2", CultureInfo.InvariantCulture) + ", "
                    + imp.DvWorld.Y.ToString("F2", CultureInfo.InvariantCulture) + ", "
                    + imp.DvWorld.Z.ToString("F4", CultureInfo.InvariantCulture) + ") м/с в эклиптике J2000");
                sb.AppendLine("     тело СК: " + BodyName(imp.FrameBody) + " · скорость отн. тела: "
                    + before.ToString("F4", CultureInfo.InvariantCulture) + " → " + after.ToString("F4", CultureInfo.InvariantCulture) + " км/с");
                sb.AppendLine("     позиция (гелиоцентрически, эклиптика J2000): x = "
                    + (imp.WorldPos.X / AuMeters).ToString("F6", CultureInfo.InvariantCulture) + " · y = "
                    + (imp.WorldPos.Y / AuMeters).ToString("F6", CultureInfo.InvariantCulture) + " · z = "
                    + (imp.WorldPos.Z / AuMeters).ToString("F6", CultureInfo.InvariantCulture) + " а.е.");
                if (imp.Role == ImpulseRole.FlybyBurn)
                {
                    double altM = double.NaN;
                    if (routeModel != null && routeModel.Valid)
                    {
                        for (int k = 0; k < routeModel.Nodes.Count; k++)
                        {
                            NavRouteNode n = routeModel.Nodes[k];
                            if (n.Role == NavRouteNodeRole.Flyby && Math.Abs(n.Time - imp.Time) <= Math.Max(1d, 0.001d * Math.Abs(imp.Time)))
                            {
                                altM = n.FlybyPeriapsisM;
                                break;
                            }
                        }
                    }

                    if (!double.IsFinite(altM) && flybyOrdinal < flybyAltitudes.Count) altM = flybyAltitudes[flybyOrdinal];
                    if (double.IsFinite(altM))
                    {
                        double radius = 0d;
                        if (imp.FrameBody >= 0 && imp.FrameBody < system.AllBodies.Count) radius = system.AllBodies[imp.FrameBody].Radius;
                        sb.AppendLine("     пролёт у " + BodyName(imp.FrameBody) + ": перицентр "
                            + ((altM + radius) / 1000d).ToString("N2", CultureInfo.InvariantCulture) + " км · высота "
                            + (altM / 1000d).ToString("N2", CultureInfo.InvariantCulture) + " км над телом");
                    }

                    flybyOrdinal++;
                }
            }
        }

        private static string FormatDistance(double m)
        {
            if (!double.IsFinite(m)) return "—";
            if (Math.Abs(m) < 1e3d) return m.ToString("F2", CultureInfo.InvariantCulture) + " м";
            return (m / 1e3d).ToString("N2", CultureInfo.InvariantCulture) + " км";
        }

        private static string RoleRu(ImpulseRole role)
        {
            switch (role)
            {
                case ImpulseRole.PrepOrbit: return "ПОДГОТОВКА ОРБИТЫ";
                case ImpulseRole.Departure: return "ОТЛЁТ";
                case ImpulseRole.Correction: return "КОРРЕКЦИЯ";
                case ImpulseRole.FlybyBurn: return "ПРОЛЁТ (импульс в перицентре)";
                case ImpulseRole.Capture: return "ЗАХВАТ";
                default: return role.ToString();
            }
        }

        // ------------------------------------------------------------------ overlay builder

        private PlannerRouteOverlay BuildOverlay(NavRouteModel route, PlanDraft draft)
        {
            var ov = new PlannerRouteOverlay();
            if (route == null || !route.Valid)
            {
                ov.Valid = false;
                ov.Warning = route != null ? route.Note : "Трасса не построена.";
                return ov;
            }

            ov.Valid = true;
            ov.DepartTime = route.DepartTime;
            ov.ArriveTime = route.ArriveTime;
            var seq = new List<string>();
            seq.Add(BodyName(route.FromBody));
            for (int i = 0; i < route.ViaBodies.Count; i++) seq.Add(BodyName(route.ViaBodies[i]));
            seq.Add(BodyName(route.ToBody));
            ov.Title = "План: " + string.Join(" → ", seq);
            ov.Subtitle = "Отлёт " + clock.FormatUtc(route.DepartTime) + " → прилёт " + clock.FormatUtc(route.ArriveTime)
                + " · " + (route.FlightSeconds / DaySeconds).ToString("F1", CultureInfo.InvariantCulture) + " сут · ΔV "
                + draft.TotalDv.ToString("F1", CultureInfo.InvariantCulture) + " м/с · "
                + (draft.Refined ? "n-body уточнён" : "патч-коники (ориентировочно)");
            ov.Warning = route.Warning ?? "";

            // Path samples are relative to the common parent body; convert to heliocentric world/ecliptic AU.
            int parent = route.ParentBody;
            for (int i = 0; i < route.Path.Count; i++)
            {
                NavRouteSample s = route.Path[i];
                Vector3d worldPos;
                if (parent >= 0 && world.TryBodyState(parent, s.Time, out Vector3d pp, out _))
                {
                    worldPos = pp + s.RelPos;
                }
                else
                {
                    worldPos = s.RelPos;
                }

                ov.Times.Add(s.Time);
                ov.XAu.Add(worldPos.X / AuMeters);
                ov.YAu.Add(worldPos.Y / AuMeters);
            }

            for (int i = 0; i < route.Nodes.Count; i++)
            {
                NavRouteNode n = route.Nodes[i];
                Vector3d worldPos;
                if (parent >= 0 && world.TryBodyState(parent, n.Time, out Vector3d pp, out _))
                {
                    worldPos = pp + n.RelPos;
                }
                else
                {
                    worldPos = n.RelPos;
                }

                PlannerRouteNode node = new PlannerRouteNode
                {
                    Number = n.Number,
                    RoleLabel = NavRoleRu(n.Role),
                    Label = n.Label,
                    Time = n.Time,
                    XAu = worldPos.X / AuMeters,
                    YAu = worldPos.Y / AuMeters,
                    DvMps = n.DvMps,
                    SpeedBeforeMps = n.SpeedBeforeMps,
                    SpeedAfterMps = n.SpeedAfterMps,
                    FrameName = n.FrameName,
                    FlybyAltitudeM = n.FlybyPeriapsisM,
                    IsFlyby = n.Role == NavRouteNodeRole.Flyby,
                    IsDeparture = n.Role == NavRouteNodeRole.Departure,
                    IsCapture = n.Role == NavRouteNodeRole.Capture,
                    IsArrival = n.Role == NavRouteNodeRole.Arrival,
                };
                string bodyPart = string.IsNullOrEmpty(n.FrameName) ? "" : " · " + n.FrameName;
                node.MapLabel = n.Number + " " + node.RoleLabel + (n.Role == NavRouteNodeRole.Flyby || n.Role == NavRouteNodeRole.Capture ? bodyPart : "");
                var lines = new List<string>();
                lines.Add(n.Number + " " + node.RoleLabel + bodyPart + (string.IsNullOrEmpty(n.Label) ? "" : " (" + n.Label + ")"));
                lines.Add(clock.FormatUtc(n.Time) + " UTC · T+ "
                    + ((n.Time - route.DepartTime) / DaySeconds).ToString("F2", CultureInfo.InvariantCulture) + " сут от отлёта");
                lines.Add("ΔV " + n.DvMps.ToString("F1", CultureInfo.InvariantCulture) + " м/с · скорость отн. тела "
                    + (n.SpeedBeforeMps / 1000d).ToString("F3", CultureInfo.InvariantCulture) + " → "
                    + (n.SpeedAfterMps / 1000d).ToString("F3", CultureInfo.InvariantCulture) + " км/с");
                if (n.Role == NavRouteNodeRole.Flyby && double.IsFinite(n.FlybyPeriapsisM))
                {
                    lines.Add("перицентр: высота " + (n.FlybyPeriapsisM / 1000d).ToString("N2", CultureInfo.InvariantCulture) + " км над телом");
                }

                lines.Add("расстояние от родителя " + (n.DistanceM / AuMeters).ToString("F4", CultureInfo.InvariantCulture) + " а.е. · клик — время к точке");
                node.TooltipLines = lines.ToArray();
                ov.Nodes.Add(node);
            }

            return ov;
        }

        private static string NavRoleRu(NavRouteNodeRole role)
        {
            switch (role)
            {
                case NavRouteNodeRole.Departure: return "ОТЛЁТ";
                case NavRouteNodeRole.Correction: return "КОРРЕКЦИЯ";
                case NavRouteNodeRole.Flyby: return "ПРОЛЁТ";
                case NavRouteNodeRole.Capture: return "ЗАХВАТ";
                case NavRouteNodeRole.Arrival: return "ПРИБЫТИЕ";
                default: return role.ToString();
            }
        }

        public void OnMapNodeClicked(int nodeIndex)
        {
            if (overlay == null || !overlay.Valid || nodeIndex < 0 || nodeIndex >= overlay.Nodes.Count) return;
            PlannerRouteNode node = overlay.Nodes[nodeIndex];
            host.PlannerJumpTo(node.Time, "точка плана: " + node.RoleLabel);
            host.PlannerLog("Планировщик: точка " + node.Number + " " + node.RoleLabel
                + (string.IsNullOrEmpty(node.Label) ? "" : " (" + node.Label + ")")
                + " · " + clock.FormatUtc(node.Time) + " UTC · ΔV " + node.DvMps.ToString("F1", CultureInfo.InvariantCulture) + " м/с.");
        }

        // ------------------------------------------------------------------ smoke / automation hooks

        public bool SmokeBusy => ctl != null && (ctl.Busy || ctl.Searching);
        public bool SmokeHasResults => ctl != null && ctl.WindowCount > 0;
        public bool SmokeHasDraft => ctl != null && ctl.Draft != null && ctl.Draft.Valid && !ctl.Busy && !ctl.Searching;
        public string SmokeStatus => ctl != null ? (ctl.Status ?? "") : "";
        public string SmokeText => detailsBox != null ? detailsBox.Text : "";
        private bool smokeSkipBuild;
        public bool SmokeSkipBuild => smokeSkipBuild;

        /// <summary>Applies a semicolon-separated key=value smoke specification to the stand controls.</summary>
        public void ApplySmokeSpec(string spec)
        {
            if (string.IsNullOrWhiteSpace(spec) || !ready) return;
            var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string[] parts = spec.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string part in parts)
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                kv[part.Substring(0, eq).Trim()] = part.Substring(eq + 1).Trim();
            }

            suppressEvents = true;
            smokeSkipBuild = false;
            try
            {
                if (kv.TryGetValue("build", out string buildText))
                {
                    smokeSkipBuild = buildText == "0" || buildText.Equals("false", StringComparison.OrdinalIgnoreCase);
                }

                if (kv.TryGetValue("mode", out string mode))
                {
                    string m = mode.ToLowerInvariant();
                    if (m.StartsWith("auto") || m.StartsWith("авто") || m == "2") modeCombo.SelectedIndex = 2;
                    else if (m.StartsWith("fly") || m.StartsWith("grav") || m.StartsWith("via") || m == "1") modeCombo.SelectedIndex = 1;
                    else modeCombo.SelectedIndex = 0;
                }

                if (kv.TryGetValue("from", out string fromName))
                {
                    SelectComboByName(fromCombo, startItems, fromName);
                }

                // rebuild target/via lists for the chosen start before setting them
                suppressEvents = false;
                RefreshTargetAndVia();
                suppressEvents = true;
                if (kv.TryGetValue("to", out string toName)) SelectComboByName(toCombo, targetItems, toName);
                suppressEvents = false;
                RefreshTargetAndVia();
                suppressEvents = true;
                viaList.Items.Clear();
                if (kv.TryGetValue("via", out string viaText))
                {
                    string[] viaNames = viaText.Split(new[] { '|', ',', '+' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (string raw in viaNames)
                    {
                        BodyItem found = FindIn(viaItems, raw.Trim());
                        if (found != null && viaList.Items.Count < 4)
                        {
                            viaList.Items.Add(new BodyItem { Index = found.Index, Name = found.Name });
                        }
                    }
                }

                if (kv.TryGetValue("time", out string timeText)) txtDepartUtc.Text = timeText;
                if (kv.TryGetValue("alt", out string altText)) txtOrbitAlt.Text = altText;
                if (kv.TryGetValue("arr", out string arrText)) txtArrivalAlt.Text = arrText;
                if (kv.TryGetValue("peri", out string periText)) txtParkPeri.Text = periText;
                if (kv.TryGetValue("apo", out string apoText)) txtParkApo.Text = apoText;
                if (kv.TryGetValue("stay", out string stayText)) chkStay.Checked = stayText != "0" && !stayText.Equals("false", StringComparison.OrdinalIgnoreCase);
                if (kv.TryGetValue("current", out string curText)) chkUseCurrent.Checked = curText != "0" && !curText.Equals("false", StringComparison.OrdinalIgnoreCase);
                if (kv.TryGetValue("order", out string orderText)) chkOrder.Checked = orderText != "0" && !orderText.Equals("false", StringComparison.OrdinalIgnoreCase);
                if (kv.TryGetValue("limit", out string limitText)) chkLimitTime.Checked = limitText == "1" || limitText.Equals("true", StringComparison.OrdinalIgnoreCase);
                if (kv.TryGetValue("days", out string daysText)) txtDays.Text = daysText;
                if (kv.TryGetValue("minfly", out string minFlyText))
                {
                    chkMinFlyby.Checked = minFlyText == "1"
                        || minFlyText.Equals("true", StringComparison.OrdinalIgnoreCase)
                        || minFlyText.Equals("on", StringComparison.OrdinalIgnoreCase);
                }
                if (kv.TryGetValue("minflyalt", out string minFlyAltText))
                {
                    string[] entries = minFlyAltText.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (string entry in entries)
                    {
                        int sep = entry.IndexOfAny(new[] { ':', '=' });
                        if (sep <= 0) continue;
                        string name = entry.Substring(0, sep).Trim();
                        string valueText = entry.Substring(sep + 1).Trim();
                        int slot = -1;
                        for (int k = 0; k < MinFlybyPlanetNamesEn.Length; k++)
                        {
                            if (string.Equals(name, MinFlybyPlanetNamesEn[k], StringComparison.OrdinalIgnoreCase)
                                || string.Equals(name, MinFlybyPlanetNamesRu[k], StringComparison.OrdinalIgnoreCase))
                            {
                                slot = k;
                                break;
                            }
                        }

                        if (slot >= 0 && ParseDouble(valueText, out double km) && km >= 0d)
                        {
                            minFlybyAltitudeKm[MinFlybyPlanetNamesEn[slot]] = km;
                        }
                    }
                }
            }
            finally
            {
                suppressEvents = false;
            }

            RefreshPlanetMinFlybyTable();
            minFlybyEnabled = chkMinFlyby.Checked;
            UpdateModeUi();
            OnInputChanged("Параметры теста заданы.");
        }

        public void SmokeSearch() { OnSearchClicked(); }
        public void SmokeBuild() { OnBuildClicked(); }
    }
}
