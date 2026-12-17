using System;
using System.Collections.Generic;
using System.Threading;
using Galilego.Core;

namespace Galilego.Planning
{
    /// <summary>Заявка на маршрут с гравитационными манёврами: старт (текущая позиция), цель и промежуточные тела.</summary>
    public sealed class RouteRequest
    {
        public int From, To;
        /// <summary>Промежуточные тела: набор (если OptimizeOrder) или порядок обхода (если !OptimizeOrder).</summary>
        public int[] Via = new int[0];
        public bool OptimizeOrder = true;
        public CaptureKind Capture = CaptureKind.Circular;
        public double ArrivalAltitudeM = 400e3, CaptureEccentricity;
        public double SearchSpanS;
        public double MaxFlightDays;          // 0 — не ограничивать полное время перелёта
        public double LeadTimeS = 300d;
        public double ShortHorizonS = 3d * 86400d;
        public int MaxVias = 4;
        public int TopK = 12;
    }

    /// <summary>Движок маршрутов с несколькими пролётами: сборка спецификации, перебор порядков и черновик плана.</summary>
    public static class MultiFlybyPlanner
    {
        /// <summary>
        /// Принятый допуск промаха n-body-уточнения (м): жёсткий предел вместо прежних 1e6 м.
        /// Стрельба всё ещё целится с допусками лестницы (1e4 м у периапсиса); если итерации
        /// остановились чуть выше них, но промах ≤ 100 км (≪ радиуса планет игры), план
        /// принимается с примечанием; выше — уточнение считается несошедшимся (Preliminary,
        /// патч-коники). 100 км — объявленный гейт (<= 12 % радиуса Metus, <= 9 % Terra).
        /// </summary>
        public const double AcceptMissM = 1e5d;

        public static bool TryBuildSpec(IPlannerWorld w, RouteRequest rq, int[] bodies, double now, double shipRadius,
            out RouteSpec spec, out string why)
        {
            spec = null;
            why = "";
            if (w == null || rq == null || bodies == null || bodies.Length < 2) { why = "Некорректный маршрут."; return false; }
            int stops = bodies.Length;
            int from = rq.From, to = rq.To;
            if (from < 0 || from >= w.BodyCount) { why = "Не определено тело старта."; return false; }
            if (to < 0 || to >= w.BodyCount) { why = "Выберите цель."; return false; }
            if (from == to) { why = "Старт и цель совпадают."; return false; }
            int parent = w.ParentOf(from);
            if (parent < 0 || w.ParentOf(to) != parent)
            {
                why = "v1: старт, пролётные тела и цель должны обращаться вокруг одного тела (планета↔планета, спутник↔спутник).";
                return false;
            }

            for (int i = 1; i < stops - 1; i++)
            {
                int b = bodies[i];
                if (b < 0 || b >= w.BodyCount) { why = "Некорректное промежуточное тело."; return false; }
                if (b == to) { why = "Промежуточное тело совпадает с целью."; return false; }
                if (w.ParentOf(b) != parent) { why = "Тело " + w.BodyName(b) + " обращается вокруг другого тела."; return false; }
            }

            var fromTrack = new BodyTrack(w, from, parent);
            if (!fromTrack.TryEvaluate(now, out Vector3d r0, out Vector3d v0)) { why = "Нет эфемерид тела старта."; return false; }

            var tracks = new IOrbitTrack[stops];
            for (int i = 0; i < stops; i++) { tracks[i] = new BodyTrack(w, bodies[i], parent); }

            spec = new RouteSpec
            {
                MuCentral = w.Mu(parent), MinCentralRadius = 1.05d * w.Radius(parent),
                Bodies = (int[])bodies.Clone(), Tracks = tracks,
                Normal = Vector3d.Cross(r0, v0).Normalized, Prograde = true,
                MuFrom = w.Mu(from), ParkRadiusFrom = shipRadius,
                MuVia = new double[stops], ViaMinPeriapsis = new double[stops],
                ViaSoiRadius = new double[stops], ViaRadius = new double[stops],
                StopSoiRadius = new double[stops],
                MuTo = w.Mu(to), ParkRadiusTo = w.Radius(to) + rq.ArrivalAltitudeM,
                Capture = rq.Capture, CaptureEccentricity = rq.CaptureEccentricity,
                SearchSpanS = rq.SearchSpanS, LeadTimeS = rq.LeadTimeS,
                MaxFlightS = rq.MaxFlightDays > 0d ? rq.MaxFlightDays * 86400d : 0d,
            };

            for (int i = 0; i < stops; i++)
            {
                spec.StopSoiRadius[i] = w.SoiRadius(bodies[i]);
            }

            for (int i = 1; i < stops - 1; i++)
            {
                int b = bodies[i];
                spec.MuVia[i] = w.Mu(b);
                spec.ViaRadius[i] = w.Radius(b);
                spec.ViaMinPeriapsis[i] = w.Radius(b) + w.SafeAltitude(b);
                spec.ViaSoiRadius[i] = w.SoiRadius(b);
            }

            return true;
        }

