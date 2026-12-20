using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Galilego.Core;
using Galilego.Planning;

namespace Galilego.Tablet
{
    public enum PlannerMode { Transfer = 0, Flyby = 1, Auto = 2 }

    public sealed class PlannerSettings
    {
        public PlannerMode Mode = PlannerMode.Transfer;
        public int To = -1;                                  // цель; старт — тело, в сфере которого корабль
        /// <summary>Промежуточные тела для пролётов: набор (при OptimizeOrder) или порядок обхода.</summary>
        public readonly List<int> Vias = new List<int>();
        /// <summary>Совместимость с одиночным «через»: первый элемент списка.</summary>
        public int Via
        {
            get { return Vias.Count > 0 ? Vias[0] : -1; }
            set
            {
                if (value < 0) { Vias.Clear(); }
                else if (Vias.Count == 0) { Vias.Add(value); }
                else { Vias[0] = value; }
            }
        }
        public bool OptimizeOrder = true;                    // перебирать порядок обхода промежуточных тел
        public bool LimitFlightTime = false;                 // по умолчанию время перелёта не ограничено
        public double MaxFlightDays = 365d;                  // лимит полного времени, когда LimitFlightTime
        /// <summary>Готовый авто-предел полного времени (сут), когда LimitFlightTime снят: 0 — оценить
        /// автоматически по геометрии маршрута (SuggestAutoFlightDays); &gt;0 — задать явно.</summary>
        public double AutoMaxFlightDays = 0d;
        /// <summary>Абсолютная граница прибытия (универсум-секунды), 0 — нет. Стенд ставит конец эфемериды.</summary>
        public double HorizonS = 0d;
        /// <summary>Окно отлёта для поиска маршрутов (секунды); 0 — штатные 1.5 синодического периода.
        /// Стенд задаёт широкое окно, чтобы планировщик сам нашёл лучшую дату отлёта по всему интервалу.</summary>
        public double SearchSpanS = 0d;
        public bool UseCurrentOrbit = true;
        public double ParkAltitudeKm = 300d;                 // «Задать»: высота перицентра орбиты отлёта
        public double ParkApoapsisKm = 300d;                 // «Задать»: высота апоцентра орбиты отлёта
        public double ArrivalAltitudeKm = 300d;              // конечная высота у цели (перицентр захвата / пролёта)
        public bool StayAtBody = true;                       // галочка: минимальный ΔV, чтобы остаться у тела (эллипс)
    }

    /// <summary>
    /// Состояние и порядок работы планировщика (без Unity). Окна считаются синхронно (сетка Ламберта параллельна,
    /// доли секунды); n-body уточнение — корутина: Tick выполняет столько «выстрелов», сколько влезает в бюджет кадра.
    /// Весь доступ к эфемеридам и физике игры — из потока, вызывающего Tick (главный).
    /// </summary>
    public sealed class PlannerController
    {
        public readonly PlannerSettings Settings = new PlannerSettings();
        public IPlannerWorld World;
        public IPlannerPropagator Propagator;

        public string Status = "";
        /// <summary>Занят n-body черновиком или фоновым поиском маршрутов.</summary>
        public bool Busy { get { return draftBusy || Searching; } }
        public bool Searching { get; private set; }
        public int Shots { get; private set; }
        public int SearchProgressDone { get; private set; }
        public int SearchProgressTotal { get; private set; }
        public int Version { get; private set; }
        private bool draftBusy;
        private Task<List<RouteSolution>> searchTask;
        private CancellationTokenSource searchCts;
        private string searchWhy = "";
        private string searchNote = "";
        private bool searchCancelled;

        /// <summary>Токен выхода из Play (Unity Application.exitCancellationToken, если он доступен сборке).</summary>
        private static CancellationToken ExitToken
        {
            get
            {
#if UNITY_5_3_OR_NEWER
                return UnityEngine.Application.exitCancellationToken;
#else
                return CancellationToken.None;
#endif
            }
        }

        /// <summary>Bumped whenever the window list itself changes (new search, selection, clear).</summary>
        public int WindowsVersion { get; private set; }

