using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Text;
using System.Windows.Forms;
using Galilego.Core;
using Galilego.Stand;
using Galilego.Universe;

namespace GravityStand.Win
{
    /// <summary>Simple GDI+ top-down ecliptic map: orbit ellipses, ephemeris trail, bodies, labels, zoom/pan/pick.</summary>
    internal sealed class MapPanel : Control
    {
        public const double AuMeters = 1.495978707e11;
        private const int OrbitBaseSegments = 16;
        private const int OrbitMaxSubdiv = 22;
        private const double OrbitTolerancePx = 0.2d;
        private const double OrbitCullMarginPx = 4d;
        private const int TrailMinPoints = 128;
        private const int TrailPointsPerTurn = 96;
        private const int TrailMaxPoints = 8192;

        public event Action<int> BodyClicked;
        public event Action<int> VoyagerEventClicked;
        public event Action<int> PlannerNodeClicked;

        private readonly Font fontSmall = new Font("Segoe UI", 8f);
        private readonly Font fontTiny = new Font("Segoe UI", 7f);
        private readonly Font fontLabel = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        private readonly Font fontDate = new Font("Segoe UI", 14f, FontStyle.Bold);
        private readonly Dictionary<long, Pen> pens = new Dictionary<long, Pen>();
        private readonly Dictionary<int, SolidBrush> brushes = new Dictionary<int, SolidBrush>();

        private SolarSystemDataset data;
        private SolarSystem100Build build;
        private StarSystem system;
        private OrbitingBody[] bodyByRank;
        private int sunIndex;
        private int earthIndex = -1;

        private double[][] trailX;
        private double[][] trailY;
        private OrbitCurve[] orbitCurves;
        private readonly OrbitDraw orbitDraw = new OrbitDraw();

        private Voyager2Mission voyager;
        private bool showVoyager = true;
        private int hoveredVoyagerEvent = -1;
        private float[] voyagerScreenX;
        private float[] voyagerScreenY;

        private PlannerRouteOverlay plannerRoute;
        private bool showPlannerRoute = true;
        private int hoveredPlannerNode = -1;
        private float[] plannerScreenX;
        private float[] plannerScreenY;

        private double[] worldXAu;
        private double[] worldYAu;
        private float[] screenX;
        private float[] screenY;
        private float[] orbitRadiusPx;

        /// <summary>
        /// Kepler ellipse in ecliptic AU relative to the parent: (X,Y)(E) = O + A·cosE + B·sinE.
        /// Rendering flattens this parametrisation in screen space, so eccentric orbits stay smooth.
        /// </summary>
        private struct OrbitCurve
        {
            public bool Valid;
            public double OxAu, OyAu;
            public double AxAu, BxAu;
            public double AyAu, ByAu;
        }

        private sealed class OrbitDraw
        {
            public readonly PointF[] Points = new PointF[4096];
            public Graphics G;
            public Pen Pen;
            public int Count;
            public int Width;
            public int Height;
            public double Ppa;
            public double ParentX;
            public double ParentY;
        }

        public double SpanSeconds;
        public double CurrentSeconds;
        public int SelectedIndex;
        public int HoveredIndex = -1;

        private double viewSpanAu = 66d;
        private double viewCenterX;
        private double viewCenterY;
        private double pixelsPerAu = 10d;

        private bool down;
        private bool dragging;
        private Point pressPoint;
        private Point lastPoint;

        public double ViewSpanAu => viewSpanAu;
        public double ViewCenterXAu => viewCenterX;
        public double ViewCenterYAu => viewCenterY;
        public bool HasVoyager => voyager != null && voyager.SampleCount >= 2;

        public bool ShowVoyager
        {
            get => showVoyager;
            set
            {
                if (showVoyager == value) return;
                showVoyager = value;
                if (!showVoyager) hoveredVoyagerEvent = -1;
                Invalidate();
            }
        }

        public bool HasPlannerRoute => plannerRoute != null && plannerRoute.Valid && plannerRoute.XAu.Count >= 2;

        public bool ShowPlannerRoute
        {
            get => showPlannerRoute;
            set
            {
                if (showPlannerRoute == value) return;
                showPlannerRoute = value;
                if (!showPlannerRoute) hoveredPlannerNode = -1;
                Invalidate();
            }
        }

        public MapPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Color.FromArgb(4, 9, 11);
            TabStop = false;
        }

        public void SetSystem(SolarSystemDataset dataset, SolarSystem100Build buildResult, StarSystem sys, double spanSeconds)
        {
            data = dataset;
            build = buildResult;
            system = sys;
            SpanSeconds = Math.Max(1d, spanSeconds);
            CurrentSeconds = 0d;
            SelectedIndex = 0;
            HoveredIndex = -1;

            int n = data.Count;
            bodyByRank = new OrbitingBody[n];
            var byName = new Dictionary<string, OrbitingBody>(StringComparer.Ordinal);
            foreach (OrbitingBody b in sys.AllBodies) byName[b.Name] = b;
            sunIndex = data.FindIndex("Sun");
            earthIndex = data.FindIndex("Earth");
            for (int i = 0; i < n; i++)
            {
                byName.TryGetValue(data.bodies[i].name, out OrbitingBody ob);
                bodyByRank[i] = ob;
            }

            orbitCurves = new OrbitCurve[n];
            trailX = new double[n][];
            trailY = new double[n][];

            for (int i = 0; i < n; i++)
            {
                BodyBlueprint bp = buildResult.Blueprint.Bodies[i];
                if (data.bodies[i].parentIndex < 0 || bp.SemiMajorAxis <= 0d) continue;
                double e = bp.Eccentricity;
                if (!(e >= 0d) || e >= 1d) continue;
                double aAu = bp.SemiMajorAxis / AuMeters;
                double bAu = aAu * Math.Sqrt(Math.Max(0d, 1d - e * e));
                double inc = KeplerMath.DegreesToRadians(bp.InclinationDegrees);
                double node = KeplerMath.DegreesToRadians(bp.LongitudeOfAscendingNodeDegrees);
                double argp = KeplerMath.DegreesToRadians(bp.ArgumentOfPeriapsisDegrees);
                double cosO = Math.Cos(node), sinO = Math.Sin(node);
                double cosI = Math.Cos(inc), sinI = Math.Sin(inc);
                double cosW = Math.Cos(argp), sinW = Math.Sin(argp);
                // Same R3(-Ω)·R1(-i)·R3(-ω) rotation as KeplerMath.RotateOrbitalToWorld.
                double r00 = cosO * cosW - sinO * sinW * cosI;
                double r01 = -cosO * sinW - sinO * cosW * cosI;
                double r10 = sinO * cosW + cosO * sinW * cosI;
                double r11 = -sinO * sinW + cosO * cosW * cosI;
                double shift = -aAu * e; // perifocal x = a·(cos E − e)
                orbitCurves[i] = new OrbitCurve
                {
                    Valid = true,
                    OxAu = r00 * shift,
                    OyAu = r10 * shift,
                    AxAu = r00 * aAu,
                    BxAu = r01 * bAu,
                    AyAu = r10 * aAu,
                    ByAu = r11 * bAu
                };
            }

            for (int i = 0; i < n; i++)
            {
                if (data.bodies[i].parentIndex != sunIndex) continue;
                // One fixed sample count over the whole span undersamples fast planets:
                // at 128 points over 13.4 years Mercury gets only ~2 points per orbit
                // and its trail turns into a star of chords. Scale with orbital turns.
                double period = buildResult.OrbitalPeriodSeconds[i];
                double turns = period > 0d ? SpanSeconds / period : 1d;
                double wanted = Math.Ceiling(turns * TrailPointsPerTurn) + 1d;
                int points = wanted >= TrailMaxPoints ? TrailMaxPoints
                    : Math.Max(TrailMinPoints, (int)wanted);
                var tx = new double[points];
                var ty = new double[points];
                bool ok = bodyByRank[i] != null;
                for (int k = 0; k < points && ok; k++)
                {
                    double t = SpanSeconds * k / (points - 1);
                    try
                    {
                        bodyByRank[i].EvaluateWorldState(t, out Vector3d p, out _);
                        EvaluateSun(t, out Vector3d sp);
                        tx[k] = (p.X - sp.X) / AuMeters;
                        ty[k] = (p.Y - sp.Y) / AuMeters;
                    }
                    catch
                    {
                        ok = false;
                    }
                }

                if (ok)
                {
                    trailX[i] = tx;
                    trailY[i] = ty;
                }
            }

            worldXAu = new double[n];
            worldYAu = new double[n];
            screenX = new float[n];
            screenY = new float[n];
            orbitRadiusPx = new float[n];

            viewCenterX = 0d;
            viewCenterY = 0d;
            viewSpanAu = 66d;
            hoveredVoyagerEvent = -1;
            RefreshPositions();
            Invalidate();
        }

