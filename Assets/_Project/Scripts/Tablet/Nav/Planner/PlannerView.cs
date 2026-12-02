using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;
using Galilego.Planning;

namespace Galilego.Tablet
{
    /// <summary>
    /// Maneuver planner in its own floating window of the navigation tablet (the "Планировщик" rail key).
    /// It is a workspace of three zones read left to right:
    ///   parameters (route, departure orbit, arrival)  |  the ΔV map of departure date x flight time  |  the result
    ///   (found windows, the selected window with its ΔV budget, the built plan).
    /// The map is the centre of the window: it fills all the free room, has date / flight-time axes, a colour legend,
    /// numbered window markers, and a live readout under the pointer. The commands are pinned under the three zones.
    /// When the window is narrower than ~790 px (or on a small tablet) the same sections stack into one scrolling
    /// column. The view only mirrors <see cref="PlannerController"/> state and sends it commands; all physics runs in
    /// the controller.
    /// </summary>
    public sealed class PlannerView : VisualElement
    {
        private const float WideFrom = 760f;     // planner width at which the three zones fit side by side
        private const float StackBelow = 730f;   // ...and the width below which they stack again (hysteresis)
        private const int XTicks = 5;
        private const int YTicks = 5;
        private const float XTickWidth = 56f;
        private const float YTickHeight = 14f;

        private static readonly NumberFormatInfo Grouped = new NumberFormatInfo { NumberGroupSeparator = " ", NumberDecimalDigits = 0 };

        private readonly PlannerController ctl;
        private readonly Func<ManeuverPlan> plan;
        private readonly Func<double> shipDvAvailable;
        private readonly Action<int, int> setViewFrame;
        private readonly Func<int[]> getViewFrame;
        private readonly Action planChanged;
        private readonly Func<double, string> dateText;

        // layout
        private VisualElement body, colParams, colMain, colResult;
        private ScrollView paramsScroll, resultScroll, stackScroll;
        private VisualElement secMode, secRoute, secOrbit, secArrival, secSearch, secPlot, secWindows, secSummary, secPlan;
        private bool wide = true;
        private bool arrangedWide, arrangedFlyby, arranged;

        // parameters
        private Button bTransfer, bFlyby, bOrbitCur, bOrbitSet, bCapC, bCapE, bCapF, bSearch, bDraft, bCommit, bRemove;
        private Label lFrom, lStatus, lOrbitHint, lSpanUnit, lFlightUnit;
        private TextField fPark, fArr, fEcc, fSpan, fFlight;
        private DropdownField ddTo, ddVia;
        private VisualElement rowVia, rowPark, rowOrbit, rowArr, rowEcc;

        // map
        private VisualElement plotBox, plotMarks, xAxis, yAxis, legendOver, legendRow;
        private Image heat, legendBar;
        private NavHeatOverlay overlay;
        private Label lPlotTitle, lReadout, lHeatEmpty, lLegendMin, lLegendMax;
        private readonly List<Label> xTickLabels = new List<Label>();
        private readonly List<Label> yTickLabels = new List<Label>();
        private readonly List<Label> markLabels = new List<Label>();
        private Texture2D tex, legendTex;
        private PorkchopGrid drawnGrid;
        private double drawnBudget = double.NaN;
        private float gridBest = float.NaN;
        private int hoverI = -1, hoverK = -1;

        // windows table, selected window, plan
        private VisualElement winHost;
        private Label lWinCount;
        private Label lNoSelection, lHeroDv, lHeroSub, lBudget, lBudgetParts, lFlags, lPlanEmpty, lPlanNote, lSelTag;
        private VisualElement summaryBody, budgetTrack, segA, segB, segC, budgetTick, kvHost, planBody, planKv, impulseHost;

        // bookkeeping: what is drawn now (rebuilds are keyed, so a busy n-body run does not recreate the lists every frame)
        private int version = -1, drawnWindows = -1, drawnSelected = -2, drawnWindowsVersion = -1, drawnDetails;
        private bool drawnFlyby, detailsDrawn;
        private int drawnTimeBucket = int.MinValue;
        private int[] savedFrame, appliedFrame;
        private bool open;
        private int choiceFrom = -2, choiceCount = -1, choiceTo = -1, choiceVia = -1;
        private bool choicesDirty = true;
        private readonly List<int> toBodies = new List<int>();
        private readonly List<int> viaBodies = new List<int>();
        private readonly List<string> toNames = new List<string>();
        private readonly List<string> viaNames = new List<string>();

        /// <summary>The planner window was closed: the map frame the planner set is restored. A running calculation keeps going.</summary>
        public event Action Closed;

        /// <summary>The plan was committed ("В план" added maneuvers): the plan window is brought up to show them.</summary>
        public event Action Committed;

        /// <param name="dateText">Universe seconds to "dd.MM.yyyy HH:mm:ss" (the in-world calendar); null shows only relative times.</param>
        public PlannerView(PlannerController controller, Func<ManeuverPlan> planSource, Func<double> shipDv,
            Action<int, int> setFrame, Func<int[]> getFrame, Action planChanged = null, Func<double, string> dateText = null)
        {
            ctl = controller;
            plan = planSource;
            shipDvAvailable = shipDv;
            setViewFrame = setFrame;
            getViewFrame = getFrame;
            this.planChanged = planChanged;
            this.dateText = dateText;
            name = "planner";
            AddToClassList("planner");
            Build();
        }

        public bool IsOpen { get { return open; } }

        public void Open()
        {
            if (open) { return; }
            savedFrame = getViewFrame != null ? getViewFrame() : null;
            appliedFrame = null;
            open = true;
            choicesDirty = true;
            SyncFields();
            if (ctl.World != null && ctl.Settings.To < 0) { ctl.Settings.To = FirstTarget(); }
            version = -1;
            hoverI = -1;

            // Everything is redrawn on opening: the game clock and the ship's ΔV have moved on since the window was closed.
            drawnWindows = -1;
            drawnGrid = null;
            detailsDrawn = false;
            Refresh();
        }

        public void Close()
        {
            if (!open) { return; }

            // A calculation in progress is NOT cancelled: the window can be closed while it runs,
            // and reopening it must not throw away a long n-body refinement. Tick() keeps feeding it.
            open = false;

            // Restore the map frame only if the player did not change it while
            // the planner was open.
            if (savedFrame != null && savedFrame.Length >= 2 && appliedFrame != null && appliedFrame.Length >= 2 && getViewFrame != null)
            {
                int[] now = getViewFrame();
                if (now != null && now.Length >= 2 && now[0] == appliedFrame[0] && now[1] == appliedFrame[1])
                {
                    setViewFrame(savedFrame[0], savedFrame[1]);
                }
            }

            if (Closed != null) { Closed(); }
        }

        /// <summary>Runs a slice of the n-body correction (also while the window is closed) and repaints when it is shown.</summary>
        public void Tick()
        {
            if (!open && !ctl.Busy) { return; }
            ctl.Tick(6d);
            if (!open) { return; }

            // The game clock keeps running: relative times ("через 23 сут") are refreshed every couple of game hours.
            int bucket = TimeBucket();
            if (ctl.Version != version || ctl.Busy || bucket != drawnTimeBucket)
            {
                drawnTimeBucket = bucket;
                Refresh();
            }
        }

        private int TimeBucket()
        {
            return ctl.World != null ? (int)(ctl.World.UniverseNow / 7200d) : 0;
        }

        // ------------------------------------------------------------------------------------------------ layout

        private void Build()
        {
            BuildSections();

            body = new VisualElement();
            body.AddToClassList("planner-body");
            colParams = Column("planner-col--params");
            paramsScroll = Scroll();
            colParams.Add(paramsScroll);
            colMain = Column("planner-col--main");
            colResult = Column("planner-col--result");
            resultScroll = Scroll();
            colResult.Add(resultScroll);
            body.Add(colParams);
            body.Add(colMain);
            body.Add(colResult);
            Add(body);

            stackScroll = Scroll();
            Add(stackScroll);
            BuildFooter(this);

            RegisterCallback<GeometryChangedEvent>(OnGeometry);
            ArrangeSections(true);
        }

