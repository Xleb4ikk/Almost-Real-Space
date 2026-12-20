using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Galilego.Core;

namespace Galilego.Planning
{
    /// <summary>
    /// Автоматический подбор промежуточных тел для гравитационных манёвров.
    /// Игрок задаёт только старт и цель (текущая орбита аппарата у старта); движок сам:
    ///   1) отбирает физически пригодные для поворота тела того же родителя (по μ, радиусу и SOI),
    ///   2) грубым общим beam-поиском по всем допустимым последовательностям (1…MaxVias различных тел)
    ///      оценивает лучшие цепочки и даты,
    ///   3) для нескольких лучших последовательностей запускает штатный точный поиск
    ///      <see cref="RouteSearch.Search"/> (тот же, что и в ручном режиме) и сливает результаты по ΔV.
    /// Здесь нет пользовательского списка пролётных тел: последовательности строятся из кандидатов,
    /// вычисленных по геометрии системы. Всё в СИ, без Unity.
    /// </summary>
    public static class AutoRouteSearch
    {
        /// <summary>Сколько тел-кандидатов максимум рассматривается как промежуточные (включая стартовое).</summary>
        public const int MaxCandidateBodies = 6;
        /// <summary>Сколько лучших последовательностей экрана уточняются полным поиском.</summary>
        public const int AutoFinalistCount = 7;
        /// <summary>Минимальный максимальный угол поворота тела на опорной v∞, чтобы считать его пригодным.</summary>
        private const double MinTurnRad = 4d * Math.PI / 180d;

        // Сетка предварительного поиска: плотнее прежней (30/24) и общая для всех последовательностей,
        // поэтому одна таблица Ламберта на пару тел переиспользуется всеми префиксами маршрута.
        private const int ScreenDepartN = 48;
        private const int ScreenStopN = 36;
        private const int ScreenBeamPerBucket = 3;
        private const int ScreenT0Buckets = 6;

        private sealed class Candidate
        {
            public int Body;
            public double SemiMajorAxis;
            public double TurnAtRef;
            public bool Inside;
            public double DistanceToInterval;
        }

        private struct ScreenState
        {
            public int Cand;              // индекс в списке кандидатов (текущее тело)
            public int TimeIdx;           // индекс времени в сетке позиции
            public int T0Idx;             // индекс времени отлёта (для лимита полёта)
            public int T0Bucket;
            public Vector3d VInfIn;       // входящая v∞ у текущего тела
            public double Cost;           // отлёт + уже учтённые пролёты (без пролёта у текущего тела)
            public ulong SeqCode;         // по 3 бита на кандидата, в порядке обхода
            public int ViaCount;
            public bool Feasible;
        }

        private sealed class ScreenRoute
        {
            public ulong SeqCode;
            public int ViaCount;
            public int[] Vias;
            public double Cost;
            public bool Feasible;
        }

        private struct LegTable
        {
            public int NA, NB;
            public bool[] Ok;
            public Vector3d[] V1, V2;
        }

        private sealed class BodyGrids
        {
            public Vector3d[][] R, V;
            public bool[][] Ok;
        }

