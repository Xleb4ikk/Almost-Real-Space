using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Galilego.Core;
using Galilego.Planning;

// Minimal stand-in for the controller-side diagnostics settings NavRouteBuilder only reads.
namespace Galilego.Tablet
{
    public enum PlannerMode { Transfer = 0, Flyby = 1, Auto = 2 }

    public sealed class PlannerSettings
    {
        public PlannerMode Mode = PlannerMode.Transfer;
        public int To = -1;
        public readonly List<int> Vias = new List<int>();
        public int Via
        {
            get { return Vias.Count > 0 ? Vias[0] : -1; }
            set { if (value < 0) { Vias.Clear(); } else if (Vias.Count == 0) { Vias.Add(value); } else { Vias[0] = value; } }
        }
    }
}

internal sealed class CircularWorld : IPlannerWorld
{
    private readonly double[] orbitRadius, bodyRadius, mu, angle0, omega, soi;
    public double Now = 0d;
    public Vector3d ShipPos, ShipVel;
    public double ShipRadius;

    public CircularWorld(double[] orbitRadius, double[] bodyRadius, double[] mu, double[] angle0, double[] omega, double[] soi)
    {
        this.orbitRadius = orbitRadius; this.bodyRadius = bodyRadius; this.mu = mu;
        this.angle0 = angle0; this.omega = omega; this.soi = soi;
        ShipRadius = bodyRadius[1] + 200e3;
        TryBodyState(1, 0d, out Vector3d bp, out Vector3d bv);
        Vector3d r = new Vector3d(ShipRadius, 0d, 0d);
        Vector3d v = new Vector3d(0d, Math.Sqrt(mu[1] / ShipRadius), 0d);
        ShipPos = bp + r; ShipVel = bv + v;
    }

    public double UniverseNow => Now;
    public int BodyCount => orbitRadius.Length;
    public string BodyName(int i) => "B" + i;
    public int ParentOf(int i) => i == 0 ? -1 : 0;
    public double Mu(int i) => mu[i];
    public double Radius(int i) => bodyRadius[i];
    public double SoiRadius(int i) => soi[i];
    public double SafeAltitude(int i) => 1e5d;
    public bool TryBodyState(int i, double t, out Vector3d p, out Vector3d v)
    {
        p = v = Vector3d.Zero;
        if (i < 0 || i >= orbitRadius.Length) { return false; }
        if (i == 0) { return true; }
        double a = angle0[i] + omega[i] * t;
        double c = Math.Cos(a), s = Math.Sin(a);
        p = new Vector3d(orbitRadius[i] * c, orbitRadius[i] * s, 0d);
        v = new Vector3d(-orbitRadius[i] * s * omega[i], orbitRadius[i] * c * omega[i], 0d);
        return true;
    }
    public bool TryShipState(out Vector3d p, out Vector3d v) { p = ShipPos; v = ShipVel; return true; }
    public int ShipBody() => 1;
}

/// <summary>
/// Метровая модель ошибки эфемерид: те же орбиты, но положение каждого тела смещено на ~1 м.
/// Регрессия авто-поиска: малая разница эфемерид не должна менять лучшую последовательность и ΔV.
/// </summary>
internal sealed class PerturbedWorld : IPlannerWorld
{
    private readonly CircularWorld inner;
    private readonly Vector3d[] offsets;

    public PerturbedWorld(CircularWorld inner, double amplitudeMeters)
    {
        this.inner = inner;
        int n = inner.BodyCount;
        offsets = new Vector3d[n];
        for (int i = 1; i < n; i++)
        {
            offsets[i] = new Vector3d(
                amplitudeMeters * Math.Sin(1.7d * i + 0.3d),
                amplitudeMeters * Math.Cos(0.9d * i + 1.1d),
                amplitudeMeters * Math.Sin(2.3d * i - 0.4d));
        }
    }

    public double UniverseNow => inner.UniverseNow;
    public int BodyCount => inner.BodyCount;
    public string BodyName(int i) => inner.BodyName(i);
    public int ParentOf(int i) => inner.ParentOf(i);
    public double Mu(int i) => inner.Mu(i);
    public double Radius(int i) => inner.Radius(i);
    public double SoiRadius(int i) => inner.SoiRadius(i);
    public double SafeAltitude(int i) => inner.SafeAltitude(i);
    public bool TryShipState(out Vector3d p, out Vector3d v) => inner.TryShipState(out p, out v);
    public int ShipBody() => inner.ShipBody();

    public bool TryBodyState(int i, double t, out Vector3d p, out Vector3d v)
    {
        if (!inner.TryBodyState(i, t, out p, out v)) { return false; }
        if (i >= 1 && i < offsets.Length) { p += offsets[i]; }
        return true;
    }
}

internal static class Program
{
    private static int failures = 0;
    private static int checks = 0;
    private const double AU = 1.495978707e11;
    private const double MuSun = 1.32712440018e20;

    private static string F(double v) => v.ToString("G12", CultureInfo.InvariantCulture);

    private static void Check(bool cond, string what)
    {
        checks++;
        if (!cond) { failures++; Console.WriteLine("FAIL: " + what); }
    }

    private static void Near(double a, double b, double relTol, string what)
    {
        double scale = Math.Max(1d, Math.Max(Math.Abs(a), Math.Abs(b)));
        bool ok = double.IsFinite(a) && double.IsFinite(b) && Math.Abs(a - b) <= relTol * scale;
        Check(ok, what + " got=" + F(a) + " exp=" + F(b) + " rel=" + F(Math.Abs(a - b) / scale));
    }

