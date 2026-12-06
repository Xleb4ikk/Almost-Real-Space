using System.Collections.Generic;
using UnityEngine;

namespace Galilego.Spacecraft
{
    /// <summary>
    /// Everything the mesh generator needs to know about one ring. Plain data, so
    /// the same generator serves the placed part, the aim ghost, the icon pass and
    /// the headless geometry check.
    /// </summary>
    public struct HullRingShape
    {
        public float Radius;
        public float Height;
        public float OuterSkin;
        public float Cavity;
        public float InnerLiner;
        public float FlangeHeight;
        public float FlangeOverhang;
        public int Segments;
        public int BoltCount;

        /// <summary>0 — plain ring (M-05); 2 — glazed ring (M-05W).</summary>
        public int Windows;

        /// <summary>
        /// Share of the circumference the window OUTLINES take together (frames
        /// included), 0.1–0.9. Two windows, so each outline is share/2 of the circle.
        /// </summary>
        public float WindowsShare;

        /// <summary>The inner liner is welded in (cavity closed, wall flush and smooth).</summary>
        public bool Sealed;

        /// <summary>Another ring of the same radius sits flush under / over this one.</summary>
        public bool JoinBottom;

        public bool JoinTop;
        public float MetersPerTile;
    }

    /// <summary>
    /// Procedural geometry of the M-05 / M-05W hull rings. The ring axis is local Y,
    /// the bottom face is y = 0.
    ///
    /// Three ideas, all of them visible to the player:
    ///
    /// 1. A SEAMLESS STACK. A free end of a ring has a flange (an 8 mm lip, bolts).
    ///    An end that touches another ring of the same radius has none: the skin,
    ///    the cavity and the liner run straight through the joint plane, so two
    ///    rings read as one monolithic tube. The parts stay separate objects, with
    ///    their own colliders, selection and Alt highlight.
    ///
    /// 2. A REAL WINDOW. A window is a through-wall unit, not a flat sticker: a
    ///    raised bezel with chamfers and bolts, a black gasket, an outer pane, a
    ///    deep dark reveal, an inner pane and an inner trim ring. Its walls close the
    ///    cavity, so what you see through the glass is the other side of the room and
    ///    not a green cavity.
    ///
    /// 3. A FLUSH LINER. Sealing welds one continuous liner that sits level with the
    ///    flange lips: no panels, no frames, no solder lines. The thin weld strips
    ///    (sub-mesh Weld) have the liner colour; the component only lights them up
    ///    for a moment after the weld.
    ///
    /// Winding: front face = the side the vertex normals point to (the tank code
    /// uses the same rule). Every triangle is oriented from its normals, so no
    /// surface depends on a hand-picked index order.
    /// </summary>
    public static class HullRingMesh
    {
        public const int SubHull = 0;
        public const int SubPrimer = 1;
        public const int SubLiner = 2;
        public const int SubWeld = 3;
        public const int SubSteel = 4;
        public const int SubFrame = 5;
        public const int SubGlass = 6;
        public const int SubGasket = 7;
        public const int SubRecess = 8;
        public const int SubmeshCount = 9;

        /// <summary>Angular width of one window at the default share (2 × 54° = 30 %).</summary>
        public const float WindowArcDegrees = 54f;

        /// <summary>Share of the circle two windows take at the default 54° each.</summary>
        public const float DefaultWindowsShare = WindowArcDegrees / 180f;

        /// <summary>Cavity depth of the plain ring (wall 128 mm = 16 + 96 + 16).</summary>
        public const float StandardCavity = 0.096f;

        /// <summary>Cavity depth of the glazed ring (wall 138 mm = 16 + 106 + 16).</summary>
        public const float WindowCavity = 0.106f;

        /// <summary>Depth of the outer pane below the skin, × the layout's detail scale.</summary>
        public const float GlassInset = 0.011f;

        private const float Tau = Mathf.PI * 2f;

        /// <summary>True when a ring of this size is tall enough to carry its windows.</summary>
        public static bool WindowsFit(float radius, float height, float share)
        {
            return WindowLayout.Create(radius, height, 2, share) != null;
        }

