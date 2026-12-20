using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Galilego.Core;

namespace Galilego.Planning
{
    /// <summary>
    /// Маршрут с несколькими гравитационными манёврами: старт → (пролётные тела по порядку) → цель.
    /// Патч-коники в СК общего родителя: дуги Ламберта между соседними остановками, у каждой промежуточной
    /// остановки — FlybyGeometry (F-MAN-10) по входному и выходному v∞. Всё в СИ, без Unity.
    /// </summary>
    public sealed class RouteSpec
    {
        public double MuCentral, MinCentralRadius;
        /// <summary>[старт, промежуточные тела в порядке обхода, цель].</summary>
        public int[] Bodies;
        public IOrbitTrack[] Tracks;
        public Vector3d Normal = new Vector3d(0d, 0d, 1d);
        public bool Prograde = true;

        public double MuFrom, ParkRadiusFrom;
        /// <summary>Для каждой остановки: μ пролётного тела, минимальный периапсис, радиус SOI и радиус тела (у концов — 0).</summary>
        public double[] MuVia, ViaMinPeriapsis, ViaSoiRadius, ViaRadius;
        /// <summary>Радиус сферы действия КАЖДОЙ остановки (включая старт и цель). 0/∞/null — проверка выхода из SOI не применяется.</summary>
        public double[] StopSoiRadius;
        public double MuTo, ParkRadiusTo;
        public CaptureKind Capture = CaptureKind.Circular;
        public double CaptureEccentricity;

        /// <summary>Минимальная длительность одного участка (с): отсекает вырожденные узкие дуги.</summary>
        public double MinLegS = 86400d;
        /// <summary>Ограничение полного времени перелёта (с), 0 — не ограничивать.</summary>
        public double MaxFlightS;
        /// <summary>Абсолютный предел времени прибытия (универсум-секунды), 0 — не ограничивать.
        /// Нужен стенду с ограниченной эфемеридой: за её концом тела идут кеплеровым продолжением.</summary>
        public double MaxTimeS;
        public double SearchSpanS;
        /// <summary>Абсолютное начало окна поиска дат отлёта (секунды мира); 0 — now + LeadTimeS.</summary>
        public double SearchStartS;
        /// <summary>Строить таблицы Ламберта последовательно (когда несколько окон считаются параллельно —
        /// вложенный Parallel.For только душит потоки).</summary>
        public bool SerialLegTables;
        /// <summary>Ускоренный скан (стенд, широкий диапазон дат): мягко уменьшает число стартов и перезапусков
        /// уточнения, но не режет финалистов до 2 стартов и не снимает перезапуски/проекцию.</summary>
        public bool FastScan;
        public double LeadTimeS = 300d;

        public int StopCount { get { return Bodies.Length; } }
        public int ViaCount { get { return Math.Max(0, Bodies.Length - 2); } }
    }

    public struct RouteLeg
    {
        public double T0, T1;
        public Vector3d R0, VBody0, R1, VBody1;   // состояния тел в СК родителя
        public Vector3d VDep, VArr;               // скорости дуги Ламберта на концах (СК родителя)
    }

    public struct RouteFlyby
    {
        public int StopIndex;
        public int Body;
        public double Time;
        public Vector3d VInfIn, VInfOut;
        public Vector3d BodyVelocity;
        public double BodyRadius;
        public FlybyResult Flyby;

        public bool Trailing { get { return Vector3d.Dot(Flyby.PeriapsisDir, BodyVelocity) < 0d; } }
        public double Altitude { get { return Flyby.PeriapsisRadius - BodyRadius; } }
    }

    public sealed class RouteSolution
    {
        public bool Valid;
        public RouteSpec Spec;
        public int[] Bodies;
        public double[] Times;
        public RouteLeg[] Legs;
        public RouteFlyby[] Flybys;
        public double DepDv, ArrDv, FlybyDv, DeficitDv, Total;
        public Vector3d VInfDep, VInfArr;
        public bool Feasible;

        public double FlightS { get { return Times[Times.Length - 1] - Times[0]; } }
        public int ViaCount { get { return Flybys.Length; } }
    }

    public sealed class RouteWindows
    {
        public double[] Lo, Hi, Step, Hohmann;
        public int[] N;
    }

    /// <summary>
    /// Поиск многократного гравманёвра. Сетка по времени каждой остановки своя (старт — синодическое окно,
    /// промежуточные — накопленные окна участков), дуги считаются один раз на участок; затем лучевой поиск
    /// (beam) по остановкам держит лучшие несколько состояний на каждый узел времени (с учётом входного v∞),
    /// а лучшие найденные расписания уточняются симплексом Нелдера–Мида по всем датам.
    /// </summary>
    public static class RouteSearch
    {
        private const int NDepart = 60;
        private const int NStop = 64;
        private const int NFinal = 88;
        private const int BeamPerNode = 6;
        private const int T0Buckets = 6;

        // Сколько разнообразных стартов уточнять в одном окне (до объединения окон).
        private const int RefineSeedsShort = 20;
        private const int RefineSeedsMedium = 28;
        private const int RefineSeedsLong = 22;
        private const int RefineSeedsVeryLong = 16;
        // Сколько стартов из общего пула окон уточнять глубоким поиском в широком скане.
        private const int GlobalSeedsShort = 18;
        private const int GlobalSeedsMedium = 24;
        private const int GlobalSeedsLong = 24;
        private const int GlobalSeedsVeryLong = 18;

        internal sealed class RouteSeedBatch
        {
            public RouteSpec Spec;
            public RouteSpec RefineSpec;
            public RouteWindows Win;
            public List<RouteSeedCandidate> Seeds;
        }

        internal sealed class RouteSeedCandidate
        {
            public double[] Times;
            public double Score;
            public int[] Indices;
        }