        public void SetVoyagerMission(Voyager2Mission mission)
        {
            voyager = mission;
            hoveredVoyagerEvent = -1;
            if (system != null && data != null) RefreshPositions();
            Invalidate();
        }

        public void SetPlannerRoute(PlannerRouteOverlay route)
        {
            plannerRoute = route;
            hoveredPlannerNode = -1;
            RefreshPlannerScreen();
            Invalidate();
        }

        public void ClearPlannerRoute()
        {
            SetPlannerRoute(null);
        }

        /// <summary>Frame the Sun and the whole planned trajectory / maneuver nodes.</summary>
        public void FitPlannerRoute()
        {
            if (!HasPlannerRoute) return;
            double maxR = 0d;
            for (int i = 0; i < plannerRoute.XAu.Count; i++)
            {
                double x = plannerRoute.XAu[i], y = plannerRoute.YAu[i];
                double r = Math.Sqrt(x * x + y * y);
                if (r > maxR) maxR = r;
            }

            if (plannerRoute.Nodes != null)
            {
                for (int i = 0; i < plannerRoute.Nodes.Count; i++)
                {
                    PlannerRouteNode n = plannerRoute.Nodes[i];
                    double r = Math.Sqrt(n.XAu * n.XAu + n.YAu * n.YAu);
                    if (r > maxR) maxR = r;
                }
            }

            if (maxR < 1d) maxR = 1d;
            SetView(0d, 0d, FitSpanForRadius(maxR));
        }

        private double FitSpanForRadius(double maxRAu)
        {
            double w = Math.Max(1d, ClientSize.Width);
            double h = Math.Max(1d, ClientSize.Height);
            double aspect = Math.Max(1d, w / h);
            return Math.Max(6d, maxRAu * 2.3d * aspect);
        }

        public void FitVoyagerMission()
        {
            if (!HasVoyager) return;
            double maxR = 0d;
            int n = voyager.SampleCount;
            for (int i = 0; i < n; i++)
            {
                double x = voyager.SampleXAu(i);
                double y = voyager.SampleYAu(i);
                double r = Math.Sqrt(x * x + y * y);
                if (r > maxR) maxR = r;
            }

            if (maxR < 1d) maxR = 1d;
            SetView(0d, 0d, Math.Max(66d, FitSpanForRadius(maxR)));
        }

        /// <summary>Center the map on the spacecraft's current position at a readable local zoom.</summary>
        public void CenterOnVoyager()
        {
            if (!TryEvaluateVoyagerAu(CurrentSeconds, out double xAu, out double yAu)) return;
            double span = viewSpanAu > 12d ? 12d : Math.Max(1d, viewSpanAu);
            SetView(xAu, yAu, span);
        }

        /// <summary>Frame the Sun and the spacecraft at a date if the current view would clip it (used on event jumps).</summary>
        public void EnsureVoyagerVisible(double seconds)
        {
            if (!HasVoyager) return;
            if (!TryEvaluateVoyagerAu(seconds, out double xAu, out double yAu)) return;
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            if (w < 40 || h < 40) return;
            double px = w * 0.5 + (xAu - viewCenterX) * pixelsPerAu;
            double py = h * 0.5 - (yAu - viewCenterY) * pixelsPerAu;
            const double margin = 48d;
            if (px >= margin && px <= w - margin && py >= margin && py <= h - margin) return;
            double r = Math.Sqrt(xAu * xAu + yAu * yAu);
            if (r < 0.5d) return;
            SetView(0d, 0d, FitSpanForRadius(r));
        }

        public void ClearSystem()
        {
            system = null;
            data = null;
            build = null;
            bodyByRank = null;
            voyager = null;
            hoveredVoyagerEvent = -1;
            voyagerScreenX = null;
            voyagerScreenY = null;
            plannerRoute = null;
            hoveredPlannerNode = -1;
            plannerScreenX = null;
            plannerScreenY = null;
            Invalidate();
        }

        public void SetTime(double seconds)
        {
            CurrentSeconds = Math.Max(0d, Math.Min(SpanSeconds, seconds));
            RefreshPositions();
            Invalidate();
        }

        public void SetSelected(int datasetIndex)
        {
            SelectedIndex = datasetIndex;
            Invalidate();
        }

        public void SetView(double centerXAu, double centerYAu, double spanAu)
        {
            viewCenterX = centerXAu;
            viewCenterY = centerYAu;
            viewSpanAu = Math.Max(0.0005d, Math.Min(2000d, spanAu));
            RefreshPositions();
            Invalidate();
        }

        public void ZoomBy(double factor)
        {
            SetView(viewCenterX, viewCenterY, viewSpanAu / factor);
        }

        public void FitPlanets()
        {
            SetView(0d, 0d, 66d);
        }

        public void FitAll()
        {
            if (data == null || bodyByRank == null) return;
            double maxR = 1d;
            for (int i = 0; i < data.Count; i++)
            {
                if (bodyByRank[i] == null || data.bodies[i].parentIndex != sunIndex) continue;
                try
                {
                    bodyByRank[i].EvaluateWorldState(CurrentSeconds, out Vector3d p, out _);
                    double r = Math.Sqrt(p.X * p.X + p.Y * p.Y) / AuMeters;
                    if (r > maxR) maxR = r;
                }
                catch { }
            }

            if (maxR < 35d) maxR = 35d;
            SetView(0d, 0d, maxR * 2.15d);
        }

        public void CenterOnBody(int datasetIndex, bool zoomToFit)
        {
            if (data == null || bodyByRank == null || datasetIndex < 0 || datasetIndex >= data.Count) return;
            SolarBodyRecord rec = data.bodies[datasetIndex];
            int focus = rec.kind == "moon" && rec.parentIndex >= 0 ? rec.parentIndex : datasetIndex;
            double px = worldXAu != null ? worldXAu[focus] : 0d;
            double py = worldYAu != null ? worldYAu[focus] : 0d;
            double span = viewSpanAu;
            if (zoomToFit)
            {
                if (rec.kind == "moon")
                {
                    double aAu = build.Blueprint.Bodies[datasetIndex].SemiMajorAxis / AuMeters;
                    span = Math.Max(0.002d, Math.Min(span, aAu * 6d));
                }
                else if (focus == sunIndex)
                {
                    span = 66d;
                }
                else if (rec.kind == "planet")
                {
                    double r = Math.Sqrt(px * px + py * py);
                    if (r < 0.05d) span = 6d;
                    else if (rec.name == "Jupiter" || rec.name == "Saturn" || rec.name == "Uranus" || rec.name == "Neptune")
                        span = Math.Max(0.25d, Math.Min(span, 12d));
                    else
                        span = Math.Max(1d, Math.Min(span, 8d));
                }
            }

            SetView(px, py, span);
        }

        private void EvaluateSun(double t, out Vector3d sp)
        {
            if (sunIndex >= 0 && bodyByRank[sunIndex] != null) bodyByRank[sunIndex].EvaluateWorldState(t, out sp, out _);
            else sp = Vector3d.Zero;
        }

        private void RefreshPositions()
        {
            if (data == null || bodyByRank == null) return;
            int w = ClientSize.Width;
            pixelsPerAu = Math.Max(1e-9, w / viewSpanAu);
            int n = data.Count;
            for (int i = 0; i < n; i++)
            {
                OrbitingBody b = bodyByRank[i];
                if (b == null)
                {
                    worldXAu[i] = 0d;
                    worldYAu[i] = 0d;
                }
                else
                {
                    try
                    {
                        b.EvaluateWorldState(CurrentSeconds, out Vector3d p, out _);
                        worldXAu[i] = p.X / AuMeters;
                        worldYAu[i] = p.Y / AuMeters;
                    }
                    catch
                    {
                        worldXAu[i] = 0d;
                        worldYAu[i] = 0d;
                    }
                }

                PointF s = WorldToScreen(worldXAu[i], worldYAu[i]);
                screenX[i] = s.X;
                screenY[i] = s.Y;
                orbitRadiusPx[i] = data.bodies[i].parentIndex >= 0 && build != null
                    ? (float)(build.Blueprint.Bodies[i].SemiMajorAxis / AuMeters * pixelsPerAu)
                    : 0f;
            }

            RefreshVoyagerScreen();
            RefreshPlannerScreen();
        }

        private void RefreshPlannerScreen()
        {
            if (!HasPlannerRoute)
            {
                plannerScreenX = null;
                plannerScreenY = null;
                return;
            }

            int n = plannerRoute.XAu.Count;
            if (plannerScreenX == null || plannerScreenX.Length != n)
            {
                plannerScreenX = new float[n];
                plannerScreenY = new float[n];
            }

            for (int i = 0; i < n; i++)
            {
                PointF s = WorldToScreen(plannerRoute.XAu[i], plannerRoute.YAu[i]);
                plannerScreenX[i] = s.X;
                plannerScreenY[i] = s.Y;
            }
        }

