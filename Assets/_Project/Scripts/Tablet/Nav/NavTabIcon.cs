using UnityEngine;
using UnityEngine.UIElements;

namespace Galilego.Tablet
{
    /// <summary>Glyphs of the navigation tablet's right-hand tab rail.</summary>
    public enum NavTabGlyph
    {
        /// <summary>A body, its orbit ring and a moon: the centre / reference-frame page.</summary>
        Bodies = 0,

        /// <summary>A route with a burn node on it: the maneuver plan.</summary>
        Plan = 1,

        /// <summary>A dashed transfer between two bodies: the window planner.</summary>
        Planner = 2,

        /// <summary>A system ring with a path and one node: the route / flight profile window.</summary>
        Route = 3,
    }

    /// <summary>
    /// A line icon engraved into a tab key. Drawn with Painter2D in a 24-unit box so the
    /// stroke stays one weight at any panel scale, and coloured by the inherited USS
    /// <c>color</c> — the key's hover / active classes do the state work, not the icon.
    /// </summary>
    [UxmlElement]
    public partial class NavTabIcon : VisualElement
    {
        private NavTabGlyph glyph;

        [UxmlAttribute]
        public NavTabGlyph Glyph
        {
            get { return glyph; }
            set
            {
                if (glyph == value) { return; }
                glyph = value;
                MarkDirtyRepaint();
            }
        }

        public NavTabIcon()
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

            float s = Mathf.Min(w, h) / 24f;
            float ox = (w - 24f * s) * 0.5f;
            float oy = (h - 24f * s) * 0.5f;

            // The key's USS color is inherited by the icon; that is what makes hover and
            // the active tab light the glyph without a second state machine.
            Color tint = resolvedStyle.color;
            if (tint.a < 0.02f) { tint = NavTheme.Text; }

            Painter2D p = ctx.painter2D;
            p.strokeColor = tint;
            p.fillColor = tint;
            p.lineWidth = 1.5f * s;
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;

            switch (glyph)
            {
                case NavTabGlyph.Plan:
                    DrawPlan(p, s, ox, oy);
                    break;
                case NavTabGlyph.Planner:
                    DrawPlanner(p, s, ox, oy);
                    break;
                case NavTabGlyph.Route:
                    DrawRoute(p, s, ox, oy);
                    break;
                default:
                    DrawBodies(p, s, ox, oy);
                    break;
            }
        }

        /// <summary>A globe: the body list is a list of planets, not a generic target.</summary>
        private static void DrawBodies(Painter2D p, float s, float ox, float oy)
        {
            Vector2 center = At(ox, oy, s, 12f, 12f);

            p.BeginPath();
            p.Arc(center, 8.4f * s, Angle.Degrees(0f), Angle.Degrees(360f));
            p.Stroke();

            p.BeginPath();
            p.MoveTo(At(ox, oy, s, 3.6f, 12f));
            p.LineTo(At(ox, oy, s, 20.4f, 12f));
            p.Stroke();

            // One meridian is enough to read as a sphere at 20 px; two would be mush.
            p.BeginPath();
            for (int i = 0; i <= 48; i++)
            {
                float t = i * Mathf.PI * 2f / 48f;
                Vector2 point = At(ox, oy, s, 12f + (3.6f * Mathf.Cos(t)), 12f + (8.4f * Mathf.Sin(t)));
                if (i == 0) { p.MoveTo(point); }
                else { p.LineTo(point); }
            }

            p.Stroke();
        }