        public static bool Evaluate(RouteSpec s, double[] times, out RouteSolution sol)
        {
            sol = null;
            if (s == null || times == null) { return false; }
            int stops = s.Bodies.Length;
            if (stops < 2 || times.Length != stops) { return false; }
            for (int k = 0; k < stops - 1; k++)
            {
                if (!(times[k + 1] - times[k] >= s.MinLegS)) { return false; }
            }

            double flight = times[stops - 1] - times[0];
            if (!(flight > 0d)) { return false; }
            if (s.MaxFlightS > 0d && flight > s.MaxFlightS + 1e-6d) { return false; }
            if (s.MaxTimeS > 0d && times[stops - 1] > s.MaxTimeS + 1e-3d) { return false; }

            var r = new Vector3d[stops];
            var v = new Vector3d[stops];
            for (int k = 0; k < stops; k++)
            {
                if (s.Tracks[k] == null || !s.Tracks[k].TryEvaluate(times[k], out r[k], out v[k])) { return false; }
            }

            int legsCount = stops - 1;
            var legs = new RouteLeg[legsCount];
            for (int k = 0; k < legsCount; k++)
            {
                double dt = times[k + 1] - times[k];
                if (!LambertPrograde.TrySolve(s.MuCentral, r[k], r[k + 1], dt, s.Normal, s.Prograde, out Vector3d v1, out Vector3d v2))
                {
                    return false;
                }

                if (!(TransferScanner.ArcMinRadius(s.MuCentral, r[k], v1, r[k + 1]) >= s.MinCentralRadius)) { return false; }
                double soiA = StopSoi(s, k), soiB = StopSoi(s, k + 1);
                if (!LegClearsSoi(s.MuCentral, r[k], v1, dt, r[k], v[k], soiA, r[k + 1], v[k + 1], soiB,
                    (v1 - v[k]).Magnitude, (v2 - v[k + 1]).Magnitude))
                {
                    return false;
                }

                legs[k] = new RouteLeg
                {
                    T0 = times[k], T1 = times[k + 1],
                    R0 = r[k], VBody0 = v[k], R1 = r[k + 1], VBody1 = v[k + 1],
                    VDep = v1, VArr = v2,
                };
            }

            Vector3d vInfDep = legs[0].VDep - v[0];
            double dep = ConicMath.EscapeDvCircular(s.MuFrom, s.ParkRadiusFrom, vInfDep.Magnitude);
            if (!double.IsFinite(dep)) { return false; }

            int viaCount = stops - 2;
            var flybys = new RouteFlyby[Math.Max(0, viaCount)];
            double flybyDv = 0d, deficit = 0d;
            for (int i = 1; i <= stops - 2; i++)
            {
                Vector3d vInfIn = legs[i - 1].VArr - v[i];
                Vector3d vInfOut = legs[i].VDep - v[i];
                FlybyResult fl = FlybyGeometry.Evaluate(s.MuVia[i], s.ViaMinPeriapsis[i], s.ViaSoiRadius[i], vInfIn, vInfOut);
                if (!(fl.PeriapsisRadius > 0d)) { return false; }
                if (!double.IsFinite(fl.PoweredDv + fl.DeficitDv)) { return false; }
                flybys[i - 1] = new RouteFlyby
                {
                    StopIndex = i, Body = s.Bodies[i], Time = times[i],
                    VInfIn = vInfIn, VInfOut = vInfOut, BodyVelocity = v[i],
                    BodyRadius = s.ViaRadius != null && s.ViaRadius.Length > i ? s.ViaRadius[i] : 0d,
                    Flyby = fl,
                };
                flybyDv += fl.PoweredDv;
                deficit += fl.DeficitDv;
            }

            Vector3d vInfArr = legs[legsCount - 1].VArr - v[stops - 1];
            double arr = 0d;
            if (s.Capture == CaptureKind.Circular) { arr = ConicMath.CaptureDvCircular(s.MuTo, s.ParkRadiusTo, vInfArr.Magnitude); }
            else if (s.Capture == CaptureKind.Elliptic) { arr = ConicMath.CaptureDvEllipse(s.MuTo, s.ParkRadiusTo, s.CaptureEccentricity, vInfArr.Magnitude); }
            if (!double.IsFinite(arr)) { return false; }

            double total = dep + flybyDv + deficit + arr;
            if (!double.IsFinite(total)) { return false; }

            // Микроскопический недобор на границе rp = rpMin закрывается коррекцией и не должен
            // помечать маршрут «недобором» в списке (тот же допуск проверяет сборка плана).
            bool feasible = true;
            double deficitTol = FlybyPlanner.FlybyDeficitToleranceM + (1e-4d * total);
            for (int i = 0; i < flybys.Length; i++)
            {
                FlybyResult f = flybys[i].Flyby;
                feasible &= f.Feasible || f.DeficitDv <= deficitTol;
            }

            sol = new RouteSolution
            {
                Valid = true, Spec = s, Bodies = s.Bodies, Times = (double[])times.Clone(),
                Legs = legs, Flybys = flybys,
                DepDv = dep, ArrDv = arr, FlybyDv = flybyDv, DeficitDv = deficit, Total = total,
                VInfDep = vInfDep, VInfArr = vInfArr, Feasible = feasible,
            };
            return true;
        }

        /// <summary>Окна поиска по умолчанию: старт — 1.5 макс. синодического периода пары (старт, X), участки 0.35…2.0 Хоманна.</summary>
        public static bool DefaultWindows(RouteSpec s, double now, out RouteWindows w)
        {
            w = null;
            int stops = s.Bodies.Length;
            int legs = stops - 1;
            if (legs < 1) { return false; }
            double mu = s.MuCentral;
            if (!(mu > 0d)) { return false; }

            double[] h = new double[legs];
            double[] aBody = new double[stops];
            for (int k = 0; k < stops; k++)
            {
                if (!s.Tracks[k].TryEvaluate(now, out Vector3d rk, out Vector3d vk)) { return false; }
                double rn = rk.Magnitude;
                if (!(rn > 0d)) { return false; }
                double invA = (2d / rn) - (vk.SqrMagnitude / mu);
                if (!(Math.Abs(invA) > 1e-30d)) { return false; }
                aBody[k] = 1d / invA;
            }

            double Period(double a)
            {
                return 2d * Math.PI * Math.Sqrt(Math.Abs(a * a * a) / mu);
            }

            double maxSyn = 0d;
            double tStart = Period(aBody[0]);
            for (int k = 1; k < stops; k++)
            {
                if (s.Bodies[k] == s.Bodies[0]) { continue; }
                double tk = Period(aBody[k]);
                double syn = Math.Abs(tStart - tk) > 1e-3d * Math.Min(tStart, tk)
                    ? ConicMath.SynodicPeriod(tStart, tk)
                    : 2d * Math.Max(tStart, tk);
                if (double.IsFinite(syn) && syn > maxSyn) { maxSyn = syn; }
            }

            if (!(maxSyn > 0d)) { maxSyn = 2d * tStart; }
            if (!double.IsFinite(maxSyn) || !(maxSyn > 0d)) { return false; }

            for (int k = 0; k < legs; k++)
            {
                double aT = 0.5d * (aBody[k] + aBody[k + 1]);
                double hk = Math.PI * Math.Sqrt(Math.Abs(aT * aT * aT) / mu);
                if (!double.IsFinite(hk) || !(hk > 0d)) { return false; }
                h[k] = hk;
            }

            double span = s.SearchSpanS > 0d ? s.SearchSpanS : 1.5d * maxSyn;
            if (!(span > 0d)) { span = 2d * tStart; }
            double t0Lo = s.SearchStartS > 0d ? s.SearchStartS : now + Math.Max(0d, s.LeadTimeS);
            double t0Hi = t0Lo + span;

            bool limited = s.MaxFlightS > 0d;
            double sumH = 0d;
            for (int k = 0; k < legs; k++) { sumH += h[k]; }
            double minFrac = 0.35d;
            if (limited)
            {
                // Подбираем нижнюю долю Хоманна под лимит: даже очень короткий лимит должен оставить
                // сетке ненулевой диапазон времён (быстрые гиперболические дуги дороже, но возможны).
                double fit = sumH > 0d ? (0.5d * s.MaxFlightS) / sumH : 0.35d;
                minFrac = Math.Min(0.35d, Math.Max(0.005d, fit));
            }
            double maxFrac = 2.0d;

            w = new RouteWindows
            {
                Lo = new double[stops], Hi = new double[stops], Step = new double[stops],
                N = new int[stops], Hohmann = h,
            };
            // Абсолютный горизонт мира (конец запечённой эфемериды): ни отлёт, ни прибытие
            // не должны выходить за него — за концом интервала стенд считает только
            // кеплерово продолжение, а не 100-тельную модель.
            if (s.MaxTimeS > 0d)
            {
                double latestDepart = s.MaxTimeS - ((stops - 1) * s.MinLegS);
                if (t0Hi > latestDepart) { t0Hi = latestDepart; }
                if (!(t0Hi > t0Lo))
                {
                    // Оставляем одну точку отлёта: поиск проверит, влезают ли участки в остаток.
                    t0Hi = t0Lo;
                }
            }

            w.Lo[0] = t0Lo; w.Hi[0] = t0Hi; w.N[0] = NDepart;
            for (int k = 1; k < stops; k++)
            {
                w.Lo[k] = w.Lo[k - 1] + (minFrac * h[k - 1]);
                w.Hi[k] = w.Hi[k - 1] + (maxFrac * h[k - 1]);
                if (limited)
                {
                    double cap = t0Hi + s.MaxFlightS;
                    if (w.Hi[k] > cap) { w.Hi[k] = cap; }
                }

                if (s.MaxTimeS > 0d && w.Hi[k] > s.MaxTimeS) { w.Hi[k] = s.MaxTimeS; }
                w.N[k] = k == stops - 1 ? NFinal : NStop;
            }

            for (int k = 0; k < stops; k++)
            {
                if (s.MaxTimeS > 0d && !(w.Hi[k] >= w.Lo[k]) && k > 0)
                {
                    return false;
                }

                double width = w.Hi[k] - w.Lo[k];
                w.Step[k] = width > 0d ? width / Math.Max(1, w.N[k] - 1) : 1d;
            }

            return true;
        }

