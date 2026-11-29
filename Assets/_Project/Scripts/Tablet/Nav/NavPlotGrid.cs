using UnityEngine;
using UnityEngine.UIElements;

namespace Galilego.Tablet
{
    /// <summary>
    /// The plotting sheet behind the orbit map: a polar graticule (distance rings and
    /// eight spokes) plus edge ticks every 32 px. It is screen-space UI, not bitmap, so
    /// the hairlines stay one device pixel at any panel scale. Very low alpha: it must
    /// support the trails without competing with them.
    /// </summary>
    [UxmlElement]
    public partial class NavPlotGrid : VisualElement
    {
        public NavPlotGrid()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
            RegisterCallback<GeometryChangedEvent>(_ => MarkDirtyRepaint());
        }

        private void Draw(MeshGenerationContext ctx)
        {
            float w = contentRect.width;
            float h = contentRect.height;
            if (w < 80f || h < 80f)
            {
                return;
            }

            Painter2D p = ctx.painter2D;
            var center = new Vector2(w * 0.5f, h * 0.5f);
            float radius = Mathf.Min(w, h) * 0.5f - 10f;
            if (radius < 20f)
            {
                return;
            }

            p.lineWidth = 1f;
            p.strokeColor = NavTheme.Grid;

            // Distance rings: four steps, the outer one almost touches the bezel.
            for (int i = 1; i <= 4; i++)
            {
                p.BeginPath();
                p.Arc(center, radius * (i / 4f), Angle.Degrees(0f), Angle.Degrees(360f));
                p.Stroke();
            }

            // Eight spokes; the graticule is a bearing/distance reference, not the frame.
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI * 0.25f;
                var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                p.BeginPath();
                p.MoveTo(center + (dir * radius * 0.12f));
                p.LineTo(center + (dir * radius));
                p.Stroke();
            }

            // Edge ticks: a calibrated screen, same pitch as the corner marks.
            p.strokeColor = NavTheme.GridTick;
            const float Step = 32f;
            const float Tick = 5f;
            for (float x = Step; x < w - 8f; x += Step)
            {
                p.BeginPath();
                p.MoveTo(new Vector2(x, 0f));
                p.LineTo(new Vector2(x, Tick));
                p.Stroke();
                p.BeginPath();
                p.MoveTo(new Vector2(x, h));
                p.LineTo(new Vector2(x, h - Tick));
                p.Stroke();
            }

            for (float y = Step; y < h - 8f; y += Step)
            {
                p.BeginPath();
                p.MoveTo(new Vector2(0f, y));
                p.LineTo(new Vector2(Tick, y));
                p.Stroke();
                p.BeginPath();
                p.MoveTo(new Vector2(w, y));
                p.LineTo(new Vector2(w - Tick, y));
                p.Stroke();
            }
        }
    }
}