        /// <summary>Поиск лучших маршрутов по набору промежуточных тел (с перебором порядков, если OptimizeOrder).</summary>
        public static List<RouteSolution> FindRoutes(IPlannerWorld w, RouteRequest rq, double now, double shipRadius, out string why,
            CancellationToken ct = default)
        {
            why = "";
            var all = new List<RouteSolution>();
            if (w == null || rq == null) { why = "Нет мира."; return all; }
            int[] via = rq.Via ?? new int[0];
            if (via.Length == 0) { why = "Добавьте промежуточное тело кнопкой «+»."; return all; }
            if (via.Length > rq.MaxVias) { why = "Слишком много промежуточных тел (до " + rq.MaxVias + ")."; return all; }
            if (rq.From < 0 || rq.From >= w.BodyCount) { why = "Не определено тело старта."; return all; }
            if (rq.To < 0 || rq.To >= w.BodyCount) { why = "Выберите цель."; return all; }
            if (rq.From == rq.To) { why = "Старт и цель совпадают."; return all; }

            int parent = w.ParentOf(rq.From);
            for (int i = 0; i < via.Length; i++)
            {
                int b = via[i];
                if (b < 0 || b >= w.BodyCount) { why = "Некорректное промежуточное тело."; return all; }
                if (b == rq.To) { why = "Промежуточное тело совпадает с целью."; return all; }
                if (w.ParentOf(b) != parent) { why = "Тело " + w.BodyName(b) + " обращается вокруг другого тела."; return all; }
            }

            List<int[]> orders = UniqueOrders(via, rq.OptimizeOrder);
            int perOrder = orders.Count > 1 ? Math.Min(6, rq.TopK) : rq.TopK;
            string lastWhy = "";
            foreach (int[] order in orders)
            {
                ct.ThrowIfCancellationRequested();
                var bodies = new int[order.Length + 2];
                bodies[0] = rq.From;
                Array.Copy(order, 0, bodies, 1, order.Length);
                bodies[bodies.Length - 1] = rq.To;
                if (!TryBuildSpec(w, rq, bodies, now, shipRadius, out RouteSpec spec, out string specWhy))
                {
                    if (string.IsNullOrEmpty(lastWhy)) { lastWhy = specWhy; }
                    continue;
                }

                if (!RouteSearch.DefaultWindows(spec, now, out RouteWindows win))
                {
                    if (string.IsNullOrEmpty(lastWhy)) { lastWhy = "Нет эфемерид для окон поиска."; }
                    continue;
                }

                List<RouteSolution> found = RouteSearch.Search(spec, win, perOrder, ct);
                all.AddRange(found);
            }

            // Сначала выполнимые маршруты (внутри — по ΔV): невыполнимый «недобор» не должен
            // занимать первую строку и автоматически выбираться для построения плана.
            all.Sort(RouteSearch.CompareFeasibleFirst);
            var result = new List<RouteSolution>();
            foreach (RouteSolution sol in all)
            {
                bool duplicate = false;
                foreach (RouteSolution kept in result)
                {
                    if (RouteSearch.SameBodies(kept.Bodies, sol.Bodies) && RouteSearch.CloseInTime(kept, sol)) { duplicate = true; break; }
                }

                if (!duplicate) { result.Add(sol); if (result.Count >= rq.TopK) { break; } }
            }

            if (result.Count == 0)
            {
                if (!string.IsNullOrEmpty(lastWhy)) { why = lastWhy; }
                else if (rq.MaxFlightDays > 0d) { why = "За " + rq.MaxFlightDays.ToString("0.##") + " сут маршрут не найден: увеличьте лимит или измените тела."; }
                else { why = "Маршруты не найдены: измените набор тел или цель."; }
            }

            return result;
        }