        private struct LegTable
        {
            public int NA, NB;
            public bool[] Ok;
            public Vector3d[] V1, V2;
        }

        private struct BeamState
        {
            public int TimeIdx;
            public int T0Idx;
            public Vector3d VInfIn;
            public double Cost;
            public int Parent;
        }

        private static double ArrivalCost(RouteSpec s, Vector3d vInfArr)
        {
            if (s.Capture == CaptureKind.Circular) { return ConicMath.CaptureDvCircular(s.MuTo, s.ParkRadiusTo, vInfArr.Magnitude); }
            if (s.Capture == CaptureKind.Elliptic) { return ConicMath.CaptureDvEllipse(s.MuTo, s.ParkRadiusTo, s.CaptureEccentricity, vInfArr.Magnitude); }
            return 0d;
        }

        private static double StopSoi(RouteSpec s, int stop)
        {
            if (stop < 0 || stop >= s.Bodies.Length) { return 0d; }
            if (s.StopSoiRadius != null && stop < s.StopSoiRadius.Length) { return s.StopSoiRadius[stop]; }
            if (stop >= 1 && stop <= s.Bodies.Length - 2 && s.ViaSoiRadius != null && stop < s.ViaSoiRadius.Length)
            {
                return s.ViaSoiRadius[stop];
            }

            return 0d;
        }

        /// <summary>
        /// Валидность патч-коники для участка: если один из концов не успевает выйти из своей сферы
        /// действия (v∞·dt мало по сравнению с SOI — типичный случай «возврата» к тому же телу с v∞
        /// в метры в секунду), проверяем геометрически: середина гелиоцентрической дуги должна лежать
        /// вне SOI обоих концов. Иначе это фиктивный участок, целиком лежащий внутри SOI (ε-возврат
        /// к родной планете), который ломает и смысл патч-коник, и n-body-коррекцию.
        /// </summary>
        internal static bool LegClearsSoi(double muCentral, Vector3d r0, Vector3d arcV1, double dt,
            Vector3d rA0, Vector3d vA0, double soiA, Vector3d rB1, Vector3d vB1, double soiB,
            double vInfDep, double vInfArr)
        {
            const double suspectFactor = 16d;
            bool suspectA = soiA > 0d && double.IsFinite(soiA) && !(vInfDep * dt >= suspectFactor * soiA);
            bool suspectB = soiB > 0d && double.IsFinite(soiB) && !(vInfArr * dt >= suspectFactor * soiB);
            if (!suspectA && !suspectB) { return true; }
            if (!(dt > 0d)) { return false; }

            double half = 0.5d * dt;
            if (!UniversalKepler.TryPropagate(muCentral, r0, arcV1, half, out Vector3d arcMid, out _)) { return false; }
            if (suspectA)
            {
                if (!UniversalKepler.TryPropagate(muCentral, rA0, vA0, half, out Vector3d bodyMid, out _)) { return false; }
                if ((arcMid - bodyMid).Magnitude <= soiA) { return false; }
            }

            if (suspectB)
            {
                if (!UniversalKepler.TryPropagate(muCentral, rB1, vB1, -half, out Vector3d bodyMid, out _)) { return false; }
                if ((arcMid - bodyMid).Magnitude <= soiB) { return false; }
            }

            return true;
        }

        private static double[] Times(RouteWindows w, int k)
        {
            var t = new double[w.N[k]];
            for (int i = 0; i < t.Length; i++) { t[i] = w.Lo[k] + (i * w.Step[k]); }
            return t;
        }

