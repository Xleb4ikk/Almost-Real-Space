using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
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

        private double[][] trailX;
        private double[][] trailY;
        private OrbitCurve[] orbitCurves;
        private readonly OrbitDraw orbitDraw = new OrbitDraw();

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
            RefreshPositions();
            Invalidate();
        }

        public void ClearSystem()
        {
            system = null;
            data = null;
            build = null;
            bodyByRank = null;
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
            if (HoveredIndex >= 0 && HoveredIndex < n)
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

            string hint = "колесо — масштаб · тянуть — сдвиг · клик — выбрать тело";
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

            int hit = PickBody(e.Location);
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