        private static List<int[]> UniqueOrders(int[] via, bool optimize)
        {
            var result = new List<int[]>();
            if (!optimize || via.Length <= 1)
            {
                result.Add((int[])via.Clone());
                return result;
            }

            var sorted = (int[])via.Clone();
            Array.Sort(sorted);
            var cur = new int[sorted.Length];
            var used = new bool[sorted.Length];
            const int maxOrders = 24; // 4 промежуточных тела: 4! = 24
            void Rec(int depth)
            {
                if (result.Count >= maxOrders) { return; }
                if (depth == sorted.Length) { result.Add((int[])cur.Clone()); return; }
                for (int i = 0; i < sorted.Length; i++)
                {
                    if (used[i]) { continue; }
                    if (i > 0 && sorted[i] == sorted[i - 1] && !used[i - 1]) { continue; }
                    used[i] = true;
                    cur[depth] = sorted[i];
                    Rec(depth + 1);
                    used[i] = false;
                    if (result.Count >= maxOrders) { return; }
                }
            }

            Rec(0);
            if (result.Count == 0) { result.Add((int[])via.Clone()); }
            return result;
        }

        /// <summary>
        /// Точка входной ветви гиперболы за secondsBefore до периапсиса (СК тела), через гиперболическое
        /// уравнение Кеплера e·sinh H − H = n·t (F-KEP: гиперболическая аномалия). Не зависит от универсального
        /// решателя, который на далёких точках почти параболической/сильно гиперболической дуги теряет сходимость.
        /// </summary>
        public static bool TryHyperbolaBefore(double mu, HyperbolaAtPeriapsis h, double secondsBefore, out Vector3d position)
        {
            position = Vector3d.Zero;
            if (!(mu > 0d) || !(h.Rp > 0d) || !(h.Vp > 0d) || !(secondsBefore >= 0d) || !h.AxisX.IsFinite || !h.MotionY.IsFinite)
            {
                return false;
            }

            double e = (h.Rp * h.Vp * h.Vp / mu) - 1d;
            double e1 = e - 1d;
            if (!(e1 > 1e-12d) || !double.IsFinite(e1))
            {
                return false;
            }

            double a = h.Rp / e1;
            double n = Math.Sqrt(mu / (a * a * a));
            double m = n * secondsBefore;
            if (secondsBefore <= 0d || !(m > 0d))
            {
                position = h.AxisX * h.Rp;
                return position.IsFinite;
            }

            double SinhMinusU(double u)
            {
                if (u > 0.1d) { return Math.Sinh(u) - u; }
                double u2 = u * u, term = u * u2 / 6d, sum = term;
                for (int k = 1; k <= 10; k++)
                {
                    term *= u2 / ((2d * k + 2d) * (2d * k + 3d));
                    sum += term;
                }

                return sum;
            }

            double F(double u) { return (e1 * Math.Sinh(u)) + SinhMinusU(u) - m; }
            double lo = 0d, hi = 1d;
            int guard = 0;
            while (F(hi) < 0d)
            {
                lo = hi;
                hi *= 2d;
                if (++guard > 64 || !double.IsFinite(hi)) { return false; }
            }

            double u = 0.5d * (lo + hi);
            for (int it = 0; it < 80; it++)
            {
                double f = F(u);
                if (f > 0d) { hi = u; } else { lo = u; }
                double df = (e * Math.Cosh(u)) - 1d;
                double next = df > 0d ? u - (f / df) : 0.5d * (lo + hi);
                if (!(next > lo && next < hi)) { next = 0.5d * (lo + hi); }
                if (Math.Abs(next - u) <= 1e-14d * Math.Max(1d, u)) { u = next; break; }
                u = next;
            }

            double sh = Math.Sinh(u);
            double chHalf = Math.Sinh(0.5d * u);
            double x = h.Rp - (a * 2d * chHalf * chHalf); // a(e − cosh u) без вычитания близких e и cosh
            double y = -a * Math.Sqrt(e1 * (e + 1d)) * sh;
            position = (h.AxisX * x) + (h.MotionY * y);
            return position.IsFinite && position.SqrMagnitude < 1e34d;
        }

        public static PlanDraft MakeDraft(IPlannerWorld w, RouteRequest rq, RouteSpec spec, RouteSolution win, IPlannerPropagator prop)
        {
            var d = new PlanDraft();
            ShootingCorrector.Drive(MakeDraftCo(w, rq, spec, win, prop, d));
            return d;
        }

