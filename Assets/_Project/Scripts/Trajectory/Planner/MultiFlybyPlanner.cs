using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Galilego.Core;

namespace Galilego.Planning
{
    /// <summary>Заявка на маршрут с гравитационными манёврами: старт (текущая позиция), цель и промежуточные тела.</summary>
    public sealed class RouteRequest
    {
        public int From, To;
        /// <summary>Промежуточные тела: набор (если OptimizeOrder) или порядок обхода (если !OptimizeOrder).
        /// В авто-режиме (AutoVias = true) игрок список не задаёт — движок подбирает тела и порядок сам.</summary>
        public int[] Via = new int[0];
        public bool OptimizeOrder = true;
        /// <summary>Авто-подбор пролётных тел: Via игнорируется, кандидаты и последовательности ищет AutoRouteSearch.</summary>
        public bool AutoVias;
        public CaptureKind Capture = CaptureKind.Circular;
        public double ArrivalAltitudeM = 400e3, CaptureEccentricity;
        public double SearchSpanS;
        /// <summary>Абсолютное начало окна поиска дат отлёта (секунды мира); 0 — now + LeadTimeS.</summary>
        public double SearchStartS;
        /// <summary>Считать таблицы Ламберта без вложенного Parallel.For (параллельный скан окон стенда).</summary>
        public bool SerialLegTables;
        /// <summary>Ускоренный скан широкого диапазона дат (меньше стартов/итераций уточнения).</summary>
        public bool FastScan;
        public double MaxFlightDays;          // 0 — не ограничивать полное время перелёта
        /// <summary>Абсолютный предел времени прибытия (секунды от эпохи мира), 0 — нет.
        /// Не даёт планировщику улететь за конец запечённой эфемериды.</summary>
        public double MaxArrivalTimeS;
        public double LeadTimeS = 300d;
        public double ShortHorizonS = 3d * 86400d;
        public int MaxVias = 4;
        public int TopK = 12;
        /// <summary>Снимок состояния корабля относительно тела старта на момент now (для фонового поиска: TryShipState/ShipBody только главный поток).</summary>
        public bool HasShipSnapshot;
        public Vector3d ShipRelPosAtNow, ShipRelVelAtNow;
        /// <summary>Прогресс широкого скана дат (выполнено окон, всего окон, начало окна); вызывается из фонового потока.</summary>
        public Action<int, int, double> Progress;
    }

    /// <summary>Движок маршрутов с несколькими пролётами: сборка спецификации, перебор порядков и черновик плана.</summary>
    public static class MultiFlybyPlanner
    {
        /// <summary>
        /// Принятый допуск промаха n-body-уточнения (м): жёсткий предел вместо прежних 1e6 м.
        /// Финальная цель лестницы у периапсиса — 100 м (как у прямого захвата); если итерации
        /// остановились выше неё, но промах ≤ 100 км, план принимается с примечанием только
        /// после проверки фактического периапсиса и роста ΔV; выше — уточнение не сошлось
        /// (Preliminary, патч-коники).
        /// </summary>
        public const double AcceptMissM = 1e5d;

        /// <summary>Допуск финального наведения на периапсис пролёта/захвата (м).</summary>
        internal const double FlybyPeriToleranceM = 100d;

        /// <summary>
        /// Допустимый рост ΔV после n-body-коррекции относительно патч-конической оценки:
        /// max(100 м/с, 5 % от PatchedDv). Превышение означает, что локальный корректор
        /// «дотянул» план ценой другого манёвра (типично для слабого дальнего пролёта, где
        /// патч-коника считает встречу мгновенной) — план откатывается к патч-коникам и
        /// помечается Preliminary, а не экспортируется молча дороже найденного маршрута.
        /// </summary>
        internal const double MaxNBodyDvGrowthFraction = 0.05d;
        internal const double MaxNBodyDvGrowthFloorM = 100d;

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
                SearchSpanS = rq.SearchSpanS, SearchStartS = rq.SearchStartS, SerialLegTables = rq.SerialLegTables, FastScan = rq.FastScan,
                LeadTimeS = rq.LeadTimeS,
                MaxFlightS = rq.MaxFlightDays > 0d ? rq.MaxFlightDays * 86400d : 0d,
                MaxTimeS = rq.MaxArrivalTimeS > 0d ? rq.MaxArrivalTimeS : 0d,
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

