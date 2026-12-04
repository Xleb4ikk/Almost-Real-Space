using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Galilego.Tablet
{
    /// <summary>
    /// Absolute time scrubber for the route window: a flat rail with a lozenge grip and a tick for
    /// every burn node. Unlike the map's rate sliders (which recentre), this one is absolute: the thumb
    /// stays where the player put it, because it selects a moment of the flight, not a speed.
    /// </summary>
    [UxmlElement]
    public partial class NavScrub : VisualElement
    {
        private double min;
        private double max = 1d;
        private double value;
        private bool dragging;
        private int dragPointer = -1;
        private bool enabled = true;

        private readonly List<double> ticks = new List<double>();
        private readonly List<bool> tickBold = new List<bool>();

        public event Action<double> ValueChanged;

        public NavScrub()
        {
            focusable = true;
            pickingMode = PickingMode.Position;
            generateVisualContent += Draw;
            RegisterCallback<GeometryChangedEvent>(_ => MarkDirtyRepaint());
            RegisterCallback<PointerDownEvent>(OnPointerDown);
            RegisterCallback<PointerMoveEvent>(OnPointerMove);
            RegisterCallback<PointerUpEvent>(OnPointerUp);
            RegisterCallback<PointerCaptureOutEvent>(_ => EndDrag());
            RegisterCallback<KeyDownEvent>(OnKeyDown);
            RegisterCallback<FocusInEvent>(_ => MarkDirtyRepaint());
            RegisterCallback<FocusOutEvent>(_ => MarkDirtyRepaint());
        }

        public double Min { get { return min; } }
        public double Max { get { return max; } }

        public double Value
        {
            get { return value; }
            set
            {
                double clamped = Clamp(value);
                if (Math.Abs(clamped - this.value) < 1e-9d) { return; }
                this.value = clamped;
                MarkDirtyRepaint();
            }
        }

        public bool Enabled
        {
            get { return enabled; }
            set
            {
                if (enabled == value) { return; }
                enabled = value;
                pickingMode = value ? PickingMode.Position : PickingMode.Ignore;
                MarkDirtyRepaint();
            }
        }

        public void SetRange(double low, double high)
        {
            min = Math.Min(low, high);
            max = Math.Max(low, high);
            if (max - min < 1e-6d) { max = min + 1e-6d; }
            value = Clamp(value);
            MarkDirtyRepaint();
        }

        /// <summary>Absolute node times in the same units as Min…Max. Bold ticks are the selected node.</summary>
        public void SetTicks(List<double> times, int selected = -1)
        {
            ticks.Clear();
            tickBold.Clear();
            if (times != null)
            {
                for (int i = 0; i < times.Count; i++)
                {
                    if (times[i] < min - 1e-6d || times[i] > max + 1e-6d) { continue; }
                    ticks.Add(times[i]);
                    tickBold.Add(i == selected);
                }
            }

            MarkDirtyRepaint();
        }

        private double Clamp(double v)
        {
            if (!double.IsFinite(v)) { return min; }
            return Math.Max(min, Math.Min(max, v));
        }

        // ------------------------------------------------------------------ input

        private void OnPointerDown(PointerDownEvent e)
        {
            if (!enabled || e.button != 0) { return; }
            Focus();
            dragging = true;
            dragPointer = e.pointerId;
            this.CapturePointer(e.pointerId);
            SetFromPointer(e.localPosition.x, true);
            e.StopPropagation();
        }

        private void OnPointerMove(PointerMoveEvent e)
        {
            if (!dragging || e.pointerId != dragPointer) { return; }
            SetFromPointer(e.localPosition.x, false);
            e.StopPropagation();
        }

        private void OnPointerUp(PointerUpEvent e)
        {
            if (!dragging || e.pointerId != dragPointer) { return; }
            EndDrag();
            e.StopPropagation();
        }

        private void EndDrag()
        {
            if (dragPointer >= 0 && this.HasPointerCapture(dragPointer)) { this.ReleasePointer(dragPointer); }
            dragging = false;
            dragPointer = -1;
        }

        private void OnKeyDown(KeyDownEvent e)
        {
            if (!enabled) { return; }
            double step = Math.Max(1d, (max - min) / 200d);
            if (e.keyCode == KeyCode.LeftArrow) { Change(value - step); }
            else if (e.keyCode == KeyCode.RightArrow) { Change(value + step); }
            else if (e.keyCode == KeyCode.Home) { Change(min); }
            else if (e.keyCode == KeyCode.End) { Change(max); }
            else { return; }
            e.StopPropagation();
        }

        private void SetFromPointer(float x, bool allowSnap)
        {
            const float pad = 8f;
            float width = Mathf.Max(1f, contentRect.width - (pad * 2f));
            double t = min + (Math.Max(0f, Math.Min(width, x - pad)) / width) * (max - min);

            if (allowSnap)
            {
                // A click within 6 px of a burn tick lands exactly on that burn.
                double span = Math.Max(1e-9d, max - min);
                double snap = span * 6d / width;
                for (int i = 0; i < ticks.Count; i++)
                {
                    if (Math.Abs(ticks[i] - t) <= snap) { t = ticks[i]; break; }
                }
            }

            Change(t);
        }

        private void Change(double t)
        {
            double clamped = Clamp(t);
            if (Math.Abs(clamped - value) < 1e-9d) { return; }
            value = clamped;
            MarkDirtyRepaint();
            if (ValueChanged != null) { ValueChanged(value); }
        }

        // ------------------------------------------------------------------ painting

        private void Draw(MeshGenerationContext ctx)
        {
            float width = contentRect.width;
            float height = contentRect.height;
            if (width < 16f || height < 8f) { return; }

            const float pad = 8f;
            float railWidth = width - (pad * 2f);
            float y = height * 0.58f;
            float angle = Mathf.Clamp01((float)((value - min) / Math.Max(1e-9d, max - min)));
            float x = pad + (railWidth * angle);

            Painter2D p = ctx.painter2D;
            p.lineCap = LineCap.Round;

            // Rail and the elapsed part.
            p.strokeColor = (Color)NavTheme.Line;
            p.lineWidth = 3f;
            p.BeginPath();
            p.MoveTo(new Vector2(pad, y));
            p.LineTo(new Vector2(pad + railWidth, y));
            p.Stroke();

            if (angle > 0f)
            {
                p.strokeColor = enabled ? (Color)NavTheme.Main : (Color)NavTheme.OrbitMid;
                p.lineWidth = 3f;
                p.BeginPath();
                p.MoveTo(new Vector2(pad, y));
                p.LineTo(new Vector2(x, y));
                p.Stroke();
            }

            // Burn ticks. The selected one is taller and lit.
            for (int i = 0; i < ticks.Count; i++)
            {
                float tx = pad + railWidth * (float)((ticks[i] - min) / Math.Max(1e-9d, max - min));
                bool bold = tickBold[i];
                p.strokeColor = bold ? (Color)NavTheme.Bright : (Color)NavTheme.Dim;
                p.lineWidth = bold ? 1.8f : 1.2f;
                p.BeginPath();
                p.MoveTo(new Vector2(tx, y - (bold ? 8f : 6f)));
                p.LineTo(new Vector2(tx, y - 3f));
                p.Stroke();
            }

            // Lozenge grip: a dark collar around a light capsule (the macOS fader proportion).
            if (enabled)
            {
                p.fillColor = (Color)NavTheme.PanelBg;
                p.strokeColor = (Color)NavTheme.Bg;
                p.lineWidth = 1f;
                Capsule(p, new Vector2(x, y), 15f, 22f);
                p.Fill();
                p.Stroke();

                p.fillColor = (Color)NavTheme.Bright;
                p.strokeColor = (Color)NavTheme.Main;
                p.lineWidth = 1f;
                Capsule(p, new Vector2(x, y), 9f, 16f);
                p.Fill();
                p.Stroke();
            }
            else
            {
                p.fillColor = (Color)NavTheme.LineHi;
                Capsule(p, new Vector2(x, y), 9f, 14f);
                p.Fill();
            }

            bool focused = focusController != null && focusController.focusedElement == this;
            if (focused)
            {
                p.strokeColor = (Color)NavTheme.Main;
                p.lineWidth = 1f;
                p.BeginPath();
                p.MoveTo(new Vector2(pad - 3f, y + 12f));
                p.LineTo(new Vector2(pad + railWidth + 3f, y + 12f));
                p.Stroke();
            }
        }

        /// <summary>Rounded rectangle with capsule ends, drawn as two arcs and two sides.</summary>
        private static void Capsule(Painter2D p, Vector2 center, float width, float height)
        {
            float halfW = width * 0.5f;
            float halfH = height * 0.5f;
            float r = Mathf.Min(halfW, 4.5f);
            float body = halfW - r;
            float top = center.y - halfH + r;
            float bottom = center.y + halfH - r;

            p.BeginPath();
            p.MoveTo(new Vector2(center.x - body, center.y - halfH));
            p.LineTo(new Vector2(center.x + body, center.y - halfH));
            p.Arc(new Vector2(center.x + body, top), r, Angle.Degrees(-90f), Angle.Degrees(0f));
            p.LineTo(new Vector2(center.x + halfW, bottom));
            p.Arc(new Vector2(center.x + body, bottom), r, Angle.Degrees(0f), Angle.Degrees(90f));
            p.LineTo(new Vector2(center.x - body, center.y + halfH));
            p.Arc(new Vector2(center.x - body, bottom), r, Angle.Degrees(90f), Angle.Degrees(180f));
            p.LineTo(new Vector2(center.x - halfW, top));
            p.Arc(new Vector2(center.x - body, top), r, Angle.Degrees(180f), Angle.Degrees(270f));
            p.ClosePath();
        }
    }
}