        /// <summary>Wide: three zones side by side. Narrow: the same sections in one scrolling column. Sections are moved, never rebuilt.</summary>
        private void ArrangeSections(bool force)
        {
            bool flyby = ctl.Settings.Mode == PlannerMode.Flyby;
            if (!force && arranged && arrangedWide == wide && arrangedFlyby == flyby) { return; }
            arranged = true;
            arrangedWide = wide;
            arrangedFlyby = flyby;

            body.style.display = wide ? DisplayStyle.Flex : DisplayStyle.None;
            stackScroll.style.display = wide ? DisplayStyle.None : DisplayStyle.Flex;
            EnableInClassList("planner--stack", !wide);
            EnableInClassList("planner--flyby", flyby);

            if (wide)
            {
                VisualElement left = paramsScroll.contentContainer;
                left.Add(secMode);
                left.Add(secRoute);
                left.Add(secOrbit);
                left.Add(secArrival);

                colMain.Add(secSearch);
                colMain.Add(secPlot);

                // A gravity assist has no map: its route list takes the centre, the result keeps the details.
                VisualElement right = resultScroll.contentContainer;
                if (flyby) { colMain.Add(secWindows); }
                else { right.Add(secWindows); }
                right.Add(secSummary);
                right.Add(secPlan);
            }
            else
            {
                VisualElement all = stackScroll.contentContainer;
                all.Add(secMode);
                all.Add(secRoute);
                all.Add(secOrbit);
                all.Add(secArrival);
                all.Add(secSearch);
                all.Add(secPlot);
                all.Add(secWindows);
                all.Add(secSummary);
                all.Add(secPlan);
            }

            secWindows.EnableInClassList("planner-sec--grow", wide && flyby);
        }

        private void OnGeometry(GeometryChangedEvent e)
        {
            float w = e.newRect.width;
            if (w < 1f) { return; }
            bool nowWide = wide ? w >= StackBelow : w >= WideFrom;
            if (nowWide == wide) { return; }
            wide = nowWide;
            ArrangeSections(false);
        }

        private void BuildSections()
        {
            // ---- mode and origin
            secMode = Section();
            var modes = new VisualElement();
            modes.AddToClassList("planner-modes");
            modes.AddToClassList("planner-segs");
            bTransfer = Segmented("Перелёт", () => SetMode(PlannerMode.Transfer));
            bTransfer.tooltip = "Прямой перелёт к телу того же родителя";
            bFlyby = Segmented("Грав. манёвр", () => SetMode(PlannerMode.Flyby));
            bFlyby.tooltip = "Перелёт с гравитационным манёвром у промежуточного тела";
            modes.Add(bTransfer);
            modes.Add(bFlyby);
            secMode.Add(modes);
            lFrom = new Label("");
            lFrom.AddToClassList("planner-from");
            secMode.Add(lFrom);

            // ---- route
            secRoute = Section();
            secRoute.Add(Head("Маршрут"));
            var toRow = Row();
            toRow.Add(FieldLabel("Куда"));
            ddTo = Dropdown();
            ddTo.tooltip = "Целевое тело (в v1 — тот же родитель, что у тела старта)";
            ddTo.RegisterValueChangedCallback(e =>
            {
                int i = toNames.IndexOf(e.newValue);
                if (i < 0) { return; }
                int bodyIndex = toBodies[i];
                if (bodyIndex == ctl.Settings.To) { return; }
                ctl.Settings.To = bodyIndex;
                if (ctl.Settings.Via == bodyIndex) { ctl.Settings.Via = -1; }
                ctl.Clear("Цель изменена: найдите окна заново.");
                Touch();
            });
            toRow.Add(ddTo);
            secRoute.Add(toRow);

            rowVia = Row();
            rowVia.Add(FieldLabel("Через"));
            ddVia = Dropdown();
            ddVia.tooltip = "Тело, у которого выполняется гравитационный манёвр";
            ddVia.RegisterValueChangedCallback(e =>
            {
                int i = viaNames.IndexOf(e.newValue);
                if (i < 0) { return; }
                int bodyIndex = viaBodies[i];
                if (bodyIndex == ctl.Settings.Via) { return; }
                ctl.Settings.Via = bodyIndex;
                ctl.Clear("Тело гравитационного манёвра изменено: найдите окна заново.");
                Touch();
            });
            rowVia.Add(ddVia);
            secRoute.Add(rowVia);

            // ---- departure orbit
            secOrbit = Section();
            secOrbit.AddToClassList("planner-sec--div");
            secOrbit.Add(Head("Орбита отлёта"));
            rowOrbit = Row();
            rowOrbit.AddToClassList("planner-segs");
            bOrbitCur = Segmented("Текущая", () => SetOrbit(true));
            bOrbitCur.tooltip = "Отлёт с текущей орбиты аппарата";
            bOrbitSet = Segmented("Задать", () => SetOrbit(false));
            bOrbitSet.tooltip = "Сначала перевести аппарат на круговую орбиту заданной высоты";
            rowOrbit.Add(bOrbitCur);
            rowOrbit.Add(bOrbitSet);
            secOrbit.Add(rowOrbit);

            lOrbitHint = new Label("Грав. манёвр: старт только с текущей орбиты.");
            lOrbitHint.AddToClassList("planner-caption");
            lOrbitHint.style.display = DisplayStyle.None;
            secOrbit.Add(lOrbitHint);

            rowPark = Row();
            rowPark.Add(FieldLabel("Высота, км"));
            fPark = Field(ctl.Settings.ParkAltitudeKm, v => ctl.Settings.ParkAltitudeKm = v);
            rowPark.Add(fPark);
            secOrbit.Add(rowPark);

            // ---- arrival
            secArrival = Section();
            secArrival.AddToClassList("planner-sec--div");
            secArrival.Add(Head("Прибытие"));
            var capRow = Row();
            capRow.AddToClassList("planner-segs");
            bCapC = Segmented("Круг", () => SetCapture(CaptureKind.Circular));
            bCapC.tooltip = "Выход на круговую орбиту у цели";
            bCapE = Segmented("Эллипс", () => SetCapture(CaptureKind.Elliptic));
            bCapE.tooltip = "Выход на эллиптическую орбиту у цели";
            bCapF = Segmented("Пролёт", () => SetCapture(CaptureKind.None));
            bCapF.tooltip = "Без захвата: пролёт мимо цели";
            capRow.Add(bCapC);
            capRow.Add(bCapE);
            capRow.Add(bCapF);
            secArrival.Add(capRow);

            rowArr = Row();
            rowArr.Add(FieldLabel("Высота, км"));
            fArr = Field(ctl.Settings.ArrivalAltitudeKm, v => ctl.Settings.ArrivalAltitudeKm = v);
            rowArr.Add(fArr);
            secArrival.Add(rowArr);

            rowEcc = Row();
            rowEcc.Add(FieldLabel("Эксцентриситет"));
            fEcc = Field(ctl.Settings.CaptureEccentricity, v => ctl.Settings.CaptureEccentricity = Math.Max(0d, Math.Min(0.99d, v)));
            rowEcc.Add(fEcc);
            secArrival.Add(rowEcc);

            BuildSearchBar();
            BuildPlot();
            BuildWindowsTable();
            BuildSummary();
            BuildPlanSection();
        }

        /// <summary>The search settings and the search command sit right above the map they produce.</summary>
        private void BuildSearchBar()
        {
            secSearch = Section();
            secSearch.AddToClassList("planner-sec--bar");
            var bar = new VisualElement();
            bar.AddToClassList("planner-toolbar");

            fSpan = Field(0d, v => ctl.Settings.SearchSpanDays = Math.Max(0d, v), UpdateUnits);
            fSpan.tooltip = "0 — подобрать автоматически";
            bar.Add(Tool("Искать", fSpan, out lSpanUnit));

            fFlight = Field(0d, v => ctl.Settings.MaxFlightDays = Math.Max(0d, v), UpdateUnits);
            fFlight.tooltip = "0 — подобрать автоматически";
            bar.Add(Tool("Полёт до", fFlight, out lFlightUnit));

            var spacer = new VisualElement();
            spacer.AddToClassList("planner-spacer");
            bar.Add(spacer);

            bSearch = Btn("Найти окна", SearchNow);
            bSearch.tooltip = "Перебрать даты отлёта и времена полёта (около секунды)";
            bSearch.AddToClassList("btn-primary");
            bSearch.AddToClassList("planner-find");
            bar.Add(bSearch);
            secSearch.Add(bar);
        }

        private VisualElement Tool(string caption, TextField field, out Label unit)
        {
            var group = new VisualElement();
            group.AddToClassList("planner-tool");
            var cap = new Label(caption);
            cap.AddToClassList("planner-tool-cap");
            group.Add(cap);
            field.AddToClassList("planner-field--tool");
            group.Add(field);
            unit = new Label("авто");
            unit.AddToClassList("planner-unit");
            group.Add(unit);
            return group;
        }