        /// <summary>
        /// Автоматический горизонт длительности тура для режима без лимита времени (сутки).
        /// Чистый минимум ΔV без ограничения времени вырожден: чем медленнее перелёт, тем меньше
        /// скорость подхода к цели и тем дешевле торможение, поэтому оптимум уходит в столетние
        /// однопериодные дуги. Горизонт оцениваем по геометрии набора тел (не зависит от порядка
        /// обхода, чтобы «лучший порядок» сравнивать честно): 450 сут · √(Σ хоманновских времён
        /// между соседними по большой полуоси телами маршрута, лет). Калибровка: Земля→Юпитер→Сатурн
        /// ≈ 4.4 г, Земля→Юпитер→Сатурн→Уран→Нептун ≈ 12.4 г. Уточняется абсолютным горизонтом
        /// эфемерид (MaxTimeS) в контроллере/поиске.
        /// </summary>
        public static double SuggestAutoFlightDays(IPlannerWorld w, int from, int to, int[] vias, double now)
        {
            if (w == null || from < 0 || from >= w.BodyCount || to < 0 || to >= w.BodyCount || from == to) { return 0d; }
            int parent = w.ParentOf(from);
            if (parent < 0 || w.ParentOf(to) != parent) { return 0d; }
            double mu = w.Mu(parent);
            if (!(mu > 0d)) { return 0d; }
            if (!w.TryBodyState(parent, now, out Vector3d pp, out Vector3d pv)) { return 0d; }

            var ids = new List<int>();
            void AddUnique(int b)
            {
                if (b < 0 || b >= w.BodyCount) { return; }
                if (w.ParentOf(b) != parent) { return; }
                if (!ids.Contains(b)) { ids.Add(b); }
            }

            AddUnique(from);
            AddUnique(to);
            if (vias != null)
            {
                for (int i = 0; i < vias.Length; i++) { AddUnique(vias[i]); }
            }

            if (ids.Count < 2) { return 0d; }
            var axes = new List<double>();
            for (int i = 0; i < ids.Count; i++)
            {
                if (!w.TryBodyState(ids[i], now, out Vector3d p, out Vector3d v)) { return 0d; }
                double r = (p - pp).Magnitude;
                if (!(r > 0d)) { return 0d; }
                double invA = (2d / r) - ((v - pv).SqrMagnitude / mu);
                if (invA > 0d)
                {
                    axes.Add(1d / invA);
                }
            }

            if (axes.Count < 2) { return 0d; }
            axes.Sort();
            double sumHohmannYears = 0d;
            for (int i = 0; i + 1 < axes.Count; i++)
            {
                double aT = 0.5d * (axes[i] + axes[i + 1]);
                double h = Math.PI * Math.Sqrt((aT * aT * aT) / mu);
                sumHohmannYears += h / (365.25d * 86400d);
            }

            if (!(sumHohmannYears > 0d) || !double.IsFinite(sumHohmannYears)) { return 0d; }
            double days = 450d * Math.Sqrt(sumHohmannYears);
            return double.IsFinite(days) && days > 0d ? days : 0d;
        }

        /// <summary>
        /// Авто-горизонт для режима без списка пролётных тел: оценивает геометрию по старту, цели
        /// и автоматически отобранным телам-кандидатам (между их орбитами и рядом с ними).
        /// </summary>
        public static double SuggestAutoFlightDaysAuto(IPlannerWorld w, int from, int to, double now)
        {
            int[] candidates = AutoRouteSearch.SelectCandidateBodies(w, from, to, now);
            return SuggestAutoFlightDays(w, from, to, candidates, now);
        }

        /// <summary>Поиск лучших маршрутов по набору промежуточных тел (с перебором порядков, если OptimizeOrder).</summary>
        public static List<RouteSolution> FindRoutes(IPlannerWorld w, RouteRequest rq, double now, double shipRadius, out string why,
            CancellationToken ct = default)
        {
            why = "";
            if (w == null || rq == null) return new List<RouteSolution>();
            if (rq.AutoVias)
            {
                return AutoRouteSearch.FindRoutes(w, rq, now, shipRadius, out why, ct);
            }
            // Широкое окно отлёта (стенд просит искать лучшую дату по всему интервалу эфемерид):
            // штатный DefaultWindows берёт 1.5 синодического периода от now, поэтому режем диапазон
            // на перекрывающиеся окна ~4 периода и считаем их по очереди (внутри окна таблицы
            // Ламберта уже параллельны), затем сливаем по ΔV.
            if (!(rq.SearchSpanS > 0d))
            {
                return FindRoutesSingle(w, rq, now, shipRadius, out why, ct);
            }

            double defaultSpan = DefaultChunkSpan(w, rq, now, shipRadius);
            if (!(defaultSpan > 0d) || rq.SearchSpanS <= 2.2d * defaultSpan)
            {
                return FindRoutesSingle(w, rq, now, shipRadius, out why, ct);
            }

            int[] via = rq.Via ?? new int[0];
            int stops = via.Length + 2;
            double width = 4d * defaultSpan;
            double t0Lo = rq.SearchStartS > 0d ? rq.SearchStartS : now + Math.Max(0d, rq.LeadTimeS);
            double total = rq.SearchSpanS;
            double t0Hi = t0Lo + total;
            if (rq.MaxArrivalTimeS > 0d)
            {
                double latest = rq.MaxArrivalTimeS - (86400d * Math.Max(1, stops - 1));
                if (t0Hi > latest) { t0Hi = latest; }
            }

            if (!(t0Hi - t0Lo > 2.2d * defaultSpan))
            {
                return FindRoutesSingle(w, rq, now, shipRadius, out why, ct);
            }

            total = t0Hi - t0Lo;
            if (total > width * 64d) { width = total / 64d; }
            var starts = new List<double>();
            if (total <= width * 1.02d)
            {
                starts.Add(t0Lo);
                width = total;
            }
            else
            {
                double step = width * 0.90d;
                int count = (int)Math.Ceiling((total - width) / step) + 1;
                if (count < 2) { count = 2; }
                if (count > 64) { count = 64; }
                double actualStep = (total - width) / (count - 1);
                for (int i = 0; i < count; i++) { starts.Add(t0Lo + (actualStep * i)); }
            }

            return FindRoutesWide(w, rq, now, shipRadius, starts, width, t0Hi, out why, ct);
        }

