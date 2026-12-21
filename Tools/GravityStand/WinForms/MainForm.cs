using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Galilego.Core;
using Galilego.Stand;
using Galilego.Universe;

namespace GravityStand.Win
{
    internal sealed class MainForm : Form
    {
        private const double AuMeters = 1.495978707e11;
        private const double DaySeconds = 86400d;
        // Extended model (100 main + 378 DE441 perturbers, J2/J4/J6, 16 workers):
        // measured ~16 s per span year on a 0.2-year probe; leave headroom for a long run.
        private const double EstimatedBakeSecondsPerYear = 18d;
        private static readonly double[] SpeedsDaysPerSec = { 0.1d, 0.5d, 1d, 5d, 30d, 100d, 500d };
        private static readonly string[] SpeedLabels = { "0.1 д/с", "0.5 д/с", "1 д/с", "5 д/с", "30 д/с", "100 д/с", "500 д/с" };

        private readonly string smokeImagePath;
        private readonly string smokeEnd;
        private readonly string smokeJump;
        private readonly string smokeBody;
        private readonly string smokeFit;
        private readonly string smokeTab;
        private readonly string smokeCompare;
        private readonly string smokeEvent;
        private readonly string smokePlan;
        private readonly string smokeEphemeris;
        private readonly TaskCompletionSource<bool> productReady = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        private TabControl mainTabs;

        // Controls
        private Label epochLabel;
        private TextBox endDateBox;
        private ComboBox ephemerisCombo;
        private Button ephemerisRefreshButton;
        private Button ephemerisDeleteButton;
        private ToolTip ephemerisTip;
        private bool ephemerisListUpdating;
        private List<EphemerisEntry> ephemerisEntries = new List<EphemerisEntry>();
        private Button generateButton;
        private Button compressButton;
        private Button cancelButton;
        private ProgressBar progressBar;
        private Label progressLabel;
        private Label currentDateLabel;
        private Label currentSubLabel;
        private TrackBar timeTrack;
        private Button playButton;
        private ComboBox speedCombo;
        private TextBox jumpDateBox;
        private FlowLayoutPanel quickRow;
        private MapPanel map;
        private FlowLayoutPanel mapTools;
        private Button voyagerToggleButton;
        private Button plannerToggleButton;
        private bool plannerOverlayEnabled = true;
        private PlannerTab plannerTab;
        private TabPage voyagerTab;
        private ListView voyagerEventList;
        private ComboBox voyagerFilterCombo;
        private TextBox voyagerEventDetails;
        private TextBox voyagerStateBox;
        private Voyager2Mission voyager;
        private bool voyagerOverlayEnabled = true;
        private int selectedVoyagerEvent = -1;
        private int voyagerFilterMode;
        private bool voyagerListSelecting;
        private TabPage parkingTab;
        private ParkingOrbitPlot parkingPlot;
        private TrackBar parkingTimeTrack;
        private TextBox parkingStateBox;
        private Button parkingPlayButton;
        private bool parkingPlaying;
        private bool parkingSliderUpdating;
        private double lastParkingTick;
        private ListView bodiesList;
        private ListViewItem[] bodyItems;
        private ListViewTableSorter bodiesSorter;
        private TextBox detailsBox;
        private ComboBox comparisonCombo;
        private ComparisonPlot comparisonPlot;
        private Label comparisonSummary;
        private SplitContainer comparisonSplit;
        private ListView comparisonList;
        private ListViewTableSorter comparisonSorter;
        private bool comparisonListBary = true;
        private TextBox comparisonStateBox;
        private Button comparisonCopyButton;
        private Button comparisonCsvButton;
        private Button comparisonJumpButton;
        private bool comparisonSplitInit;
        private GravityStandNasaReference nasaReference;
        private GravityStandNasaComparison comparison;
        private int comparisonObjectIndex = 0; // 0 = barycentres, else dataset body index + 1
        private int comparisonNearestEpoch = -1;
        private bool comparisonBuilding;
        private TextBox logBox;
        private ToolStripStatusLabel statusMain;
        private ToolStripStatusLabel statusRight;
        private System.Windows.Forms.Timer uiTimer;

        // Data
        private SolarSystemDataset dataset;
        private GravityStandClock clock;
        private GravityStandEphemerisService.LoadedEphemeris loaded;
        private GravityStandBakeInfo loadedInfo;
        private GravityStandVerificationSummary verification;
        private StarSystem system;
        private int selectedIndex;
        private double spanSeconds;
        private double currentSeconds;
        private bool playing;
        private double speedDaysPerSec = 1d;
        private bool sliderUpdating;
        private bool listSelecting;
        private Stopwatch playClock = new Stopwatch();
        private double lastListUpdate = -10d;
        private double lastPlayTick = 0d;

        // Background job: the worker publishes progress lock-free (Volatile/Interlocked),
        // the UI timer only reads. The UI thread must never block on a lock shared with
        // a background thread: when that thread is starved by other work (the pool is
        // BelowNormal), the message pump freezes and Windows marks the window
        // "(Не отвечает)".
        private readonly ConcurrentQueue<string> pendingLogs = new ConcurrentQueue<string>();
        private Thread workerThread;
        private bool jobRunning;            // UI thread only
        private volatile bool cancelRequested;
        private volatile bool workerDone;
        private long workerProgressBits;    // double bits, Interlocked/Volatile
        private string workerMessage = "";  // Volatile.Read/Write
        private volatile WorkerOutcome workerOutcome;
        private bool workerWasLoadOnly;     // UI thread only, set before start
        private double jobStart;
        private double lastProgressValue = -1d;   // UI thread only
        private double lastProgressChangeTime;    // UI thread only, seconds since jobStart

        private sealed class WorkerOutcome
        {
            public string Error;
            public GravityStandBakeInfo Info;
            public GravityStandEphemerisService.LoadedEphemeris Loaded;
            public GravityStandVerificationSummary Verify;
        }

        private void SetWorkerProgress(double progress, string message)
        {
            Interlocked.Exchange(ref workerProgressBits, BitConverter.DoubleToInt64Bits(progress));
            Volatile.Write(ref workerMessage, message ?? "");
        }

        private double GetWorkerProgress()
        {
            return BitConverter.Int64BitsToDouble(Interlocked.Read(ref workerProgressBits));
        }

        private string GetWorkerMessage()
        {
            return Volatile.Read(ref workerMessage) ?? "";
        }

        private readonly List<string> logLines = new List<string>(1024);

        private sealed class EphemerisEntry
        {
            public string Directory;
            public string Display;
            public string EndLabel;
            public double EndSeconds;
            public bool Prebaked;
        }

        public MainForm(string smokeImagePath = null, string smokeEnd = null, string smokeJump = null, string smokeBody = null, string smokeFit = null,
            string smokeTab = null, string smokeCompare = null, string smokeEvent = null, string smokePlan = null, string smokeEphemeris = null)
        {
            this.smokeImagePath = smokeImagePath;
            this.smokeEnd = smokeEnd;
            this.smokeJump = smokeJump;
            this.smokeBody = smokeBody;
            this.smokeFit = smokeFit;
            this.smokeTab = smokeTab;
            this.smokeCompare = smokeCompare;
            this.smokeEvent = smokeEvent;
            this.smokePlan = smokePlan;
            this.smokeEphemeris = smokeEphemeris;
            Text = "Gravity Stand — Солнечная система · 100 тел · эпоха 01.01.1970 00:00 UTC";
            Width = 1480;
            Height = 900;
            MinimumSize = new Size(1100, 700);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Segoe UI", 9f);

            BuildUi();
            LoadDataset();
            if (dataset != null && smokeEnd == null && string.IsNullOrEmpty(smokeEphemeris)) StartDefaultLoad();
            uiTimer = new System.Windows.Forms.Timer { Interval = 33 };
            uiTimer.Tick += (s, e) => UiTimerTick();
            uiTimer.Start();

            FormClosing += (s, e) =>
            {
                cancelRequested = true;
                if (uiTimer != null) uiTimer.Stop();
                DisposeSystem();
            };
        }

        public Task ProductReadyTask => productReady.Task;

        // ------------------------------------------------------------ UI construction