        public int FromBody { get; private set; } = -1;
        public PorkchopGrid Grid { get; private set; }
        public readonly List<TransferSolution> Windows = new List<TransferSolution>();
        public readonly List<RouteSolution> Routes = new List<RouteSolution>();
        public int Selected = -1;
        /// <summary>Действующий предел полного времени последнего поиска маршрутов (сут), 0 — без предела.</summary>
        public double EffectiveMaxFlightDays { get; private set; }
        /// <summary>Предел был выбран автоматически по геометрии маршрута (пользователь не задавал лимит).</summary>
        public bool AutoFlightLimitApplied { get; private set; }
        public PlanDraft Draft { get; private set; }
        public TransferSpec TransferSpec { get; private set; }
        public int PlannerId = 1;

        private TransferRequest tRq; private RouteRequest rRq;
        private IEnumerator<ShootingCorrector.Shot> routine;
        private readonly List<int> order = new List<int>();

        public int WindowCount { get { return Settings.Mode == PlannerMode.Transfer ? Windows.Count : Routes.Count; } }

        public void Select(int i)
        {
            if (i < 0 || i >= WindowCount || i == Selected) { return; }
            Cancel();
            Selected = i; Draft = null; Version++; WindowsVersion++;
        }

        /// <summary>Сбрасывает найденные окна и черновик, сохраняя настройки поиска (смена цели/режима в окне).</summary>
        public void Clear(string status = "Окна не рассчитаны.")
        {
            Cancel();
            Windows.Clear(); Routes.Clear(); Grid = null; Draft = null;
            TransferSpec = null; Selected = -1;
            Status = status;
            Version++; WindowsVersion++;
        }

        /// <summary>Сколько отлёту/прилёту до окна i (секунды от «сейчас»).</summary>
        public double DepartIn(int i)
        {
            return (Settings.Mode == PlannerMode.Transfer ? Windows[i].T0 : Routes[i].Times[0]) - World.UniverseNow;
        }

        // -------------------------------------------------------------------------------------------- поиск окон

