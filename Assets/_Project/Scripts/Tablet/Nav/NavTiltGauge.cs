using UnityEngine;
using UnityEngine.UIElements;

namespace Galilego.Tablet
{
    /// <summary>
    /// Elevation gauge of the map turntable: a semicircular scale from horizontal (left)
    /// to straight down (right) with a needle. The text readout stays next to it, so the
    /// gauge is reinforcement, not the only carrier of the angle.
    /// </summary>
    [UxmlElement]
    public partial class NavTiltGauge : VisualElement
    {
        private float angle;

        /// <summary>Turntable elevation in degrees, 0 (horizontal) to 90 (straight down).</summary>
        public float TiltDegrees
        {
            get { return angle; }
            set
            {
                float next = Mathf.Clamp(value, 0f, 90f);
                if (Mathf.Approximately(next, angle)) { return; }
                angle = next;
                MarkDirtyRepaint();
            }
        }

        public NavTiltGauge()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
            RegisterCallback<GeometryChangedEvent>(_ => MarkDirtyRepaint());
        }

        private void Draw(MeshGenerationContext ctx)
        {
            float w = contentRect.width;
            float h = contentRect.height;
            if (w < 32f || h < 24f)
            {
                return;
            }

            Painter2D p = ctx.painter2D;
            var center = new Vector2(w * 0.5f, h - 3f);
            float radius = Mathf.Min((w * 0.5f) - 4f, h - 8f);
            if (radius < 10f)
            {
                return;
            }

            // The arc and its six ticks: 0, 15, ... 90 degrees.
            p.lineWidth = 1f;
            p.strokeColor = NavTheme.LineHi;
            Arc(p, center, radius, 180f, 360f, 24);

            p.strokeColor = NavTheme.Dim;
            for (int i = 0; i <= 6; i++)
            {
                float a = Mathf.Deg2Rad * (180f + (i * 15f));
                var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                p.BeginPath();
                p.MoveTo(center + (dir * (radius - 3f)));
                p.LineTo(center + (dir * radius));
                p.Stroke();
            }

            // The needle is the only lit part.
            float na = Mathf.Deg2Rad * (180f + angle);
            var nd = new Vector2(Mathf.Cos(na), Mathf.Sin(na));
            p.strokeColor = NavTheme.Main;
            p.lineWidth = 2f;
            p.BeginPath();
            p.MoveTo(center);
            p.LineTo(center + (nd * (radius - 6f)));
            p.Stroke();

            p.fillColor = NavTheme.Main;
            p.BeginPath();
            p.Arc(center, 2.2f, Angle.Degrees(0f), Angle.Degrees(360f));
            p.Fill();
        }

        private static void Arc(Painter2D p, Vector2 center, float radius, float fromDeg, float toDeg, int segments)
        {
            p.BeginPath();
            for (int i = 0; i <= segments; i++)
            {
                float a = Mathf.Deg2Rad * Mathf.Lerp(fromDeg, toDeg, i / (float)segments);
                var point = center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius;
                if (i == 0) { p.MoveTo(point); }
                else { p.LineTo(point); }
            }

            p.Stroke();
        }
    }
}