        /// <summary>
        /// The porkchop plot: departure date across, flight time up, colour = total ΔV (bright = cheap). The texture is the data;
        /// axis labels, window markers and the pointer overlay are separate vector layers over it.
        /// </summary>
        private void BuildPlot()
        {
            secPlot = Section();
            secPlot.AddToClassList("planner-sec--plot");

            var head = new VisualElement();
            head.AddToClassList("planner-plot-head");
            lPlotTitle = new Label("Карта ΔV");
            lPlotTitle.AddToClassList("planner-h");
            lPlotTitle.AddToClassList("planner-h--inline");
            head.Add(lPlotTitle);
            lReadout = new Label("");
            lReadout.AddToClassList("planner-readout");
            head.Add(lReadout);
            secPlot.Add(head);

            var wrap = new VisualElement();
            wrap.AddToClassList("planner-plotwrap");
            yAxis = new VisualElement();
            yAxis.AddToClassList("planner-yaxis");
            var plotCol = new VisualElement();
            plotCol.AddToClassList("planner-plotcol");

            plotBox = new VisualElement();
            plotBox.AddToClassList("planner-plot");
            heat = new Image { scaleMode = ScaleMode.StretchToFill };
            heat.AddToClassList("planner-heat");
            overlay = new NavHeatOverlay();
            overlay.AddToClassList("planner-overlay");
            plotMarks = new VisualElement();
            plotMarks.AddToClassList("planner-marks");
            plotMarks.pickingMode = PickingMode.Ignore;
            lHeatEmpty = new Label("Нет данных");
            lHeatEmpty.AddToClassList("planner-heat-empty");
            lHeatEmpty.pickingMode = PickingMode.Ignore;
            plotBox.Add(heat);
            plotBox.Add(overlay);
            plotBox.Add(plotMarks);
            plotBox.Add(lHeatEmpty);
            plotBox.RegisterCallback<PointerMoveEvent>(OnPlotMove);
            plotBox.RegisterCallback<PointerLeaveEvent>(_ => ClearHover());
            plotBox.RegisterCallback<PointerDownEvent>(OnPlotDown);

            xAxis = new VisualElement();
            xAxis.AddToClassList("planner-xaxis");
            plotCol.Add(plotBox);
            plotCol.Add(xAxis);
            wrap.Add(yAxis);
            wrap.Add(plotCol);
            secPlot.Add(wrap);
            BuildTicks();

            // legend: the colour ramp with its end values, plus what the over-budget cells look like
            legendRow = new VisualElement();
            legendRow.AddToClassList("planner-legend");
            var cap = new Label("ΔV");
            cap.AddToClassList("planner-legend-cap");
            legendRow.Add(cap);
            lLegendMin = new Label("");
            lLegendMin.AddToClassList("planner-legend-v");
            legendRow.Add(lLegendMin);
            legendTex = new Texture2D(64, 1, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            var ramp = new Color32[64];
            for (int i = 0; i < ramp.Length; i++) { ramp[i] = NavTheme.Heat(Mathf.Pow(i / 63f, 0.6f)); }
            legendTex.SetPixels32(ramp);
            legendTex.Apply(false);
            legendBar = new Image { image = legendTex, scaleMode = ScaleMode.StretchToFill };
            legendBar.AddToClassList("planner-legend-bar");
            legendRow.Add(legendBar);
            lLegendMax = new Label("");
            lLegendMax.AddToClassList("planner-legend-v");
            legendRow.Add(lLegendMax);
            legendOver = new VisualElement();
            legendOver.AddToClassList("planner-legend-over");
            var swatch = new VisualElement();
            swatch.AddToClassList("planner-legend-swatch");   // a muted ramp colour, like the cells it explains
            legendOver.Add(swatch);
            var overText = new Label("больше запаса ΔV");
            overText.AddToClassList("planner-legend-v");
            legendOver.Add(overText);
            legendRow.Add(legendOver);
            secPlot.Add(legendRow);
        }

        /// <summary>Axis tick labels are placed by percent of the plot, so they follow the plot as the window is resized.</summary>
        private void BuildTicks()
        {
            for (int j = 0; j < XTicks; j++)
            {
                var label = new Label("");
                label.AddToClassList("planner-tick");
                label.pickingMode = PickingMode.Ignore;
                label.style.width = XTickWidth;
                float f = j / (float)(XTicks - 1);
                if (j == 0)
                {
                    label.style.left = 0f;
                    label.style.unityTextAlign = TextAnchor.UpperLeft;
                }
                else if (j == XTicks - 1)
                {
                    label.style.right = 0f;
                    label.style.unityTextAlign = TextAnchor.UpperRight;
                }
                else
                {
                    label.style.left = new Length(f * 100f, LengthUnit.Percent);
                    label.style.marginLeft = -XTickWidth * 0.5f;
                    label.style.unityTextAlign = TextAnchor.UpperCenter;
                }

                xAxis.Add(label);
                xTickLabels.Add(label);
            }

            for (int j = 0; j < YTicks; j++)
            {
                var label = new Label("");
                label.AddToClassList("planner-tick");
                label.AddToClassList("planner-tick--y");
                label.pickingMode = PickingMode.Ignore;
                label.style.height = YTickHeight;
                float f = j / (float)(YTicks - 1);
                if (j == 0) { label.style.bottom = 0f; }
                else if (j == YTicks - 1) { label.style.top = 0f; }
                else
                {
                    label.style.top = new Length((1f - f) * 100f, LengthUnit.Percent);
                    label.style.marginTop = -YTickHeight * 0.5f;
                }

                yAxis.Add(label);
                yTickLabels.Add(label);
            }
        }

        /// <summary>The list of found windows: one row per window, the number matches the marker on the map.</summary>
        private void BuildWindowsTable()
        {
            secWindows = Section();
            var head = new VisualElement();
            head.AddToClassList("planner-head-row");
            var title = Head("Найденные окна");
            title.AddToClassList("planner-h--inline");
            head.Add(title);
            lWinCount = new Label("");
            lWinCount.AddToClassList("planner-tag");
            head.Add(lWinCount);
            secWindows.Add(head);
            winHost = new VisualElement();
            winHost.AddToClassList("pw");
            secWindows.Add(winHost);
        }

        /// <summary>The selected window: the cost as one big number, the budget bar, then every figure of the route.</summary>
        private void BuildSummary()
        {
            secSummary = Section();
            secSummary.AddToClassList("planner-sec--div");
            var head = new VisualElement();
            head.AddToClassList("planner-head-row");
            var title = Head("Выбранное окно");
            title.AddToClassList("planner-h--inline");
            head.Add(title);
            lSelTag = new Label("");
            lSelTag.AddToClassList("planner-tag");
            head.Add(lSelTag);
            secSummary.Add(head);

            lNoSelection = new Label("");
            lNoSelection.AddToClassList("planner-empty");
            secSummary.Add(lNoSelection);

            summaryBody = new VisualElement();
            secSummary.Add(summaryBody);

            var hero = new VisualElement();
            hero.AddToClassList("planner-hero");
            lHeroDv = new Label("—");
            lHeroDv.AddToClassList("planner-hero-v");
            hero.Add(lHeroDv);
            var unit = new Label("м/с");
            unit.AddToClassList("planner-hero-u");
            hero.Add(unit);
            summaryBody.Add(hero);
            lHeroSub = new Label("");
            lHeroSub.AddToClassList("planner-hero-sub");
            summaryBody.Add(lHeroSub);

            budgetTrack = new VisualElement();
            budgetTrack.AddToClassList("planner-bar");
            segA = new VisualElement();
            segA.AddToClassList("planner-bar-a");
            segB = new VisualElement();
            segB.AddToClassList("planner-bar-b");
            segC = new VisualElement();
            segC.AddToClassList("planner-bar-c");
            budgetTick = new VisualElement();
            budgetTick.AddToClassList("planner-bar-tick");
            budgetTrack.Add(segA);
            budgetTrack.Add(segB);
            budgetTrack.Add(segC);
            budgetTrack.Add(budgetTick);
            summaryBody.Add(budgetTrack);
            lBudget = new Label("");
            lBudget.AddToClassList("planner-budget");
            summaryBody.Add(lBudget);
            lBudgetParts = new Label("");
            lBudgetParts.AddToClassList("planner-budget-parts");
            summaryBody.Add(lBudgetParts);

            kvHost = new VisualElement();
            kvHost.AddToClassList("kvs");
            summaryBody.Add(kvHost);

            lFlags = new Label("");
            lFlags.AddToClassList("planner-flags");
            summaryBody.Add(lFlags);
        }

        private void BuildPlanSection()
        {
            secPlan = Section();
            secPlan.AddToClassList("planner-sec--div");
            secPlan.Add(Head("План манёвров"));
            lPlanEmpty = new Label("");
            lPlanEmpty.AddToClassList("planner-empty");
            secPlan.Add(lPlanEmpty);

            planBody = new VisualElement();
            secPlan.Add(planBody);
            planKv = new VisualElement();
            planKv.AddToClassList("kvs");
            planBody.Add(planKv);
            var cap = new Label("Импульсы");
            cap.AddToClassList("planner-caption");
            cap.style.marginTop = 10f;
            planBody.Add(cap);
            impulseHost = new VisualElement();
            impulseHost.AddToClassList("planner-impulses");
            planBody.Add(impulseHost);
            lPlanNote = new Label("");
            lPlanNote.AddToClassList("planner-note");
            planBody.Add(lPlanNote);
        }

        /// <summary>
        /// Pinned under the three zones: what the planner is doing right now, and the commands. The primary highlight follows
        /// the workflow: "Построить план" first, "В план" once a plan is ready.
        /// </summary>
        private void BuildFooter(VisualElement host)
        {
            var footer = new VisualElement();
            footer.AddToClassList("planner-footer");

            lStatus = new Label("");
            lStatus.AddToClassList("planner-status");
            footer.Add(lStatus);

            var row = new VisualElement();
            row.AddToClassList("planner-footer-row");
            bDraft = Btn("Построить план", DraftAction);
            bDraft.AddToClassList("planner-main");
            bDraft.tooltip = "Уточнить выбранное окно в n-телесной физике";
            bCommit = Btn("В план", CommitAction);
            bCommit.AddToClassList("planner-commit");
            bCommit.tooltip = "Добавить импульсы планировщика в план манёвров";
            bRemove = Btn("Убрать", RemoveAction);
            bRemove.AddToClassList("planner-remove");
            bRemove.tooltip = "Убрать манёвры планировщика из плана";
            row.Add(bDraft);
            row.Add(bCommit);
            row.Add(bRemove);
            footer.Add(row);
            host.Add(footer);
        }

        // ------------------------------------------------------------------------------------------------ commands

        private void Touch() { version = -1; Refresh(); }

        /// <summary>Restores the text fields from settings when the page opens.</summary>
        private void SyncFields()
        {
            fPark.SetValueWithoutNotify(ctl.Settings.ParkAltitudeKm.ToString("0.###", CultureInfo.InvariantCulture));
            fArr.SetValueWithoutNotify(ctl.Settings.ArrivalAltitudeKm.ToString("0.###", CultureInfo.InvariantCulture));
            fEcc.SetValueWithoutNotify(ctl.Settings.CaptureEccentricity.ToString("0.###", CultureInfo.InvariantCulture));
            fSpan.SetValueWithoutNotify(ctl.Settings.SearchSpanDays.ToString("0.###", CultureInfo.InvariantCulture));
            fFlight.SetValueWithoutNotify(ctl.Settings.MaxFlightDays.ToString("0.###", CultureInfo.InvariantCulture));
            UpdateUnits();
        }

        /// <summary>"0" in a search field means "pick automatically": the unit label says so instead of a lone zero.</summary>
        private void UpdateUnits()
        {
            if (lSpanUnit != null) { lSpanUnit.text = ctl.Settings.SearchSpanDays > 0d ? "сут" : "авто"; }
            if (lFlightUnit != null) { lFlightUnit.text = ctl.Settings.MaxFlightDays > 0d ? "сут" : "авто"; }
        }

        private void SetMode(PlannerMode mode)
        {
            if (ctl.Settings.Mode == mode) { return; }
            ctl.Settings.Mode = mode;
            // The flyby mode always captures at the final target (the "Пролёт" button is hidden there).
            // A stale None from transfer mode must not silently turn the destination into a flyby.
            if (mode == PlannerMode.Flyby && ctl.Settings.Capture == CaptureKind.None)
            {
                ctl.Settings.Capture = CaptureKind.Circular;
            }

            ctl.Clear("Режим изменён: найдите окна заново.");
            choicesDirty = true;
            drawnWindows = -1;
            drawnSelected = -2;
            drawnGrid = null;
            hoverI = -1;
            Touch();
        }

        private void SetOrbit(bool current)
        {
            if (ctl.Settings.Mode == PlannerMode.Flyby) { return; }
            if (ctl.Settings.UseCurrentOrbit == current) { return; }
            ctl.Settings.UseCurrentOrbit = current;
            ctl.Clear(current
                ? "Отлёт с текущей орбиты: найдите окна заново."
                : "Орбита отлёта изменена: найдите окна заново.");
            Touch();
        }

        private void SetCapture(CaptureKind capture)
        {
            ctl.Settings.Capture = capture;
            Touch();
        }

        private void SearchNow()
        {
            if (ctl.Busy) { return; }
            bSearch.SetEnabled(false);
            lStatus.text = "Поиск окон…";
            lStatus.style.display = DisplayStyle.Flex;
            // One frame of repaint before the synchronous Lambert grid, so the
            // button visibly changes state instead of the tablet freezing silently.
            schedule.Execute(() =>
            {
                if (!open) { return; }
                try
                {
                    ctl.Search();
                }
                catch (Exception e)
                {
                    ctl.Status = "Ошибка поиска: " + e.Message;
                }

                bSearch.SetEnabled(true);
                hoverI = -1;
                Touch();
            }).ExecuteLater(30);
        }

        private void DraftAction()
        {
            if (ctl.Busy) { ctl.Cancel(); Touch(); return; }
            ctl.BeginDraft();
            Touch();
        }

        private void CommitAction()
        {
            if (plan == null) { return; }
            ManeuverPlan p = plan();
            if (p == null) { return; }
            int added = ctl.Commit(p);
            Touch();
            RebuildCards();
            if (added > 0 && Committed != null) { Committed(); }
        }

        private void RemoveAction()
        {
            if (plan == null) { return; }
            ManeuverPlan p = plan();
            if (p == null) { return; }
            ctl.Remove(p);
            Touch();
            RebuildCards();
        }

        private void RebuildCards()
        {
            if (planChanged != null) { planChanged(); }
        }

        private int FirstTarget()
        {
            if (ctl.World == null) { return -1; }
            int from = ctl.World.ShipBody();
            if (from < 0) { return -1; }
            int parent = ctl.World.ParentOf(from);
            for (int i = 0; i < ctl.World.BodyCount; i++)
            {
                if (i != from && ctl.World.ParentOf(i) == parent) { return i; }
            }

            return -1;
        }

        // ------------------------------------------------------------------------------------------------ display

        private void Refresh()
        {
            version = ctl.Version;
            PlannerSettings st = ctl.Settings;
            bool flyby = st.Mode == PlannerMode.Flyby;
            if (flyby) { st.UseCurrentOrbit = true; }
            ArrangeSections(false);

            On(bTransfer, !flyby);
            On(bFlyby, flyby);
            On(bOrbitCur, st.UseCurrentOrbit);
            On(bOrbitSet, !st.UseCurrentOrbit);
            On(bCapC, st.Capture == CaptureKind.Circular);
            On(bCapE, st.Capture == CaptureKind.Elliptic);
            On(bCapF, st.Capture == CaptureKind.None);
            bCapF.style.display = flyby ? DisplayStyle.None : DisplayStyle.Flex;
            rowVia.style.display = flyby ? DisplayStyle.Flex : DisplayStyle.None;
            rowOrbit.style.display = flyby ? DisplayStyle.None : DisplayStyle.Flex;
            lOrbitHint.style.display = flyby ? DisplayStyle.Flex : DisplayStyle.None;
            rowPark.style.display = st.UseCurrentOrbit ? DisplayStyle.None : DisplayStyle.Flex;
            rowEcc.style.display = st.Capture == CaptureKind.Elliptic ? DisplayStyle.Flex : DisplayStyle.None;
            secPlot.style.display = flyby ? DisplayStyle.None : DisplayStyle.Flex;
            UpdateUnits();

            EnsureChoices();
            int from = ctl.World != null ? ctl.World.ShipBody() : -1;
            lFrom.text = "Откуда: " + (from >= 0 && ctl.World != null ? NavUi.BodyName(ctl.World.BodyName(from)) : "—")
                + (st.UseCurrentOrbit
                    ? ", текущая орбита"
                    : ", орбита " + st.ParkAltitudeKm.ToString("F0", CultureInfo.InvariantCulture) + " км");

            string status = ctl.Status ?? string.Empty;
            if (ctl.Busy)
            {
                string shots = "Пробных запусков: " + ctl.Shots.ToString(CultureInfo.InvariantCulture);
                status = status.Length > 0 ? status + ". " + shots : shots;
            }

            lStatus.text = status;
            lStatus.style.display = string.IsNullOrEmpty(status) ? DisplayStyle.None : DisplayStyle.Flex;
            bool failed = !ctl.Busy && ctl.Draft != null && !ctl.Draft.Valid;
            lStatus.EnableInClassList("planner-status--warn", failed);

            bSearch.SetEnabled(!ctl.Busy);
            bDraft.text = ctl.Busy ? "Отменить расчёт" : "Построить план";
            bDraft.SetEnabled(ctl.Busy || ctl.Selected >= 0);
            bool ready = ctl.CanCommit;
            bDraft.EnableInClassList("btn-danger", ctl.Busy);
            bDraft.EnableInClassList("btn-primary", !ctl.Busy && !ready);
            bCommit.SetEnabled(ready);
            bCommit.EnableInClassList("btn-primary", ready);
            bRemove.SetEnabled(HasPlannerManeuvers());

            RebuildWindows();
            DrawHeat();
            ShowSelected();
        }

        private void EnsureChoices()
        {
            int from = ctl.World != null ? ctl.World.ShipBody() : -1;
            int count = ctl.World != null ? ctl.World.BodyCount : 0;
            if (!choicesDirty && from == choiceFrom && count == choiceCount && ctl.Settings.To == choiceTo && ctl.Settings.Via == choiceVia)
            {
                return;
            }

            choicesDirty = false;
            choiceFrom = from;
            choiceCount = count;
            toBodies.Clear();
            toNames.Clear();
            viaBodies.Clear();
            viaNames.Clear();

            int parent = from >= 0 && ctl.World != null ? ctl.World.ParentOf(from) : -1;
            for (int i = 0; i < count; i++)
            {
                if (i == from) { continue; }
                if (parent >= 0 && ctl.World.ParentOf(i) != parent) { continue; }
                toBodies.Add(i);
                toNames.Add(NavUi.BodyName(ctl.World.BodyName(i)));
            }

            if (!toBodies.Contains(ctl.Settings.To))
            {
                ctl.Settings.To = toBodies.Count > 0 ? toBodies[0] : -1;
            }

            for (int i = 0; i < toBodies.Count; i++)
            {
                if (toBodies[i] == ctl.Settings.To) { continue; }
                viaBodies.Add(toBodies[i]);
                viaNames.Add(toNames[i]);
            }

            if (!viaBodies.Contains(ctl.Settings.Via))
            {
                ctl.Settings.Via = viaBodies.Count > 0 ? viaBodies[0] : -1;
            }

            choiceTo = ctl.Settings.To;
            choiceVia = ctl.Settings.Via;
            ddTo.choices = new List<string>(toNames);
            ddTo.SetEnabled(toNames.Count > 0);
            ddTo.SetValueWithoutNotify(choiceTo >= 0 && ctl.World != null ? NavUi.BodyName(ctl.World.BodyName(choiceTo)) : "—");
            ddVia.choices = new List<string>(viaNames);
            ddVia.SetEnabled(viaNames.Count > 0);
            ddVia.SetValueWithoutNotify(choiceVia >= 0 && ctl.World != null ? NavUi.BodyName(ctl.World.BodyName(choiceVia)) : "—");
        }

        // ------------------------------------------------------------------------------------------------ windows table

        private int BestWindow()
        {
            int best = -1;
            double bestTotal = double.MaxValue;
            bool flyby = ctl.Settings.Mode == PlannerMode.Flyby;
            for (int pass = 0; pass < 2 && best < 0; pass++)
            {
                for (int i = 0; i < ctl.WindowCount; i++)
                {
                    // flyby: prefer the windows the planet can actually bend; fall back to all of them
                    if (flyby && pass == 0 && !ctl.FlybyWindows[i].Feasible) { continue; }
                    double total = flyby ? ctl.FlybyWindows[i].Total : ctl.Windows[i].Total;
                    if (total < bestTotal) { bestTotal = total; best = i; }
                }
            }

            return best;
        }

        private void RebuildWindows()
        {
            int count = ctl.WindowCount;
            bool flyby = ctl.Settings.Mode == PlannerMode.Flyby;
            int token = ctl.WindowsVersion;
            if (drawnWindows == count && drawnSelected == ctl.Selected && drawnWindowsVersion == token && drawnFlyby == flyby) { return; }
            drawnWindows = count;
            drawnSelected = ctl.Selected;
            drawnWindowsVersion = token;
            drawnFlyby = flyby;
            winHost.Clear();
            lWinCount.text = count > 0 ? "найдено: " + count.ToString(CultureInfo.InvariantCulture) : string.Empty;
            if (count == 0)
            {
                var empty = new Label(flyby
                    ? "Маршрутов нет. Выберите тело для манёвра и нажмите «Найти окна»."
                    : "Окон нет. Нажмите «Найти окна».");
                empty.AddToClassList("planner-empty");
                winHost.Add(empty);
                return;
            }

            IPlannerWorld w = ctl.World;
            double now = w != null ? w.UniverseNow : 0d;
            int best = BestWindow();

            // header
            var head = new VisualElement();
            head.AddToClassList("pw-row");
            head.AddToClassList("pw-head");
            head.Add(Cell("№", "pw-n"));
            head.Add(Cell("Отлёт", "pw-c"));
            if (flyby)
            {
                head.Add(Cell("Пролёт", "pw-c"));
                head.Add(Cell("Прилёт", "pw-c"));
            }
            else
            {
                head.Add(Cell("Полёт", "pw-c"));
            }

            head.Add(Cell("ΔV, м/с", "pw-dv"));
            if (flyby) { head.Add(Cell(string.Empty, "pw-flag")); }
            winHost.Add(head);

            for (int i = 0; i < count; i++)
            {
                int index = i;
                var row = new Button(() => { ctl.Select(index); Touch(); });
                row.AddToClassList("btn");
                row.AddToClassList("pw-row");
                row.EnableInClassList("btn--on", i == ctl.Selected);
                row.RegisterCallback<PointerEnterEvent>(_ => EmphasizeMark(index, true));
                row.RegisterCallback<PointerLeaveEvent>(_ => EmphasizeMark(index, false));

                var num = Cell((i + 1).ToString(CultureInfo.InvariantCulture), "planner-mk");
                num.AddToClassList("planner-mk--inline");
                num.EnableInClassList("planner-mk--sel", i == ctl.Selected);
                row.Add(num);

                double total;
                if (flyby)
                {
                    FlybySolution s = ctl.FlybyWindows[i];
                    total = s.Total;
                    row.Add(Cell(DayOf(s.T0), "pw-c"));
                    row.Add(Cell(DayOf(s.T1), "pw-c"));
                    row.Add(Cell(DayOf(s.T2), "pw-c"));
                    row.tooltip = "Отлёт через " + Days(s.T0 - now) + ", прилёт через " + Days(s.T2 - now);
                }
                else
                {
                    TransferSolution s = ctl.Windows[i];
                    total = s.Total;
                    row.Add(Cell(DayOf(s.T0), "pw-c"));
                    row.Add(Cell(Days(s.Tof), "pw-c"));
                    row.tooltip = "Отлёт через " + Days(s.T0 - now) + ", прилёт " + DayOf(s.T1);
                }

                Label dv = Cell(DvNum(total), "pw-dv");
                if (i == best) { dv.AddToClassList("pw-best"); }
                row.Add(dv);
                if (flyby)
                {
                    bool feasible = ctl.FlybyWindows[i].Feasible;
                    Label flag = Cell(feasible ? string.Empty : "недобор", "pw-flag");
                    if (!feasible) { flag.AddToClassList("pw-flag--warn"); }
                    row.Add(flag);
                }

                winHost.Add(row);
            }
        }

        private static Label Cell(string text, string cls)
        {
            var label = new Label(text);
            label.AddToClassList(cls);
            label.pickingMode = PickingMode.Ignore;
            return label;
        }

        // ------------------------------------------------------------------------------------------------ the map

        private void DrawHeat()
        {
            PorkchopGrid g = ctl.Grid;
            bool has = g != null && ctl.Settings.Mode == PlannerMode.Transfer && g.NDep > 0 && g.NTof > 0;
            lHeatEmpty.style.display = has ? DisplayStyle.None : DisplayStyle.Flex;
            lHeatEmpty.text = ctl.Busy || g != null
                ? "Нет данных"
                : "Карты пока нет.\nВыберите маршрут слева и нажмите «Найти окна».";
            legendRow.style.display = has ? DisplayStyle.Flex : DisplayStyle.None;
            if (!has)
            {
                heat.image = null;
                overlay.SetGrid(0, 0);
                overlay.SetSelected(false, Vector2.zero);
                drawnGrid = null;
                ClearMarks();
                SetTicks(null);
                UpdateReadout();
                return;
            }

            double budget = shipDvAvailable != null ? shipDvAvailable() : double.NaN;
            bool sameBudget = (double.IsNaN(budget) && double.IsNaN(drawnBudget)) || Math.Abs(budget - drawnBudget) < 1d;
            bool sameGrid = ReferenceEquals(g, drawnGrid);
            if (!sameGrid || !sameBudget)
            {
                PaintTexture(g, budget);
                drawnGrid = g;
                drawnBudget = budget;
                overlay.SetGrid(g.NDep, g.NTof);
                SetTicks(g);
                hoverI = -1;
            }

            // markers follow the windows and the selection; they are cheap (at most ~6 labels)
            RebuildMarks(g, !sameGrid);
            UpdateReadout();
        }

        private void PaintTexture(PorkchopGrid g, double budget)
        {
            if (tex == null || tex.width != g.NDep || tex.height != g.NTof)
            {
                if (tex != null)
                {
                    heat.image = null;
                    UnityEngine.Object.Destroy(tex);
                }

                tex = new Texture2D(g.NDep, g.NTof, TextureFormat.RGBA32, false)
                {
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                };
            }

            float best = float.PositiveInfinity;   // finite MaxValue would defeat the IsFinite guard below on an all-NaN grid
            foreach (float v in g.Total)
            {
                if (!float.IsNaN(v) && v < best) { best = v; }
            }

            if (!float.IsFinite(best)) { best = 0f; }
            float cap = (best * 1.8f) + 1000f;
            gridBest = best;
            bool anyOver = false;
            var pixels = new Color32[g.NDep * g.NTof];
            for (int i = 0; i < g.NDep; i++)
            {
                for (int k = 0; k < g.NTof; k++)
                {
                    float v = g.Total[(i * g.NTof) + k];
                    Color32 c;
                    if (float.IsNaN(v))
                    {
                        c = NavTheme.Bg;
                    }
                    else
                    {
                        float t = Mathf.Clamp01((v - best) / Mathf.Max(1f, cap - best));
                        c = NavTheme.Heat(Mathf.Pow(t, 0.6f));   // best window = brightest, one hue
                        if (!double.IsNaN(budget) && v > budget)
                        {
                            // "more than the tank holds": the same colour, muted into the background (readable as a ramp, reads as unavailable)
                            anyOver = true;
                            c = Color32.Lerp(c, NavTheme.Bg, 0.62f);
                        }
                    }

                    pixels[(k * g.NDep) + i] = c;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false);
            heat.image = tex;
            lLegendMin.text = DvNum(best);
            lLegendMax.text = DvNum(cap) + "+ м/с";
            legendOver.style.display = anyOver ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private void SetTicks(PorkchopGrid g)
        {
            for (int j = 0; j < xTickLabels.Count; j++)
            {
                if (g == null) { xTickLabels[j].text = string.Empty; continue; }
                double f = j / (double)(XTicks - 1);
                xTickLabels[j].text = DayShort(g.T0Start + (((f * g.NDep) - 0.5d) * g.StepS));   // cell i is centred on its own sample time
            }

            for (int j = 0; j < yTickLabels.Count; j++)
            {
                if (g == null) { yTickLabels[j].text = string.Empty; continue; }
                double f = j / (double)(YTicks - 1);
                double tof = (g.KMin + (f * g.NTof) - 0.5d) * g.StepS;
                yTickLabels[j].text = Math.Round(tof / 86400d).ToString("0", CultureInfo.InvariantCulture) + " сут";
            }
        }

        private void ClearMarks()
        {
            plotMarks.Clear();
            markLabels.Clear();
        }

        private void RebuildMarks(PorkchopGrid g, bool gridChanged)
        {
            int count = ctl.Windows.Count;
            bool rebuild = gridChanged || markLabels.Count != count;
            if (!rebuild)
            {
                // the same markers: only the selected one changes
                for (int i = 0; i < markLabels.Count; i++)
                {
                    markLabels[i].EnableInClassList("planner-mk--sel", i == ctl.Selected);
                }
            }
            else
            {
                ClearMarks();
                for (int i = 0; i < count; i++)
                {
                    int index = i;
                    Vector2 cell = WindowCell(g, ctl.Windows[i]);
                    var badge = new Label((i + 1).ToString(CultureInfo.InvariantCulture));
                    badge.AddToClassList("planner-mk");
                    badge.EnableInClassList("planner-mk--sel", i == ctl.Selected);
                    badge.style.left = new Length(cell.x / g.NDep * 100f, LengthUnit.Percent);
                    badge.style.top = new Length((1f - (cell.y / g.NTof)) * 100f, LengthUnit.Percent);
                    badge.tooltip = "Окно " + (i + 1).ToString(CultureInfo.InvariantCulture);
                    badge.RegisterCallback<PointerDownEvent>(e =>
                    {
                        if (e.button != 0) { return; }
                        ctl.Select(index);
                        Touch();
                        e.StopPropagation();
                    });
                    plotMarks.Add(badge);
                    markLabels.Add(badge);
                }
            }

            if (ctl.Selected >= 0 && ctl.Selected < count)
            {
                overlay.SetSelected(true, WindowCell(g, ctl.Windows[ctl.Selected]));
            }
            else
            {
                overlay.SetSelected(false, Vector2.zero);
            }
        }

        /// <summary>The cell centre (in grid units) a found window sits in.</summary>
        private static Vector2 WindowCell(PorkchopGrid g, TransferSolution s)
        {
            int i = (int)Math.Round((s.T0 - g.T0Start) / g.StepS);
            int k = (int)Math.Round((s.Tof / g.StepS) - g.KMin);
            i = Mathf.Clamp(i, 0, g.NDep - 1);
            k = Mathf.Clamp(k, 0, g.NTof - 1);
            return new Vector2(i + 0.5f, k + 0.5f);
        }

        private void EmphasizeMark(int index, bool on)
        {
            if (index >= 0 && index < markLabels.Count) { markLabels[index].EnableInClassList("planner-mk--hover", on); }
        }

        private bool TryCell(Vector2 panelPoint, PorkchopGrid g, out int i, out int k)
        {
            i = k = 0;
            Rect r = heat.contentRect;
            if (r.width < 1f || r.height < 1f) { return false; }
            Vector2 p = heat.WorldToLocal(panelPoint);
            float fx = p.x / r.width;
            float fy = 1f - (p.y / r.height);
            if (fx < 0f || fx > 1f || fy < 0f || fy > 1f) { return false; }
            i = Mathf.Clamp((int)(fx * g.NDep), 0, g.NDep - 1);
            k = Mathf.Clamp((int)(fy * g.NTof), 0, g.NTof - 1);
            return true;
        }

        private void OnPlotMove(PointerMoveEvent e)
        {
            PorkchopGrid g = ctl.Grid;
            if (g == null || ctl.Settings.Mode != PlannerMode.Transfer) { return; }
            int i, k;
            if (!TryCell(e.position, g, out i, out k)) { ClearHover(); return; }
            if (i == hoverI && k == hoverK) { return; }
            hoverI = i;
            hoverK = k;
            overlay.SetHover(true, i, k);
            UpdateReadout();
        }

        private void ClearHover()
        {
            if (hoverI < 0) { return; }
            hoverI = -1;
            hoverK = -1;
            overlay.SetHover(false, 0, 0);
            UpdateReadout();
        }

        /// <summary>The line above the map: the numbers of the cell under the pointer, or what the map can do.</summary>
        private void UpdateReadout()
        {
            PorkchopGrid g = ctl.Grid;
            bool hint = hoverI < 0 || g == null || ctl.Settings.Mode != PlannerMode.Transfer;
            lReadout.EnableInClassList("planner-readout--hint", hint);
            if (g == null || ctl.Settings.Mode != PlannerMode.Transfer || g.NDep <= 0)
            {
                lReadout.text = string.Empty;
                return;
            }

            if (hoverI < 0 || hoverI >= g.NDep || hoverK < 0 || hoverK >= g.NTof)
            {
                lReadout.text = ctl.WindowCount > 0
                    ? "Наведите — ΔV в точке · клик — выбрать окно"
                    : string.Empty;
                return;
            }

            float v = g.Total[(hoverI * g.NTof) + hoverK];
            double depart = g.T0Start + (hoverI * g.StepS);
            double tof = (g.KMin + hoverK) * g.StepS;
            string head = DayShort(depart) + " · полёт " + Days(tof) + " · ";
            if (float.IsNaN(v))
            {
                lReadout.text = head + "решения нет";
                return;
            }

            string delta = float.IsFinite(gridBest) && v - gridBest >= 1f ? " (+" + DvNum(v - gridBest) + ")" : string.Empty;
            lReadout.text = head + "ΔV " + Dv(v) + delta;
        }

        /// <summary>A click on the map takes the nearest found window: the planner can only build a plan for those.</summary>
        private void OnPlotDown(PointerDownEvent e)
        {
            if (e.button != 0) { return; }
            PorkchopGrid g = ctl.Grid;
            if (g == null || ctl.Settings.Mode != PlannerMode.Transfer || ctl.Windows.Count == 0) { return; }
            Rect r = heat.contentRect;
            if (r.width < 1f || r.height < 1f) { return; }
            Vector2 p = heat.WorldToLocal(e.position);
            double gi = p.x / r.width * g.NDep;
            double gk = (1d - (p.y / r.height)) * g.NTof;
            int best = -1;
            double bestD = double.MaxValue;
            for (int i = 0; i < ctl.Windows.Count; i++)
            {
                TransferSolution w = ctl.Windows[i];
                double wi = ((w.T0 - g.T0Start) / g.StepS) + 0.5d;   // cell centres, like the markers and the overlay
                double wk = (w.Tof / g.StepS) - g.KMin + 0.5d;
                double d = ((wi - gi) * (wi - gi)) + ((wk - gk) * (wk - gk));
                if (d < bestD) { bestD = d; best = i; }
            }

            if (best >= 0)
            {
                ctl.Select(best);
                Touch();
            }
        }

        // ------------------------------------------------------------------------------------------------ selected window and plan

        private void ShowSelected()
        {
            int sel = ctl.Selected;
            bool has = sel >= 0 && sel < ctl.WindowCount && ctl.World != null;
            PlanDraft d = ctl.Draft;

            // The details are rebuilt only when what they show changed (a busy n-body run bumps the version every frame).
            // The time bucket keeps "через N сут" honest while the game clock runs.
            int state = d == null ? 0 : (d.Valid ? 2 + (d.Refined ? 1 : 0) + (d.Preliminary ? 2 : 0) : 1);
            double budgetNow = CurrentBudget();
            int key = HashCode.Combine(has ? sel : -1, ctl.WindowsVersion, state, d != null ? d.Impulses.Count : -1,
                d != null ? d.TotalDv : 0d, double.IsFinite(budgetNow) ? (int)budgetNow : -1, TimeBucket(), (int)ctl.Settings.Mode);
            if (detailsDrawn && key == drawnDetails) { return; }
            detailsDrawn = true;
            drawnDetails = key;

            lNoSelection.style.display = has ? DisplayStyle.None : DisplayStyle.Flex;
            summaryBody.style.display = has ? DisplayStyle.Flex : DisplayStyle.None;
            lSelTag.text = has ? "№ " + (sel + 1).ToString(CultureInfo.InvariantCulture) + (sel == BestWindow() ? " · лучшее" : string.Empty) : string.Empty;
            kvHost.Clear();
            planKv.Clear();
            impulseHost.Clear();
            lFlags.text = string.Empty;
            lFlags.style.display = DisplayStyle.None;
            lPlanNote.text = string.Empty;

            if (!has)
            {
                lNoSelection.text = ctl.WindowCount == 0
                    ? "Сначала найдите окна — здесь появится стоимость выбранного окна и его параметры."
                    : "Выберите окно в списке или на карте.";
                lPlanEmpty.style.display = DisplayStyle.Flex;
                lPlanEmpty.text = "Появится после выбора окна и расчёта.";
                planBody.style.display = DisplayStyle.None;
                return;
            }

            IPlannerWorld w = ctl.World;
            double now = w.UniverseNow;
            bool flyby = ctl.Settings.Mode == PlannerMode.Flyby;
            var flags = new StringBuilder();
            double dep, mid = 0d, arr, total;
            string viaName = ctl.Settings.Via >= 0 && ctl.Settings.Via < w.BodyCount ? NavUi.BodyName(w.BodyName(ctl.Settings.Via)) : "гиганта";

            if (flyby)
            {
                FlybySolution s = ctl.FlybyWindows[sel];
                double alt = s.Flyby.PeriapsisRadius - w.Radius(ctl.Settings.Via);
                dep = s.DepDv;
                mid = s.Flyby.PoweredDv;
                arr = s.ArrDv;
                total = s.Total;
                Kv(kvHost, "Отлёт", DateTimeOf(s.T0) + "\n" + "через " + Days(s.T0 - now));
                Kv(kvHost, "Пролёт, " + viaName, DateTimeOf(s.T1) + "\n" + "через " + Days(s.T1 - now));
                Kv(kvHost, "Прилёт", DateTimeOf(s.T2) + "\n" + "через " + Days(s.T2 - now));
                Kv(kvHost, "Высота пролёта", Dist(alt));
                Kv(kvHost, "Поворот", (s.Flyby.TurnNeeded * 180d / Math.PI).ToString("F1", CultureInfo.InvariantCulture) + "° из "
                    + (s.Flyby.TurnMax * 180d / Math.PI).ToString("F1", CultureInfo.InvariantCulture) + "°", false, !s.Feasible);
                Kv(kvHost, "Проход", s.Trailing ? "позади планеты: разгон" : "впереди планеты: торможение");
                Kv(kvHost, "v∞ вход / выход", (s.VInfIn.Magnitude / 1000d).ToString("F2", CultureInfo.InvariantCulture)
                    + " / " + (s.VInfOut.Magnitude / 1000d).ToString("F2", CultureInfo.InvariantCulture) + " км/с");
                Kv(kvHost, s.Flyby.PoweredDv > 1e-3d ? "Δv∞ с импульсом" : "Δv∞ даром", Dv(s.FreeVelocityChange));
                if (!s.Feasible)
                {
                    flags.AppendLine("Планета не повернёт так сильно: недобор " + Dv(s.Flyby.DeficitDv) + " — выберите другое окно.");
                }
            }
            else
            {
                TransferSolution s = ctl.Windows[sel];
                dep = s.DepDv;
                arr = s.ArrDv;
                total = s.Total;
                Kv(kvHost, "Отлёт", DateTimeOf(s.T0) + "\n" + "через " + Days(s.T0 - now));
                Kv(kvHost, "Полёт", Days(s.Tof));
                Kv(kvHost, "Прилёт", DateTimeOf(s.T1));
                Kv(kvHost, "v∞ отлёта", (s.VInfDep.Magnitude / 1000d).ToString("F2", CultureInfo.InvariantCulture) + " км/с");
                int best = BestWindow();
                if (best >= 0 && best != sel)
                {
                    Kv(kvHost, "К лучшему окну", "+" + Dv(s.Total - ctl.Windows[best].Total));
                }
            }

            double available = CurrentBudget();
            bool fromDraft = d != null && d.Valid;
            double shown = fromDraft ? d.TotalDv : total;
            SetBudget(shown, fromDraft ? shown : dep, fromDraft ? 0d : mid, fromDraft ? 0d : arr, available, fromDraft, flyby, viaName);
            if (!fromDraft && !double.IsNaN(available) && shown > available)
            {
                flags.AppendLine("Не хватает топлива: нужно " + Dv(shown) + ", есть " + Dv(available) + ".");
            }

            // the plan block
            if (d == null)
            {
                lPlanEmpty.style.display = DisplayStyle.Flex;
                lPlanEmpty.text = "План ещё не построен. Выберите окно и нажмите «Построить план».";
                planBody.style.display = DisplayStyle.None;
            }
            else
            {
                lPlanEmpty.style.display = DisplayStyle.None;
                planBody.style.display = DisplayStyle.Flex;
                Kv(planKv, "Итого ΔV", Dv(d.TotalDv), true);
                Kv(planKv, "Патч-коники", Dv(d.PatchedDv));
                Kv(planKv, "Промах", Dist(d.MissBeforeM) + " → " + Dist(d.MissAfterM));
                Kv(planKv, "Состояние", d.Refined ? (d.Preliminary ? "Ориентировочно" : "N-тела") : "Патч-коники", false, !d.Refined || d.Preliminary);

                if (d.PlanePenaltyDv > 5d)
                {
                    flags.AppendLine("Орбита не согласована с окном: +" + Dv(d.PlanePenaltyDv) + " к идеалу (плоскость/фаза).");
                }

                if (d.Preliminary)
                {
                    flags.AppendLine("Ориентировочно: окно далеко — пересчитайте за 3 сут до отлёта.");
                }

                if (!double.IsNaN(available) && d.TotalDv > available)
                {
                    flags.AppendLine("Не хватает топлива: нужно " + Dv(d.TotalDv) + ", есть " + Dv(available) + ".");
                }

                lPlanNote.text = d.Note;
                int n = 0;
                foreach (PlannedImpulse impulse in d.Impulses)
                {
                    n++;
                    var row = new VisualElement();
                    row.AddToClassList("pi");
                    var head = new VisualElement();
                    head.AddToClassList("pi-head");
                    var num = Cell(n.ToString(CultureInfo.InvariantCulture), "planner-mk");
                    num.AddToClassList("planner-mk--inline");
                    head.Add(num);
                    head.Add(Cell(impulse.Label, "pi-role"));
                    head.Add(Cell(Dv(impulse.DvWorld.Magnitude), "pi-dv"));
                    row.Add(head);
                    string frame = impulse.FrameBody >= 0 && impulse.FrameBody < w.BodyCount ? NavUi.BodyName(w.BodyName(impulse.FrameBody)) : "—";
                    row.Add(Cell("через " + Days(impulse.Time - now) + " · " + DateTimeOf(impulse.Time) + " · СК " + frame, "pi-meta"));
                    impulseHost.Add(row);
                }
            }

            string flagText = flags.ToString().TrimEnd('\r', '\n');
            lFlags.text = flagText;
            lFlags.style.display = flagText.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        private double CurrentBudget()
        {
            return shipDvAvailable != null ? shipDvAvailable() : double.NaN;
        }

        /// <summary>
        /// The cost as one bar: the parts (departure / gravity assist / capture) side by side, the ship's ΔV as the scale.
        /// Over budget the bar turns red and a tick shows where the tank ends.
        /// </summary>
        private void SetBudget(double total, double a, double b, double c, double available, bool fromDraft, bool flyby, string viaName)
        {
            lHeroDv.text = DvNum(total);
            lHeroSub.text = fromDraft ? "по расчёту плана в n-телах" : "оценка до расчёта плана";

            bool known = !double.IsNaN(available) && available > 0d;
            double scale = Math.Max(known ? available : 0d, total);
            if (!(scale > 0d)) { scale = 1d; }
            bool over = known && total > available + 0.5d;
            budgetTrack.EnableInClassList("planner-bar--over", over);
            segA.style.width = new Length((float)(Math.Max(0d, a) / scale * 100d), LengthUnit.Percent);
            segB.style.width = new Length((float)(Math.Max(0d, b) / scale * 100d), LengthUnit.Percent);
            segC.style.width = new Length((float)(Math.Max(0d, c) / scale * 100d), LengthUnit.Percent);
            budgetTick.style.display = over ? DisplayStyle.Flex : DisplayStyle.None;
            if (over) { budgetTick.style.left = new Length((float)(available / scale * 100d), LengthUnit.Percent); }

            lBudget.EnableInClassList("planner-budget--over", over);
            lBudget.EnableInClassList("planner-budget--tight", !over && known && total > available * 0.9d);
            if (!known)
            {
                lBudget.text = "Запас ΔV аппарата неизвестен";
            }
            else if (over)
            {
                lBudget.text = "Не хватает " + Dv(total - available) + " (запас " + Dv(available) + ")";
            }
            else
            {
                string left = "останется " + Dv(available - total);
                lBudget.text = (total > available * 0.9d ? "Почти весь запас " + Dv(available) + ": " : "Запас " + Dv(available) + ": ") + left;
            }

            if (fromDraft)
            {
                lBudgetParts.text = string.Empty;
            }
            else if (flyby)
            {
                lBudgetParts.text = "отлёт " + DvNum(a) + " · у " + viaName + " " + DvNum(b) + " · захват " + DvNum(c);
            }
            else
            {
                lBudgetParts.text = "отлёт " + DvNum(a) + " · захват " + DvNum(c);
            }

            lBudgetParts.style.display = string.IsNullOrEmpty(lBudgetParts.text) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private bool HasPlannerManeuvers()
        {
            if (plan == null || ctl == null) { return false; }
            ManeuverPlan p = plan();
            if (p == null) { return false; }
            for (int i = 0; i < p.Count; i++)
            {
                if (p[i].PlannerId == ctl.PlannerId) { return true; }
            }

            return false;
        }

        // ------------------------------------------------------------------------------------------------ small helpers

        private static string DvNum(double ms)
        {
            if (!double.IsFinite(ms)) { return "—"; }
            return Math.Abs(ms) < 100d ? ms.ToString("F1", CultureInfo.InvariantCulture) : ms.ToString("N0", Grouped);
        }

        private static string Dv(double ms)
        {
            return double.IsFinite(ms) ? DvNum(ms) + " м/с" : "—";
        }

        private static string Days(double s)
        {
            if (!double.IsFinite(s)) { return "—"; }
            double days = s / 86400d;
            return (Math.Abs(days) >= 100d ? days.ToString("F0", CultureInfo.InvariantCulture) : days.ToString("F1", CultureInfo.InvariantCulture)) + " сут";
        }

        private static string Dist(double m)
        {
            if (!double.IsFinite(m)) { return "—"; }
            double a = Math.Abs(m);
            if (a >= 1e9d) { return (m / 1e9d).ToString("F2", CultureInfo.InvariantCulture) + " млн км"; }
            if (a >= 1e4d) { return (m / 1e3d).ToString("F0", CultureInfo.InvariantCulture) + " км"; }
            return m.ToString("F0", CultureInfo.InvariantCulture) + " м";
        }

        /// <summary>"dd.MM.yyyy"; the in-world calendar, or a dash when the tablet has none.</summary>
        private string DayOf(double universeSeconds)
        {
            string full = dateText != null ? dateText(universeSeconds) : null;
            if (string.IsNullOrEmpty(full)) { return "—"; }
            return full.Length >= 10 ? full.Substring(0, 10) : full;
        }

        /// <summary>"dd.MM.yy" for the axis ticks.</summary>
        private string DayShort(double universeSeconds)
        {
            string day = DayOf(universeSeconds);
            return day.Length == 10 ? day.Substring(0, 6) + day.Substring(8) : day;
        }

        /// <summary>"dd.MM.yyyy HH:mm".</summary>
        private string DateTimeOf(double universeSeconds)
        {
            string full = dateText != null ? dateText(universeSeconds) : null;
            if (string.IsNullOrEmpty(full)) { return "—"; }
            return full.Length >= 16 ? full.Substring(0, 16) : full;
        }

        private static void On(Button b, bool on)
        {
            b.EnableInClassList("btn--on", on);
        }

        private static VisualElement Section()
        {
            var section = new VisualElement();
            section.AddToClassList("planner-sec");
            return section;
        }

        private static VisualElement Column(string cls)
        {
            var column = new VisualElement();
            column.AddToClassList("planner-col");
            column.AddToClassList(cls);
            return column;
        }

        private static ScrollView Scroll()
        {
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.AddToClassList("planner-scroll");
            NavUi.KeepStyled(scroll);
            return scroll;
        }

        private static Label Head(string text)
        {
            var label = new Label(text);
            label.AddToClassList("planner-h");
            return label;
        }

        private static void Kv(VisualElement host, string key, string value, bool strong = false, bool warn = false)
        {
            var row = new VisualElement();
            row.AddToClassList("kv");
            var k = new Label(key);
            k.AddToClassList("kv-k");
            var v = new Label(value);
            v.AddToClassList("kv-v");
            if (strong) { v.AddToClassList("kv-v--strong"); }
            if (warn) { v.AddToClassList("kv-v--warn"); }
            row.Add(k);
            row.Add(v);
            host.Add(row);
        }

        private static VisualElement Row()
        {
            var row = new VisualElement();
            row.AddToClassList("planner-row");
            return row;
        }

        private static Label FieldLabel(string text)
        {
            var label = new Label(text);
            label.AddToClassList("planner-label");
            return label;
        }

        private static Button Btn(string text, Action action)
        {
            var b = new Button(action) { text = text };
            b.AddToClassList("btn");
            return b;
        }

        private static Button Segmented(string text, Action action)
        {
            Button b = Btn(text, action);
            b.AddToClassList("planner-seg");
            return b;
        }

        private static DropdownField Dropdown()
        {
            var dd = new DropdownField();
            dd.AddToClassList("dd");
            dd.AddToClassList("planner-dd");
            return dd;
        }

        private TextField Field(double initial, Action<double> set, Action changed = null)
        {
            var field = new TextField { value = initial.ToString("0.###", CultureInfo.InvariantCulture) };
            field.AddToClassList("tf");
            field.AddToClassList("planner-field");
            field.RegisterValueChangedCallback(e =>
            {
                if (double.TryParse(e.newValue.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v)
                    && double.IsFinite(v))
                {
                    set(v);
                    if (changed != null) { changed(); }
                }
            });
            return field;
        }
    }
}