        /// <summary>An ascending route with one filled burn node and a destination arrow.</summary>
        private static void DrawPlan(Painter2D p, float s, float ox, float oy)
        {
            p.BeginPath();
            p.MoveTo(At(ox, oy, s, 3.2f, 20.4f));
            p.LineTo(At(ox, oy, s, 10.4f, 12.8f));
            p.LineTo(At(ox, oy, s, 20.4f, 12.8f));
            p.Stroke();

            p.BeginPath();
            p.MoveTo(At(ox, oy, s, 17.8f, 10.4f));
            p.LineTo(At(ox, oy, s, 20.4f, 12.8f));
            p.LineTo(At(ox, oy, s, 17.8f, 15.2f));
            p.Stroke();

            // The maneuver node is the only filled shape, set on the leg after the bend
            // so it does not merge with the corner.
            p.BeginPath();
            p.MoveTo(At(ox, oy, s, 14.2f, 10.6f));
            p.LineTo(At(ox, oy, s, 16.4f, 12.8f));
            p.LineTo(At(ox, oy, s, 14.2f, 15.0f));
            p.LineTo(At(ox, oy, s, 12.0f, 12.8f));
            p.ClosePath();
            p.Fill();
        }

        /// <summary>
        /// The planner's porkchop plot: a 3x3 field of windows with the best one lit.
        /// It is the page's own instrument, not a calendar or a magnifier.
        /// </summary>
        private static void DrawPlanner(Painter2D p, float s, float ox, float oy)
        {
            const float Cell = 4.4f;
            const float Step = 6.0f;
            const float Start = 3.8f;

            Color lit = p.fillColor;
            var dim = new Color(lit.r, lit.g, lit.b, lit.a * 0.22f);
            p.fillColor = dim;

            for (int y = 0; y < 3; y++)
            {
                for (int x = 0; x < 3; x++)
                {
                    // The best window (top-right) is drawn after the field, at full ink.
                    if (x == 2 && y == 0) { continue; }
                    FillCell(p, ox, oy, s, Start + (x * Step), Start + (y * Step), Cell);
                }
            }

            p.fillColor = lit;
            FillCell(p, ox, oy, s, Start + (2f * Step), Start, Cell);
        }

        private static void FillCell(Painter2D p, float ox, float oy, float s, float x, float y, float size)
        {
            p.BeginPath();
            p.MoveTo(At(ox, oy, s, x, y));
            p.LineTo(At(ox, oy, s, x + size, y));
            p.LineTo(At(ox, oy, s, x + size, y + size));
            p.LineTo(At(ox, oy, s, x, y + size));
            p.ClosePath();
            p.Fill();
        }

        /// <summary>
        /// The system diagram: one orbit ring, a body on it and a transfer path leaving it, with the
        /// burn node on the path. It says "route through the system", not "a list of burns".
        /// </summary>
        private static void DrawRoute(Painter2D p, float s, float ox, float oy)
        {
            Vector2 center = At(ox, oy, s, 12.4f, 13.2f);

            p.BeginPath();
            p.Arc(center, 8.2f * s, Angle.Degrees(0f), Angle.Degrees(360f));
            p.Stroke();

            // Start body on the ring.
            p.BeginPath();
            p.Arc(At(ox, oy, s, 5.6f, 6.6f), 1.7f * s, Angle.Degrees(0f), Angle.Degrees(360f));
            p.Fill();

            // Transfer arc: a polyline curve, so it stays a route rather than a chord.
            p.BeginPath();
            p.MoveTo(At(ox, oy, s, 4.2f, 19.8f));
            p.LineTo(At(ox, oy, s, 8.6f, 16.4f));
            p.LineTo(At(ox, oy, s, 14.0f, 11.2f));
            p.LineTo(At(ox, oy, s, 20.2f, 5.2f));
            p.Stroke();

            // Burn node: the only solid shape, as on the plan key.
            p.BeginPath();
            p.MoveTo(At(ox, oy, s, 14.0f, 8.9f));
            p.LineTo(At(ox, oy, s, 16.2f, 11.2f));
            p.LineTo(At(ox, oy, s, 14.0f, 13.5f));
            p.LineTo(At(ox, oy, s, 11.8f, 11.2f));
            p.ClosePath();
            p.Fill();
        }

        private static Vector2 At(float ox, float oy, float s, float x, float y)
        {
            return new Vector2(ox + (x * s), oy + (y * s));
        }
    }
}