    private static HyperbolaAtPeriapsis MakeHyp(double mu, double rp, double vinf, Vector3d ax, Vector3d my)
    {
        ax = ax.Normalized; my = (my - (ax * Vector3d.Dot(my, ax))).Normalized;
        double vp = Math.Sqrt(vinf * vinf + 2d * mu / rp);
        double e = 1d + rp * vinf * vinf / mu;
        return new HyperbolaAtPeriapsis
        {
            Valid = true, AxisX = ax, MotionY = my, Normal = Vector3d.Cross(ax, my).Normalized,
            Rp = rp, Vp = vp, Eccentricity = e,
        };
    }

    private static void Main()
    {
        HyperbolaChecks();
        CircularWorld world = MakeWorld();
        RouteChecks(world);
        Console.WriteLine("checks=" + checks + " failures=" + failures);
        Environment.ExitCode = failures == 0 ? 0 : 1;
    }

    private static void HyperbolaChecks()
    {
        double mu = 3.986004418e14, rp = 7.0e6, vinf = 3200d;
        double e = 1d + rp * vinf * vinf / mu;
        Vector3d ax = new Vector3d(1, 0, 0), my = new Vector3d(0, 1, 0);
        HyperbolaAtPeriapsis hyp = MakeHyp(mu, rp, vinf, ax, my);
        Check(MultiFlybyPlanner.TryHyperbolaBefore(mu, hyp, 0d, out Vector3d p0), "hyp t=0 ok");
        Near(p0.X, rp, 1e-12, "hyp t=0 x");
        Near(p0.Y, 0d, 1e-12, "hyp t=0 y");

        // Short leads: compare against the verified universal-Kepler capture geometry.
        foreach (double days in new[] { 0.02d, 0.1d, 0.5d })
        {
            double dt = days * 86400d;
            Check(MultiFlybyPlanner.TryHyperbolaBefore(mu, hyp, dt, out Vector3d pa), "hyp lead ok " + F(days));
            CaptureGeometry.TryPositionBefore(mu, hyp, dt, out Vector3d pb);
            Near(pa.Magnitude, pb.Magnitude, 1e-9, "hyp vs universal |r| lead " + F(days));
            Near((pa - pb).Magnitude / Math.Max(1d, pa.Magnitude), 0d, 1e-9, "hyp vs universal vector lead " + F(days));
        }

        // Arbitrary orientation.
        Vector3d ax2 = new Vector3d(0.3, -0.7, 0.4).Normalized;
        Vector3d tmp = new Vector3d(0.1, 0.9, -0.2);
        Vector3d my2 = (tmp - (ax2 * Vector3d.Dot(tmp, ax2))).Normalized;
        HyperbolaAtPeriapsis hyp2 = MakeHyp(mu, rp, vinf, ax2, my2);
        double lead = 0.5d * 86400d;
        Check(MultiFlybyPlanner.TryHyperbolaBefore(mu, hyp2, lead, out Vector3d pA), "hyp2 ok");
        CaptureGeometry.TryPositionBefore(mu, hyp2, lead, out Vector3d pB);
        Near((pA - pB).Magnitude / Math.Max(1d, pA.Magnitude), 0d, 1e-9, "hyp2 vs universal vector");

        // Long leads where the universal solver overflows: must stay on the hyperbola r = p / (1 + e cos nu).
        double prev = rp;
        foreach (double days in new[] { 1d, 5d, 20d, 200d })
        {
            double dt = days * 86400d;
            Check(MultiFlybyPlanner.TryHyperbolaBefore(mu, hyp2, dt, out Vector3d p), "hyp long ok " + F(days));
            double r = p.Magnitude;
            double x = Vector3d.Dot(p, hyp2.AxisX), y = Vector3d.Dot(p, hyp2.MotionY);
            double cosNu = x / r;
            double conic = r * (1d + e * cosNu) - rp * (1d + e);
            Check(Math.Abs(conic) / (rp * (1d + e)) < 1e-9, "conic residual lead " + F(days) + " rel=" + F(conic / (rp * (1d + e))));
            Check(y < 0d, "incoming branch y<0 lead " + F(days));
            Check(r > prev, "monotone r lead " + F(days));
            prev = r;
        }

        // Radius at 20 d must be about v_inf * t for a long lead (within 10%, plus hyperbolic offset).
        Check(MultiFlybyPlanner.TryHyperbolaBefore(mu, hyp, 20d * 86400d, out Vector3d far), "hyp far 20d ok");
        double ratio = far.Magnitude / (vinf * 20d * 86400d);
        Check(ratio > 0.99d && ratio < 1.05d, "far radius ratio=" + F(ratio));

        // Parabolic-like and strongly hyperbolic cases stay finite where short leads are sane.
        HyperbolaAtPeriapsis hypE = MakeHyp(mu, rp, 100d, ax, my);      // huge e
        HyperbolaAtPeriapsis hypP = MakeHyp(mu, 4.2e7d, 1000d, ax, my); // huge rp, e near 1
        Check(MultiFlybyPlanner.TryHyperbolaBefore(mu, hypE, 3600d, out Vector3d pe) && pe.IsFinite, "strong hyperbola finite");
        Check(MultiFlybyPlanner.TryHyperbolaBefore(mu, hypP, 5d * 86400d, out Vector3d pp) && pp.IsFinite, "near-parabolic finite");
    }