        private void RefreshVoyagerScreen()
        {
            if (!HasVoyager)
            {
                voyagerScreenX = null;
                voyagerScreenY = null;
                return;
            }

            int n = voyager.SampleCount;
            if (voyagerScreenX == null || voyagerScreenX.Length != n)
            {
                voyagerScreenX = new float[n];
                voyagerScreenY = new float[n];
            }

            for (int i = 0; i < n; i++)
            {
                PointF s = WorldToScreen(voyager.SampleXAu(i), voyager.SampleYAu(i));
                voyagerScreenX[i] = s.X;
                voyagerScreenY[i] = s.Y;
            }
        }

        private PointF WorldToScreen(double xAu, double yAu)
        {
            return new PointF(
                (float)(ClientSize.Width * 0.5 + (xAu - viewCenterX) * pixelsPerAu),
                (float)(ClientSize.Height * 0.5 - (yAu - viewCenterY) * pixelsPerAu));
        }

        // ------------------------------------------------------- smooth orbit curves

        private static PointF OrbitPoint(in OrbitCurve c, double ppa, double parentX, double parentY, double e)
        {
            double ce = Math.Cos(e);
            double se = Math.Sin(e);
            double x = c.OxAu + c.AxAu * ce + c.BxAu * se;
            double y = c.OyAu + c.AyAu * ce + c.ByAu * se;
            return new PointF((float)(parentX + x * ppa), (float)(parentY - y * ppa));
        }

        /// <summary>Range of a·cos(e)+b·sin(e) on [e0,e1], including interior extrema.</summary>
        private static void SinusoidRange(double a, double b, double e0, double e1, out double lo, out double hi)
        {
            double f0 = a * Math.Cos(e0) + b * Math.Sin(e0);
            double f1 = a * Math.Cos(e1) + b * Math.Sin(e1);
            if (f0 <= f1) { lo = f0; hi = f1; }
            else { lo = f1; hi = f0; }
            double amp = Math.Sqrt(a * a + b * b);
            if (!(amp > 0d)) return;
            double phase = Math.Atan2(b, a);
            double k0 = Math.Ceiling((e0 - phase) / Math.PI);
            double k1 = Math.Floor((e1 - phase) / Math.PI + 1e-12d);
            for (double k = k0; k <= k1; k += 1d)
            {
                double e = phase + k * Math.PI;
                if (e < e0) e = e0;
                else if (e > e1) e = e1;
                double v = a * Math.Cos(e) + b * Math.Sin(e);
                if (v < lo) lo = v;
                if (v > hi) hi = v;
            }
        }

        /// <summary>0 = arc bounding box is off-screen, 1 = partially visible, 2 = fully inside view+margin.</summary>
        private static int OrbitArcVisibility(OrbitDraw oc, in OrbitCurve c, double e0, double e1)
        {
            double xLo, xHi, yLo, yHi;
            SinusoidRange(c.AxAu, c.BxAu, e0, e1, out xLo, out xHi);
            xLo = oc.ParentX + (xLo + c.OxAu) * oc.Ppa;
            xHi = oc.ParentX + (xHi + c.OxAu) * oc.Ppa;
            SinusoidRange(c.AyAu, c.ByAu, e0, e1, out yLo, out yHi);
            // Screen Y is flipped: screenY = parentY − (ellipseY + OyAu) · ppa.
            double syLo = oc.ParentY - (yHi + c.OyAu) * oc.Ppa;
            double syHi = oc.ParentY - (yLo + c.OyAu) * oc.Ppa;
            const double margin = OrbitCullMarginPx;
            if (xHi < -margin || xLo > oc.Width + margin || syHi < -margin || syLo > oc.Height + margin) return 0;
            if (xLo >= -margin && xHi <= oc.Width + margin && syLo >= -margin && syHi <= oc.Height + margin) return 2;
            return 1;
        }

        private static double OrbitChordSagitta(PointF pm, PointF p0, PointF p1)
        {
            double dx = (double)p1.X - p0.X;
            double dy = (double)p1.Y - p0.Y;
            double px = (double)pm.X - p0.X;
            double py = (double)pm.Y - p0.Y;
            double len2 = dx * dx + dy * dy;
            double ex, ey;
            if (len2 < 1e-12d)
            {
                ex = px;
                ey = py;
            }
            else
            {
                double t = (px * dx + py * dy) / len2;
                if (t < 0d) t = 0d;
                else if (t > 1d) t = 1d;
                ex = px - t * dx;
                ey = py - t * dy;
            }

            return Math.Sqrt(ex * ex + ey * ey);
        }

        private static void FlushOrbitRun(OrbitDraw oc)
        {
            if (oc.Count >= 2)
            {
                PointF[] run = oc.Count == oc.Points.Length ? oc.Points : new PointF[oc.Count];
                if (!ReferenceEquals(run, oc.Points))
                {
                    Array.Copy(oc.Points, run, oc.Count);
                }

                oc.G.DrawLines(oc.Pen, run);
            }

            oc.Count = 0;
        }

        private static void EmitOrbitSegment(OrbitDraw oc, PointF p0, PointF p1)
        {
            if (oc.Count == 0)
            {
                oc.Points[oc.Count++] = p0;
            }
            else
            {
                PointF last = oc.Points[oc.Count - 1];
                if (last.X != p0.X || last.Y != p0.Y)
                {
                    FlushOrbitRun(oc);
                    oc.Points[oc.Count++] = p0;
                }
            }

            if (oc.Count >= oc.Points.Length)
            {
                PointF last = oc.Points[oc.Count - 1];
                FlushOrbitRun(oc);
                oc.Points[oc.Count++] = last;
            }

            oc.Points[oc.Count++] = p1;
        }

        private void SubdivideOrbitArc(OrbitDraw oc, in OrbitCurve c, double e0, PointF p0, double e1, PointF p1, int depth, int vis)
        {
            if (vis == 0) return;
            double em = 0.5d * (e0 + e1);
            PointF pm = OrbitPoint(in c, oc.Ppa, oc.ParentX, oc.ParentY, em);
            if (depth >= OrbitMaxSubdiv || OrbitChordSagitta(pm, p0, p1) <= OrbitTolerancePx)
            {
                EmitOrbitSegment(oc, p0, p1);
                return;
            }

            int visL = vis;
            int visR = vis;
            if (vis == 1)
            {
                visL = OrbitArcVisibility(oc, in c, e0, em);
                visR = OrbitArcVisibility(oc, in c, em, e1);
            }

            SubdivideOrbitArc(oc, in c, e0, p0, em, pm, depth + 1, visL);
            SubdivideOrbitArc(oc, in c, em, pm, e1, p1, depth + 1, visR);
        }

        // ------------------------------------------------------------- painting

        private Color BodyColor(SolarBodyRecord r)
        {
            switch (r.kind)
            {
                case "star": return Color.FromArgb(255, 214, 112);
                case "planet":
                    switch (r.name)
                    {
                        case "Mercury": return Color.FromArgb(196, 190, 178);
                        case "Venus": return Color.FromArgb(244, 211, 143);
                        case "Earth": return Color.FromArgb(112, 184, 255);
                        case "Mars": return Color.FromArgb(255, 143, 104);
                        case "Jupiter": return Color.FromArgb(236, 196, 142);
                        case "Saturn": return Color.FromArgb(232, 216, 152);
                        case "Uranus": return Color.FromArgb(157, 226, 234);
                        case "Neptune": return Color.FromArgb(108, 142, 255);
                        case "Pluto": return Color.FromArgb(220, 198, 188);
                        default: return Color.FromArgb(127, 212, 255);
                    }
                case "moon": return Color.FromArgb(166, 186, 190);
                case "dwarf": return Color.FromArgb(197, 156, 255);
                case "asteroid": return Color.FromArgb(216, 180, 138);
                default: return Color.FromArgb(255, 143, 177);
            }
        }

        private Pen GetPen(Color c, float width)
        {
            long key = ((long)c.ToArgb() << 16) ^ (long)(width * 100f);
            if (!pens.TryGetValue(key, out Pen p))
            {
                p = new Pen(c, width);
                pens[key] = p;
            }

            return p;
        }

        private SolidBrush GetBrush(Color c)
        {
            int key = c.ToArgb();
            if (!brushes.TryGetValue(key, out SolidBrush b))
            {
                b = new SolidBrush(c);
                brushes[key] = b;
            }

            return b;
        }

        private static double NiceStep(double target)
        {
            if (!(target > 0d)) return 1d;
            double exp = Math.Floor(Math.Log10(target));
            double b = Math.Pow(10d, exp);
            double f = target / b;
            double m = f < 1.5 ? 1 : f < 3.5 ? 2 : f < 7.5 ? 5 : 10;
            return m * b;
        }

        private static string FormatAu(double v)
        {
            if (v >= 10d) return v.ToString("F0") + " а.е.";
            if (v >= 1d) return v.ToString("F1") + " а.е.";
            if (v >= 0.001d) return v.ToString("F3") + " а.е.";
            return (v * 149597870.7).ToString("F0") + " км";
        }

