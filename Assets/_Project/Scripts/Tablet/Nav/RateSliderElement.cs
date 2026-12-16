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
        // Те же токены, что в NavTheme: ячейки-«деления», курсор-штрих.
        private static readonly Color TrackColor = NavTheme.LineHi;
        private static readonly Color FillColor = NavTheme.Main;
        private static readonly Color TickColor = NavTheme.Dim;
        private static readonly Color ThumbColor = NavTheme.Bright;
        private static readonly Color ThumbActive = NavTheme.Main;
        private static readonly Color ThumbRing = NavTheme.PanelBg;

        private const float CellW = 5f;
        private const float CellGap = 2f;
        private const float CellH = 8f;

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
            float x0 = 5f;
            float x1 = w - 5f;

            // Нечётное число ячеек: средняя — ноль двусторонней шкалы.
            int cells = Mathf.Max(5, Mathf.FloorToInt(((x1 - x0) + CellGap) / (CellW + CellGap)));
            if ((cells & 1) == 0) { cells--; }
            float span = (cells * CellW) + ((cells - 1) * CellGap);
            float left = x0 + (((x1 - x0) - span) * 0.5f);
            float first = left + (CellW * 0.5f);
            float last = left + span - (CellW * 0.5f);
            float mid = (first + last) * 0.5f;
            float tx = Mathf.Lerp(first, last, Model.ThumbPos01);
            float lo = Mathf.Min(mid, tx) - 0.5f;
            float hi = Mathf.Max(mid, tx) + 0.5f;
            bool active = Mathf.Abs(tx - mid) > 0.5f;

            for (int i = 0; i < cells; i++)
            {
                float cx = Mathf.Lerp(first, last, i / (float)(cells - 1));
                bool centre = i == cells / 2;
                bool filled = active && cx >= lo && cx <= hi;
                float height = centre ? CellH + 4f : CellH;
                FillRect(p, cx - (CellW * 0.5f), cy - (height * 0.5f), CellW, height,
                    filled ? FillColor : (centre ? TickColor : TrackColor));
            }

            // Курсор: тёмная подложка и светлый штрих.
            FillRect(p, tx - 4f, cy - 9f, 8f, 18f, ThumbRing);
            FillRect(p, tx - 1.5f, cy - 8f, 3f, 16f, Model.Dragging ? ThumbActive : ThumbColor);
        }

        private static void FillRect(Painter2D p, float x, float y, float w, float h, Color color)
        {
            p.fillColor = color;
            p.BeginPath();
            p.MoveTo(new Vector2(x, y));
            p.LineTo(new Vector2(x + w, y));
            p.LineTo(new Vector2(x + w, y + h));
            p.LineTo(new Vector2(x, y + h));
            p.ClosePath();
            p.Fill();
        }
    }
}
