using UnityEngine;
using UnityEngine.UIElements;

namespace Galilego.Tablet
{
    /// <summary>
    /// The maximize / restore mark on a window's title bar: one square (maximize) or two overlapping
    /// squares (restore). Painter2D lines tinted by the inherited USS <c>color</c>, like the grip and
    /// the rail icons, so it follows the key's hover state. A button repaints it on hover/press.
    /// </summary>
    [UxmlElement]
    public partial class NavWinGlyph : VisualElement
    {
        private bool restore;

        public NavWinGlyph()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
            RegisterCallback<GeometryChangedEvent>(_ => MarkDirtyRepaint());
        }

        /// <summary>false: a single square (the window can be maximized). true: two squares (it can be restored).</summary>
        public bool Restore
        {
            get { return restore; }
            set
            {
                if (restore == value) { return; }
                restore = value;
                MarkDirtyRepaint();
            }
        }

        private void Draw(MeshGenerationContext ctx)
        {
            float w = contentRect.width;
            float h = contentRect.height;
            if (w < 6f || h < 6f) { return; }

            Color tint = resolvedStyle.color;
            if (tint.a < 0.02f) { tint = NavTheme.Dim; }

            Painter2D p = ctx.painter2D;
            p.strokeColor = tint;
            p.lineWidth = 1.2f;
            p.lineJoin = LineJoin.Miter;

            float size = Mathf.Min(w, h) - 2f;
            float x0 = Mathf.Round((w - size) * 0.5f) + 0.5f;
            float y0 = Mathf.Round((h - size) * 0.5f) + 0.5f;

            if (!restore)
            {
                Square(p, x0, y0, size, size);
                return;
            }

            // Back square (top-right) is only drawn where the front one does not cover it.
            float s = size - 3f;
            float d = size - s;
            p.BeginPath();
            p.MoveTo(new Vector2(x0 + d, y0 + d));
            p.LineTo(new Vector2(x0 + d, y0));
            p.LineTo(new Vector2(x0 + size, y0));
            p.LineTo(new Vector2(x0 + size, y0 + s));
            p.LineTo(new Vector2(x0 + s, y0 + s));
            p.Stroke();
            Square(p, x0, y0 + d, s, s);
        }

        private static void Square(Painter2D p, float x, float y, float w, float h)
        {
            p.BeginPath();
            p.MoveTo(new Vector2(x, y));
            p.LineTo(new Vector2(x + w, y));
            p.LineTo(new Vector2(x + w, y + h));
            p.LineTo(new Vector2(x, y + h));
            p.ClosePath();
            p.Stroke();
        }
    }
}
