using UnityEngine;
using UnityEngine.UIElements;

namespace Galilego.Tablet
{
    /// <summary>
    /// Rate-slider control: a flat fader rail with a rounded active fill, a centre tick and a
    /// lozenge grip (the macOS slider proportion, not a web range input). All behaviour is in
    /// <see cref="RateSlider"/>; this element only feeds it pointer positions and draws it.
    /// The owner calls <see cref="Model"/>.Tick(dt) every frame and <see cref="Sync"/> to repaint.
    /// </summary>
    [UxmlElement]
    public partial class RateSliderElement : VisualElement
    {
        // Same tokens as NavTablet.uss: neutral rail, ice fill, light lozenge on a dark collar.
        private static readonly Color TrackColor = new Color32(30, 37, 47, 255);
        private static readonly Color FillColor = new Color32(103, 199, 220, 255);
        private static readonly Color TickColor = new Color32(116, 127, 140, 255);
        private static readonly Color ThumbColor = new Color32(236, 239, 243, 255);
        private static readonly Color ThumbActive = new Color32(155, 224, 238, 255);
        private static readonly Color ThumbRing = new Color32(12, 16, 22, 255);

        private const float GripWidth = 9f;
        private const float GripHeight = 14f;
        private const float CollarWidth = 13f;
        private const float CollarHeight = 18f;

        /// <summary>Logic object. Replace it to bind the element to an existing slider (e.g. NavState.ForecastSlider).</summary>
        public RateSlider Model { get; set; } = new RateSlider();

        private float lastDeviation = float.NaN;
        private bool lastDragging;

        public RateSliderElement()
        {
            AddToClassList("rs");
            generateVisualContent += Draw;
            RegisterCallback<PointerDownEvent>(OnDown);
            RegisterCallback<PointerMoveEvent>(OnMove);
            RegisterCallback<PointerUpEvent>(OnUp);
            RegisterCallback<PointerCaptureOutEvent>(OnCaptureOut);
        }

        /// <summary>Repaints only when the thumb moved or the drag state changed.</summary>
        public void Sync()
        {
            if (Mathf.Approximately(lastDeviation, Model.Deviation) && lastDragging == Model.Dragging) { return; }
            lastDeviation = Model.Deviation;
            lastDragging = Model.Dragging;
            MarkDirtyRepaint();
        }

        private float Pos01(Vector2 local)
        {
            float w = resolvedStyle.width;
            return w > 1f ? Mathf.Clamp01(local.x / w) : 0.5f;
        }

        private void OnDown(PointerDownEvent e)
        {
            if (e.button != 0) { return; }
            this.CapturePointer(e.pointerId);
            Model.Press(Pos01(e.localPosition));
            Sync();
            e.StopPropagation();
        }

        private void OnMove(PointerMoveEvent e)
        {
            if (!this.HasPointerCapture(e.pointerId)) { return; }
            Model.Drag(Pos01(e.localPosition));
            Sync();
        }

        private void OnUp(PointerUpEvent e)
        {
            if (this.HasPointerCapture(e.pointerId)) { this.ReleasePointer(e.pointerId); }
            Model.Release();
            Sync();
        }

        private void OnCaptureOut(PointerCaptureOutEvent e)
        {
            Model.Release();
            Sync();
        }

        private void Draw(MeshGenerationContext ctx)
        {
            float w = contentRect.width;
            float h = contentRect.height;
            if (w < 24f || h < 10f) { return; }

            Painter2D p = ctx.painter2D;
            float cy = h * 0.5f;
            float x0 = (GripWidth * 0.5f) + 3f;
            float x1 = w - x0;
            float xm = (x0 + x1) * 0.5f;
            float tx = Mathf.Lerp(x0, x1, Model.ThumbPos01);

            // Rail and fill: equal thickness, round caps. A 3 px rail reads as a fader, not a hairline.
            p.lineCap = LineCap.Round;
            p.lineWidth = 3f;
            p.strokeColor = TrackColor;
            p.BeginPath();
            p.MoveTo(new Vector2(x0, cy));
            p.LineTo(new Vector2(x1, cy));
            p.Stroke();

            if (Mathf.Abs(tx - xm) > 0.5f)
            {
                p.strokeColor = FillColor;
                p.BeginPath();
                p.MoveTo(new Vector2(xm, cy));
                p.LineTo(new Vector2(tx, cy));
                p.Stroke();
            }

            // Centre of the bipolar range.
            p.lineCap = LineCap.Butt;
            p.lineWidth = 1f;
            p.strokeColor = TickColor;
            p.BeginPath();
            p.MoveTo(new Vector2(xm, cy - 4f));
            p.LineTo(new Vector2(xm, cy + 4f));
            p.Stroke();

            // A lozenge on a dark collar: the collar separates it from the rail, the grip line
            // gives the eye a texture to catch when it is dragged.
            RoundRect(p, tx - (CollarWidth * 0.5f), cy - (CollarHeight * 0.5f), CollarWidth, CollarHeight, CollarWidth * 0.5f, ThumbRing);
            RoundRect(p, tx - (GripWidth * 0.5f), cy - (GripHeight * 0.5f), GripWidth, GripHeight, GripWidth * 0.5f,
                Model.Dragging ? ThumbActive : ThumbColor);

            p.lineWidth = 1f;
            p.strokeColor = TrackColor;
            p.BeginPath();
            p.MoveTo(new Vector2(tx, cy - 3f));
            p.LineTo(new Vector2(tx, cy + 3f));
            p.Stroke();
        }

        private static void RoundRect(Painter2D p, float x, float y, float w, float h, float r, Color color)
        {
            float right = x + w;
            float bottom = y + h;
            p.fillColor = color;
            p.BeginPath();
            p.MoveTo(new Vector2(x + r, y));
            p.LineTo(new Vector2(right - r, y));
            p.Arc(new Vector2(right - r, y + r), r, Angle.Degrees(270f), Angle.Degrees(360f));
            p.LineTo(new Vector2(right, bottom - r));
            p.Arc(new Vector2(right - r, bottom - r), r, Angle.Degrees(0f), Angle.Degrees(90f));
            p.LineTo(new Vector2(x + r, bottom));
            p.Arc(new Vector2(x + r, bottom - r), r, Angle.Degrees(90f), Angle.Degrees(180f));
            p.LineTo(new Vector2(x, y + r));
            p.Arc(new Vector2(x + r, y + r), r, Angle.Degrees(180f), Angle.Degrees(270f));
            p.ClosePath();
            p.Fill();
        }
    }
}
