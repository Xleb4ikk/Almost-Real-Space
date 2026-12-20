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
    /// numbered window markers, and a live readout under the pointer. One command bar is pinned under the three zones:
    /// «Найти маршруты → В план». «В план» is always present — dimmed and locked with a hover explanation until a
    /// candidate is selected, then it builds the n-body draft if needed and commits it when the draft finishes;
    /// «Убрать» appears only when the plan holds planner maneuvers. The search options (time limit) live in the route card.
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
        private const float XTickWidth = 44f;
        private const float YTickHeight = 11f;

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
        private VisualElement secMode, secRoute, secOrbit, secArrival, secPlot, secWindows, secSummary, secPlan;
        private bool wide = true;
        private bool arrangedWide, arrangedFlyby, arranged;

        // parameters
        private Button bTransfer, bFlyby, bAuto, bOrbitCur, bOrbitSet, bSearch, bPlan, bRemove, bViaAdd;
        private Label lFrom, lStatus, lOrbitHint, lTimeUnit, plannerTip, flowArrow;
        private VisualElement tipAnchor;
        private IVisualElementScheduledItem tipHideTask;
        private TextField fPark, fApo, fArr, fTimeLimit;
        private DropdownField ddTo;
        private VisualElement transferHost, routeFlow, rowTo, rowPark, rowApo, rowOrbit, rowArr, rowStay, swStay, rowOrder, swOrder, rowTimeLimit, swTimeLimit;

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
        private Label lWinCount, lWinTitle, lSummaryTitle;
        private Label lNoSelection, lHeroDv, lHeroSub, lBudget, lBudgetParts, lFlags, lPlanEmpty, lPlanNote, lSelTag;
        private VisualElement summaryBody, budgetTrack, segA, segB, segC, budgetTick, kvHost, planBody, planKv, impulseHost;

        // bookkeeping: what is drawn now (rebuilds are keyed, so a busy n-body run does not recreate the lists every frame)
        private int version = -1, drawnWindows = -1, drawnSelected = -2, drawnWindowsVersion = -1, drawnDetails;
        private bool drawnFlyby, detailsDrawn;
        private int drawnTimeBucket = int.MinValue;
        private int[] savedFrame, appliedFrame;
        private bool open;
        private bool commitAfterDraft;
        private int commitSelection = -1;
        private int choiceFrom = -2, choiceCount = -1, choiceTo = -1;
        private string choiceViasKey = null, drawnViasKey = null;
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
            HideCheckTip();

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
            bool wasBusy = ctl.Busy;
            ctl.Tick(6d);
            if (wasBusy && !ctl.Busy && commitAfterDraft)
            {
                // «В план» was pressed on a candidate without a draft: commit as soon as the n-body draft is ready.
                // An unrefined patched-conic fallback (Refined=false) is never committed automatically — the
                // player sees the warning and commits it explicitly, if at all.
                bool commit = open && ctl.CanCommit && ctl.Draft != null && ctl.Draft.Refined
                    && commitSelection == ctl.Selected;
                commitAfterDraft = false;
                commitSelection = -1;
                if (commit) { CommitAction(); }
            }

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

            // Tablet-owned hover help for the checkbox labels: the runtime tooltip is a theme popup
            // outside the tablet tree, so this plate lives inside the planner and paints above it.
            plannerTip = new Label("");
            plannerTip.AddToClassList("planner-tip");
            plannerTip.pickingMode = PickingMode.Ignore;
            Add(plannerTip);

            RegisterCallback<GeometryChangedEvent>(OnGeometry);
            ArrangeSections(true);
        }

        private const string StayAtBodyTip =
            "Остаться у тела (мин. ΔV)\n" +
            "Включено: у цели аппарат тормозит и остаётся на эллиптической орбите — перицентр на заданной конечной высоте, апоцентр на границе сферы действия тела. Это минимальный ΔV, чтобы не пролететь мимо цели; позже орбиту можно сузить.\n" +
            "Выключено: только пролёт мимо цели без торможения.";

        private const string BestOrderTip =
            "Лучший порядок обхода\n" +
            "Включено: планировщик перебирает все порядки выбранных пролётов и выбирает маршрут с минимальным суммарным ΔV; даты пролётов тоже подбираются.\n" +
            "Выключено: порядок берётся сверху вниз, как в цепочке маршрута.";

        private const string TimeLimitTip =
            "Ограничить время\n" +
            "Включено: поиск рассматривает только маршруты, у которых полное время от отлёта до прилёта не больше значения в поле «сут».\n" +
            "Выключено: лимита времени нет — ищется самый выгодный по ΔV маршрут.";

        /// <summary>Hover help for a checkbox row/label: the whole row is the hover zone (text and switch).</summary>
        private void AttachCheckTip(VisualElement host, string text)
        {
            if (host == null) { return; }
            host.tooltip = null;
            host.RegisterCallback<PointerOverEvent>(_ =>
            {
                CancelTipHide();
                ShowCheckTip(text, host);
            });
            host.RegisterCallback<PointerOutEvent>(_ => ScheduleTipHide(host));
            host.RegisterCallback<PointerLeaveEvent>(_ => HideCheckTip(host));
        }

        private void CancelTipHide()
        {
            if (tipHideTask != null)
            {
                tipHideTask.Pause();
                tipHideTask = null;
            }
        }

        private void ScheduleTipHide(VisualElement owner)
        {
            CancelTipHide();
            if (plannerTip == null) { return; }
            float hideDelay = 60f;
            tipHideTask = plannerTip.schedule.Execute(() =>
            {
                tipHideTask = null;
                HideCheckTip(owner);
            });
            tipHideTask.ExecuteLater((long)hideDelay);
        }

        private void ShowCheckTip(string text, VisualElement anchor)
        {
            if (plannerTip == null || anchor == null || string.IsNullOrEmpty(text)) { return; }
            CancelTipHide();
            tipAnchor = anchor;
            plannerTip.text = text;
            plannerTip.AddToClassList("planner-tip--on");
            PositionCheckTip(anchor);
        }

        private void HideCheckTip(VisualElement owner = null)
        {
            CancelTipHide();
            if (plannerTip == null || tipAnchor == null) { return; }
            if (owner != null && owner != tipAnchor) { return; }
            tipAnchor = null;
            plannerTip.RemoveFromClassList("planner-tip--on");
        }

        private void PositionCheckTip(VisualElement anchor)
        {
            if (plannerTip == null || anchor == null) { return; }
            Rect a = anchor.worldBound;
            Rect r = worldBound;
            const float width = 228f;
            string t = plannerTip.text ?? string.Empty;
            int lines = 0;
            foreach (string part in t.Split('\n'))
            {
                lines += Math.Max(1, (int)Math.Ceiling(part.Length / 32d));
            }

            float height = 12f + (lines * 13f);
            float x = a.xMin - r.xMin;
            if (x + width > r.width - 4f) { x = r.width - width - 4f; }
            if (x < 4f) { x = 4f; }
            float y = a.yMax - r.yMin + 5f;
            if (y + height > r.height - 4f) { y = a.yMin - r.yMin - height - 5f; }
            if (y < 4f) { y = 4f; }
            plannerTip.style.left = x;
            plannerTip.style.top = y;
        }

        /// <summary>Wide: three zones side by side. Narrow: the same sections in one scrolling column. Sections are moved, never rebuilt.</summary>
        private void ArrangeSections(bool force)
        {
            bool routeMode = ctl.Settings.Mode != PlannerMode.Transfer;
            if (!force && arranged && arrangedWide == wide && arrangedFlyby == routeMode) { return; }
            arranged = true;
            arrangedWide = wide;
            arrangedFlyby = routeMode;

            body.style.display = wide ? DisplayStyle.Flex : DisplayStyle.None;
            stackScroll.style.display = wide ? DisplayStyle.None : DisplayStyle.Flex;
            EnableInClassList("planner--stack", !wide);
            EnableInClassList("planner--flyby", routeMode);

            if (wide)
            {
                VisualElement left = paramsScroll.contentContainer;
                left.Add(secMode);
                left.Add(secRoute);
                left.Add(secOrbit);
                left.Add(secArrival);

                colMain.Add(secPlot);

                // A gravity assist (manual or auto-selected flybys) has no map: its route list takes the centre.
                VisualElement right = resultScroll.contentContainer;
                if (routeMode) { colMain.Add(secWindows); }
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
                all.Add(secPlot);
                all.Add(secWindows);
                all.Add(secSummary);
                all.Add(secPlan);
            }

            secWindows.EnableInClassList("planner-sec--grow", wide && routeMode);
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
            bFlyby.tooltip = "Перелёт с гравитационным манёвром у выбранных промежуточных тел";
            bAuto = Segmented("Авто", () => SetMode(PlannerMode.Auto));
            bAuto.tooltip = "Авто-подбор гравитационных манёвров: укажите только цель — планировщик сам найдёт лучшие промежуточные тела и порядок обхода по минимальному ΔV";
            modes.Add(bTransfer);
            modes.Add(bFlyby);
            modes.Add(bAuto);
            secMode.Add(modes);
            lFrom = new Label("");
            lFrom.AddToClassList("planner-from");
            secMode.Add(lFrom);

            // ---- route
            secRoute = Section();
            secRoute.Add(Head("Маршрут"));

            // Direct transfer: one destination row. Gravity mode moves this same row to the bottom
            // of the ordered route chain (start → flyby dropdowns → destination).
            transferHost = new VisualElement();
            transferHost.AddToClassList("planner-route-transfer");
            rowTo = Row();
            rowTo.AddToClassList("planner-route-row");
            rowTo.Add(FieldLabel("Куда"));
            ddTo = Dropdown();
            ddTo.tooltip = "Конечная планета (тот же родитель, что у тела старта)";
            ddTo.RegisterValueChangedCallback(e =>
            {
                int i = toNames.IndexOf(e.newValue);
                if (i < 0) { return; }
                int bodyIndex = toBodies[i];
                if (bodyIndex == ctl.Settings.To) { return; }
                ctl.Settings.To = bodyIndex;
                ctl.Settings.Vias.RemoveAll(v => v == bodyIndex);
                ctl.Clear("Цель изменена: найдите окна или маршруты заново.");
                choicesDirty = true;
                Touch();
            });
            rowTo.Add(ddTo);
            transferHost.Add(rowTo);
            secRoute.Add(transferHost);

            // Gravity assist: the route is a vertical chain of dropdowns with arrows between the stops;
            // every flyby has its own dropdown and a minus key, and the arrival planet is at the bottom.
            routeFlow = new VisualElement();
            routeFlow.AddToClassList("planner-route-flow");
            routeFlow.style.display = DisplayStyle.None;
            secRoute.Add(routeFlow);

            rowOrder = Row();
            rowOrder.AddToClassList("planner-stay");
            var orderToggle = new VisualElement();
            orderToggle.AddToClassList("planner-limit-toggle");
            swOrder = new VisualElement();
            swOrder.AddToClassList("sw");
            swOrder.AddToClassList("sw--on");
            var orderKnob = new VisualElement();
            orderKnob.AddToClassList("sw-knob");
            swOrder.Add(orderKnob);
            orderToggle.Add(swOrder);
            var orderLabel = new Label("Лучший порядок обхода");
            orderLabel.AddToClassList("planner-stay-label");
            orderLabel.pickingMode = PickingMode.Ignore;
            orderToggle.Add(orderLabel);
            orderToggle.AddManipulator(new Clickable(() =>
            {
                ctl.Settings.OptimizeOrder = !ctl.Settings.OptimizeOrder;
                ctl.Clear("Порядок обхода изменён: найдите маршруты заново.");
                Touch();
            }));
            AttachCheckTip(orderToggle, BestOrderTip);
            rowOrder.Add(orderToggle);
            secRoute.Add(rowOrder);

            // Лимит полного времени перелёта — настройка маршрута, рядом с порядком обхода (только для грав. манёвра).
            // По умолчанию выключен: поиск идёт по минимальному ΔV без учёта времени.
            rowTimeLimit = new VisualElement();
            rowTimeLimit.AddToClassList("planner-limit");
            var limitToggle = new VisualElement();
            limitToggle.AddToClassList("planner-limit-toggle");
            swTimeLimit = new VisualElement();
            swTimeLimit.AddToClassList("sw");
            var limitKnob = new VisualElement();
            limitKnob.AddToClassList("sw-knob");
            swTimeLimit.Add(limitKnob);
            limitToggle.Add(swTimeLimit);
            var limitLabel = new Label("Ограничить время");
            limitLabel.AddToClassList("planner-stay-label");
            limitLabel.pickingMode = PickingMode.Ignore;
            limitToggle.Add(limitLabel);
            limitToggle.AddManipulator(new Clickable(() =>
            {
                ctl.Settings.LimitFlightTime = !ctl.Settings.LimitFlightTime;
                if (ctl.Settings.LimitFlightTime && !(ctl.Settings.MaxFlightDays > 0d))
                {
                    ctl.Settings.MaxFlightDays = 365d;
                    fTimeLimit.SetValueWithoutNotify("365");
                }

                ctl.Clear(ctl.Settings.LimitFlightTime
                    ? "Лимит времени включён: найдите маршруты заново."
                    : "Лимит времени снят: найдите маршруты заново.");
                Touch();
            }));
            AttachCheckTip(limitToggle, TimeLimitTip);
            rowTimeLimit.Add(limitToggle);
            fTimeLimit = Field(ctl.Settings.MaxFlightDays, v =>
            {
                double nv = Math.Max(0d, v);
                if (Math.Abs(nv - ctl.Settings.MaxFlightDays) < 1e-9d) { return; }
                ctl.Settings.MaxFlightDays = nv;
                if (ctl.Settings.Mode != PlannerMode.Transfer) { ctl.Clear("Лимит времени изменён: найдите маршруты заново."); }
            }, () => Touch());
            fTimeLimit.AddToClassList("planner-field--time");
            fTimeLimit.tooltip = "Максимальное полное время перелёта, сут (от отлёта до прилёта).";
            rowTimeLimit.Add(fTimeLimit);
            lTimeUnit = new Label("сут");
            lTimeUnit.AddToClassList("planner-unit");
            lTimeUnit.pickingMode = PickingMode.Ignore;
            rowTimeLimit.Add(lTimeUnit);
            secRoute.Add(rowTimeLimit);

            // ---- departure orbit
            secOrbit = Section();
            secOrbit.AddToClassList("planner-sec--div");
            secOrbit.Add(Head("Орбита отлёта"));
            rowOrbit = Row();
            rowOrbit.AddToClassList("planner-segs");
            bOrbitCur = Segmented("Текущая", () => SetOrbit(true));
            bOrbitCur.tooltip = "Отлёт с текущей орбиты аппарата";
            bOrbitSet = Segmented("Задать", () => SetOrbit(false));
            bOrbitSet.tooltip = "Сначала перевести аппарат на заданную орбиту (перицентр/апоцентр), затем отлёт с неё";
            rowOrbit.Add(bOrbitCur);
            rowOrbit.Add(bOrbitSet);
            secOrbit.Add(rowOrbit);

            lOrbitHint = new Label("Грав. манёвр: старт только с текущей орбиты.");
            lOrbitHint.AddToClassList("planner-caption");
            lOrbitHint.style.display = DisplayStyle.None;
            secOrbit.Add(lOrbitHint);

            rowPark = Row();
            rowPark.Add(FieldLabel("Перицентр, км"));
            fPark = Field(ctl.Settings.ParkAltitudeKm, v =>
            {
                if (Math.Abs(v - ctl.Settings.ParkAltitudeKm) < 1e-9d) { return; }
                ctl.Settings.ParkAltitudeKm = v;
                if (ctl.Settings.Mode == PlannerMode.Transfer && !ctl.Settings.UseCurrentOrbit)
                {
                    ctl.Clear("Орбита отлёта изменена: найдите окна заново.");
                }
            });
            fPark.tooltip = "Высота перицентра орбиты отлёта (режим «Задать»).";
            rowPark.Add(fPark);
            secOrbit.Add(rowPark);

            rowApo = Row();
            rowApo.Add(FieldLabel("Апоцентр, км"));
            fApo = Field(ctl.Settings.ParkApoapsisKm, v =>
            {
                if (Math.Abs(v - ctl.Settings.ParkApoapsisKm) < 1e-9d) { return; }
                ctl.Settings.ParkApoapsisKm = v;
                if (ctl.Settings.Mode == PlannerMode.Transfer && !ctl.Settings.UseCurrentOrbit)
                {
                    ctl.Clear("Орбита отлёта изменена: найдите окна заново.");
                }
            });
            fApo.tooltip = "Высота апоцентра орбиты отлёта; равна перицентру — круговая.";
            rowApo.Add(fApo);
            secOrbit.Add(rowApo);

            // ---- arrival: just the final altitude; flyby by default, optional minimum-dV capture ellipse
            secArrival = Section();
            secArrival.AddToClassList("planner-sec--div");
            secArrival.Add(Head("Прибытие"));

            rowArr = Row();
            rowArr.Add(FieldLabel("Высота, км"));
            fArr = Field(ctl.Settings.ArrivalAltitudeKm, v =>
            {
                if (Math.Abs(v - ctl.Settings.ArrivalAltitudeKm) < 1e-9d) { return; }
                ctl.Settings.ArrivalAltitudeKm = v;
                ctl.Clear(ctl.Settings.Mode != PlannerMode.Transfer
                    ? "Высота прибытия изменена: найдите маршруты заново."
                    : "Высота прибытия изменена: найдите окна заново.");
            });
            fArr.tooltip = "Конечная высота (перицентр) у цели.";
            rowArr.Add(fArr);
            secArrival.Add(rowArr);

            rowStay = Row();
            rowStay.AddToClassList("planner-stay");
            swStay = new VisualElement();
            swStay.AddToClassList("sw");
            swStay.AddToClassList("sw--on");
            var stayKnob = new VisualElement();
            stayKnob.AddToClassList("sw-knob");
            swStay.Add(stayKnob);
            rowStay.Add(swStay);
            var stayLabel = new Label("Остаться у тела (мин. ΔV)");
            stayLabel.AddToClassList("planner-stay-label");
            stayLabel.pickingMode = PickingMode.Ignore;
            rowStay.Add(stayLabel);
            rowStay.AddManipulator(new Clickable(() =>
            {
                ctl.Settings.StayAtBody = !ctl.Settings.StayAtBody;
                ctl.Clear(ctl.Settings.StayAtBody
                    ? "Прибытие с захватом: найдите окна или маршруты заново."
                    : "Прибытие пролётом: найдите окна или маршруты заново.");
                Touch();
            }));
            AttachCheckTip(rowStay, StayAtBodyTip);
            secArrival.Add(rowStay);

            BuildPlot();
            BuildWindowsTable();
            BuildSummary();
            BuildPlanSection();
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
            lWinTitle = Head("Найденные окна");
            lWinTitle.AddToClassList("planner-h--inline");
            head.Add(lWinTitle);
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
            lSummaryTitle = Head("Выбранное окно");
            lSummaryTitle.AddToClassList("planner-h--inline");
            head.Add(lSummaryTitle);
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
            cap.style.marginTop = 6f;
            planBody.Add(cap);
            impulseHost = new VisualElement();
            impulseHost.AddToClassList("planner-impulses");
            planBody.Add(impulseHost);
            lPlanNote = new Label("");
            lPlanNote.AddToClassList("planner-note");
            planBody.Add(lPlanNote);
        }

        /// <summary>
        /// The one command bar pinned under the three zones: status on the left, then «Найти маршруты → В план».
        /// «В план» is always present: dimmed and locked with a hover tip while there is no selected candidate, then
        /// enabled (starts the n-body draft if needed and commits it when done); while busy it cancels the run.
        /// «Убрать» is only shown while the maneuver plan actually holds planner impulses.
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
            bSearch = Btn("Найти окна", SearchNow);
            bSearch.AddToClassList("planner-find");
            bSearch.tooltip = "Перебрать даты отлёта и времена полёта (около секунды)";
            flowArrow = FlowArrow();
            bPlan = Btn("В план", PlanAction);
            bPlan.AddToClassList("planner-main");
            bPlan.RegisterCallback<PointerEnterEvent>(_ =>
            {
                string tip = PlanLockedTip();
                if (tip != null)
                {
                    CancelTipHide();
                    ShowCheckTip(tip, bPlan);
                }
            });
            bPlan.RegisterCallback<PointerOutEvent>(_ => ScheduleTipHide(bPlan));
            bPlan.RegisterCallback<PointerLeaveEvent>(_ => HideCheckTip(bPlan));
            bRemove = Btn("Убрать", RemoveAction);
            bRemove.AddToClassList("planner-remove");
            bRemove.tooltip = "Убрать манёвры планировщика из плана";
            row.Add(bSearch);
            row.Add(flowArrow);
            row.Add(bPlan);
            row.Add(bRemove);
            footer.Add(row);
            host.Add(footer);
        }

        private static Label FlowArrow()
        {
            var arrow = new Label("→");
            arrow.AddToClassList("planner-flow-arrow");
            arrow.pickingMode = PickingMode.Ignore;
            return arrow;
        }

        // ------------------------------------------------------------------------------------------------ commands

        private void Touch() { version = -1; Refresh(); }

        /// <summary>Restores the text fields from settings when the page opens.</summary>
        private void SyncFields()
        {
            fPark.SetValueWithoutNotify(ctl.Settings.ParkAltitudeKm.ToString("0.###", CultureInfo.InvariantCulture));
            fApo.SetValueWithoutNotify(ctl.Settings.ParkApoapsisKm.ToString("0.###", CultureInfo.InvariantCulture));
            fArr.SetValueWithoutNotify(ctl.Settings.ArrivalAltitudeKm.ToString("0.###", CultureInfo.InvariantCulture));
            fTimeLimit.SetValueWithoutNotify(ctl.Settings.MaxFlightDays.ToString("0.###", CultureInfo.InvariantCulture));
        }

        private void SetMode(PlannerMode mode)
        {
            if (ctl.Settings.Mode == mode) { return; }
            HideCheckTip();
            ctl.Settings.Mode = mode;
            choicesDirty = true;
            EnsureChoices();
            if (mode == PlannerMode.Flyby) { SeedViaIfEmpty(); }
            ctl.Clear("Режим изменён: найдите окна или маршруты заново.");
            choicesDirty = true;
            drawnWindows = -1;
            drawnSelected = -2;
            drawnGrid = null;
            hoverI = -1;
            Touch();
        }

        private int FirstViaCandidate()
        {
            if (ctl.World == null) { return -1; }
            int from = ctl.World.ShipBody();
            if (from < 0) { return -1; }
            int parent = ctl.World.ParentOf(from);
            int fallback = -1;
            for (int i = 0; i < ctl.World.BodyCount; i++)
            {
                if (i == ctl.Settings.To) { continue; }
                if (ctl.World.ParentOf(i) != parent) { continue; }
                if (ctl.Settings.Vias.Contains(i)) { continue; }
                if (i != from) { return i; }
                if (fallback < 0) { fallback = i; }
            }

            return fallback;
        }

        private void SeedViaIfEmpty()
        {
            if (ctl.Settings.Vias.Count > 0) { return; }
            int b = FirstViaCandidate();
            if (b >= 0) { ctl.Settings.Vias.Add(b); }
        }

        private void AddVia()
        {
            if (ctl.Settings.Mode != PlannerMode.Flyby) { return; }
            if (ctl.Settings.Vias.Count >= 4) { return; }
            if (viaBodies.Count == 0) { return; }
            // Prefer the candidate used least often in the list; if all are present, allow a repeated flyby
            // (the drop-downs let the player change any row afterwards).
            int pick = viaBodies[0], bestCount = int.MaxValue;
            for (int i = 0; i < viaBodies.Count; i++)
            {
                int c = 0;
                for (int j = 0; j < ctl.Settings.Vias.Count; j++) { if (ctl.Settings.Vias[j] == viaBodies[i]) { c++; } }
                if (c < bestCount) { bestCount = c; pick = viaBodies[i]; }
            }

            ctl.Settings.Vias.Add(pick);
            ctl.Clear("Добавлен пролёт: найдите маршруты заново.");
            choicesDirty = true;
            Touch();
        }

        private void RemoveViaAt(int index)
        {
            if (index < 0 || index >= ctl.Settings.Vias.Count) { return; }
            ctl.Settings.Vias.RemoveAt(index);
            ctl.Clear("Пролёт убран: найдите маршруты заново.");
            choicesDirty = true;
            Touch();
        }

        private void SetOrbit(bool current)
        {
            if (ctl.Settings.Mode != PlannerMode.Transfer) { return; }
            if (ctl.Settings.UseCurrentOrbit == current) { return; }
            ctl.Settings.UseCurrentOrbit = current;
            ctl.Clear(current
                ? "Отлёт с текущей орбиты: найдите окна заново."
                : "Орбита отлёта изменена: найдите окна заново.");
            Touch();
        }

        private void SearchNow()
        {
            if (ctl.Busy) { return; }
            bSearch.SetEnabled(false);
            lStatus.text = ctl.Settings.Mode == PlannerMode.Transfer ? "Поиск окон…"
                : ctl.Settings.Mode == PlannerMode.Auto ? "Авто-подбор маршрутов…" : "Поиск маршрутов…";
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

        /// <summary>
        /// The «В план» key: disabled action while no candidate is selected; otherwise commits a ready draft, or
        /// starts the n-body draft and commits it automatically when it finishes. While busy it cancels the run.
        /// </summary>
        private void PlanAction()
        {
            if (ctl.Busy)
            {
                commitAfterDraft = false;
                commitSelection = -1;
                ctl.Cancel();
                Touch();
                return;
            }

            if (ctl.Selected < 0 || ctl.Selected >= ctl.WindowCount) { return; }
            if (ctl.CanCommit) { CommitAction(); return; }
            commitSelection = ctl.Selected;
            commitAfterDraft = true;
            if (!ctl.BeginDraft())
            {
                commitAfterDraft = false;
                commitSelection = -1;
            }

            Touch();
        }

        private void SelectRow(int index)
        {
            commitAfterDraft = false;
            commitSelection = -1;
            ctl.Select(index);
            Touch();
        }

        /// <summary>Hover explanation for the locked «В план» key; null while the key is actionable.</summary>
        private string PlanLockedTip()
        {
            if (ctl.Busy) { return null; }
            if (ctl.Selected >= 0 && ctl.Selected < ctl.WindowCount) { return null; }
            bool routeMode = ctl.Settings.Mode != PlannerMode.Transfer;
            if (ctl.WindowCount == 0)
            {
                return routeMode
                    ? (ctl.Settings.Mode == PlannerMode.Auto
                        ? "Сначала нужно подобрать маршруты — нажмите «Найти маршруты»."
                        : "Сначала нужно найти маршруты — нажмите «Найти маршруты».")
                    : "Сначала нужно найти окна — нажмите «Найти окна».";
            }

            return routeMode ? "Выберите маршрут в списке или на карте." : "Выберите окно в списке или на карте.";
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
            bool routeMode = st.Mode != PlannerMode.Transfer;
            bool manualRoute = st.Mode == PlannerMode.Flyby;
            bool autoRoute = st.Mode == PlannerMode.Auto;
            if (routeMode) { st.UseCurrentOrbit = true; }
            ArrangeSections(false);

            On(bTransfer, !routeMode);
            On(bFlyby, manualRoute);
            On(bAuto, autoRoute);
            On(bOrbitCur, st.UseCurrentOrbit);
            On(bOrbitSet, !st.UseCurrentOrbit);
            rowOrder.style.display = manualRoute ? DisplayStyle.Flex : DisplayStyle.None;
            rowTimeLimit.style.display = routeMode ? DisplayStyle.Flex : DisplayStyle.None;
            transferHost.style.display = routeMode ? DisplayStyle.None : DisplayStyle.Flex;
            routeFlow.style.display = routeMode ? DisplayStyle.Flex : DisplayStyle.None;
            lFrom.style.display = routeMode ? DisplayStyle.None : DisplayStyle.Flex;
            if (!routeMode && tipAnchor != null && tipAnchor.ClassListContains("planner-limit-toggle")) { HideCheckTip(); }
            rowOrbit.style.display = routeMode ? DisplayStyle.None : DisplayStyle.Flex;
            lOrbitHint.style.display = routeMode ? DisplayStyle.Flex : DisplayStyle.None;
            if (lOrbitHint != null)
            {
                lOrbitHint.text = autoRoute
                    ? "Авто: старт с текущей орбиты, промежуточные пролёты планировщик подберёт сам по ΔV."
                    : "Грав. манёвр: старт только с текущей орбиты.";
            }

            bool customOrbit = !routeMode && !st.UseCurrentOrbit;
            rowPark.style.display = customOrbit ? DisplayStyle.Flex : DisplayStyle.None;
            rowApo.style.display = customOrbit ? DisplayStyle.Flex : DisplayStyle.None;
            swStay.EnableInClassList("sw--on", st.StayAtBody);
            swOrder.EnableInClassList("sw--on", st.OptimizeOrder);
            swTimeLimit.EnableInClassList("sw--on", st.LimitFlightTime);
            fTimeLimit.SetEnabled(st.LimitFlightTime);
            secPlot.style.display = routeMode ? DisplayStyle.None : DisplayStyle.Flex;
            bSearch.text = routeMode ? "Найти маршруты" : "Найти окна";
            bSearch.tooltip = routeMode
                ? (autoRoute
                    ? "Автоматически подобрать лучшие промежуточные тела, порядок обхода и даты по минимальному ΔV"
                    : "Перебрать даты отлёта и пролётов (маршрут по выбранным телам)")
                : "Перебрать даты отлёта и времена полёта (около секунды)";
            lWinTitle.text = routeMode ? "Найденные маршруты" : "Найденные окна";
            lSummaryTitle.text = routeMode ? "Выбранный маршрут" : "Выбранное окно";

            EnsureChoices();
            RebuildRouteFlow();
            int from = ctl.World != null ? ctl.World.ShipBody() : -1;
            double periKm = Math.Max(0d, st.ParkAltitudeKm);
            double apoKm = Math.Max(st.ParkApoapsisKm, periKm);
            string orbitText = Math.Abs(apoKm - periKm) < 0.5d
                ? periKm.ToString("F0", CultureInfo.InvariantCulture) + " км"
                : periKm.ToString("F0", CultureInfo.InvariantCulture)
                    + "×" + apoKm.ToString("F0", CultureInfo.InvariantCulture) + " км";
            string fromName = from >= 0 && ctl.World != null ? NavUi.BodyName(ctl.World.BodyName(from)) : "—";
            lFrom.text = "Откуда: " + fromName + (st.UseCurrentOrbit ? ", текущая орбита" : ", " + orbitText);

            string status = ctl.Status ?? string.Empty;
            if (ctl.Busy && ctl.Draft != null)
            {
                string shots = "Пробных запусков: " + ctl.Shots.ToString(CultureInfo.InvariantCulture);
                status = status.Length > 0 ? status + ". " + shots : shots;
            }

            bool canBuild = ctl.Selected >= 0 && ctl.Selected < ctl.WindowCount;
            bool busy = ctl.Busy;
            bool searching = busy && ctl.Draft == null;   // background route search, not the n-body draft
            bool failed = !busy && ctl.Draft != null && !ctl.Draft.Valid;
            bool locked = !busy && !canBuild;
            if (!locked && tipAnchor == bPlan) { HideCheckTip(bPlan); }

            lStatus.text = status;
            lStatus.style.display = string.IsNullOrEmpty(status) ? DisplayStyle.None : DisplayStyle.Flex;
            lStatus.EnableInClassList("planner-status--warn", failed);

            // «Найти …» is the primary key until candidates exist; «В план» is always present — grey and locked
            // until a candidate is selected, then it builds the draft (if needed) and commits it.
            bSearch.SetEnabled(!busy);
            bSearch.EnableInClassList("btn-primary", !busy && ctl.WindowCount == 0);
            bPlan.text = searching ? "Отменить поиск" : busy ? "Отменить расчёт" : "В план";
            bPlan.EnableInClassList("planner-btn--locked", locked);
            bPlan.EnableInClassList("btn-danger", busy);
            bPlan.EnableInClassList("btn-primary", !busy && canBuild);
            bPlan.EnableInClassList("planner-commit", !busy && canBuild);

            bool hasManeuvers = HasPlannerManeuvers();
            bRemove.style.display = hasManeuvers ? DisplayStyle.Flex : DisplayStyle.None;
            bRemove.SetEnabled(hasManeuvers);

            flowArrow.style.display = busy ? DisplayStyle.None : DisplayStyle.Flex;

            RebuildWindows();
            DrawHeat();
            ShowSelected();
        }

        private void EnsureChoices()
        {
            int from = ctl.World != null ? ctl.World.ShipBody() : -1;
            int count = ctl.World != null ? ctl.World.BodyCount : 0;
            bool manualRoute = ctl.Settings.Mode == PlannerMode.Flyby;
            string viasKey = manualRoute ? string.Join(",", ctl.Settings.Vias) : "";
            if (!choicesDirty && from == choiceFrom && count == choiceCount && ctl.Settings.To == choiceTo && viasKey == choiceViasKey)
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

            // Пролётные тела: любое тело того же родителя, кроме цели (включая стартовое —
            // повторный пролёт у родной планеты тоже законный гравманёвр); повторы допустимы.
            ctl.Settings.Vias.RemoveAll(v => v < 0 || v >= count || v == ctl.Settings.To || (parent >= 0 && ctl.World.ParentOf(v) != parent));
            while (ctl.Settings.Vias.Count > 4) { ctl.Settings.Vias.RemoveAt(ctl.Settings.Vias.Count - 1); }

            for (int i = 0; i < count; i++)
            {
                if (i == ctl.Settings.To) { continue; }
                if (parent >= 0 && ctl.World.ParentOf(i) != parent) { continue; }
                viaBodies.Add(i);
                viaNames.Add(NavUi.BodyName(ctl.World.BodyName(i)));
            }

            choiceTo = ctl.Settings.To;
            choiceViasKey = manualRoute ? string.Join(",", ctl.Settings.Vias) : "";
            ddTo.choices = new List<string>(toNames);
            ddTo.SetEnabled(toNames.Count > 0);
            ddTo.SetValueWithoutNotify(choiceTo >= 0 && ctl.World != null ? NavUi.BodyName(ctl.World.BodyName(choiceTo)) : "—");
        }

        private void AddRouteArrow(VisualElement host)
        {
            var arrow = new Label("↓");
            arrow.AddToClassList("planner-route-arrow");
            arrow.pickingMode = PickingMode.Ignore;
            host.Add(arrow);
        }

        /// <summary>
        /// Перестраивает цепочку маршрута для гравманёвра: старт → выпадающие списки пролётов (с «−») →
        /// «+» → пункт прибытия в самом низу. Стрелки между строками показывают порядок и направление.
        /// Строка «Куда» одна на оба режима: здесь она переносится в конец цепочки.
        /// </summary>
        private void RebuildRouteFlow()
        {
            bool routeMode = ctl.Settings.Mode != PlannerMode.Transfer;
            bool manualRoute = ctl.Settings.Mode == PlannerMode.Flyby;
            if (!routeMode)
            {
                if (rowTo.parent != transferHost) { transferHost.Add(rowTo); }
                drawnViasKey = null;
                return;
            }

            int from = ctl.World != null ? ctl.World.ShipBody() : -1;
            string key = (int)ctl.Settings.Mode + "|" + string.Join(",", ctl.Settings.Vias) + "|" + ctl.Settings.To + "|" + from + "|"
                + string.Join(",", viaNames) + "|" + BodyNameOf(from);
            if (drawnViasKey == key)
            {
                if (bViaAdd != null) { bViaAdd.SetEnabled(manualRoute && ctl.Settings.Vias.Count < 4 && viaBodies.Count > 0); }
                return;
            }

            drawnViasKey = key;
            routeFlow.Clear();
            bViaAdd = null;

            // Старт — текущая позиция игрока.
            var startValue = new Label("Старт: текущая позиция · " + (from >= 0 ? BodyNameOf(from) : "—"));
            startValue.AddToClassList("planner-route-start");
            startValue.tooltip = "Отлёт из текущей точки орбиты аппарата";
            routeFlow.Add(startValue);
            AddRouteArrow(routeFlow);

            if (manualRoute)
            {
                // Каждый пролёт — выпадающий список тела и «−» для удаления пункта.
                for (int i = 0; i < ctl.Settings.Vias.Count; i++)
                {
                    int index = i;
                    int body = ctl.Settings.Vias[i];
                    var viaRow = Row();
                    viaRow.AddToClassList("planner-route-row");
                    viaRow.AddToClassList("planner-via-row");
                    viaRow.Add(FieldLabel("Пролёт " + (i + 1).ToString(CultureInfo.InvariantCulture)));

                    DropdownField dd = Dropdown();
                    dd.tooltip = "Тело, мимо которого выполнить пролёт № " + (i + 1).ToString(CultureInfo.InvariantCulture);
                    dd.choices = new List<string>(viaNames);
                    dd.SetEnabled(viaNames.Count > 0);
                    string curName = BodyNameOf(body);
                    if (!viaNames.Contains(curName) && viaNames.Count > 0) { curName = viaNames[0]; }
                    dd.SetValueWithoutNotify(viaNames.Count > 0 ? curName : "—");
                    dd.RegisterValueChangedCallback(e =>
                    {
                        int ci = viaNames.IndexOf(e.newValue);
                        if (ci < 0 || ci >= viaBodies.Count) { return; }
                        if (index < 0 || index >= ctl.Settings.Vias.Count) { return; }
                        int newBody = viaBodies[ci];
                        if (ctl.Settings.Vias[index] == newBody) { return; }
                        ctl.Settings.Vias[index] = newBody;
                        ctl.Clear("Тело пролёта изменено: найдите маршруты заново.");
                        choicesDirty = true;
                        Touch();
                    });
                    viaRow.Add(dd);

                    Button minus = Btn("−", () => RemoveViaAt(index));
                    minus.AddToClassList("planner-minus");
                    minus.tooltip = "Убрать пролёт № " + (i + 1).ToString(CultureInfo.InvariantCulture);
                    viaRow.Add(minus);
                    routeFlow.Add(viaRow);
                    AddRouteArrow(routeFlow);
                }

                // «+» добавляет ещё один выпадающий список пролёта (до 4).
                var addRow = Row();
                addRow.AddToClassList("planner-route-row");
                addRow.AddToClassList("planner-add-row");
                addRow.Add(FieldLabel("Добавить"));
                bViaAdd = Btn("+", AddVia);
                bViaAdd.AddToClassList("planner-plus");
                bViaAdd.tooltip = "Добавить пролёт (до 4 промежуточных тел)";
                bViaAdd.SetEnabled(ctl.Settings.Vias.Count < 4 && viaBodies.Count > 0);
                addRow.Add(bViaAdd);
                routeFlow.Add(addRow);
                AddRouteArrow(routeFlow);
            }
            else
            {
                var autoNote = new Label("Пролёты: подбираются автоматически по минимальному ΔV");
                autoNote.AddToClassList("planner-route-start");
                autoNote.tooltip = "Планировщик сам переберёт пригодные тела того же родителя, их порядок и даты пролётов";
                routeFlow.Add(autoNote);
                AddRouteArrow(routeFlow);
            }

            // Планета прибытия — в самом низу цепочки.
            if (rowTo.parent != routeFlow) { routeFlow.Add(rowTo); }
        }

        private string BodyNameOf(int body)
        {
            return ctl.World != null && body >= 0 && body < ctl.World.BodyCount ? NavUi.BodyName(ctl.World.BodyName(body)) : "—";
        }

        private string ViaSequence(int[] bodies)
        {
            if (bodies == null || bodies.Length <= 2) { return "—"; }
            var parts = new List<string>(bodies.Length - 2);
            for (int i = 1; i < bodies.Length - 1; i++) { parts.Add(BodyNameOf(bodies[i])); }
            return string.Join(" → ", parts);
        }

        private string RouteSequence(int[] bodies)
        {
            if (bodies == null || bodies.Length == 0) { return "—"; }
            var parts = new List<string>(bodies.Length);
            for (int i = 0; i < bodies.Length; i++) { parts.Add(BodyNameOf(bodies[i])); }
            return string.Join(" → ", parts);
        }

        // ------------------------------------------------------------------------------------------------ windows table

        private int BestWindow()
        {
            int best = -1;
            double bestTotal = double.MaxValue;
            bool routeMode = ctl.Settings.Mode != PlannerMode.Transfer;
            for (int pass = 0; pass < 2 && best < 0; pass++)
            {
                for (int i = 0; i < ctl.WindowCount; i++)
                {
                    // route mode: prefer the routes every planet can actually bend; fall back to all of them
                    if (routeMode && pass == 0 && !ctl.Routes[i].Feasible) { continue; }
                    double total = routeMode ? ctl.Routes[i].Total : ctl.Windows[i].Total;
                    if (total < bestTotal) { bestTotal = total; best = i; }
                }
            }

            return best;
        }

        private void RebuildWindows()
        {
            int count = ctl.WindowCount;
            bool routeMode = ctl.Settings.Mode != PlannerMode.Transfer;
            bool autoRoute = ctl.Settings.Mode == PlannerMode.Auto;
            int token = ctl.WindowsVersion;
            if (drawnWindows == count && drawnSelected == ctl.Selected && drawnWindowsVersion == token && drawnFlyby == routeMode) { return; }
            drawnWindows = count;
            drawnSelected = ctl.Selected;
            drawnWindowsVersion = token;
            drawnFlyby = routeMode;
            winHost.Clear();
            lWinCount.text = count > 0 ? "найдено: " + count.ToString(CultureInfo.InvariantCulture) : string.Empty;
            if (count == 0)
            {
                string emptyText;
                if (ctl.Busy)
                {
                    emptyText = routeMode
                        ? (autoRoute ? "Авто-подбор маршрутов…" : "Поиск маршрутов…")
                        : "Поиск окон…";
                }
                else if (routeMode)
                {
                    emptyText = autoRoute
                        ? "Маршрутов нет. Выберите цель и нажмите «Найти маршруты» — пролёты планировщик подберёт сам."
                        : "Маршрутов нет. Добавьте тела кнопкой «+», выберите цель и нажмите «Найти маршруты».";
                }
                else
                {
                    emptyText = "Окон нет. Нажмите «Найти окна».";
                }

                var empty = new Label(emptyText);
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
            if (routeMode)
            {
                head.Add(Cell("Прилёт", "pw-c"));
                head.Add(Cell("Через", "pw-c pw-route"));
            }
            else
            {
                head.Add(Cell("Полёт", "pw-c"));
            }

            head.Add(Cell("ΔV, м/с", "pw-dv"));
            if (routeMode) { head.Add(Cell(string.Empty, "pw-flag")); }
            winHost.Add(head);

            for (int i = 0; i < count; i++)
            {
                int index = i;
                var row = new Button(() => SelectRow(index));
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
                if (routeMode)
                {
                    RouteSolution s = ctl.Routes[i];
                    total = s.Total;
                    int last = s.Times.Length - 1;
                    row.Add(Cell(DayOf(s.Times[0]), "pw-c"));
                    row.Add(Cell(DayOf(s.Times[last]), "pw-c"));
                    row.Add(Cell(ViaSequence(s.Bodies), "pw-c pw-route"));
                    row.tooltip = "Маршрут: " + RouteSequence(s.Bodies) + "\nОтлёт через " + Days(s.Times[0] - now)
                        + ", прилёт через " + Days(s.Times[last] - now) + " · полёт " + Days(s.FlightS);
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
                if (routeMode)
                {
                    bool feasible = ctl.Routes[i].Feasible;
                    Label flag = Cell(feasible ? string.Empty : "недобор", "pw-flag");
                    if (!feasible) { flag.AddToClassList("pw-flag--warn"); }
                    row.Add(flag);
                }

                winHost.Add(row);
            }

            // A row is only a candidate: «В план» builds the exact n-body plan and commits it.
            var next = new Label("Выберите " + (routeMode ? "маршрут" : "окно")
                + " и нажмите «В план» — рассчитаем импульсы и добавим их в план полёта.");
            next.AddToClassList("planner-hint");
            winHost.Add(next);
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
                : "Карты пока нет.\nВыберите цель и нажмите «Найти окна».";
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
                        SelectRow(index);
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

            if (best >= 0) { SelectRow(best); }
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
            int key = HashCode.Combine(
                HashCode.Combine(has ? sel : -1, ctl.WindowsVersion, state, ctl.Busy ? 1 : 0, d != null ? d.Impulses.Count : -1, d != null ? d.TotalDv : 0d),
                HashCode.Combine(double.IsFinite(budgetNow) ? (int)budgetNow : -1, TimeBucket(), (int)ctl.Settings.Mode, ctl.Settings.LimitFlightTime ? 1 : 0));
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

            bool routeMode = ctl.Settings.Mode != PlannerMode.Transfer;
            bool autoRoute = ctl.Settings.Mode == PlannerMode.Auto;
            if (!has)
            {
                lNoSelection.text = ctl.WindowCount == 0
                    ? (routeMode
                        ? (autoRoute
                            ? "Сначала подберите маршруты — здесь появится стоимость выбранного маршрута и его параметры."
                            : "Сначала найдите маршруты — здесь появится стоимость выбранного маршрута и его параметры.")
                        : "Сначала найдите окна — здесь появится стоимость выбранного окна и его параметры.")
                    : "Выберите окно в списке или на карте.";
                lPlanEmpty.style.display = DisplayStyle.Flex;
                lPlanEmpty.text = routeMode
                    ? "Появится после выбора маршрута и нажатия «В план»."
                    : "Появится после выбора окна и нажатия «В план».";
                planBody.style.display = DisplayStyle.None;
                return;
            }

            IPlannerWorld w = ctl.World;
            double now = w.UniverseNow;
            bool flyby = routeMode;
            var flags = new StringBuilder();
            double dep, mid = 0d, arr, total;
            string viaLabel = "пролёты";

            if (routeMode)
            {
                RouteSolution s = ctl.Routes[sel];
                viaLabel = ViaSequence(s.Bodies);
                dep = s.DepDv;
                mid = s.FlybyDv;
                arr = s.ArrDv;
                total = s.Total;
                Kv(kvHost, "Маршрут", RouteSequence(s.Bodies));
                Kv(kvHost, "Отлёт", DateTimeOf(s.Times[0]) + "\n" + "через " + Days(s.Times[0] - now));
                for (int i = 0; i < s.Flybys.Length; i++)
                {
                    RouteFlyby f = s.Flybys[i];
                    string name = BodyNameOf(f.Body);
                    Kv(kvHost, "Пролёт, " + name, DateTimeOf(f.Time) + "\n" + "через " + Days(f.Time - now));
                    bool okFlyby = f.Flyby.Feasible
                    || f.Flyby.DeficitDv <= FlybyPlanner.FlybyDeficitToleranceM + (1e-4d * s.Total);
                    Kv(kvHost, "Манёвр, " + name,
                        "высота " + Dist(f.Altitude) + " · поворот "
                        + (f.Flyby.TurnNeeded * 180d / Math.PI).ToString("F1", CultureInfo.InvariantCulture) + "° из "
                        + (f.Flyby.TurnMax * 180d / Math.PI).ToString("F1", CultureInfo.InvariantCulture) + "°",
                        false, !okFlyby);
                    Kv(kvHost, "v∞, " + name,
                        (f.VInfIn.Magnitude / 1000d).ToString("F2", CultureInfo.InvariantCulture) + " / "
                        + (f.VInfOut.Magnitude / 1000d).ToString("F2", CultureInfo.InvariantCulture) + " км/с · "
                        + (f.Flyby.PoweredDv > 1e-3d ? "импульс " + Dv(f.Flyby.PoweredDv) : "даром " + Dv(f.Flyby.VelocityChange))
                        + (f.Trailing ? " · разгон" : " · торможение"));
                    if (!okFlyby)
                    {
                        flags.AppendLine("Тело " + name + " не повернёт так сильно: недобор " + Dv(f.Flyby.DeficitDv) + " — выберите другой маршрут.");
                    }
                }

                int last = s.Times.Length - 1;
                Kv(kvHost, "Прилёт", DateTimeOf(s.Times[last]) + "\n" + "через " + Days(s.Times[last] - now));
                Kv(kvHost, "Полёт", Days(s.FlightS)
                    + (ctl.Settings.LimitFlightTime ? " (лимит " + Days(ctl.Settings.MaxFlightDays * 86400d) + ")" : string.Empty));
                int best = BestWindow();
                if (best >= 0 && best != sel)
                {
                    Kv(kvHost, "К лучшему маршруту", "+" + Dv(total - ctl.Routes[best].Total));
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
            SetBudget(shown, fromDraft ? shown : dep, fromDraft ? 0d : mid, fromDraft ? 0d : arr, available, fromDraft, flyby, viaLabel);
            if (!fromDraft && !double.IsNaN(available) && shown > available)
            {
                flags.AppendLine("Не хватает топлива: нужно " + Dv(shown) + ", есть " + Dv(available) + ".");
            }

            // the plan block: the draft for the selected candidate is built on demand (see the command bar)
            if (d == null || !d.Valid)
            {
                lPlanEmpty.style.display = DisplayStyle.Flex;
                planBody.style.display = DisplayStyle.None;
                if (ctl.Busy)
                {
                    lPlanEmpty.text = "Идёт расчёт плана в n-телесной физике…";
                }
                else if (d != null)
                {
                    if (!string.IsNullOrEmpty(d.Note)) { lPlanEmpty.text = d.Note; }
                    else if (ctl.Status != null && ctl.Status.StartsWith("Отменено", StringComparison.Ordinal))
                    {
                        lPlanEmpty.text = "Расчёт отменён. Нажмите «В план», чтобы повторить.";
                    }
                    else { lPlanEmpty.text = "План не построен. Нажмите «В план», чтобы повторить."; }
                }
                else
                {
                    lPlanEmpty.text = "План ещё не построен. Нажмите «В план» — рассчитаем импульсы и добавим их в план полёта.";
                }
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
                lBudgetParts.text = "отлёт " + DvNum(a) + " · пролёты: " + viaName + " " + DvNum(b) + " · захват " + DvNum(c);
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
