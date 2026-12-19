using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;
using Galilego.Core;
using Galilego.Stand;

namespace GravityStand.Win
{
    /// <summary>
    /// Detailed top-down view of the modelled Voyager 2 temporary Earth parking
    /// orbit (MECO 1 1977-08-20 14:39:24.9 UTC -> MES 2 15:22:14 UTC), drawn
    /// in the orbit plane with Earth at true relative scale.
    /// </summary>
    internal sealed class ParkingOrbitPlot : Control
    {
        private readonly Font fontSmall = new Font("Segoe UI", 8f);
        private readonly Font fontTiny = new Font("Segoe UI", 7f);
        private readonly Font fontLabel = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        private readonly Font fontDate = new Font("Segoe UI", 12f, FontStyle.Bold);
        private readonly Dictionary<long, Pen> pens = new Dictionary<long, Pen>();
        private readonly Dictionary<int, SolidBrush> brushes = new Dictionary<int, SolidBrush>();

        private Voyager2Mission mission;
        private GravityStandClock clock;
        private double currentSeconds;
        private double[] nx;
        private double[] ny;
        private double[] sampleTimes;
        private Vector3d nodeEcl;
        private Vector3d mEcl;

        public ParkingOrbitPlot()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(4, 9, 11);
        }

        public bool HasData => mission != null && mission.HasParkingOrbit && nx != null && nx.Length >= 2;

        public void SetMission(Voyager2Mission value, GravityStandClock standClock)
        {
            mission = value;
            clock = standClock;
            nx = null;
            ny = null;
            sampleTimes = null;
            if (mission != null && mission.HasParkingOrbit
                && mission.GetParkingPlaneBasisEcliptic(out nodeEcl, out mEcl, out _))
            {
                int n = mission.ParkingSampleCount;
                nx = new double[n];
                ny = new double[n];
                sampleTimes = new double[n];
                double a = mission.ParkingOrbit.semiMajorAxisKm;
                for (int i = 0; i < n; i++)
                {
                    mission.GetParkingSample(i, out Vector3d p, out _);
                    nx[i] = (p.X * nodeEcl.X + p.Y * nodeEcl.Y + p.Z * nodeEcl.Z) / a;
                    ny[i] = (p.X * mEcl.X + p.Y * mEcl.Y + p.Z * mEcl.Z) / a;
                    sampleTimes[i] = mission.ParkingSampleTime(i);
                }
            }

            Invalidate();
        }