        private sealed class WideBatchInfo
        {
            public RouteSearch.RouteSeedBatch Batch;
            public RouteSpec Spec;
            public RouteWindows Win;
            public double HardMaxFlightS;
            public int ChunkIndex;
            public int OrderIndex;
        }

        private sealed class WideSeedInfo
        {
            public WideBatchInfo Owner;
            public RouteSearch.RouteSeedCandidate Seed;
            public int SeedIndex;
        }

        private static int CompareSeedIndices(int[] a, int[] b)
        {
            if (ReferenceEquals(a, b)) { return 0; }
            if (a == null) { return b == null ? 0 : 1; }
            if (b == null) { return -1; }
            int n = Math.Min(a.Length, b.Length);
            for (int i = 0; i < n; i++)
            {
                int c = a[i].CompareTo(b[i]);
                if (c != 0) { return c; }
            }

            return a.Length.CompareTo(b.Length);
        }

        private static List<RouteSolution> FindRoutesWide(IPlannerWorld w, RouteRequest rq, double now, double shipRadius,
            List<double> starts, double width, double t0Hi, out string why, CancellationToken ct)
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

            bool haveShip = false;
            Vector3d shipRel = Vector3d.Zero, shipVel = Vector3d.Zero;
            if (rq.HasShipSnapshot)
            {
                shipRel = rq.ShipRelPosAtNow; shipVel = rq.ShipRelVelAtNow;
                haveShip = shipRel.IsFinite && shipVel.IsFinite;
            }
            else if (w.ShipBody() == rq.From && w.TryShipState(out Vector3d sp0, out Vector3d sv0)
                && w.TryBodyState(rq.From, now, out Vector3d bp0, out Vector3d bv0))
            {
                shipRel = sp0 - bp0; shipVel = sv0 - bv0;
                haveShip = shipRel.IsFinite && shipVel.IsFinite;
            }
            if (!haveShip) { why = "Нет состояния корабля."; return all; }

            double departureSlackS = 0d;
            double muFromSlack = w.Mu(rq.From);
            double rSlack = shipRel.Magnitude;
            if (muFromSlack > 0d && rSlack > 0d)
            {
                double invA = (2d / rSlack) - (shipVel.SqrMagnitude / muFromSlack);
                if (invA > 0d)
                {
                    double orbitPeriod = 2d * Math.PI * Math.Sqrt(Math.Pow(1d / invA, 3d) / muFromSlack);
                    if (double.IsFinite(orbitPeriod) && orbitPeriod > 0d)
                    {
                        departureSlackS = Math.Min(orbitPeriod, 3d * 86400d) + 60d;
                    }
                }
            }

            List<int[]> orders = UniqueOrders(via, rq.OptimizeOrder);
            int batchStops = via.Length + 2;
            var batchInfos = new List<WideBatchInfo>();
            string lastWhy = "";
            int chunkCount = starts.Count;
            for (int ci = 0; ci < chunkCount; ci++)
            {
                ct.ThrowIfCancellationRequested();
                double start = starts[ci];
                RouteRequest chunk = CloneRequest(rq);
                chunk.SearchStartS = start;
                chunk.SearchSpanS = Math.Min(width, t0Hi - start);
                // FastScan здесь не форсируется: широкий скан идёт через общий пул стартов
                // и глубокое уточнение лучших из них (см. FindRoutesWide). Явный rq.FastScan
                // лишь слегка уменьшает число стартов/перезапусков, но не режет до 2 стартов.
                for (int oi = 0; oi < orders.Count; oi++)
                {
                    int[] order = orders[oi];
                    ct.ThrowIfCancellationRequested();
                    var bodies = new int[order.Length + 2];
                    bodies[0] = rq.From;
                    Array.Copy(order, 0, bodies, 1, order.Length);
                    bodies[bodies.Length - 1] = rq.To;
                    if (!TryBuildSpec(w, chunk, bodies, now, shipRadius, out RouteSpec spec, out string specWhy))
                    {
                        if (string.IsNullOrEmpty(lastWhy)) { lastWhy = specWhy; }
                        continue;
                    }

                    if (!RouteSearch.DefaultWindows(spec, now, out RouteWindows win))
                    {
                        if (string.IsNullOrEmpty(lastWhy)) { lastWhy = "Нет эфемерид или окно поиска не помещается в доступный интервал времени."; }
                        continue;
                    }

                    double hardMaxFlightS = spec.MaxFlightS;
                    if (hardMaxFlightS > 0d && departureSlackS > 0d)
                    {
                        double slack = Math.Min(departureSlackS, 0.5d * hardMaxFlightS);
                        spec.MaxFlightS = Math.Max(1e-3d, hardMaxFlightS - slack);
                    }

                    int seedBudget = RouteSearch.SeedBudget(batchStops, chunk.FastScan);
                    RouteSearch.RouteSeedBatch batch = RouteSearch.CollectSeeds(spec, win, seedBudget, ct);
                    if (batch == null || batch.Seeds.Count == 0)
                    {
                        spec.MaxFlightS = hardMaxFlightS;
                        continue;
                    }

                    batchInfos.Add(new WideBatchInfo
                    {
                        Batch = batch, Spec = spec, Win = win, HardMaxFlightS = hardMaxFlightS,
                        ChunkIndex = ci, OrderIndex = oi,
                    });
                }

                if (rq.Progress != null)
                {
                    try { rq.Progress(ci + 1, chunkCount, start); } catch { }
                }
            }