        public bool Search()
        {
            Cancel();
            if (Searching)
            {
                // Фоновый поиск ещё завершает отмену: не затираем его состояние и не запускаем второй.
                Status = "Идёт отмена предыдущего поиска…";
                Version++;
                return false;
            }

            Windows.Clear(); Routes.Clear(); Grid = null; Draft = null; Selected = -1; Version++; WindowsVersion++;
            EffectiveMaxFlightDays = 0d;
            AutoFlightLimitApplied = false;
            SearchProgressDone = 0;
            SearchProgressTotal = 0;
            if (World == null) { Status = "Нет мира."; return false; }
            if (World is IPlannerShipState shipState && !shipState.ShipIsFreeFlying)
            {
                Status = "Корабль под тягой, на поверхности или разрушен: план строится из свободного полёта.";
                return false;
            }

            FromBody = World.ShipBody();
            if (FromBody < 0 || !World.TryShipState(out Vector3d sp, out Vector3d sv)) { Status = "Нет аппарата или он вне сферы тела."; return false; }
            if (Settings.To < 0 || Settings.To >= World.BodyCount) { Status = "Выберите цель."; return false; }
            double now = World.UniverseNow;
            if (!World.TryBodyState(FromBody, now, out Vector3d bp, out Vector3d bvStart))
            {
                Status = "Нет эфемерид тела старта.";
                return false;
            }
            double shipRadius = (sp - bp).Magnitude;

            // Планировщик строит отлётную гиперболу из ТЕКУЩЕЙ орбиты. Если корабль на поверхности/в атмосфере,
            // мгновенное состояние — не орбита, и такой план не имеет смысла: отсекаем это до поиска окон.
            double minShipRadius = World.Radius(FromBody) + World.SafeAltitude(FromBody);
            if (shipRadius < minShipRadius)
            {
                Status = "Корабль ниже безопасной высоты (" + ((shipRadius - World.Radius(FromBody)) / 1e3).ToString("F0")
                    + " км при минимуме " + (World.SafeAltitude(FromBody) / 1e3).ToString("F0") + " км). Поднимите орбиту.";
                return false;
            }

            // Высоты ниже SafeAltitude (атмосфера/корона) не годятся ни для парковки, ни для захвата.
            // Не меняем поля игрока, но в расчёт передаём безопасный минимум и сообщаем об этом в статусе.
            double rawPeriKm = Settings.ParkAltitudeKm;
            double rawApoKm = Math.Max(Settings.ParkApoapsisKm, rawPeriKm);
            double parkPeriKm = Settings.UseCurrentOrbit ? rawPeriKm : Math.Max(rawPeriKm, World.SafeAltitude(FromBody) / 1e3);
            double parkApoKm = Settings.UseCurrentOrbit ? parkPeriKm : Math.Max(rawApoKm, parkPeriKm);
            double arrKm = Math.Max(Settings.ArrivalAltitudeKm, World.SafeAltitude(Settings.To) / 1e3);
            bool altClamped = (!Settings.UseCurrentOrbit && (parkPeriKm > rawPeriKm + 1e-9d || parkApoKm > rawApoKm + 1e-9d))
                || (arrKm > Settings.ArrivalAltitudeKm + 1e-9d);
            string altNote = altClamped ? "Высоты подняты до безопасных. " : "";

            // Прибытие: по умолчанию только пролёт; галочка «остаться у тела» добавляет минимальный захват —
            // эллипс с перицентром на конечной высоте и апоцентром на границе сферы действия тела.
            CaptureKind capture = Settings.StayAtBody ? CaptureKind.Elliptic : CaptureKind.None;
            double captureE = Settings.StayAtBody ? MinCaptureEccentricity(Settings.To, arrKm) : 0d;

            string branchStatus;
            if (Settings.Mode == PlannerMode.Transfer)
            {
                tRq = new TransferRequest
                {
                    From = FromBody, To = Settings.To, UseCurrentOrbit = Settings.UseCurrentOrbit,
                    ParkAltitudeM = parkPeriKm * 1e3, ParkApoapsisM = parkApoKm * 1e3,
                    Capture = capture, ArrivalAltitudeM = arrKm * 1e3, CaptureEccentricity = captureE,
                };
                if (!PlannerEngine.TryBuildSpec(World, tRq, now, shipRadius, out TransferSpec spec, out string why)) { Status = why; return false; }
                TransferSpec = spec;
                PlannerEngine.DefaultWindow(World, tRq, now, out double start, out double span, out double tofMin, out double tofMax);
                if (tofMax <= tofMin) { tofMax = tofMin; }
                Windows.AddRange(PlannerEngine.FindWindows(spec, start, span, tofMin, tofMax, 120, out PorkchopGrid grid));
                Grid = grid;
                branchStatus = WindowCount > 0 ? "Найдено окон: " + WindowCount : "Окон нет: измените цель или режим.";
            }
            else
            {
                bool auto = Settings.Mode == PlannerMode.Auto;
                if (!auto && Settings.Vias.Count == 0) { Status = "Добавьте промежуточное тело кнопкой «+»."; return false; }
                if (!auto && Settings.Vias.Count > 4) { Status = "Слишком много промежуточных тел (до 4)."; return false; }
                if (Settings.LimitFlightTime && !(Settings.MaxFlightDays > 0d)) { Status = "Задайте максимальное время полёта в сутках."; return false; }
                AutoFlightLimitApplied = !Settings.LimitFlightTime && !(Settings.AutoMaxFlightDays > 0d);
                double routeMaxDays = Settings.LimitFlightTime ? Settings.MaxFlightDays
                    : (Settings.AutoMaxFlightDays > 0d ? Settings.AutoMaxFlightDays
                        : (auto
                            ? MultiFlybyPlanner.SuggestAutoFlightDaysAuto(World, FromBody, Settings.To, now)
                            : MultiFlybyPlanner.SuggestAutoFlightDays(World, FromBody, Settings.To, Settings.Vias.ToArray(), now)));
                if (routeMaxDays > 0d && Settings.HorizonS > 0d)
                {
                    double remainingDays = (Settings.HorizonS - now) / 86400d;
                    if (remainingDays < 0d) { remainingDays = 0d; }
                    if (routeMaxDays > remainingDays) { routeMaxDays = remainingDays; }
                }

                if (routeMaxDays <= 0d) { AutoFlightLimitApplied = false; }
                EffectiveMaxFlightDays = routeMaxDays;
                rRq = new RouteRequest
                {
                    From = FromBody, To = Settings.To, Via = auto ? new int[0] : Settings.Vias.ToArray(),
                    AutoVias = auto, OptimizeOrder = auto ? true : Settings.OptimizeOrder,
                    Capture = capture, ArrivalAltitudeM = arrKm * 1e3, CaptureEccentricity = captureE,
                    MaxFlightDays = routeMaxDays,
                    MaxArrivalTimeS = Settings.HorizonS > 0d ? Settings.HorizonS : 0d,
                    SearchSpanS = Settings.SearchSpanS,
                    // Снимок орбиты корабля для фоновой проверки реального отлёта: воркер не имеет
                    // права трогать World.TryShipState/ShipBody (не потокобезопасны).
                    HasShipSnapshot = true,
                    ShipRelPosAtNow = sp - bp,
                    ShipRelVelAtNow = sv - bvStart,
                    Progress = (done, total, startS) =>
                    {
                        SearchProgressDone = done;
                        SearchProgressTotal = total;
                    },
                };

                // Поиск маршрутов — в фоновый поток (правило Unity из навыка gravity-assist-mga:
                // тяжёлый поиск не блокирует кадр, отмена через CancellationToken, прогресс/результат
                // забираются на главном потоке в Tick). Воркер трогает только чистый RouteSearch/
                // MultiFlybyPlanner и потокобезопасные чтения эфемерид (BakedEphemeris.TryEvaluate под lock).
                IPlannerWorld world = World;
                RouteRequest request = rRq;
                double nowSnapshot = now;
                double shipRadiusSnapshot = shipRadius;
                searchNote = altNote;
                searchCancelled = false;
                searchWhy = "";
                Searching = true;
                CancellationToken exit = ExitToken;
                searchCts = CancellationTokenSource.CreateLinkedTokenSource(exit);
                CancellationToken token = searchCts.Token;
                Status = auto ? "Авто-подбор маршрутов…" : "Поиск маршрутов…";
                searchTask = Task.Run(() =>
                {
                    List<RouteSolution> found = MultiFlybyPlanner.FindRoutes(world, request, nowSnapshot, shipRadiusSnapshot, out string routeWhy, token);
                    searchWhy = routeWhy;
                    return found;
                }, token);
                Version++;
                WindowsVersion++;
                return true;
            }

            Status = altNote + branchStatus;
            if (WindowCount > 0) { Selected = 0; }
            Version++;
            return WindowCount > 0;
        }

