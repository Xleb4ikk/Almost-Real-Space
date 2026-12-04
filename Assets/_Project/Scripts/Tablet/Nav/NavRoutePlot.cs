using System;
using System.Collections.Generic;
using System.Globalization;
using Galilego.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Galilego.Tablet
{
    /// <summary>
    /// The route window's plotting sheet: a top-down system diagram (central body, the bodies involved
    /// with their full orbits and moving positions), the craft path split into "flown" and "ahead" at the
    /// scrub time, and the numbered burn nodes. It draws with Painter2D, like the map's graticule — no
    /// bitmap — so the hairlines stay crisp at any window size and the labels are real Noto text.
    ///
    /// Interaction mirrors the live map: wheel zooms about the pointer, drag pans, double click resets.
    /// Clicking a node raises <see cref="NodeClicked"/>; clicking empty space raises it with -1.
    /// </summary>
    [UxmlElement]
    public partial class NavRoutePlot : VisualElement
    {
        private NavRouteModel model;
        private double scrubSeconds;
        private int selected = -1;
        private int hover = -1;

        private float userZoom = 1f;
        private Vector2 userPan;

        // Cached projection for the current layout. Everything (painter and label layout) uses it.
        private float fitScale = 1f;
        private Vector2 baseCenter;
        private Vector2 screenParent;
        private float maxRadius = 1f;

        private readonly List<Label> bodyLabels = new List<Label>();
        private readonly List<Label> nodeLabels = new List<Label>();
        private readonly List<Label> ringLabels = new List<Label>();
        private readonly List<NavRouteBody> labelBodies = new List<NavRouteBody>();
        private readonly List<Vector2> screenPath = new List<Vector2>(512);
        private readonly List<Vector2> screenPoints = new List<Vector2>(256);

        private bool panning;
        private int panPointer = -1;
        private Vector2 panLast;
        private Vector2 pressPos;
        private bool moved;
        private bool suppressClick;

        public event Action<int> NodeClicked;

        /// <summary>Compact projection state for the preview rig; not used by the tablet itself.</summary>
        public string DebugInfo
        {
            get
            {
                ComputeProjection();
                string first = "—", last = "—";
                if (model != null && model.Path.Count > 0)
                {
                    Vector2 a = Project(model.Path[0].RelPos);
                    Vector2 b = Project(model.Path[model.Path.Count - 1].RelPos);
                    first = a.x.ToString("F1") + "," + a.y.ToString("F1");
                    last = b.x.ToString("F1") + "," + b.y.ToString("F1");
                }

                return "rect=" + contentRect.width.ToString("F1") + "x" + contentRect.height.ToString("F1")
                    + " center=" + baseCenter.x.ToString("F1") + "," + baseCenter.y.ToString("F1")
                    + " fit=" + fitScale.ToString("F4") + " maxR=" + maxRadius.ToString("F1")
                    + " zoom=" + userZoom.ToString("F2") + " pan=" + userPan.x.ToString("F1") + "," + userPan.y.ToString("F1")
                    + " path=" + first + " .. " + last
                    + " label0=" + (bodyLabels.Count > 0 ? bodyLabels[0].layout.x.ToString("F1") + "," + bodyLabels[0].layout.y.ToString("F1") : "—");
            }
        }

        public NavRouteModel Model
        {
            get { return model; }
            set
            {
                model = value;
                selected = -1;
                hover = -1;
                userZoom = 1f;
                userPan = Vector2.zero;
                RebuildLabels();
                UpdateLabelLayout();
                MarkDirtyRepaint();
                EnableInClassList("is-node-hot", false);
            }
        }

        /// <summary>Seconds from the departure burn. Clamped to the model's range by the owner.</summary>
        public double ScrubSeconds
        {
            get { return scrubSeconds; }
            set
            {
                if (Math.Abs(scrubSeconds - value) < 1e-9d) { return; }
                scrubSeconds = value;
                UpdateLabelLayout();
                MarkDirtyRepaint();
            }
        }

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                if (selected == value) { return; }
                selected = value;
                UpdateLabelLayout();
                MarkDirtyRepaint();
            }
        }

        public NavRoutePlot()
        {
            pickingMode = PickingMode.Position;
            focusable = true;
            generateVisualContent += Draw;
            RegisterCallback<GeometryChangedEvent>(_ =>
            {
                UpdateLabelLayout();
                MarkDirtyRepaint();
            });
            RegisterCallback<PointerDownEvent>(OnPointerDown);
            RegisterCallback<PointerMoveEvent>(OnPointerMove);
            RegisterCallback<PointerUpEvent>(OnPointerUp);
            RegisterCallback<PointerCaptureOutEvent>(_ => EndPan());
            RegisterCallback<PointerLeaveEvent>(_ =>
            {
                if (hover == -1) { return; }
                hover = -1;
                EnableInClassList("is-node-hot", false);
                MarkDirtyRepaint();
            });
            RegisterCallback<WheelEvent>(OnWheel);
            RegisterCallback<KeyDownEvent>(OnKeyDown);
        }

        // ------------------------------------------------------------------ labels

        private void RebuildLabels()
        {
            for (int i = 0; i < bodyLabels.Count; i++) { bodyLabels[i].RemoveFromHierarchy(); }
            for (int i = 0; i < nodeLabels.Count; i++) { nodeLabels[i].RemoveFromHierarchy(); }
            for (int i = 0; i < ringLabels.Count; i++) { ringLabels[i].RemoveFromHierarchy(); }
            bodyLabels.Clear(); nodeLabels.Clear(); ringLabels.Clear(); labelBodies.Clear();

            if (model == null || !model.Valid) { return; }

            for (int i = 0; i < model.Bodies.Count; i++)
            {
                Label label = MakeLabel("route-label--body");
                bodyLabels.Add(label);
                labelBodies.Add(model.Bodies[i]);
            }

            for (int i = 0; i < model.Nodes.Count; i++)
            {
                Label label = MakeLabel("route-label--node");
                label.text = model.Nodes[i].Number.ToString("D2");
                nodeLabels.Add(label);
            }

            for (int i = 0; i < 4; i++) { ringLabels.Add(MakeLabel("route-label--ring")); }
        }

        private Label MakeLabel(string modifier)
        {
            var label = new Label { pickingMode = PickingMode.Ignore };
            label.AddToClassList("route-label");
            label.AddToClassList(modifier);
            Add(label);
            return label;
        }

        private void UpdateLabelLayout()
        {
            ComputeProjection();
            bool ready = model != null && model.Valid && contentRect.width > 24f && contentRect.height > 24f;

            for (int i = 0; i < bodyLabels.Count; i++)
            {
                Label label = bodyLabels[i];
                NavRouteBody body = labelBodies[i];
                if (!ready)
                {
                    label.style.display = DisplayStyle.None;
                    continue;
                }

                string name;
                if (body.IsParent) { name = NavUi.BodyName(body.Name) + " · центр"; }
                else if (body.IsTo) { name = NavUi.BodyName(body.Name) + " · цель"; }
                else if (body.IsVia) { name = NavUi.BodyName(body.Name) + " · пролёт"; }
                else { name = NavUi.BodyName(body.Name); }
                if (label.text != name) { label.text = name; }

                Vector2 point = Project(body.Interpolate(model.DepartTime + scrubSeconds));
                bool visible = point.x > -60f && point.x < contentRect.width + 60f
                    && point.y > -24f && point.y < contentRect.height + 24f;
                label.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
                if (!visible) { continue; }

                label.style.left = point.x + 7f;
                label.style.top = point.y - 13f;
            }

            for (int i = 0; i < nodeLabels.Count; i++)
            {
                Label label = nodeLabels[i];
                if (!ready)
                {
                    label.style.display = DisplayStyle.None;
                    continue;
                }

                Vector2 point = Project(model.Nodes[i].RelPos);
                bool visible = point.x > -40f && point.x < contentRect.width + 40f
                    && point.y > -20f && point.y < contentRect.height + 20f;
                label.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
                if (!visible) { continue; }

                label.style.left = point.x + 6f;
                label.style.top = point.y + 3f;
                label.EnableInClassList("route-label--on", i == selected);
            }

            double outer = maxRadius;
            for (int i = 0; i < ringLabels.Count; i++)
            {
                Label label = ringLabels[i];
                double radius = outer * (i + 1) / ringLabels.Count;
                if (!ready || radius <= 0d || i == 0)
                {
                    label.style.display = DisplayStyle.None;
                    continue;
                }

                string text = NavRouteFormat.Distance(radius);
                if (label.text != text) { label.text = text; }
                float px = (float)radius * fitScale * userZoom;
                if (px < 28f)
                {
                    label.style.display = DisplayStyle.None;
                    continue;
                }

                Vector2 point = screenParent + new Vector2(px * 0.7071f, -px * 0.7071f);
                bool visible = point.x < contentRect.width - 8f && point.y > 8f;
                label.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
                if (!visible) { continue; }

                label.style.left = point.x + 3f;
                label.style.top = point.y - 11f;
            }
        }

        // ------------------------------------------------------------------ projection

        private void ComputeProjection()
        {
            float width = contentRect.width;
            float height = contentRect.height;
            baseCenter = new Vector2(width * 0.5f, height * 0.5f);
            maxRadius = ModelRadius();
            float usable = Mathf.Max(8f, (Mathf.Min(width, height) * 0.5f) - 20f);
            fitScale = usable / Mathf.Max(1f, (float)maxRadius);
            screenParent = baseCenter + userPan;
        }

        private float ModelRadius()
        {
            double max = 0d;
            if (model == null || !model.Valid) { return 1f; }

            for (int i = 0; i < model.Bodies.Count; i++)
            {
                NavRouteBody body = model.Bodies[i];
                for (int k = 0; k < body.Orbit.Count; k++) { max = Math.Max(max, PlanarLength(body.Orbit[k])); }
                for (int k = 0; k < body.Track.Count; k++) { max = Math.Max(max, PlanarLength(body.Track[k])); }
            }

            for (int i = 0; i < model.Path.Count; i++) { max = Math.Max(max, PlanarLength(model.Path[i].RelPos)); }
            return max > 1d ? (float)max : 1f;
        }

        private double PlanarLength(Vector3d rel)
        {
            model.Project(rel, out double x, out double y);
            return Math.Sqrt((x * x) + (y * y));
        }

        private Vector2 Project(Vector3d rel)
        {
            model.Project(rel, out double x, out double y);
            float scale = fitScale * userZoom;
            return new Vector2(screenParent.x + ((float)x * scale), screenParent.y - ((float)y * scale));
        }

        private Vector2 ProjectDirection(Vector3d v)
        {
            model.Project(v, out double x, out double y);
            return new Vector2((float)x, -(float)y);
        }

        // ------------------------------------------------------------------ interaction

        private void OnPointerDown(PointerDownEvent e)
        {
            if (e.button != 0) { return; }
            Focus();
            pressPos = e.localPosition;
            moved = false;
            suppressClick = e.clickCount >= 2;
            if (suppressClick)
            {
                userZoom = 1f;
                userPan = Vector2.zero;
                UpdateLabelLayout();
                MarkDirtyRepaint();
            }

            panning = true;
            panPointer = e.pointerId;
            panLast = e.localPosition;
            this.CapturePointer(e.pointerId);
            e.StopPropagation();
        }

        private void OnPointerMove(PointerMoveEvent e)
        {
            Vector2 local = e.localPosition;
            if (panning && e.pointerId == panPointer)
            {
                Vector2 delta = local - panLast;
                if (delta.sqrMagnitude > 0f)
                {
                    userPan += delta;
                    panLast = local;
                    if ((local - pressPos).sqrMagnitude > 16f) { moved = true; }
                    UpdateLabelLayout();
                    MarkDirtyRepaint();
                }

                e.StopPropagation();
                return;
            }

            int hit = HitNode(local);
            if (hit != hover)
            {
                hover = hit;
                EnableInClassList("is-node-hot", hover >= 0);
                MarkDirtyRepaint();
            }
        }

        private void OnPointerUp(PointerUpEvent e)
        {
            if (!panning || e.pointerId != panPointer) { return; }
            bool wasClick = !moved && !suppressClick;
            EndPan();
            e.StopPropagation();
            if (!wasClick) { return; }

            int hit = HitNode(e.localPosition);
            if (NodeClicked != null) { NodeClicked(hit); }
        }

        private void EndPan()
        {
            if (panPointer >= 0 && this.HasPointerCapture(panPointer)) { this.ReleasePointer(panPointer); }
            panning = false;
            panPointer = -1;
        }

        private void OnWheel(WheelEvent e)
        {
            if (model == null || !model.Valid) { return; }
            float factor = Mathf.Exp(e.delta.y * 0.08f);
            float next = Mathf.Clamp(userZoom * factor, 0.35f, 24f);
            Vector2 cursor = e.localMousePosition;
            ComputeProjection();
            Vector2 before = (cursor - screenParent) / Mathf.Max(1e-4f, fitScale * userZoom);
            userZoom = next;
            float scale = fitScale * userZoom;
            userPan = cursor - baseCenter - (before * scale);
            UpdateLabelLayout();
            MarkDirtyRepaint();
            e.StopPropagation();
        }

        private void OnKeyDown(KeyDownEvent e)
        {
            if (model == null || !model.Valid) { return; }
            float step = 1.15f;
            if (e.keyCode == KeyCode.LeftArrow || e.keyCode == KeyCode.A)
            {
                userZoom = Mathf.Clamp(userZoom / step, 0.35f, 24f);
            }
            else if (e.keyCode == KeyCode.RightArrow || e.keyCode == KeyCode.D)
            {
                userZoom = Mathf.Clamp(userZoom * step, 0.35f, 24f);
            }
            else if (e.keyCode == KeyCode.Home)
            {
                userZoom = 1f;
                userPan = Vector2.zero;
            }
            else
            {
                return;
            }

            UpdateLabelLayout();
            MarkDirtyRepaint();
            e.StopPropagation();
        }

        private int HitNode(Vector2 point)
        {
            if (model == null || !model.Valid) { return -1; }
            int best = -1;
            float bestSq = 14f * 14f;
            for (int i = 0; i < model.Nodes.Count; i++)
            {
                Vector2 at = Project(model.Nodes[i].RelPos);
                float dsq = (at - point).sqrMagnitude;
                if (dsq < bestSq) { bestSq = dsq; best = i; }
            }

            return best;
        }

        // ------------------------------------------------------------------ painting

        private void Draw(MeshGenerationContext ctx)
        {
            if (model == null || !model.Valid || contentRect.width < 8f || contentRect.height < 8f) { return; }
            ComputeProjection();

            Painter2D p = ctx.painter2D;
            p.lineWidth = 1f;
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;

            DrawSheet(p);
            DrawOrbits(p);
            DrawPath(p);
            DrawNodes(p);
            DrawBodies(p);
            DrawShip(p);
        }

        private void DrawSheet(Painter2D p)
        {
            p.strokeColor = (Color)NavTheme.GridTick;
            p.lineWidth = 1f;

            for (int i = 1; i <= 4; i++)
            {
                float radius = (float)maxRadius * i / 4f * fitScale * userZoom;
                if (radius < 4f) { continue; }
                p.BeginPath();
                p.Arc(screenParent, radius, Angle.Degrees(0f), Angle.Degrees(360f));
                p.Stroke();
            }

            // One vertical and one horizontal hairline: a plotting sheet, not a polar chart of the map.
            p.strokeColor = (Color)NavTheme.Line;
            p.BeginPath();
            p.MoveTo(new Vector2(0f, screenParent.y));
            p.LineTo(new Vector2(contentRect.width, screenParent.y));
            p.Stroke();
            p.BeginPath();
            p.MoveTo(new Vector2(screenParent.x, 0f));
            p.LineTo(new Vector2(screenParent.x, contentRect.height));
            p.Stroke();
        }

        private void DrawOrbits(Painter2D p)
        {
            p.strokeColor = (Color)NavTheme.OrbitMid;
            p.lineWidth = 1f;
            for (int i = 0; i < model.Bodies.Count; i++)
            {
                NavRouteBody body = model.Bodies[i];
                if (body.Orbit.Count < 2) { continue; }
                ProjectPolyline(body.Orbit, screenPoints);
                StrokePolyline(p, screenPoints);
            }
        }

        private void DrawPath(Painter2D p)
        {
            screenPath.Clear();
            for (int i = 0; i < model.Path.Count; i++) { screenPath.Add(Project(model.Path[i].RelPos)); }
            if (screenPath.Count < 2) { return; }

            double time = model.DepartTime + scrubSeconds;
            int head = model.PathIndexAt(time);
            model.TrySample(time, out Vector3d headPos, out _);
            Vector2 headPoint = Project(headPos);

            screenPoints.Clear();
            for (int i = 0; i <= head && i < screenPath.Count; i++) { screenPoints.Add(screenPath[i]); }
            screenPoints.Add(headPoint);

            p.strokeColor = (Color)NavTheme.Main;
            p.lineWidth = 1.8f;
            StrokePolyline(p, screenPoints);

            screenPoints.Clear();
            screenPoints.Add(headPoint);
            for (int i = head + 1; i < screenPath.Count; i++) { screenPoints.Add(screenPath[i]); }

            p.strokeColor = (Color)NavTheme.Plan;
            p.lineWidth = 1.35f;
            StrokeDashed(p, screenPoints, 6f, 5f);
        }

        private void DrawNodes(Painter2D p)
        {
            for (int i = 0; i < model.Nodes.Count; i++)
            {
                Vector2 at = Project(model.Nodes[i].RelPos);
                bool hot = i == hover || i == selected;
                float half = hot ? 5.6f : 4.2f;

                p.fillColor = hot ? (Color)NavTheme.Main : (Color)NavTheme.PanelBg;
                p.strokeColor = hot ? (Color)NavTheme.Bright : (Color)NavTheme.Main;
                p.lineWidth = hot ? 1.6f : 1.2f;

                p.BeginPath();
                p.MoveTo(new Vector2(at.x, at.y - half));
                p.LineTo(new Vector2(at.x + half, at.y));
                p.LineTo(new Vector2(at.x, at.y + half));
                p.LineTo(new Vector2(at.x - half, at.y));
                p.ClosePath();
                p.fillColor = hot ? (Color)NavTheme.Main : (Color)NavTheme.PanelBg;
                p.Fill();
                p.Stroke();

                if (i == selected)
                {
                    p.strokeColor = (Color)NavTheme.Main;
                    p.lineWidth = 1f;
                    p.BeginPath();
                    p.Arc(at, 10f, Angle.Degrees(0f), Angle.Degrees(360f));
                    p.Stroke();
                }
            }
        }

        private void DrawBodies(Painter2D p)
        {
            double time = model.DepartTime + scrubSeconds;
            for (int i = 0; i < model.Bodies.Count; i++)
            {
                NavRouteBody body = model.Bodies[i];
                Vector2 at = Project(body.Interpolate(time));
                float radius = body.IsParent ? 4.4f : 3.4f;

                p.fillColor = body.IsParent ? (Color)NavTheme.Raised : (Color)NavTheme.PanelBg;
                p.strokeColor = body.IsParent ? (Color)NavTheme.OrbitMid : (Color)NavTheme.Text;
                p.lineWidth = body.IsParent ? 1.3f : 1.1f;

                p.BeginPath();
                p.Arc(at, radius, Angle.Degrees(0f), Angle.Degrees(360f));
                p.Fill();
                p.Stroke();

                if (body.IsTo || body.IsVia)
                {
                    p.strokeColor = body.IsTo ? (Color)NavTheme.Main : (Color)NavTheme.OrbitMid;
                    p.lineWidth = 1f;
                    p.BeginPath();
                    p.Arc(at, radius + 3.2f, Angle.Degrees(0f), Angle.Degrees(360f));
                    p.Stroke();
                }
            }
        }

        private void DrawShip(Painter2D p)
        {
            double time = model.DepartTime + scrubSeconds;
            if (!model.TrySample(time, out Vector3d pos, out Vector3d vel)) { return; }
            Vector2 at = Project(pos);
            Vector2 direction = ProjectDirection(vel);
            if (direction.sqrMagnitude > 1e-12f) { direction.Normalize(); }

            // Heading tick: the craft is a point, the tick is what it is doing.
            p.strokeColor = (Color)NavTheme.Main;
            p.lineWidth = 1.5f;
            p.BeginPath();
            p.MoveTo(at - (direction * 3f));
            p.LineTo(at + (direction * 10f));
            p.Stroke();

            p.BeginPath();
            p.MoveTo(at + (direction * 10f));
            p.LineTo(at + (direction * 6f) + (new Vector2(-direction.y, direction.x) * 3f));
            p.LineTo(at + (direction * 6f) + (new Vector2(direction.y, -direction.x) * 3f));
            p.ClosePath();
            p.fillColor = (Color)NavTheme.Main;
            p.Fill();

            p.fillColor = (Color)NavTheme.Bright;
            p.strokeColor = (Color)NavTheme.Bg;
            p.lineWidth = 1f;
            p.BeginPath();
            p.Arc(at, 3.6f, Angle.Degrees(0f), Angle.Degrees(360f));
            p.Fill();
            p.Stroke();
        }

        private void ProjectPolyline(List<Vector3d> points, List<Vector2> into)
        {
            into.Clear();
            for (int i = 0; i < points.Count; i++) { into.Add(Project(points[i])); }
        }

        private static void StrokePolyline(Painter2D p, List<Vector2> points)
        {
            if (points.Count < 2) { return; }
            p.BeginPath();
            p.MoveTo(points[0]);
            for (int i = 1; i < points.Count; i++) { p.LineTo(points[i]); }
            p.Stroke();
        }

        private static void StrokeDashed(Painter2D p, List<Vector2> points, float dash, float gap)
        {
            if (points.Count < 2) { return; }
            p.BeginPath();
            bool ink = true;
            float carry = 0f;
            for (int i = 1; i < points.Count; i++)
            {
                Vector2 a = points[i - 1];
                Vector2 b = points[i];
                Vector2 delta = b - a;
                float length = delta.magnitude;
                if (length < 1e-4f) { continue; }

                Vector2 direction = delta / length;
                float along = 0f;
                while (along < length)
                {
                    float limit = ink ? dash : gap;
                    float step = Mathf.Min(limit - carry, length - along);
                    if (ink && step > 0.01f)
                    {
                        p.MoveTo(a + (direction * along));
                        p.LineTo(a + (direction * (along + step)));
                    }

                    along += step;
                    carry += step;
                    if (carry >= limit - 1e-3f)
                    {
                        ink = !ink;
                        carry = 0f;
                    }
                }
            }

            p.Stroke();
        }
    }

    /// <summary>Formatting shared by the route window: distances in the system diagram and burn speeds.</summary>
    public static class NavRouteFormat
    {
        public static string Distance(double meters)
        {
            if (!double.IsFinite(meters) || meters <= 0d) { return "—"; }
            const double Au = 1.495978707e11d;
            if (meters >= 0.05d * Au) { return (meters / Au).ToString("0.##", CultureInfo.InvariantCulture) + " а.е."; }
            if (meters >= 1e9d) { return (meters / 1e6).ToString("0", CultureInfo.InvariantCulture) + " тыс. км"; }
            if (meters >= 1e7d) { return (meters / 1e6).ToString("0.0", CultureInfo.InvariantCulture) + " тыс. км"; }
            return (meters / 1e3).ToString("0", CultureInfo.InvariantCulture) + " км";
        }

        public static string Speed(double mps)
        {
            if (!double.IsFinite(mps)) { return "—"; }
            return mps >= 1000d
                ? (mps / 1000d).ToString("0.00", CultureInfo.InvariantCulture) + " км/с"
                : mps.ToString("0", CultureInfo.InvariantCulture) + " м/с";
        }

        public static string Dv(double mps)
        {
            if (!double.IsFinite(mps)) { return "—"; }
            return mps >= 1000d
                ? (mps / 1000d).ToString("0.00", CultureInfo.InvariantCulture) + " км/с"
                : mps.ToString("0", CultureInfo.InvariantCulture) + " м/с";
        }
    }
}
