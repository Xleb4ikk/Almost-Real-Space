using UnityEngine;
using UnityEngine.UIElements;

namespace Galilego.Tablet
{
    /// <summary>
    /// The six-dot grip on a floating window's title bar: the one affordance that says
    /// "this bar is the handle". Drawn with Painter2D and tinted by the inherited USS
    /// <c>color</c>, so the active window's grip brightens with the rest of its chrome.
    /// </summary>
    [UxmlElement]
    public partial class NavWindowGrip : VisualElement
    {
        public NavWindowGrip()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
            RegisterCallback<GeometryChangedEvent>(_ => MarkDirtyRepaint());
        }

        private void Draw(MeshGenerationContext ctx)
        {
            float w = contentRect.width;
            float h = contentRect.height;
            if (w < 6f || h < 8f) { return; }

            Color tint = resolvedStyle.color;
            if (tint.a < 0.02f) { tint = NavTheme.Dim; }

            Painter2D p = ctx.painter2D;
            p.fillColor = tint;

            float radius = Mathf.Max(0.9f, Mathf.Min(w, h) * 0.085f);
            float stepX = w * 0.34f;
            float stepY = h * 0.29f;
            for (int column = 0; column < 2; column++)
            {
                for (int row = 0; row < 3; row++)
                {
                    var center = new Vector2(
                        (w * 0.5f) + ((column - 0.5f) * stepX),
                        (h * 0.5f) + ((row - 1f) * stepY));
                    p.BeginPath();
                    p.Arc(center, radius, Angle.Degrees(0f), Angle.Degrees(360f));
                    p.Fill();
                }
            }
        }
    }

    /// <summary>
    /// The resize corner of a floating window: three diagonal strokes in the bottom-right
    /// corner, the same Painter2D treatment as the title-bar grip. It is a visual cue only;
    /// the pointer hit zone is the window edge itself (see NavTabletView's resize handlers).
    /// </summary>
    [UxmlElement]
    public partial class NavResizeGrip : VisualElement
    {
        public NavResizeGrip()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
            RegisterCallback<GeometryChangedEvent>(_ => MarkDirtyRepaint());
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
            p.fillColor = tint;
            p.lineWidth = 1f;
            p.lineCap = LineCap.Round;

            // Strokes follow the grip box, so the compact corner keeps all three.
            float step = Mathf.Max(2f, (Mathf.Min(w, h) - 6f) * 0.5f);
            for (int i = 0; i < 3; i++)
            {
                float offset = 2f + (i * step);
                p.BeginPath();
                p.MoveTo(new Vector2(offset, h - 2f));
                p.LineTo(new Vector2(w - 2f, offset));
                p.Stroke();
            }
        }
    }
}