        private static LegTable BuildLeg(RouteSpec s, int legIndex, Vector3d[] rA, Vector3d[] vA, bool[] okA, Vector3d[] rB, Vector3d[] vB, bool[] okB, double[] tA, double[] tB, CancellationToken ct)
        {
            int na = rA.Length, nb = rB.Length;
            double soiA = StopSoi(s, legIndex), soiB = StopSoi(s, legIndex + 1);
            var table = new LegTable
            {
                NA = na, NB = nb,
                Ok = new bool[na * nb], V1 = new Vector3d[na * nb], V2 = new Vector3d[na * nb],
            };
            Action<int> fillRow = i =>
            {
                if (!okA[i]) { return; }
                int row = i * nb;
                for (int j = 0; j < nb; j++)
                {
                    if (!okB[j]) { continue; }
                    double dt = tB[j] - tA[i];
                    if (!(dt >= s.MinLegS)) { continue; }
                    if (!LambertPrograde.TrySolve(s.MuCentral, rA[i], rB[j], dt, s.Normal, s.Prograde, out Vector3d v1, out Vector3d v2)) { continue; }
                    if (!(TransferScanner.ArcMinRadius(s.MuCentral, rA[i], v1, rB[j]) >= s.MinCentralRadius)) { continue; }
                    if (!LegClearsSoi(s.MuCentral, rA[i], v1, dt, rA[i], vA[i], soiA, rB[j], vB[j], soiB,
                        (v1 - vA[i]).Magnitude, (v2 - vB[j]).Magnitude))
                    {
                        continue;
                    }

                    table.Ok[row + j] = true;
                    table.V1[row + j] = v1;
                    table.V2[row + j] = v2;
                }
            };
            if (s.SerialLegTables)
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

        private static List<BeamState> PruneBuckets(List<BeamState> candidates, int keyCount, Func<BeamState, int> key, int maxPerBucket)
        {
            var buckets = new List<BeamState>[keyCount];
            foreach (BeamState st in candidates)
            {
                int k = key(st);
                if (k < 0 || k >= keyCount) { continue; }
                List<BeamState> list = buckets[k];
                if (list == null) { list = new List<BeamState>(); buckets[k] = list; }
                list.Add(st);
            }

            var result = new List<BeamState>();
            for (int k = 0; k < keyCount; k++)
            {
                List<BeamState> list = buckets[k];
                if (list == null) { continue; }
                if (list.Count > maxPerBucket)
                {
                    list.Sort((a, b) =>
                    {
                        int c = a.Cost.CompareTo(b.Cost);
                        if (c != 0) { return c; }
                        c = a.TimeIdx.CompareTo(b.TimeIdx);
                        if (c != 0) { return c; }
                        c = a.T0Idx.CompareTo(b.T0Idx);
                        if (c != 0) { return c; }
                        c = a.Parent.CompareTo(b.Parent);
                        if (c != 0) { return c; }
                        c = a.VInfIn.X.CompareTo(b.VInfIn.X);
                        if (c != 0) { return c; }
                        c = a.VInfIn.Y.CompareTo(b.VInfIn.Y);
                        return c != 0 ? c : a.VInfIn.Z.CompareTo(b.VInfIn.Z);
                    });
                    list.RemoveRange(maxPerBucket, list.Count - maxPerBucket);
                }

                result.AddRange(list);
            }

            return result;
        }

        private static int T0Bucket(int t0Idx, int n0)
        {
            int b = (t0Idx * T0Buckets) / Math.Max(1, n0);
            return Math.Max(0, Math.Min(T0Buckets - 1, b));
        }

        /// <summary>Поиск для одного фиксированного порядка тел (окна по умолчанию от now).</summary>
        public static List<RouteSolution> Search(RouteSpec s, double now, int topK = 8, CancellationToken ct = default)
        {
            var results = new List<RouteSolution>();
            int stops = s == null ? 0 : s.Bodies.Length;
            if (s == null || stops < 2 || !DefaultWindows(s, now, out RouteWindows w)) { return results; }
            return Search(s, w, topK, ct);
        }

        private sealed class HermiteTrack : IOrbitTrack
        {
            private readonly double t0, h;
            private readonly Vector3d[] p, v;
            private readonly bool[] ok;

            public HermiteTrack(IOrbitTrack source, double start, double step, int count)
            {
                t0 = start; h = step;
                p = new Vector3d[count]; v = new Vector3d[count]; ok = new bool[count];
                // Выборка идёт по возрастанию времени: дисковое окно эфемериды читается вперёд без переоткрытия.
                for (int i = 0; i < count; i++)
                {
                    ok[i] = source.TryEvaluate(start + (i * step), out p[i], out v[i]);
                }
            }

            public bool TryEvaluate(double t, out Vector3d r, out Vector3d vel)
            {
                r = vel = Vector3d.Zero;
                double x = (t - t0) / h;
                if (!(x >= 0d) || x > ok.Length - 1) { return false; }
                int i = (int)Math.Floor(x);
                if (i >= ok.Length - 1) { i = ok.Length - 2; }
                if (i < 0 || !ok[i] || !ok[i + 1]) { return false; }
                double u = x - i;
                if (u < 0d) { u = 0d; }
                double u2 = u * u, u3 = u2 * u;
                double h00 = (2d * u3) - (3d * u2) + 1d;
                double h10 = u3 - (2d * u2) + u;
                double h01 = (-2d * u3) + (3d * u2);
                double h11 = u3 - u2;
                r = (p[i] * h00) + (v[i] * (h10 * h)) + (p[i + 1] * h01) + (v[i + 1] * (h11 * h));
                double d00 = (6d * u2) - (6d * u);
                double d10 = (3d * u2) - (4d * u) + 1d;
                double d01 = (-6d * u2) + (6d * u);
                double d11 = (3d * u2) - (2d * u);
                vel = ((p[i] * d00) + (v[i] * (d10 * h)) + (p[i + 1] * d01) + (v[i + 1] * (d11 * h))) * (1d / h);
                return r.IsFinite && vel.IsFinite;
            }
        }

        private static RouteSpec CopySpec(RouteSpec s, IOrbitTrack[] tracks)
        {
            return new RouteSpec
            {
                MuCentral = s.MuCentral, MinCentralRadius = s.MinCentralRadius, Bodies = s.Bodies, Tracks = tracks,
                Normal = s.Normal, Prograde = s.Prograde, MuFrom = s.MuFrom, ParkRadiusFrom = s.ParkRadiusFrom,
                MuVia = s.MuVia, ViaMinPeriapsis = s.ViaMinPeriapsis, ViaSoiRadius = s.ViaSoiRadius, ViaRadius = s.ViaRadius,
                StopSoiRadius = s.StopSoiRadius,
                MuTo = s.MuTo, ParkRadiusTo = s.ParkRadiusTo, Capture = s.Capture, CaptureEccentricity = s.CaptureEccentricity,
                MinLegS = s.MinLegS, MaxFlightS = s.MaxFlightS, MaxTimeS = s.MaxTimeS, SearchSpanS = s.SearchSpanS, SearchStartS = s.SearchStartS,
                SerialLegTables = s.SerialLegTables, FastScan = s.FastScan, LeadTimeS = s.LeadTimeS,
            };
        }

        /// <summary>
        /// Если одно тело встречается в маршруте несколько раз (старт → ... → оно же → ...), точные вызовы
        /// эфемериды на двух датах «дёргают» единственное дисковое окно BakedEphemeris туда-сюда на каждом шаге
        /// симплекса (замер: 18 мкс → 219 мкс на оценку). Для непрерывного уточнения такое тело заменяется
        /// эрмитовой выборкой с шагом 0.5 сут (ошибка положения ≈ 40 м), а итог всё равно пересчитывается точно.
        /// </summary>
        /// <summary>
        /// Потокобезопасная ленивая эрмитова выборка состояний тела для непрерывного уточнения:
        /// BakedEphemeris читает окно из файла на каждый вызов, а Нелдер–Мид делает десятки тысяч
        /// близких по времени обращений. Узлы (шаг 0.25 сут) считаются один раз на окно/батч стартов;
        /// итоговое решение всегда пересчитывается по точным трекам (Evaluate с исходным RouteSpec).
        /// </summary>
        private sealed class CachedHermiteTrack : IOrbitTrack
        {
            private struct Node
            {
                public Vector3d P, V;
                public bool Ok;
            }

            private readonly IOrbitTrack source;
            private readonly double step;
            private readonly Dictionary<long, Node> nodes = new Dictionary<long, Node>();
            private readonly object gate = new object();

            public CachedHermiteTrack(IOrbitTrack source, double step)
            {
                this.source = source;
                this.step = step > 0d ? step : 21600d;
            }

            private Node Get(long idx)
            {
                lock (gate)
                {
                    if (nodes.TryGetValue(idx, out Node memo)) { return memo; }
                }

                var n = new Node();
                if (source != null)
                {
                    double t = idx * step;
                    if (source.TryEvaluate(t, out Vector3d p, out Vector3d v) && p.IsFinite && v.IsFinite)
                    {
                        n.P = p; n.V = v; n.Ok = true;
                    }
                }

                lock (gate) { nodes[idx] = n; }
                return n;
            }

            public bool TryEvaluate(double t, out Vector3d r, out Vector3d vel)
            {
                r = vel = Vector3d.Zero;
                if (source == null || !double.IsFinite(t)) { return false; }
                double x = t / step;
                if (!double.IsFinite(x) || x > 4e18d || x < -4e18d) { return false; }
                long i = (long)Math.Floor(x);
                double u = x - i;
                Node a = Get(i);
                Node b = Get(i + 1);
                if (u <= 1e-12d)
                {
                    if (!a.Ok) { return false; }
                    r = a.P; vel = a.V;
                    return true;
                }

                if (u >= 1d - 1e-12d)
                {
                    if (!b.Ok) { return false; }
                    r = b.P; vel = b.V;
                    return true;
                }

                if (!a.Ok || !b.Ok) { return false; }
                double u2 = u * u, u3 = u2 * u;
                double h00 = (2d * u3) - (3d * u2) + 1d;
                double h10 = u3 - (2d * u2) + u;
                double h01 = (-2d * u3) + (3d * u2);
                double h11 = u3 - u2;
                r = (a.P * h00) + (a.V * (h10 * step)) + (b.P * h01) + (b.V * (h11 * step));
                double d00 = (6d * u2) - (6d * u);
                double d10 = (3d * u2) - (4d * u) + 1d;
                double d01 = (-6d * u2) + (6d * u);
                double d11 = (3d * u2) - (2d * u);
                vel = ((a.P * d00) + (a.V * (d10 * step)) + (b.P * d01) + (b.V * (d11 * step))) * (1d / step);
                return r.IsFinite && vel.IsFinite;
            }
        }

        private static RouteSpec BuildRefineSpec(RouteSpec s, RouteWindows w)
        {
            int stops = s.Bodies.Length;
            var optTracks = (IOrbitTrack[])s.Tracks.Clone();
            bool any = false;
            for (int k = 0; k < stops; k++)
            {
                int body = s.Bodies[k];
                bool duplicate = false, first = true;
                for (int j = 0; j < stops; j++)
                {
                    if (s.Bodies[j] != body) { continue; }
                    if (j < k) { first = false; }
                    if (j != k) { duplicate = true; }
                }

                if (!duplicate || !first) { continue; }
                double lo = double.MaxValue, hi = double.MinValue;
                for (int j = 0; j < stops; j++)
                {
                    if (s.Bodies[j] != body) { continue; }
                    lo = Math.Min(lo, w.Lo[j] - w.Step[j]);
                    hi = Math.Max(hi, w.Hi[j] + w.Step[j]);
                }

                const double sampleStep = 43200d; // 0.5 сут
                lo -= sampleStep; hi += sampleStep;
                int count = (int)Math.Ceiling((hi - lo) / sampleStep) + 1;
                if (count < 2 || count > 200000) { continue; }
                var ht = new HermiteTrack(s.Tracks[k], lo, sampleStep, count);
                for (int j = 0; j < stops; j++)
                {
                    if (s.Bodies[j] == body) { optTracks[j] = ht; }
                }

                any = true;
            }

            return any ? CopySpec(s, optTracks) : s;
        }

        internal static int SeedBudget(int stops, bool fastScan)
        {
            int n = stops <= 3 ? RefineSeedsShort : stops == 4 ? RefineSeedsMedium : stops == 5 ? RefineSeedsLong : RefineSeedsVeryLong;
            if (fastScan) { n = Math.Max(8, (n + 1) / 2); }
            return n;
        }

        internal static int GlobalSeedBudget(int stops)
        {
            return stops <= 3 ? GlobalSeedsShort : stops == 4 ? GlobalSeedsMedium : stops == 5 ? GlobalSeedsLong : GlobalSeedsVeryLong;
        }

        /// <summary>
        /// Строит сетку/лучевой поиск для одного окна и возвращает разнообразные стартовые расписания
        /// для непрерывного уточнения (без самого уточнения). Позволяет объединять окна широкого диапазона
        /// и уточнять только лучшие старты по всему горизонту.
        /// </summary>
        private static RouteSeedBatch CollectSeedBatch(RouteSpec s, RouteWindows w, int seedBudget, CancellationToken ct)
        {
            int stops = s.Bodies.Length;
            int legsCount = stops - 1;
            if (legsCount < 1 || seedBudget < 1) { return null; }
            for (int k = 0; k < stops; k++)
            {
                if (w.N[k] < 2 || !(w.Hi[k] > w.Lo[k])) { return null; }
            }

            double[] t0 = Times(w, 0);
            var times = new double[stops][];
            for (int k = 0; k < stops; k++) { times[k] = Times(w, k); }

            var rs = new Vector3d[stops][];
            var vs = new Vector3d[stops][];
            var oks = new bool[stops][];
            for (int k = 0; k < stops; k++)
            {
                int n = w.N[k];
                rs[k] = new Vector3d[n]; vs[k] = new Vector3d[n]; oks[k] = new bool[n];
                for (int i = 0; i < n; i++)
                {
                    oks[k][i] = s.Tracks[k] != null && s.Tracks[k].TryEvaluate(times[k][i], out rs[k][i], out vs[k][i]);
                }
            }

            var legTables = new LegTable[legsCount];
            for (int k = 0; k < legsCount; k++)
            {
                ct.ThrowIfCancellationRequested();
                legTables[k] = BuildLeg(s, k, rs[k], vs[k], oks[k], rs[k + 1], vs[k + 1], oks[k + 1], times[k], times[k + 1], ct);
            }

            bool limited = s.MaxFlightS > 0d;
            double maxFlight = s.MaxFlightS;
            const double flightEps = 1e-3d; // секунды: запас на округление сетки

            var layers = new List<BeamState>[stops];

            // --- слой 1: отлёт со старта к первой остановке
            {
                int n0 = w.N[0], n1 = w.N[1];
                LegTable leg = legTables[0];
                var cand = new List<BeamState>();
                for (int i = 0; i < n0; i++)
                {
                    if (!oks[0][i]) { continue; }
                    int row = i * n1;
                    for (int j = 0; j < n1; j++)
                    {
                        if (!leg.Ok[row + j]) { continue; }
                        if (!oks[1][j]) { continue; }
                        double flight = times[1][j] - times[0][i];
                        if (limited && flight > maxFlight + flightEps) { continue; }
                        Vector3d vInfDep = leg.V1[row + j] - vs[0][i];
                        double dep = ConicMath.EscapeDvCircular(s.MuFrom, s.ParkRadiusFrom, vInfDep.Magnitude);
                        if (!double.IsFinite(dep)) { continue; }
                        Vector3d vInfArr = leg.V2[row + j] - vs[1][j];
                        double cost = dep;
                        if (stops == 2)
                        {
                            double arr = ArrivalCost(s, vInfArr);
                            if (!double.IsFinite(arr)) { continue; }
                            cost += arr;
                        }

                        cand.Add(new BeamState
                        {
                            TimeIdx = j, T0Idx = i, VInfIn = vInfArr, Cost = cost, Parent = -1,
                        });
                    }
                }

                // Прунинг одинаков для режима с лимитом времени и без него: лимит только отсекает
                // недопустимые по времени состояния. Иначе необязывающий лимит менял бы результат поиска.
                int buckets = n1 * T0Buckets;
                layers[1] = PruneBuckets(cand, buckets, st => (st.TimeIdx * T0Buckets) + T0Bucket(st.T0Idx, n0), BeamPerNode);
                if (layers[1].Count == 0) { return null; }
            }

            // --- слои 2..stops-1: пролёт у промежуточной остановки и переход к следующей
            for (int k = 1; k <= stops - 2; k++)
            {
                List<BeamState> prev = layers[k];
                int nK = w.N[k], nNext = w.N[k + 1];
                LegTable leg = legTables[k];
                bool last = k + 1 == stops - 1;
                var cand = new List<BeamState>();
                for (int si = 0; si < prev.Count; si++)
                {
                    BeamState st = prev[si];
                    int j = st.TimeIdx;
                    int row = j * nNext;
                    Vector3d vBodyK = vs[k][j];
                    double depTime = t0[st.T0Idx];
                    for (int l = 0; l < nNext; l++)
                    {
                        if (!leg.Ok[row + l] || !oks[k + 1][l]) { continue; }
                        if (limited && (times[k + 1][l] - depTime) > maxFlight + flightEps) { continue; }
                        Vector3d vInfOut = leg.V1[row + l] - vBodyK;
                        FlybyResult fl = FlybyGeometry.Evaluate(s.MuVia[k], s.ViaMinPeriapsis[k], s.ViaSoiRadius[k], st.VInfIn, vInfOut);
                        if (!(fl.PeriapsisRadius > 0d)) { continue; }
                        double cost = st.Cost + fl.PoweredDv + fl.DeficitDv;
                        if (!double.IsFinite(cost)) { continue; }
                        Vector3d vInfArr = leg.V2[row + l] - vs[k + 1][l];
                        if (last)
                        {
                            double arr = ArrivalCost(s, vInfArr);
                            if (!double.IsFinite(arr)) { continue; }
                            cost += arr;
                        }

                        cand.Add(new BeamState
                        {
                            TimeIdx = l, T0Idx = st.T0Idx, VInfIn = vInfArr, Cost = cost, Parent = si,
                        });
                    }
                }

                ct.ThrowIfCancellationRequested();
                int bucketsCount = last ? nNext : nNext * T0Buckets;
                layers[k + 1] = PruneBuckets(cand, bucketsCount,
                    st => last ? st.TimeIdx : (st.TimeIdx * T0Buckets) + T0Bucket(st.T0Idx, w.N[0]), BeamPerNode);
                if (layers[k + 1].Count == 0) { return null; }
            }

            // --- отбор стартов для непрерывного уточнения: разные бассейны по сетке
            List<BeamState> finalStates = layers[stops - 1];
            var ordered = new List<int>(finalStates.Count);
            for (int i = 0; i < finalStates.Count; i++) { ordered.Add(i); }
            ordered.Sort((a, b) =>
            {
                int c = finalStates[a].Cost.CompareTo(finalStates[b].Cost);
                if (c != 0) { return c; }
                c = finalStates[a].TimeIdx.CompareTo(finalStates[b].TimeIdx);
                if (c != 0) { return c; }
                c = finalStates[a].T0Idx.CompareTo(finalStates[b].T0Idx);
                if (c != 0) { return c; }
                c = finalStates[a].Parent.CompareTo(finalStates[b].Parent);
                if (c != 0) { return c; }
                c = finalStates[a].VInfIn.X.CompareTo(finalStates[b].VInfIn.X);
                if (c != 0) { return c; }
                c = finalStates[a].VInfIn.Y.CompareTo(finalStates[b].VInfIn.Y);
                return c != 0 ? c : finalStates[a].VInfIn.Z.CompareTo(finalStates[b].VInfIn.Z);
            });

            var pickedIdx = new List<int[]>();
            var pickedScores = new List<double>();
            foreach (int fi in ordered)
            {
                int[] idx = Reconstruct(finalStates, layers, fi, stops);
                bool far = true;
                foreach (int[] p in pickedIdx)
                {
                    int maxDiff = 0;
                    for (int k = 0; k < stops; k++) { maxDiff = Math.Max(maxDiff, Math.Abs(p[k] - idx[k])); }
                    if (maxDiff < 2) { far = false; break; }
                }

                if (!far) { continue; }
                pickedIdx.Add(idx);
                pickedScores.Add(finalStates[fi].Cost);
                if (pickedIdx.Count >= seedBudget) { break; }
            }

            if (pickedIdx.Count == 0) { return null; }
            // Ленивый кэш состояний (эрмитова выборка 0.25 сут) на каждое тело: одинаковые тела
            // в разных остановках делят один кэш, а точный RouteSpec остаётся для финального Evaluate.
            const double cacheStepS = 21600d; // ~2.5 м эрмитовой ошибки; финал всегда пересчитывается точно
            var fastTracks = new IOrbitTrack[stops];
            var byBody = new Dictionary<int, CachedHermiteTrack>();
            for (int k = 0; k < stops; k++)
            {
                int body = s.Bodies != null && k < s.Bodies.Length ? s.Bodies[k] : k;
                if (!byBody.TryGetValue(body, out CachedHermiteTrack cached))
                {
                    IOrbitTrack src = s.Tracks != null && k < s.Tracks.Length ? s.Tracks[k] : null;
                    cached = new CachedHermiteTrack(src, cacheStepS);
                    byBody[body] = cached;
                }

                fastTracks[k] = cached;
            }

            var batch = new RouteSeedBatch
            {
                Spec = s,
                RefineSpec = CopySpec(s, fastTracks),
                Win = w,
            };
            batch.Seeds = new List<RouteSeedCandidate>(pickedIdx.Count);
            for (int i = 0; i < pickedIdx.Count; i++)
            {
                int[] idx = pickedIdx[i];
                var x0 = new double[stops];
                for (int k = 0; k < stops; k++) { x0[k] = times[k][idx[k]]; }
                batch.Seeds.Add(new RouteSeedCandidate { Times = x0, Score = pickedScores[i], Indices = idx });
            }

            return batch;
        }

        internal static RouteSeedBatch CollectSeeds(RouteSpec s, RouteWindows w, int seedBudget, CancellationToken ct)
        {
            if (s == null || w == null) { return null; }
            ct.ThrowIfCancellationRequested();
            int stops = s.Bodies.Length;
            if (stops < 2) { return null; }
            return CollectSeedBatch(s, w, seedBudget, ct);
        }

        private static double EvaluateCost(RouteSpec s, double[] times, Vector3d[] r, Vector3d[] v, Vector3d[] vDep, Vector3d[] vArr)
        {
            int stops = s.Bodies.Length;
            if (times == null || times.Length != stops) { return double.NaN; }
            for (int k = 0; k + 1 < stops; k++)
            {
                if (!(times[k + 1] - times[k] >= s.MinLegS)) { return double.NaN; }
            }

            double flight = times[stops - 1] - times[0];
            if (!(flight > 0d)) { return double.NaN; }
            if (s.MaxFlightS > 0d && flight > s.MaxFlightS + 1e-6d) { return double.NaN; }
            if (s.MaxTimeS > 0d && times[stops - 1] > s.MaxTimeS + 1e-3d) { return double.NaN; }

            for (int k = 0; k < stops; k++)
            {
                if (s.Tracks[k] == null || !s.Tracks[k].TryEvaluate(times[k], out r[k], out v[k])) { return double.NaN; }
            }

            int legsCount = stops - 1;
            for (int k = 0; k < legsCount; k++)
            {
                double dt = times[k + 1] - times[k];
                if (!LambertPrograde.TrySolve(s.MuCentral, r[k], r[k + 1], dt, s.Normal, s.Prograde, out Vector3d v1, out Vector3d v2))
                {
                    return double.NaN;
                }

                if (!(TransferScanner.ArcMinRadius(s.MuCentral, r[k], v1, r[k + 1]) >= s.MinCentralRadius)) { return double.NaN; }
                double soiA = StopSoi(s, k), soiB = StopSoi(s, k + 1);
                if (!LegClearsSoi(s.MuCentral, r[k], v1, dt, r[k], v[k], soiA, r[k + 1], v[k + 1], soiB,
                    (v1 - v[k]).Magnitude, (v2 - v[k + 1]).Magnitude))
                {
                    return double.NaN;
                }

                vDep[k] = v1;
                vArr[k] = v2;
            }

            Vector3d vInfDep = vDep[0] - v[0];
            double dep = ConicMath.EscapeDvCircular(s.MuFrom, s.ParkRadiusFrom, vInfDep.Magnitude);
            if (!double.IsFinite(dep)) { return double.NaN; }

            double flybyDv = 0d, deficit = 0d;
            for (int i = 1; i <= stops - 2; i++)
            {
                Vector3d vInfIn = vArr[i - 1] - v[i];
                Vector3d vInfOut = vDep[i] - v[i];
                FlybyResult fl = FlybyGeometry.Evaluate(s.MuVia[i], s.ViaMinPeriapsis[i], s.ViaSoiRadius[i], vInfIn, vInfOut);
                if (!(fl.PeriapsisRadius > 0d)) { return double.NaN; }
                if (!double.IsFinite(fl.PoweredDv + fl.DeficitDv)) { return double.NaN; }
                flybyDv += fl.PoweredDv;
                deficit += fl.DeficitDv;
            }

            Vector3d vInfArr = vArr[legsCount - 1] - v[stops - 1];
            double arr = 0d;
            if (s.Capture == CaptureKind.Circular) { arr = ConicMath.CaptureDvCircular(s.MuTo, s.ParkRadiusTo, vInfArr.Magnitude); }
            else if (s.Capture == CaptureKind.Elliptic) { arr = ConicMath.CaptureDvEllipse(s.MuTo, s.ParkRadiusTo, s.CaptureEccentricity, vInfArr.Magnitude); }
            if (!double.IsFinite(arr)) { return double.NaN; }

            double total = dep + flybyDv + deficit + arr;
            return double.IsFinite(total) ? total : double.NaN;
        }

        /// <summary>
        /// Уточнение одного стартового расписания: ограниченный (проекция в окна и лимит полёта)
        /// Нелдер–Мид с детерминированными перезапусками. Перезапуски сбрасывают вырожденный симплекс
        /// на изломах |v∞out|−|v∞in| и на границе лимита полёта/времени, поэтому оптимум не зависит от
        /// случайного схлопывания симплекса.
        /// </summary>
        internal static RouteSolution RefineSeed(RouteSeedBatch batch, RouteSeedCandidate seed, CancellationToken ct)
        {
            if (batch == null || seed == null || seed.Times == null) { return null; }
            RouteSpec s = batch.Spec;
            RouteSpec refineSpec = batch.RefineSpec;
            RouteWindows w = batch.Win;
            int stops = s.Bodies.Length;
            if (stops < 2 || seed.Times.Length != stops) { return null; }

            var lo = new double[stops];
            var hi = new double[stops];
            for (int k = 0; k < stops; k++)
            {
                lo[k] = k == 0 ? w.Lo[k] : w.Lo[k] - w.Step[k];
                hi[k] = w.Hi[k] + w.Step[k];
                if (!double.IsFinite(lo[k]) || !double.IsFinite(hi[k])) { return null; }
            }

            if (s.MaxTimeS > 0d && hi[stops - 1] > s.MaxTimeS) { hi[stops - 1] = s.MaxTimeS; }
            // Capture = None + MaxFlightS: стоимость прибытия не ограничивает время прибытия
            // напрямую, поэтому вдоль t_last − t_0 = MaxFlightS есть плоское направление, и
            // оптимум часто лежит на этой границе. Проекция симплекса держит границу точно, а
            // детерминированные перезапуски не дают симплексу схлопнуться на изломе/границе.
            double maxFlight = s.MaxFlightS;
            bool limited = maxFlight > 0d;
            double minLeg = s.MinLegS;

            void ProjectInPlace(double[] x)
            {
                for (int k = 0; k < stops; k++)
                {
                    if (!double.IsFinite(x[k])) { x[k] = lo[k]; }
                    if (x[k] < lo[k]) { x[k] = lo[k]; }
                    else if (x[k] > hi[k]) { x[k] = hi[k]; }
                }

                if (limited && x[stops - 1] - x[0] > maxFlight)
                {
                    x[stops - 1] = x[0] + maxFlight;
                }

                for (int k = 1; k < stops; k++)
                {
                    double minT = x[k - 1] + minLeg;
                    if (x[k] < minT)
                    {
                        x[k] = minT;
                        if (x[k] > hi[k]) { x[k] = hi[k]; }
                    }
                }

                if (limited && x[stops - 1] - x[0] > maxFlight)
                {
                    x[stops - 1] = x[0] + maxFlight;
                }
            }

            bool IsFeasible(double[] x)
            {
                for (int k = 0; k < stops; k++)
                {
                    if (!double.IsFinite(x[k]) || x[k] < lo[k] - 1e-9d || x[k] > hi[k] + 1e-9d) { return false; }
                }

                if (limited && x[stops - 1] - x[0] > maxFlight + 1e-3d) { return false; }
                if (s.MaxTimeS > 0d && x[stops - 1] > s.MaxTimeS + 1e-3d) { return false; }
                for (int k = 0; k + 1 < stops; k++)
                {
                    if (x[k + 1] - x[k] < minLeg - 1e-9d) { return false; }
                }

                return true;
            }

            var rScratch = new Vector3d[stops];
            var vScratch = new Vector3d[stops];
            var vDepScratch = new Vector3d[stops - 1];
            var vArrScratch = new Vector3d[stops - 1];
            double Eval(double[] x)
            {
                if (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
                if (!IsFeasible(x)) { return 1e15d; }
                double total = EvaluateCost(refineSpec, x, rScratch, vScratch, vDepScratch, vArrScratch);
                return double.IsNaN(total) ? 1e15d : total;
            }

            var best = (double[])seed.Times.Clone();
            ProjectInPlace(best);
            if (!IsFeasible(best)) { return null; }
            double bestVal = Eval(best);
            if (!(bestVal < 1e14d)) { return null; }

            int restarts = s.FastScan ? 10 : 16;
            int maxIterPerRestart = s.FastScan ? 3000 : 4000;
            var sc = new double[stops];
            for (int k = 0; k < stops; k++) { sc[k] = Math.Max(1d, w.Step[k]) * 0.5d; }

            var simplex = new double[stops + 1][];
            for (int i = 0; i <= stops; i++) { simplex[i] = new double[stops]; }
            var values = new double[stops + 1];
            var centroid = new double[stops];
            var xr = new double[stops];
            var xe = new double[stops];
            var xc = new double[stops];

            void MakePoint(double t, double[] src, double[] dst)
            {
                for (int d = 0; d < stops; d++) { dst[d] = centroid[d] + (t * (src[d] - centroid[d])); }
                ProjectInPlace(dst);
            }

            for (int restart = 0; restart < restarts; restart++)
            {
                ct.ThrowIfCancellationRequested();
                int seedCode = restart + 1;
                Array.Copy(best, simplex[0], stops);
                ProjectInPlace(simplex[0]);
                values[0] = Eval(simplex[0]);

                for (int i = 0; i < stops; i++)
                {
                    double[] p = simplex[i + 1];
                    Array.Copy(best, p, stops);
                    int sgn;
                    unchecked { sgn = ((((seedCode * 1103515245) + 12345) >> (i + 1)) & 1) == 0 ? 1 : -1; }
                    p[i] += sgn * sc[i];
                    ProjectInPlace(p);
                    bool same = true;
                    for (int d = 0; d < stops; d++)
                    {
                        if (Math.Abs(p[d] - simplex[0][d]) > 1e-9d * Math.Max(1d, sc[d])) { same = false; break; }
                    }

                    if (same)
                    {
                        Array.Copy(best, p, stops);
                        p[i] -= sgn * sc[i];
                        ProjectInPlace(p);
                    }

                    values[i + 1] = Eval(p);
                }

                for (int iter = 0; iter < maxIterPerRestart; iter++)
                {
                    int loI = 0, hiI = 0;
                    for (int i = 1; i <= stops; i++)
                    {
                        if (values[i] < values[loI]) { loI = i; }
                        if (values[i] > values[hiI]) { hiI = i; }
                    }

                    int second = hiI == 0 ? 1 : 0;
                    for (int i = 0; i <= stops; i++)
                    {
                        if (i != hiI && values[i] > values[second]) { second = i; }
                    }

                    double size = 0d;
                    for (int i = 0; i <= stops; i++)
                    {
                        for (int d = 0; d < stops; d++)
                        {
                            double dz = Math.Abs(simplex[i][d] - simplex[loI][d]) / sc[d];
                            if (dz > size) { size = dz; }
                        }
                    }

                    if (size < 1e-10d) { break; }

                    for (int d = 0; d < stops; d++) { centroid[d] = 0d; }
                    for (int i = 0; i <= stops; i++)
                    {
                        if (i == hiI) { continue; }
                        for (int d = 0; d < stops; d++) { centroid[d] += simplex[i][d] / stops; }
                    }

                    MakePoint(-1d, simplex[hiI], xr);
                    double fr = Eval(xr);
                    if (fr < values[loI])
                    {
                        MakePoint(-2d, simplex[hiI], xe);
                        double fe = Eval(xe);
                        if (fe < fr) { Array.Copy(xe, simplex[hiI], stops); values[hiI] = fe; }
                        else { Array.Copy(xr, simplex[hiI], stops); values[hiI] = fr; }
                    }
                    else if (fr < values[second])
                    {
                        Array.Copy(xr, simplex[hiI], stops); values[hiI] = fr;
                    }
                    else
                    {
                        MakePoint(fr < values[hiI] ? -0.5d : 0.5d, simplex[hiI], xc);
                        double fc = Eval(xc);
                        if (fc < Math.Min(fr, values[hiI]))
                        {
                            Array.Copy(xc, simplex[hiI], stops); values[hiI] = fc;
                        }
                        else
                        {
                            for (int i = 0; i <= stops; i++)
                            {
                                if (i == loI) { continue; }
                                double[] row = simplex[i];
                                for (int d = 0; d < stops; d++)
                                {
                                    row[d] = simplex[loI][d] + (0.5d * (row[d] - simplex[loI][d]));
                                }

                                ProjectInPlace(row);
                                values[i] = Eval(row);
                            }
                        }
                    }
                }

                int bestI = 0;
                for (int i = 1; i <= stops; i++) { if (values[i] < values[bestI]) { bestI = i; } }
                double candVal = Eval(simplex[bestI]);
                if (candVal < bestVal - 1e-12d)
                {
                    Array.Copy(simplex[bestI], best, stops);
                    bestVal = candVal;
                }

                for (int k = 0; k < stops; k++)
                {
                    sc[k] *= (restart % 4 == 3) ? 2d : 0.7d;
                }
            }

            if (!IsFeasible(best)) { return null; }
            if (limited && best[stops - 1] - best[0] > maxFlight + 1e-3d) { return null; }
            if (s.MaxTimeS > 0d && best[stops - 1] > s.MaxTimeS + 1e-3d) { return null; }
            if (!Evaluate(s, best, out RouteSolution sol) || sol == null || !sol.Valid) { return null; }
            return sol;
        }

        public static List<RouteSolution> Search(RouteSpec s, RouteWindows w, int topK, CancellationToken ct = default)
        {
            var results = new List<RouteSolution>();
            if (s == null || w == null) { return results; }
            ct.ThrowIfCancellationRequested();
            int stops = s.Bodies.Length;
            int legsCount = stops - 1;
            if (legsCount < 1) { return results; }
            for (int k = 0; k < stops; k++)
            {
                if (w.N[k] < 2 || !(w.Hi[k] > w.Lo[k])) { return results; }
            }

            RouteSeedBatch batch = CollectSeedBatch(s, w, SeedBudget(stops, s.FastScan), ct);
            if (batch == null || batch.Seeds.Count == 0) { return results; }

            var slots = new RouteSolution[batch.Seeds.Count];
            if (batch.Seeds.Count == 1 || s.SerialLegTables)
            {
                for (int i = 0; i < batch.Seeds.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    slots[i] = RefineSeed(batch, batch.Seeds[i], ct);
                }
            }
            else
            {
                var po = new ParallelOptions { CancellationToken = ct };
                try
                {
                    Parallel.For(0, batch.Seeds.Count, po, i =>
                    {
                        ct.ThrowIfCancellationRequested();
                        slots[i] = RefineSeed(batch, batch.Seeds[i], ct);
                    });
                }
                catch (Exception) when (ct.IsCancellationRequested)
                {
                    throw new OperationCanceledException(ct);
                }
            }

            var refined = new List<RouteSolution>();
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i] != null) { refined.Add(slots[i]); }
            }