        private static float BodyRadius(SolarBodyRecord r, bool selected)
        {
            float radius;
            switch (r.kind)
            {
                case "star": radius = 6f; break;
                case "planet": radius = 4.4f; break;
                case "moon": radius = 2.1f; break;
                case "dwarf": radius = 2.8f; break;
                case "asteroid": radius = 2.2f; break;
                default: radius = 2.1f; break;
            }

            return selected ? radius + 1.2f : radius;
        }

        // ------------------------------------------------------------- Voyager 2 overlay

        private static PointF[] Diamond(PointF center, float radius)
        {
            return new[]
            {
                new PointF(center.X, center.Y - radius),
                new PointF(center.X + radius, center.Y),
                new PointF(center.X, center.Y + radius),
                new PointF(center.X - radius, center.Y)
            };
        }

        private struct TagLabel
        {
            public string Text;
            public float X;
            public float Y;
            public Color Color;
            public int Priority;
        }

        private bool TryDrawTag(Graphics g, string text, float x, float y, Color fore, int w, int h, List<RectangleF> placed)
        {
            if (string.IsNullOrEmpty(text)) return false;
            SizeF sz = g.MeasureString(text, fontSmall);
            x = Math.Min(Math.Max(2f, x), Math.Max(2f, w - sz.Width - 10f));
            y = Math.Min(Math.Max(2f, y), Math.Max(2f, h - sz.Height - 6f));
            float bw = sz.Width + 6f;
            float bh = sz.Height + 2f;
            var rect = new RectangleF(x, y, bw, bh);
            if (placed != null)
            {
                var test = RectangleF.Inflate(rect, 2f, 2f);
                for (int i = 0; i < placed.Count; i++)
                {
                    if (test.IntersectsWith(placed[i])) return false;
                }

                placed.Add(rect);
            }

            g.FillRectangle(GetBrush(Color.FromArgb(196, 4, 9, 11)), rect.X, rect.Y, bw, bh);
            g.DrawRectangle(GetPen(Color.FromArgb(120, 255, 160, 80), 1f), rect.X, rect.Y, bw, bh);
            g.DrawString(text, fontSmall, GetBrush(fore), rect.X + 3f, rect.Y + 1f);
            return true;
        }

        private void DrawVoyagerPath(Graphics g)
        {
            if (!showVoyager || !HasVoyager || voyagerScreenX == null || voyagerScreenY == null) return;
            int n = voyager.SampleCount;
            if (n < 2) return;
            double tcur = CurrentSeconds;
            double tStart = voyager.StartSeconds;
            double tEnd = voyager.EndSeconds;
            Pen futurePen = GetPen(Color.FromArgb(96, 255, 156, 84), 1.6f);
            Pen pastPen = GetPen(Color.FromArgb(245, 255, 158, 86), 2.6f);

            if (tcur < tStart)
            {
                var future = new PointF[n];
                for (int i = 0; i < n; i++) future[i] = new PointF(voyagerScreenX[i], voyagerScreenY[i]);
                g.DrawLines(futurePen, future);
                return;
            }

            if (tcur >= tEnd)
            {
                var past = new PointF[n];
                for (int i = 0; i < n; i++) past[i] = new PointF(voyagerScreenX[i], voyagerScreenY[i]);
                g.DrawLines(pastPen, past);
                return;
            }

            int split = voyager.FindSampleIndex(tcur);
            if (split < 0) return;
            PointF cur = default;
            bool hasCur = TryEvaluateVoyagerAu(tcur, out double cx, out double cy);
            if (hasCur) cur = WorldToScreen(cx, cy);

            // Future (dim) from the spacecraft's current point to the end of the fetched path.
            int futureCount = (n - 1 - split) + (hasCur ? 1 : 0);
            if (futureCount >= 2)
            {
                var future = new PointF[futureCount];
                int k = 0;
                if (hasCur) future[k++] = cur;
                for (int i = split + 1; i < n; i++) future[k++] = new PointF(voyagerScreenX[i], voyagerScreenY[i]);
                g.DrawLines(futurePen, future);
            }

            // Past (bright) from launch to the current point.
            int pastCount = split + 1 + (hasCur ? 1 : 0);
            if (pastCount >= 2)
            {
                var past = new PointF[pastCount];
                int k = 0;
                for (int i = 0; i <= split; i++) past[k++] = new PointF(voyagerScreenX[i], voyagerScreenY[i]);
                if (hasCur) past[k++] = cur;
                g.DrawLines(pastPen, past);
            }
        }

        // ------------------------------------------------------------- Planner draft overlay

        private static Color PlannerNodeColor(PlannerRouteNode n)
        {
            if (n.IsFlyby) return Color.FromArgb(255, 246, 184, 104);
            if (n.IsDeparture) return Color.FromArgb(255, 126, 222, 255);
            if (n.IsCapture) return Color.FromArgb(255, 255, 132, 196);
            if (n.IsArrival) return Color.FromArgb(255, 236, 246, 240);
            return Color.FromArgb(255, 158, 214, 255);
        }

        private static float PlannerNodeRadius(PlannerRouteNode n, bool hovered)
        {
            if (hovered) return 7.4f;
            if (n.IsFlyby) return 5.6f;
            if (n.IsDeparture || n.IsCapture) return 5.0f;
            return 4.0f;
        }

        private PointF PlannerPathPoint(int i)
        {
            return new PointF(plannerScreenX[i], plannerScreenY[i]);
        }

        private void DrawPlannerPath(Graphics g)
        {
            if (!showPlannerRoute || !HasPlannerRoute || plannerScreenX == null) return;
            int n = plannerRoute.XAu.Count;
            if (n < 2) return;
            double tcur = CurrentSeconds;
            double t0 = plannerRoute.Times[0];
            double t1 = plannerRoute.Times[n - 1];

            var past = new List<PointF>();
            var future = new List<PointF>();
            if (tcur <= t0)
            {
                for (int i = 0; i < n; i++) future.Add(PlannerPathPoint(i));
            }
            else if (tcur >= t1)
            {
                for (int i = 0; i < n; i++) past.Add(PlannerPathPoint(i));
            }
            else
            {
                int split = 1;
                while (split < n && plannerRoute.Times[split] <= tcur) split++;
                for (int i = 0; i < split; i++) past.Add(PlannerPathPoint(i));
                if (split < n)
                {
                    double ta = plannerRoute.Times[split - 1];
                    double tb = plannerRoute.Times[split];
                    double f = tb > ta ? Math.Max(0d, Math.Min(1d, (tcur - ta) / (tb - ta))) : 0d;
                    PointF pa = PlannerPathPoint(split - 1);
                    PointF pb = PlannerPathPoint(split);
                    var cut = new PointF((float)(pa.X + (pb.X - pa.X) * f), (float)(pa.Y + (pb.Y - pa.Y) * f));
                    past.Add(cut);
                    future.Add(cut);
                    for (int i = split; i < n; i++) future.Add(PlannerPathPoint(i));
                }
            }

            // Planned (not yet flown) part: pink dashed, like the tablet route / planned map path.
            if (future.Count >= 2)
            {
                using (var pen = new Pen(Color.FromArgb(205, 255, 122, 186), 1.9f))
                {
                    pen.DashStyle = DashStyle.Dash;
                    pen.DashPattern = new[] { 6f, 4f };
                    g.DrawLines(pen, future.ToArray());
                }
            }

            // Flown part (stand clock is after the planned impulse): ice solid.
            if (past.Count >= 2)
            {
                g.DrawLines(GetPen(Color.FromArgb(235, 126, 222, 255), 2.3f), past.ToArray());
            }
        }

        private void DrawPlannerLegend(Graphics g, int w)
        {
            if (!showPlannerRoute || !HasPlannerRoute) return;
            var lines = new List<string>();
            var colors = new List<Color>();
            lines.Add(plannerRoute.Title);
            colors.Add(Color.FromArgb(255, 170, 226, 255));
            foreach (string l in WrapTooltipLines(g, fontSmall, plannerRoute.Subtitle, 350f))
            {
                lines.Add(l);
                colors.Add(Color.FromArgb(235, 224, 240, 246));
            }

            if (!string.IsNullOrEmpty(plannerRoute.Warning))
            {
                foreach (string l in WrapTooltipLines(g, fontSmall, plannerRoute.Warning, 350f))
                {
                    lines.Add(l);
                    colors.Add(Color.FromArgb(255, 255, 190, 120));
                }
            }

            float maxW = 0f;
            for (int i = 0; i < lines.Count; i++)
            {
                float lw = g.MeasureString(lines[i], fontSmall).Width;
                if (lw > maxW) maxW = lw;
            }

            float lineH = fontSmall.GetHeight(g) + 1.5f;
            float boxW = Math.Min(384f, maxW + 14f);
            float boxH = lines.Count * lineH + 8f;
            float bx = Math.Max(4f, w - boxW - 10f);
            float by = 8f;
            g.FillRectangle(GetBrush(Color.FromArgb(220, 6, 14, 18)), bx, by, boxW, boxH);
            g.DrawRectangle(GetPen(Color.FromArgb(210, 118, 200, 246), 1.1f), bx, by, boxW, boxH);
            float ty = by + 4f;
            for (int i = 0; i < lines.Count; i++)
            {
                g.DrawString(lines[i], fontSmall, GetBrush(colors[i]), bx + 6f, ty);
                ty += lineH;
            }
        }