        private void PollSearch()
        {
            if (!Searching) { return; }
            Task<List<RouteSolution>> task = searchTask;
            if (task == null) { Searching = false; searchTask = null; return; }
            if (!task.IsCompleted) { return; }
            searchTask = null;
            Searching = false;
            CancellationTokenSource cts = searchCts;
            searchCts = null;
            bool wasCancelled = searchCancelled || task.IsCanceled || (cts != null && cts.IsCancellationRequested);
            if (cts != null) { cts.Dispose(); }
            if (wasCancelled)
            {
                searchCancelled = false;
                Status = "Отменено.";
                Version++;
                WindowsVersion++;
                return;
            }

            if (task.IsFaulted)
            {
                Exception e = task.Exception != null && task.Exception.InnerException != null ? task.Exception.InnerException : task.Exception;
                Status = "Ошибка поиска: " + (e != null ? e.Message : "неизвестно");
                Version++;
                WindowsVersion++;
                return;
            }

            try
            {
                Routes.Clear();
                Routes.AddRange(task.Result);
            }
            catch (Exception e)
            {
                Status = "Ошибка поиска: " + e.Message;
                Version++;
                WindowsVersion++;
                return;
            }

            if (Routes.Count == 0)
            {
                Status = searchNote + (string.IsNullOrEmpty(searchWhy) ? "Маршруты не найдены." : searchWhy);
                Version++;
                WindowsVersion++;
                return;
            }

            string limitText = Settings.LimitFlightTime ? " · лимит " + Settings.MaxFlightDays.ToString("0.##") + " сут"
                : (EffectiveMaxFlightDays > 0d ? " · автолимит " + EffectiveMaxFlightDays.ToString("0.##") + " сут" : " · без лимита времени");
            Status = searchNote + "Найдено маршрутов: " + Routes.Count + limitText;
            Selected = 0;
            Version++;
            WindowsVersion++;
        }