        /// <summary>
        /// Черновик многократного гравманёвра: отлёт → [TCM → пролёт у via_i] × m → TCM → захват.
        /// Патч-коники дают импульсы и цели; n-body по очереди целит каждый участок лестницей целей.
        /// Если уточнение хотя бы одного участка не сошлось, план собирается полностью по патч-коникам.
        /// </summary>
        public static IEnumerable<ShootingCorrector.Shot> MakeDraftCo(IPlannerWorld w, RouteRequest rq, RouteSpec spec,
            RouteSolution win, IPlannerPropagator prop, PlanDraft d)
        {
            if (win == null || !win.Valid || spec == null) { d.Note = "Нет решения маршрута."; yield break; }
            int stops = spec.Bodies.Length;
            int viaCount = stops - 2;
            if (viaCount < 1 || win.Times == null || win.Times.Length != stops || win.Legs == null || win.Legs.Length != stops - 1 || win.Flybys == null || win.Flybys.Length != viaCount)
            {
                d.Note = "Некорректное решение маршрута.";
                yield break;
            }

            double now = w.UniverseNow;
            d.IdealDv = win.Total;
            d.DepartTime = win.Times[0];
            d.ArriveTime = win.Times[stops - 1];

            // Допуск недобора поворота: у первого пролёта фактическая дуга отлёта с текущей орбиты
            // отличается от идеальной круговой парковочной (миллиметры-метры в секунду на границе rp = rpMin);
            // реальный недобор в сотни м/с по-прежнему отменяет план.
            double deficitTol = FlybyPlanner.FlybyDeficitToleranceM + (1e-4d * win.Total);
            for (int i = 0; i < viaCount; i++)
            {
                RouteFlyby rf = win.Flybys[i];
                if (rf.Flyby.PeriapsisRadius > 0d && !rf.Flyby.Feasible && rf.Flyby.DeficitDv > deficitTol)
                {
                    d.Note = "Тело " + w.BodyName(rf.Body) + " не может повернуть вектор настолько (недобор "
                        + rf.Flyby.DeficitDv.ToString("F0") + " м/с). Выберите другой маршрут.";
                    yield break;
                }
            }

            if (!w.TryShipState(out Vector3d sp, out Vector3d sv)) { d.Note = "Нет состояния корабля."; yield break; }
            if (w.ShipBody() != rq.From) { d.Note = "Корабль не в сфере действия тела старта."; yield break; }
            w.TryBodyState(rq.From, now, out Vector3d bp, out Vector3d bv);
            Vector3d rRel = sp - bp, vRel = sv - bv;
            double muA = w.Mu(rq.From), minPer = w.Radius(rq.From) + w.SafeAltitude(rq.From);
            int parent = w.ParentOf(rq.From);

            // 1) отлёт с текущей орбиты к первой остановке
            var leg1 = new TransferSpec
            {
                MuCentral = spec.MuCentral, MinCentralRadius = spec.MinCentralRadius,
                From = spec.Tracks[0], To = spec.Tracks[1], Normal = spec.Normal, Prograde = true,
                MuFrom = spec.MuFrom, ParkRadiusFrom = spec.ParkRadiusFrom, ParkEccentricityFrom = 0d,
                MuTo = spec.MuVia[1] > 0d ? spec.MuVia[1] : spec.MuTo,
                ParkRadiusTo = spec.ViaMinPeriapsis[1] > 0d ? spec.ViaMinPeriapsis[1] : spec.ParkRadiusTo,
                Capture = CaptureKind.None,
            };
            bool exact = prop != null && win.Times[0] - now <= rq.ShortHorizonS;
            double period = 2d * Math.PI * Math.Sqrt(Math.Pow(1d / Math.Abs((2d / rRel.Magnitude) - (vRel.SqrMagnitude / muA)), 3d) / muA);
            double phaseSearch = exact ? 30d * 86400d : 3d * 86400d;
            if (!double.IsFinite(period) || period > phaseSearch) { period = phaseSearch; }
            IShipTrack ship = exact ? (IShipTrack)new NBodyShipTrack(w, prop, rq.From, now, sp, sv) : new KeplerShipTrack(muA, now, rRel, vRel);
            d.Preliminary = !exact && win.Times[0] - now > rq.ShortHorizonS;
            double from = Math.Max(now + rq.LeadTimeS, win.Times[0] - period);
            if (!ShipDeparture.Find(leg1, muA, minPer, ship, win.Times[1], from, Math.Max(from + period, win.Times[0] + period), 600, out DeparturePlan dep))
            {
                d.Note = "Не удалось построить отлёт с текущей орбиты.";
                yield break;
            }

            d.DepartTime = dep.BurnTime;

            // 2) геометрия пролётов у всех промежуточных тел (для первого — по фактической дуге отлёта)
            var flybyResults = new FlybyResult[viaCount];
            var hyp = new HyperbolaAtPeriapsis[viaCount];
            var dvFlyPatched = new Vector3d[viaCount];
            bool anySmallDeficit = false;
            for (int i = 0; i < viaCount; i++)
            {
                int stop = i + 1;
                int body = spec.Bodies[stop];
                double ti = win.Times[stop];
                spec.Tracks[stop].TryEvaluate(ti, out _, out Vector3d vG);
                Vector3d vInfIn;
                if (i == 0) { vInfIn = dep.Transfer.VTransferArr - vG; }
                else { vInfIn = win.Legs[stop - 1].VArr - vG; }
                Vector3d vInfOut = win.Legs[stop].VDep - vG;
                FlybyResult fl = FlybyGeometry.Evaluate(spec.MuVia[stop], spec.ViaMinPeriapsis[stop], spec.ViaSoiRadius[stop], vInfIn, vInfOut);
                if (!(fl.PeriapsisRadius > 0d))
                {
                    d.Note = "Нет геометрии пролёта у " + w.BodyName(body) + ".";
                    yield break;
                }

                if (!fl.Feasible && fl.DeficitDv > deficitTol)
                {
                    d.Note = "С вашей орбиты пролёт у " + w.BodyName(body) + " не стыкуется (недобор "
                        + fl.DeficitDv.ToString("F0") + " м/с). Пересчитайте маршрут.";
                    yield break;
                }

                if (!fl.Feasible) { anySmallDeficit = true; }
                flybyResults[i] = fl;
                hyp[i] = new HyperbolaAtPeriapsis
                {
                    Valid = true, AxisX = fl.PeriapsisDir, MotionY = fl.MotionDir, Rp = fl.PeriapsisRadius,
                    Vp = fl.SpeedPeriIn, Normal = Vector3d.Cross(fl.PeriapsisDir, fl.MotionDir),
                };
                dvFlyPatched[i] = fl.MotionDir * (fl.SpeedPeriOut - fl.SpeedPeriIn);
            }

            if (!CaptureGeometry.TryIncoming(spec.MuTo, win.VInfArr, spec.ParkRadiusTo, spec.Normal, out HyperbolaAtPeriapsis aimB))
            {
                d.Note = "Нет геометрии захвата.";
                yield break;
            }

            double patched = dep.Burn.Dv + win.ArrDv;
            for (int i = 0; i < viaCount; i++) { patched += flybyResults[i].PoweredDv; }
            d.PatchedDv = patched;
            d.FlybyPeriapsisRadius = flybyResults[0].PeriapsisRadius;
            d.FlybyPeriapsisRadii = new double[viaCount];
            for (int i = 0; i < viaCount; i++) { d.FlybyPeriapsisRadii[i] = flybyResults[i].PeriapsisRadius; }
            if (anySmallDeficit)
            {
                d.Note = "Небольшой недобор поворота закрывается коррекцией (n-body уточнение).";
            }

            // 3) n-body уточнение: цепочка выстрелов по участкам
            int corrCount = viaCount + 1;
            var corrTimes = new double[corrCount];
            var corrDv = new Vector3d[corrCount];
            var corrPos = new Vector3d[corrCount];
            var corrVel = new Vector3d[corrCount];
            var flyPos = new Vector3d[viaCount];
            var flyVel = new Vector3d[viaCount];
            var flyDv = new Vector3d[viaCount];
            Vector3d capPos = Vector3d.Zero, capVel = Vector3d.Zero;
            Vector3d dvDep = dep.Burn.DvWorld, dvDepFixed = dep.Burn.DvWorld;
            double missBefore = double.NaN, lastMiss = double.NaN;
            bool refined = false;

            double tTcm0 = dep.BurnTime + (0.4d * (win.Times[1] - dep.BurnTime));
            corrTimes[0] = tTcm0;
            for (int i = 0; i < viaCount; i++)
            {
                double ti = win.Times[i + 1], tn = win.Times[i + 2];
                corrTimes[i + 1] = ti + (0.4d * (tn - ti));
            }

            if (prop != null)
            {
                const double dayS = 86400d;
                bool ok = true;
                w.TryBodyState(rq.From, dep.BurnTime, out Vector3d bpD, out Vector3d bvD);
                Vector3d p0 = bpD + dep.RShip, v0 = bvD + dep.VShip;

                // 3.1 отлёт min-norm к дальней точке входной гиперболы первого пролёта
                int firstViaBody = spec.Bodies[1];
                if (!TryHyperbolaBefore(spec.MuVia[1], hyp[0], 5d * dayS, out Vector3d farG)
                    || !TryHyperbolaBefore(spec.MuVia[1], hyp[0], 0.5d * dayS, out Vector3d midG))
                {
                    d.Note = "Нет геометрии наведения на первый пролёт.";
                    yield break;
                }
                var m1 = new PlanShootingModel(w, prop, firstViaBody, dep.BurnTime, p0, v0);
                var s0 = new ShootingCorrector.Shot { Model = m1, Dv = dvDep, Time = win.Times[1] };
                yield return s0;
                missBefore = s0.Ok ? (s0.RelPos - hyp[0].PeriapsisPosition).Magnitude : double.NaN;
                var resA = new ShootingCorrector.Result();
                foreach (ShootingCorrector.Shot sh in ShootingCorrector.SolveCo(m1, win.Times[1] - (5d * dayS), dvDep, farG, 5e8d, 8, 0.05d, resA))
                {
                    yield return sh;
                }

                dvDepFixed = resA.Dv;
                var m1b = new PlanShootingModel(w, prop, firstViaBody, dep.BurnTime, p0, v0) { VariableTime = tTcm0 };
                m1b.Fixed.Add((dep.BurnTime, dvDepFixed));
                var ladder1 = new[]
                {
                    new ShootingCorrector.Aim { Time = win.Times[1] - (5d * dayS), Position = farG, ToleranceM = 1e6d },
                    new ShootingCorrector.Aim { Time = win.Times[1] - (0.5d * dayS), Position = midG, ToleranceM = 5e4d },
                    new ShootingCorrector.Aim { Time = win.Times[1], Position = hyp[0].PeriapsisPosition, ToleranceM = 1e4d },
                };
                var res1 = new ShootingCorrector.Result();
                foreach (ShootingCorrector.Shot sh in ShootingCorrector.SolveLadderCo(m1b, Vector3d.Zero, ladder1, 12, 0.01d, res1))
                {
                    yield return sh;
                }

                corrDv[0] = res1.Dv;
                lastMiss = res1.Miss;
                if (res1.Ok || (double.IsFinite(res1.Miss) && res1.Miss <= AcceptMissM))
                {
                    if (!res1.Ok)
                    {
                        d.Note = "Первый участок: промах " + (res1.Miss / 1e3).ToString("F0")
                            + " км (допуск лестницы не достигнут, но ≤ " + (AcceptMissM / 1e3).ToString("F0") + " км).";
                    }

                    dvDep = dvDepFixed;
                    prop.TryPropagate(dep.BurnTime, p0, v0 + dvDep, tTcm0, out Vector3d wp0, out Vector3d wv0);
                    corrPos[0] = wp0; corrVel[0] = wv0;
                    prop.TryPropagate(tTcm0, wp0, wv0 + corrDv[0], win.Times[1], out Vector3d wpFly0, out Vector3d wvFly0);
                    flyPos[0] = wpFly0; flyVel[0] = wvFly0;

                    for (int i = 0; i < viaCount && ok; i++)
                    {
                        int stop = i + 1;
                        int viaBody = spec.Bodies[stop];
                        double ti = win.Times[stop];
                        w.TryBodyState(viaBody, ti, out _, out Vector3d bvG);
                        Vector3d vRelG = flyVel[i] - bvG;
                        flyDv[i] = vRelG.Normalized * (flybyResults[i].SpeedPeriOut - vRelG.Magnitude);

                        int nextStop = stop + 1;
                        double tNext = win.Times[nextStop];
                        double tC = ti + (0.4d * (tNext - ti));
                        corrTimes[i + 1] = tC;
                        Vector3d postPos = flyPos[i], postVel = flyVel[i] + flyDv[i];
                        bool lastLeg = nextStop == stops - 1;

                        if (lastLeg)
                        {
                            if (!TryHyperbolaBefore(spec.MuTo, aimB, 20d * dayS, out Vector3d farB)
                                || !TryHyperbolaBefore(spec.MuTo, aimB, 2d * dayS, out Vector3d midB))
                            {
                                d.Note = "Нет геометрии наведения на цель.";
                                ok = false;
                                break;
                            }
                            var m = new PlanShootingModel(w, prop, rq.To, ti, postPos, postVel) { VariableTime = tC };
                            var ladder = new[]
                            {
                                new ShootingCorrector.Aim { Time = tNext - (20d * dayS), Position = farB, ToleranceM = 1e6d },
                                new ShootingCorrector.Aim { Time = tNext - (2d * dayS), Position = midB, ToleranceM = 5e4d },
                                new ShootingCorrector.Aim { Time = tNext, Position = aimB.PeriapsisPosition, ToleranceM = 1e4d },
                            };
                            var res = new ShootingCorrector.Result();
                            foreach (ShootingCorrector.Shot sh in ShootingCorrector.SolveLadderCo(m, Vector3d.Zero, ladder, 12, 0.01d, res))
                            {
                                yield return sh;
                            }

                            corrDv[i + 1] = res.Dv;
                            lastMiss = res.Miss;
                            if (res.Ok || (double.IsFinite(res.Miss) && res.Miss <= AcceptMissM))
                            {
                                if (!res.Ok)
                                {
                                    d.Note = "Последний участок: промах " + (res.Miss / 1e3).ToString("F0")
                                        + " км (допуск лестницы не достигнут, но ≤ " + (AcceptMissM / 1e3).ToString("F0") + " км).";
                                }

                                prop.TryPropagate(ti, postPos, postVel, tC, out Vector3d wpC, out Vector3d wvC);
                                corrPos[i + 1] = wpC; corrVel[i + 1] = wvC;
                                prop.TryPropagate(tC, wpC, wvC + corrDv[i + 1], tNext, out capPos, out capVel);
                            }
                            else
                            {
                                d.Note = "n-body уточнение последнего участка не сошлось (промах "
                                    + (double.IsFinite(res.Miss) ? (res.Miss / 1e3).ToString("F0") + " км" : "нет сходимости") + ").";
                                ok = false;
                            }
                        }
                        else
                        {
                            int nextBody = spec.Bodies[nextStop];
                            HyperbolaAtPeriapsis nextHyp = hyp[i + 1];
                            if (!TryHyperbolaBefore(spec.MuVia[nextStop], nextHyp, 5d * dayS, out Vector3d farNext)
                                || !TryHyperbolaBefore(spec.MuVia[nextStop], nextHyp, 0.5d * dayS, out Vector3d midNext))
                            {
                                d.Note = "Нет геометрии наведения на следующий пролёт.";
                                ok = false;
                                break;
                            }
                            var m = new PlanShootingModel(w, prop, nextBody, ti, postPos, postVel) { VariableTime = tC };
                            var ladder = new[]
                            {
                                new ShootingCorrector.Aim { Time = tNext - (5d * dayS), Position = farNext, ToleranceM = 1e6d },
                                new ShootingCorrector.Aim { Time = tNext - (0.5d * dayS), Position = midNext, ToleranceM = 5e4d },
                                new ShootingCorrector.Aim { Time = tNext, Position = nextHyp.PeriapsisPosition, ToleranceM = 1e4d },
                            };
                            var res = new ShootingCorrector.Result();
                            foreach (ShootingCorrector.Shot sh in ShootingCorrector.SolveLadderCo(m, Vector3d.Zero, ladder, 12, 0.01d, res))
                            {
                                yield return sh;
                            }

                            corrDv[i + 1] = res.Dv;
                            lastMiss = res.Miss;
                            if (res.Ok || (double.IsFinite(res.Miss) && res.Miss <= AcceptMissM))
                            {
                                if (!res.Ok)
                                {
                                    d.Note = "Участок " + (stop + 1) + ": промах " + (res.Miss / 1e3).ToString("F0")
                                        + " км (допуск лестницы не достигнут, но ≤ " + (AcceptMissM / 1e3).ToString("F0") + " км).";
                                }

                                prop.TryPropagate(ti, postPos, postVel, tC, out Vector3d wpC, out Vector3d wvC);
                                corrPos[i + 1] = wpC; corrVel[i + 1] = wvC;
                                prop.TryPropagate(tC, wpC, wvC + corrDv[i + 1], tNext, out Vector3d wpNext, out Vector3d wvNext);
                                flyPos[i + 1] = wpNext; flyVel[i + 1] = wvNext;
                            }
                            else
                            {
                                d.Note = "n-body уточнение участка " + (stop + 1) + " не сошлось (промах "
                                    + (double.IsFinite(res.Miss) ? (res.Miss / 1e3).ToString("F0") + " км" : "нет сходимости") + ").";
                                ok = false;
                            }
                        }
                    }
                }
                else
                {
                    d.Note = "n-body уточнение участка 1 не сошлось (промах "
                        + (double.IsFinite(res1.Miss) ? (res1.Miss / 1e3).ToString("F0") + " км" : "нет сходимости") + ").";
                    ok = false;
                }

                refined = ok;
            }

            d.MissBeforeM = missBefore;
            d.MissAfterM = lastMiss;
            d.Refined = refined;

            // 4) сборка списка импульсов (n-body или полностью патч-коники)
            if (!refined)
            {
                // Неуточнённый (патч-кониковый) план всегда помечается Preliminary: корректор
                // не подтвердил его в n-body, и это не должно скрываться.
                d.Preliminary = true;
                for (int i = 0; i < corrCount; i++) { corrDv[i] = Vector3d.Zero; }
                dvDep = dep.Burn.DvWorld;
                for (int i = 0; i < viaCount; i++) { flyDv[i] = dvFlyPatched[i]; }

                // КОРРЕКЦИЯ 1 — на дуге отлёта (Ламберт от старта к первому телу)
                if (UniversalKepler.TryPropagate(spec.MuCentral, dep.Transfer.RFrom, dep.Transfer.VTransferDep, tTcm0 - dep.BurnTime, out Vector3d r1, out Vector3d vv1)
                    && w.TryBodyState(parent, tTcm0, out Vector3d pp1, out Vector3d pv1))
                {
                    corrPos[0] = pp1 + r1; corrVel[0] = pv1 + vv1;
                }

                for (int i = 0; i < viaCount; i++)
                {
                    int stop = i + 1;
                    int body = spec.Bodies[stop];
                    double ti = win.Times[stop];
                    w.TryBodyState(body, ti, out Vector3d bpG, out Vector3d bvG);
                    flyPos[i] = bpG + hyp[i].PeriapsisPosition;
                    flyVel[i] = bvG + hyp[i].PeriapsisVelocity;

                    // коррекция после этого пролёта — на следующей дуге Ламберта
                    int nextStop = stop + 1;
                    double tC = corrTimes[i + 1];
                    RouteLeg nextLeg = win.Legs[stop];
                    if (UniversalKepler.TryPropagate(spec.MuCentral, nextLeg.R0, nextLeg.VDep, tC - ti, out Vector3d rn, out Vector3d vvn)
                        && w.TryBodyState(parent, tC, out Vector3d ppn, out Vector3d pvn))
                    {
                        corrPos[i + 1] = ppn + rn; corrVel[i + 1] = pvn + vvn;
                    }
                }

                w.TryBodyState(rq.To, win.Times[stops - 1], out Vector3d bpB, out Vector3d bvB);
                capPos = bpB + aimB.PeriapsisPosition;
                capVel = bvB + aimB.PeriapsisVelocity;
            }

            void Add(ImpulseRole role, double t, int frame, Vector3d dv, string label, Vector3d wp, Vector3d wv)
            {
                w.TryBodyState(frame, t, out Vector3d fb, out Vector3d fv);
                d.Impulses.Add(new PlannedImpulse
                {
                    Role = role, Time = t, FrameBody = frame, DvWorld = dv,
                    RelPos = wp - fb, RelVel = wv - fv, WorldPos = wp, WorldVel = wv, Label = label,
                });
            }

            w.TryBodyState(rq.From, dep.BurnTime, out Vector3d bpA, out Vector3d bvA);
            Add(ImpulseRole.Departure, dep.BurnTime, rq.From, dvDep, "ОТЛЁТ", bpA + dep.RShip, bvA + dep.VShip);
            Add(ImpulseRole.Correction, corrTimes[0], parent, corrDv[0], "КОРРЕКЦИЯ 1", corrPos[0], corrVel[0]);
            for (int i = 0; i < viaCount; i++)
            {
                int stop = i + 1;
                int body = spec.Bodies[stop];
                string name = (w.BodyName(body) ?? "тело").ToUpperInvariant();
                Add(ImpulseRole.FlybyBurn, win.Times[stop], body, flyDv[i], "ПЕРИАПСИС: " + name, flyPos[i], flyVel[i]);
                Add(ImpulseRole.Correction, corrTimes[i + 1], parent, corrDv[i + 1], "КОРРЕКЦИЯ " + (i + 2), corrPos[i + 1], corrVel[i + 1]);
            }

            if (rq.Capture != CaptureKind.None)
            {
                w.TryBodyState(rq.To, win.Times[stops - 1], out Vector3d bpC, out Vector3d bvC);
                Vector3d vRelC = capVel - bvC, rRelC = capPos - bpC;
                if (rRelC.Magnitude > 1e-6d)
                {
                    double vT = rq.Capture == CaptureKind.Elliptic
                        ? Math.Sqrt(spec.MuTo * (1d + rq.CaptureEccentricity) / rRelC.Magnitude)
                        : Math.Sqrt(spec.MuTo / rRelC.Magnitude);
                    Add(ImpulseRole.Capture, win.Times[stops - 1], rq.To, PlannerEngine.CaptureBurn(rRelC, vRelC, vT), "ЗАХВАТ", capPos, capVel);
                }
            }

            d.RefinedDv = d.TotalDv;
            d.Valid = true;
        }
    }
}
