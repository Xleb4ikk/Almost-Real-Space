using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace GravityStand.Win
{
    internal sealed class ComparisonSeries
    {
        public string Name;
        public Color Color;
        public double[] ValuesKm;
    }

    /// <summary>Simple log-scale error-vs-time plot (GDI+) for model vs NASA reference epochs.</summary>
    internal sealed class ComparisonPlot : Control
    {
        public event Action<double> EpochPicked;

        private double spanSeconds = 1d;
        private double currentSeconds;
        private double[] epochSeconds = new double[0];
        private readonly List<ComparisonSeries> series = new List<ComparisonSeries>();
        private readonly Font font = new Font("Segoe UI", 8f);
        private readonly Font fontSmall = new Font("Segoe UI", 7.5f);
        private readonly Font fontTitle = new Font("Segoe UI", 8.5f, FontStyle.Bold);

        public ComparisonPlot()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);
            BackColor = SystemColors.Window;
        }

        public void SetData(double totalSpanSeconds, double current, double[] epochs, List<ComparisonSeries> seriesList)
        {
            spanSeconds = Math.Max(1d, totalSpanSeconds);
            currentSeconds = current;
            epochSeconds = epochs ?? new double[0];
            series.Clear();
            if (seriesList != null) series.AddRange(seriesList);
            Invalidate();
        }

        public void SetCurrent(double current)
        {
            currentSeconds = current;
            Invalidate();
        }

        private RectangleF PlotRect => new RectangleF(64f, 24f, Math.Max(10f, ClientSize.Width - 64f - 14f), Math.Max(10f, ClientSize.Height - 24f - 32f));

        private float XOf(double t, RectangleF r)
        {
            return (float)(r.Left + Math.Max(0d, Math.Min(1d, t / spanSeconds)) * r.Width);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(SystemColors.Window);
            RectangleF r = PlotRect;
            if (r.Width < 20f || r.Height < 20f) return;

            if (series.Count == 0 || epochSeconds.Length == 0)
            {
                var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString("Нет эпох NASA в загруженном интервале", font, Brushes.Gray, new RectangleF(0, 0, ClientSize.Width, ClientSize.Height), sf);
                return;
            }

            // Collect positive values, clamp at 1 cm (log floor).
            const double floorKm = 1e-5;
            double minV = double.PositiveInfinity, maxV = 0d;
            for (int s = 0; s < series.Count; s++)
            {
                double[] v = series[s].ValuesKm;
                for (int i = 0; i < v.Length; i++)
                {
                    double x = double.IsNaN(v[i]) ? floorKm : Math.Max(floorKm, v[i]);
                    if (x < minV) minV = x;
                    if (x > maxV) maxV = x;
                }
            }

            if (!(maxV > 0d)) { maxV = 1d; minV = 1e-3d; }
            double yLo = Math.Floor(Math.Log10(minV));
            double yHi = Math.Ceiling(Math.Log10(maxV));
            if (yHi <= yLo) yHi = yLo + 1d;
            if (yHi - yLo > 12d) yLo = yHi - 12d;

            // Plot background / border
            g.FillRectangle(Brushes.WhiteSmoke, r);
            using (var border = new Pen(Color.Gray))
            {
                g.DrawRectangle(border, r.X, r.Y, r.Width, r.Height);
            }

            // Y grid & labels (log10 km)
            int stepDec = (yHi - yLo) > 8d ? 2 : 1;
            using (var gridPen = new Pen(Color.FromArgb(228, 228, 228)))
            using (var axisBrush = new SolidBrush(Color.FromArgb(60, 60, 60)))
            {
                for (double d = yLo; d <= yHi + 1e-9; d += stepDec)
                {
                    float y = (float)(r.Bottom - (d - yLo) / (yHi - yLo) * r.Height);
                    g.DrawLine(gridPen, r.Left, y, r.Right, y);
                    string lab = DecadeLabel(d);
                    SizeF sz = g.MeasureString(lab, fontSmall);
                    g.DrawString(lab, fontSmall, axisBrush, r.Left - sz.Width - 5f, y - sz.Height / 2f);
                }

                // X grid & labels (years from epoch)
                double spanYears = spanSeconds / (365.25d * 86400d);
                double stepY = NiceStep(spanYears / 6d);
                for (double yr = 0d; yr <= spanYears + 1e-9; yr += stepY)
                {
                    float x = (float)(r.Left + yr / spanYears * r.Width);
                    g.DrawLine(gridPen, x, r.Top, x, r.Bottom);
                    string lab = yr.ToString(spanYears < 5d ? "0.0" : "0.#");
                    SizeF sz = g.MeasureString(lab, fontSmall);
                    g.DrawString(lab, fontSmall, axisBrush, x - sz.Width / 2f, r.Bottom + 3f);
                }

                string xTitle = "лет от эпохи 20.08.1976";
                SizeF xt = g.MeasureString(xTitle, fontSmall);
                g.DrawString(xTitle, fontSmall, axisBrush, r.Right - xt.Width, r.Bottom + 15f);
                g.DrawString("ошибка (лог. шкала)", fontSmall, axisBrush, 4f, 4f);
            }

            // Series lines
            for (int s = 0; s < series.Count; s++)
            {
                ComparisonSeries ser = series[s];
                double[] v = ser.ValuesKm;
                if (v == null || v.Length == 0) continue;
                var pts = new List<PointF>();
                for (int i = 0; i < epochSeconds.Length && i < v.Length; i++)
                {
                    double val = double.IsNaN(v[i]) ? floorKm : Math.Max(floorKm, v[i]);
                    float x = XOf(epochSeconds[i], r);
                    float y = (float)(r.Bottom - (Math.Log10(val) - yLo) / (yHi - yLo) * r.Height);
                    pts.Add(new PointF(x, y));
                }

                using (var pen = new Pen(ser.Color, 1.6f))
                using (var brush = new SolidBrush(ser.Color))
                {
                    if (pts.Count >= 2) g.DrawLines(pen, pts.ToArray());
                    for (int k = 0; k < pts.Count; k++)
                    {
                        g.FillEllipse(brush, pts[k].X - 2.5f, pts[k].Y - 2.5f, 5f, 5f);
                    }
                }
            }

            // Current scrubber marker
            if (currentSeconds >= 0d && currentSeconds <= spanSeconds)
            {
                float cx = XOf(currentSeconds, r);
                using (var curPen = new Pen(Color.FromArgb(200, 40, 40)) { DashStyle = DashStyle.Dash, Width = 1.2f })
                {
                    g.DrawLine(curPen, cx, r.Top, cx, r.Bottom);
                }

                g.DrawString("сейчас", fontSmall, Brushes.Firebrick, Math.Min(cx + 3f, r.Right - 34f), r.Top + 2f);
            }

            // Legend upper right
            float lx = r.Right - 8f;
            float ly = r.Top + 4f;
            for (int s = series.Count - 1; s >= 0; s--)
            {
                ComparisonSeries ser = series[s];
                SizeF sz = g.MeasureString(ser.Name, fontSmall);
                lx -= sz.Width;
                using (var b = new SolidBrush(Color.FromArgb(230, 255, 255, 255)))
                {
                    g.FillRectangle(b, lx - 22f, ly - 1f, sz.Width + 24f, sz.Height + 1f);
                }

                using (var pen = new Pen(ser.Color, 2f))
                {
                    g.DrawLine(pen, lx - 19f, ly + sz.Height / 2f, lx - 5f, ly + sz.Height / 2f);
                }

                g.DrawString(ser.Name, fontSmall, Brushes.Black, lx, ly);
                ly += sz.Height + 2f;
            }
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

        private static string DecadeLabel(double log10Km)
        {
            // log10(km): 0 = 1 km, -3 = 1 m
            double e = Math.Round(log10Km);
            if (Math.Abs(e) < 1e-9) return "1 км";
            if (e == -1) return "100 м";
            if (e == -2) return "10 м";
            if (e == -3) return "1 м";
            if (e == -4) return "100 мм";
            if (e == -5) return "10 мм";
            if (e < 0) return "10^" + e.ToString("0") + " км";
            return "10^" + e.ToString("0") + " км";
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left || epochSeconds.Length == 0) return;
            RectangleF r = PlotRect;
            if (!r.Contains(e.Location)) return;
            double t = (e.X - r.Left) / r.Width * spanSeconds;
            double best = epochSeconds[0];
            double bestD = Math.Abs(best - t);
            for (int i = 1; i < epochSeconds.Length; i++)
            {
                double d = Math.Abs(epochSeconds[i] - t);
                if (d < bestD)
                {
                    bestD = d;
                    best = epochSeconds[i];
                }
            }

            EpochPicked?.Invoke(best);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                font.Dispose();
                fontSmall.Dispose();
                fontTitle.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