    private static CircularWorld MakeWorld()
    {
        double[] r = { 0d, 1.0 * AU, 1.6 * AU, 2.5 * AU, 3.3 * AU };
        double[] br = { 6.0e8, 7.0e6, 6.0e7, 7.5e6, 7.0e6 };
        double[] mu = { MuSun, 3.986004418e14, 1.26686534e17, 5.0e14, 4.0e14 };
        double[] a0 = { 0d, 0.3d, 1.4d, 2.2d, 4.1d };
        double[] om = new double[r.Length];
        for (int i = 1; i < r.Length; i++) { om[i] = Math.Sqrt(MuSun / (r[i] * r[i] * r[i])); }
        double[] soi = { double.PositiveInfinity, 9.0e8, 7.0e10, 1.0e9, 1.0e9 };
        return new CircularWorld(r, br, mu, a0, om, soi);
    }

    private static RouteRequest OneViaRequest(bool optimize = false, double maxDays = 0d)
    {
        return new RouteRequest
        {
            From = 1, To = 3, Via = new[] { 2 }, OptimizeOrder = optimize,
            Capture = CaptureKind.Elliptic, ArrivalAltitudeM = 300e3, CaptureEccentricity = 0.25,
            MaxFlightDays = maxDays, LeadTimeS = 10d * 86400d,
        };
    }