        private void DrawPlannerMarkers(Graphics g, int w, int h)
        {
            if (!showPlannerRoute || !HasPlannerRoute) return;
            var labels = new List<TagLabel>();
            for (int i = 0; i < plannerRoute.Nodes.Count; i++)
            {
                PlannerRouteNode node = plannerRoute.Nodes[i];
                PointF s = WorldToScreen(node.XAu, node.YAu);
                if (s.X < -40f || s.Y < -30f || s.X > w + 40f || s.Y > h + 30f) continue;
                bool hovered = i == hoveredPlannerNode;
                Color fill = PlannerNodeColor(node);
                float radius = PlannerNodeRadius(node, hovered);
                PointF[] poly = Diamond(s, radius);
                g.FillPolygon(GetBrush(fill), poly);
                g.DrawPolygon(GetPen(Color.FromArgb(255, 10, 16, 20), 1.2f), poly);
                if (node.IsFlyby)
                {
                    g.FillEllipse(GetBrush(Color.FromArgb(255, 255, 250, 236)), s.X - 1.4f, s.Y - 1.4f, 2.8f, 2.8f);
                }
                else if (node.IsDeparture || node.IsCapture)
                {
                    g.FillEllipse(GetBrush(Color.FromArgb(255, 18, 24, 30)), s.X - 1.4f, s.Y - 1.4f, 2.8f, 2.8f);
                }

                if (hovered)
                {
                    g.DrawEllipse(GetPen(Color.FromArgb(240, 230, 248, 255), 1.6f), s.X - 10.5f, s.Y - 10.5f, 21f, 21f);
                }

                string text = string.IsNullOrEmpty(node.MapLabel) ? (node.Number + " " + node.RoleLabel) : node.MapLabel;
                int priority = hovered ? 0 : node.IsFlyby ? 1 : node.IsDeparture ? 2 : node.IsCapture ? 3 : 5;
                labels.Add(new TagLabel { Text = text, X = s.X + 9f, Y = s.Y + 6f, Color = fill, Priority = priority });
            }

            labels.Sort((a, b) =>
            {
                int c = a.Priority.CompareTo(b.Priority);
                if (c != 0) return c;
                c = a.Y.CompareTo(b.Y);
                return c != 0 ? c : a.X.CompareTo(b.X);
            });
            var placed = new List<RectangleF>();
            foreach (TagLabel label in labels) TryDrawTag(g, label.Text, label.X, label.Y, label.Color, w, h, placed);
        }