        private void BuildUi()
        {
            var top = new Panel { Dock = DockStyle.Top, Height = 154, Padding = new Padding(6, 4, 6, 2), BackColor = SystemColors.Control };
            var topLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
            topLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            topLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 62f));
            topLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54f));
            topLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            top.Controls.Add(topLayout);

            // Row 0: line 1 = epoch + end date + generate + presets; line 2 = ready ephemerides + progress
            var genHost = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0) };
            genHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            genHost.RowStyles.Add(new RowStyle(SizeType.Absolute, 30f));
            genHost.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            topLayout.Controls.Add(genHost, 0, 0);

            var genRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = false, WrapContents = false, Margin = new Padding(0) };
            genHost.Controls.Add(genRow, 0, 0);
            genRow.Controls.Add(new Label { Text = "Эпоха: 01.01.1970 00:00 UTC", AutoSize = true, Margin = new Padding(3, 7, 12, 3) });
            epochLabel = new Label { Text = "Epoch TDB JD …", AutoSize = true, Margin = new Padding(3, 7, 14, 3), ForeColor = SystemColors.GrayText };
            genRow.Controls.Add(epochLabel);
            genRow.Controls.Add(new Label { Text = "Конец (UTC):", AutoSize = true, Margin = new Padding(3, 7, 3, 3) });
            endDateBox = new TextBox { Text = DataPaths.DefaultEndLabel, Width = 150, Margin = new Padding(3, 3, 6, 3) };
            genRow.Controls.Add(endDateBox);
            generateButton = new Button { Text = "Сгенерировать эфемериды", AutoSize = true, Margin = new Padding(3, 1, 6, 1) };
            generateButton.Click += (s, e) => OnGenerateClicked();
            genRow.Controls.Add(generateButton);
            compressButton = new Button { Text = "Сжать эфемериды…", AutoSize = true, Margin = new Padding(0, 1, 6, 1) };
            compressButton.Click += (s, e) => OnCompressClicked();
            ephemerisTip = new ToolTip();
            ephemerisTip.SetToolTip(compressButton, "Отдельное окно: выбрать готовый несжатый продукт (BE2) и сжать его в BG3 с выбранной силой");
            genRow.Controls.Add(compressButton);
            cancelButton = new Button { Text = "Отменить", AutoSize = true, Enabled = false, Margin = new Padding(0, 1, 6, 1) };
            cancelButton.Click += (s, e) => OnCancelClicked();
            genRow.Controls.Add(cancelButton);
            genRow.Controls.Add(new Label { Text = "1990:", AutoSize = true, Margin = new Padding(4, 7, 0, 3), ForeColor = SystemColors.GrayText });
            AddPresetButton(genRow, "1990", "01.01.1990 00:00:00");
            AddPresetButton(genRow, "2000", "01.01.2000 00:00:00");
            AddPresetButton(genRow, "2026", "01.01.2026 00:00:00");

            var readyRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = false, WrapContents = false, Margin = new Padding(0) };
            genHost.Controls.Add(readyRow, 0, 1);
            readyRow.Controls.Add(new Label { Text = "Готовые эфемериды:", AutoSize = true, Margin = new Padding(3, 6, 3, 3) });
            ephemerisCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, Width = 320, Margin = new Padding(0, 2, 2, 2), MaxDropDownItems = 16
            };
            ephemerisCombo.SelectedIndexChanged += (s, e) =>
            {
                if (ephemerisListUpdating) return;
                OnEphemerisSelected();
            };
            readyRow.Controls.Add(ephemerisCombo);
            ephemerisRefreshButton = new Button { Text = "↻", Width = 28, Height = 24, Margin = new Padding(0, 2, 4, 1) };
            ephemerisRefreshButton.Click += (s, e) => OnRefreshEphemerisListClicked();
            ephemerisTip.SetToolTip(ephemerisRefreshButton, "Обновить список готовых эфемерид (предвычисленная + кэш)");
            readyRow.Controls.Add(ephemerisRefreshButton);
            ephemerisDeleteButton = new Button { Text = "Удалить", AutoSize = true, Height = 24, Margin = new Padding(0, 2, 8, 1), Enabled = false };
            ephemerisDeleteButton.Click += (s, e) => OnDeleteEphemerisClicked();
            ephemerisTip.SetToolTip(ephemerisDeleteButton, "Удалить выбранную готовую эфемериду из кэша (с подтверждением)");
            readyRow.Controls.Add(ephemerisDeleteButton);
            progressBar = new ProgressBar { Width = 220, Height = 16, Margin = new Padding(8, 6, 6, 3), Style = ProgressBarStyle.Continuous, Maximum = 1000 };
            readyRow.Controls.Add(progressBar);
            progressLabel = new Label { Text = "ожидание…", AutoSize = true, Margin = new Padding(2, 7, 3, 3), ForeColor = SystemColors.GrayText };
            readyRow.Controls.Add(progressLabel);

            // Row 1: current date + scrubber + playback
            var timeLayout = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = false, Height = 54, ColumnCount = 3, RowCount = 1, Margin = new Padding(0) };
            timeLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300f));
            timeLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            timeLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 440f));
            topLayout.Controls.Add(timeLayout, 0, 1);

            var datePanel = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };
            currentDateLabel = new Label { Text = "01.01.1970 00:00:00", AutoSize = true, Font = new Font("Segoe UI", 14f, FontStyle.Bold), Location = new Point(2, 1) };
            datePanel.Controls.Add(currentDateLabel);
            currentSubLabel = new Label { Text = "UTC · T+ 0д 00:00:00", AutoSize = true, ForeColor = SystemColors.GrayText, Location = new Point(4, 32) };
            datePanel.Controls.Add(currentSubLabel);
            timeLayout.Controls.Add(datePanel, 0, 0);

            timeTrack = new TrackBar { Dock = DockStyle.Fill, Minimum = 0, Maximum = 10000, TickStyle = TickStyle.None, SmallChange = 1, LargeChange = 200, Margin = new Padding(4, 8, 4, 4) };
            timeTrack.ValueChanged += (s, e) =>
            {
                if (sliderUpdating || system == null) return;
                if (playing) { playing = false; UpdatePlayButton(); }
                ApplyTime(timeTrack.Value / 10000d * spanSeconds, true);
            };
            timeLayout.Controls.Add(timeTrack, 1, 0);

            var playPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = false, WrapContents = false, Margin = new Padding(0) };
            playButton = new Button { Text = "▶ Пуск", Width = 78, Height = 28, Margin = new Padding(2, 8, 3, 2) };
            playButton.Click += (s, e) => OnPlayClicked();
            playPanel.Controls.Add(playButton);
            speedCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 78, Margin = new Padding(0, 9, 4, 2) };
            speedCombo.Items.AddRange(SpeedLabels);
            speedCombo.SelectedIndex = 2;
            speedCombo.SelectedIndexChanged += (s, e) =>
            {
                int idx = speedCombo.SelectedIndex;
                if (idx >= 0 && idx < SpeedsDaysPerSec.Length)
                {
                    speedDaysPerSec = SpeedsDaysPerSec[idx];
                    if (system != null) AddLog("Скорость воспроизведения: " + SpeedLabels[idx]);
                }
            };
            playPanel.Controls.Add(speedCombo);
            AddSmallButton(playPanel, "◀ Эпоха", () => { if (system != null) JumpTo(0d, "эпоха"); });
            AddSmallButton(playPanel, "−1 д", () => { if (system != null) JumpTo(currentSeconds - DaySeconds, "шаг −1 день"); });
            AddSmallButton(playPanel, "+1 д", () => { if (system != null) JumpTo(currentSeconds + DaySeconds, "шаг +1 день"); });
            timeLayout.Controls.Add(playPanel, 2, 0);

            // Row 2: date jump + Voyager quick buttons
            quickRow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = false, WrapContents = true, Margin = new Padding(0) };
            quickRow.Controls.Add(new Label { Text = "Перейти к дате (UTC):", AutoSize = true, Margin = new Padding(3, 6, 3, 3) });
            jumpDateBox = new TextBox { Width = 140, Margin = new Padding(3, 3, 4, 3) };
            jumpDateBox.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    OnJumpClicked();
                }
            };
            quickRow.Controls.Add(jumpDateBox);
            var jumpBtn = new Button { Text = "Перейти", AutoSize = true, Margin = new Padding(0, 1, 10, 1) };
            jumpBtn.Click += (s, e) => OnJumpClicked();
            quickRow.Controls.Add(jumpBtn);
            quickRow.Controls.Add(new Label { Text = "Быстро:", AutoSize = true, Margin = new Padding(3, 6, 3, 3), ForeColor = SystemColors.GrayText });
            topLayout.Controls.Add(quickRow, 0, 2);

            // Main area: map left + tabs right
            var main = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(0) };
            main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            main.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 540f));
            main.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            Controls.Add(main);
            Controls.Add(top);

            var mapHost = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0) };
            main.Controls.Add(mapHost, 0, 0);

            mapTools = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 56, WrapContents = true, BackColor = SystemColors.Control, Padding = new Padding(4, 2, 4, 2) };
            mapHost.Controls.Add(mapTools);
            AddToolButton("Вся система", () => map.FitAll());
            AddToolButton("Планеты", () => map.FitPlanets());
            AddToolButton("Внутренняя", () => map.SetView(0d, 0d, 6.5d));
            AddToolButton("−", () => map.ZoomBy(1d / 1.35d));
            AddToolButton("+", () => map.ZoomBy(1.35d));
            AddToolButton("Сброс", () => map.SetView(0d, 0d, 66d));
            AddToolButton("К выбранному", () => map.CenterOnBody(selectedIndex, true));
            voyagerToggleButton = new Button
            {
                Text = "Вояджер-2", AutoSize = true, Margin = new Padding(2, 1, 2, 1), Padding = new Padding(4, 0, 4, 0),
                Enabled = false
            };
            voyagerToggleButton.Click += (s, e) => ToggleVoyagerOverlay();
            mapTools.Controls.Add(voyagerToggleButton);
            AddToolButton("Вся миссия", () =>
            {
                if (map.HasVoyager) map.FitVoyagerMission();
                else AddLog("Трасса «Вояджер-2» не загружена.");
            });
            AddToolButton("К Вояджеру", () =>
            {
                if (map.HasVoyager) map.CenterOnVoyager();
                else AddLog("Трасса «Вояджер-2» не загружена.");
            });
            plannerToggleButton = new Button
            {
                Text = "План маршрута", AutoSize = true, Margin = new Padding(4, 1, 2, 1), Padding = new Padding(4, 0, 4, 0),
                Enabled = false
            };
            plannerToggleButton.Click += (s, e) => TogglePlannerOverlay();
            mapTools.Controls.Add(plannerToggleButton);

            map = new MapPanel { Dock = DockStyle.Fill };
            map.BodyClicked += idx => SelectBody(idx, false);
            map.VoyagerEventClicked += idx => OnVoyagerEventPickedFromMap(idx);
            map.PlannerNodeClicked += idx => { if (plannerTab != null) plannerTab.OnMapNodeClicked(idx); };
            mapHost.Controls.Add(map);
            map.BringToFront();

            var tabs = new TabControl { Dock = DockStyle.Fill };
            mainTabs = tabs;
            main.Controls.Add(tabs, 1, 0);
            plannerTab = new PlannerTab(this, map);

            // Tab: bodies
            var bodiesTab = new TabPage("Тела (100)");
            tabs.TabPages.Add(bodiesTab);
            bodiesList = new ListView
            {
                Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false,
                GridLines = false
            };
            bodiesList.Columns.Add("№", 34);
            bodiesList.Columns.Add("Тело", 112);
            bodiesList.Columns.Add("Тип", 66);
            bodiesList.Columns.Add("R, км", 64);
            bodiesList.Columns.Add("r☉, а.е.", 72);
            bodiesList.Columns.Add("v, км/с", 68);
            bodiesList.ItemSelectionChanged += (s, e) =>
            {
                if (listSelecting) return;
                if (bodiesList.SelectedItems.Count > 0 && bodiesList.SelectedItems[0].Tag is int bodyIndex)
                    SelectBody(bodyIndex, true);
            };
            bodiesSorter = new ListViewTableSorter(bodiesList, new[] { true, false, false, true, true, true });
            bodiesTab.Controls.Add(bodiesList);

            // Tab: game maneuver planner (the same engine files as the tablet planner)
            tabs.TabPages.Add(plannerTab.Page);

            // Tab: details
            var dataTab = new TabPage("Данные");
            tabs.TabPages.Add(dataTab);
            var dataLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(0), Margin = new Padding(0) };
            dataLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            dataLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            dataLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32f));
            dataTab.Controls.Add(dataLayout);
            detailsBox = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
                Font = new Font("Consolas", 9.5f), BackColor = SystemColors.Window
            };
            dataLayout.Controls.Add(detailsBox, 0, 0);
            var dataButtons = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(2), Margin = new Padding(0) };
            var copyDetails = new Button { Text = "Копировать", AutoSize = true };
            copyDetails.Click += (s, e) => CopyToClipboard(detailsBox.Text, "данные тела");
            dataButtons.Controls.Add(copyDetails);
            dataLayout.Controls.Add(dataButtons, 0, 1);
            AttachCopyMenu(detailsBox, "данные тела");

            // Tab: Voyager 2 mission events and flight path
            voyagerTab = new TabPage("Вояджер-2");
            tabs.TabPages.Add(voyagerTab);
            var voyLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(4, 4, 4, 4), Margin = new Padding(0)
            };
            voyLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            voyLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32f));
            voyLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 36f));
            voyLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 32f));
            voyLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 32f));
            voyagerTab.Controls.Add(voyLayout);

            var voyBar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
            voyBar.Controls.Add(new Label { Text = "Фильтр:", AutoSize = true, Margin = new Padding(2, 7, 2, 0) });
            voyagerFilterCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 128, Margin = new Padding(2, 4, 4, 0) };
            voyagerFilterCombo.Items.AddRange(new object[] { "Все этапы", "Только коррекции", "Только пролёты", "Только этапы" });
            voyagerFilterCombo.SelectedIndex = 0;
            voyagerFilterCombo.SelectedIndexChanged += (s, e) =>
            {
                if (voyagerListSelecting) return;
                voyagerFilterMode = Math.Max(0, voyagerFilterCombo.SelectedIndex);
                BuildVoyagerList();
            };
            voyBar.Controls.Add(voyagerFilterCombo);
            var voyJump = new Button { Text = "К событию", AutoSize = true, Margin = new Padding(2, 2, 2, 0) };
            voyJump.Click += (s, e) => JumpToSelectedVoyagerEvent();
            voyBar.Controls.Add(voyJump);
            var voyCopy = new Button { Text = "Копировать", AutoSize = true, Margin = new Padding(2, 2, 2, 0) };
            voyCopy.Click += (s, e) => CopyToClipboard(
                voyagerEventDetails != null && !string.IsNullOrEmpty(voyagerEventDetails.Text) ? voyagerEventDetails.Text : (voyagerStateBox != null ? voyagerStateBox.Text : ""),
                "событие Вояджера-2");
            voyBar.Controls.Add(voyCopy);
            voyLayout.Controls.Add(voyBar, 0, 0);

            voyagerEventList = new ListView
            {
                Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false,
                Font = new Font("Segoe UI", 8.25f), ShowItemToolTips = true
            };
            voyagerEventList.Columns.Add("Дата (UTC)", 126);
            voyagerEventList.Columns.Add("Событие", 210);
            voyagerEventList.Columns.Add("Δv / параметры", 102);
            voyagerEventList.SelectedIndexChanged += (s, e) =>
            {
                if (voyagerListSelecting) return;
                if (voyagerEventList.SelectedItems.Count > 0 && voyagerEventList.SelectedItems[0].Tag is int idx)
                {
                    selectedVoyagerEvent = idx;
                    ShowVoyagerEventDetails(idx, false);
                }
            };
            voyagerEventList.MouseClick += (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                ListViewItem hit = voyagerEventList.GetItemAt(e.X, e.Y);
                if (hit != null && hit.Tag is int idx) JumpToVoyagerEvent(idx, "список событий");
            };
            voyagerEventList.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    JumpToSelectedVoyagerEvent();
                }
            };
            voyLayout.Controls.Add(voyagerEventList, 0, 1);

            voyagerEventDetails = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, WordWrap = true, ScrollBars = ScrollBars.Vertical,
                Font = new Font("Segoe UI", 8.75f), BackColor = SystemColors.Window
            };
            AttachCopyMenu(voyagerEventDetails, "событие Вояджера-2");
            voyLayout.Controls.Add(voyagerEventDetails, 0, 2);

            voyagerStateBox = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, WordWrap = true, ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 8.25f), BackColor = SystemColors.Window
            };
            AttachCopyMenu(voyagerStateBox, "положение Вояджера-2");
            voyagerStateBox.Text = "Миссия «Вояджер-2»: данные ещё не загружены.";
            voyLayout.Controls.Add(voyagerStateBox, 0, 3);

            // Tab: detailed Earth parking orbit before the MES 2 injection manoeuvre
            parkingTab = new TabPage("Орбита");
            tabs.TabPages.Add(parkingTab);
            var parkLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(4, 4, 4, 4), Margin = new Padding(0)
            };
            parkLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            parkLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32f));
            parkLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 54f));
            parkLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28f));
            parkLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 46f));
            parkingTab.Controls.Add(parkLayout);

            var parkBar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
            var parkMeco1 = new Button { Text = "MECO 1", AutoSize = true, Margin = new Padding(2, 2, 2, 0) };
            parkMeco1.Click += (s, e) => JumpToParkingTime(true, "MECO 1 — выход на орбиту");
            parkBar.Controls.Add(parkMeco1);
            var parkMes2 = new Button { Text = "MES 2", AutoSize = true, Margin = new Padding(2, 2, 2, 0) };
            parkMes2.Click += (s, e) => JumpToParkingTime(false, "MES 2 — манёвр ухода с орбиты");
            parkBar.Controls.Add(parkMes2);
            var parkMinus = new Button { Text = "−10 с", AutoSize = true, Margin = new Padding(2, 2, 2, 0) };
            parkMinus.Click += (s, e) => StepParkingTime(-10d);
            parkBar.Controls.Add(parkMinus);
            var parkPlus = new Button { Text = "+10 с", AutoSize = true, Margin = new Padding(2, 2, 2, 0) };
            parkPlus.Click += (s, e) => StepParkingTime(10d);
            parkBar.Controls.Add(parkPlus);
            parkingPlayButton = new Button { Text = "▶ 60×", AutoSize = true, Margin = new Padding(2, 2, 2, 0) };
            parkingPlayButton.Click += (s, e) => OnParkingPlayClicked();
            parkBar.Controls.Add(parkingPlayButton);
            parkBar.Controls.Add(new Label
            {
                Text = "60× реального времени", AutoSize = true, Margin = new Padding(4, 7, 2, 0), ForeColor = SystemColors.GrayText
            });
            parkLayout.Controls.Add(parkBar, 0, 0);

            parkingPlot = new ParkingOrbitPlot { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 2) };
            parkLayout.Controls.Add(parkingPlot, 0, 1);

            parkingTimeTrack = new TrackBar
            {
                Dock = DockStyle.Fill, Minimum = 0, Maximum = 1000, TickStyle = TickStyle.None, SmallChange = 1, LargeChange = 25,
                Margin = new Padding(4, 2, 4, 2)
            };
            parkingTimeTrack.ValueChanged += (s, e) =>
            {
                if (parkingSliderUpdating) return;
                if (system == null || voyager == null || !voyager.HasParkingOrbit) return;
                StopParkingPlayback();
                double frac = parkingTimeTrack.Value / 1000d;
                double t = voyager.ParkingOrbit.InsertionSeconds
                    + frac * (voyager.ParkingOrbit.ManeuverSeconds - voyager.ParkingOrbit.InsertionSeconds);
                ApplyTime(t, true);
            };
            parkLayout.Controls.Add(parkingTimeTrack, 0, 2);

            parkingStateBox = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, WordWrap = true, ScrollBars = ScrollBars.Vertical,
                Font = new Font("Consolas", 8.25f), BackColor = SystemColors.Window
            };
            AttachCopyMenu(parkingStateBox, "парковочная орбита Вояджера-2");
            parkingStateBox.Text = "Данные промежуточной околоземной орбиты ещё не загружены.";
            parkLayout.Controls.Add(parkingStateBox, 0, 3);

            // Tab: NASA/JPL DE441 comparison
            var verifyTab = new TabPage("Сравнение NASA");
            tabs.TabPages.Add(verifyTab);
            var cmpLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(4) };
            cmpLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            cmpLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30f));
            cmpLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 186f));
            cmpLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 54f));
            cmpLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            verifyTab.Controls.Add(cmpLayout);

            var cmpBar = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0) };
            cmpBar.Controls.Add(new Label { Text = "Объект:", AutoSize = true, Margin = new Padding(2, 7, 2, 0) });
            comparisonCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 215, Margin = new Padding(2, 4, 4, 0) };
            comparisonCombo.SelectedIndexChanged += (s, e) =>
            {
                if (comparisonBuilding) return;
                comparisonObjectIndex = comparisonCombo.SelectedIndex;
                if (comparisonObjectIndex > 0 && dataset != null && comparisonObjectIndex - 1 < dataset.Count)
                {
                    SelectBody(comparisonObjectIndex - 1, false);
                }
                RefreshComparisonView();
            };
            cmpBar.Controls.Add(comparisonCombo);
            comparisonCsvButton = new Button { Text = "CSV…", AutoSize = true, Margin = new Padding(2, 2, 2, 0) };
            comparisonCsvButton.Click += (s, e) => ExportComparisonCsv();
            cmpBar.Controls.Add(comparisonCsvButton);
            comparisonJumpButton = new Button { Text = "Эпоха NASA", AutoSize = true, Margin = new Padding(2, 2, 2, 0) };
            comparisonJumpButton.Click += (s, e) =>
            {
                if (comparison == null || comparison.Epochs.Count == 0 || system == null) return;
                GravityStandNasaComparisonEpoch nearest = FindNearestComparisonEpoch();
                if (nearest != null) JumpTo(nearest.SecondsFromEpoch, "эпоха NASA " + nearest.UtcDate);
            };
            cmpBar.Controls.Add(comparisonJumpButton);
            cmpLayout.Controls.Add(cmpBar, 0, 0);

            comparisonPlot = new ComparisonPlot { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 2) };
            comparisonPlot.EpochPicked += t =>
            {
                if (system != null) JumpTo(t, "эпоха NASA (график)");
            };
            cmpLayout.Controls.Add(comparisonPlot, 0, 1);

            comparisonSummary = new Label
            {
                Dock = DockStyle.Fill, AutoSize = false, Text = "Сравнение с NASA/JPL DE441 не загружено.",
                Font = new Font("Segoe UI", 9f), Padding = new Padding(2, 2, 2, 2), ForeColor = SystemColors.ControlText,
                BackColor = SystemColors.ControlLightLight, BorderStyle = BorderStyle.FixedSingle
            };
            cmpLayout.Controls.Add(comparisonSummary, 0, 2);

            comparisonSplit = new SplitContainer
            {
                Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 5,
                FixedPanel = FixedPanel.Panel2, Margin = new Padding(0, 2, 0, 0), BackColor = SystemColors.Control
            };
            comparisonList = new ListView
            {
                Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false,
                Font = new Font("Consolas", 8.75f), Margin = new Padding(0, 2, 0, 0)
            };
            comparisonSorter = new ListViewTableSorter(comparisonList, new[] { true, true, true, true, true, true, true, true }, true);
            comparisonSplit.Panel1.Controls.Add(comparisonList);
            comparisonList.DoubleClick += (s, e) =>
            {
                if (system == null || comparisonList.SelectedItems.Count == 0) return;
                if (e is MouseEventArgs me && comparisonList.GetItemAt(me.X, me.Y) == null) return;
                if (comparisonList.SelectedItems[0].Tag is double t) JumpTo(t, "эпоха NASA (таблица)");
            };
            comparisonList.MouseClick += (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                if (system == null || comparisonList.SelectedItems.Count == 0) return;
                if (comparisonList.GetItemAt(e.X, e.Y) == null) return;
                if (comparisonList.SelectedItems[0].Tag is double t) JumpTo(t, "эпоха NASA (таблица)");
            };
            comparisonStateBox = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, WordWrap = false,
                ScrollBars = ScrollBars.Both, Font = new Font("Consolas", 8.25f), BackColor = SystemColors.Window,
                BorderStyle = BorderStyle.None
            };
            AttachCopyMenu(comparisonStateBox, "состояние эпохи NASA");
            var stateLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty, Padding = Padding.Empty };
            stateLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            stateLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24f));
            stateLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            var stateBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false,
                Margin = Padding.Empty, Padding = Padding.Empty
            };
            comparisonCopyButton = new Button { Text = "Копировать", AutoSize = true, TabStop = false, Margin = new Padding(0, 1, 0, 1) };
            comparisonCopyButton.Click += (s, e) => CopyToClipboard(comparisonStateBox.Text, "состояние эпохи NASA");
            stateBar.Controls.Add(comparisonCopyButton);
            stateBar.Controls.Add(new Label
            {
                Text = "Выделяйте мышью · Ctrl+C", AutoSize = true, ForeColor = SystemColors.GrayText,
                Font = new Font("Segoe UI", 8f), Margin = new Padding(0, 4, 6, 0)
            });
            stateLayout.Controls.Add(stateBar, 0, 0);
            stateLayout.Controls.Add(comparisonStateBox, 0, 1);
            comparisonSplit.Panel2.Padding = new Padding(4, 2, 0, 0);
            comparisonSplit.Panel2.Controls.Add(stateLayout);
            cmpLayout.Controls.Add(comparisonSplit, 0, 3);

            // Tab: log
            var logTab = new TabPage("Журнал");
            tabs.TabPages.Add(logTab);
            Load += (s, e) => InitComparisonSplit();
            var logHost = new Panel { Dock = DockStyle.Fill };
            logTab.Controls.Add(logHost);
            var logButtons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 32, Padding = new Padding(2) };
            var saveLog = new Button { Text = "Сохранить лог", AutoSize = true };
            saveLog.Click += (s, e) => SaveLogToFile();
            logButtons.Controls.Add(saveLog);
            var copyLog = new Button { Text = "Копировать", AutoSize = true };
            copyLog.Click += (s, e) =>
            {
                string text = logBox.SelectionLength > 0
                    ? logBox.Text.Substring(logBox.SelectionStart, logBox.SelectionLength)
                    : logBox.Text;
                CopyToClipboard(text, logBox.SelectionLength > 0 ? "журнал (выделенное)" : "журнал");
            };
            logButtons.Controls.Add(copyLog);
            var clearLog = new Button { Text = "Очистить", AutoSize = true };
            clearLog.Click += (s, e) => { logLines.Clear(); logBox.Clear(); AddLog("Журнал очищен."); };
            logButtons.Controls.Add(clearLog);
            logHost.Controls.Add(logButtons);
            logBox = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true,
                Font = new Font("Consolas", 8.5f), BackColor = SystemColors.Window
            };
            AttachCopyMenu(logBox, "журнал");
            logHost.Controls.Add(logBox);
            logBox.BringToFront();

            // Status strip
            var status = new StatusStrip { Dock = DockStyle.Bottom };
            statusMain = new ToolStripStatusLabel { Text = "инициализация…", Spring = true, TextAlign = ContentAlignment.MiddleLeft };
            statusRight = new ToolStripStatusLabel { Text = "" };
            status.Items.Add(statusMain);
            status.Items.Add(statusRight);
            Controls.Add(status);
        }

        private void AddPresetButton(FlowLayoutPanel parent, string text, string dateText)
        {
            var b = new Button { Text = text, AutoSize = true, Margin = new Padding(0, 1, 2, 1) };
            b.Click += (s, e) => { endDateBox.Text = dateText; OnGenerateClicked(); };
            parent.Controls.Add(b);
        }

        private void AddSmallButton(FlowLayoutPanel parent, string text, Action action)
        {
            var b = new Button { Text = text, AutoSize = true, Margin = new Padding(2, 6, 2, 2) };
            b.Click += (s, e) => action();
            parent.Controls.Add(b);
        }

        private void AddToolButton(string text, Action action)
        {
            var b = new Button { Text = text, AutoSize = true, Margin = new Padding(2, 1, 2, 1), Padding = new Padding(4, 0, 4, 0) };
            b.Click += (s, e) => action();
            mapTools.Controls.Add(b);
        }

        // ------------------------------------------------------------ clipboard

        private void CopyToClipboard(string text, string what)
        {
            if (string.IsNullOrEmpty(text))
            {
                AddLog("Нечего копировать: " + what + ".");
                return;
            }

            try
            {
                Clipboard.SetDataObject(text, true, 5, 100);
                AddLog("Скопировано в буфер обмена: " + what + " (" + text.Length.ToString("N0", CultureInfo.InvariantCulture) + " симв.).");
            }
            catch (Exception ex)
            {
                AddLog("Не удалось скопировать в буфер обмена (" + what + "): " + ex.Message);
            }
        }

        private void AttachCopyMenu(TextBox box, string what)
        {
            box.ShortcutsEnabled = true;
            var menu = new ContextMenuStrip();
            var copy = new ToolStripMenuItem("Копировать");
            copy.ShortcutKeyDisplayString = "Ctrl+C";
            copy.Click += (s, e) =>
            {
                if (box.SelectionLength > 0)
                    CopyToClipboard(box.Text.Substring(box.SelectionStart, box.SelectionLength), what + " (выделенное)");
                else
                    CopyToClipboard(box.Text, what);
            };
            var copyAll = new ToolStripMenuItem("Копировать всё");
            copyAll.Click += (s, e) => CopyToClipboard(box.Text, what);
            var selectAll = new ToolStripMenuItem("Выделить всё");
            selectAll.ShortcutKeyDisplayString = "Ctrl+A";
            selectAll.Click += (s, e) =>
            {
                box.Focus();
                box.SelectAll();
            };
            menu.Items.Add(copy);
            menu.Items.Add(copyAll);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(selectAll);
            menu.Opening += (s, e) =>
            {
                copy.Enabled = box.SelectionLength > 0;
                copyAll.Enabled = box.TextLength > 0;
                selectAll.Enabled = box.TextLength > 0;
            };
            box.ContextMenuStrip = menu;
        }

        // ------------------------------------------------------------ dataset & startup

        private void LoadDataset()
        {
            try
            {
                string path = DataPaths.DatasetPath;
                var options = new JsonSerializerOptions { IncludeFields = true, PropertyNameCaseInsensitive = true };
                dataset = JsonSerializer.Deserialize<SolarSystemDataset>(File.ReadAllText(path), options);
                if (dataset == null) throw new InvalidOperationException("Пустой JSON датасета");
                dataset.Validate();
                clock = dataset.CreateClock();
                selectedIndex = dataset.FindIndex("Sun");
                if (selectedIndex < 0) selectedIndex = 0;
                epochLabel.Text = "TDB JD " + clock.EpochTdbJd.ToString("F7", CultureInfo.InvariantCulture) + " · тел: " + dataset.Count;
                AddLog("Датасет загружен: " + dataset.Count + " тел · " + dataset.title);
                AddLog("Файл: " + path);
                AddLog("Эпоха: " + clock.FormatIsoUtc(0d) + " · TDB JD " + clock.EpochTdbJd.ToString("F10", CultureInfo.InvariantCulture));
                AddLog("Источник: " + dataset.source);
                BuildBodyList();
                BuildQuickJumpButtons();
                LoadVoyagerMission();
                InitComparisonCombo();
                LoadNasaReference();
                string prebaked = DataPaths.PrebakedDirectory;
                RefreshEphemerisCombo(File.Exists(Path.Combine(prebaked, "manifest.txt")) ? prebaked : null);
                SelectBody(selectedIndex, false);
                statusMain.Text = "датасет 100 тел · загрузка предвычисленных эфемерид…";
            }
            catch (Exception ex)
            {
                dataset = null;
                AddLog("ОШИБКА загрузки датасета: " + ex.Message);
                progressLabel.Text = "ошибка датасета";
                MessageBox.Show(this, ex.Message, "Ошибка датасета", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void InitComparisonCombo()
        {
            comparisonBuilding = true;
            comparisonCombo.Items.Clear();
            comparisonCombo.Items.Add("Барицентры систем (Земля, Юпитер, Сатурн, Уран, Нептун)");
            for (int i = 0; i < dataset.Count; i++)
            {
                SolarBodyRecord rec = dataset.bodies[i];
                comparisonCombo.Items.Add(rec.rank.ToString("00", CultureInfo.InvariantCulture) + "  " + rec.name + " · " + MapPanel.KindLabel(rec.kind));
            }

            if (comparisonCombo.Items.Count > 0) comparisonCombo.SelectedIndex = 0;
            comparisonBuilding = false;
        }

        private void LoadNasaReference()
        {
            try
            {
                string path = DataPaths.NasaReferencePath;
                if (!File.Exists(path))
                {
                    AddLog("Эталон NASA не найден: " + path + " — вкладка «Сравнение NASA» будет пустой.");
                    comparisonSummary.Text = "Эталон NASA не найден: " + path;
                    return;
                }

                nasaReference = GravityStandNasaReference.Load(path);
                if (nasaReference.BodyCount != dataset.Count)
                {
                    AddLog("Эталон NASA имеет " + nasaReference.BodyCount + " тел, а датасет — " + dataset.Count + "; сравнение отключено.");
                    nasaReference = null;
                    return;
                }

                comparisonSummary.Text = "Эталон NASA/JPL DE441 загружен: " + nasaReference.EpochCount
                    + " эпох (01.01.1970 … 01.01.2050, шаг 1 год), 100 тел, реконструкция центров планет по барицентрам DE441.";
                AddLog("Эталон NASA/JPL DE441: " + nasaReference.EpochCount + " эпох (1970–2050, шаг 1 год), " + nasaReference.BodyCount + " тел, " + path);
            }
            catch (Exception ex)
            {
                nasaReference = null;
                AddLog("ОШИБКА загрузки эталона NASA: " + ex.Message);
                comparisonSummary.Text = "Ошибка загрузки эталона NASA: " + ex.Message;
            }
        }

        private void BuildBodyList()
        {
            if (dataset == null) return;
            bodiesList.BeginUpdate();
            bodiesList.Items.Clear();
            bodyItems = new ListViewItem[dataset.Count];
            for (int i = 0; i < dataset.Count; i++)
            {
                SolarBodyRecord rec = dataset.bodies[i];
                var item = new ListViewItem(rec.rank.ToString("00", CultureInfo.InvariantCulture));
                item.SubItems.Add(rec.name);
                item.SubItems.Add(MapPanel.KindLabel(rec.kind));
                item.SubItems.Add(rec.radiusKm.ToString("N1", CultureInfo.InvariantCulture));
                item.SubItems.Add("—");
                item.SubItems.Add("—");
                item.Tag = i;
                bodyItems[i] = item;
                bodiesList.Items.Add(item);
            }

            bodiesList.EndUpdate();
            bodiesSorter?.ApplyCurrent();
        }

        private void BuildQuickJumpButtons()
        {
            if (dataset == null || dataset.checkEpochs == null) return;
            quickRow.Controls.Add(new Label { Text = "Точки сверки:", AutoSize = true, Margin = new Padding(10, 6, 3, 3), ForeColor = SystemColors.GrayText });
            foreach (SolarCheckState ep in dataset.checkEpochs)
            {
                if (ep == null || string.IsNullOrEmpty(ep.utc)) continue;
                string utc = ep.utc;
                string label = QuickLabel(ep.label, ep.utc);
                var b = new Button { Text = label, AutoSize = true, Margin = new Padding(1, 1, 1, 1) };
                b.Click += (s, e) =>
                {
                    if (dataset == null || system == null) return;
                    if (!GravityStandTime.TryParseUtc(utc, out double utcJd)) return;
                    double t = clock.UtcJdToSeconds(utcJd);
                    if (t < -0.5d || t > spanSeconds + 0.5d)
                    {
                        AddLog("Точка «" + label + "» (" + utc + ") вне загруженного интервала эфемерид. Сгенерируйте эфемериды до этой даты.");
                        return;
                    }

                    JumpTo(Math.Max(0d, Math.Min(spanSeconds, t)), label);
                };
                quickRow.Controls.Add(b);
            }
        }

        private static string QuickLabel(string label, string utc)
        {
            if (string.IsNullOrEmpty(label)) return utc;
            if (label.StartsWith("epoch", StringComparison.OrdinalIgnoreCase)) return "Эпоха";
            if (label == "Voyager 2 launch") return "Вояжер-2: старт";
            if (label == "Voyager 2 Jupiter") return "Юпитер 1979";
            if (label == "Voyager 2 Saturn") return "Сатурн 1981";
            if (label == "Voyager 2 Uranus") return "Уран 1986";
            if (label == "Voyager 2 Neptune") return "Нептун 1989";
            return label;
        }

        // ------------------------------------------------------------ Voyager 2 mission

        private void LoadVoyagerMission()
        {
            try
            {
                string missionPath = DataPaths.VoyagerMissionPath;
                string trajectoryPath = DataPaths.VoyagerTrajectoryPath;
                if (!File.Exists(missionPath))
                    throw new FileNotFoundException("Не найден файл событий миссии «Вояджер-2»", missionPath);
                if (!File.Exists(trajectoryPath))
                    throw new FileNotFoundException("Не найдена трасса «Вояджер-2»", trajectoryPath);
                voyager = Voyager2Mission.Load(missionPath, trajectoryPath, clock,
                    DataPaths.VoyagerParkingOrbitPath, DataPaths.VoyagerParkingOrbitMetaPath);
                AddLog("Миссия «Вояджер-2» загружена: " + voyager.Events.Length + " событий, трасса " + voyager.SampleCount
                    + " точек (" + clock.FormatIsoUtc(voyager.StartSeconds) + " … " + clock.FormatIsoUtc(voyager.EndSeconds) + ").");
                AddLog("Трасса «Вояджер-2»: NASA/JPL Horizons, цель -32, гелиоцентрически, эклиптика J2000 · " + trajectoryPath);
                if (voyager.HasParkingOrbit)
                {
                    Voyager2Mission.ParkingOrbitMeta po = voyager.ParkingOrbit;
                    AddLog(string.Format(CultureInfo.InvariantCulture,
                        "Парковочная орбита «Вояджер-2» (модель, {0} точек, шаг {1:F3} с): MECO 1 {2} → MES 2 {3}; a={4:F3} км, h={5:F2} км ({6:F0} мор. миль), i={7:F3}°, T={8:F2} мин.",
                        voyager.ParkingSampleCount, po.stepSeconds, po.epochInsertionUtc, po.epochManeuverUtc,
                        po.semiMajorAxisKm, po.altitudeKm, po.altitudeNmi, po.inclinationDeg, po.periodMinutes));
                }
                else
                {
                    AddLog("Парковочная орбита «Вояджер-2» не загружена: нет voyager2_parking_orbit.bin/meta.");
                }
                if (voyager.File != null && !string.IsNullOrEmpty(voyager.File.source))
                    AddLog("События «Вояджер-2»: " + voyager.File.source);
                BuildVoyagerList();
                ShowVoyagerIntroDetails();
                if (parkingPlot != null) parkingPlot.SetMission(voyager, clock);
                UpdateVoyagerToggleButton();
                UpdateVoyagerLive();
                UpdateParkingOrbitView();
            }
            catch (Exception ex)
            {
                voyager = null;
                AddLog("ОШИБКА загрузки миссии «Вояджер-2»: " + ex.Message);
                if (voyagerEventDetails != null) voyagerEventDetails.Text = "Не удалось загрузить миссию «Вояджер-2»:\n" + ex.Message;
                if (voyagerStateBox != null) voyagerStateBox.Text = "Миссия «Вояджер-2» недоступна: " + ex.Message;
                if (parkingPlot != null) parkingPlot.SetMission(null, clock);
                if (parkingStateBox != null) parkingStateBox.Text = "Парковочная орбита недоступна: " + ex.Message;
                UpdateVoyagerToggleButton();
            }
        }

        private static bool VoyagerFilterMatches(Voyager2Mission.EventRecord ev, int mode)
        {
            if (ev == null) return false;
            switch (mode)
            {
                case 1: return ev.category == "maneuver";
                case 2: return ev.category == "flyby";
                case 3: return ev.category != "maneuver" && ev.category != "flyby";
                default: return true;
            }
        }

        private static Color VoyagerCategoryColor(string category)
        {
            switch (category)
            {
                case "orbit": return Color.FromArgb(88, 0, 128);
                case "flyby": return Color.FromArgb(150, 78, 0);
                case "maneuver": return Color.FromArgb(0, 72, 128);
                case "launch": return Color.FromArgb(116, 66, 0);
                default: return SystemColors.ControlText;
            }
        }

        private void BuildVoyagerList()
        {
            if (voyagerEventList == null) return;
            voyagerListSelecting = true;
            voyagerEventList.BeginUpdate();
            voyagerEventList.Items.Clear();
            if (voyager != null)
            {
                foreach (Voyager2Mission.EventRecord ev in voyager.Events)
                {
                    if (!VoyagerFilterMatches(ev, voyagerFilterMode)) continue;
                    var item = new ListViewItem(ev.dateShort ?? "");
                    item.SubItems.Add(ev.title ?? "");
                    item.SubItems.Add(string.IsNullOrEmpty(ev.parameters) ? "—" : ev.parameters);
                    item.Tag = ev.Index;
                    item.ForeColor = VoyagerCategoryColor(ev.category);
                    item.ToolTipText = ev.title + (string.IsNullOrEmpty(ev.parameters) || ev.parameters == "—" ? "" : " — " + ev.parameters);
                    voyagerEventList.Items.Add(item);
                    if (ev.Index == selectedVoyagerEvent)
                    {
                        item.Selected = true;
                        item.Focused = true;
                    }
                }
            }

            voyagerEventList.EndUpdate();
            voyagerListSelecting = false;
        }

        private void ShowVoyagerIntroDetails()
        {
            if (voyager == null || voyagerEventDetails == null) return;
            var sb = new StringBuilder();
            sb.AppendLine(voyager.File.title);
            sb.AppendLine("Источник: " + voyager.File.source);
            sb.AppendLine();
            sb.AppendLine("Щелчок по строке события переводит время стенда на его дату (если она внутри загруженного интервала эфемерид).");
            sb.AppendLine("На карте: оранжевая трасса — пройденный путь, тёмная — впереди; крупные ромбы — пролёты, голубые метки — коррекции. Наведите курсор на метку для подсказки, клик по метке — переход к дате.");
            sb.AppendLine();
            sb.AppendLine("Справка по коррекциям (раздел 4 документа):");
            if (voyager.File.facts != null)
            {
                foreach (string fact in voyager.File.facts) sb.AppendLine(" • " + fact);
            }

            sb.AppendLine();
            sb.AppendLine("Что не найдено в открытых источниках (раздел 6):");
            if (voyager.File.notFound != null)
            {
                foreach (string line in voyager.File.notFound) sb.AppendLine(" • " + line);
            }

            voyagerEventDetails.Text = sb.ToString();
        }

        private void ShowVoyagerEventDetails(int index, bool ensureListSelection)
        {
            if (voyager == null || voyagerEventDetails == null || index < 0 || index >= voyager.Events.Length) return;
            Voyager2Mission.EventRecord ev = voyager.Events[index];
            var sb = new StringBuilder();
            sb.AppendLine("СОБЫТИЕ " + (index + 1) + " / " + voyager.Events.Length + " · " + ev.categoryLabel
                + (string.IsNullOrEmpty(ev.flybyBody) ? "" : " · " + ev.flybyBody));
            sb.AppendLine("Дата и время: " + ev.utcDisplay);
            sb.AppendLine("От эпохи стенда: T+ " + GravityStandClock.FormatElapsed(ev.Seconds)
                + " · TDB " + ev.Seconds.ToString("N0", CultureInfo.InvariantCulture) + " с");
            if (ev.EndSeconds > ev.Seconds + 1d)
                sb.AppendLine("Конец интервала: T+ " + GravityStandClock.FormatElapsed(ev.EndSeconds));
            sb.AppendLine("Событие: " + ev.title);
            if (!string.IsNullOrEmpty(ev.parameters) && ev.parameters != "—")
                sb.AppendLine("Параметры: " + ev.parameters);
            sb.AppendLine("Метки достоверности: " + ev.ReliabilityText);
            sb.AppendLine();
            sb.AppendLine(ev.description);
            sb.AppendLine();
            if (voyager.HasParkingOrbit && voyager.IsInParkingOrbit(ev.Seconds))
                sb.AppendLine("Подробная модель орбиты и управление временем — на вкладке «Орбита».");
            if (system != null)
            {
                bool inSpan = ev.Seconds >= -0.5d && ev.Seconds <= spanSeconds + 0.5d;
                sb.AppendLine(inSpan
                    ? "В загруженном интервале эфемерид: да (переход по щелчку работает)."
                    : "Вне загруженного интервала эфемерид [" + clock.FormatUtc(0d) + " … " + clock.FormatUtc(spanSeconds)
                      + "]: чтобы перейти к этой дате, сгенерируйте эфемериды до неё.");
            }
            else
            {
                sb.AppendLine("Эфемериды ещё не загружены — переход по дате станет доступен после загрузки.");
            }

            voyagerEventDetails.Text = sb.ToString();
            if (ensureListSelection) SelectVoyagerListRow(index);
        }

        private void SelectVoyagerListRow(int index)
        {
            if (voyagerEventList == null) return;
            voyagerListSelecting = true;
            for (int i = 0; i < voyagerEventList.Items.Count; i++)
            {
                ListViewItem item = voyagerEventList.Items[i];
                if (item.Tag is int tag && tag == index)
                {
                    voyagerEventList.SelectedItems.Clear();
                    item.Selected = true;
                    item.Focused = true;
                    item.EnsureVisible();
                    break;
                }
            }

            voyagerListSelecting = false;
        }

        private void JumpToSelectedVoyagerEvent()
        {
            if (selectedVoyagerEvent < 0)
            {
                AddLog("В таблице «Вояджер-2» не выбрано событие.");
                return;
            }

            JumpToVoyagerEvent(selectedVoyagerEvent, "выбранное событие");
        }

        private void JumpToVoyagerEvent(int index, string source)
        {
            if (voyager == null || index < 0 || index >= voyager.Events.Length) return;
            Voyager2Mission.EventRecord ev = voyager.Events[index];
            selectedVoyagerEvent = index;
            if (system == null)
            {
                AddLog("Эфемериды ещё не загружены — переход к событию «" + ev.title + "» невозможен.");
                return;
            }

            if (ev.Seconds < -0.5d || ev.Seconds > spanSeconds + 0.5d)
            {
                AddLog("Событие «" + ev.title + "» (" + ev.dateShort + ") вне загруженного интервала эфемерид ["
                    + clock.FormatUtc(0d) + " … " + clock.FormatUtc(spanSeconds) + "]. Сгенерируйте эфемериды до нужной даты.");
                statusMain.Text = "Вояджер-2: " + ev.dateShort + " вне интервала эфемерид";
                return;
            }

            double target = Math.Max(0d, Math.Min(spanSeconds, ev.Seconds));
            JumpTo(target, "Вояджер-2 · " + source + ": " + ev.title);
            if (voyager.HasParkingOrbit && voyager.IsInParkingOrbit(target)) SelectParkingTab();
            if (map != null) map.EnsureVoyagerVisible(target);
        }

        private void OnVoyagerEventPickedFromMap(int index)
        {
            if (voyager == null || index < 0 || index >= voyager.Events.Length) return;
            selectedVoyagerEvent = index;
            if (mainTabs != null && voyagerTab != null) mainTabs.SelectedTab = voyagerTab;
            if (!VoyagerFilterMatches(voyager.Events[index], voyagerFilterMode))
            {
                voyagerFilterMode = 0;
                if (voyagerFilterCombo != null)
                {
                    voyagerListSelecting = true;
                    voyagerFilterCombo.SelectedIndex = 0;
                    voyagerListSelecting = false;
                }

                BuildVoyagerList();
            }

            SelectVoyagerListRow(index);
            ShowVoyagerEventDetails(index, false);
            JumpToVoyagerEvent(index, "метка на карте");
        }

        private void ToggleVoyagerOverlay()
        {
            if (voyager == null)
            {
                AddLog("Миссия «Вояджер-2» не загружена.");
                return;
            }

            voyagerOverlayEnabled = !voyagerOverlayEnabled;
            if (map != null) map.ShowVoyager = voyagerOverlayEnabled;
            UpdateVoyagerToggleButton();
            AddLog("Отображение «Вояджер-2» на карте: " + (voyagerOverlayEnabled ? "включено" : "выключено") + ".");
        }

        private void UpdateVoyagerToggleButton()
        {
            if (voyagerToggleButton == null) return;
            bool available = voyager != null;
            voyagerToggleButton.Enabled = available;
            bool on = available && voyagerOverlayEnabled;
            voyagerToggleButton.Text = on ? "Вояджер-2 ✓" : "Вояджер-2";
            voyagerToggleButton.UseVisualStyleBackColor = false;
            voyagerToggleButton.BackColor = on ? Color.FromArgb(255, 235, 210) : SystemColors.Control;
        }

        private void TogglePlannerOverlay()
        {
            if (map == null || !map.HasPlannerRoute)
            {
                AddLog("Маршрут плана ещё не построен: откройте вкладку «Планировщик».");
                return;
            }

            plannerOverlayEnabled = !plannerOverlayEnabled;
            map.ShowPlannerRoute = plannerOverlayEnabled;
            UpdatePlannerToggleButton();
            AddLog("Отображение маршрута плана на карте: " + (plannerOverlayEnabled ? "включено" : "выключено") + ".");
        }

        private void UpdatePlannerToggleButton()
        {
            if (plannerToggleButton == null) return;
            bool available = map != null && map.HasPlannerRoute;
            plannerToggleButton.Enabled = available;
            bool on = available && plannerOverlayEnabled;
            plannerToggleButton.Text = on ? "План маршрута ✓" : "План маршрута";
            plannerToggleButton.UseVisualStyleBackColor = false;
            plannerToggleButton.BackColor = on ? Color.FromArgb(210, 236, 255) : SystemColors.Control;
        }

        internal void NotifyPlannerOverlayChanged(bool hasRoute)
        {
            if (!hasRoute)
            {
                plannerOverlayEnabled = true;
            }

            if (map != null) map.ShowPlannerRoute = hasRoute && plannerOverlayEnabled;
            UpdatePlannerToggleButton();
        }

        internal double PlannerStandSeconds => currentSeconds;

        internal void PlannerLog(string message)
        {
            AddLog(message);
        }

        internal void PlannerCopyToClipboard(string text, string what)
        {
            CopyToClipboard(text, what);
        }

        internal void PlannerJumpTo(double time, string reason)
        {
            if (clock == null || system == null) return;
            JumpTo(time, reason);
        }

        internal void AttachCopyMenuTo(TextBox box, string what)
        {
            AttachCopyMenu(box, what);
        }

        private void UpdateVoyagerLive()
        {
            if (voyagerStateBox == null || voyagerStateBox.IsDisposed) return;
            if (voyager == null)
            {
                voyagerStateBox.Text = "Миссия «Вояджер-2» не загружена.";
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine("ВОЯДЖЕР-2 · " + clock.FormatUtc(currentSeconds) + " UTC · T+ " + GravityStandClock.FormatElapsed(currentSeconds));
            if (voyager.HasParkingOrbit && voyager.IsInParkingOrbit(currentSeconds))
            {
                Voyager2Mission.ParkingOrbitMeta po = voyager.ParkingOrbit;
                double t = Math.Max(po.InsertionSeconds, Math.Min(po.ManeuverSeconds, currentSeconds));
                if (voyager.TryEvaluateParkingGeocentric(t, out Vector3d pp, out Vector3d vv))
                {
                    double rr = pp.Magnitude;
                    double altitude = rr - po.refRadiusKm;
                    sb.AppendLine("Положение: промежуточная околоземная орбита (модель MECO 1 → MES 2):");
                    sb.AppendLine("  r = " + rr.ToString("F3", CultureInfo.InvariantCulture) + " км от центра Земли · высота = "
                        + altitude.ToString("F2", CultureInfo.InvariantCulture) + " км · v = "
                        + vv.Magnitude.ToString("F4", CultureInfo.InvariantCulture) + " км/с");
                    if (voyager.GetParkingSubpoint(t, out double plat, out double plon))
                    {
                        sb.AppendLine("  подспутниковая точка: широта " + plat.ToString("F2", CultureInfo.InvariantCulture)
                            + "° · долгота " + plon.ToString("F2", CultureInfo.InvariantCulture) + "°");
                    }
                    sb.AppendLine("  до MES 2: " + FormatParkingDuration(po.ManeuverSeconds - t)
                        + " · подробно — вкладка «Орбита»");
                }
            }
            else if (voyager.TryEvaluateAu(currentSeconds, out double xAu, out double yAu, out double zAu, out double speed))
            {
                double r = Math.Sqrt(xAu * xAu + yAu * yAu + zAu * zAu);
                double lon = Math.Atan2(yAu, xAu) * 180d / Math.PI;
                if (lon < 0d) lon += 360d;
                double lat = r > 0d ? Math.Asin(Math.Max(-1d, Math.Min(1d, zAu / r))) * 180d / Math.PI : 0d;
                sb.AppendLine("Положение (гелиоцентрически, эклиптика J2000):");
                sb.AppendLine("  r = " + r.ToString("F4", CultureInfo.InvariantCulture) + " а.е. ("
                    + (r * Voyager2Mission.AuKm / 1e6).ToString("N1", CultureInfo.InvariantCulture) + " млн км)");
                sb.AppendLine("  v = " + speed.ToString("F3", CultureInfo.InvariantCulture) + " км/с");
                sb.AppendLine("  x = " + xAu.ToString("F5", CultureInfo.InvariantCulture) + " · y = "
                    + yAu.ToString("F5", CultureInfo.InvariantCulture) + " · z = "
                    + zAu.ToString("F5", CultureInfo.InvariantCulture) + " а.е.");
                sb.AppendLine("  λ = " + lon.ToString("F2", CultureInfo.InvariantCulture) + "° · β = "
                    + lat.ToString("F2", CultureInfo.InvariantCulture) + "°");
                if (system != null)
                {
                    OrbitingBody earth = FindBody("Earth");
                    OrbitingBody sun = FindBody("Sun");
                    if (earth != null)
                    {
                        try
                        {
                            earth.EvaluateWorldState(currentSeconds, out Vector3d ep, out _);
                            if (sun != null)
                            {
                                sun.EvaluateWorldState(currentSeconds, out Vector3d sp, out _);
                                ep = ep - sp;
                            }

                            var vp = new Vector3d(xAu * Voyager2Mission.AuKm * 1000d, yAu * Voyager2Mission.AuKm * 1000d,
                                zAu * Voyager2Mission.AuKm * 1000d);
                            double distEarthAu = (vp - ep).Magnitude / AuMeters;
                            sb.AppendLine("  расстояние от Земли = " + distEarthAu.ToString("F4", CultureInfo.InvariantCulture)
                                + " а.е. (" + (distEarthAu * AuMeters / 1e6).ToString("N1", CultureInfo.InvariantCulture) + " млн км)");
                        }
                        catch { }
                    }
                }
            }
            else if (currentSeconds < voyager.StartSeconds)
            {
                sb.AppendLine("Трасса Horizons начинается " + clock.FormatUtc(voyager.StartSeconds) + " UTC (примерно через час после старта).");
            }
            else
            {
                sb.AppendLine("Текущее время вне загруженной трассы Вояджера-2 [" + clock.FormatUtc(voyager.StartSeconds)
                    + " … " + clock.FormatUtc(voyager.EndSeconds) + "].");
            }

            sb.AppendLine("Трасса: JPL Horizons (-32), " + voyager.SampleCount + " точек, " + clock.FormatUtc(voyager.StartSeconds)
                + " … " + clock.FormatUtc(voyager.EndSeconds) + " UTC.");
            if (system != null)
                sb.AppendLine("Загруженный интервал эфемерид: " + clock.FormatUtc(0d) + " … " + clock.FormatUtc(spanSeconds) + " UTC.");
            else
                sb.AppendLine("Эфемериды планет ещё не загружены.");
            int prev = voyager.FindPreviousEventIndex(currentSeconds);
            int next = voyager.FindNextEventIndex(currentSeconds);
            if (prev >= 0)
            {
                Voyager2Mission.EventRecord ev = voyager.Events[prev];
                sb.AppendLine("Предыдущее событие: " + ev.dateShort + " — " + ev.title);
            }
            else
            {
                sb.AppendLine("Предыдущее событие: — (до старта)");
            }

            if (next >= 0)
            {
                Voyager2Mission.EventRecord ev = voyager.Events[next];
                double days = (ev.Seconds - currentSeconds) / 86400d;
                sb.AppendLine("Следующее событие: " + ev.dateShort + " — " + ev.title + " (через "
                    + days.ToString("F2", CultureInfo.InvariantCulture) + " д)");
            }
            else
            {
                sb.AppendLine("Следующее событие: — (после 08.07.2019)");
            }

            voyagerStateBox.Text = sb.ToString();
        }

        // ------------------------------------------------------------ parking orbit (MECO 1 -> MES 2)

        private static string FormatParkingDuration(double seconds)
        {
            bool neg = seconds < 0d;
            double a = Math.Abs(seconds);
            var inv = CultureInfo.InvariantCulture;
            if (a < 3600d)
            {
                int m = (int)(a / 60d);
                double s = a - m * 60d;
                return (neg ? "-" : "") + m.ToString("00", inv) + ":" + s.ToString("00.0", inv);
            }

            if (a < 86400d)
            {
                int h = (int)(a / 3600d);
                int m = (int)((a - h * 3600d) / 60d);
                double s = a - h * 3600d - m * 60d;
                return (neg ? "-" : "") + h.ToString("00", inv) + ":" + m.ToString("00", inv) + ":" + s.ToString("00.0", inv);
            }

            long total = (long)Math.Round(a);
            long d = total / 86400;
            long hh = total % 86400 / 3600;
            long mm = total % 3600 / 60;
            return (neg ? "-" : "") + d.ToString(inv) + " д " + hh.ToString("00", inv) + ":" + mm.ToString("00", inv);
        }

        private void SelectParkingTab()
        {
            if (parkingTab != null && mainTabs != null) mainTabs.SelectedTab = parkingTab;
        }

        private void StopParkingPlayback()
        {
            if (!parkingPlaying) return;
            parkingPlaying = false;
            UpdateParkingPlayButton();
        }

        private void UpdateParkingPlayButton()
        {
            if (parkingPlayButton == null) return;
            bool available = system != null && voyager != null && voyager.HasParkingOrbit;
            parkingPlayButton.Enabled = available;
            parkingPlayButton.Text = parkingPlaying ? "❚❚ 60×" : "▶ 60×";
        }

        private void JumpToParkingTime(bool insertion, string reason)
        {
            if (system == null)
            {
                AddLog("Эфемериды ещё не загружены.");
                return;
            }

            if (voyager == null || !voyager.HasParkingOrbit)
            {
                AddLog("Парковочная орбита «Вояджер-2» не загружена.");
                return;
            }

            double target = insertion ? voyager.ParkingOrbit.InsertionSeconds : voyager.ParkingOrbit.ManeuverSeconds;
            if (target < -0.5d || target > spanSeconds + 0.5d)
            {
                AddLog("Дата парковочной орбиты вне загруженного интервала эфемерид.");
                return;
            }

            JumpTo(Math.Max(0d, Math.Min(spanSeconds, target)), reason);
            SelectParkingTab();
        }

        private void StepParkingTime(double deltaSeconds)
        {
            if (system == null || voyager == null || !voyager.HasParkingOrbit) return;
            StopParkingPlayback();
            if (playing)
            {
                playing = false;
                UpdatePlayButton();
            }

            Voyager2Mission.ParkingOrbitMeta po = voyager.ParkingOrbit;
            double t = currentSeconds;
            if (t < po.InsertionSeconds || t > po.ManeuverSeconds)
                t = deltaSeconds >= 0d ? po.InsertionSeconds : po.ManeuverSeconds;
            else
                t += deltaSeconds;
            t = Math.Max(po.InsertionSeconds, Math.Min(po.ManeuverSeconds, t));
            ApplyTime(t, true);
        }

        private void OnParkingPlayClicked()
        {
            if (system == null || voyager == null || !voyager.HasParkingOrbit)
            {
                AddLog("Парковочная орбита «Вояджер-2» не загружена.");
                return;
            }

            if (parkingPlaying)
            {
                StopParkingPlayback();
                AddLog("Парковочная орбита: пауза.");
                return;
            }

            if (playing)
            {
                playing = false;
                UpdatePlayButton();
            }

            Voyager2Mission.ParkingOrbitMeta po = voyager.ParkingOrbit;
            if (currentSeconds < po.InsertionSeconds || currentSeconds >= po.ManeuverSeconds - 0.05d)
                ApplyTime(po.InsertionSeconds, true);
            lastParkingTick = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
            parkingPlaying = true;
            UpdateParkingPlayButton();
            AddLog("Парковочная орбита: воспроизведение 60× реального времени (MECO 1 → MES 2).");
        }

        private void UpdateParkingOrbitView()
        {
            if (parkingPlot != null) parkingPlot.SetTime(currentSeconds);
            if (voyager != null && voyager.HasParkingOrbit && parkingTimeTrack != null)
            {
                Voyager2Mission.ParkingOrbitMeta po = voyager.ParkingOrbit;
                double span = po.ManeuverSeconds - po.InsertionSeconds;
                double frac = span > 0d ? (currentSeconds - po.InsertionSeconds) / span : 0d;
                if (frac < 0d) frac = 0d;
                else if (frac > 1d) frac = 1d;
                int value = Math.Max(0, Math.Min(1000, (int)Math.Round(frac * 1000d)));
                if (parkingTimeTrack.Value != value)
                {
                    parkingSliderUpdating = true;
                    parkingTimeTrack.Value = value;
                    parkingSliderUpdating = false;
                }
            }

            if (parkingStateBox != null && !parkingStateBox.IsDisposed)
                parkingStateBox.Text = BuildParkingOrbitStateText();
            UpdateParkingPlayButton();
        }

        private string BuildParkingOrbitStateText()
        {
            if (voyager == null || !voyager.HasParkingOrbit)
                return "Данные промежуточной околоземной орбиты «Вояджера-2» не загружены.";
            Voyager2Mission.ParkingOrbitMeta po = voyager.ParkingOrbit;
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.AppendLine("ПРОМЕЖУТОЧНАЯ ОКОЛОЗЕМНАЯ ОРБИТА «ВОЯДЖЕРА-2» (МОДЕЛЬ)");
            sb.AppendLine("Окно: MECO 1 " + clock.FormatUtc(po.InsertionSeconds, true) + " UTC → MES 2 "
                + clock.FormatUtc(po.ManeuverSeconds, true) + " UTC; " + FormatParkingDuration(po.coastSeconds)
                + " (" + po.arcDegrees.ToString("F2", inv) + "° = " + (po.arcDegrees / 360d).ToString("F3", inv) + " витка)");
            sb.AppendLine("Орбита: круговая; высота " + po.altitudeNmi.ToString("F0", inv) + " мор. миль = "
                + po.altitudeKm.ToString("F2", inv) + " км; радиус " + po.semiMajorAxisKm.ToString("F3", inv)
                + " км; v = " + po.speedKmS.ToString("F4", inv) + " км/с; период " + po.periodMinutes.ToString("F2", inv)
                + " мин (" + po.periodSeconds.ToString("F1", inv) + " с)");
            sb.AppendLine("Плоскость (экватор J2000): i = " + po.inclinationDeg.ToString("F4", inv) + "° · Ω = "
                + po.raanDeg.ToString("F4", inv) + "°; R⊕ = " + po.refRadiusKm.ToString("F3", inv) + " км; e = "
                + po.eccentricity.ToString("F0", inv));
            sb.AppendLine("Модель: " + po.model);
            sb.AppendLine("Фаза: " + po.phaseAnchor);
            sb.AppendLine();
            sb.AppendLine("Текущее время стенда: " + clock.FormatUtc(currentSeconds, true) + " UTC ("
                + clock.FormatIsoUtc(currentSeconds, true) + ")");
            if (voyager.IsInParkingOrbit(currentSeconds))
            {
                double t = Math.Max(po.InsertionSeconds, Math.Min(po.ManeuverSeconds, currentSeconds));
                if (voyager.TryEvaluateParkingGeocentric(t, out Vector3d p, out Vector3d v))
                {
                    double r = p.Magnitude;
                    double alt = r - po.refRadiusKm;
                    double speed = v.Magnitude;
                    double elapsed = t - po.InsertionSeconds;
                    double remain = po.ManeuverSeconds - t;
                    double arc = po.arcDegrees * elapsed / Math.Max(1e-9d, po.coastSeconds);
                    sb.AppendLine("СОСТОЯНИЕ НА ОРБИТЕ:");
                    sb.AppendLine("  от MECO 1 прошло: " + FormatParkingDuration(elapsed) + " · до MES 2 осталось: "
                        + FormatParkingDuration(remain));
                    sb.AppendLine("  пройдено дуги: " + arc.ToString("F2", inv) + "° (" + (arc / 360d * 100d).ToString("F2", inv)
                        + "% витка) · аргумент широты u ≈ " + (po.uInsertionDeg + arc).ToString("F2", inv) + "°");
                    sb.AppendLine("  r = " + r.ToString("F3", inv) + " км от центра Земли · высота = "
                        + alt.ToString("F2", inv) + " км · v = " + speed.ToString("F4", inv) + " км/с");
                    sb.AppendLine("  геоцентрически (эклиптика J2000), км: x = " + p.X.ToString("F2", inv)
                        + " · y = " + p.Y.ToString("F2", inv) + " · z = " + p.Z.ToString("F2", inv));
                    sb.AppendLine("  скорость, км/с: vx = " + v.X.ToString("F5", inv) + " · vy = "
                        + v.Y.ToString("F5", inv) + " · vz = " + v.Z.ToString("F5", inv));
                    if (voyager.GetParkingSubpoint(t, out double lat, out double lon))
                    {
                        sb.AppendLine("  подспутниковая точка: широта " + lat.ToString("F2", inv) + "° · долгота "
                            + lon.ToString("F2", inv) + "° (восточная положительная)");
                    }
                }
            }
            else if (currentSeconds < po.InsertionSeconds)
            {
                sb.AppendLine("Текущее время раньше выхода на орбиту (до MECO 1 осталось "
                    + FormatParkingDuration(po.InsertionSeconds - currentSeconds) + ").");
            }
            else
            {
                sb.AppendLine("Текущее время позже начала манёвра MES 2 (орбитальный участок завершён "
                    + FormatParkingDuration(currentSeconds - po.ManeuverSeconds) + " назад).");
            }

            sb.AppendLine();
            sb.AppendLine("Управление: MECO 1 / MES 2 — переход на границы окна; −10 с / +10 с; ползунок; «▶ 60×» —");
            sb.AppendLine("воспроизведение всего 42-минутного участка примерно за 43 с. Время стенда общее с картой и миссией.");
            sb.AppendLine("Источники: NASA-CR-174571 (1983), Table 3-1 — MECO 1 14:39:24.9 UTC, MES 2 15:22:14 UTC, MECO 2 15:27:52 UTC;");
            sb.AppendLine("NASA-CR-174571 §3 и JPL DSN Progress Report 42-44 — круговая орбита ~90 мор. миль, ~42 мин, второе");
            sb.AppendLine("включение над Индийским океаном к западу от Австралии; JPL Horizons (−32) — плоскость орбиты.");
            return sb.ToString();
        }

        // ------------------------------------------------------------ generated ephemerides dropdown

        private static bool SamePath(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            try
            {
                string pa = Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string pb = Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                return string.Equals(pa, pb, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            }
        }

        private static string FormatCompressionTag(GravityStandBakeInfo info)
        {
            if (info == null) return string.Empty;
            if (!info.compress) return "BE2";
            if (info.quantBudgetMeters > 0d)
            {
                return "BG3 " + info.quantBudgetMeters.ToString("0.###", CultureInfo.InvariantCulture) + " м";
            }

            return "BG3";
        }

        private EphemerisEntry BuildEphemerisEntry(string directory, bool prebaked)
        {
            string manifest = Path.Combine(directory, "manifest.txt");
            if (!File.Exists(manifest)) return null;
            GravityStandBakeInfo info = GravityStandEphemerisService.TryReadMeta(directory);
            if (!prebaked && info == null) return null;

            double endSeconds = 0d;
            if (info != null && !string.IsNullOrEmpty(info.endUtc) && GravityStandTime.TryParseUtc(info.endUtc, out double utcJd))
            {
                endSeconds = clock.UtcJdToSeconds(utcJd);
            }
            else if (info != null && info.spanSeconds > 0d)
            {
                endSeconds = info.spanSeconds;
            }
            else if (prebaked && GravityStandTime.TryParseUtc(DataPaths.DefaultEndIso, out double defaultJd))
            {
                endSeconds = clock.UtcJdToSeconds(defaultJd);
            }

            if (!(endSeconds > 0d)) return null;
            DateTime endDt = clock.SecondsToUtcDateTime(endSeconds);
            string date = endDt.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
            if (endDt.Hour != 0 || endDt.Minute != 0 || endDt.Second != 0)
            {
                date += " " + endDt.ToString("HH:mm", CultureInfo.InvariantCulture);
            }

            double years = info != null && info.spanYears > 0d ? info.spanYears : endSeconds / GravityStandEphemerisService.YearSeconds;
            string source = prebaked ? "предвычисленная" : "кэш";
            string formatTag = info != null ? FormatCompressionTag(info) : (prebaked ? "BE2" : string.Empty);
            string compressionTag = formatTag.Length > 0 ? " · " + formatTag : string.Empty;
            string sizeTag = info != null && info.bytes > 0L
                ? " · " + (info.bytes / 1048576d).ToString("F2", CultureInfo.InvariantCulture) + " МБ"
                : string.Empty;
            return new EphemerisEntry
            {
                Directory = directory,
                Display = date + " · " + years.ToString("F1", CultureInfo.InvariantCulture) + " г. · " + source + compressionTag + sizeTag,
                EndLabel = endDt.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture),
                EndSeconds = endSeconds,
                Prebaked = prebaked
            };
        }

        /// <summary>
        /// Rebuilds the "Готовые" dropdown from the prebaked product in StreamingAssets
        /// and every complete baked product in the cache folder. Selection change loads
        /// the chosen product immediately.
        /// </summary>
        private void RefreshEphemerisCombo(string selectDirectory)
        {
            if (ephemerisCombo == null || clock == null) return;
            string prevSelected = null;
            if (ephemerisCombo.SelectedIndex >= 0 && ephemerisCombo.SelectedIndex < ephemerisEntries.Count)
            {
                prevSelected = ephemerisEntries[ephemerisCombo.SelectedIndex].Directory;
            }

            var entries = new List<EphemerisEntry>();
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            string prebaked = DataPaths.PrebakedDirectory;
            EphemerisEntry prebakedEntry = BuildEphemerisEntry(prebaked, true);
            if (prebakedEntry != null)
            {
                entries.Add(prebakedEntry);
                seenKeys.Add(Path.GetFileName(prebaked.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
            }

            string cacheRoot = DataPaths.CacheRoot;
            if (Directory.Exists(cacheRoot))
            {
                foreach (string dir in Directory.GetDirectories(cacheRoot))
                {
                    string key = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                    if (seenKeys.Contains(key)) continue;
                    try
                    {
                        EphemerisEntry entry = BuildEphemerisEntry(dir, false);
                        if (entry != null && seenKeys.Add(key)) entries.Add(entry);
                    }
                    catch
                    {
                        // A half-written or unreadable cache folder is simply not listed.
                    }
                }
            }

            entries.Sort((a, b) =>
            {
                int c = a.EndSeconds.CompareTo(b.EndSeconds);
                return c != 0 ? c : string.CompareOrdinal(a.Display, b.Display);
            });

            string target = selectDirectory;
            if (string.IsNullOrEmpty(target)) target = prevSelected;
            if (string.IsNullOrEmpty(target) && loaded != null) target = loaded.Directory;

            ephemerisEntries = entries;
            ephemerisListUpdating = true;
            try
            {
                ephemerisCombo.Items.Clear();
                float widest = ephemerisCombo.Width;
                using (Graphics g = ephemerisCombo.CreateGraphics())
                {
                    foreach (EphemerisEntry entry in entries)
                    {
                        ephemerisCombo.Items.Add(entry.Display);
                        float w = TextRenderer.MeasureText(g, entry.Display, ephemerisCombo.Font).Width + 28;
                        if (w > widest) widest = w;
                    }
                }

                if (entries.Count == 0)
                {
                    ephemerisCombo.Items.Add("(готовых эфемерид нет)");
                    ephemerisCombo.SelectedIndex = 0;
                    ephemerisCombo.DropDownWidth = ephemerisCombo.Width;
                }
                else
                {
                    ephemerisCombo.DropDownWidth = (int)Math.Min(900f, widest);
                    int sel = -1;
                    if (!string.IsNullOrEmpty(target))
                    {
                        for (int i = 0; i < entries.Count; i++)
                        {
                            if (SamePath(entries[i].Directory, target))
                            {
                                sel = i;
                                break;
                            }
                        }
                    }

                    if (sel < 0 && loaded != null)
                    {
                        for (int i = 0; i < entries.Count; i++)
                        {
                            if (SamePath(entries[i].Directory, loaded.Directory))
                            {
                                sel = i;
                                break;
                            }
                        }
                    }

                    if (sel < 0) sel = 0;
                    ephemerisCombo.SelectedIndex = sel;
                }
            }
            finally
            {
                ephemerisListUpdating = false;
            }

            ephemerisCombo.Enabled = !jobRunning && entries.Count > 0;
            if (ephemerisDeleteButton != null)
            {
                ephemerisDeleteButton.Enabled = !jobRunning && entries.Count > 0;
            }
        }

        private void SelectEphemerisInCombo(string directory)
        {
            int sel = -1;
            if (!string.IsNullOrEmpty(directory))
            {
                for (int i = 0; i < ephemerisEntries.Count; i++)
                {
                    if (SamePath(ephemerisEntries[i].Directory, directory))
                    {
                        sel = i;
                        break;
                    }
                }
            }

            ephemerisListUpdating = true;
            try
            {
                ephemerisCombo.SelectedIndex = sel;
            }
            finally
            {
                ephemerisListUpdating = false;
            }
        }

        private void OnEphemerisSelected()
        {
            if (ephemerisListUpdating) return;
            int idx = ephemerisCombo.SelectedIndex;
            if (idx < 0 || idx >= ephemerisEntries.Count) return;
            EphemerisEntry entry = ephemerisEntries[idx];
            if (jobRunning)
            {
                AddLog("Дождитесь окончания текущей операции.");
                SelectEphemerisInCombo(loaded != null ? loaded.Directory : null);
                return;
            }

            endDateBox.Text = entry.EndLabel;
            if (loaded != null && SamePath(loaded.Directory, entry.Directory))
            {
                AddLog("Эфемерида уже загружена: " + entry.Display);
                return;
            }

            AddLog((entry.Prebaked ? "Загрузка предвычисленной эфемериды " : "Загрузка готовой эфемериды из кэша: ")
                + entry.Display + " → " + entry.Directory);
            StartLoadWorker(entry.Directory, entry.EndSeconds, entry.Prebaked);
        }

        private void OnRefreshEphemerisListClicked()
        {
            RefreshEphemerisCombo(loaded != null ? loaded.Directory : null);
            AddLog("Список готовых эфемерид обновлён: " + ephemerisEntries.Count + " шт.");
        }

        private void OnDeleteEphemerisClicked()
        {
            if (jobRunning)
            {
                AddLog("Дождитесь окончания текущей операции.");
                return;
            }

            int idx = ephemerisCombo.SelectedIndex;
            if (idx < 0 || idx >= ephemerisEntries.Count)
            {
                AddLog("Нет выбранной готовой эфемериды для удаления.");
                return;
            }

            EphemerisEntry entry = ephemerisEntries[idx];
            if (entry.Prebaked)
            {
                AddLog("Предвычисленная эфемерида лежит в StreamingAssets проекта и не удаляется: " + entry.Directory);
                MessageBox.Show(this,
                    "Предвычисленная эфемерида находится в файлах проекта:\n" + entry.Directory
                    + "\n\nОна нужна игре и предзагрузке стенда, поэтому не удаляется.",
                    "Удаление эфемериды", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string cacheRoot = DataPaths.CacheRoot;
            if (!IsInsideDirectory(entry.Directory, cacheRoot))
            {
                AddLog("Отказ удалить каталог вне кэша эфемерид: " + entry.Directory);
                return;
            }

            bool isLoaded = loaded != null && SamePath(loaded.Directory, entry.Directory);
            string sizeText = DescribeDirectory(entry.Directory);
            string question = "Удалить готовую эфемериду?\n\n" + entry.Display + "\n" + entry.Directory + "\n" + sizeText
                + "\n\nФайлы будут удалены с диска без возможности восстановления.";
            if (isLoaded)
            {
                question += "\n\nЭфемерида сейчас загружена — после удаления стенд переключится на предвычисленную эфемериду.";
            }

            DialogResult answer = MessageBox.Show(this, question, "Удаление эфемериды",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes)
            {
                AddLog("Удаление эфемериды отменено: " + entry.Display);
                return;
            }

            if (isLoaded)
            {
                EphemerisEntry prebaked = FindPrebakedEntry();
                if (prebaked == null)
                {
                    AddLog("Не удалось удалить загруженную эфемериду: нет предвычисленной для переключения.");
                    MessageBox.Show(this,
                        "Сейчас загружена именно эта эфемерида, а предвычисленной эфемериды для переключения нет.\n"
                        + "Сначала загрузите или сгенерируйте другую эфемериду, затем удалите эту.",
                        "Удаление эфемериды", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                // Release the baked file handles / planner state of the loaded product before
                // removing its folder, then immediately load the prebaked product so the stand
                // never stays in an empty state.
                UnloadLoadedProduct();
                TryDeleteDirectory(entry, sizeText);
                RefreshEphemerisCombo(prebaked.Directory);
                AddLog("Загрузка предвычисленной эфемериды после удаления: " + prebaked.Display);
                StartLoadWorker(prebaked.Directory, prebaked.EndSeconds, true);
                return;
            }

            if (TryDeleteDirectory(entry, sizeText))
            {
                RefreshEphemerisCombo(loaded != null ? loaded.Directory : null);
            }
        }

        private EphemerisEntry FindPrebakedEntry()
        {
            for (int i = 0; i < ephemerisEntries.Count; i++)
            {
                if (ephemerisEntries[i].Prebaked)
                {
                    return ephemerisEntries[i];
                }
            }

            return BuildEphemerisEntry(DataPaths.PrebakedDirectory, true);
        }

        private void UnloadLoadedProduct()
        {
            DisposeSystem();
            loaded = null;
            loadedInfo = null;
            verification = null;
            comparison = null;
            spanSeconds = 0d;
            currentSeconds = 0d;
            playing = false;
            UpdatePlayButton();
            StopParkingPlayback();
            statusMain.Text = "эфемериды не загружены";
        }

        private static bool IsInsideDirectory(string path, string root)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(root)) return false;
            string fullPath = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(fullPath, fullRoot, StringComparison.OrdinalIgnoreCase);
        }

        private static string DescribeDirectory(string dir)
        {
            try
            {
                long bytes = 0L;
                int files = 0;
                foreach (string file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        bytes += new FileInfo(file).Length;
                        files++;
                    }
                    catch
                    {
                        // A locked/vanished file still counts toward the listing; size stays best-effort.
                    }
                }

                return files + " файлов · " + (bytes / 1048576d).ToString("F2", CultureInfo.InvariantCulture) + " МБ";
            }
            catch
            {
                return "размер неизвестен";
            }
        }

        private bool TryDeleteDirectory(EphemerisEntry entry, string sizeText)
        {
            try
            {
                Directory.Delete(entry.Directory, true);
                AddLog("Эфемерида удалена: " + entry.Display + " · " + sizeText + " · " + entry.Directory);
                return true;
            }
            catch (Exception ex)
            {
                AddLog("ОШИБКА удаления эфемериды " + entry.Display + ": " + ex.Message);
                MessageBox.Show(this,
                    "Не удалось удалить эфемериду:\n" + entry.Directory + "\n\n" + ex.Message,
                    "Удаление эфемериды", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
        }

        private void SelectEphemerisForSmoke(string spec)
        {
            int idx = -1;
            for (int i = 0; i < ephemerisEntries.Count; i++)
            {
                EphemerisEntry e = ephemerisEntries[i];
                string key = Path.GetFileName(e.Directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (string.Equals(key, spec, StringComparison.OrdinalIgnoreCase)
                    || SamePath(e.Directory, spec)
                    || string.Equals(e.EndLabel, spec, StringComparison.OrdinalIgnoreCase)
                    || e.Display.IndexOf(spec, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    idx = i;
                    break;
                }
            }

            if (idx >= 0)
            {
                ephemerisCombo.SelectedIndex = idx;
                Application.DoEvents();
            }
            else
            {
                AddLog("SMOKE: готовая эфемерида «" + spec + "» не найдена в списке (" + ephemerisEntries.Count + ").");
            }
        }

        private string FormatEphemerisListForSmoke()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < ephemerisEntries.Count; i++)
            {
                if (i > 0) sb.Append(" | ");
                sb.Append(ephemerisEntries[i].Display);
            }

            return sb.ToString();
        }

        private void StartDefaultLoad()
        {
            if (dataset == null) return;
            string prebaked = DataPaths.PrebakedDirectory;
            if (File.Exists(Path.Combine(prebaked, "manifest.txt")))
            {
                if (GravityStandTime.TryParseUtc(DataPaths.DefaultEndIso, out double utcJd))
                {
                    double endSeconds = clock.UtcJdToSeconds(utcJd);
                    AddLog("Загрузка предвычисленной эфемериды 1970-01-01 → 1990-01-01 из StreamingAssets…");
                    StartLoadWorker(prebaked, endSeconds, true);
                    return;
                }
            }

            AddLog("Предвычисленной эфемериды по умолчанию нет — выберите дату и нажмите «Сгенерировать эфемериды».");
            progressLabel.Text = "ожидание генерации";
            progressBar.Value = 0;
        }

        // ------------------------------------------------------------ background jobs

        private void StartLoadWorker(string directory, double endSeconds, bool prebaked)
        {
            if (jobRunning) { AddLog("Дождитесь окончания текущей операции."); return; }
            jobRunning = true;
            workerDone = false;
            workerOutcome = null;
            workerWasLoadOnly = true;
            cancelRequested = false;
            jobStart = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
            lastProgressValue = -1d;
            lastProgressChangeTime = 0d;
            SetWorkerProgress(0d, "загрузка эфемерид…");

            SetJobUi(true);
            progressBar.Value = 50;
            progressLabel.Text = "загрузка эфемерид в память…";
            statusMain.Text = "загрузка эфемерид…";
            string dirCopy = directory;
            double expected = endSeconds;
            workerThread = new Thread(() =>
            {
                var outcome = new WorkerOutcome();
                try
                {
                    GravityStandBakeInfo info = GravityStandEphemerisService.TryReadMeta(dirCopy);
                    GravityStandEphemerisService.LoadedEphemeris loadedResult = GravityStandEphemerisService.Load(
                        dataset, dirCopy, expected, msg => EnqueueWorkerLog(msg));
                    if (info == null)
                    {
                        info = new GravityStandBakeInfo
                        {
                            startUtc = dataset.epochUtc,
                            endUtc = clock.FormatIsoUtc(expected),
                            spanSeconds = expected,
                            spanYears = expected / (365d * 86400d),
                            bodyCount = loadedResult.BodyCount,
                            segmentCount = loadedResult.SegmentCount,
                            bytes = loadedResult.Bytes,
                            directory = dirCopy
                        };
                    }
                    else
                    {
                        info.directory = dirCopy;
                        info.spanSeconds = expected > 0d ? expected : info.spanSeconds;
                        info.spanYears = info.spanSeconds / (365d * 86400d);
                    }

                    GravityStandVerificationSummary verifyResult = GravityStandEphemerisService.Verify(dataset, loadedResult.System, info.spanSeconds);
                    outcome.Info = info;
                    outcome.Loaded = loadedResult;
                    outcome.Verify = verifyResult;
                    SetWorkerProgress(1d, prebaked ? "предвычислено" : "из кэша");
                }
                catch (Exception ex)
                {
                    outcome.Error = ex.GetType().Name + ": " + ex.Message;
                    EnqueueWorkerLog("ОШИБКА загрузки эфемерид: " + ex.Message);
                }
                finally
                {
                    workerOutcome = outcome;
                    workerDone = true;
                }
            }) { IsBackground = true, Name = "GravityStandLoad", Priority = ThreadPriority.BelowNormal };
            workerThread.Start();
        }

        private void StartBakeWorker(string directory, double endSeconds)
        {
            if (jobRunning) { AddLog("Операция уже выполняется."); return; }
            jobRunning = true;
            workerDone = false;
            workerOutcome = null;
            workerWasLoadOnly = false;
            cancelRequested = false;
            jobStart = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
            lastProgressValue = -1d;
            lastProgressChangeTime = 0d;
            SetWorkerProgress(0d, "старт…");

            SetJobUi(true);
            progressBar.Value = 0;
            progressLabel.Text = "старт выпечки…";
            statusMain.Text = "генерация эфемерид…";
            string dirCopy = directory;
            double endCopy = endSeconds;
            AddLog("Старт выпечки эфемерид до " + clock.FormatUtc(endCopy) + " UTC → " + dirCopy);
            var settings = new GravityStandBakeSettings();
            AddLog("Параметры: " + settings.Describe());
            if (settings.useDe441Perturbers)
            {
                try
                {
                    De441PerturberSet ps = De441PerturberSet.Load(DataPaths.PerturberPath);
                    AddLog(string.Format(CultureInfo.InvariantCulture,
                        "Скрытый слой DE441: {0} малых тел, суммарная GM = {1:E6} м³/с² (в список 100 тел не входит).",
                        ps.Count, ps.TotalGmM3S2));
                }
                catch (Exception ex)
                {
                    AddLog("ОШИБКА загрузки слоя DE441: " + ex.Message);
                }
            }

            string perturberPath = DataPaths.PerturberPath;
            workerThread = new Thread(() =>
            {
                var outcome = new WorkerOutcome();
                try
                {
                    GravityStandBakeInfo info = GravityStandEphemerisService.Bake(
                        dataset, endCopy, dirCopy, settings,
                        (progress, message) => SetWorkerProgress(progress, message),
                        () => cancelRequested,
                        perturberPath);
                    outcome.Info = info;
                    SetWorkerProgress(0.97d, "загрузка в память…");

                    EnqueueWorkerLog("Выпечка завершена за " + info.bakeSeconds.ToString("F1", CultureInfo.InvariantCulture) + " с; загрузка в память…");
                    GravityStandEphemerisService.LoadedEphemeris loadedResult = GravityStandEphemerisService.Load(
                        dataset, dirCopy, info.spanSeconds, msg => EnqueueWorkerLog(msg));
                    GravityStandVerificationSummary verifyResult = GravityStandEphemerisService.Verify(dataset, loadedResult.System, info.spanSeconds);
                    outcome.Loaded = loadedResult;
                    outcome.Verify = verifyResult;
                    SetWorkerProgress(1d, "готово");
                }
                catch (OperationCanceledException)
                {
                    outcome.Error = "ОТМЕНЕНО";
                    EnqueueWorkerLog("Выпечка эфемерид отменена пользователем.");
                }
                catch (Exception ex)
                {
                    outcome.Error = ex.GetType().Name + ": " + ex.Message;
                    EnqueueWorkerLog("ОШИБКА выпечки: " + ex.Message);
                }
                finally
                {
                    workerOutcome = outcome;
                    workerDone = true;
                }
            }) { IsBackground = true, Name = "GravityStandBake", Priority = ThreadPriority.BelowNormal };
            workerThread.Start();
        }

        private void EnqueueWorkerLog(string message)
        {
            pendingLogs.Enqueue(message);
        }

        private void SetJobUi(bool running)
        {
            generateButton.Enabled = !running;
            if (compressButton != null) compressButton.Enabled = !running;
            cancelButton.Enabled = running;
            endDateBox.Enabled = !running;
            if (ephemerisCombo != null) ephemerisCombo.Enabled = !running && ephemerisEntries.Count > 0;
            if (ephemerisRefreshButton != null) ephemerisRefreshButton.Enabled = !running;
            if (ephemerisDeleteButton != null) ephemerisDeleteButton.Enabled = !running && ephemerisEntries.Count > 0;
        }

        private void OnGenerateClicked()
        {
            if (dataset == null) { AddLog("Датасет не загружен."); return; }
            if (jobRunning) { AddLog("Дождитесь завершения операции или нажмите «Отменить»."); return; }
            string text = endDateBox.Text;
            if (!GravityStandTime.TryParseUtc(text, out double utcJd))
            {
                AddLog("Не удалось разобрать дату «" + text + "». Формат: ДД.ММ.ГГГГ[ ЧЧ:ММ[:СС]] или ГГГГ-ММ-ДД[ ЧЧ:ММ[:СС]] (UTC).");
                progressLabel.Text = "некорректная дата";
                return;
            }

            double endSeconds = clock.UtcJdToSeconds(utcJd);
            if (!(endSeconds > 60d))
            {
                AddLog("Дата окончания должна быть позже эпохи 01.01.1970 00:00 UTC.");
                return;
            }

            if (endSeconds > 4000d * 365d * DaySeconds)
            {
                AddLog("Слишком большой интервал (>4000 лет).");
                return;
            }

            string prebaked = DataPaths.PrebakedDirectory;
            if (File.Exists(Path.Combine(prebaked, "manifest.txt")) && GravityStandTime.TryParseUtc(DataPaths.DefaultEndIso, out double preUtc))
            {
                double preEnd = clock.UtcJdToSeconds(preUtc);
                if (Math.Abs(preEnd - endSeconds) < 1.0d)
                {
                    AddLog("Интервал совпадает с предвычисленной эфемеридой — загружаю без пересчёта.");
                    StartLoadWorker(prebaked, preEnd, true);
                    return;
                }
            }

            string key = GravityStandEphemerisService.SpanKey(clock, endSeconds);
            string dir = Path.Combine(DataPaths.CacheRoot, key);
            string manifest = Path.Combine(dir, "manifest.txt");
            string meta = Path.Combine(dir, "meta.json");
            if (File.Exists(manifest) && File.Exists(meta))
            {
                GravityStandBakeInfo cached = GravityStandEphemerisService.TryReadMeta(dir);
                if (cached != null && Math.Abs(cached.spanSeconds - endSeconds) < 5d)
                {
                    AddLog("Найдена готовая эфемерида в кэше: " + dir);
                    StartLoadWorker(dir, endSeconds, false);
                    return;
                }
            }

            double spanYears = endSeconds / (365d * 86400d);
            AddLog("Выпечка до " + clock.FormatUtc(endSeconds) + " UTC: " + (endSeconds / 86400d).ToString("F0", CultureInfo.InvariantCulture)
                + " д (" + spanYears.ToString("F2", CultureInfo.InvariantCulture) + " лет). Ожидаемое время ~"
                + Math.Max(1d, spanYears * EstimatedBakeSecondsPerYear).ToString("F0", CultureInfo.InvariantCulture) + " с. Каталог: " + dir);
            StartBakeWorker(dir, endSeconds);
        }

        private void OnCompressClicked()
        {
            if (jobRunning) { AddLog("Дождитесь завершения текущей операции или нажмите «Отменить»."); return; }

            string initial = null;
            if (loaded != null && loadedInfo != null && !loadedInfo.compress && Directory.Exists(loaded.Directory))
            {
                initial = loaded.Directory;
            }

            using (var dialog = new EphemerisCompressionDialog(initial))
            {
                dialog.ShowDialog(this);
                RefreshEphemerisCombo(loaded != null ? loaded.Directory : null);
                string loadDir = dialog.LoadDirectory;
                if (!string.IsNullOrEmpty(loadDir))
                {
                    GravityStandBakeInfo info = GravityStandEphemerisService.TryReadMeta(loadDir);
                    double endSeconds = 0d;
                    if (info != null && !string.IsNullOrEmpty(info.endUtc) && GravityStandTime.TryParseUtc(info.endUtc, out double utcJd))
                    {
                        endSeconds = clock.UtcJdToSeconds(utcJd);
                    }
                    else if (info != null && info.spanSeconds > 0d)
                    {
                        endSeconds = info.spanSeconds;
                    }

                    if (endSeconds > 0d && File.Exists(Path.Combine(loadDir, "manifest.txt")))
                    {
                        AddLog("Загрузка сжатой эфемериды: " + loadDir + " (" + FormatCompressionTag(info) + ")");
                        StartLoadWorker(loadDir, endSeconds, false);
                    }
                    else
                    {
                        AddLog("Не удалось определить интервал сжатой эфемериды — выберите её в списке «Готовые эфемериды»: " + loadDir);
                    }
                }
            }
        }

        private void OnCancelClicked()
        {
            if (!jobRunning) return;
            cancelRequested = true;
            AddLog("Запрошена отмена — интегратор остановится на следующем шаге.");
            cancelButton.Enabled = false;
        }

        private void UiTimerTick()
        {
            DrainWorkerLogs();
            if (plannerTab != null) plannerTab.Tick();
            if (jobRunning)
            {
                double progress = GetWorkerProgress();
                string message = GetWorkerMessage();
                double elapsed = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency - jobStart;
                if (progress != lastProgressValue)
                {
                    lastProgressValue = progress;
                    lastProgressChangeTime = elapsed;
                }

                if (!workerWasLoadOnly)
                {
                    progressBar.Value = Math.Max(0, Math.Min(1000, (int)(progress * 1000d)));
                    string eta = "";
                    if (progress > 0.01d && elapsed > 1d)
                    {
                        double totalEst = elapsed / progress;
                        eta = " · осталось ~" + Math.Max(0d, totalEst - elapsed).ToString("F0", CultureInfo.InvariantCulture) + " с";
                    }

                    string waitHint = progress < 1d && elapsed - lastProgressChangeTime > 5d ? " · ожидание CPU (машина занята)" : "";
                    progressLabel.Text = "выпечка " + (progress * 100d).ToString("F1", CultureInfo.InvariantCulture) + "% · " + message + " · " + elapsed.ToString("F1", CultureInfo.InvariantCulture) + " с" + eta + waitHint;
                }
                else
                {
                    progressLabel.Text = "загрузка эфемерид в память…";
                }

                if (workerDone) FinishWorker();
            }

            if (playing && system != null && spanSeconds > 0d)
            {
                double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
                double dt = lastPlayTick > 0d ? now - lastPlayTick : 0.033d;
                lastPlayTick = now;
                if (dt <= 0d) dt = 0.033d;
                if (dt > 0.2d) dt = 0.2d;
                double next = currentSeconds + speedDaysPerSec * DaySeconds * dt;
                if (next >= spanSeconds)
                {
                    next = spanSeconds;
                    playing = false;
                    UpdatePlayButton();
                    AddLog("Достигнут конец эфемериды: " + clock.FormatUtc(spanSeconds) + " UTC.");
                }

                ApplyTime(next, false);
            }

            if (parkingPlaying && system != null && voyager != null && voyager.HasParkingOrbit)
            {
                double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
                double dt = lastParkingTick > 0d ? now - lastParkingTick : 0.033d;
                lastParkingTick = now;
                if (dt <= 0d) dt = 0.033d;
                if (dt > 0.2d) dt = 0.2d;
                Voyager2Mission.ParkingOrbitMeta po = voyager.ParkingOrbit;
                double next = currentSeconds + 60d * dt;
                if (next >= po.ManeuverSeconds)
                {
                    next = po.ManeuverSeconds;
                    parkingPlaying = false;
                    UpdateParkingPlayButton();
                    AddLog("Парковочная орбита: достигнут MES 2 (" + clock.FormatUtc(po.ManeuverSeconds) + " UTC).");
                }

                ApplyTime(next, false);
            }
        }

        private void DrainWorkerLogs()
        {
            string s;
            while (pendingLogs.TryDequeue(out s))
            {
                AddLog(s);
            }
        }

        private void FinishWorker()
        {
            jobRunning = false;
            SetJobUi(false);
            WorkerOutcome outcome = workerOutcome;
            string error = outcome != null ? outcome.Error : "Фоновая задача завершилась без результата.";
            GravityStandBakeInfo info = outcome != null ? outcome.Info : null;
            GravityStandEphemerisService.LoadedEphemeris loadedResult = outcome != null ? outcome.Loaded : null;
            GravityStandVerificationSummary verifyResult = outcome != null ? outcome.Verify : null;
            bool loadOnly = workerWasLoadOnly;

            if (!string.IsNullOrEmpty(error))
            {
                if (error == "ОТМЕНЕНО")
                {
                    progressLabel.Text = "выпечка отменена";
                    statusMain.Text = "отменено";
                }
                else
                {
                    progressLabel.Text = "ошибка: " + error;
                    statusMain.Text = "ошибка";
                    AddLog("ОШИБКА: " + error);
                    if (outcome != null)
                    {
                        MessageBox.Show(this, error, "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }

                RefreshEphemerisCombo(loaded != null ? loaded.Directory : null);
                return;
            }

            if (loadedResult == null || info == null)
            {
                AddLog("Фоновая задача завершилась без результата.");
                RefreshEphemerisCombo(loaded != null ? loaded.Directory : null);
                return;
            }

            ApplyLoadedProduct(loadedResult, info, verifyResult, loadOnly);
        }

        private void DisposeSystem()
        {
            if (plannerTab != null) plannerTab.OnSystemDisposed();
            if (system == null) return;
            foreach (OrbitingBody b in system.AllBodies)
            {
                try { b.Baked?.Dispose(); } catch { }
            }

            system = null;
        }

        private void ApplyLoadedProduct(
            GravityStandEphemerisService.LoadedEphemeris loadedResult,
            GravityStandBakeInfo info,
            GravityStandVerificationSummary verifyResult,
            bool loadOnly)
        {
            DisposeSystem();
            loaded = loadedResult;
            loadedInfo = info;
            system = loadedResult.System;
            verification = verifyResult;
            spanSeconds = info.spanSeconds > 0d ? info.spanSeconds : loadedResult.SpanSeconds;
            endDateBox.Text = clock.SecondsToUtcDateTime(spanSeconds).ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.InvariantCulture);
            RefreshEphemerisCombo(loadedResult.Directory);
            currentSeconds = 0d;
            playing = false;
            UpdatePlayButton();
            lastListUpdate = -10d;
            progressBar.Value = 1000;
            progressLabel.Text = (loadOnly ? "загружено" : "готово") + " · " + spanSeconds.ToString("N0", CultureInfo.InvariantCulture)
                + " TDB с · " + loadedResult.SegmentCount.ToString("N0", CultureInfo.InvariantCulture) + " сегментов · "
                + (loadedResult.Bytes / 1048576d).ToString("F2", CultureInfo.InvariantCulture) + " МБ"
                + (info.bakeSeconds > 0d ? " · выпечка " + info.bakeSeconds.ToString("F1", CultureInfo.InvariantCulture) + " с" : "");
            statusMain.Text = "загружено: " + info.endUtc + " · " + loadedResult.BodyCount + " тел · "
                + (loadedResult.InMemory ? "коэффициенты в RAM" : "файлы");
            statusRight.Text = "DOP853 · шаг 900 с · " + (info.useEih1Pn ? "1PN EIH" : "1PN Солнце") + " · J2/J4/J6 · DE441" +
                (info.perturberCount > 0 ? "(" + info.perturberCount + ")" : "") + " · " + FormatCompressionTag(info);
            Text = "Gravity Stand — Солнечная система · 100 тел · " + dataset.epochUtc + " → " + info.endUtc;

            map.SetSystem(dataset, loadedResult.Build, system, spanSeconds);
            map.SetSelected(selectedIndex);
            map.SetVoyagerMission(voyager);
            map.ShowVoyager = voyager != null && voyagerOverlayEnabled;
            UpdateVoyagerToggleButton();
            plannerOverlayEnabled = true;
            UpdatePlannerToggleButton();
            BuildComparison();
            ApplyTime(0d, true);
            SelectBody(selectedIndex, false);
            bodiesList.Enabled = true;
            if (plannerTab != null) plannerTab.OnSystemLoaded(system, clock, spanSeconds);

            AddLog("Эфемериды активны: " + loadedResult.BodyCount + " тел, " + loadedResult.SegmentCount + " сегментов, "
                + (loadedResult.Bytes / 1048576d).ToString("F2", CultureInfo.InvariantCulture) + " МБ; формат "
                + FormatCompressionTag(info) + "; интервал "
                + dataset.epochUtc + " → " + info.endUtc + " (" + info.spanYears.ToString("F3", CultureInfo.InvariantCulture) + " лет).");
            if (!string.IsNullOrEmpty(info.settingsDescription))
            {
                AddLog("Модель: " + info.settingsDescription);
            }
            if (verifyResult != null)
            {
                AddLog("Старт t=0: макс Δ = " + verifyResult.initialMaxBodyMeters.ToString("F2", CultureInfo.InvariantCulture)
                    + " м (" + verifyResult.initialWorstBody + "). Сверка с JPL Horizons: макс. ошибка барицентра = "
                    + verifyResult.worstBaryKm.ToString("F2", CultureInfo.InvariantCulture) + " км (" + verifyResult.worstBaryEpoch + ").");
            }

            if (comparison != null)
            {
                AddLog("Сравнение NASA DE441: эпох в интервале — " + comparison.Epochs.Count + " (сетка 1970–2050, шаг 1 год). Подробности на вкладке «Сравнение NASA».");
            }

            productReady.TrySetResult(true);
        }

        private void BuildComparison()
        {
            comparison = null;
            comparisonNearestEpoch = -1;
            if (dataset == null || system == null || nasaReference == null)
            {
                RefreshComparisonView();
                return;
            }

            try
            {
                comparison = GravityStandNasaComparison.Compute(dataset, system, nasaReference, spanSeconds, clock);
            }
            catch (Exception ex)
            {
                AddLog("Ошибка сравнения NASA: " + ex.Message);
                comparison = null;
            }

            RefreshComparisonView();
        }

        private GravityStandNasaComparisonEpoch FindNearestComparisonEpoch()
        {
            if (comparison == null || comparison.Epochs.Count == 0) return null;
            GravityStandNasaComparisonEpoch best = comparison.Epochs[0];
            double bestD = Math.Abs(best.SecondsFromEpoch - currentSeconds);
            for (int i = 1; i < comparison.Epochs.Count; i++)
            {
                GravityStandNasaComparisonEpoch e = comparison.Epochs[i];
                double d = Math.Abs(e.SecondsFromEpoch - currentSeconds);
                if (d < bestD)
                {
                    bestD = d;
                    best = e;
                }
            }

            return best;
        }

        private static string Cell(double v)
        {
            if (double.IsNaN(v)) return "—";
            if (v == 0d) return "0";
            if (v >= 1000d) return v.ToString("E2", CultureInfo.InvariantCulture);
            if (v >= 10d) return v.ToString("F2", CultureInfo.InvariantCulture);
            if (v >= 1d) return v.ToString("F3", CultureInfo.InvariantCulture);
            if (v >= 0.001d) return v.ToString("F4", CultureInfo.InvariantCulture);
            return v.ToString("0.0E+0", CultureInfo.InvariantCulture);
        }

        private string BuildComparisonSummaryText(GravityStandNasaComparisonEpoch near)
        {
            if (comparison == null) return "";
            int sel = Math.Max(0, Math.Min(comparisonCombo.Items.Count - 1, comparisonObjectIndex));
            bool bary = sel <= 0;
            if (bary)
            {
                double[] maxV = new double[5];
                foreach (GravityStandNasaComparisonEpoch e in comparison.Epochs)
                {
                    for (int k = 0; k < 5; k++)
                    {
                        double v = e.BaryPosKm[k];
                        if (!double.IsNaN(v) && v > maxV[k]) maxV[k] = v;
                    }
                }

                var sb = new StringBuilder();
                sb.Append("Барицентры систем · эпох NASA: ").Append(comparison.Epochs.Count)
                    .Append("\nΔr, км (макс): Земля ").Append(ShortKm(maxV[0])).Append(" · Юпитер ").Append(ShortKm(maxV[1]))
                    .Append(" · Сатурн ").Append(ShortKm(maxV[2])).Append(" · Уран ").Append(ShortKm(maxV[3]))
                    .Append(" · Нептун ").Append(ShortKm(maxV[4]));

                return sb.ToString();
            }

            int bodyIdx = sel - 1;
            if (bodyIdx < 0 || bodyIdx >= dataset.Count) return "";
            SolarBodyRecord rec = dataset.bodies[bodyIdx];
            double maxPos = 0d, maxVel = 0d;
            string maxPosDate = "", maxVelDate = "";
            foreach (GravityStandNasaComparisonEpoch e in comparison.Epochs)
            {
                double p = e.BodyPosKm[bodyIdx];
                double v = e.BodyVelMps[bodyIdx];
                if (p > maxPos) { maxPos = p; maxPosDate = e.UtcDate; }
                if (v > maxVel) { maxVel = v; maxVelDate = e.UtcDate; }
            }

            var sb2 = new StringBuilder();
            sb2.Append("«").Append(rec.name).Append("» (").Append(MapPanel.KindLabel(rec.kind)).Append(") · эпох NASA: ").Append(comparison.Epochs.Count);
            if (near != null)
            {
                sb2.Append("\nмакс. Δr = ").Append(FmtKm(maxPos)).Append(" (").Append(maxPosDate)
                    .Append(") · макс. Δv = ").Append(maxVel >= 100d ? maxVel.ToString("F1", CultureInfo.InvariantCulture) + " км/с" : maxVel.ToString("F2", CultureInfo.InvariantCulture) + " м/с")
                    .Append(" (").Append(maxVelDate).Append(")");
            }

            return sb2.ToString();
        }

        private void InitComparisonSplit()
        {
            if (comparisonSplitInit || comparisonSplit == null || comparisonSplit.IsDisposed) return;
            int h = comparisonSplit.Height;
            if (h < 120) return;
            comparisonSplitInit = true;
            int stateH = Math.Max(180, Math.Min(250, h * 55 / 100));
            int dist = h - stateH - comparisonSplit.SplitterWidth;
            if (dist < 80) dist = 80;
            comparisonSplit.SplitterDistance = dist;
        }

        private static string FormatErrorKm(double km)
        {
            if (double.IsNaN(km)) return "—";
            double a = Math.Abs(km);
            if (a < 1e-3d) return (km * 1e6d).ToString("F1", CultureInfo.InvariantCulture) + " мм";
            if (a < 1d) return (km * 1000d).ToString("F1", CultureInfo.InvariantCulture) + " м";
            return km.ToString("F3", CultureInfo.InvariantCulture) + " км";
        }

        private static string FormatErrorMps(double mps)
        {
            if (double.IsNaN(mps)) return "—";
            double a = Math.Abs(mps);
            if (a < 1d) return (mps * 1000d).ToString("F1", CultureInfo.InvariantCulture) + " мм/с";
            return mps.ToString("F3", CultureInfo.InvariantCulture) + " м/с";
        }

        private static void AppendComponentRow(StringBuilder sb, string label, double model, double reference)
        {
            double d = model - reference;
            sb.Append(label.PadRight(9))
                .Append(model.ToString("F3", CultureInfo.InvariantCulture).PadLeft(18)).Append("  ")
                .Append(reference.ToString("F3", CultureInfo.InvariantCulture).PadLeft(18)).Append("  ")
                .AppendLine(d.ToString("+0.000;-0.000;0.000", CultureInfo.InvariantCulture).PadLeft(15));
        }

        private static void AppendStateBlock(StringBuilder sb, string title, Vector3d modelPos, Vector3d modelVel,
            Vector3d refPos, Vector3d refVel, bool radialKm)
        {
            sb.AppendLine(title);
            sb.Append("         ")
                .Append("Модель".PadLeft(18)).Append("  ")
                .Append("NASA DE441".PadLeft(18)).Append("  ")
                .AppendLine("Δ (мод−NASA)".PadLeft(15));

            AppendComponentRow(sb, "x, км", modelPos.X / 1000d, refPos.X / 1000d);
            AppendComponentRow(sb, "y, км", modelPos.Y / 1000d, refPos.Y / 1000d);
            AppendComponentRow(sb, "z, км", modelPos.Z / 1000d, refPos.Z / 1000d);
            AppendComponentRow(sb, "vx, м/с", modelVel.X, refVel.X);
            AppendComponentRow(sb, "vy, м/с", modelVel.Y, refVel.Y);
            AppendComponentRow(sb, "vz, м/с", modelVel.Z, refVel.Z);

            double rModel, rRef;
            string rFmt, rLabel;
            if (radialKm)
            {
                rModel = modelPos.Magnitude / 1000d;
                rRef = refPos.Magnitude / 1000d;
                rFmt = "F3";
                rLabel = "r, км";
            }
            else
            {
                rModel = modelPos.Magnitude / AuMeters;
                rRef = refPos.Magnitude / AuMeters;
                rFmt = "F10";
                rLabel = "r, а.е.";
            }

            string dr = "Δr = " + FormatErrorKm((modelPos - refPos).Magnitude / 1000d);
            string dv = "Δv = " + FormatErrorMps((modelVel - refVel).Magnitude);
            sb.Append(rLabel.PadRight(9))
                .Append(rModel.ToString(rFmt, CultureInfo.InvariantCulture).PadLeft(18)).Append("  ")
                .Append(rRef.ToString(rFmt, CultureInfo.InvariantCulture).PadLeft(18)).Append("  ")
                .AppendLine(dr.PadLeft(15));
            sb.Append("v, км/с".PadRight(9))
                .Append((modelVel.Magnitude / 1000d).ToString("F6", CultureInfo.InvariantCulture).PadLeft(18)).Append("  ")
                .Append((refVel.Magnitude / 1000d).ToString("F6", CultureInfo.InvariantCulture).PadLeft(18)).Append("  ")
                .AppendLine(dv.PadLeft(15));
        }

        private string BuildComparisonStateText(GravityStandNasaComparisonEpoch near)
        {
            if (comparison == null || dataset == null || near == null) return "";
            int sel = Math.Max(0, Math.Min(comparisonCombo.Items.Count - 1, comparisonObjectIndex));
            var sb = new StringBuilder();
            sb.Append("Ближайшая эпоха NASA ").Append(near.UtcDate).Append(" 00:00 UTC · t = ")
                .Append(near.Years.ToString("F2", CultureInfo.InvariantCulture)).AppendLine(" лет от эпохи");
            if (sel == 0)
            {
                sb.AppendLine("Барицентры систем (Σ GM·r / Σ GM), гелиоцентрически J2000:");
                sb.Append("система ").Append("r мод., а.е.".PadLeft(13)).Append("  ")
                    .Append("r NASA, а.е.".PadLeft(13)).Append("  ")
                    .Append("Δr".PadLeft(13)).Append("  ")
                    .AppendLine("Δv".PadLeft(13));
                for (int k = 0; k < 5 && near.BaryModelPos != null && k < near.BaryModelPos.Length; k++)
                {
                    double rm = near.BaryModelPos[k].Magnitude / AuMeters;
                    double rr = near.BaryRefPos[k].Magnitude / AuMeters;
                    sb.Append(GravityStandNasaComparison.BaryNames[k].PadRight(8))
                        .Append(rm.ToString("F8", CultureInfo.InvariantCulture).PadLeft(13)).Append("  ")
                        .Append(rr.ToString("F8", CultureInfo.InvariantCulture).PadLeft(13)).Append("  ")
                        .Append(FormatErrorKm(near.BaryPosKm[k]).PadLeft(13)).Append("  ")
                        .AppendLine(FormatErrorMps(near.BaryVelMps[k]).PadLeft(13));
                }

                return sb.ToString().TrimEnd();
            }

            int bodyIdx = sel - 1;
            SolarBodyRecord rec = dataset.bodies[bodyIdx];
            if (near.ModelPos == null || near.RefPos == null || bodyIdx >= near.ModelPos.Length) return sb.ToString().TrimEnd();
            AppendStateBlock(sb, "Гелиоцентрически, эклиптика J2000:",
                near.ModelPos[bodyIdx], near.ModelVel[bodyIdx], near.RefPos[bodyIdx], near.RefVel[bodyIdx], false);

            int pidx = rec.parentIndex;
            if (pidx >= 0 && pidx < dataset.Count && pidx < near.ModelPos.Length && dataset.bodies[pidx].parentIndex >= 0)
            {
                Vector3d mPos = near.ModelPos[bodyIdx] - near.ModelPos[pidx];
                Vector3d mVel = near.ModelVel[bodyIdx] - near.ModelVel[pidx];
                Vector3d rPos = near.RefPos[bodyIdx] - near.RefPos[pidx];
                Vector3d rVel = near.RefVel[bodyIdx] - near.RefVel[pidx];
                AppendStateBlock(sb, "Относительно «" + dataset.bodies[pidx].name + "» (планетоцентрически):",
                    mPos, mVel, rPos, rVel, true);
            }

            return sb.ToString().TrimEnd();
        }

        private void UpdateComparisonState(GravityStandNasaComparisonEpoch near)
        {
            if (comparisonStateBox == null || comparisonStateBox.IsDisposed) return;
            string text = near != null ? BuildComparisonStateText(near) : "";
            if (comparisonStateBox.Text != text) comparisonStateBox.Text = text;
        }

        private void RefreshComparisonView()
        {
            if (comparisonList == null || comparisonPlot == null) return;
            comparisonList.BeginUpdate();
            comparisonList.Items.Clear();
            comparisonList.Columns.Clear();
            comparisonList.EndUpdate();

            if (comparison == null || nasaReference == null)
            {
                comparisonSummary.Text = "Сравнение с NASA/JPL DE441 недоступно (нет эталона или эфемерид).";
                comparisonPlot.SetData(1d, 0d, new double[0], new List<ComparisonSeries>());
                UpdateComparisonState(null);
                return;
            }

            if (comparison.Epochs.Count == 0)
            {
                comparisonSummary.Text = "В загруженном интервале нет эпох эталона NASA (сетка 1970–2050, шаг 1 год).\n"
                    + "Сгенерируйте эфемериды, пересекающиеся с этим диапазоном.";
                comparisonPlot.SetData(Math.Max(1d, spanSeconds), currentSeconds, new double[0], new List<ComparisonSeries>());
                UpdateComparisonState(null);
                return;
            }

            int sel = Math.Max(0, Math.Min(comparisonCombo.Items.Count - 1, comparisonObjectIndex));
            bool bary = sel <= 0;
            bool modeChanged = bary != comparisonListBary;
            comparisonListBary = bary;
            if (modeChanged && comparisonSorter != null) comparisonSorter.Reset(0, true);
            int bodyIdx = sel - 1;
            int count = comparison.Epochs.Count;
            var times = new double[count];
            var seriesList = new List<ComparisonSeries>();

            comparisonList.BeginUpdate();
            comparisonList.Columns.Clear();
            if (bary)
            {
                string[] names = { "Земля", "Юп", "Сат", "Уран", "Неп" };
                Color[] colors =
                {
                    Color.FromArgb(0, 114, 189), Color.FromArgb(217, 83, 25), Color.FromArgb(237, 177, 32),
                    Color.FromArgb(126, 47, 142), Color.FromArgb(119, 172, 48)
                };
                comparisonList.Columns.Add("Дата", 80);
                comparisonList.Columns.Add("лет", 48);
                for (int k = 0; k < 5; k++) comparisonList.Columns.Add(names[k], 66);
                for (int k = 0; k < 5; k++)
                {
                    var vals = new double[count];
                    for (int i = 0; i < count; i++)
                    {
                        vals[i] = comparison.Epochs[i].BaryPosKm[k];
                        times[i] = comparison.Epochs[i].SecondsFromEpoch;
                    }

                    seriesList.Add(new ComparisonSeries { Name = GravityStandNasaComparison.BaryNames[k], Color = colors[k], ValuesKm = vals });
                }

                for (int i = 0; i < count; i++)
                {
                    GravityStandNasaComparisonEpoch e = comparison.Epochs[i];
                    var item = new ListViewItem(e.UtcDate);
                    item.SubItems.Add(e.Years.ToString("F2", CultureInfo.InvariantCulture));
                    for (int k = 0; k < 5; k++) item.SubItems.Add(Cell(e.BaryPosKm[k]));
                    item.Tag = e.SecondsFromEpoch;
                    comparisonList.Items.Add(item);
                }
            }
            else if (bodyIdx >= 0 && bodyIdx < dataset.Count)
            {
                SolarBodyRecord rec = dataset.bodies[bodyIdx];
                comparisonList.Columns.Add("Дата", 88);
                comparisonList.Columns.Add("лет", 52);
                comparisonList.Columns.Add("Δr, км", 96);
                comparisonList.Columns.Add("Δv, м/с", 96);
                comparisonList.Columns.Add("Δr/r", 78);
                var vals = new double[count];
                for (int i = 0; i < count; i++)
                {
                    GravityStandNasaComparisonEpoch e = comparison.Epochs[i];
                    times[i] = e.SecondsFromEpoch;
                    vals[i] = e.BodyPosKm[bodyIdx];
                    nasaReference.GetHeliocentric(e.EpochIndex, bodyIdx, out Vector3d refP, out _);
                    double refRadius = refP.Magnitude;
                    double rel = refRadius > 0d ? e.BodyPosKm[bodyIdx] * 1000d / refRadius : 0d;
                    var item = new ListViewItem(e.UtcDate);
                    item.SubItems.Add(e.Years.ToString("F2", CultureInfo.InvariantCulture));
                    item.SubItems.Add(Cell(e.BodyPosKm[bodyIdx]));
                    item.SubItems.Add(Cell(e.BodyVelMps[bodyIdx]));
                    item.SubItems.Add(rel.ToString("E2", CultureInfo.InvariantCulture));
                    item.Tag = e.SecondsFromEpoch;
                    comparisonList.Items.Add(item);
                }

                seriesList.Add(new ComparisonSeries
                {
                    Name = rec.name + " · Δr, км",
                    Color = Color.FromArgb(0, 114, 189),
                    ValuesKm = vals
                });
            }

            comparisonList.EndUpdate();
            comparisonSorter?.ApplyCurrent();
            comparisonPlot.SetData(Math.Max(1d, spanSeconds), currentSeconds, times, seriesList);
            GravityStandNasaComparisonEpoch near = FindNearestComparisonEpoch();
            comparisonSummary.Text = BuildComparisonSummaryText(near);
            comparisonNearestEpoch = near != null ? near.EpochIndex : -1;
            UpdateComparisonState(near);
        }

        private void UpdateComparisonCursor()
        {
            if (comparison == null || comparison.Epochs.Count == 0 || comparisonPlot == null) return;
            comparisonPlot.SetCurrent(currentSeconds);
            GravityStandNasaComparisonEpoch near = FindNearestComparisonEpoch();
            if (near != null)
            {
                comparisonSummary.Text = BuildComparisonSummaryText(near);
                if (near.EpochIndex != comparisonNearestEpoch)
                {
                    comparisonNearestEpoch = near.EpochIndex;
                    UpdateComparisonState(near);
                    for (int i = 0; i < comparisonList.Items.Count; i++)
                    {
                        if (comparisonList.Items[i].Tag is double t && Math.Abs(t - near.SecondsFromEpoch) < 1e-6d)
                        {
                            comparisonList.SelectedIndices.Clear();
                            comparisonList.SelectedIndices.Add(i);
                            break;
                        }
                    }
                }
            }
        }

        private void ExportComparisonCsv()
        {
            if (comparison == null || comparison.Epochs.Count == 0)
            {
                MessageBox.Show(this, "Нет данных сравнения (загрузите эфемериды в диапазоне 1970–2050).", "CSV", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            int sel = Math.Max(0, Math.Min(comparisonCombo.Items.Count - 1, comparisonObjectIndex));
            bool bary = sel <= 0;
            string defaultName = bary ? "nasa_comparison_barycentres.csv" : ("nasa_comparison_" + dataset.bodies[Math.Max(0, sel - 1)].name.Replace(' ', '_').Replace('|', '_') + ".csv");
            string path;
            using (var dlg = new SaveFileDialog
            {
                Filter = "CSV (*.csv)|*.csv",
                FileName = defaultName,
                InitialDirectory = DataPaths.LogDirectory,
                Title = "Сохранить сравнение с NASA"
            })
            {
                try { Directory.CreateDirectory(DataPaths.LogDirectory); } catch { }
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                path = dlg.FileName;
            }

            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("# Gravity Stand: сравнение модели с NASA/JPL Horizons DE441");
                sb.AppendLine("# Эпоха: " + dataset.epochUtc + "; эфемериды: " + (loaded != null ? loaded.Directory : ""));
                sb.AppendLine("# Создано: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                if (bary)
                {
                    sb.AppendLine("utc,years_after_epoch,earth_bary_km,jupiter_bary_km,saturn_bary_km,uranus_bary_km,neptune_bary_km,earth_bary_mps,jupiter_bary_mps,saturn_bary_mps,uranus_bary_mps,neptune_bary_mps");
                    foreach (GravityStandNasaComparisonEpoch e in comparison.Epochs)
                    {
                        sb.AppendLine(string.Join(",", new[]
                        {
                            e.UtcDate, e.Years.ToString("R", CultureInfo.InvariantCulture),
                            e.BaryPosKm[0].ToString("R", CultureInfo.InvariantCulture), e.BaryPosKm[1].ToString("R", CultureInfo.InvariantCulture),
                            e.BaryPosKm[2].ToString("R", CultureInfo.InvariantCulture), e.BaryPosKm[3].ToString("R", CultureInfo.InvariantCulture),
                            e.BaryPosKm[4].ToString("R", CultureInfo.InvariantCulture),
                            e.BaryVelMps[0].ToString("R", CultureInfo.InvariantCulture), e.BaryVelMps[1].ToString("R", CultureInfo.InvariantCulture),
                            e.BaryVelMps[2].ToString("R", CultureInfo.InvariantCulture), e.BaryVelMps[3].ToString("R", CultureInfo.InvariantCulture),
                            e.BaryVelMps[4].ToString("R", CultureInfo.InvariantCulture)
                        }));
                    }
                }
                else
                {
                    int idx = Math.Max(0, sel - 1);
                    sb.AppendLine("utc,years_after_epoch,pos_error_km,vel_error_mps,model_x_km,model_y_km,model_z_km,model_vx_mps,model_vy_mps,model_vz_mps,nasa_x_km,nasa_y_km,nasa_z_km,nasa_vx_mps,nasa_vy_mps,nasa_vz_mps");
                    foreach (GravityStandNasaComparisonEpoch e in comparison.Epochs)
                    {
                        Vector3d mp = e.ModelPos != null ? e.ModelPos[idx] : Vector3d.Zero;
                        Vector3d mv = e.ModelVel != null ? e.ModelVel[idx] : Vector3d.Zero;
                        Vector3d rp = e.RefPos != null ? e.RefPos[idx] : Vector3d.Zero;
                        Vector3d rv = e.RefVel != null ? e.RefVel[idx] : Vector3d.Zero;
                        sb.AppendLine(string.Join(",", new[]
                        {
                            e.UtcDate,
                            e.Years.ToString("R", CultureInfo.InvariantCulture),
                            e.BodyPosKm[idx].ToString("R", CultureInfo.InvariantCulture),
                            e.BodyVelMps[idx].ToString("R", CultureInfo.InvariantCulture),
                            (mp.X / 1000d).ToString("R", CultureInfo.InvariantCulture), (mp.Y / 1000d).ToString("R", CultureInfo.InvariantCulture),
                            (mp.Z / 1000d).ToString("R", CultureInfo.InvariantCulture),
                            mv.X.ToString("R", CultureInfo.InvariantCulture), mv.Y.ToString("R", CultureInfo.InvariantCulture),
                            mv.Z.ToString("R", CultureInfo.InvariantCulture),
                            (rp.X / 1000d).ToString("R", CultureInfo.InvariantCulture), (rp.Y / 1000d).ToString("R", CultureInfo.InvariantCulture),
                            (rp.Z / 1000d).ToString("R", CultureInfo.InvariantCulture),
                            rv.X.ToString("R", CultureInfo.InvariantCulture), rv.Y.ToString("R", CultureInfo.InvariantCulture),
                            rv.Z.ToString("R", CultureInfo.InvariantCulture)
                        }));
                    }
                }

                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
                AddLog("CSV сравнения с NASA сохранён: " + path);
                MessageBox.Show(this, "Сохранено:\n" + path, "CSV", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                AddLog("Не удалось сохранить CSV: " + ex.Message);
                MessageBox.Show(this, ex.Message, "Ошибка CSV", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static string ShortKm(double km)
        {
            if (double.IsNaN(km)) return "—";
            return km < 10d ? km.ToString("F2", CultureInfo.InvariantCulture) : km.ToString("F1", CultureInfo.InvariantCulture);
        }

        private static string FmtKm(double km)
        {
            if (double.IsNaN(km)) return "—";
            if (Math.Abs(km) < 10d) return km.ToString("F2", CultureInfo.InvariantCulture) + " км";
            return km.ToString("F1", CultureInfo.InvariantCulture) + " км";
        }

        // ------------------------------------------------------------ time controls

        private void JumpTo(double t, string reason)
        {
            if (system == null) return;
            if (playing) { playing = false; UpdatePlayButton(); }
            StopParkingPlayback();
            ApplyTime(Math.Max(0d, Math.Min(spanSeconds, t)), true);
            AddLog("Время: " + clock.FormatUtc(currentSeconds) + " UTC (" + reason + "), T+ " + GravityStandClock.FormatElapsed(currentSeconds));
        }

        private void OnJumpClicked()
        {
            if (system == null) { AddLog("Эфемериды ещё не загружены."); return; }
            string text = jumpDateBox.Text;
            if (!GravityStandTime.TryParseUtc(text, out double utcJd))
            {
                AddLog("Не удалось разобрать дату перехода «" + text + "». Пример: 25.08.1989 04:00");
                return;
            }

            double t = clock.UtcJdToSeconds(utcJd);
            if (t < -0.5d || t > spanSeconds + 0.5d)
            {
                AddLog("Дата " + clock.FormatUtc(t) + " вне загруженного интервала [" + clock.FormatUtc(0d) + "; " + clock.FormatUtc(spanSeconds) + "].");
                return;
            }

            JumpTo(t, "ввод даты");
        }

        private void OnPlayClicked()
        {
            if (system == null) { AddLog("Сначала загрузите или сгенерируйте эфемериды."); return; }
            if (!playing && currentSeconds >= spanSeconds - 1d)
            {
                currentSeconds = 0d;
                ApplyTime(0d, true);
            }

            playing = !playing;
            if (playing) StopParkingPlayback();
            lastPlayTick = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
            UpdatePlayButton();
            AddLog(playing ? "Пуск: " + speedDaysPerSec.ToString("0.#", CultureInfo.InvariantCulture) + " д/с" : "Пауза");
        }

        private void UpdatePlayButton()
        {
            if (playButton != null) playButton.Text = playing ? "❚❚ Пауза" : "▶ Пуск";
        }

        private void ApplyTime(double t, bool immediate)
        {
            if (system == null) return;
            currentSeconds = Math.Max(0d, Math.Min(spanSeconds, t));
            sliderUpdating = true;
            if (spanSeconds > 0d) timeTrack.Value = Math.Max(0, Math.Min(10000, (int)Math.Round(currentSeconds / spanSeconds * 10000d)));
            sliderUpdating = false;
            string utc = clock.FormatUtc(currentSeconds);
            currentDateLabel.Text = utc;
            currentSubLabel.Text = "UTC · T+ " + GravityStandClock.FormatElapsed(currentSeconds)
                + " · TDB " + currentSeconds.ToString("N0", CultureInfo.InvariantCulture) + " с · "
                + (currentSeconds / (365d * 86400d)).ToString("F3", CultureInfo.InvariantCulture) + " лет";
            map.SetTime(currentSeconds);
            UpdateVoyagerLive();
            UpdateParkingOrbitView();
            UpdateComparisonCursor();
            UpdateSelectedDetails();
            double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
            if (immediate || now - lastListUpdate > 0.2d)
            {
                lastListUpdate = now;
                UpdateBodyListLive();
            }
        }

        // ------------------------------------------------------------ selection & data

        private OrbitingBody FindBody(string name)
        {
            if (system == null) return null;
            foreach (OrbitingBody b in system.AllBodies)
            {
                if (b.Name == name) return b;
            }

            return null;
        }

        private void SelectBody(int index, bool fromList)
        {
            if (dataset == null || index < 0 || index >= dataset.Count) return;
            selectedIndex = index;
            map.SetSelected(index);
            if (!fromList && bodyItems != null && index < bodyItems.Length)
            {
                ListViewItem item = bodyItems[index];
                if (item != null)
                {
                    listSelecting = true;
                    bodiesList.SelectedIndices.Clear();
                    item.Selected = true;
                    item.Focused = true;
                    bodiesList.EnsureVisible(item.Index);
                    listSelecting = false;
                }
            }

            UpdateSelectedDetails();
        }

        private void UpdateSelectedDetails()
        {
            if (dataset == null || system == null || loaded == null) return;
            int i = selectedIndex;
            if (i < 0 || i >= dataset.Count) return;
            SolarBodyRecord rec = dataset.bodies[i];
            OrbitingBody body = FindBody(rec.name);
            if (body == null) return;
            BodyBlueprint bp = loaded.Build.Blueprint.Bodies[i];
            string parentName = rec.parentIndex >= 0 ? dataset.bodies[rec.parentIndex].name : "—";
            try
            {
                system.EvaluateBodyState(body, currentSeconds, out Vector3d pos, out Vector3d vel);
                double rM = pos.Magnitude;
                double rAu = rM / AuMeters;
                double vKm = vel.Magnitude / 1000d;
                double lon = Math.Atan2(pos.Y, pos.X) * 180d / Math.PI;
                if (lon < 0d) lon += 360d;
                double lat = rM > 0d ? Math.Asin(Math.Max(-1d, Math.Min(1d, pos.Z / rM))) * 180d / Math.PI : 0d;

                double distEarthAu = double.NaN;
                int earthIdx = dataset.FindIndex("Earth");
                if (earthIdx >= 0 && earthIdx != i)
                {
                    OrbitingBody earth = FindBody("Earth");
                    if (earth != null)
                    {
                        system.EvaluateBodyState(earth, currentSeconds, out Vector3d ep, out _);
                        distEarthAu = (pos - ep).Magnitude / AuMeters;
                    }
                }

                var sb = new StringBuilder();
                sb.AppendLine("ТЕКУЩАЯ ЭПОХА: " + clock.FormatUtc(currentSeconds) + " UTC");
                sb.AppendLine("T+ " + GravityStandClock.FormatElapsed(currentSeconds) + "   TDB " + currentSeconds.ToString("N0", CultureInfo.InvariantCulture) + " с");
                sb.AppendLine();
                sb.AppendLine("ТЕЛО №" + rec.rank + " · " + rec.name);
                sb.AppendLine("Тип: " + MapPanel.KindLabel(rec.kind) + " (" + rec.kind + "), родитель: " + parentName);
                sb.AppendLine("Радиус: " + rec.radiusKm.ToString("N2", CultureInfo.InvariantCulture) + " км");
                sb.AppendLine("GM: " + rec.gmKm3S2.ToString("G8", CultureInfo.InvariantCulture) + " км³/с²");
                sb.AppendLine("Масса: " + (rec.gmM3S2 / 6.67430e-11).ToString("E6", CultureInfo.InvariantCulture) + " кг");
                sb.AppendLine("GM источник: " + rec.gmSource);
                sb.AppendLine("J2 / J4 / J6: " + rec.j2.ToString("G8", CultureInfo.InvariantCulture) + " / "
                    + rec.j4.ToString("G8", CultureInfo.InvariantCulture) + " / "
                    + rec.j6.ToString("G8", CultureInfo.InvariantCulture));
                sb.AppendLine("R_ref (J2/J4/J6): " + rec.j2ReferenceRadiusMeters.ToString("N0", CultureInfo.InvariantCulture) + " м");
                if (rec.polarAxisEcliptic != null && rec.polarAxisEcliptic.Length == 3)
                {
                    sb.AppendLine("Полюс (эклиптика J2000): [" + rec.polarAxisEcliptic[0].ToString("F9", CultureInfo.InvariantCulture) + ", "
                        + rec.polarAxisEcliptic[1].ToString("F9", CultureInfo.InvariantCulture) + ", "
                        + rec.polarAxisEcliptic[2].ToString("F9", CultureInfo.InvariantCulture) + "]");
                }
                if (!string.IsNullOrEmpty(rec.oblatenessSource)) sb.AppendLine("J2 источник: " + rec.oblatenessSource);
                if (!string.IsNullOrEmpty(rec.poleSource)) sb.AppendLine("Полюс источник: " + rec.poleSource);
                sb.AppendLine("Горизонты ID: " + rec.horizonsId + (string.IsNullOrEmpty(rec.wikiType) ? "" : " · " + rec.wikiType));
                sb.AppendLine();
                if (rec.parentIndex >= 0)
                {
                    double aAu = bp.SemiMajorAxis / AuMeters;
                    double pDays = loaded.Build.OrbitalPeriodSeconds[i] / 86400d;
                    string pText = pDays < 0.01d ? (pDays * 86400d).ToString("F1", CultureInfo.InvariantCulture) + " с"
                        : pDays < 1d ? (pDays * 24d).ToString("F2", CultureInfo.InvariantCulture) + " ч"
                        : pDays < 1000d ? pDays.ToString("F2", CultureInfo.InvariantCulture) + " д"
                        : (pDays / 365.25d).ToString("F2", CultureInfo.InvariantCulture) + " лет";
                    sb.AppendLine("Кеплерова рельса (на эпоху 1970-01-01):");
                    sb.AppendLine("  a = " + aAu.ToString("G7", CultureInfo.InvariantCulture) + " а.е. (" + bp.SemiMajorAxis.ToString("N0", CultureInfo.InvariantCulture) + " м)");
                    sb.AppendLine("  e = " + bp.Eccentricity.ToString("F6", CultureInfo.InvariantCulture) + " · i = " + bp.InclinationDegrees.ToString("F3", CultureInfo.InvariantCulture) + "°");
                    sb.AppendLine("  Ω = " + bp.LongitudeOfAscendingNodeDegrees.ToString("F3", CultureInfo.InvariantCulture) + "° · ω = "
                        + bp.ArgumentOfPeriapsisDegrees.ToString("F3", CultureInfo.InvariantCulture) + "° · M0 = "
                        + bp.MeanAnomalyAtEpochDegrees.ToString("F3", CultureInfo.InvariantCulture) + "°");
                    sb.AppendLine("  период = " + pText);
                    sb.AppendLine();
                }

                sb.AppendLine("ТЕКУЩЕЕ СОСТОЯНИЕ (гелиоцентрически, эклиптика J2000):");
                sb.AppendLine("  r = " + rAu.ToString("F6", CultureInfo.InvariantCulture) + " а.е. = " + (rM / 1000d).ToString("N0", CultureInfo.InvariantCulture) + " км");
                sb.AppendLine("  v = " + vKm.ToString("F4", CultureInfo.InvariantCulture) + " км/с");
                sb.AppendLine("  x = " + (pos.X / AuMeters).ToString("F7", CultureInfo.InvariantCulture) + " а.е.");
                sb.AppendLine("  y = " + (pos.Y / AuMeters).ToString("F7", CultureInfo.InvariantCulture) + " а.е.");
                sb.AppendLine("  z = " + (pos.Z / AuMeters).ToString("F7", CultureInfo.InvariantCulture) + " а.е.");
                sb.AppendLine("  vx = " + (vel.X / 1000d).ToString("F4", CultureInfo.InvariantCulture) + " км/с");
                sb.AppendLine("  vy = " + (vel.Y / 1000d).ToString("F4", CultureInfo.InvariantCulture) + " км/с");
                sb.AppendLine("  vz = " + (vel.Z / 1000d).ToString("F4", CultureInfo.InvariantCulture) + " км/с");
                sb.AppendLine("  эклиптическая долгота λ = " + lon.ToString("F4", CultureInfo.InvariantCulture) + "° · широта β = " + lat.ToString("F4", CultureInfo.InvariantCulture) + "°");
                if (!double.IsNaN(distEarthAu))
                {
                    sb.AppendLine("  расстояние от Земли = " + distEarthAu.ToString("F5", CultureInfo.InvariantCulture) + " а.е. = "
                        + (distEarthAu * AuMeters / 1000d).ToString("N0", CultureInfo.InvariantCulture) + " км");
                }

                detailsBox.Text = sb.ToString();
            }
            catch (Exception ex)
            {
                detailsBox.Text = "Ошибка вычисления состояния: " + ex.Message;
            }
        }

        private void UpdateBodyListLive()
        {
            if (dataset == null || system == null) return;
            int earthIdx = dataset.FindIndex("Earth");
            Vector3d earthPos = Vector3d.Zero;
            if (earthIdx >= 0)
            {
                OrbitingBody earth = FindBody("Earth");
                if (earth != null) earth.EvaluateWorldState(currentSeconds, out earthPos, out _);
            }

            bodiesList.BeginUpdate();
            for (int i = 0; i < dataset.Count && bodyItems != null && i < bodyItems.Length; i++)
            {
                SolarBodyRecord rec = dataset.bodies[i];
                OrbitingBody body = FindBody(rec.name);
                ListViewItem item = bodyItems[i];
                if (body == null || item == null) continue;
                try
                {
                    body.EvaluateWorldState(currentSeconds, out Vector3d pos, out Vector3d vel);
                    double rAu = pos.Magnitude / AuMeters;
                    if (rec.rank == 1) item.SubItems[4].Text = "0";
                    else item.SubItems[4].Text = rAu < 0.0001d ? (pos.Magnitude / 1000d).ToString("N0", CultureInfo.InvariantCulture) + " км" : rAu.ToString("F3", CultureInfo.InvariantCulture);
                    item.SubItems[5].Text = (vel.Magnitude / 1000d).ToString("F2", CultureInfo.InvariantCulture);
                }
                catch { }
            }

            bodiesList.EndUpdate();
            if (bodiesSorter != null && (bodiesSorter.Column == 4 || bodiesSorter.Column == 5))
                bodiesSorter.ApplyCurrent();  // live columns stay sorted while time changes
        }

        // ------------------------------------------------------------ logs

        private void AddLog(string message)
        {
            string line = "[" + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "] " + message;
            logLines.Add(line);
            if (logLines.Count > 5000) logLines.RemoveAt(0);
            if (logBox != null && !logBox.IsDisposed)
            {
                // While the user has a selection (copying data out of the log), keep it intact
                // instead of appending text, resetting the selection and jumping to the end.
                int selStart = logBox.SelectionStart;
                int selLen = logBox.SelectionLength;
                bool keepSelection = selLen > 0 && logBox.TextLength <= 400000;
                if (logBox.TextLength > 400000)
                {
                    logBox.Clear();
                    for (int i = Math.Max(0, logLines.Count - 1000); i < logLines.Count; i++) logBox.AppendText(logLines[i] + "\r\n");
                }
                else
                {
                    logBox.AppendText(line + "\r\n");
                }

                if (keepSelection)
                {
                    if (selStart + selLen > logBox.TextLength) selLen = Math.Max(0, logBox.TextLength - selStart);
                    logBox.Select(selStart, selLen);
                }
                else
                {
                    logBox.SelectionStart = logBox.TextLength;
                    logBox.ScrollToCaret();
                }
            }
        }

        private void SaveLogToFile()
        {
            try
            {
                Directory.CreateDirectory(DataPaths.LogDirectory);
                string file = Path.Combine(DataPaths.LogDirectory, "gravity_stand_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".log");
                var sb = new StringBuilder();
                sb.AppendLine("# Gravity Stand log " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                sb.AppendLine("# Dataset: " + (dataset != null ? dataset.title + " | " + dataset.source : "none"));
                sb.AppendLine("# Ephemeris: " + (loaded != null ? loaded.Directory : "none"));
                sb.AppendLine();
                foreach (string l in logLines) sb.AppendLine(l);
                File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
                AddLog("Лог сохранён: " + file);
                MessageBox.Show(this, "Лог сохранён:\n" + file, "Журнал", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                AddLog("Не удалось сохранить лог: " + ex.Message);
            }
        }

        // ------------------------------------------------------------ smoke mode

        private void SelectMainTab(string text)
        {
            if (mainTabs == null) return;
            for (int ti = 0; ti < mainTabs.TabPages.Count; ti++)
            {
                if (mainTabs.TabPages[ti].Text.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    mainTabs.SelectedIndex = ti;
                    return;
                }
            }
        }

        private async Task WaitPlannerIdle(int timeoutMs)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (plannerTab != null && plannerTab.SmokeBusy && sw.ElapsedMilliseconds < timeoutMs)
            {
                await Task.Delay(40);
            }

            await Task.Delay(200);
            Application.DoEvents();
        }

        private async Task RunSmokePlanner()
        {
            AddLog("SMOKE планировщик: " + smokePlan);
            plannerTab.ApplySmokeSpec(smokePlan);
            Application.DoEvents();
            plannerTab.SmokeSearch();
            await WaitPlannerIdle(180000);
            AddLog("SMOKE планировщик: поиск завершён, results=" + plannerTab.SmokeHasResults + ", status=" + plannerTab.SmokeStatus);
            if (plannerTab.SmokeHasResults && !plannerTab.SmokeSkipBuild)
            {
                plannerTab.SmokeBuild();
                await WaitPlannerIdle(300000);
                AddLog("SMOKE планировщик: черновик готов=" + plannerTab.SmokeHasDraft + ", status=" + plannerTab.SmokeStatus
                    + ", overlay=" + map.HasPlannerRoute);
            }

            await Task.Delay(250);
            Application.DoEvents();
        }

        public async void RunSmoke(string imagePath)
        {
            try
            {
                if (!string.IsNullOrEmpty(smokeEnd))
                {
                    endDateBox.Text = smokeEnd;
                    OnGenerateClicked();
                }
                else if (!string.IsNullOrEmpty(smokeEphemeris))
                {
                    SelectEphemerisForSmoke(smokeEphemeris);
                }

                Task completed = await Task.WhenAny(ProductReadyTask, Task.Delay(30000));
                await Task.Yield();
                if (ProductReadyTask.IsCompleted && !string.IsNullOrEmpty(smokeJump) && clock != null && system != null
                    && GravityStandTime.TryParseUtc(smokeJump, out double utcJd))
                {
                    double t = clock.UtcJdToSeconds(utcJd);
                    if (t >= 0d && t <= spanSeconds)
                    {
                        JumpTo(t, "smoke jump");
                    }
                }

                if (ProductReadyTask.IsCompleted && !string.IsNullOrEmpty(smokeBody) && dataset != null)
                {
                    int idx = dataset.FindIndex(smokeBody);
                    if (idx >= 0)
                    {
                        SelectBody(idx, false);
                        if (smokeFit == "body") map.CenterOnBody(idx, true);
                    }
                }
                else if (ProductReadyTask.IsCompleted && smokeFit == "all")
                {
                    map.FitAll();
                }
                else if (ProductReadyTask.IsCompleted && smokeFit == "inner")
                {
                    map.SetView(0d, 0d, 6.5d);
                }
                else if (ProductReadyTask.IsCompleted && smokeFit == "voyager")
                {
                    if (map.HasVoyager) map.FitVoyagerMission();
                }

                if (ProductReadyTask.IsCompleted && !string.IsNullOrEmpty(smokeCompare) && dataset != null && comparisonCombo != null)
                {
                    if (smokeCompare == "bary" || smokeCompare == "barycentres" || smokeCompare == "barycenters")
                    {
                        comparisonCombo.SelectedIndex = 0;
                    }
                    else
                    {
                        int ci = dataset.FindIndex(smokeCompare);
                        if (ci >= 0 && ci + 1 < comparisonCombo.Items.Count) comparisonCombo.SelectedIndex = ci + 1;
                    }
                }

                if (ProductReadyTask.IsCompleted && !string.IsNullOrEmpty(smokeTab) && mainTabs != null)
                {
                    SelectMainTab(smokeTab);
                }

                if (ProductReadyTask.IsCompleted && !string.IsNullOrEmpty(smokePlan) && plannerTab != null)
                {
                    SelectMainTab("Планировщик");
                    await RunSmokePlanner();
                }

                if (ProductReadyTask.IsCompleted && !string.IsNullOrEmpty(smokeEvent) && voyager != null)
                {
                    for (int ei = 0; ei < voyager.Events.Length; ei++)
                    {
                        if (string.Equals(voyager.Events[ei].id, smokeEvent, StringComparison.OrdinalIgnoreCase))
                        {
                            OnVoyagerEventPickedFromMap(ei);
                            break;
                        }
                    }
                }

                string text = "ready=" + ProductReadyTask.IsCompleted + " loaded=" + (loaded != null) + " bodies=" + (dataset != null ? dataset.Count : 0)
                    + " span=" + spanSeconds.ToString("F0", CultureInfo.InvariantCulture) + "\r\n"
                    + "verify=" + (verification != null ? verification.worstBaryKm.ToString("F2", CultureInfo.InvariantCulture) : "null") + "\r\n"
                    + "jobRunning=" + jobRunning + " workerDone=" + workerDone + " workerError=" + (workerOutcome != null ? workerOutcome.Error : null) + " smEnd=" + smokeEnd + "\r\n"
                    + "ephemerisCombo=" + (ephemerisCombo != null ? ephemerisCombo.Text : "null") + "\r\n"
                    + "ephemerisItems=" + ephemerisEntries.Count.ToString(CultureInfo.InvariantCulture) + "\r\n"
                    + "ephemerisList=" + FormatEphemerisListForSmoke() + "\r\n"
                    + "progress=" + progressLabel.Text + "\r\n"
                    + "comparisonSummary=" + (comparisonSummary != null ? comparisonSummary.Text : "") + "\r\n"
                    + "comparisonEpochs=" + (comparison != null ? comparison.Epochs.Count.ToString(CultureInfo.InvariantCulture) : "null") + "\r\n"
                    + "comparisonState:\r\n" + (comparisonStateBox != null ? comparisonStateBox.Text : "") + "\r\n"
                    + "current=" + clock.FormatUtc(currentSeconds) + "\r\n"
                    + "selected=" + (dataset != null && selectedIndex < dataset.Count ? dataset.bodies[selectedIndex].name : "null") + "\r\n"
                    + "voyagerEvents=" + (voyager != null ? voyager.Events.Length.ToString(CultureInfo.InvariantCulture) : "null") + "\r\n"
                    + "voyagerSamples=" + (voyager != null ? voyager.SampleCount.ToString(CultureInfo.InvariantCulture) : "null") + "\r\n"
                    + "voyagerState:\r\n" + (voyagerStateBox != null ? voyagerStateBox.Text : "") + "\r\n"
                    + "voyagerEventDetails:\r\n" + (voyagerEventDetails != null ? voyagerEventDetails.Text : "") + "\r\n"
                    + "voyagerParkingSamples=" + (voyager != null && voyager.HasParkingOrbit ? voyager.ParkingSampleCount.ToString(CultureInfo.InvariantCulture) : "null") + "\r\n"
                    + "parkingOrbitState:\r\n" + (parkingStateBox != null ? parkingStateBox.Text : "") + "\r\n"
                    + "details:\r\n" + detailsBox.Text + "\r\n"
                    + "plannerStatus=" + (plannerTab != null ? plannerTab.SmokeStatus : "null") + "\r\n"
                    + "plannerOverlay=" + (map != null && map.HasPlannerRoute) + "\r\n"
                    + "plannerDetails:\r\n" + (plannerTab != null ? plannerTab.SmokeText : "") + "\r\n";
                if (smokeImagePath != null)
                {
                    await Task.Delay(500);
                    using (var bmp = new Bitmap(Width, Height))
                    {
                        DrawToBitmap(bmp, new Rectangle(0, 0, Width, Height));
                        bmp.Save(smokeImagePath, System.Drawing.Imaging.ImageFormat.Png);
                    }
                }

                try
                {
                    File.WriteAllText(imagePath + ".txt", text + "\r\nLOG:\r\n" + string.Join("\r\n", logLines));
                }
                catch { }
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(imagePath + ".txt", "SMOKE ERROR: " + ex); } catch { }
            }
            finally
            {
                Close();
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (smokeImagePath != null)
            {
                RunSmoke(smokeImagePath);
            }
        }
    }
}