            refined.Sort(CompareFeasibleFirst);
            foreach (RouteSolution sol in refined)
            {
                bool same = false;
                foreach (RouteSolution kept in results)
                {
                    if (SameBodies(kept.Bodies, sol.Bodies) && CloseInTime(kept, sol)) { same = true; break; }
                }

                if (!same)
                {
                    results.Add(sol);
                    if (results.Count >= topK) { break; }
                }
            }

            return results;
        }

        /// <summary>Ранжирование: выполнимые маршруты всегда выше невыполнимых, внутри группы — по суммарному ΔV.</summary>
        public static int CompareFeasibleFirst(RouteSolution a, RouteSolution b)
        {
            if (a == null) { return b == null ? 0 : 1; }
            if (b == null) { return -1; }
            if (a.Feasible != b.Feasible) { return a.Feasible ? -1 : 1; }
            int cmp = a.Total.CompareTo(b.Total);
            if (cmp != 0) { return cmp; }
            // Детерминированный tie-break для равных (в пределах double) стоимостей:
            // иначе порядок мог бы зависеть от порядка уточнения/потоков.
            cmp = CompareIntArrays(a.Bodies, b.Bodies);
            if (cmp != 0) { return cmp; }
            cmp = CompareDoubleArrays(a.Times, b.Times);
            if (cmp != 0) { return cmp; }
            cmp = a.DepDv.CompareTo(b.DepDv);
            if (cmp != 0) { return cmp; }
            cmp = a.FlybyDv.CompareTo(b.FlybyDv);
            if (cmp != 0) { return cmp; }
            cmp = a.DeficitDv.CompareTo(b.DeficitDv);
            if (cmp != 0) { return cmp; }
            return a.ArrDv.CompareTo(b.ArrDv);
        }

