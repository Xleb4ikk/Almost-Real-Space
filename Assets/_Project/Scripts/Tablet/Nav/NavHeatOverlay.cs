using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace Galilego.Tablet
{
    /// <summary>
    /// A thin layer over the porkchop plot: faint graticule lines at the axis ticks, a cell outline with a
    /// crosshair under the pointer, and a crosshair through the selected window. Everything is vector lines
    /// (Painter2D), so it stays crisp however large the window is made; the data itself is the texture below.
    /// Grid coordinates: x = departure column (0 left), y = flight-time row (0 bottom).
    /// </summary>
    [UxmlElement]
    public partial class NavHeatOverlay : VisualElement
    {
        private int cols, rows;
        private bool hasHover, hasSelected;
        private int hoverX, hoverY;
        private Vector2 selected;

        public NavHeatOverlay()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
            RegisterCallback<GeometryChangedEvent>(_ => MarkDirtyRepaint());
        }

        /// <summary>Grid size; 0 x 0 clears the layer.</summary>
        public void SetGrid(int columns, int rowCount)
        {
            if (cols == columns && rows == rowCount) { return; }
            cols = columns;
            rows = rowCount;
            hasHover = false;
            MarkDirtyRepaint();
        }

        /// <summary>The cell under the pointer (outlined), or none.</summary>
        public void SetHover(bool on, int x, int y)
        {
            if (hasHover == on && (!on || (hoverX == x && hoverY == y))) { return; }
            hasHover = on;
            hoverX = x;
            hoverY = y;
            MarkDirtyRepaint();
        }

        /// <summary>The selected window, in grid cell coordinates (cell centre = index + 0.5), or none.</summary>
        public void SetSelected(bool on, Vector2 cell)
        {
            if (hasSelected == on && (!on || selected == cell)) { return; }
            hasSelected = on;
            selected = cell;
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext ctx)
        {
            float w = contentRect.width;
            float h = contentRect.height;
            if (cols <= 0 || rows <= 0 || w < 4f || h < 4f) { return; }

            Painter2D p = ctx.painter2D;
            p.lineWidth = 1f;

            // graticule: the same fractions the axis labels use (quarters), kept very faint
            p.strokeColor = new Color(0.93f, 0.94f, 0.96f, 0.10f);
            for (int i = 1; i < 4; i++)
            {
                float x = Mathf.Round(w * i / 4f) + 0.5f;
                float y = Mathf.Round(h * i / 4f) + 0.5f;
                Line(p, x, 0f, x, h);
                Line(p, 0f, y, w, y);
            }

            float cw = w / cols;
            float ch = h / rows;

            if (hasSelected)
            {
                float x = Mathf.Round(selected.x / cols * w) + 0.5f;
                float y = Mathf.Round((1f - (selected.y / rows)) * h) + 0.5f;
                p.strokeColor = new Color(0.40f, 0.78f, 0.86f, 0.55f);
                Line(p, x, 0f, x, h);
                Line(p, 0f, y, w, y);
            }

            if (hasHover)
            {
                float x0 = hoverX * cw;
                float y0 = h - ((hoverY + 1) * ch);
                float x = x0 + (cw * 0.5f);
                float y = y0 + (ch * 0.5f);
                p.strokeColor = new Color(1f, 1f, 1f, 0.28f);
                Line(p, Mathf.Round(x) + 0.5f, 0f, Mathf.Round(x) + 0.5f, h);
                Line(p, 0f, Mathf.Round(y) + 0.5f, w, Mathf.Round(y) + 0.5f);

                // outline at least 4 px wide so a thin cell stays visible
                float ow = Mathf.Max(cw, 4f);
                float oh = Mathf.Max(ch, 4f);
                float ox = x - (ow * 0.5f);
                float oy = y - (oh * 0.5f);
                p.strokeColor = new Color(0.98f, 0.98f, 0.99f, 0.95f);
                p.lineWidth = 1.5f;
                p.BeginPath();
                p.MoveTo(new Vector2(ox, oy));
                p.LineTo(new Vector2(ox + ow, oy));
                p.LineTo(new Vector2(ox + ow, oy + oh));
                p.LineTo(new Vector2(ox, oy + oh));
                p.ClosePath();
                p.Stroke();
            }
        }

        private static void Line(Painter2D p, float x0, float y0, float x1, float y1)
        {
            p.BeginPath();
            p.MoveTo(new Vector2(x0, y0));
            p.LineTo(new Vector2(x1, y1));
            p.Stroke();
        }
    }
}