        /// <summary>
        /// Автоматически выбирает тела-кандидаты для пролётов: тот же родитель, что у старта и цели,
        /// не цель, физически способны заметно повернуть v∞ (проверка по μ, rpMin и опорной скорости),
        /// приоритет — тела между орбитами старта и цели; до <see cref="MaxCandidateBodies"/> штук.
        /// Стартовое тело тоже может быть промежуточным (возврат к родной планете — законный гравманёвр).
        /// </summary>
        public static int[] SelectCandidateBodies(IPlannerWorld w, int from, int to, double now)
        {
            if (w == null || from < 0 || from >= w.BodyCount || to < 0 || to >= w.BodyCount || from == to) { return new int[0]; }
            int parent = w.ParentOf(from);
            if (parent < 0 || w.ParentOf(to) != parent) { return new int[0]; }
            double muParent = w.Mu(parent);
            if (!(muParent > 0d) || !double.IsFinite(muParent)) { return new int[0]; }
            if (!TryGetOrbitSemiMajor(w, from, parent, now, muParent, out double aFrom, out _)) { return new int[0]; }
            if (!TryGetOrbitSemiMajor(w, to, parent, now, muParent, out double aTo, out _)) { return new int[0]; }
            double lo = Math.Min(aFrom, aTo), hi = Math.Max(aFrom, aTo);

            var inside = new List<Candidate>();
            var outside = new List<Candidate>();
            for (int b = 0; b < w.BodyCount; b++)
            {
                if (b == to) { continue; }
                if (w.ParentOf(b) != parent) { continue; }
                double mu = w.Mu(b), radius = w.Radius(b), safe = w.SafeAltitude(b), soi = w.SoiRadius(b);
                if (!(mu > 0d) || !(radius > 0d) || !double.IsFinite(mu) || !double.IsFinite(radius)) { continue; }
                double rpMin = radius + Math.Max(0d, safe);
                if (!(soi > rpMin) || !double.IsFinite(soi)) { continue; }
                if (!TryGetOrbitSemiMajor(w, b, parent, now, muParent, out double a, out double r)) { continue; }

                // Максимальный угол поворота на опорной v∞ ~ четверти местной круговой скорости.
                // Для планет Солнечной системы это отсекает астероиды и ТНО (доли градуса),
                // оставляя все крупные планеты; для систем спутников масштаб свой.
                double vLocal = Math.Sqrt(muParent / Math.Max(r, 1d));
                double vRef = Math.Max(500d, 0.25d * vLocal);
                double eMin = 1d + (rpMin * vRef * vRef / mu);
                double turn = eMin <= 1d ? Math.PI : 2d * Math.Asin(1d / eMin);
                if (!double.IsFinite(turn) || turn < MinTurnRad) { continue; }

                double dist = 0d;
                if (a < lo) { dist = lo - a; }
                else if (a > hi) { dist = a - hi; }
                bool isInside = a >= lo * 0.97d && a <= hi * 1.03d;
                var c = new Candidate { Body = b, SemiMajorAxis = a, TurnAtRef = turn, Inside = isInside, DistanceToInterval = dist };
                if (isInside) { inside.Add(c); } else { outside.Add(c); }
            }

            // Внутри интервала орбит — сначала самые «поворотливые»; снаружи — ближайшие по полуоси.
            inside.Sort((a, b) =>
            {
                int cmp = b.TurnAtRef.CompareTo(a.TurnAtRef);
                return cmp != 0 ? cmp : a.Body.CompareTo(b.Body);
            });
            outside.Sort((a, b) =>
            {
                int cmp = a.DistanceToInterval.CompareTo(b.DistanceToInterval);
                if (cmp != 0) { return cmp; }
                cmp = b.TurnAtRef.CompareTo(a.TurnAtRef);
                return cmp != 0 ? cmp : a.Body.CompareTo(b.Body);
            });

            var picked = new List<Candidate>();
            for (int i = 0; i < inside.Count && picked.Count < MaxCandidateBodies; i++) { picked.Add(inside[i]); }
            // Если между стартом и целью почти нет тел (например, Земля→Марс), добавляем ближайшие
            // снаружи: Венера/Меркурий могут дать внутренний гравманёвр, Юпитер — внешнюю петлю.
            int minPool = Math.Min(4, inside.Count + outside.Count);
            for (int i = 0; i < outside.Count && picked.Count < MaxCandidateBodies && picked.Count < minPool; i++) { picked.Add(outside[i]); }

            picked.Sort((a, b) => a.Body.CompareTo(b.Body));
            var result = new int[picked.Count];
            for (int i = 0; i < result.Length; i++) { result[i] = picked[i].Body; }
            return result;
        }

        private static bool TryGetOrbitSemiMajor(IPlannerWorld w, int body, int parent, double now, double muParent,
            out double semiMajor, out double radius)
        {
            semiMajor = 0d; radius = 0d;
            if (!w.TryBodyState(body, now, out Vector3d p, out Vector3d v)) { return false; }
            if (parent >= 0)
            {
                if (!w.TryBodyState(parent, now, out Vector3d pp, out Vector3d pv)) { return false; }
                p -= pp; v -= pv;
            }
            double r = p.Magnitude;
            if (!(r > 0d) || !double.IsFinite(r)) { return false; }
            radius = r;
            double invA = (2d / r) - (v.SqrMagnitude / muParent);
            semiMajor = invA > 1e-30d ? 1d / invA : r;
            return double.IsFinite(semiMajor) && semiMajor > 0d;
        }