            if (batchInfos.Count == 0)
            {
                why = !string.IsNullOrEmpty(lastWhy)
                    ? lastWhy
                    : "Маршруты не найдены (проверено окон отлёта: " + chunkCount.ToString(CultureInfo.InvariantCulture) + ").";
                return all;
            }

            var pool = new List<WideSeedInfo>();
            for (int bi = 0; bi < batchInfos.Count; bi++)
            {
                WideBatchInfo info = batchInfos[bi];
                for (int si = 0; si < info.Batch.Seeds.Count; si++)
                {
                    pool.Add(new WideSeedInfo { Owner = info, Seed = info.Batch.Seeds[si], SeedIndex = si });
                }
            }

            pool.Sort((a, b) =>
            {
                int c = a.Seed.Score.CompareTo(b.Seed.Score);
                if (c != 0) { return c; }
                c = a.Owner.ChunkIndex.CompareTo(b.Owner.ChunkIndex);
                if (c != 0) { return c; }
                c = a.Owner.OrderIndex.CompareTo(b.Owner.OrderIndex);
                if (c != 0) { return c; }
                c = CompareSeedIndices(a.Seed.Indices, b.Seed.Indices);
                if (c != 0) { return c; }
                return a.SeedIndex.CompareTo(b.SeedIndex);
            });

            int globalBudget = RouteSearch.GlobalSeedBudget(batchStops);
            int take = Math.Min(globalBudget, pool.Count);
            var selected = new List<WideSeedInfo>(take + orders.Count);
            for (int i = 0; i < take; i++) { selected.Add(pool[i]); }
            // Для перебора нескольких порядков сохраняем хотя бы лучший старт каждого порядка.
            if (orders.Count > 1)
            {
                var present = new HashSet<int>();
                for (int i = 0; i < selected.Count; i++) { present.Add(selected[i].Owner.OrderIndex); }
                for (int oi = 0; oi < orders.Count; oi++)
                {
                    if (present.Contains(oi)) { continue; }
                    for (int i = 0; i < pool.Count; i++)
                    {
                        if (pool[i].Owner.OrderIndex != oi || selected.Contains(pool[i])) { continue; }
                        selected.Add(pool[i]);
                        break;
                    }
                }
            }
            var refined = new RouteSolution[selected.Count];
            if (selected.Count == 1 || rq.SerialLegTables)
            {
                for (int i = 0; i < selected.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    refined[i] = RouteSearch.RefineSeed(selected[i].Owner.Batch, selected[i].Seed, ct);
                }
            }
            else
            {
                var po = new ParallelOptions { CancellationToken = ct };
                try
                {
                    Parallel.For(0, selected.Count, po, i =>
                    {
                        ct.ThrowIfCancellationRequested();
                        refined[i] = RouteSearch.RefineSeed(selected[i].Owner.Batch, selected[i].Seed, ct);
                    });
                }
                catch (Exception) when (ct.IsCancellationRequested)
                {
                    throw new OperationCanceledException(ct);
                }
            }

            for (int bi = 0; bi < batchInfos.Count; bi++)
            {
                WideBatchInfo info = batchInfos[bi];
                info.Spec.MaxFlightS = info.HardMaxFlightS;
            }

            string firstRejectWhy = "";
            for (int i = 0; i < selected.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                RouteSolution sol = refined[i];
                if (sol == null) { continue; }
                WideSeedInfo ws = selected[i];
                if (ApplyActualDeparture(w, rq, ws.Owner.Spec, sol, now, shipRel, shipVel, ws.Owner.HardMaxFlightS, out string rejectWhy))
                {
                    all.Add(sol);
                }
                else if (string.IsNullOrEmpty(firstRejectWhy))
                {
                    firstRejectWhy = rejectWhy;
                }
            }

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
                else if (!string.IsNullOrEmpty(firstRejectWhy))
                {
                    why = (rq.MaxFlightDays > 0d
                        ? "За " + rq.MaxFlightDays.ToString("0.##", CultureInfo.InvariantCulture) + " сут выполнимый маршрут не найден: "
                        : "") + firstRejectWhy;
                }
                else if (rq.MaxFlightDays > 0d) { why = "За " + rq.MaxFlightDays.ToString("0.##") + " сут маршрут не найден: увеличьте лимит или измените тела."; }
                else { why = "Маршруты не найдены: измените набор тел или цель."; }
            }