        /// <summary>
        /// Is the point (angle around the ring, height above the ring bottom) on a
        /// window — glass or its frame? The aim pick uses it to tell "aimed at the
        /// glass" from "aimed at the wall"; the rounded corners are ignored, the
        /// rectangle of the outline is enough.
        /// </summary>
        public static bool IsGlassAt(float radius, float height, float share, float angle, float y)
        {
            WindowLayout win = WindowLayout.Create(radius, height, 2, share);
            if (win == null || Mathf.Abs(y - win.Yc) > win.HoleHalfHeight)
            {
                return false;
            }

            for (int w = 0; w < win.Count; w++)
            {
                float delta = Mathf.DeltaAngle(angle * Mathf.Rad2Deg, win.Center[w] * Mathf.Rad2Deg)
                    * Mathf.Deg2Rad;
                if (Mathf.Abs(delta) * win.Rref <= win.HoleHalfWidth)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Green trim for the aim: a flat frame lying ON the outer pane, inset a few
        /// millimetres from the aperture edge, built from the same rounded-rect loop
        /// the mesh cut (so it cannot drift from the frame or facet on the corners).
        /// It faces the viewer, has no floating-ribbon parallax, and is visible
        /// through the glass from inside as well.
        /// </summary>
        public static Mesh BuildWindowOutlineBand(float radius, float height, int count, float share)
        {
            WindowLayout win = WindowLayout.Create(radius, height, count, share);
            if (win == null)
            {
                return null;
            }

            float halfMin = Mathf.Min(win.A0, win.B0);
            float inset = Mathf.Min(0.006f, halfMin * 0.25f);
            float width = Mathf.Min(0.020f, (halfMin * 0.6f) - inset);
            if (width < 0.004f)
            {
                return null;
            }

            int savedCorners = win.CornerSteps;
            win.CornerSteps = Mathf.Max(12, savedCorners);

            var b = new Builder(0.5f);
            float r = radius - (GlassInset * win.K) + 0.0015f;
            float d0 = -inset;
            float d1 = -(inset + width);
            for (int w = 0; w < win.Count; w++)
            {
                b.Band(win.Loop3(w, d0, r), win.Loop3(w, d1, r),
                    win.Radial(w, d0, 1f), SubHull);
            }

            win.CornerSteps = savedCorners;

            var mesh = new Mesh { name = "HullRingGlazingOutline" };
            mesh.SetVertices(b.Positions);
            mesh.SetNormals(b.Normals);
            mesh.SetUVs(0, b.Uvs);
            mesh.SetTriangles(b.Triangles[SubHull], 0, false);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Fill an existing mesh (reused, never recreated: HDRP batches keep its id).</summary>
        public static void Fill(Mesh target, HullRingShape shape)
        {
            float radius = Mathf.Max(0.20f, shape.Radius);
            float height = Mathf.Max(0.10f, shape.Height);
            float outerSkin = Mathf.Clamp(shape.OuterSkin, 0.002f, radius * 0.15f);
            float innerLiner = Mathf.Clamp(shape.InnerLiner, 0.002f, radius * 0.15f);
            float maxCavity = radius - outerSkin - innerLiner - 0.10f;
            float cavity = Mathf.Clamp(shape.Cavity, 0.005f, Mathf.Max(0.005f, maxCavity));
            float flange = Mathf.Clamp(shape.FlangeHeight, 0.005f, height * 0.45f);
            float overhang = Mathf.Clamp(shape.FlangeOverhang, 0f, radius * 0.03f);
            int segments = Mathf.Clamp(shape.Segments, 24, 256);
            int boltCount = Mathf.Clamp(shape.BoltCount, 0, 64);
            float tile = Mathf.Max(0.05f, shape.MetersPerTile);

            float rIn = radius - outerSkin - cavity - innerLiner;      // liner face / lip
            float rIc = rIn + innerLiner;                              // cavity, inner side
            float rOc = radius - outerSkin;                            // cavity, outer side
            float yA = shape.JoinBottom ? 0f : flange;
            float yB = height - (shape.JoinTop ? 0f : flange);

            var b = new Builder(tile);
            float[] nodes = Nodes(segments);
            WindowLayout win = WindowLayout.Create(radius, height, shape.Windows, shape.WindowsShare);
            List<float> line = win != null ? win.BuildLine(nodes) : new List<float>(nodes);

            // Every full-circle surface (flanges, end faces, weld strips, walls) uses the
            // same angle list, so neighbouring surfaces share every vertex on their edge.
            float[] ring = line.ToArray();

            // ── Free-end flanges: closed ends with a lip, a ledge and bolts ──
            if (!shape.JoinBottom)
            {
                Flange(b, ring, radius, overhang, rIn, rIc, rOc, flange, 0f, true);
                b.Annulus(ring, rIn, radius + overhang, 0f, false, SubHull);
            }

            if (!shape.JoinTop)
            {
                Flange(b, ring, radius, overhang, rIn, rIc, rOc, height - flange, height, false);
                b.Annulus(ring, rIn, radius + overhang, height, true, SubHull);
            }

            // ── Walls: outer skin, cavity wall (primer), liner (sealed) ──
            b.Wall(win, line, ring, radius, yA, yB, true, SubHull);
            b.Wall(win, line, ring, rOc, yA, yB, false, SubPrimer);
            if (shape.Sealed)
            {
                b.Wall(win, line, ring, rIn, yA, yB, false, SubLiner);
                if (!shape.JoinBottom)
                {
                    b.Strip(ring, rIn - 0.0006f, yA, yA + 0.012f, false, SubWeld);
                }

                if (!shape.JoinTop)
                {
                    b.Strip(ring, rIn - 0.0006f, yB - 0.012f, yB, false, SubWeld);
                }
            }

            // ── Bolts on the free top end ──
            if (!shape.JoinTop && boltCount > 0)
            {
                float boltRadius = Mathf.Clamp(radius * 0.0033f, 0.003f, 0.02f);
                float inset = Mathf.Clamp(radius * 0.0088f, 0.008f, 0.05f);
                for (int i = 0; i < boltCount; i++)
                {
                    b.VerticalBolt(Tau * i / boltCount, radius - inset, height, boltRadius,
                        boltRadius * 0.95f);
                }
            }

            // ── Windows ──
            if (win != null)
            {
                for (int w = 0; w < win.Count; w++)
                {
                    b.WindowUnit(win, w, radius, rOc, rIn, shape.Sealed);
                }
            }

            target.Clear();
            target.name = "HullRing_" + radius.ToString("F2")
                + (shape.Windows > 0 ? "_W" : string.Empty)
                + (shape.Sealed ? "_sealed" : "_open")
                + (shape.JoinBottom ? "_jb" : string.Empty) + (shape.JoinTop ? "_jt" : string.Empty);
            target.subMeshCount = SubmeshCount;
            target.SetVertices(b.Positions);
            target.SetNormals(b.Normals);
            target.SetUVs(0, b.Uvs);
            for (int i = 0; i < SubmeshCount; i++)
            {
                target.SetTriangles(b.Triangles[i], i, false);
            }

            target.RecalculateBounds();
        }

        private static float[] Nodes(int segments)
        {
            var nodes = new float[segments + 1];
            for (int i = 0; i <= segments; i++)
            {
                nodes[i] = Tau * i / segments;
            }

            return nodes;
        }

        /// <summary>
        /// One closed end. yInner is the flange face towards the ring body, yEnd the
        /// end face; the faces of the lip, the ledge and the cavity floor look into the
        /// ring body (up for the lower end, down for the upper one).
        /// </summary>
        private static void Flange(Builder b, float[] nodes, float radius, float overhang,
            float rIn, float rIc, float rOc, float yInner, float yEnd, bool bottom)
        {
            float y0 = Mathf.Min(yInner, yEnd);
            float y1 = Mathf.Max(yInner, yEnd);
            b.Strip(nodes, radius + overhang, y0, y1, true, SubHull);
            b.Strip(nodes, rIn, y0, y1, false, SubHull);
            b.Annulus(nodes, radius, radius + overhang, yInner, bottom, SubHull);
            b.Annulus(nodes, rIn, rIc, yInner, bottom, SubHull);
            b.Annulus(nodes, rIc, rOc, yInner, bottom, SubPrimer);
        }

        // ═════════════════════════════════════════════════════════════════
        // Window layout
        // ═════════════════════════════════════════════════════════════════

        /// <summary>One loop around a window aperture: (u, y) points, 2D outward normals.</summary>
        private sealed class LoopData
        {
            public Vector2[] Points;       // u along the ring (m at the skin radius), y absolute
            public Vector2[] Outward;      // unit normal pointing away from the aperture
        }

        private sealed class WindowLayout
        {
            public int Count;
            public float[] Center;
            public float Rref;
            public float Yc;
            public float A0;      // clear aperture, half width (m along the skin)
            public float B0;      // clear aperture, half height
            public float C0;      // clear aperture, corner radius
            public float SW;      // half length of the straight top/bottom edge
            public float SH;      // half length of the straight side edge
            public float Bez;     // bezel width: outer outline = aperture + Bez
            public float K;       // detail scale (small rings get finer frames)
            public int CornerSteps = 6;
            public int HorizSteps;

            public static WindowLayout Create(float radius, float height, int count, float share)
            {
                if (count <= 0)
                {
                    return null;
                }

                // share — the part of the whole circle the window OUTLINES take
                // together (two 54° windows = 0.30 by default). A metal bridge of
                // at least 12° stays between neighbours, so 0.1–0.9 is always legal.
                share = Mathf.Clamp(share, 0.05f, 0.95f);
                float pitch = Tau / count;
                float arc = Mathf.Clamp(share * Tau / count, 8f * Mathf.Deg2Rad,
                    pitch - (12f * Mathf.Deg2Rad));
                float half = arc * 0.5f;
                float aOut = radius * half;
                float margin = Mathf.Clamp(0.14f * height, 0.10f, 0.24f);
                float bOut = (0.5f * height) - margin;
                if (bOut < 0.045f || aOut < 0.07f)
                {
                    return null;
                }

                float minHalf = Mathf.Min(aOut, bOut);
                float k = Mathf.Clamp(minHalf / 0.30f, 0.35f, 1f);
                float bez = 0.040f * k;
                float cOut = Mathf.Clamp(minHalf * 0.34f, bez + (0.014f * k), 0.22f);
                cOut = Mathf.Min(cOut, minHalf - 0.004f);
                if (cOut - bez < 0.004f)
                {
                    return null;
                }

                var w = new WindowLayout
                {
                    Count = Mathf.Min(count, 6),
                    Rref = radius,
                    Yc = 0.5f * height,
                    Bez = bez,
                    K = k,
                    A0 = aOut - bez,
                    B0 = bOut - bez,
                    C0 = cOut - bez,
                };
                w.SW = w.A0 - w.C0;
                w.SH = w.B0 - w.C0;
                w.Center = new float[w.Count];
                float start = Mathf.PI * 0.5f;
                for (int i = 0; i < w.Count; i++)
                {
                    w.Center[i] = start + (Tau * i / w.Count);
                }

                float stepAngle = 3f * Mathf.Deg2Rad;
                w.HorizSteps = Mathf.Max(2, Mathf.CeilToInt((2f * w.SW / radius) / stepAngle));
                return w;
            }

            public float Theta(int window, float u)
            {
                return Center[window] + (u / Rref);
            }

            public Vector3 Point(int window, float u, float y, float r)
            {
                float t = Theta(window, u);
                return new Vector3(Mathf.Cos(t) * r, y, Mathf.Sin(t) * r);
            }

            /// <summary>Half extents of the skin hole (aperture grown by the bezel).</summary>
            public float HoleHalfWidth { get { return A0 + Bez; } }

            public float HoleHalfHeight { get { return B0 + Bez; } }

            public float HoleCorner { get { return C0 + Bez; } }

            /// <summary>
            /// Sorted angles around the circle that every wall of the ring shares: the
            /// uniform nodes outside the windows and the window outline's own vertices.
            /// Sharing them keeps every edge T-junction free.
            /// </summary>
            public List<float> BuildLine(float[] nodes)
            {
                var spans = new List<Vector2>();
                float spanHalf = HoleHalfWidth / Rref;
                for (int w = 0; w < Count; w++)
                {
                    spans.Add(new Vector2(Center[w] - spanHalf, Center[w] + spanHalf));
                }

                var list = new List<float>();
                for (int i = 0; i < nodes.Length; i++)
                {
                    bool inside = false;
                    for (int s = 0; s < spans.Count; s++)
                    {
                        if (nodes[i] > spans[s].x - 1e-4f && nodes[i] < spans[s].y + 1e-4f)
                        {
                            inside = true;
                            break;
                        }
                    }

                    if (!inside)
                    {
                        list.Add(nodes[i]);
                    }
                }

                for (int w = 0; w < Count; w++)
                {
                    list.Add(spans[w].x);
                    list.Add(spans[w].y);
                    for (int i = 0; i <= HorizSteps; i++)
                    {
                        float u = -SW + (2f * SW * i / HorizSteps);
                        list.Add(Theta(w, u));
                    }
                }

                list.Sort();
                var clean = new List<float>();
                for (int i = 0; i < list.Count; i++)
                {
                    if (clean.Count == 0 || list[i] - clean[clean.Count - 1] > 1e-5f)
                    {
                        clean.Add(list[i]);
                    }
                }

                return clean;
            }

            /// <summary>
            /// Rounded-rectangle outline of the aperture grown by d (d &gt;= 0). The vertex
            /// count and order are the same for every d, so two loops make a band.
            /// Counter-clockwise in (u, y).
            /// </summary>
            public LoopData Loop(float d)
            {
                float c = C0 + d;
                float a = A0 + d;
                float b = B0 + d;
                var pts = new List<Vector2>();
                int hs = HorizSteps;
                int ks = CornerSteps;

                for (int i = 0; i <= hs; i++)
                {
                    pts.Add(new Vector2(-SW + (2f * SW * i / hs), Yc - b));
                }

                for (int k = 1; k <= ks; k++)
                {
                    float phi = Mathf.Deg2Rad * (-90f + (90f * k / ks));
                    pts.Add(new Vector2(SW + (c * Mathf.Cos(phi)), Yc - SH + (c * Mathf.Sin(phi))));
                }

                for (int k = 0; k <= ks; k++)
                {
                    float phi = Mathf.Deg2Rad * (90f * k / ks);
                    pts.Add(new Vector2(SW + (c * Mathf.Cos(phi)), Yc + SH + (c * Mathf.Sin(phi))));
                }

                for (int i = 1; i <= hs; i++)
                {
                    pts.Add(new Vector2(SW - (2f * SW * i / hs), Yc + b));
                }

                for (int k = 1; k <= ks; k++)
                {
                    float phi = Mathf.Deg2Rad * (90f + (90f * k / ks));
                    pts.Add(new Vector2(-SW + (c * Mathf.Cos(phi)), Yc + SH + (c * Mathf.Sin(phi))));
                }

                for (int k = 0; k < ks; k++)
                {
                    float phi = Mathf.Deg2Rad * (180f + (90f * k / ks));
                    pts.Add(new Vector2(-SW + (c * Mathf.Cos(phi)), Yc - SH + (c * Mathf.Sin(phi))));
                }

                var loop = new LoopData { Points = pts.ToArray() };
                int n = loop.Points.Length;
                loop.Outward = new Vector2[n];
                for (int i = 0; i < n; i++)
                {
                    Vector2 t = loop.Points[(i + 1) % n] - loop.Points[(i + n - 1) % n];
                    t.Normalize();
                    loop.Outward[i] = new Vector2(t.y, -t.x);     // counter-clockwise: outside is on the right
                }

                return loop;
            }

            public Vector3[] Loop3(int window, float d, float r)
            {
                LoopData loop = Loop(d);
                var p = new Vector3[loop.Points.Length];
                for (int i = 0; i < p.Length; i++)
                {
                    p[i] = Point(window, loop.Points[i].x, loop.Points[i].y, r);
                }

                return p;
            }

            /// <summary>Per-vertex unit vectors pointing away from (sign +1) or into (−1) the aperture.</summary>
            public Vector3[] Across(int window, float d, float sign)
            {
                LoopData loop = Loop(d);
                var v = new Vector3[loop.Points.Length];
                for (int i = 0; i < v.Length; i++)
                {
                    float t = Theta(window, loop.Points[i].x);
                    Vector3 tangent = new Vector3(-Mathf.Sin(t), 0f, Mathf.Cos(t));
                    v[i] = ((tangent * loop.Outward[i].x) + (Vector3.up * loop.Outward[i].y)) * sign;
                }

                return v;
            }

            public Vector3[] Radial(int window, float d, float sign)
            {
                LoopData loop = Loop(d);
                var v = new Vector3[loop.Points.Length];
                for (int i = 0; i < v.Length; i++)
                {
                    float t = Theta(window, loop.Points[i].x);
                    v[i] = new Vector3(Mathf.Cos(t), 0f, Mathf.Sin(t)) * sign;
                }

                return v;
            }
        }

        // ═════════════════════════════════════════════════════════════════
        // Mesh builder
        // ═════════════════════════════════════════════════════════════════

        private sealed class Builder
        {
            public readonly List<Vector3> Positions = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<Vector2> Uvs = new List<Vector2>();
            public readonly List<int>[] Triangles;

            private readonly float tile;

            public Builder(float metersPerTile)
            {
                tile = metersPerTile;
                Triangles = new List<int>[SubmeshCount];
                for (int i = 0; i < Triangles.Length; i++)
                {
                    Triangles[i] = new List<int>();
                }
            }

            public int Add(Vector3 position, Vector3 normal, Vector2 uv)
            {
                Positions.Add(position);
                Normals.Add(normal);
                Uvs.Add(uv);
                return Positions.Count - 1;
            }

            /// <summary>Triangle wound so that its front face looks where the normals point.</summary>
            public void Tri(int a, int b, int c, int sub)
            {
                Vector3 pa = Positions[a];
                Vector3 face = Vector3.Cross(Positions[b] - pa, Positions[c] - pa);
                if (face.sqrMagnitude < 1e-14f)
                {
                    return;
                }

                Vector3 n = Normals[a] + Normals[b] + Normals[c];
                if (Vector3.Dot(face, n) < 0f)
                {
                    int t = b;
                    b = c;
                    c = t;
                }

                List<int> list = Triangles[sub];
                list.Add(a);
                list.Add(b);
                list.Add(c);
            }

            public void Quad(int a, int b, int c, int d, int sub)
            {
                Tri(a, b, c, sub);
                Tri(a, c, d, sub);
            }

            // ── Cylinders ────────────────────────────────────────────────

            /// <summary>A grid on a cylinder: rows at the given heights, columns at the given angles.</summary>
            public void Rows(float r, float[] ys, IList<float> angles, bool outward, int sub)
            {
                int na = angles.Count;
                int ny = ys.Length;
                if (na < 2 || ny < 2)
                {
                    return;
                }

                var idx = new int[ny, na];
                for (int j = 0; j < ny; j++)
                {
                    for (int i = 0; i < na; i++)
                    {
                        float a = angles[i];
                        float ca = Mathf.Cos(a);
                        float sa = Mathf.Sin(a);
                        Vector3 n = new Vector3(ca, 0f, sa) * (outward ? 1f : -1f);
                        idx[j, i] = Add(new Vector3(ca * r, ys[j], sa * r), n,
                            new Vector2(a * r / tile, ys[j] / tile));
                    }
                }

                for (int j = 0; j < ny - 1; j++)
                {
                    for (int i = 0; i < na - 1; i++)
                    {
                        Quad(idx[j, i], idx[j, i + 1], idx[j + 1, i + 1], idx[j + 1, i], sub);
                    }
                }
            }

            /// <summary>A full-circle band between two heights.</summary>
            public void Strip(float[] nodes, float r, float y0, float y1, bool outward, int sub)
            {
                Rows(r, new[] { y0, y1 }, nodes, outward, sub);
            }

            /// <summary>Flat ring at height y facing up or down.</summary>
            public void Annulus(float[] nodes, float rIn, float rOut, float y, bool up, int sub)
            {
                if (rOut - rIn < 1e-5f)
                {
                    return;
                }

                Vector3 normal = up ? Vector3.up : Vector3.down;
                int n = nodes.Length;
                var inner = new int[n];
                var outer = new int[n];
                for (int i = 0; i < n; i++)
                {
                    float ca = Mathf.Cos(nodes[i]);
                    float sa = Mathf.Sin(nodes[i]);
                    inner[i] = Add(new Vector3(ca * rIn, y, sa * rIn), normal,
                        new Vector2(ca * rIn / tile, sa * rIn / tile));
                    outer[i] = Add(new Vector3(ca * rOut, y, sa * rOut), normal,
                        new Vector2(ca * rOut / tile, sa * rOut / tile));
                }

                for (int i = 0; i < n - 1; i++)
                {
                    Quad(inner[i], outer[i], outer[i + 1], inner[i + 1], sub);
                }
            }

            /// <summary>
            /// A cylindrical wall with the window holes cut out. All edges share the
            /// angle list, so the wall closes against the window without cracks.
            /// </summary>
            public void Wall(WindowLayout win, List<float> line, float[] nodes, float r,
                float yA, float yB, bool outward, int sub)
            {
                if (win == null)
                {
                    Rows(r, new[] { yA, yB }, nodes, outward, sub);
                    return;
                }

                float yb0 = win.Yc - win.HoleHalfHeight;
                float yb1 = win.Yc + win.HoleHalfHeight;
                Rows(r, new[] { yA, yb0 }, line, outward, sub);
                Rows(r, new[] { yb1, yB }, line, outward, sub);

                // Between the windows: full-height columns, split at the side-edge
                // vertices so they meet the window outline without a T-junction.
                float[] mid = { yb0, win.Yc - win.SH, win.Yc + win.SH, yb1 };
                float spanHalf = win.HoleHalfWidth / win.Rref;
                float lo = 0f;
                for (int w = 0; w <= win.Count; w++)
                {
                    float hi = w < win.Count ? win.Center[w] - spanHalf : Tau;
                    var part = new List<float>();
                    for (int i = 0; i < line.Count; i++)
                    {
                        if (line[i] >= lo - 1e-5f && line[i] <= hi + 1e-5f)
                        {
                            part.Add(line[i]);
                        }
                    }

                    Rows(r, mid, part, outward, sub);
                    if (w < win.Count)
                    {
                        lo = win.Center[w] + spanHalf;
                    }
                }

                // The four corners of every window outside its rounded hole.
                for (int w = 0; w < win.Count; w++)
                {
                    float cr = win.HoleCorner;
                    float aH = win.HoleHalfWidth;
                    float bH = win.HoleHalfHeight;
                    Spandrel(win, w, r, outward, sub, new Vector2(-aH, win.Yc - bH),
                        new Vector2(-win.SW, win.Yc - win.SH), cr, 180f);
                    Spandrel(win, w, r, outward, sub, new Vector2(aH, win.Yc - bH),
                        new Vector2(win.SW, win.Yc - win.SH), cr, 270f);
                    Spandrel(win, w, r, outward, sub, new Vector2(aH, win.Yc + bH),
                        new Vector2(win.SW, win.Yc + win.SH), cr, 0f);
                    Spandrel(win, w, r, outward, sub, new Vector2(-aH, win.Yc + bH),
                        new Vector2(-win.SW, win.Yc + win.SH), cr, 90f);
                }
            }

            private void Spandrel(WindowLayout win, int w, float r, bool outward, int sub,
                Vector2 corner, Vector2 arcCenter, float radius, float startDegrees)
            {
                int ks = win.CornerSteps;
                Vector3 radial = Vector3.zero;
                int c = AddOnWall(win, w, corner.x, corner.y, r, outward, out radial);
                var ring = new int[ks + 1];
                for (int k = 0; k <= ks; k++)
                {
                    float phi = Mathf.Deg2Rad * (startDegrees + (90f * k / ks));
                    float u = arcCenter.x + (radius * Mathf.Cos(phi));
                    float y = arcCenter.y + (radius * Mathf.Sin(phi));
                    ring[k] = AddOnWall(win, w, u, y, r, outward, out radial);
                }

                for (int k = 0; k < ks; k++)
                {
                    Tri(c, ring[k], ring[k + 1], sub);
                }
            }

            private int AddOnWall(WindowLayout win, int w, float u, float y, float r, bool outward,
                out Vector3 radial)
            {
                float t = win.Theta(w, u);
                float ca = Mathf.Cos(t);
                float sa = Mathf.Sin(t);
                radial = new Vector3(ca, 0f, sa);
                return Add(new Vector3(ca * r, y, sa * r), radial * (outward ? 1f : -1f),
                    new Vector2(t * r / tile, y / tile));
            }

            // ── Bands between two matching loops ─────────────────────────

            /// <summary>
            /// A surface strip between two loops of equal vertex count. The normal is
            /// the cross of the loop tangent and the cross-strip direction; hint says
            /// which side must face the viewer (the sign is settled over the whole band).
            /// </summary>
            public void Band(Vector3[] a, Vector3[] b, Vector3[] hint, int sub)
            {
                int n = a.Length;
                var raw = new Vector3[n];
                float vote = 0f;
                for (int i = 0; i < n; i++)
                {
                    Vector3 t = a[(i + 1) % n] - a[(i + n - 1) % n];
                    raw[i] = Vector3.Cross(t, b[i] - a[i]);
                    vote += Vector3.Dot(raw[i], hint[i]);
                }

                float sign = vote < 0f ? -1f : 1f;
                var ia = new int[n + 1];
                var ib = new int[n + 1];
                float run = 0f;
                for (int i = 0; i <= n; i++)
                {
                    int k = i % n;
                    if (i > 0)
                    {
                        run += (a[k] - a[(i - 1) % n]).magnitude;
                    }

                    Vector3 nrm = raw[k] * sign;
                    nrm = nrm.sqrMagnitude > 1e-18f ? nrm.normalized : hint[k];
                    float v = (b[k] - a[k]).magnitude / tile;
                    ia[i] = Add(a[k], nrm, new Vector2(run / tile, 0f));
                    ib[i] = Add(b[k], nrm, new Vector2(run / tile, v));
                }

                for (int i = 0; i < n; i++)
                {
                    Quad(ia[i], ia[i + 1], ib[i + 1], ib[i], sub);
                }
            }

            /// <summary>Fill of a window loop (the pane): rows of equal width, curved like the ring.</summary>
            public void Pane(WindowLayout win, int w, float r, int sub)
            {
                int ks = win.CornerSteps;
                int hs = win.HorizSteps;
                int rows = 2 * (ks + 1);
                var idx = new int[rows, hs + 1];
                float uMax = win.A0;
                float yMin = win.Yc - win.B0;
                float yMax = win.Yc + win.B0;

                for (int j = 0; j < rows; j++)
                {
                    bool top = j > ks;
                    int k = top ? j - (ks + 1) : j;
                    float phi = Mathf.Deg2Rad * (top ? 90f * k / ks : -90f + (90f * k / ks));
                    float y = (top ? win.Yc + win.SH : win.Yc - win.SH) + (win.C0 * Mathf.Sin(phi));
                    float uR = win.SW + (win.C0 * Mathf.Cos(phi));
                    for (int i = 0; i <= hs; i++)
                    {
                        float u = -uR + (2f * uR * i / hs);
                        float t = win.Theta(w, u);
                        float ca = Mathf.Cos(t);
                        float sa = Mathf.Sin(t);
                        idx[j, i] = Add(new Vector3(ca * r, y, sa * r), new Vector3(ca, 0f, sa),
                            new Vector2((u + uMax) / (2f * uMax), (y - yMin) / (yMax - yMin)));
                    }
                }

                for (int j = 0; j < rows - 1; j++)
                {
                    for (int i = 0; i < hs; i++)
                    {
                        Quad(idx[j, i], idx[j, i + 1], idx[j + 1, i + 1], idx[j + 1, i], sub);
                    }
                }
            }

            // ── Bolts ────────────────────────────────────────────────────

            public void VerticalBolt(float angle, float r, float y, float headRadius, float headHeight)
            {
                const int Sides = 6;
                float ca = Mathf.Cos(angle);
                float sa = Mathf.Sin(angle);
                var center = new Vector3(ca * r, y, sa * r);
                var bottom = new int[Sides + 1];
                var top = new int[Sides + 1];
                for (int i = 0; i <= Sides; i++)
                {
                    float a = angle + (Tau * (i % Sides) / Sides);
                    Vector3 side = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    Vector3 p = center + (side * headRadius);
                    float u = a * headRadius / tile;
                    bottom[i] = Add(p, side, new Vector2(u, y / tile));
                    top[i] = Add(p + (Vector3.up * headHeight), side,
                        new Vector2(u, (y + headHeight) / tile));
                }

                for (int i = 0; i < Sides; i++)
                {
                    Quad(bottom[i], bottom[i + 1], top[i + 1], top[i], SubSteel);
                }

                int cap = Add(center + (Vector3.up * headHeight), Vector3.up, Vector2.zero);
                var rim = new int[Sides];
                for (int i = 0; i < Sides; i++)
                {
                    float a = angle + (Tau * i / Sides);
                    rim[i] = Add(center + (new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * headRadius)
                        + (Vector3.up * headHeight), Vector3.up, Vector2.zero);
                }

                for (int i = 0; i < Sides; i++)
                {
                    Tri(cap, rim[i], rim[(i + 1) % Sides], SubSteel);
                }
            }

            /// <summary>Hex bolt head standing on a cylinder: axis along the radial direction.</summary>
            public void RadialBolt(Vector3 position, Vector3 radial, Vector3 tangent,
                float headRadius, float headHeight)
            {
                const int Sides = 6;
                var baseIdx = new int[Sides + 1];
                var topIdx = new int[Sides + 1];
                for (int i = 0; i <= Sides; i++)
                {
                    float a = Tau * (i % Sides) / Sides;
                    Vector3 side = (tangent * Mathf.Cos(a)) + (Vector3.up * Mathf.Sin(a));
                    Vector3 p = position + (side * headRadius);
                    baseIdx[i] = Add(p, side, Vector2.zero);
                    topIdx[i] = Add(p + (radial * headHeight), side, Vector2.zero);
                }

                for (int i = 0; i < Sides; i++)
                {
                    Quad(baseIdx[i], baseIdx[i + 1], topIdx[i + 1], topIdx[i], SubSteel);
                }

                int cap = Add(position + (radial * headHeight), radial, Vector2.zero);
                var rim = new int[Sides];
                for (int i = 0; i < Sides; i++)
                {
                    float a = Tau * i / Sides;
                    Vector3 side = (tangent * Mathf.Cos(a)) + (Vector3.up * Mathf.Sin(a));
                    rim[i] = Add(position + (side * headRadius) + (radial * headHeight), radial, Vector2.zero);
                }

                for (int i = 0; i < Sides; i++)
                {
                    Tri(cap, rim[i], rim[(i + 1) % Sides], SubSteel);
                }
            }

            // ── One complete window unit ─────────────────────────────────

            public void WindowUnit(WindowLayout win, int w, float radius, float rOc, float rIn,
                bool sealedRing)
            {
                float k = win.K;
                float bez = win.Bez;

                // Exterior: raised bezel with chamfers, black gasket under it.
                Vector3[] e0 = win.Loop3(w, bez, radius);
                Vector3[] e1 = win.Loop3(w, bez * 0.85f, radius + (0.008f * k));
                Vector3[] e2 = win.Loop3(w, bez * 0.45f, radius + (0.008f * k));
                Vector3[] e3 = win.Loop3(w, bez * 0.325f, radius + (0.002f * k));
                Vector3[] e4 = win.Loop3(w, bez * 0.325f, radius - (0.004f * k));
                Vector3[] e5 = win.Loop3(w, 0f, radius - (0.004f * k));
                float rPane1 = radius - (GlassInset * k);
                Vector3[] e6 = win.Loop3(w, 0f, rPane1);

                Vector3[] outRadial0 = win.Radial(w, bez, 1f);
                Vector3[] outRadial1 = win.Radial(w, bez * 0.45f, 1f);
                Vector3[] outRadial2 = win.Radial(w, 0f, 1f);
                Vector3[] intoAperture1 = win.Across(w, bez * 0.325f, -1f);
                Vector3[] intoAperture2 = win.Across(w, 0f, -1f);

                Band(e0, e1, outRadial0, SubFrame);
                Band(e1, e2, outRadial1, SubFrame);
                Band(e2, e3, outRadial1, SubFrame);
                Band(e3, e4, intoAperture1, SubFrame);
                Band(e4, e5, outRadial2, SubGasket);
                Band(e5, e6, intoAperture2, SubGasket);

                // Outer pane, reveal, inner pane.
                Pane(win, w, rPane1, SubGlass);
                float rInner = rIn - (0.004f * k);
                Vector3[] j0 = win.Loop3(w, 0f, rPane1);
                Vector3[] j1 = win.Loop3(w, 0f, rInner);
                Band(j0, j1, intoAperture2, SubRecess);
                Pane(win, w, rIn + 0.014f, SubGlass);

                // Interior: trim ring that stands 4 mm proud of the liner.
                Vector3[] t0 = win.Loop3(w, 0f, rInner);
                Vector3[] t1 = win.Loop3(w, bez * 0.325f, rInner);
                Vector3[] t2 = win.Loop3(w, bez, rIn);
                Vector3[] inRadial0 = win.Radial(w, 0f, -1f);
                Vector3[] inRadial1 = win.Radial(w, bez * 0.325f, -1f);
                Band(t0, t1, inRadial0, SubFrame);
                Band(t1, t2, inRadial1, SubFrame);

                // The window box seen from the open cavity: a solid frame wall.
                Vector3[] f0 = win.Loop3(w, bez, rOc);
                Vector3[] f1 = win.Loop3(w, bez, rIn);
                Band(f0, f1, win.Across(w, bez, 1f), SubFrame);

                // Weld bead around the trim ring (invisible until the weld glows).
                if (sealedRing)
                {
                    Vector3[] s0 = win.Loop3(w, bez + (0.014f * k), rIn - 0.0006f);
                    Vector3[] s1 = win.Loop3(w, bez, rIn - 0.0006f);
                    Band(s0, s1, win.Radial(w, bez, -1f), SubWeld);
                }

                // Bolts on the bezel plateau.
                float plateau = bez * 0.65f;
                Vector3[] line = win.Loop3(w, plateau, radius + (0.008f * k));
                float length = 0f;
                for (int i = 0; i < line.Length; i++)
                {
                    length += (line[(i + 1) % line.Length] - line[i]).magnitude;
                }

                float pitch = Mathf.Clamp(length / 28f, 0.10f, 0.30f);
                int count = Mathf.Max(8, Mathf.RoundToInt(length / pitch));
                float step = length / count;
                float next = step * 0.5f;
                float walked = 0f;
                for (int i = 0; i < line.Length && next < length; i++)
                {
                    Vector3 p0 = line[i];
                    Vector3 p1 = line[(i + 1) % line.Length];
                    float seg = (p1 - p0).magnitude;
                    while (next <= walked + seg && next < length)
                    {
                        float f = seg > 1e-6f ? (next - walked) / seg : 0f;
                        Vector3 p = Vector3.Lerp(p0, p1, f);
                        Vector3 radial = new Vector3(p.x, 0f, p.z).normalized;
                        Vector3 tangent = new Vector3(-radial.z, 0f, radial.x);
                        RadialBolt(p, radial, tangent, 0.0045f * k, 0.003f * k);
                        next += step;
                    }

                    walked += seg;
                }
            }
        }
    }
}