    private static void RouteChecks(CircularWorld world)
    {
        double now = world.Now;
        double shipR = world.ShipRadius;
        RouteRequest rq = OneViaRequest();
        Check(MultiFlybyPlanner.TryBuildSpec(world, rq, new[] { 1, 2, 3 }, now, shipR, out RouteSpec spec, out string why), "build spec one via: " + why);
        Check(RouteSearch.DefaultWindows(spec, now, out RouteWindows win), "default windows");
        Check(win.N[0] > 2 && win.Hi[1] > win.Lo[1], "windows sensible");

        List<RouteSolution> routes = RouteSearch.Search(spec, win, 6);
        Check(routes.Count > 0, "one-via routes found");
        if (routes.Count == 0) { return; }
        RouteSolution sol = routes[0];
        Console.WriteLine("one-via: total=" + F(sol.Total) + " flightD=" + F(sol.FlightS / 86400d) + " feasible=" + sol.Feasible);

        // Cost recomputed independently from the public primitives (Lambert + flyby + escape/capture).
        double depDv = ConicMath.EscapeDvCircular(spec.MuFrom, spec.ParkRadiusFrom, sol.VInfDep.Magnitude);
        Near(sol.DepDv, depDv, 1e-12, "dep dv equals escape formula");
        double arrDv = ConicMath.CaptureDvEllipse(spec.MuTo, spec.ParkRadiusTo, rq.CaptureEccentricity, sol.VInfArr.Magnitude);
        Near(sol.ArrDv, arrDv, 1e-12, "arr dv equals capture formula");
        Check(sol.Total == sol.DepDv + sol.FlybyDv + sol.DeficitDv + sol.ArrDv, "total is sum of parts");
        Check(sol.Times[0] < sol.Times[1] && sol.Times[1] < sol.Times[2], "times ordered");
        Check(sol.Times[1] - sol.Times[0] >= spec.MinLegS && sol.Times[2] - sol.Times[1] >= spec.MinLegS, "legs >= MinLegS");
        Check(sol.Flybys.Length == 1, "one flyby");
        Near(sol.FlybyDv, sol.Flybys[0].Flyby.PoweredDv, 1e-12, "flyby dv part");
        Check(sol.Total < 1e6d, "route cost plausible");

        // Cross-check against the existing single-flyby engine on exactly the same dates.
        world.TryBodyState(1, sol.Times[0], out _, out _);
        var fspec = new FlybySpec
        {
            MuCentral = spec.MuCentral, MinCentralRadius = spec.MinCentralRadius,
            From = new BodyTrack(world, 1, 0), Via = new BodyTrack(world, 2, 0), To = new BodyTrack(world, 3, 0),
            Normal = spec.Normal, Prograde = true, MuFrom = spec.MuFrom, ParkRadiusFrom = spec.ParkRadiusFrom,
            MuVia = spec.MuVia[1], ViaMinPeriapsis = spec.ViaMinPeriapsis[1], ViaSoiRadius = spec.ViaSoiRadius[1],
            MuTo = spec.MuTo, ParkRadiusTo = spec.ParkRadiusTo, Capture = spec.Capture, CaptureEccentricity = spec.CaptureEccentricity,
        };
        if (FlybySearch.Evaluate(fspec, sol.Times[0], sol.Times[1], sol.Times[2], out FlybySolution old))
        {
            Near(sol.Total, old.Total, 1e-10, "route total equals FlybySearch total");
            Near(sol.DepDv, old.DepDv, 1e-10, "route dep equals FlybySearch dep");
            Near(sol.ArrDv, old.ArrDv, 1e-10, "route arr equals FlybySearch arr");
            Near(sol.FlybyDv, old.Flyby.PoweredDv, 1e-10, "route flyby equals FlybySearch flyby");
        }
        else
        {
            Check(false, "FlybySearch evaluates same dates");
        }

        // Time-limit invariant: every returned route respects MaxFlightS, and Evaluate rejects violations.
        double limit = sol.FlightS * 1.05d;
        RouteRequest rqLim = OneViaRequest(false, limit / 86400d);
        Check(MultiFlybyPlanner.TryBuildSpec(world, rqLim, new[] { 1, 2, 3 }, now, shipR, out RouteSpec specLim, out why), "build limited spec");
        Check(RouteSearch.DefaultWindows(specLim, now, out RouteWindows winLim), "limited windows");
        List<RouteSolution> limRoutes = RouteSearch.Search(specLim, winLim, 6);
        Check(limRoutes.Count > 0, "limited routes found");
        foreach (RouteSolution ls in limRoutes)
        {
            Check(ls.FlightS <= specLim.MaxFlightS + 1e-3d, "limited route within limit: " + F(ls.FlightS / 86400d) + " <= " + F(limit / 86400d));
            Check(ls.Total >= sol.Total - 1e-3d, "limited best not better than unlimited best: " + F(ls.Total) + " vs " + F(sol.Total));
        }

        // Impossible limit: Evaluate must reject a longer schedule; search returns nothing (or only valid ≤ limit).
        RouteRequest rqTiny = OneViaRequest(false, 1d);
        MultiFlybyPlanner.TryBuildSpec(world, rqTiny, new[] { 1, 2, 3 }, now, shipR, out RouteSpec specTiny, out _);
        if (RouteSearch.DefaultWindows(specTiny, now, out RouteWindows winTiny))
        {
            List<RouteSolution> tiny = RouteSearch.Search(specTiny, winTiny, 3);
            Check(tiny.Count == 0, "1-day limit yields no route");
            foreach (RouteSolution ts in tiny) { Check(ts.FlightS <= 86400d + 1e-3d, "tiny route within limit"); }
        }

        // Patched-conic draft for the one-via route: 5 impulses (departure, 2 TCM, flyby, capture).
        world.TryShipState(out Vector3d sp, out Vector3d sv);
        world.TryBodyState(1, now, out Vector3d bp, out Vector3d bv);
        // ShipDeparture uses the ship's orbit around body 1 at now; our circular world keeps a fixed ship state.
        RouteRequest rqDraft = OneViaRequest();
        PlanDraft d = MultiFlybyPlanner.MakeDraft(world, rqDraft, spec, sol, null);
        Check(d.Valid, "one-via patched draft valid: " + d.Note);
        if (d.Valid)
        {
            Check(d.Impulses.Count == 5, "one-via draft impulse count=" + d.Impulses.Count);
            Check(Math.Abs(d.PatchedDv - d.TotalDv) < 1e-6d, "patched == total dv without burns");
            Check(d.PatchedDv > 0d && double.IsFinite(d.PatchedDv), "patched dv finite");
            double prevT = -1d;
            foreach (PlannedImpulse imp in d.Impulses)
            {
                Check(imp.Time > prevT, "impulse times ascending");
                prevT = imp.Time;
                Check(imp.DvWorld.IsFinite && imp.WorldPos.IsFinite && imp.WorldVel.IsFinite, "impulse state finite");
            }
        }

        // Order optimisation over two intermediate bodies: valid permutations + 7 impulses in the draft.
        RouteRequest rq2 = new RouteRequest
        {
            From = 1, To = 3, Via = new[] { 2, 4 }, OptimizeOrder = true,
            Capture = CaptureKind.Circular, ArrivalAltitudeM = 300e3, LeadTimeS = 10d * 86400d, TopK = 8,
        };
        var sw = System.Diagnostics.Stopwatch.StartNew();
        List<RouteSolution> two = MultiFlybyPlanner.FindRoutes(world, rq2, now, shipR, out string why2);
        sw.Stop();
        Check(two.Count > 0, "two-via routes found: " + why2);
        Console.WriteLine("two-via: routes=" + two.Count + " ms=" + sw.ElapsedMilliseconds + (two.Count > 0 ? " best=" + F(two[0].Total) + " seq=" + string.Join("->", two[0].Bodies) + " flightD=" + F(two[0].FlightS / 86400d) : ""));
        bool sawBothOrders = false;
        if (two.Count > 0)
        {
            bool saw24 = false, saw42 = false;
            foreach (RouteSolution ts in two)
            {
                Check(ts.Valid && ts.Bodies.Length == 4 && ts.Bodies[0] == 1 && ts.Bodies[3] == 3, "two-via sequence endpoints");
                bool perm24 = ts.Bodies[1] == 2 && ts.Bodies[2] == 4;
                bool perm42 = ts.Bodies[1] == 4 && ts.Bodies[2] == 2;
                Check(perm24 || perm42, "two-via sequence permutation");
                if (perm24) { saw24 = true; }
                if (perm42) { saw42 = true; }
                Check(ts.Flybys.Length == 2, "two-via has two flybys");
                Check(Math.Abs(ts.Total - (ts.DepDv + ts.FlybyDv + ts.DeficitDv + ts.ArrDv)) < 1e-9d, "two-via total sum");
            }

            Console.WriteLine("two-via sequences: " + string.Join(", ", two.ConvertAll(x => string.Join("->", x.Bodies))));
            Check(saw24 && saw42, "both orders evaluated (" + saw24 + "," + saw42 + ")");
            sawBothOrders = saw24 && saw42;

            RouteRequest rq2Lim = new RouteRequest
            {
                From = 1, To = 3, Via = two[0].Bodies[1] == 2 ? new[] { 2, 4 } : new[] { 4, 2 }, OptimizeOrder = false,
                Capture = CaptureKind.Circular, ArrivalAltitudeM = 300e3, LeadTimeS = 10d * 86400d,
                MaxFlightDays = two[0].FlightS / 86400d * 1.05d,
            };
            List<RouteSolution> lim2 = MultiFlybyPlanner.FindRoutes(world, rq2Lim, now, shipR, out string whyLim2);
            Check(lim2.Count > 0, "two-via limited routes found: " + whyLim2);
            foreach (RouteSolution ls in lim2)
            {
                Check(ls.FlightS <= rq2Lim.MaxFlightDays * 86400d + 1e-3d, "two-via route within limit");
            }
            RouteSolution twoBest = two[0];
            PlanDraft d2 = MultiFlybyPlanner.MakeDraft(world, rq2, twoBest.Spec, twoBest, null);
            Check(d2.Valid, "two-via patched draft valid: " + d2.Note);
            if (d2.Valid)
            {
                Check(d2.Impulses.Count == 7, "two-via draft impulse count=" + d2.Impulses.Count);
                Near(d2.PatchedDv, d2.TotalDv, 1e-6, "two-via patched == total dv");
                Near(twoBest.Total, d2.PatchedDv, 1e-6, "FindRoutes total matches patched draft");
                Check(d2.FlybyPeriapsisRadii != null && d2.FlybyPeriapsisRadii.Length == 2, "two-via periapsis list");

                // Patched-only draft path for the map (NavRouteBuilder, prop == null) must not
                // propagate local-hyperbola periapsis states as a Sun-only two-body orbit:
                // that produced a wild arc and a jump at every correction on the map.
                var mapSettings = new Galilego.Tablet.PlannerSettings { Mode = Galilego.Tablet.PlannerMode.Flyby, To = 3 };
                mapSettings.Vias.Add(2);
                Galilego.Tablet.NavRouteModel routeOnMap = Galilego.Tablet.NavRouteBuilder.Build(world, null, d, mapSettings, 1, 1000d, 0d, 0d);
                Check(routeOnMap.Valid && routeOnMap.Path.Count >= 2, "patched-only map route built: " + routeOnMap.Note + " " + routeOnMap.Warning);
                if (routeOnMap.Path.Count >= 2)
                {
                    double worstSpeed = 0d;
                    for (int k = 1; k < routeOnMap.Path.Count; k++)
                    {
                        double dt = routeOnMap.Path[k].Time - routeOnMap.Path[k - 1].Time;
                        if (!(dt > 1e-6d)) { continue; }
                        double speed = (routeOnMap.Path[k].RelPos - routeOnMap.Path[k - 1].RelPos).Magnitude / dt;
                        if (speed > worstSpeed) { worstSpeed = speed; }
                    }

                    // Circular test world at 1–2.5 AU: physical arcs are a few tens of km/s.
                    Check(worstSpeed < 150e3d, "patched-only map path has no hyperbola-state jump, worst speed=" + F(worstSpeed / 1000d) + " km/s");
                }
            }

            // Фоновая проверка реального отлёта должна работать по снимку орбиты корабля
            // (без обращения к TryShipState/ShipBody из воркера).
            RouteRequest rqSnap = new RouteRequest
            {
                From = 1, To = 3, Via = new[] { 2, 4 }, OptimizeOrder = true,
                Capture = CaptureKind.Circular, ArrivalAltitudeM = 300e3, LeadTimeS = 10d * 86400d, TopK = 8,
                HasShipSnapshot = true,
            };
            world.TryBodyState(1, now, out Vector3d bpSnap, out Vector3d bvSnap);
            world.TryShipState(out Vector3d spSnap, out Vector3d svSnap);
            rqSnap.ShipRelPosAtNow = spSnap - bpSnap;
            rqSnap.ShipRelVelAtNow = svSnap - bvSnap;
            List<RouteSolution> snapRoutes = MultiFlybyPlanner.FindRoutes(world, rqSnap, now, shipR, out string whySnap);
            Check(snapRoutes.Count > 0, "snapshot route search finds routes: " + whySnap);
            if (snapRoutes.Count > 0)
            {
                Check(Math.Abs(snapRoutes[0].Total - two[0].Total) < 1e-6d, "snapshot search equals direct-state search");
            }
        }
        Check(sawBothOrders, "at least one valid order evaluated");

        // --- SOI validity gate: same-body legs with v∞ in metres per second must be rejected.
        {
            Vector3d r0 = new Vector3d(AU, 0d, 0d);
            double vc = Math.Sqrt(MuSun / AU);
            Vector3d vb = new Vector3d(0d, vc, 0d);
            double soi = 9.0e8;
            double dt = 84d * 86400d;
            // Tiny v∞ (10 m/s): the heliocentric arc is an epicycle that stays deep inside the SOI.
            Vector3d small = vb + new Vector3d(10d, 0d, 0d);
            Check(!RouteSearch.LegClearsSoi(MuSun, r0, small, dt, r0, vb, soi, r0, vb, soi, 10d, 10d),
                "SOI gate rejects same-body leg with 10 m/s v_inf");
            // 1000 m/s: the arc actually leaves the 9e8 m SOI (and is checked geometrically).
            Vector3d fast = vb + new Vector3d(1000d, 0d, 0d);
            Check(RouteSearch.LegClearsSoi(MuSun, r0, fast, dt, r0, vb, soi, r0, vb, soi, 1000d, 1000d),
                "SOI gate passes same-body leg that leaves the SOI");
            Check(spec.StopSoiRadius != null && spec.StopSoiRadius.Length == 3
                && spec.StopSoiRadius[0] == world.SoiRadius(1) && spec.StopSoiRadius[2] == world.SoiRadius(3)
                && spec.StopSoiRadius[1] == world.SoiRadius(2),
                "spec carries per-stop SOI radii (start, via, target)");
        }

        // --- Residual gate inside LambertLagrange: re-propagation must enforce residualTol.
        {
            Vector3d r1 = new Vector3d(AU, 0d, 0d);
            double eps = 1e-4d;
            double r2n = 1.524d * AU;
            Vector3d r2h = new Vector3d(-r2n * Math.Cos(eps), r2n * Math.Sin(eps), 0d);
            double aH = 0.5d * (AU + r2n);
            double dtH = Math.PI * Math.Sqrt(aH * aH * aH / MuSun);
            bool okStrict = LambertLagrange.TrySolve(MuSun, r1, r2h, dtH, new Vector3d(0d, 0d, 1d), out _, out _, 1e-20d);
            Check(!okStrict, "Lambert residual gate rejects an impossible residualTol");
            bool okDef = LambertLagrange.TrySolve(MuSun, r1, r2h, dtH, new Vector3d(0d, 0d, 1d), out Vector3d vv1, out _);
            Vector3d rCheck = Vector3d.Zero;
            bool prop = okDef && UniversalKepler.TryPropagate(MuSun, r1, vv1, dtH, out rCheck, out _);
            double res = prop ? (rCheck - r2h).Magnitude / r2h.Magnitude : double.PositiveInfinity;
            Check(prop && res <= 1e-9d, "Lambert residual gate accepts accurate arc: residual=" + F(res));
        }

        // --- Non-binding time limit must not change pruning or the optimum.
        {
            RouteRequest rqHuge = OneViaRequest(false, 100000d);
            Check(MultiFlybyPlanner.TryBuildSpec(world, rqHuge, new[] { 1, 2, 3 }, now, shipR, out RouteSpec specHuge, out why), "build huge-limit spec");
            Check(RouteSearch.DefaultWindows(specHuge, now, out RouteWindows winHuge), "huge-limit windows");
            List<RouteSolution> huge = RouteSearch.Search(specHuge, winHuge, 6);
            Check(huge.Count > 0, "huge-limit routes found");
            if (huge.Count > 0)
            {
                Near(huge[0].Total, sol.Total, 1e-9, "non-binding limit keeps the same best route");
            }
        }

        // --- Absolute world horizon (baked-ephemeris end): search never returns arrivals past MaxTimeS.
        {
            double horizon = sol.Times[sol.Times.Length - 1] + (0.25d * sol.FlightS);
            RouteRequest rqHor = OneViaRequest(false, 100000d);
            rqHor.MaxArrivalTimeS = horizon;
            Check(MultiFlybyPlanner.TryBuildSpec(world, rqHor, new[] { 1, 2, 3 }, now, shipR, out RouteSpec specHor, out why), "build horizon spec");
            Check(specHor.MaxTimeS == horizon, "horizon copied into RouteSpec.MaxTimeS");
            Check(RouteSearch.DefaultWindows(specHor, now, out RouteWindows winHor), "horizon windows");
            List<RouteSolution> horRoutes = RouteSearch.Search(specHor, winHor, 6);
            Check(horRoutes.Count > 0, "horizon routes found");
            foreach (RouteSolution hs in horRoutes)
            {
                Check(hs.Times[hs.Times.Length - 1] <= horizon + 1e-3d, "route arrival within MaxTimeS: "
                    + F(hs.Times[hs.Times.Length - 1]) + " <= " + F(horizon));
            }

            double[] over = (double[])sol.Times.Clone();
            for (int k = 0; k < over.Length; k++) { over[k] += sol.FlightS; }
            Check(!RouteSearch.Evaluate(specHor, over, out _), "Evaluate rejects arrival beyond MaxTimeS");
        }

        // --- Automatic tour horizon estimate (no user time limit): deterministic, independent of order.
        {
            double autoDays = MultiFlybyPlanner.SuggestAutoFlightDays(world, 1, 3, new[] { 2 }, now);
            Check(autoDays > 300d && autoDays < 1200d, "auto tour horizon sensible: " + F(autoDays) + " d");
            double permuted = MultiFlybyPlanner.SuggestAutoFlightDays(world, 1, 3, new[] { 2 }, now);
            Near(autoDays, permuted, 1e-12, "auto horizon deterministic");
            bool orderedByTotal = true;
            for (int i = 1; i < two.Count; i++)
            {
                if (two[i].Feasible && two[i - 1].Feasible && two[i].Total < two[i - 1].Total - 1e-9d)
                {
                    orderedByTotal = false;
                    break;
                }
            }

            Check(orderedByTotal, "route list sorted by pure Total for feasible routes");
        }

        // --- Feasible-first ordering contract for the returned route list.
        {
            bool okOrder = two.Count > 0;
            for (int i = 1; i < two.Count; i++)
            {
                if (two[i].Feasible && !two[i - 1].Feasible) { okOrder = false; break; }
            }

            Check(okOrder, "routes sorted feasible-first");
        }

        // --- Cancellation: a pre-cancelled token must abort the route search (background worker contract).
        {
            bool canceled = false;
            var cts = new CancellationTokenSource();
            cts.Cancel();
            try
            {
                MultiFlybyPlanner.FindRoutes(world, rq2, now, shipR, out _, cts.Token);
            }
            catch (OperationCanceledException)
            {
                canceled = true;
            }

            Check(canceled, "cancelled route search throws OperationCanceledException");
            cts.Dispose();
        }

        // --- Auto mode: no user-specified flyby bodies; engine selects candidates and sequence itself.
        {
            int[] autoCandidates = AutoRouteSearch.SelectCandidateBodies(world, 1, 3, now);
            Console.WriteLine("auto candidates: " + string.Join(",", autoCandidates));
            Check(autoCandidates.Length >= 2, "auto selects candidate bodies itself");
            bool hasTarget = false, hasWrongParent = false;
            foreach (int b in autoCandidates)
            {
                if (b == 3) { hasTarget = true; }
                if (b < 0 || b >= world.BodyCount || world.ParentOf(b) != 0) { hasWrongParent = true; }
            }

            Check(!hasTarget && !hasWrongParent, "auto candidates exclude target and stay on the common parent");

            double autoDays = MultiFlybyPlanner.SuggestAutoFlightDaysAuto(world, 1, 3, now);
            Check(autoDays > 300d && double.IsFinite(autoDays), "auto flight horizon sensible: " + F(autoDays) + " d");
            var rqAuto = new RouteRequest
            {
                From = 1, To = 3, Via = new int[0], AutoVias = true,
                Capture = CaptureKind.Circular, ArrivalAltitudeM = 300e3, LeadTimeS = 10d * 86400d,
                MaxFlightDays = autoDays, TopK = 8,
            };
            int progressCalls = 0;
            rqAuto.Progress = (done, total, startS) => { if (done > 0 && total > 0) { progressCalls++; } };
            var swAuto = System.Diagnostics.Stopwatch.StartNew();
            List<RouteSolution> autoRoutes = MultiFlybyPlanner.FindRoutes(world, rqAuto, now, shipR, out string whyAuto);
            swAuto.Stop();
            Console.WriteLine("auto: routes=" + autoRoutes.Count + " ms=" + swAuto.ElapsedMilliseconds + (autoRoutes.Count > 0
                ? " best=" + F(autoRoutes[0].Total) + " seq=" + string.Join("->", autoRoutes[0].Bodies)
                    + " vias=" + (autoRoutes[0].Bodies.Length - 2) + " flightD=" + F(autoRoutes[0].FlightS / 86400d)
                : " why=" + whyAuto));
            Check(autoRoutes.Count > 0, "auto mode finds routes without user-specified vias: " + whyAuto);
            if (autoRoutes.Count > 0)
            {
                RouteSolution bestAuto = autoRoutes[0];
                Check(bestAuto.Valid && bestAuto.Bodies.Length >= 3, "auto route has at least one intermediate flyby");
                Check(bestAuto.Bodies[0] == 1 && bestAuto.Bodies[bestAuto.Bodies.Length - 1] == 3, "auto route endpoints");
                Check(bestAuto.Flybys.Length == bestAuto.Bodies.Length - 2, "auto route flyby count");
                for (int i = 1; i < bestAuto.Bodies.Length - 1; i++)
                {
                    Check(bestAuto.Bodies[i] != 3 && world.ParentOf(bestAuto.Bodies[i]) == 0, "auto intermediate body valid");
                }

                for (int i = 1; i < autoRoutes.Count; i++)
                {
                    Check(!(autoRoutes[i].Feasible && !autoRoutes[i - 1].Feasible), "auto routes sorted feasible-first");
                    if (autoRoutes[i].Feasible && autoRoutes[i - 1].Feasible)
                    {
                        Check(autoRoutes[i].Total >= autoRoutes[i - 1].Total - 1e-9d, "auto feasible routes sorted by total dv");
                    }
                }

                Check(progressCalls > 0, "auto search reports progress");
                Check(bestAuto.FlightS <= autoDays * 86400d + 1e-3d, "auto best within horizon");
                double recomputed = bestAuto.DepDv + bestAuto.FlybyDv + bestAuto.DeficitDv + bestAuto.ArrDv;
                Near(bestAuto.Total, recomputed, 1e-12, "auto route total equals its parts");

                // The automatic route must be no worse than the best hand-enumerated feasible route from
                // the same pool of candidate bodies (compared at the same horizon).
                double bestManual = double.PositiveInfinity;
                int[][] manualSeqs = autoCandidates.Length >= 3
                    ? new[]
                    {
                        new[] { 2 }, new[] { 4 }, new[] { 2, 4 }, new[] { 4, 2 },
                        new[] { 1, 2 }, new[] { 1, 4 }, new[] { 2, 1 }, new[] { 4, 1 },
                        new[] { 2, 4, 1 }, new[] { 4, 2, 1 }, new[] { autoCandidates[0], autoCandidates[1], autoCandidates[2] },
                    }
                    : new[] { new[] { 2 }, new[] { 4 }, new[] { 2, 4 }, new[] { 4, 2 } };
                foreach (int[] seq in manualSeqs)
                {
                    var rqManual = new RouteRequest
                    {
                        From = 1, To = 3, Via = seq, OptimizeOrder = false,
                        Capture = CaptureKind.Circular, ArrivalAltitudeM = 300e3, LeadTimeS = 10d * 86400d,
                        MaxFlightDays = autoDays, TopK = 4,
                    };
                    List<RouteSolution> mr = MultiFlybyPlanner.FindRoutes(world, rqManual, now, shipR, out _);
                    foreach (RouteSolution ms in mr)
                    {
                        if (ms.Feasible && ms.Total < bestManual) { bestManual = ms.Total; }
                    }
                }

                Console.WriteLine("auto manual-reference best feasible=" + F(bestManual));
                if (double.IsFinite(bestManual))
                {
                    Check(bestAuto.Total <= bestManual * 1.001d + 1d,
                        "auto best dv is no worse than best hand-enumerated sequence: auto=" + F(bestAuto.Total) + " manual=" + F(bestManual));
                }

                // Explicit cleanup: auto draft for the chosen route builds and its impulses carry FlybyBurn bodies
                // (NavRouteBuilder derives the auto-selected via list from them).
                PlanDraft autoDraft = MultiFlybyPlanner.MakeDraft(world, rqAuto, bestAuto.Spec, bestAuto, null);
                Check(autoDraft.Valid, "auto patched draft valid: " + autoDraft.Note);
                if (autoDraft.Valid)
                {
                    int flybyBurns = 0;
                    foreach (PlannedImpulse imp in autoDraft.Impulses) { if (imp.Role == ImpulseRole.FlybyBurn) { flybyBurns++; } }
                    Check(flybyBurns == bestAuto.Flybys.Length, "auto draft has a flyby impulse per selected flyby");
                    Near(autoDraft.PatchedDv, bestAuto.Total, 1e-6, "auto draft patched dv matches route total");
                    var autoMapSettings = new Galilego.Tablet.PlannerSettings { Mode = Galilego.Tablet.PlannerMode.Auto, To = 3 };
                    Galilego.Tablet.NavRouteModel autoMap = Galilego.Tablet.NavRouteBuilder.Build(world, null, autoDraft, autoMapSettings, 1, 1000d, 0d, 0d);
                    Check(autoMap.Valid && autoMap.ViaBodies.Count == bestAuto.Flybys.Length,
                        "auto map route derives selected flybys from draft (valid=" + autoMap.Valid + ", vias=" + autoMap.ViaBodies.Count + ")");
                }
            }

            // MaxVias is respected (one intermediate stop only).
            var rqAuto1 = new RouteRequest
            {
                From = 1, To = 3, Via = new int[0], AutoVias = true, MaxVias = 1,
                Capture = CaptureKind.Circular, ArrivalAltitudeM = 300e3, LeadTimeS = 10d * 86400d,
                MaxFlightDays = autoDays, TopK = 6,
            };
            List<RouteSolution> auto1 = MultiFlybyPlanner.FindRoutes(world, rqAuto1, now, shipR, out _);
            Check(auto1.Count > 0, "auto mode MaxVias=1 finds routes");
            foreach (RouteSolution s in auto1) { Check(s.Bodies.Length == 3 && s.Flybys.Length == 1, "auto MaxVias=1 caps sequence length"); }

            // Cancellation contract is the same as for the manual route search.
            bool autoCanceled = false;
            var autoCts = new CancellationTokenSource();
            autoCts.Cancel();
            try { MultiFlybyPlanner.FindRoutes(world, rqAuto, now, shipR, out _, autoCts.Token); }
            catch (OperationCanceledException) { autoCanceled = true; }
            Check(autoCanceled, "cancelled auto search throws OperationCanceledException");
            autoCts.Dispose();

            // Regression: a metre-scale ephemeris perturbation must keep the same auto route sequence
            // and the same optimal ΔV (the old under-refined FastScan flipped optima between budgets).
            {
                var perturbedWorld = new PerturbedWorld(MakeWorld(), 1.0d);
                List<RouteSolution> perturbed = MultiFlybyPlanner.FindRoutes(perturbedWorld, rqAuto, now, shipR, out string whyPerturbed);
                Check(perturbed.Count > 0, "perturbed auto search finds routes: " + whyPerturbed);
                if (perturbed.Count > 0 && autoRoutes.Count > 0)
                {
                    RouteSolution baseBest = autoRoutes[0];
                    RouteSolution pertBest = perturbed[0];
                    Console.WriteLine("auto perturbation: base=" + F(baseBest.Total) + " perturbed=" + F(pertBest.Total)
                        + " delta=" + F(pertBest.Total - baseBest.Total) + " baseSeq=" + string.Join("->", baseBest.Bodies)
                        + " pertSeq=" + string.Join("->", pertBest.Bodies));
                    Check(RouteSearch.SameBodies(baseBest.Bodies, pertBest.Bodies),
                        "auto best sequence stable under 1 m ephemeris perturbation");
                    Check(Math.Abs(pertBest.Total - baseBest.Total) <= 0.1d,
                        "auto best dv stable under 1 m ephemeris perturbation: base=" + F(baseBest.Total) + " pert=" + F(pertBest.Total));
                }
            }
        }

        // Error handling.
        var rqEmpty = new RouteRequest { From = 1, To = 3, Via = new int[0] };
        MultiFlybyPlanner.FindRoutes(world, rqEmpty, now, shipR, out string whyEmpty);
        Check(!string.IsNullOrEmpty(whyEmpty), "empty via set explains error");
        var rqBad = new RouteRequest { From = 1, To = 3, Via = new[] { 3 } };
        MultiFlybyPlanner.FindRoutes(world, rqBad, now, shipR, out string whyBad);
        Check(!string.IsNullOrEmpty(whyBad), "target as via rejected");
        Check(!MultiFlybyPlanner.TryBuildSpec(world, rqBad, new[] { 1, 3, 3 }, now, shipR, out _, out _), "spec rejects target as via");
    }
}