        /// <summary>Вход из <see cref="MultiFlybyPlanner.FindRoutes"/> при AutoVias = true.</summary>
        public static List<RouteSolution> FindRoutes(IPlannerWorld w, RouteRequest rq, double now, double shipRadius,
            out string why, CancellationToken ct)
        {
            why = "";
            var all = new List<RouteSolution>();
            if (w == null || rq == null) { why = "Нет мира."; return all; }
            if (rq.From < 0 || rq.From >= w.BodyCount) { why = "Не определено тело старта."; return all; }
            if (rq.To < 0 || rq.To >= w.BodyCount) { why = "Выберите цель."; return all; }
            if (rq.From == rq.To) { why = "Старт и цель совпадают."; return all; }
            int parent = w.ParentOf(rq.From);
            if (parent < 0 || w.ParentOf(rq.To) != parent)
            {
                why = "Старт и цель должны обращаться вокруг одного тела (планета↔планета, спутник↔спутник).";
                return all;
            }

            // Проверка состояния корабля — как в ручном режиме (до тяжёлого экрана).
            bool haveShip;
            if (rq.HasShipSnapshot)
            {
                haveShip = rq.ShipRelPosAtNow.IsFinite && rq.ShipRelVelAtNow.IsFinite;
            }
            else if (w.ShipBody() == rq.From && w.TryShipState(out Vector3d sp0, out Vector3d sv0)
                && w.TryBodyState(rq.From, now, out Vector3d bp0, out Vector3d bv0))
            {
                haveShip = (sp0 - bp0).IsFinite && (sv0 - bv0).IsFinite;
            }
            else
            {
                haveShip = false;
            }
            if (!haveShip) { why = "Нет состояния корабля."; return all; }

            int[] candidates = SelectCandidateBodies(w, rq.From, rq.To, now);
            if (candidates.Length == 0)
            {
                why = "Авто-подбор: нет тел, пригодных для гравитационного манёвра (другой родитель или слишком слабый поворот).";
                return all;
            }

            if (!MultiFlybyPlanner.TryBuildSpec(w, rq, new[] { rq.From, rq.To }, now, shipRadius, out RouteSpec baseSpec, out string specWhy))
            {
                why = specWhy;
                return all;
            }

            ct.ThrowIfCancellationRequested();
            List<ScreenRoute> finalists = ScreenSequences(w, rq, baseSpec, candidates, now, ct);
            if (finalists.Count == 0)
            {
                why = "Авто-подбор: маршруты не найдены (проверено тел-кандидатов: " + candidates.Length.ToString(CultureInfo.InvariantCulture) + ").";
                return all;
            }

            string firstWhy = "";
            var triedSeqs = new HashSet<string>(StringComparer.Ordinal);
            int total = finalists.Count;
            for (int fi = 0; fi < finalists.Count; fi++)
            {
                ct.ThrowIfCancellationRequested();
                ScreenRoute pick = finalists[fi];
                if (pick.Vias == null || pick.Vias.Length == 0) { continue; }
                string seqKey = string.Join(",", pick.Vias);
                if (!triedSeqs.Add(seqKey)) { continue; }

                RouteRequest sub = CloneRequest(rq);
                sub.Via = (int[])pick.Vias.Clone();
                sub.OptimizeOrder = false;
                sub.AutoVias = false;
                sub.Progress = null;
                // Внутри одной последовательности точный поиск сам режет широкий диапазон дат;
                // наружу отдаём прогресс по числу финалистов, чтобы UI не прыгал между этапами.
                List<RouteSolution> found = MultiFlybyPlanner.FindRoutes(w, sub, now, shipRadius, out string subWhy, ct);
                if (found != null && found.Count > 0)
                {
                    for (int i = 0; i < found.Count; i++) { all.Add(found[i]); }
                }
                else if (string.IsNullOrEmpty(firstWhy) && !string.IsNullOrEmpty(subWhy))
                {
                    firstWhy = subWhy;
                }

                if (rq.Progress != null)
                {
                    try { rq.Progress(fi + 1, total, 0d); } catch { }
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

                if (!duplicate)
                {
                    result.Add(sol);
                    if (result.Count >= Math.Max(1, rq.TopK)) { break; }
                }
            }

            if (result.Count == 0)
            {
                why = string.IsNullOrEmpty(firstWhy)
                    ? "Авто-подбор: маршруты не найдены (проверено последовательностей: " + finalists.Count.ToString(CultureInfo.InvariantCulture) + ")."
                    : firstWhy;
            }

            return result;
        }

        private static RouteRequest CloneRequest(RouteRequest rq)
        {
            return new RouteRequest
            {
                From = rq.From, To = rq.To, Via = rq.Via != null ? (int[])rq.Via.Clone() : new int[0],
                AutoVias = rq.AutoVias, OptimizeOrder = rq.OptimizeOrder, Capture = rq.Capture,
                ArrivalAltitudeM = rq.ArrivalAltitudeM, CaptureEccentricity = rq.CaptureEccentricity,
                SearchSpanS = rq.SearchSpanS, SearchStartS = rq.SearchStartS,
                SerialLegTables = rq.SerialLegTables, FastScan = rq.FastScan,
                MaxFlightDays = rq.MaxFlightDays, MaxArrivalTimeS = rq.MaxArrivalTimeS, LeadTimeS = rq.LeadTimeS,
                ShortHorizonS = rq.ShortHorizonS, MaxVias = rq.MaxVias, TopK = rq.TopK,
                HasShipSnapshot = rq.HasShipSnapshot, ShipRelPosAtNow = rq.ShipRelPosAtNow, ShipRelVelAtNow = rq.ShipRelVelAtNow,
            };
        }

        // ------------------------------------------------------------------------------------------ экран последовательностей

        private static double ArrivalCost(RouteSpec s, Vector3d vInfArr)
        {
            if (s.Capture == CaptureKind.Circular) { return ConicMath.CaptureDvCircular(s.MuTo, s.ParkRadiusTo, vInfArr.Magnitude); }
            if (s.Capture == CaptureKind.Elliptic) { return ConicMath.CaptureDvEllipse(s.MuTo, s.ParkRadiusTo, s.CaptureEccentricity, vInfArr.Magnitude); }
            return 0d;
        }

        private static double[] Linspace(double lo, double hi, int n)
        {
            var t = new double[n];
            double step = (hi - lo) / Math.Max(1, n - 1);
            for (int i = 0; i < n; i++) { t[i] = lo + (i * step); }
            return t;
        }

        private static int T0Bucket(int t0Idx, int n0)
        {
            int b = (t0Idx * ScreenT0Buckets) / Math.Max(1, n0);
            return Math.Max(0, Math.Min(ScreenT0Buckets - 1, b));
        }

        private static bool ContainsCand(ulong seqCode, int viaCount, int cand)
        {
            for (int i = 0; i < viaCount; i++)
            {
                if ((int)((seqCode >> (3 * i)) & 7UL) == cand) { return true; }
            }

            return false;
        }

        private static List<ScreenState> PruneStates(List<ScreenState> candidates, int candCount, int nTime, int beamPerBucket)
        {
            int keyCount = candCount * nTime * ScreenT0Buckets;
            var buckets = new List<ScreenState>[keyCount];
            for (int i = 0; i < candidates.Count; i++)
            {
                ScreenState st = candidates[i];
                int key = ((st.Cand * nTime) + st.TimeIdx) * ScreenT0Buckets + st.T0Bucket;
                if (key < 0 || key >= keyCount) { continue; }
                List<ScreenState> list = buckets[key];
                if (list == null) { list = new List<ScreenState>(); buckets[key] = list; }
                list.Add(st);
            }

            var result = new List<ScreenState>();
            for (int k = 0; k < keyCount; k++)
            {
                List<ScreenState> list = buckets[k];
                if (list == null) { continue; }
                if (list.Count > 1)
                {
                    list.Sort((a, b) =>
                    {
                        if (a.Feasible != b.Feasible) { return a.Feasible ? -1 : 1; }
                        int c = a.Cost.CompareTo(b.Cost);
                        if (c != 0) { return c; }
                        c = a.T0Idx.CompareTo(b.T0Idx);
                        if (c != 0) { return c; }
                        c = a.ViaCount.CompareTo(b.ViaCount);
                        if (c != 0) { return c; }
                        return a.SeqCode.CompareTo(b.SeqCode);
                    });
                }

                int take = Math.Min(beamPerBucket, list.Count);
                for (int i = 0; i < take; i++) { result.Add(list[i]); }
            }

            return result;
        }

        private static bool TableOk(LegTable t, int i, int j)
        {
            return t.Ok != null && t.Ok[(i * t.NB) + j];
        }

        private static LegTable BuildLeg(double muCentral, double minCentralRadius, Vector3d normal, bool prograde, double minLegS,
            Vector3d[] rA, Vector3d[] vA, bool[] okA, Vector3d[] rB, Vector3d[] vB, bool[] okB, double[] tA, double[] tB,
            double soiA, double soiB, bool serial, CancellationToken ct)
        {
            int na = rA.Length, nb = rB.Length;
            var table = new LegTable
            {
                NA = na, NB = nb, Ok = new bool[na * nb], V1 = new Vector3d[na * nb], V2 = new Vector3d[na * nb],
            };
            Action<int> fillRow = i =>
            {
                if (!okA[i]) { return; }
                int row = i * nb;
                for (int j = 0; j < nb; j++)
                {
                    if (!okB[j]) { continue; }
                    double dt = tB[j] - tA[i];
                    if (!(dt >= minLegS)) { continue; }
                    if (!LambertPrograde.TrySolve(muCentral, rA[i], rB[j], dt, normal, prograde, out Vector3d v1, out Vector3d v2)) { continue; }
                    if (!(TransferScanner.ArcMinRadius(muCentral, rA[i], v1, rB[j]) >= minCentralRadius)) { continue; }
                    if (!RouteSearch.LegClearsSoi(muCentral, rA[i], v1, dt, rA[i], vA[i], soiA, rB[j], vB[j], soiB,
                        (v1 - vA[i]).Magnitude, (v2 - vB[j]).Magnitude))
                    {
                        continue;
                    }

                    table.Ok[row + j] = true;
                    table.V1[row + j] = v1;
                    table.V2[row + j] = v2;
                }
            };
            if (serial)
            {
                for (int i = 0; i < na; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    fillRow(i);
                }
            }
            else
            {
                Parallel.For(0, na, i =>
                {
                    ct.ThrowIfCancellationRequested();
                    fillRow(i);
                });
            }

            return table;
        }

        private static List<ScreenRoute> ScreenSequences(IPlannerWorld w, RouteRequest rq, RouteSpec s, int[] candidates,
            double now, CancellationToken ct)
        {
            int cCount = candidates.Length;
            int maxVias = Math.Min(Math.Max(1, rq.MaxVias), cCount);
            int posCount = maxVias + 2; // 0 старт, 1..maxVias промежуточные, maxVias+1 цель

            var bodyList = new List<int>();
            var localOfBody = new Dictionary<int, int>();
            void AddBody(int b)
            {
                if (localOfBody.ContainsKey(b)) { return; }
                localOfBody[b] = bodyList.Count;
                bodyList.Add(b);
            }

            AddBody(rq.From);
            for (int i = 0; i < cCount; i++) { AddBody(candidates[i]); }
            AddBody(rq.To);
            int bFrom = localOfBody[rq.From], bTo = localOfBody[rq.To];
            var candLocal = new int[cCount];
            for (int i = 0; i < cCount; i++) { candLocal[i] = localOfBody[candidates[i]]; }
            int bodySlots = bodyList.Count;

            // Полуоси тел для оценки хоманновских времён и синодического окна.
            var aBody = new double[bodySlots];
            for (int i = 0; i < bodySlots; i++)
            {
                if (!TryGetOrbitSemiMajor(w, bodyList[i], rq.From >= 0 ? w.ParentOf(rq.From) : -1, now, s.MuCentral, out double a, out _))
                {
                    return new List<ScreenRoute>();
                }

                aBody[i] = a;
            }

            double Period(double a) { return 2d * Math.PI * Math.Sqrt(Math.Abs(a * a * a) / s.MuCentral); }
            double Hohmann(int bi, int bj)
            {
                double aT = 0.5d * (aBody[bi] + aBody[bj]);
                double h = Math.PI * Math.Sqrt(Math.Abs(aT * aT * aT) / s.MuCentral);
                return double.IsFinite(h) && h > 0d ? h : 0d;
            }

            double tStart = Period(aBody[bFrom]);
            double maxSyn = 0d;
            for (int i = 0; i < bodySlots; i++)
            {
                if (i == bFrom) { continue; }
                double tk = Period(aBody[i]);
                double syn = Math.Abs(tStart - tk) > 1e-3d * Math.Min(tStart, tk)
                    ? ConicMath.SynodicPeriod(tStart, tk)
                    : 2d * Math.Max(tStart, tk);
                if (double.IsFinite(syn) && syn > maxSyn) { maxSyn = syn; }
            }

            if (!(maxSyn > 0d)) { maxSyn = 2d * tStart; }
            if (!double.IsFinite(maxSyn) || !(maxSyn > 0d)) { return new List<ScreenRoute>(); }
            double span = s.SearchSpanS > 0d ? s.SearchSpanS : 1.5d * maxSyn;
            if (!(span > 0d) || !double.IsFinite(span)) { span = 2d * tStart; }
            double t0Lo = s.SearchStartS > 0d ? s.SearchStartS : now + Math.Max(0d, s.LeadTimeS);
            double t0Hi = t0Lo + span;
            if (s.MaxTimeS > 0d)
            {
                double latestDepart = s.MaxTimeS - ((posCount - 1) * s.MinLegS);
                if (t0Hi > latestDepart) { t0Hi = latestDepart; }
                if (!(t0Hi > t0Lo)) { t0Hi = t0Lo; }
            }

            // Допустимые пары тел на каждом шаге: мин/макс хоманновское время для общих окон позиций.
            var minH = new double[maxVias + 1];
            var maxH = new double[maxVias + 1];
            double sumMidH = 0d;
            for (int p = 0; p <= maxVias; p++)
            {
                double loH = double.MaxValue, hiH = 0d;
                for (int ai = 0; ai < (p == 0 ? 1 : cCount); ai++)
                {
                    int bi = p == 0 ? bFrom : candLocal[ai];
                    int nextCount = p == maxVias ? 1 : cCount + (p == 0 ? 0 : 1);
                    for (int ni = 0; ni < nextCount; ni++)
                    {
                        int localNext = p == maxVias ? 0 : ni;
                        int bj;
                        if (p == maxVias) { bj = bTo; }
                        else if (localNext < cCount) { bj = candLocal[localNext]; }
                        else { bj = bTo; }
                        double h = Hohmann(bi, bj);
                        if (h < loH) { loH = h; }
                        if (h > hiH) { hiH = h; }
                    }
                }

                if (!(loH < double.MaxValue)) { loH = 0d; }
                if (!(hiH > 0d)) { hiH = loH; }
                minH[p] = loH;
                maxH[p] = hiH;
                sumMidH += 0.5d * (loH + hiH);
            }

            double minFrac = 0.35d;
            if (s.MaxFlightS > 0d)
            {
                double fit = sumMidH > 0d ? (0.5d * s.MaxFlightS) / sumMidH : 0.35d;
                minFrac = Math.Min(0.35d, Math.Max(0.005d, fit));
            }

            double[] lo = new double[posCount], hi = new double[posCount];
            lo[0] = t0Lo;
            hi[0] = t0Hi;
            for (int p = 0; p < maxVias + 1; p++)
            {
                lo[p + 1] = lo[p] + (minFrac * minH[p]);
                hi[p + 1] = hi[p] + (2.0d * maxH[p]);
                if (s.MaxFlightS > 0d)
                {
                    double cap = t0Hi + s.MaxFlightS;
                    if (hi[p + 1] > cap) { hi[p + 1] = cap; }
                }

                if (s.MaxTimeS > 0d && hi[p + 1] > s.MaxTimeS) { hi[p + 1] = s.MaxTimeS; }
                if (!(hi[p + 1] > lo[p + 1])) { return new List<ScreenRoute>(); }
            }

            var tGrid = new double[posCount][];
            tGrid[0] = Linspace(lo[0], hi[0], ScreenDepartN);
            for (int p = 1; p < posCount; p++) { tGrid[p] = Linspace(lo[p], hi[p], ScreenStopN); }
            var nAt = new int[posCount];
            for (int p = 0; p < posCount; p++) { nAt[p] = tGrid[p].Length; }

            // Состояния всех тел на сетках всех позиций (в СК общего родителя).
            int parent = w.ParentOf(rq.From);
            var grids = new BodyGrids[bodySlots];
            for (int bi = 0; bi < bodySlots; bi++)
            {
                ct.ThrowIfCancellationRequested();
                var bg = new BodyGrids { R = new Vector3d[posCount][], V = new Vector3d[posCount][], Ok = new bool[posCount][] };
                var track = new BodyTrack(w, bodyList[bi], parent);
                for (int p = 0; p < posCount; p++)
                {
                    int n = nAt[p];
                    bg.R[p] = new Vector3d[n]; bg.V[p] = new Vector3d[n]; bg.Ok[p] = new bool[n];
                    for (int i = 0; i < n; i++)
                    {
                        bg.Ok[p][i] = track.TryEvaluate(tGrid[p][i], out bg.R[p][i], out bg.V[p][i]);
                    }
                }

                grids[bi] = bg;
            }

            // Таблицы Ламберта по слоям (позиция p -> p+1), лениво и с кэшем по паре тел.
            var legCache = new Dictionary<int, LegTable>[maxVias + 1];
            for (int p = 0; p <= maxVias; p++) { legCache[p] = new Dictionary<int, LegTable>(); }
            LegTable GetLeg(int p, int bi, int bj)
            {
                int key = (bi * bodySlots) + bj;
                if (legCache[p].TryGetValue(key, out LegTable cached)) { return cached; }
                double soiA = w.SoiRadius(bodyList[bi]), soiB = w.SoiRadius(bodyList[bj]);
                LegTable table = BuildLeg(s.MuCentral, s.MinCentralRadius, s.Normal, s.Prograde, s.MinLegS,
                    grids[bi].R[p], grids[bi].V[p], grids[bi].Ok[p],
                    grids[bj].R[p + 1], grids[bj].V[p + 1], grids[bj].Ok[p + 1],
                    tGrid[p], tGrid[p + 1], soiA, soiB, rq.SerialLegTables, ct);
                legCache[p][key] = table;
                return table;
            }

            double rpMinOf(int bi) { return w.Radius(bodyList[bi]) + Math.Max(0d, w.SafeAltitude(bodyList[bi])); }
            double soiOf(int bi) { return w.SoiRadius(bodyList[bi]); }
            double muOf(int bi) { return w.Mu(bodyList[bi]); }

            // --- слой 1: старт -> первое промежуточное тело
            var layer = new List<ScreenState>();
            int n0 = nAt[0], n1 = nAt[1];
            for (int c = 0; c < cCount; c++)
            {
                ct.ThrowIfCancellationRequested();
                int biC = candLocal[c];
                LegTable leg = GetLeg(0, bFrom, biC);
                if (leg.Ok == null) { continue; }
                for (int i = 0; i < n0; i++)
                {
                    if (!grids[bFrom].Ok[0][i]) { continue; }
                    int row = i * n1;
                    for (int j = 0; j < n1; j++)
                    {
                        if (!leg.Ok[row + j] || !grids[biC].Ok[1][j]) { continue; }
                        double flight1 = tGrid[1][j] - tGrid[0][i];
                        if (s.MaxFlightS > 0d && flight1 > s.MaxFlightS + 1e-3d) { continue; }
                        if (s.MaxTimeS > 0d && tGrid[1][j] > s.MaxTimeS + 1e-3d) { continue; }
                        Vector3d vInfDep = leg.V1[row + j] - grids[bFrom].V[0][i];
                        double dep = ConicMath.EscapeDvCircular(s.MuFrom, s.ParkRadiusFrom, vInfDep.Magnitude);
                        if (!double.IsFinite(dep)) { continue; }
                        Vector3d vInfIn = leg.V2[row + j] - grids[biC].V[1][j];
                        layer.Add(new ScreenState
                        {
                            Cand = c, TimeIdx = j, T0Idx = i, T0Bucket = T0Bucket(i, n0),
                            VInfIn = vInfIn, Cost = dep, SeqCode = (ulong)c, ViaCount = 1, Feasible = true,
                        });
                    }
                }
            }

            layer = PruneStates(layer, cCount, n1, ScreenBeamPerBucket);
            if (layer.Count == 0) { return new List<ScreenRoute>(); }

            var bestBySeq = new Dictionary<ulong, ScreenRoute>();
            for (int p = 1; p <= maxVias; p++)
            {
                ct.ThrowIfCancellationRequested();
                bool allowMore = p < maxVias;
                int nCur = nAt[p], nNext = nAt[p + 1];
                var nextStates = allowMore ? new List<ScreenState>() : null;

                for (int si = 0; si < layer.Count; si++)
                {
                    ScreenState st = layer[si];
                    int biCur = candLocal[st.Cand];
                    if (!grids[biCur].Ok[p][st.TimeIdx]) { continue; }
                    Vector3d vCur = grids[biCur].V[p][st.TimeIdx];
                    int rowCur = st.TimeIdx * nNext;

                    // Завершение маршрута в цель после p пролётов.
                    LegTable legT = GetLeg(p, biCur, bTo);
                    if (legT.Ok != null)
                    {
                        for (int l = 0; l < nNext; l++)
                        {
                            if (!legT.Ok[rowCur + l] || !grids[bTo].Ok[p + 1][l]) { continue; }
                            double arrivalTime = tGrid[p + 1][l];
                            if (s.MaxFlightS > 0d && (arrivalTime - tGrid[0][st.T0Idx]) > s.MaxFlightS + 1e-3d) { continue; }
                            if (s.MaxTimeS > 0d && arrivalTime > s.MaxTimeS + 1e-3d) { continue; }
                            Vector3d vInfOut = legT.V1[rowCur + l] - vCur;
                            FlybyResult fl = FlybyGeometry.Evaluate(muOf(biCur), rpMinOf(biCur), soiOf(biCur), st.VInfIn, vInfOut);
                            if (!(fl.PeriapsisRadius > 0d) || !(fl.PoweredDv >= 0d) || !double.IsFinite(fl.PoweredDv + fl.DeficitDv)) { continue; }
                            Vector3d vInfArr = legT.V2[rowCur + l] - grids[bTo].V[p + 1][l];
                            double arr = ArrivalCost(s, vInfArr);
                            if (!double.IsFinite(arr)) { continue; }
                            double total = st.Cost + fl.PoweredDv + fl.DeficitDv + arr;
                            if (!double.IsFinite(total)) { continue; }
                            double deficitTol = FlybyPlanner.FlybyDeficitToleranceM + (1e-4d * total);
                            bool feasible = st.Feasible && (fl.Feasible || fl.DeficitDv <= deficitTol);
                            ulong key = st.SeqCode | ((ulong)st.ViaCount << 48);
                            if (!bestBySeq.TryGetValue(key, out ScreenRoute prev)
                                || (feasible && !prev.Feasible)
                                || (feasible == prev.Feasible && total < prev.Cost))
                            {
                                bestBySeq[key] = new ScreenRoute
                                {
                                    SeqCode = st.SeqCode, ViaCount = st.ViaCount,
                                    Vias = DecodeVias(st.SeqCode, st.ViaCount, candidates),
                                    Cost = total, Feasible = feasible,
                                };
                            }
                        }
                    }

                    if (!allowMore) { continue; }

                    // Продолжение цепочки: следующее промежуточное тело (без повторов).
                    for (int c2 = 0; c2 < cCount; c2++)
                    {
                        if (ContainsCand(st.SeqCode, st.ViaCount, c2)) { continue; }
                        int biNext = candLocal[c2];
                        LegTable leg = GetLeg(p, biCur, biNext);
                        if (leg.Ok == null) { continue; }
                        for (int l = 0; l < nNext; l++)
                        {
                            if (!leg.Ok[rowCur + l] || !grids[biNext].Ok[p + 1][l]) { continue; }
                            double nextTime = tGrid[p + 1][l];
                            if (s.MaxFlightS > 0d && (nextTime - tGrid[0][st.T0Idx]) > s.MaxFlightS + 1e-3d) { continue; }
                            if (s.MaxTimeS > 0d && nextTime > s.MaxTimeS + 1e-3d) { continue; }
                            Vector3d vInfOut = leg.V1[rowCur + l] - vCur;
                            FlybyResult fl = FlybyGeometry.Evaluate(muOf(biCur), rpMinOf(biCur), soiOf(biCur), st.VInfIn, vInfOut);
                            if (!(fl.PeriapsisRadius > 0d) || !(fl.PoweredDv >= 0d) || !double.IsFinite(fl.PoweredDv + fl.DeficitDv)) { continue; }
                            double cost = st.Cost + fl.PoweredDv + fl.DeficitDv;
                            if (!double.IsFinite(cost)) { continue; }
                            Vector3d vInfInNext = leg.V2[rowCur + l] - grids[biNext].V[p + 1][l];
                            nextStates.Add(new ScreenState
                            {
                                Cand = c2, TimeIdx = l, T0Idx = st.T0Idx, T0Bucket = st.T0Bucket, VInfIn = vInfInNext,
                                Cost = cost, SeqCode = st.SeqCode | ((ulong)c2 << (3 * st.ViaCount)),
                                ViaCount = st.ViaCount + 1, Feasible = st.Feasible && fl.Feasible,
                            });
                        }
                    }
                }

                if (allowMore)
                {
                    layer = PruneStates(nextStates, cCount, nNext, ScreenBeamPerBucket);
                    if (layer.Count == 0) { break; }
                }
            }

            var ranked = new List<ScreenRoute>(bestBySeq.Values);
            ranked.Sort((a, b) =>
            {
                if (a.Feasible != b.Feasible) { return a.Feasible ? -1 : 1; }
                int cmp = a.Cost.CompareTo(b.Cost);
                if (cmp != 0) { return cmp; }
                cmp = a.ViaCount.CompareTo(b.ViaCount);
                return cmp != 0 ? cmp : a.SeqCode.CompareTo(b.SeqCode);
            });

            // Финалисты: лучший в целом, лучшие по числу пролётов (разные длины цепочек),
            // затем добор по общему рейтингу — до AutoFinalistCount.
            var picked = new List<ScreenRoute>();
            bool Pick(ScreenRoute r)
            {
                if (r == null || picked.Count >= AutoFinalistCount) { return false; }
                for (int i = 0; i < picked.Count; i++)
                {
                    if (picked[i].SeqCode == r.SeqCode && picked[i].ViaCount == r.ViaCount) { return false; }
                }

                picked.Add(r);
                return true;
            }

            if (ranked.Count > 0) { Pick(ranked[0]); }
            for (int v = 1; v <= maxVias && picked.Count < AutoFinalistCount; v++)
            {
                for (int i = 0; i < ranked.Count; i++)
                {
                    if (ranked[i].ViaCount != v) { continue; }
                    if (Pick(ranked[i])) { break; }
                }
            }

            for (int i = 0; i < ranked.Count && picked.Count < AutoFinalistCount; i++) { Pick(ranked[i]); }
            return picked;
        }

        private static int[] DecodeVias(ulong seqCode, int viaCount, int[] candidates)
        {
            var vias = new int[viaCount];
            for (int i = 0; i < viaCount; i++)
            {
                int c = (int)((seqCode >> (3 * i)) & 7UL);
                vias[i] = c >= 0 && c < candidates.Length ? candidates[c] : -1;
            }

            return vias;
        }
    }
}