        public void SetTime(double seconds)
        {
            if (currentSeconds == seconds) return;
            currentSeconds = seconds;
            Invalidate();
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

        private Pen GetDashedPen(Color c, float width, DashStyle style)
        {
            long key = ((long)c.ToArgb() << 24) ^ (long)(width * 100f) ^ ((long)(int)style << 40);
            if (!pens.TryGetValue(key, out Pen p))
            {
                p = new Pen(c, width) { DashStyle = style };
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

        private static void DrawTag(Graphics g, Font font, string text, float x, float y, Color fore, Color border, int w, int h)
        {
            if (string.IsNullOrEmpty(text)) return;
            SizeF sz = g.MeasureString(text, font);
            float bw = sz.Width + 8f;
            float bh = sz.Height + 3f;
            x = Math.Min(Math.Max(2f, x), Math.Max(2f, w - bw - 2f));
            y = Math.Min(Math.Max(2f, y), Math.Max(2f, h - bh - 2f));
            using (var b = new SolidBrush(Color.FromArgb(220, 5, 12, 14)))
            using (var p = new Pen(border, 1f))
            {
                g.FillRectangle(b, x, y, bw, bh);
                g.DrawRectangle(p, x, y, bw, bh);
            }

            g.DrawString(text, font, GetBrushShared(fore), x + 4f, y + 1.5f);
        }

        // Static brush cache for DrawTag (instance-independent helper).
        private static readonly Dictionary<int, SolidBrush> tagBrushes = new Dictionary<int, SolidBrush>();
        private static SolidBrush GetBrushShared(Color c)
        {
            int key = c.ToArgb();
            if (!tagBrushes.TryGetValue(key, out SolidBrush b))
            {
                b = new SolidBrush(c);
                tagBrushes[key] = b;
            }

            return b;
        }

        private PointF Screen(double x, double y, float cx, float cy, float radius)
        {
            return new PointF(cx + (float)(x * radius), cy - (float)(y * radius));
        }

        private int FindSampleIndex(double seconds)
        {
            int n = sampleTimes.Length;
            if (seconds <= sampleTimes[0]) return 0;
            if (seconds >= sampleTimes[n - 1]) return n - 1;
            int lo = 0, hi = n - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (sampleTimes[mid] <= seconds) lo = mid;
                else hi = mid;
            }

            return lo;
        }

        private bool TryEvaluatePlane(double seconds, out double x, out double y)
        {
            x = y = 0d;
            if (mission == null || !mission.HasParkingOrbit) return false;
            if (!mission.TryEvaluateParkingGeocentric(seconds, out Vector3d p, out _)) return false;
            double a = mission.ParkingOrbit.semiMajorAxisKm;
            x = (p.X * nodeEcl.X + p.Y * nodeEcl.Y + p.Z * nodeEcl.Z) / a;
            y = (p.X * mEcl.X + p.Y * mEcl.Y + p.Z * mEcl.Z) / a;
            return true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(Color.FromArgb(4, 9, 11));
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            if (w < 80 || h < 80) return;

            if (!HasData)
            {
                var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString("Данные промежуточной орбиты «Вояджера-2» не загружены.", fontLabel,
                    GetBrush(Color.FromArgb(127, 158, 152)), new RectangleF(0, 0, w, h), sf);
                return;
            }

            Voyager2Mission.ParkingOrbitMeta meta = mission.ParkingOrbit;
            double tIns = meta.InsertionSeconds;
            double tMan = meta.ManeuverSeconds;
            bool inWindow = currentSeconds >= tIns - 0.05d && currentSeconds <= tMan + 0.05d;
            double t = Math.Max(tIns, Math.Min(tMan, currentSeconds));
            double frac = tMan > tIns ? (t - tIns) / (tMan - tIns) : 0d;

            float cx = w * 0.5f;
            float cy = h * 0.5f - 8f;
            float radius = Math.Max(24f, Math.Min(w * 0.5f - 26f, h * 0.5f - 46f));
            float earthR = radius * (float)(meta.refRadiusKm / meta.semiMajorAxisKm);

            // Earth glow / atmosphere and shaded disk (true relative scale).
            g.FillEllipse(GetBrush(Color.FromArgb(20, 80, 150, 220)), cx - radius * 1.025f, cy - radius * 1.025f,
                radius * 2.05f, radius * 2.05f);
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(cx - earthR, cy - earthR, earthR * 2f, earthR * 2f);
                using (var pgb = new PathGradientBrush(path)
                {
                    CenterColor = Color.FromArgb(38, 102, 156),
                    SurroundColors = new[] { Color.FromArgb(6, 24, 47) },
                    CenterPoint = new PointF(cx - earthR * 0.32f, cy - earthR * 0.35f),
                    FocusScales = new PointF(0.15f, 0.15f)
                })
                {
                    g.FillPath(pgb, path);
                }
            }

            // A few schematic land patches so the Earth is recognisable as a globe.
            DrawLandPatch(g, cx, cy, earthR, -0.18f, -0.38f, 0.34f, 0.20f, 18f);
            DrawLandPatch(g, cx, cy, earthR, 0.22f, -0.05f, 0.22f, 0.32f, -25f);
            DrawLandPatch(g, cx, cy, earthR, -0.30f, 0.25f, 0.22f, 0.18f, 30f);
            DrawLandPatch(g, cx, cy, earthR, 0.30f, 0.38f, 0.17f, 0.10f, -10f);
            g.DrawEllipse(GetPen(Color.FromArgb(220, 120, 190, 240), 1.3f), cx - earthR, cy - earthR, earthR * 2f, earthR * 2f);

            // Full reference orbit (dashed) and the modelled coast arc.
            g.DrawEllipse(GetDashedPen(Color.FromArgb(110, 92, 148, 176), 1f, DashStyle.Dash),
                cx - radius, cy - radius, radius * 2f, radius * 2f);

            int idx = FindSampleIndex(t);
            var past = new List<PointF>(idx + 3);
            for (int i = 0; i <= idx; i++) past.Add(Screen(nx[i], ny[i], cx, cy, radius));
            if (TryEvaluatePlane(t, out double cxU, out double cyU))
                past.Add(Screen(cxU, cyU, cx, cy, radius));
            var future = new List<PointF>(sampleTimes.Length - idx + 2);
            if (TryEvaluatePlane(t, out cxU, out cyU))
                future.Add(Screen(cxU, cyU, cx, cy, radius));
            int startFuture = Math.Min(sampleTimes.Length - 1, idx + 1);
            for (int i = startFuture; i < sampleTimes.Length; i++) future.Add(Screen(nx[i], ny[i], cx, cy, radius));

            if (future.Count >= 2)
                g.DrawLines(GetPen(Color.FromArgb(130, 255, 150, 78), 2.2f), future.ToArray());
            if (past.Count >= 2)
                g.DrawLines(GetPen(Color.FromArgb(120, 4, 9, 11), 5.0f), past.ToArray());
            if (past.Count >= 2)
                g.DrawLines(GetPen(Color.FromArgb(250, 255, 168, 88), 2.8f), past.ToArray());

            // Time ticks every 5 minutes along the coast arc.
            int tickStep = 300;
            for (double tickT = tIns; tickT <= tMan + 0.5d; tickT += tickStep)
            {
                int ti = FindSampleIndex(tickT);
                if (!TryEvaluatePlane(tickT, out double tx, out double ty)) continue;
                double len = Math.Sqrt(tx * tx + ty * ty);
                if (!(len > 0d)) continue;
                double ux = tx / len, uy = ty / len;
                PointF p0 = Screen(tx, ty, cx, cy, radius);
                PointF p1 = Screen(tx + ux * 10d / radius, ty + uy * 10d / radius, cx, cy, radius);
                g.DrawLine(GetPen(Color.FromArgb(170, 150, 198, 214), 1.1f), p0, p1);
                int minutes = (int)Math.Round((tickT - tIns) / 60d);
                if (minutes % 10 == 0 && minutes > 0 && tickT < tMan - 10d)
                {
                    string label = clock != null ? clock.SecondsToUtcDateTime(tickT).ToString("HH:mm", CultureInfo.InvariantCulture) : "";
                    PointF lp = Screen(tx + ux * 18d / radius, ty + uy * 18d / radius, cx, cy, radius);
                    SizeF sz = g.MeasureString(label, fontTiny);
                    float lx = Math.Min(Math.Max(2f, lp.X - sz.Width * 0.5f), Math.Max(2f, w - sz.Width - 2f));
                    float ly = Math.Min(Math.Max(2f, lp.Y - sz.Height * 0.5f), Math.Max(2f, h - sz.Height - 2f));
                    g.DrawString(label, fontTiny, GetBrush(Color.FromArgb(165, 127, 170, 184)), lx, ly);
                }
            }

            // Insertion marker (MECO 1) and maneuver marker (MES 2).
            PointF pIns = Screen(nx[0], ny[0], cx, cy, radius);
            PointF pMan = Screen(nx[nx.Length - 1], ny[ny.Length - 1], cx, cy, radius);
            DrawDiamond(g, pIns, 4.6f, Color.FromArgb(255, 126, 222, 255), Color.FromArgb(255, 8, 24, 34));
            DrawDiamond(g, pMan, 4.8f, Color.FromArgb(255, 255, 214, 132), Color.FromArgb(255, 34, 20, 6));

            // Current spacecraft marker + velocity arrow.
            PointF pCur = Screen(cxU, cyU, cx, cy, radius);
            if (inWindow)
            {
                mission.TryEvaluateParkingGeocentric(t, out Vector3d pKm, out Vector3d vKmS);
                double vx = (vKmS.X * nodeEcl.X + vKmS.Y * nodeEcl.Y + vKmS.Z * nodeEcl.Z);
                double vy = (vKmS.X * mEcl.X + vKmS.Y * mEcl.Y + vKmS.Z * mEcl.Z);
                double vlen = Math.Sqrt(vx * vx + vy * vy);
                if (vlen > 1e-9d)
                {
                    double scale = 20d / radius;
                    PointF pTip = Screen(cxU + vx / vlen * scale, cyU + vy / vlen * scale, cx, cy, radius);
                    g.DrawLine(GetPen(Color.FromArgb(230, 255, 206, 134), 1.6f), pCur, pTip);
                    double ax = pTip.X - pCur.X, ay = pTip.Y - pCur.Y;
                    double al = Math.Sqrt(ax * ax + ay * ay);
                    if (al > 1e-6d)
                    {
                        double ux = ax / al, uy = ay / al;
                        var head = new[]
                        {
                            pTip,
                            new PointF(pTip.X - (float)(ux * 6d - uy * 3d), pTip.Y - (float)(uy * 6d + ux * 3d)),
                            new PointF(pTip.X - (float)(ux * 6d + uy * 3d), pTip.Y - (float)(uy * 6d - ux * 3d))
                        };
                        g.FillPolygon(GetBrush(Color.FromArgb(240, 255, 206, 134)), head);
                    }
                }

                DrawDiamond(g, pCur, 6.2f, Color.FromArgb(255, 255, 238, 202), Color.FromArgb(255, 30, 16, 6));
                g.DrawEllipse(GetPen(Color.FromArgb(235, 255, 146, 76), 1.8f), pCur.X - 10f, pCur.Y - 10f, 20f, 20f);
            }

            // Labels (kept short; numbers are in the state panel below).
            DrawTag(g, fontSmall, "MECO 1 · 14:39:25", pIns.X + 10f, pIns.Y - 22f,
                Color.FromArgb(255, 170, 232, 255), Color.FromArgb(160, 80, 180, 220), w, h);
            DrawTag(g, fontSmall, "MES 2 · 15:22:14", pMan.X - 96f, pMan.Y + 10f,
                Color.FromArgb(255, 255, 214, 132), Color.FromArgb(160, 220, 170, 80), w, h);

            // HUD text.
            g.DrawString("ПАРКОВОЧНАЯ ОРБИТА «ВОЯДЖЕРА-2» · ВИД СВЕРХУ НА ПЛОСКОСТЬ ОРБИТЫ", fontSmall,
                GetBrush(Color.FromArgb(127, 158, 152)), 10f, 7f);
            g.DrawString(ClockText(inWindow ? currentSeconds : t, true), fontDate,
                GetBrush(Color.FromArgb(238, 251, 246)), 10f, 21f);
            string sub = "MECO 1 + " + FormatMinutes(t - tIns) + " · до MES 2 " + FormatMinutes(Math.Max(0d, tMan - t))
                + " · " + (frac * 100d).ToString("F1", CultureInfo.InvariantCulture) + "% дуги ("
                + (frac * meta.arcDegrees).ToString("F1", CultureInfo.InvariantCulture) + "°)";
            g.DrawString(sub, fontTiny, GetBrush(Color.FromArgb(127, 158, 152)), 12f, 45f);
            if (!inWindow)
            {
                g.DrawString("Текущее время вне окна орбиты; показана ближайшая граница.", fontTiny,
                    GetBrush(Color.FromArgb(235, 255, 170, 110)), 12f, 60f);
            }

            string foot1 = "Земля и орбита в масштабе: R⊕ = 6378,137 км; r = 6544,817 км; h = 166,68 км (90 мор. миль).";
            string foot2 = "Оранжевая — пройденный участок, тёмная — до манёвра; стрелка — скорость; деления — каждые 5 мин.";
            SizeF fsz = g.MeasureString(foot2, fontTiny);
            float footY = h - fsz.Height * 2f - 8f;
            g.DrawString(foot1, fontTiny, GetBrush(Color.FromArgb(118, 146, 154)), 10f, footY);
            g.DrawString(foot2, fontTiny, GetBrush(Color.FromArgb(118, 146, 154)), 10f, footY + fsz.Height + 1f);
            g.DrawString("Земля", fontSmall, GetBrush(Color.FromArgb(190, 215, 240)), cx - 16f, cy + earthR * 0.45f);
        }

        private static void DrawLandPatch(Graphics g, float cx, float cy, float earthR, float ox, float oy, float rx, float ry, float angleDeg)
        {
            using (var path = new GraphicsPath())
            {
                float x = cx + ox * earthR;
                float y = cy + oy * earthR;
                float w = rx * earthR * 2f;
                float h = ry * earthR * 2f;
                path.AddEllipse(x - w * 0.5f, y - h * 0.5f, w, h);
                using (var m = new Matrix())
                {
                    m.RotateAt(angleDeg, new PointF(x, y));
                    path.Transform(m);
                }

                using (var b = new SolidBrush(Color.FromArgb(210, 66, 122, 92)))
                    g.FillPath(b, path);
            }
        }

        private static void DrawDiamond(Graphics g, PointF p, float r, Color fill, Color outline)
        {
            var pts = new[]
            {
                new PointF(p.X, p.Y - r), new PointF(p.X + r, p.Y),
                new PointF(p.X, p.Y + r), new PointF(p.X - r, p.Y)
            };
            using (var b = new SolidBrush(fill))
            using (var pen = new Pen(outline, 1.1f))
            {
                g.FillPolygon(b, pts);
                g.DrawPolygon(pen, pts);
            }
        }

        private string ClockText(double seconds, bool full)
        {
            if (clock == null) return "";
            string s = clock.FormatUtc(seconds, full);
            return full ? s : s.Substring(0, Math.Min(s.Length, 8));
        }

        private static string FormatMinutes(double seconds)
        {
            bool neg = seconds < 0d;
            long total = (long)Math.Round(Math.Abs(seconds));
            long m = total / 60;
            long s = total % 60;
            return (neg ? "-" : "") + m.ToString("00", CultureInfo.InvariantCulture) + ":" + s.ToString("00", CultureInfo.InvariantCulture);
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