        /// <summary>
        /// Минимальный эксцентриситет захвата, чтобы остаться у тела: перицентр на конечной высоте,
        /// апоцентр — на границе сферы действия тела (наименьший импульс среди связных эллипсов).
        /// </summary>
        private double MinCaptureEccentricity(int body, double altitudeKm)
        {
            if (World == null || body < 0 || body >= World.BodyCount) { return 0d; }
            double rp = World.Radius(body) + (altitudeKm * 1e3);
            double ra = World.SoiRadius(body);
            if (!(rp > 0d) || !(ra > rp)) { return 0d; }
            double e = (ra - rp) / (ra + rp);
            if (!(e > 0d)) { return 0d; }
            return Math.Min(e, 0.9995d);
        }

        // -------------------------------------------------------------------------------------------- черновик (n-body)

        public bool BeginDraft()
        {
            Cancel();
            if (Searching) { Status = "Идёт отмена поиска…"; return false; }
            if (Selected < 0 || Selected >= WindowCount) { Status = "Сначала выберите окно."; return false; }
            Draft = new PlanDraft();
            Shots = 0;
            IEnumerable<ShootingCorrector.Shot> co;
            if (Settings.Mode == PlannerMode.Transfer)
            {
                co = PlannerEngine.MakeTransferDraftCo(World, tRq, TransferSpec, Windows[Selected], Propagator, Draft);
            }
            else
            {
                if (rRq == null) { Status = "Найдите маршруты заново."; Draft = null; return false; }
                RouteSolution sel = Routes[Selected];
                co = MultiFlybyPlanner.MakeDraftCo(World, rRq, sel.Spec, sel, Propagator, Draft);
            }

            routine = co.GetEnumerator();
            draftBusy = true;
            Status = "Уточнение в n-теле…";
            Version++;
            return true;
        }

        /// <summary>Выполняет запросы корутины (или забирает результат фонового поиска), пока не выйдет бюджет кадра (мс).</summary>
        public void Tick(double budgetMs)
        {
            if (Searching)
            {
                PollSearch();
                return;
            }

            if (!draftBusy) { return; }
            var sw = Stopwatch.StartNew();
            try
            {
                do
                {
                    if (!routine.MoveNext()) { Finish(); return; }
                    ShootingCorrector.Shot s = routine.Current;
                    s.Ok = s.Model.TryShoot(s.Dv, s.Time, out s.RelPos);
                    Shots++;
                }
                while (sw.Elapsed.TotalMilliseconds < budgetMs);
            }
            catch (Exception e)
            {
                draftBusy = false; routine = null;
                if (Draft != null) { Draft.Valid = false; }
                Status = "Ошибка расчёта: " + e.Message;
            }

            Version++;
        }

        private void Finish()
        {
            draftBusy = false; routine = null;
            if (Draft.Valid)
            {
                Status = Draft.Preliminary ? "План готов (ОРИЕНТИРОВОЧНО: окно далеко)." : "План готов.";
                if (!string.IsNullOrEmpty(Draft.Note)) { Status += " " + Draft.Note; }
            }
            else { Status = Draft.Note.Length > 0 ? Draft.Note : "План построить не удалось."; }

            Version++;
        }

        public void Cancel()
        {
            bool changed = false;
            if (Searching)
            {
                searchCancelled = true;
                CancellationTokenSource cts = searchCts;
                if (cts != null) { try { cts.Cancel(); } catch (ObjectDisposedException) { } }
                Status = "Отменено.";
                changed = true;
            }

            if (draftBusy)
            {
                draftBusy = false; routine = null; Status = "Отменено.";
                changed = true;
            }

            if (changed) { Version++; }
        }

        // -------------------------------------------------------------------------------------------- перенос в план

        public bool CanCommit { get { return !Busy && Draft != null && Draft.Valid; } }

        public int Commit(ManeuverPlan plan)
        {
            if (!CanCommit) { return 0; }
            int n = PlanExport.Apply(plan, Draft, PlannerId, World.UniverseNow);
            Status = "В плане манёвров: " + n;
            Version++;
            return n;
        }

        public int Remove(ManeuverPlan plan)
        {
            int n = plan.RemoveByPlanner(PlannerId);
            Status = n > 0 ? "Манёвры планировщика удалены." : Status;
            Version++;
            return n;
        }

        /// <summary>Родитель общего уровня (для автоматического выбора системы отсчёта карты), −1 если не определён.</summary>
        public int CommonParent
        {
            get { return World != null && FromBody >= 0 ? World.ParentOf(FromBody) : -1; }
        }
    }
}