        private static int CompareIntArrays(int[] a, int[] b)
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

        private static int CompareDoubleArrays(double[] a, double[] b)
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

        /// <summary>Один и тот же бассейн дат: все остановки сдвинуты не больше чем на 0.6 % полёта (и ≥ 3 сут).</summary>
        public static bool CloseInTime(RouteSolution a, RouteSolution b)
        {
            if (a == null || b == null || a.Times == null || b.Times == null || a.Times.Length != b.Times.Length) { return false; }
            double tol = Math.Max(3d * 86400d, 0.006d * Math.Max(a.FlightS, b.FlightS));
            for (int k = 0; k < a.Times.Length; k++)
            {
                if (Math.Abs(a.Times[k] - b.Times[k]) > tol) { return false; }
            }

            return true;
        }

        public static bool SameBodies(int[] a, int[] b)
        {
            if (a == null || b == null || a.Length != b.Length) { return false; }
            for (int i = 0; i < a.Length; i++) { if (a[i] != b[i]) { return false; } }
            return true;
        }

        private static int[] Reconstruct(List<BeamState> finalStates, List<BeamState>[] layers, int finalIndex, int stops)
        {
            var idx = new int[stops];
            BeamState st = finalStates[finalIndex];
            for (int layer = stops - 1; layer >= 1; layer--)
            {
                idx[layer] = st.TimeIdx;
                if (layer == 1)
                {
                    idx[0] = st.T0Idx;
                    break;
                }

                st = layers[layer - 1][st.Parent];
            }

            return idx;
        }
    }
}