            return result;
        }

        private static RouteRequest CloneRequest(RouteRequest rq)
        {
            return new RouteRequest
            {
                From = rq.From, To = rq.To, Via = rq.Via != null ? (int[])rq.Via.Clone() : new int[0],
                AutoVias = rq.AutoVias, OptimizeOrder = rq.OptimizeOrder, Capture = rq.Capture, ArrivalAltitudeM = rq.ArrivalAltitudeM,
                CaptureEccentricity = rq.CaptureEccentricity, SearchSpanS = rq.SearchSpanS, SearchStartS = rq.SearchStartS,
                SerialLegTables = rq.SerialLegTables, FastScan = rq.FastScan,
                MaxFlightDays = rq.MaxFlightDays, MaxArrivalTimeS = rq.MaxArrivalTimeS, LeadTimeS = rq.LeadTimeS,
                ShortHorizonS = rq.ShortHorizonS, MaxVias = rq.MaxVias, TopK = rq.TopK,
                HasShipSnapshot = rq.HasShipSnapshot, ShipRelPosAtNow = rq.ShipRelPosAtNow, ShipRelVelAtNow = rq.ShipRelVelAtNow,
            };
        }

        /// <summary>Ширина штатного окна отлёта (1.5 maxSyn): 0 — геометрия недоступна.</summary>
        private static double DefaultChunkSpan(IPlannerWorld w, RouteRequest rq, double now, double shipRadius)
        {
            int[] via = rq.Via ?? new int[0];
            if (via.Length == 0) { return 0d; }
            var bodies = new int[via.Length + 2];
            bodies[0] = rq.From;
            Array.Copy(via, 0, bodies, 1, via.Length);
            bodies[bodies.Length - 1] = rq.To;
            RouteRequest probe = CloneRequest(rq);
            probe.SearchSpanS = 0d;
            probe.SearchStartS = 0d;
            if (!TryBuildSpec(w, probe, bodies, now, shipRadius, out RouteSpec spec, out _)) { return 0d; }
            if (!RouteSearch.DefaultWindows(spec, now, out RouteWindows win)) { return 0d; }
            double span = win.Hi[0] - win.Lo[0];
            return span > 0d && double.IsFinite(span) ? span : 0d;
        }

        private static List<RouteSolution> FindRoutesSingle(IPlannerWorld w, RouteRequest rq, double now, double shipRadius, out string why,
            CancellationToken ct)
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

            // Снимок орбиты корабля: основной поток (PlannerController) кладёт его в RouteRequest,
            // чтобы фоновый поиск не трогал TryShipState/ShipBody (они не потокобезопасны).
            bool haveShip = false;
            Vector3d shipRel = Vector3d.Zero, shipVel = Vector3d.Zero;
            if (rq.HasShipSnapshot)
            {
                shipRel = rq.ShipRelPosAtNow; shipVel = rq.ShipRelVelAtNow;
                haveShip = shipRel.IsFinite && shipVel.IsFinite;
            }
            else if (w.ShipBody() == rq.From && w.TryShipState(out Vector3d sp0, out Vector3d sv0)
                && w.TryBodyState(rq.From, now, out Vector3d bp0, out Vector3d bv0))
            {
                shipRel = sp0 - bp0; shipVel = sv0 - bv0;
                haveShip = shipRel.IsFinite && shipVel.IsFinite;
            }
            if (!haveShip) { why = "Нет состояния корабля."; return all; }

            // Фактический отлёт с орбиты корабля ищется в окне [T0 − период, T0 + период], поэтому он
            // может сдвинуться раньше оптимума маршрута на период орбиты. Оптимизатор ΔV при
            // ограничении времени всегда ложится на саму границу лимита, и без запаса такой маршрут
            // после пересчёта отлёта отвергался целиком («выходит за заданный лимит»). Оставляем
            // запас под сдвиг в поиске, а приёмку сравниваем с полным лимитом.
            double departureSlackS = 0d;
            double muFromSlack = w.Mu(rq.From);
            double rSlack = shipRel.Magnitude;
            if (muFromSlack > 0d && rSlack > 0d)
            {
                double invA = (2d / rSlack) - (shipVel.SqrMagnitude / muFromSlack);
                if (invA > 0d)
                {
                    double orbitPeriod = 2d * Math.PI * Math.Sqrt(Math.Pow(1d / invA, 3d) / muFromSlack);
                    if (double.IsFinite(orbitPeriod) && orbitPeriod > 0d)
                    {
                        departureSlackS = Math.Min(orbitPeriod, 3d * 86400d) + 60d;
                    }
                }
            }

            List<int[]> orders = UniqueOrders(via, rq.OptimizeOrder);
            int perOrder = orders.Count > 1 ? Math.Min(8, rq.TopK) : rq.TopK;
            string lastWhy = "";
            string firstRejectWhy = "";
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
                    if (string.IsNullOrEmpty(lastWhy)) { lastWhy = "Нет эфемерид или окно поиска не помещается в доступный интервал времени."; }
                    continue;
                }

                double hardMaxFlightS = spec.MaxFlightS;
                if (hardMaxFlightS > 0d && departureSlackS > 0d)
                {
                    double slack = Math.Min(departureSlackS, 0.5d * hardMaxFlightS);
                    spec.MaxFlightS = Math.Max(1e-3d, hardMaxFlightS - slack);
                }

                List<RouteSolution> found = RouteSearch.Search(spec, win, perOrder, ct);
                spec.MaxFlightS = hardMaxFlightS;
                foreach (RouteSolution sol in found)
                {
                    ct.ThrowIfCancellationRequested();
                    if (ApplyActualDeparture(w, rq, spec, sol, now, shipRel, shipVel, hardMaxFlightS, out string rejectWhy))
                    {
                        all.Add(sol);
                    }
                    else if (string.IsNullOrEmpty(firstRejectWhy))
                    {
                        firstRejectWhy = rejectWhy;
                    }
                }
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
                else if (!string.IsNullOrEmpty(firstRejectWhy))
                {
                    why = (rq.MaxFlightDays > 0d
                        ? "За " + rq.MaxFlightDays.ToString("0.##", CultureInfo.InvariantCulture) + " сут выполнимый маршрут не найден: "
                        : "") + firstRejectWhy;
                }
                else if (rq.MaxFlightDays > 0d) { why = "За " + rq.MaxFlightDays.ToString("0.##") + " сут маршрут не найден: увеличьте лимит или измените тела."; }
                else { why = "Маршруты не найдены: измените набор тел или цель."; }
            }

            return result;
        }

        /// <summary>
        /// Пересчитывает кандидата маршрута по РЕАЛЬНОЙ текущей орбите корабля: ShipDeparture и
        /// геометрия первого пролёта те же, что в MakeDraftCo. Кандидаты, которые нельзя построить
        /// из текущей орбиты (отлёт не найден, недобор поворота у первого/любого via, выход за
        /// лимит времени), отбрасываются; стоимость и Feasible обновляются до сортировки.
        /// </summary>
        private static bool ApplyActualDeparture(IPlannerWorld w, RouteRequest rq, RouteSpec spec, RouteSolution sol,
            double now, Vector3d shipRel, Vector3d shipVel, double maxFlightS, out string why)
        {
            why = "";
            if (sol == null || !sol.Valid || sol.Flybys == null || sol.Flybys.Length == 0
                || sol.Legs == null || sol.Legs.Length < 2 || sol.Times == null || sol.Times.Length < 3)
            {
                why = "Некорректный кандидат маршрута.";
                return false;
            }

            double muA = w.Mu(rq.From), minPer = w.Radius(rq.From) + w.SafeAltitude(rq.From);
            var leg1 = new TransferSpec
            {
                MuCentral = spec.MuCentral, MinCentralRadius = spec.MinCentralRadius,
                From = spec.Tracks[0], To = spec.Tracks[1], Normal = spec.Normal, Prograde = true,
                MuFrom = spec.MuFrom, ParkRadiusFrom = spec.ParkRadiusFrom, ParkEccentricityFrom = 0d,
                MuTo = spec.MuVia[1] > 0d ? spec.MuVia[1] : spec.MuTo,
                ParkRadiusTo = spec.ViaMinPeriapsis[1] > 0d ? spec.ViaMinPeriapsis[1] : spec.ParkRadiusTo,
                Capture = CaptureKind.None,
            };
            double period = 2d * Math.PI * Math.Sqrt(Math.Pow(1d / Math.Abs((2d / shipRel.Magnitude) - (shipVel.SqrMagnitude / muA)), 3d) / muA);
            double phaseSearch = 3d * 86400d;
            if (!double.IsFinite(period) || period > phaseSearch) { period = phaseSearch; }
            IShipTrack ship = new KeplerShipTrack(muA, now, shipRel, shipVel);
            double from = Math.Max(now + rq.LeadTimeS, sol.Times[0] - period);
            if (!ShipDeparture.Find(leg1, muA, minPer, ship, sol.Times[1], from, Math.Max(from + period, sol.Times[0] + period), 600, out DeparturePlan dep))
            {
                why = "Не удалось построить отлёт с текущей орбиты.";
                return false;
            }

            if (maxFlightS > 0d && (sol.Times[sol.Times.Length - 1] - dep.BurnTime) > maxFlightS + 1e-3d)
            {
                why = "Отлёт с текущей орбиты выходит за лимит времени перелёта ("
                    + (maxFlightS / 86400d).ToString("0.##", CultureInfo.InvariantCulture) + " сут).";
                return false;
            }

            if (!spec.Tracks[1].TryEvaluate(sol.Times[1], out _, out Vector3d vG))
            {
                why = "Нет эфемерид первого пролётного тела.";
                return false;
            }

            Vector3d vInfIn = dep.Transfer.VTransferArr - vG;
            Vector3d vInfOut = sol.Legs[1].VDep - vG;
            FlybyResult fl = FlybyGeometry.Evaluate(spec.MuVia[1], spec.ViaMinPeriapsis[1], spec.ViaSoiRadius[1], vInfIn, vInfOut);
            if (!(fl.PeriapsisRadius > 0d) || !double.IsFinite(fl.PoweredDv + fl.DeficitDv))
            {
                why = "Нет геометрии первого пролёта с текущей орбиты.";
                return false;
            }

            double flybyDv = fl.PoweredDv, deficit = fl.DeficitDv;
            for (int i = 1; i < sol.Flybys.Length; i++)
            {
                flybyDv += sol.Flybys[i].Flyby.PoweredDv;
                deficit += sol.Flybys[i].Flyby.DeficitDv;
            }
            double total = dep.Burn.Dv + flybyDv + deficit + sol.ArrDv;
            if (!double.IsFinite(total))
            {
                why = "Стоимость маршрута с текущей орбиты не конечна.";
                return false;
            }

            double deficitTol = FlybyPlanner.FlybyDeficitToleranceM + (1e-4d * total);
            if (!fl.Feasible && fl.DeficitDv > deficitTol)
            {
                why = "С текущей орбиты пролёт у " + w.BodyName(spec.Bodies[1]) + " не стыкуется (недобор "
                    + fl.DeficitDv.ToString("F0") + " м/с).";
                return false;
            }
            for (int i = 1; i < sol.Flybys.Length; i++)
            {
                FlybyResult other = sol.Flybys[i].Flyby;
                if (!(other.PeriapsisRadius > 0d)) { why = "Нет геометрии пролёта у " + w.BodyName(sol.Flybys[i].Body) + "."; return false; }
                if (!other.Feasible && other.DeficitDv > deficitTol)
                {
                    why = "Пролёт у " + w.BodyName(sol.Flybys[i].Body) + " не стыкуется (недобор "
                        + other.DeficitDv.ToString("F0") + " м/с).";
                    return false;
                }
            }

            RouteFlyby rf = sol.Flybys[0];
            rf.BodyVelocity = vG;
            rf.VInfIn = vInfIn;
            rf.VInfOut = vInfOut;
            rf.Flyby = fl;
            rf.Time = sol.Times[1];
            sol.Flybys[0] = rf;
            sol.DepDv = dep.Burn.Dv;
            sol.VInfDep = dep.Transfer.VInfDep;
            sol.FlybyDv = flybyDv;
            sol.DeficitDv = deficit;
            sol.Total = total;
            sol.Feasible = true;
            return true;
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
        /// <summary>Оскулирующий периапсис коники относительно тела по состоянию (r, v) в СК тела.</summary>
        private static bool TryOsculatingPeriapsis(double mu, Vector3d relPos, Vector3d relVel, out double rp)
        {
            rp = 0d;
            if (!(mu > 0d) || !relPos.IsFinite || !relVel.IsFinite) { return false; }
            double r = relPos.Magnitude;
            if (!(r > 0d)) { return false; }
            Vector3d h = Vector3d.Cross(relPos, relVel);
            double h2 = h.SqrMagnitude;
            if (!(h2 > 0d)) { return false; }
            Vector3d eVec = ((relPos * (relVel.SqrMagnitude - (mu / r))) - (relVel * Vector3d.Dot(relPos, relVel))) / mu;
            double e = eVec.Magnitude;
            rp = h2 / mu / (1d + e);
            return rp > 0d && double.IsFinite(rp);
        }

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
            // Тот же расчёт отлёта, что в ApplyActualDeparture (снимок текущей орбиты), чтобы
            // отобранный маршрут и черновик не расходились.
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
                    new ShootingCorrector.Aim { Time = win.Times[1], Position = hyp[0].PeriapsisPosition, ToleranceM = FlybyPeriToleranceM },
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
                    Vector3d wp0 = Vector3d.Zero, wv0 = Vector3d.Zero, wpFly0 = Vector3d.Zero, wvFly0 = Vector3d.Zero;
                    if (!prop.TryPropagate(dep.BurnTime, p0, v0 + dvDep, tTcm0, out wp0, out wv0)
                        || !prop.TryPropagate(tTcm0, wp0, wv0 + corrDv[0], win.Times[1], out wpFly0, out wvFly0))
                    {
                        d.Note = "n-body прогноз не вернул состояние на первом участке.";
                        ok = false;
                    }
                    else
                    {
                        corrPos[0] = wp0; corrVel[0] = wv0;
                        flyPos[0] = wpFly0; flyVel[0] = wvFly0;
                    }

                    for (int i = 0; i < viaCount && ok; i++)
                    {
                        int stop = i + 1;
                        int viaBody = spec.Bodies[stop];
                        double ti = win.Times[stop];
                        if (!w.TryBodyState(viaBody, ti, out Vector3d bpG0, out Vector3d bvG))
                        {
                            d.Note = "Нет эфемерид тела " + w.BodyName(viaBody) + " в момент пролёта.";
                            ok = false;
                            break;
                        }

                        Vector3d relRBefore = flyPos[i] - bpG0;
                        Vector3d vRelG = flyVel[i] - bvG;
                        double minViaPeri = spec.ViaMinPeriapsis[stop];
                        if (!TryOsculatingPeriapsis(spec.MuVia[stop], relRBefore, vRelG, out double rpBefore)
                            || rpBefore < minViaPeri)
                        {
                            d.Note = "n-body пролёт у " + w.BodyName(viaBody) + ": достигнутый периапсис "
                                + ((Math.Max(0d, rpBefore) - w.Radius(viaBody)) / 1e3).ToString("F1") + " км ниже минимума "
                                + ((minViaPeri - w.Radius(viaBody)) / 1e3).ToString("F1") + " км — уточнение отклонено.";
                            ok = false;
                            break;
                        }

                        flyDv[i] = vRelG.Normalized * (flybyResults[i].SpeedPeriOut - vRelG.Magnitude);
                        if (!TryOsculatingPeriapsis(spec.MuVia[stop], relRBefore, vRelG + flyDv[i], out double rpAfter)
                            || rpAfter < minViaPeri)
                        {
                            d.Note = "n-body пролёт у " + w.BodyName(viaBody) + ": после импульса периапсис "
                                + ((Math.Max(0d, rpAfter) - w.Radius(viaBody)) / 1e3).ToString("F1") + " км ниже минимума "
                                + ((minViaPeri - w.Radius(viaBody)) / 1e3).ToString("F1") + " км — уточнение отклонено.";
                            ok = false;
                            break;
                        }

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
                                new ShootingCorrector.Aim { Time = tNext, Position = aimB.PeriapsisPosition, ToleranceM = FlybyPeriToleranceM },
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

                                Vector3d wpC = Vector3d.Zero, wvC = Vector3d.Zero;
                                if (!prop.TryPropagate(ti, postPos, postVel, tC, out wpC, out wvC)
                                    || !prop.TryPropagate(tC, wpC, wvC + corrDv[i + 1], tNext, out capPos, out capVel))
                                {
                                    d.Note = "n-body прогноз не вернул состояние на последнем участке.";
                                    ok = false;
                                    break;
                                }

                                corrPos[i + 1] = wpC; corrVel[i + 1] = wvC;
                                if (!w.TryBodyState(rq.To, tNext, out Vector3d bpT, out Vector3d bvT))
                                {
                                    d.Note = "Нет эфемерид цели в момент прибытия.";
                                    ok = false;
                                    break;
                                }

                                double minTargetPeri = w.Radius(rq.To) + w.SafeAltitude(rq.To);
                                Vector3d relRT = capPos - bpT, relVT = capVel - bvT;
                                if (!TryOsculatingPeriapsis(spec.MuTo, relRT, relVT, out double rpArr)
                                    || rpArr < minTargetPeri || relRT.Magnitude < minTargetPeri)
                                {
                                    d.Note = "n-body прибытие к " + w.BodyName(rq.To) + ": достигнутый периапсис "
                                        + ((Math.Max(0d, rpArr) - w.Radius(rq.To)) / 1e3).ToString("F1") + " км ниже безопасного минимума "
                                        + ((minTargetPeri - w.Radius(rq.To)) / 1e3).ToString("F1") + " км — уточнение отклонено.";
                                    ok = false;
                                    break;
                                }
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
                                new ShootingCorrector.Aim { Time = tNext, Position = nextHyp.PeriapsisPosition, ToleranceM = FlybyPeriToleranceM },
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

                                Vector3d wpC = Vector3d.Zero, wvC = Vector3d.Zero, wpNext = Vector3d.Zero, wvNext = Vector3d.Zero;
                                if (!prop.TryPropagate(ti, postPos, postVel, tC, out wpC, out wvC)
                                    || !prop.TryPropagate(tC, wpC, wvC + corrDv[i + 1], tNext, out wpNext, out wvNext))
                                {
                                    d.Note = "n-body прогноз не вернул состояние на участке " + (stop + 1) + ".";
                                    ok = false;
                                    break;
                                }

                                corrPos[i + 1] = wpC; corrVel[i + 1] = wvC;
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

                // Гейт роста ΔV по правилам навыка: n-body-план не должен молча оказаться
                // существенно дороже патч-конической оценки (например, из-за слабого дальнего
                // пролёта, где патч-коника считает встречу мгновенной в центре тела).
                if (ok)
                {
                    double nbodyDv = dvDep.Magnitude;
                    for (int i = 0; i < corrCount; i++) { nbodyDv += corrDv[i].Magnitude; }
                    for (int i = 0; i < viaCount; i++) { nbodyDv += flyDv[i].Magnitude; }
                    if (rq.Capture != CaptureKind.None)
                    {
                        if (!w.TryBodyState(rq.To, win.Times[stops - 1], out Vector3d bpCap, out Vector3d bvCap))
                        {
                            d.Note = "Нет эфемерид цели для проверки захвата.";
                            ok = false;
                        }
                        else
                        {
                            Vector3d rRelC = capPos - bpCap, vRelC = capVel - bvCap;
                            if (rRelC.Magnitude > 1e-6d)
                            {
                                double vT = rq.Capture == CaptureKind.Elliptic
                                    ? Math.Sqrt(spec.MuTo * (1d + rq.CaptureEccentricity) / rRelC.Magnitude)
                                    : Math.Sqrt(spec.MuTo / rRelC.Magnitude);
                                nbodyDv += PlannerEngine.CaptureBurn(rRelC, vRelC, vT).Magnitude;
                            }
                        }
                    }

                    double allowedGrowth = Math.Max(MaxNBodyDvGrowthFloorM, MaxNBodyDvGrowthFraction * patched);
                    if (ok && !(nbodyDv <= patched + allowedGrowth))
                    {
                        d.Note = "n-body уточнение увеличило ΔV с " + patched.ToString("F0") + " до "
                            + nbodyDv.ToString("F0") + " м/с (рост " + (nbodyDv - patched).ToString("F0")
                            + " м/с > допуска " + allowedGrowth.ToString("F0")
                            + " м/с) — план откатан к патч-коникам (ПРЕДВАРИТЕЛЬНО).";
                        ok = false;
                    }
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