        private void DrawPlannerNodeTooltip(Graphics g, int w, int h, PlannerRouteNode node)
        {
            PointF s = WorldToScreen(node.XAu, node.YAu);
            string text = node.TooltipLines != null && node.TooltipLines.Length > 0
                ? string.Join("\n", node.TooltipLines)
                : (node.RoleLabel + " " + node.Label);
            List<string> lines = WrapTooltipLines(g, fontSmall, text, 360f);
            float maxW = 0f;
            foreach (string line in lines)
            {
                if (line.Length == 0) continue;
                float lw = g.MeasureString(line, fontSmall).Width;
                if (lw > maxW) maxW = lw;
            }

            float lineH = fontSmall.GetHeight(g) + 1.5f;
            float boxW = Math.Min(392f, maxW + 14f);
            float boxH = lines.Count * lineH + 9f;
            float bx = Math.Min(Math.Max(4f, s.X + 14f), Math.Max(4f, w - boxW - 4f));
            float by = s.Y - boxH - 10f;
            if (by < 4f) by = Math.Min(Math.Max(4f, s.Y + 14f), Math.Max(4f, h - boxH - 4f));
            Color accent = PlannerNodeColor(node);
            g.FillRectangle(GetBrush(Color.FromArgb(242, 8, 16, 18)), bx, by, boxW, boxH);
            g.DrawRectangle(GetPen(accent, 1.2f), bx, by, boxW, boxH);
            float ty = by + 4f;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].Length > 0)
                {
                    Color c = i == 0 ? accent : Color.FromArgb(240, 244, 250, 244);
                    g.DrawString(lines[i], fontSmall, GetBrush(c), bx + 7f, ty);
                }

                ty += lineH;
            }
        }

        private int PickPlannerNode(Point p)
        {
            if (!showPlannerRoute || !HasPlannerRoute) return -1;
            int best = -1;
            float bestD2 = 15f * 15f;
            for (int i = 0; i < plannerRoute.Nodes.Count; i++)
            {
                PlannerRouteNode node = plannerRoute.Nodes[i];
                PointF s = WorldToScreen(node.XAu, node.YAu);
                float dx = p.X - s.X;
                float dy = p.Y - s.Y;
                float d2 = dx * dx + dy * dy;
                if (d2 < bestD2)
                {
                    bestD2 = d2;
                    best = i;
                }
            }

            return best;
        }

        private bool TryEvaluateBodyHeliocentricKm(int idx, double seconds, out Vector3d positionKm, out Vector3d velocityKmS)
        {
            positionKm = Vector3d.Zero;
            velocityKmS = Vector3d.Zero;
            if (idx < 0 || bodyByRank == null || idx >= bodyByRank.Length) return false;
            OrbitingBody body = bodyByRank[idx];
            if (body == null) return false;
            try
            {
                body.EvaluateWorldState(seconds, out Vector3d p, out Vector3d v);
                if (sunIndex >= 0 && sunIndex < bodyByRank.Length && bodyByRank[sunIndex] != null)
                {
                    bodyByRank[sunIndex].EvaluateWorldState(seconds, out Vector3d sp, out Vector3d sv);
                    p = new Vector3d(p.X - sp.X, p.Y - sp.Y, p.Z - sp.Z);
                    v = new Vector3d(v.X - sv.X, v.Y - sv.Y, v.Z - sv.Z);
                }

                positionKm = new Vector3d(p.X / 1000d, p.Y / 1000d, p.Z / 1000d);
                velocityKmS = new Vector3d(v.X / 1000d, v.Y / 1000d, v.Z / 1000d);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private bool TryEvaluateVoyagerHeliocentric(double seconds, out double xAu, out double yAu, out double zAu, out double speedKmS)
        {
            xAu = yAu = zAu = speedKmS = 0d;
            if (!HasVoyager) return false;
            if (voyager.HasParkingOrbit && voyager.IsInParkingOrbit(seconds))
            {
                if (!voyager.TryEvaluateParkingGeocentric(seconds, out Vector3d gp, out Vector3d gv)) return false;
                if (!TryEvaluateBodyHeliocentricKm(earthIndex, seconds, out Vector3d ep, out Vector3d ev)) return false;
                var p = new Vector3d(ep.X + gp.X, ep.Y + gp.Y, ep.Z + gp.Z);
                var v = new Vector3d(ev.X + gv.X, ev.Y + gv.Y, ev.Z + gv.Z);
                xAu = p.X / Voyager2Mission.AuKm;
                yAu = p.Y / Voyager2Mission.AuKm;
                zAu = p.Z / Voyager2Mission.AuKm;
                speedKmS = v.Magnitude;
                return true;
            }

            return voyager.TryEvaluateAu(seconds, out xAu, out yAu, out zAu, out speedKmS);
        }

        private bool TryEvaluateVoyagerAu(double seconds, out double xAu, out double yAu)
        {
            return TryEvaluateVoyagerHeliocentric(seconds, out xAu, out yAu, out _, out _);
        }

        private void DrawVoyagerMarkers(Graphics g, int w, int h)
        {
            if (!showVoyager || !HasVoyager) return;
            Voyager2Mission mission = voyager;
            var labels = new List<TagLabel>();
            for (int ei = 0; ei < mission.Events.Length; ei++)
            {
                Voyager2Mission.EventRecord ev = mission.Events[ei];
                if (!ev.map) continue;
                if (!mission.TryGetEventMapPosition(ev, out double xAu, out double yAu)) continue;
                PointF s = WorldToScreen(xAu, yAu);
                if (s.X < -40f || s.Y < -30f || s.X > w + 40f || s.Y > h + 30f) continue;
                bool hovered = ei == hoveredVoyagerEvent;
                bool flyby = ev.category == "flyby";
                bool maneuver = ev.category == "maneuver";
                Color fill;
                float radius;
                if (flyby)
                {
                    fill = Color.FromArgb(255, 246, 184, 104);
                    radius = hovered ? 7.2f : 5.4f;
                }
                else if (maneuver)
                {
                    fill = Color.FromArgb(255, 124, 226, 255);
                    radius = hovered ? 5.0f : 3.1f;
                }
                else
                {
                    fill = Color.FromArgb(255, 206, 242, 222);
                    radius = hovered ? 5.2f : 3.4f;
                }

                PointF[] poly = Diamond(s, radius);
                g.FillPolygon(GetBrush(fill), poly);
                g.DrawPolygon(GetPen(Color.FromArgb(255, 16, 10, 6), 1.1f), poly);
                if (flyby && radius >= 5.4f)
                {
                    g.FillEllipse(GetBrush(Color.FromArgb(255, 255, 250, 236)), s.X - 1.3f, s.Y - 1.3f, 2.6f, 2.6f);
                }

                if (hovered)
                {
                    g.DrawEllipse(GetPen(Color.FromArgb(235, 255, 244, 220), 1.6f), s.X - 10f, s.Y - 10f, 20f, 20f);
                }

                bool majorFlyby = flyby && (ev.flybyBody == "Jupiter" || ev.flybyBody == "Saturn"
                    || ev.flybyBody == "Uranus" || ev.flybyBody == "Neptune");
                bool farMilestone = ev.id == "termination_shock" || ev.id == "interstellar_space" || ev.id == "last_engines";
                bool nearNow = Math.Abs(CurrentSeconds - ev.Seconds) <= 1.25d * 86400d;
                bool tritonZoom = ev.flybyBody == "Triton" && viewSpanAu <= 8d;
                bool launchZoom = ev.category == "launch" && viewSpanAu <= 20d;
                if (!hovered && (nearNow || majorFlyby || farMilestone || tritonZoom || launchZoom))
                {
                    string label = string.IsNullOrEmpty(ev.mapLabel) ? ev.title : ev.mapLabel;
                    Color fore = flyby ? Color.FromArgb(255, 255, 206, 134)
                        : maneuver ? Color.FromArgb(255, 168, 232, 255)
                        : Color.FromArgb(255, 206, 242, 222);
                    int priority = majorFlyby ? 1 : farMilestone ? 2 : nearNow ? 3 : 4;
                    labels.Add(new TagLabel { Text = label, X = s.X + 8f, Y = s.Y + 5f, Color = fore, Priority = priority });
                }
            }

            // Current spacecraft position
            if (TryEvaluateVoyagerHeliocentric(CurrentSeconds, out double cxAu, out double cyAu, out _, out double speedKmS))
            {
                PointF s = WorldToScreen(cxAu, cyAu);
                if (s.X >= -30f && s.Y >= -30f && s.X <= w + 30f && s.Y <= h + 30f)
                {
                    PointF[] poly = Diamond(s, 6.4f);
                    g.FillPolygon(GetBrush(Color.FromArgb(255, 255, 238, 202)), poly);
                    g.DrawPolygon(GetPen(Color.FromArgb(255, 30, 16, 6), 1.4f), poly);
                    g.DrawEllipse(GetPen(Color.FromArgb(235, 255, 146, 76), 1.8f), s.X - 10.5f, s.Y - 10.5f, 21f, 21f);
                    double rAu = Math.Sqrt(cxAu * cxAu + cyAu * cyAu);
                    bool onParkingOrbit = mission.HasParkingOrbit && mission.IsInParkingOrbit(CurrentSeconds);
                    string tag = onParkingOrbit
                        ? "Вояджер-2 · парковочная орбита у Земли"
                        : "Вояджер-2 · " + rAu.ToString("F2", CultureInfo.InvariantCulture) + " а.е. · "
                          + speedKmS.ToString("F2", CultureInfo.InvariantCulture) + " км/с";
                    labels.Add(new TagLabel
                    {
                        Text = tag, X = s.X + 11f, Y = s.Y - 24f, Color = Color.FromArgb(255, 255, 226, 182), Priority = 0
                    });
                }
            }

            labels.Sort((a, b) =>
            {
                int c = a.Priority.CompareTo(b.Priority);
                if (c != 0) return c;
                c = a.Y.CompareTo(b.Y);
                return c != 0 ? c : a.X.CompareTo(b.X);
            });
            var placed = new List<RectangleF>();
            foreach (TagLabel label in labels) TryDrawTag(g, label.Text, label.X, label.Y, label.Color, w, h, placed);
        }

        private static List<string> WrapTooltipLines(Graphics g, Font font, string text, float maxWidth)
        {
            var lines = new List<string>();
            if (string.IsNullOrEmpty(text)) return lines;
            string[] paragraphs = text.Replace("\r", "").Split('\n');
            foreach (string paragraph in paragraphs)
            {
                if (paragraph.Length == 0)
                {
                    lines.Add("");
                    continue;
                }

                string[] words = paragraph.Split(' ');
                string current = "";
                foreach (string word in words)
                {
                    string candidate = current.Length == 0 ? word : current + " " + word;
                    if (current.Length > 0 && g.MeasureString(candidate, font).Width > maxWidth)
                    {
                        lines.Add(current);
                        current = word;
                    }
                    else
                    {
                        current = candidate;
                    }
                }

                if (current.Length > 0) lines.Add(current);
            }

            return lines;
        }

        private void DrawVoyagerEventTooltip(Graphics g, int w, int h, Voyager2Mission.EventRecord ev)
        {
            if (!HasVoyager || !voyager.TryGetEventMapPosition(ev, out double xAu, out double yAu)) return;
            PointF s = WorldToScreen(xAu, yAu);
            var sb = new StringBuilder();
            sb.Append(ev.dateShort).Append(" · ").Append(ev.categoryLabel);
            sb.Append('\n').Append(ev.title);
            if (!string.IsNullOrEmpty(ev.parameters) && ev.parameters != "—")
                sb.Append('\n').Append(ev.parameters);
            sb.Append('\n').Append(ev.ReliabilityText).Append(" · клик — перейти к дате");
            List<string> lines = WrapTooltipLines(g, fontSmall, sb.ToString(), 350f);
            float maxW = 0f;
            foreach (string line in lines)
            {
                if (line.Length == 0) continue;
                float lw = g.MeasureString(line, fontSmall).Width;
                if (lw > maxW) maxW = lw;
            }

            float lineH = fontSmall.GetHeight(g) + 1.5f;
            float boxW = Math.Min(380f, maxW + 12f);
            float boxH = lines.Count * lineH + 8f;
            float bx = Math.Min(Math.Max(4f, s.X + 14f), Math.Max(4f, w - boxW - 4f));
            float by = s.Y - boxH - 10f;
            if (by < 4f) by = Math.Min(Math.Max(4f, s.Y + 14f), Math.Max(4f, h - boxH - 4f));
            g.FillRectangle(GetBrush(Color.FromArgb(240, 8, 16, 18)), bx, by, boxW, boxH);
            g.DrawRectangle(GetPen(Color.FromArgb(230, 255, 160, 80), 1.1f), bx, by, boxW, boxH);
            float ty = by + 4f;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].Length > 0)
                {
                    Color c = i == 0 ? Color.FromArgb(255, 255, 206, 134) : Color.FromArgb(240, 244, 250, 244);
                    g.DrawString(lines[i], fontSmall, GetBrush(c), bx + 6f, ty);
                }

                ty += lineH;
            }
        }

        private int PickVoyagerEvent(Point p)
        {
            if (!showVoyager || !HasVoyager) return -1;
            int best = -1;
            float bestD2 = 14f * 14f;
            for (int ei = 0; ei < voyager.Events.Length; ei++)
            {
                Voyager2Mission.EventRecord ev = voyager.Events[ei];
                if (!ev.map) continue;
                if (!voyager.TryGetEventMapPosition(ev, out double xAu, out double yAu)) continue;
                PointF s = WorldToScreen(xAu, yAu);
                float dx = p.X - s.X;
                float dy = p.Y - s.Y;
                float d2 = dx * dx + dy * dy;
                if (d2 < bestD2)
                {
                    bestD2 = d2;
                    best = ei;
                }
            }

            return best;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Color.FromArgb(4, 9, 11));
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            if (w < 40 || h < 40) return;

            if (system == null || data == null)
            {
                var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString("Эфемериды не загружены.\r\nВыберите дату окончания и нажмите «Сгенерировать эфемериды».", fontLabel,
                    GetBrush(Color.FromArgb(127, 158, 152)), new RectangleF(0, 0, w, h), sf);
                return;
            }

            // Rings around the Sun
            PointF sunScr = WorldToScreen(0d, 0d);
            double step = NiceStep(viewSpanAu / 5d);
            Pen ringPen = GetPen(Color.FromArgb(18, 130, 175, 168), 1f);
            float maxRingPx = Math.Max(w, h) * 1.6f;
            for (int k = 1; k <= 15; k++)
            {
                double rAu = step * k;
                float rPx = (float)(rAu * pixelsPerAu);
                if (rPx < 8f) continue;
                if (rPx > maxRingPx) break;
                g.DrawEllipse(ringPen, sunScr.X - rPx, sunScr.Y - rPx, rPx * 2f, rPx * 2f);
                g.DrawString(FormatAu(rAu), fontTiny, GetBrush(Color.FromArgb(180, 105, 135, 130)),
                    sunScr.X + rPx * 0.7071f + 3f, sunScr.Y - rPx * 0.7071f - 11f);
            }

            Pen axisPen = GetPen(Color.FromArgb(14, 130, 175, 168), 1f);
            g.DrawLine(axisPen, 0, sunScr.Y, w, sunScr.Y);
            g.DrawLine(axisPen, sunScr.X, 0, sunScr.X, h);

            int n = data.Count;

            // Orbit ellipses — adaptive screen-space flattening (Kepler mean-anomaly
            // sampling bunches points at apoapsis and leaves giant chords at periapsis).
            for (int i = 0; i < n; i++)
            {
                OrbitCurve c = orbitCurves[i];
                if (!c.Valid) continue;
                SolarBodyRecord r = data.bodies[i];
                int par = r.parentIndex;
                if (par < 0) continue;
                double psx = screenX[par];
                double psy = screenY[par];
                double xAmpPx = Math.Sqrt(c.AxAu * c.AxAu + c.BxAu * c.BxAu) * pixelsPerAu;
                double yAmpPx = Math.Sqrt(c.AyAu * c.AyAu + c.ByAu * c.ByAu) * pixelsPerAu;
                double xCenterPx = psx + c.OxAu * pixelsPerAu;
                double yCenterPx = psy - c.OyAu * pixelsPerAu;
                double minX = xCenterPx - xAmpPx, maxX = xCenterPx + xAmpPx;
                double minY = yCenterPx - yAmpPx, maxY = yCenterPx + yAmpPx;
                if (maxX < -20d || minX > w + 20d || maxY < -20d || minY > h + 20d) continue;
                bool selected = i == SelectedIndex;
                if (r.kind == "moon" && !selected && Math.Max(maxX - minX, maxY - minY) < 5d) continue;
                Color c0 = BodyColor(r);
                int alpha = selected ? 230 : r.kind == "planet" ? 118 : r.kind == "moon" ? 60 : 46;
                OrbitDraw oc = orbitDraw;
                oc.G = g;
                oc.Pen = GetPen(Color.FromArgb(alpha, c0), selected ? 1.6f : 1f);
                oc.Width = w;
                oc.Height = h;
                oc.Count = 0;
                oc.Ppa = pixelsPerAu;
                oc.ParentX = psx;
                oc.ParentY = psy;

                PointF start = OrbitPoint(in c, oc.Ppa, oc.ParentX, oc.ParentY, 0d);
                PointF prev = start;
                for (int k = 0; k < OrbitBaseSegments; k++)
                {
                    double e0 = 2d * Math.PI * k / OrbitBaseSegments;
                    double e1 = 2d * Math.PI * (k + 1) / OrbitBaseSegments;
                    PointF next = k == OrbitBaseSegments - 1
                        ? start
                        : OrbitPoint(in c, oc.Ppa, oc.ParentX, oc.ParentY, e1);
                    int vis = OrbitArcVisibility(oc, in c, e0, e1);
                    if (vis != 0)
                    {
                        SubdivideOrbitArc(oc, in c, e0, prev, e1, next, 0, vis);
                    }

                    prev = next;
                }

                FlushOrbitRun(oc);
            }

            // Ephemeris trails (past bright / future dim)
            double frac = SpanSeconds > 0d ? Math.Max(0d, Math.Min(1d, CurrentSeconds / SpanSeconds)) : 0d;
            for (int i = 0; i < n; i++)
            {
                if (trailX[i] == null) continue;
                SolarBodyRecord r = data.bodies[i];
                bool isPlanet = r.kind == "planet" || r.name == "Pluto";
                bool selected = i == SelectedIndex;
                if (!isPlanet && !selected) continue;
                double[] tx = trailX[i];
                double[] ty = trailY[i];
                int points = tx.Length;
                Color c = BodyColor(r);
                float idxF = (float)(frac * (points - 1));
                int idx = Math.Max(0, Math.Min(points - 1, (int)Math.Floor(idxF)));
                var future = new PointF[points - idx];
                for (int k = idx; k < points; k++)
                {
                    PointF s = WorldToScreen(tx[k], ty[k]);
                    future[k - idx] = s;
                }

                if (future.Length >= 2)
                {
                    g.DrawLines(GetPen(Color.FromArgb(selected ? 56 : 36, c), selected ? 1.3f : 1f), future);
                }

                var past = new PointF[idx + 2];
                for (int k = 0; k <= idx; k++) past[k] = WorldToScreen(tx[k], ty[k]);
                float f = idxF - idx;
                if (idx < points - 1)
                {
                    past[idx + 1] = WorldToScreen(tx[idx] + (tx[idx + 1] - tx[idx]) * f, ty[idx] + (ty[idx + 1] - ty[idx]) * f);
                    g.DrawLines(GetPen(Color.FromArgb(selected ? 230 : 153, c), selected ? 1.8f : 1.2f), past);
                }
                else if (idx >= 1)
                {
                    var pastTrim = new PointF[idx + 1];
                    Array.Copy(past, pastTrim, idx + 1);
                    g.DrawLines(GetPen(Color.FromArgb(selected ? 230 : 153, c), selected ? 1.8f : 1.2f), pastTrim);
                }
            }

            // Voyager 2 flight path (past bright, future dim)
            DrawVoyagerPath(g);

            // Planner draft trajectory (flown ice / future pink dashed)
            DrawPlannerPath(g);
            DrawPlannerLegend(g, w);

            // Bodies
            string[] kindOrder = { "tno", "asteroid", "dwarf", "moon", "planet" };
            foreach (string kind in kindOrder)
            {
                for (int i = 0; i < n; i++)
                {
                    SolarBodyRecord r = data.bodies[i];
                    if (r.kind != kind) continue;
                    float sx = screenX[i], sy = screenY[i];
                    if (sx < -20 || sy < -20 || sx > w + 20 || sy > h + 20) continue;
                    float radius = BodyRadius(r, i == SelectedIndex);
                    Color c = BodyColor(r);
                    if (r.kind == "moon") c = Color.FromArgb(i == SelectedIndex ? 255 : 216, c.R, c.G, c.B);
                    g.FillEllipse(GetBrush(c), sx - radius, sy - radius, radius * 2, radius * 2);
                    if (r.kind == "planet" || r.kind == "dwarf")
                    {
                        g.DrawEllipse(GetPen(Color.FromArgb(140, 0, 0, 0), 1f), sx - radius, sy - radius, radius * 2, radius * 2);
                    }
                }
            }

            // Sun
            Color sunC = Color.FromArgb(255, 214, 112);
            g.FillEllipse(GetBrush(Color.FromArgb(18, sunC)), sunScr.X - 20, sunScr.Y - 20, 40, 40);
            g.FillEllipse(GetBrush(Color.FromArgb(46, sunC)), sunScr.X - 12, sunScr.Y - 12, 24, 24);
            g.FillEllipse(GetBrush(sunC), sunScr.X - 6, sunScr.Y - 6, 12, 12);

            // Voyager 2 event markers and current position
            DrawVoyagerMarkers(g, w, h);

            // Planner maneuver nodes
            DrawPlannerMarkers(g, w, h);

            // Hover/selected rings
            if (SelectedIndex >= 0 && SelectedIndex < n)
            {
                float sx = screenX[SelectedIndex], sy = screenY[SelectedIndex];
                float rr = BodyRadius(data.bodies[SelectedIndex], true) + 4.5f;
                g.DrawEllipse(GetPen(Color.FromArgb(95, 230, 210), 1.5f), sx - rr, sy - rr, rr * 2, rr * 2);
            }

            if (HoveredIndex >= 0 && HoveredIndex < n && HoveredIndex != SelectedIndex)
            {
                float sx = screenX[HoveredIndex], sy = screenY[HoveredIndex];
                float rr = BodyRadius(data.bodies[HoveredIndex], false) + 4f;
                g.DrawEllipse(GetPen(Color.FromArgb(180, 238, 251, 246), 1.1f), sx - rr, sy - rr, rr * 2, rr * 2);
            }

            // Labels
            for (int i = 0; i < n; i++)
            {
                if (i == sunIndex) continue;
                SolarBodyRecord r = data.bodies[i];
                bool show = r.kind == "planet" || r.kind == "dwarf" || i == SelectedIndex || i == HoveredIndex;
                if (r.kind == "moon" && (i == SelectedIndex || orbitRadiusPx[i] >= 15f)) show = true;
                if ((r.kind == "tno" || r.kind == "asteroid") && !(i == SelectedIndex || i == HoveredIndex)) show = false;
                if (!show) continue;
                float sx = screenX[i], sy = screenY[i];
                if (sx < -40 || sy < -20 || sx > w + 20 || sy > h + 20) continue;
                Color lc = i == SelectedIndex ? Color.FromArgb(95, 230, 210) : BodyColor(r);
                if (lc.R < 90 && lc.G < 90 && lc.B < 90) lc = Color.FromArgb(205, 230, 222);
                float tx = Math.Min(Math.Max(2f, sx + 6f), Math.Max(2f, w - 90f));
                float ty = Math.Min(Math.Max(2f, sy - 14f), Math.Max(2f, h - 16f));
                g.DrawString(i == sunIndex ? "Солнце" : r.name, fontLabel, GetBrush(lc), tx, ty);
            }

            // Sun label
            g.DrawString("Солнце", fontLabel, GetBrush(Color.FromArgb(255, 214, 112)), sunScr.X + 9, sunScr.Y + 4);

            // Hover tooltip
            if (HoveredIndex >= 0 && HoveredIndex < n && hoveredVoyagerEvent < 0)
            {
                SolarBodyRecord r = data.bodies[HoveredIndex];
                string tip = r.name + " · " + KindLabel(r.kind);
                SizeF sz = g.MeasureString(tip, fontSmall);
                float bx = Math.Min(Math.Max(2f, screenX[HoveredIndex] + 12f), Math.Max(2f, w - sz.Width - 12f));
                float by = Math.Min(Math.Max(2f, screenY[HoveredIndex] - 28f), Math.Max(2f, h - sz.Height - 8f));
                g.FillRectangle(GetBrush(Color.FromArgb(235, 11, 23, 24)), bx, by, sz.Width + 8, sz.Height + 4);
                g.DrawRectangle(GetPen(Color.FromArgb(255, 47, 92, 88), 1f), bx, by, sz.Width + 8, sz.Height + 4);
                g.DrawString(tip, fontSmall, GetBrush(Color.FromArgb(238, 251, 246)), bx + 4, by + 2);
            }

            if (showPlannerRoute && hoveredPlannerNode >= 0 && plannerRoute != null && hoveredPlannerNode < plannerRoute.Nodes.Count)
            {
                DrawPlannerNodeTooltip(g, w, h, plannerRoute.Nodes[hoveredPlannerNode]);
            }
            else if (showVoyager && hoveredVoyagerEvent >= 0 && hoveredVoyagerEvent < voyager.Events.Length)
            {
                DrawVoyagerEventTooltip(g, w, h, voyager.Events[hoveredVoyagerEvent]);
            }

            // HUD text
            GravityStandClock clock = data.CreateClock();
            g.DrawString("КАРТА СИСТЕМЫ · ВИД СВЕРХУ · ЭКЛИПТИКА J2000", fontSmall, GetBrush(Color.FromArgb(127, 158, 152)), 12, 8);
            g.DrawString(clock.FormatUtc(CurrentSeconds) + " UTC", fontDate, GetBrush(Color.FromArgb(238, 251, 246)), 12, 24);
            string sub = "T+ " + GravityStandClock.FormatElapsed(CurrentSeconds) + "   ·   TDB " +
                CurrentSeconds.ToString("N0") + " с   ·   " + (CurrentSeconds / (365d * 86400d)).ToString("F3") + " лет";
            g.DrawString(sub, fontSmall, GetBrush(Color.FromArgb(127, 158, 152)), 12, 54);

            // Scale bar bottom-left
            double barAu = NiceStep(viewSpanAu / 5d);
            float barPx = (float)(barAu * pixelsPerAu);
            float bx0 = 18f, by0 = h - 24f;
            Pen barPen = GetPen(Color.FromArgb(205, 230, 222), 1.4f);
            g.DrawLine(barPen, bx0, by0, bx0 + barPx, by0);
            g.DrawLine(barPen, bx0, by0 - 4, bx0, by0 + 4);
            g.DrawLine(barPen, bx0 + barPx, by0 - 4, bx0 + barPx, by0 + 4);
            g.DrawString("ширина " + FormatAu(viewSpanAu) + " · шаг колец " + FormatAu(step) + " · " + pixelsPerAu.ToString("F2") + " px/а.е.",
                fontTiny, GetBrush(Color.FromArgb(127, 158, 152)), 16, h - 38);

            string hint = showVoyager && HasVoyager
                ? "колесо — масштаб · тянуть — сдвиг · клик — тело / метка Вояджера"
                : "колесо — масштаб · тянуть — сдвиг · клик — выбрать тело";
            SizeF hs = g.MeasureString(hint, fontTiny);
            g.DrawString(hint, fontTiny, GetBrush(Color.FromArgb(105, 135, 130)), w - hs.Width - 12, h - 20);
        }

        public static string KindLabel(string kind)
        {
            switch (kind)
            {
                case "star": return "звезда";
                case "planet": return "планета";
                case "moon": return "спутник";
                case "dwarf": return "карлик";
                case "asteroid": return "астероид";
                default: return "ТНО";
            }
        }

        // ------------------------------------------------------------- interaction

        private int PickBody(Point p)
        {
            if (data == null) return -1;
            int best = -1;
            float bestScore = float.MaxValue;
            for (int i = 0; i < data.Count; i++)
            {
                float dx = p.X - screenX[i];
                float dy = p.Y - screenY[i];
                float d2 = dx * dx + dy * dy;
                float reach = 12f + BodyRadius(data.bodies[i], false);
                if (d2 > reach * reach) continue;
                float priority = data.bodies[i].kind == "planet" || data.bodies[i].kind == "star" ? 0.55f
                    : data.bodies[i].kind == "dwarf" ? 0.8f : 1f;
                float score = (float)Math.Sqrt(d2) * priority;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = i;
                }
            }

            return best;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (system != null) Focus();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoveredPlannerNode != -1)
            {
                hoveredPlannerNode = -1;
                Invalidate();
            }

            if (hoveredVoyagerEvent != -1)
            {
                hoveredVoyagerEvent = -1;
                Invalidate();
            }

            if (HoveredIndex != -1)
            {
                HoveredIndex = -1;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (system == null || e.Button != MouseButtons.Left) return;
            Focus();
            down = true;
            dragging = false;
            pressPoint = e.Location;
            lastPoint = e.Location;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (system == null) return;
            if (down)
            {
                if ((e.Location.X - pressPoint.X) * (e.Location.X - pressPoint.X)
                    + (e.Location.Y - pressPoint.Y) * (e.Location.Y - pressPoint.Y) > 25)
                {
                    dragging = true;
                }

                if (dragging)
                {
                    float dx = e.Location.X - lastPoint.X;
                    float dy = e.Location.Y - lastPoint.Y;
                    viewCenterX -= dx / pixelsPerAu;
                    viewCenterY += dy / pixelsPerAu;
                    lastPoint = e.Location;
                    RefreshPositions();
                    Invalidate();
                }

                return;
            }

            int pnHit = PickPlannerNode(e.Location);
            if (pnHit != hoveredPlannerNode)
            {
                hoveredPlannerNode = pnHit;
                Invalidate();
            }

            int evHit = pnHit >= 0 ? -1 : PickVoyagerEvent(e.Location);
            if (evHit != hoveredVoyagerEvent)
            {
                hoveredVoyagerEvent = evHit;
                Invalidate();
            }

            int hit = pnHit >= 0 || evHit >= 0 ? -1 : PickBody(e.Location);
            if (hit != HoveredIndex)
            {
                HoveredIndex = hit;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || !down) return;
            down = false;
            Capture = false;
            if (dragging) return;
            int pnHit = PickPlannerNode(e.Location);
            if (pnHit >= 0)
            {
                PlannerNodeClicked?.Invoke(pnHit);
                return;
            }

            int evHit = PickVoyagerEvent(e.Location);
            if (evHit >= 0)
            {
                VoyagerEventClicked?.Invoke(evHit);
                return;
            }

            int hit = PickBody(e.Location);
            if (hit >= 0)
            {
                SelectedIndex = hit;
                Invalidate();
                BodyClicked?.Invoke(hit);
            }
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button == MouseButtons.Left) FitPlanets();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (system == null) return;
            double factor = Math.Exp(e.Delta / 120.0 * 0.18);
            double newSpan = Math.Max(0.0005d, Math.Min(2000d, viewSpanAu / factor));
            double wx = viewCenterX + (e.X - ClientSize.Width * 0.5) / pixelsPerAu;
            double wy = viewCenterY - (e.Y - ClientSize.Height * 0.5) / pixelsPerAu;
            double newPpa = ClientSize.Width / newSpan;
            viewSpanAu = newSpan;
            pixelsPerAu = newPpa;
            viewCenterX = wx - (e.X - ClientSize.Width * 0.5) / newPpa;
            viewCenterY = wy + (e.Y - ClientSize.Height * 0.5) / newPpa;
            RefreshPositions();
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            RefreshPositions();
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (Pen p in pens.Values) p.Dispose();
                foreach (SolidBrush b in brushes.Values) b.Dispose();
                fontSmall.Dispose();
                fontTiny.Dispose();
                fontLabel.Dispose();
                fontDate.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
