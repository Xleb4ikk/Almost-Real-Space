using System.Collections.Generic;
using UnityEngine;

namespace Galilego.Spacecraft
{
    /// <summary>
    /// Shape of the M-06 arc shelf: a flat annular sector mounted against the
    /// inner wall of a hull ring. Radius is the WALL radius (the shelf's outer
    /// edge), ArcLength is measured along that wall, Depth is how far the shelf
    /// reaches toward the ship axis.
    /// </summary>
    public readonly struct ShelfShape
    {
        public readonly float Radius;
        public readonly float ArcLength;
        public readonly float Depth;
        public readonly float Thickness;
        public readonly int Segments;

        public ShelfShape(float radius, float arcLength, float depth, float thickness = ShelfMesh.Thickness,
            int segments = 0)
        {
            Radius = Mathf.Max(0.12f, radius);
            Depth = Mathf.Clamp(depth, 0.02f, Radius - 0.02f);
            ArcLength = Mathf.Clamp(arcLength, 0.1f, 2f * Mathf.PI * Radius);
            Thickness = Mathf.Clamp(thickness, 0.012f, 0.20f);
            Segments = segments > 0
                ? Mathf.Clamp(segments, 8, 320)
                : Mathf.Clamp(Mathf.CeilToInt(ArcLength / 0.055f), 8, 320);
        }

        /// <summary>Free inner edge of the shelf (the edge of the central hole).</summary>
        public float InnerRadius
        {
            get { return Mathf.Max(0.02f, Radius - Depth); }
        }

        /// <summary>Full sector angle, radians (2π — a complete ring).</summary>
        public float Angle
        {
            get { return ArcLength / Mathf.Max(0.05f, Radius); }
        }

        public float HalfAngle
        {
            get { return Angle * 0.5f; }
        }

        public bool FullRing
        {
            get { return Angle >= (2f * Mathf.PI) - 1e-3f; }
        }
    }

    /// <summary>
    /// Procedural M-06 arc shelf. One welded aluminium sector with:
    ///  * one continuous anti-slip deck (no through-grooves that read as slits);
    ///  * a rounded trim bar around the free perimeter;
    ///  * a bolted mounting rail along the hull wall;
    ///  * radial brackets, a curved under-beam and a dark underside.
    ///
    /// The mesh is built in local axes: Y is the ring axis, the shelf's top face
    /// is y = 0, and local +X is the CENTRE of the arc. The part pivot is the
    /// ring centre at the top-face height, so the mesh hangs from the deck down.
    /// Three submeshes: 0 deck, 1 frame, 2 bolts.
    /// </summary>
    public static class ShelfMesh
    {
        public const int SubDeck = 0;
        public const int SubFrame = 1;
        public const int SubBolt = 2;
        public const int SubmeshCount = 3;

        /// <summary>Deck thickness, m (a composite sandwich deck).</summary>
        public const float Thickness = 0.06f;

        public const float DefaultArc = 2f;
        public const float DefaultDepth = 1f;
        public const float MinArc = 0.5f;
        public const float MinDepth = 0.20f;

        /// <summary>Smallest central hole radius the player may leave, m.</summary>
        public const float MinHoleRadius = 0.5f;

        public const float TrimWidth = 0.052f;
        public const float TrimHeight = 0.034f;
        private const float TextureTile = 0.5f;

        private const double DeckKgPerM2 = 17d;
        private const double SteelKgPerMeter = 3.4d;
        private const double BracketKg = 7.5d;

        /// <summary>Fill an existing mesh (reused — HDRP does not like destroyed meshes).</summary>
        public static void Fill(Mesh target, ShelfShape shape)
        {
            if (target == null)
            {
                return;
            }

            var b = new Builder(shape);
            BuildDeck(b, shape);
            BuildTrim(b, shape);
            BuildFrame(b, shape);
            BuildBolts(b, shape);

            target.Clear();
            target.name = shape.FullRing
                ? "Shelf_Ring_" + shape.Radius.ToString("F2")
                : "Shelf_Arc_" + shape.ArcLength.ToString("F2");
            target.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            target.SetVertices(b.Vertices);
            target.SetNormals(b.Normals);
            target.SetUVs(0, b.Uvs);
            target.subMeshCount = SubmeshCount;
            for (int i = 0; i < SubmeshCount; i++)
            {
                target.SetTriangles(b.Triangles[i], i, false);
            }

            target.RecalculateTangents();
            target.RecalculateBounds();
        }

        // ─── Deck and walls ─────────────────────────────────────────────────

        private static void BuildDeck(Builder b, ShelfShape s)
        {
            float outer = Mathf.Max(0.1f, s.Radius - 0.002f);
            float inner = Mathf.Max(0.03f, s.InnerRadius);
            float a0 = -s.HalfAngle;
            float a1 = s.HalfAngle;
            int seg = s.Segments;

            // One continuous walking surface. The old 4 mm panel grooves read as
            // cut-through slits from above (the player sees the dark underside
            // through them), so the top is a single smooth deck; the trim and the
            // tread texture carry the panelling instead.
            b.SectorTop(SubDeck, inner, outer, a0, a1, 0f, true, seg);

            // Underside (dark frame paint).
            b.SectorTop(SubFrame, inner, outer, a0, a1, -s.Thickness, false, seg);

            // Outer edge against the ring liner, inner edge over the hole.
            b.CylinderWall(SubDeck, outer, 0f, -s.Thickness, a0, a1, true, seg);
            b.CylinderWall(SubDeck, inner, 0f, -s.Thickness, a0, a1, false, seg);

            if (!s.FullRing)
            {
                b.RadialWall(SubDeck, inner, outer, a0, 0f, -s.Thickness, -1f, 2);
                b.RadialWall(SubDeck, inner, outer, a1, 0f, -s.Thickness, 1f, 2);
            }
        }

        // ─── Rounded trim around the free perimeter ─────────────────────────

        private static void BuildTrim(Builder b, ShelfShape s)
        {
            float inner = Mathf.Max(0.03f, s.InnerRadius);
            float outer = Mathf.Max(0.1f, s.Radius - 0.002f);
            float rIn = inner + (TrimWidth * 0.5f);
            float rOut = outer - (TrimWidth * 0.5f);
            if (rOut <= rIn + 0.02f)
            {
                return;
            }

            // Rounded low-profile bar: flat foot sunk 4 mm into the deck.
            var profile = new[]
            {
                new Vector2(-TrimWidth * 0.5f, -0.004f),
                new Vector2(-TrimWidth * 0.5f, 0.016f),
                new Vector2(-TrimWidth * 0.30f, 0.028f),
                new Vector2(0f, TrimHeight),
                new Vector2(TrimWidth * 0.30f, 0.028f),
                new Vector2(TrimWidth * 0.5f, 0.016f),
                new Vector2(TrimWidth * 0.5f, -0.004f),
            };

            if (s.FullRing)
            {
                b.SweepClosed(SubFrame, Circle(rIn, s.Segments), profile);
                b.SweepClosed(SubFrame, Circle(rOut, s.Segments), profile);
                return;
            }

            // One closed path around the U-shaped free edge: inner arc, radial
            // end, outer arc, radial end. The sharp corners miter themselves
            // through the per-point lateral direction, so there is no gap.
            float mid = (rIn + rOut) * 0.5f;
            float inset = Mathf.Min(s.HalfAngle * 0.35f, TrimWidth / (2f * Mathf.Max(0.1f, mid)));
            float from = -s.HalfAngle + inset;
            float to = s.HalfAngle - inset;
            var path = new List<Vector3>();
            const int arcSteps = 24;
            const int radialSteps = 2;
            for (int i = 0; i <= arcSteps; i++)
            {
                float a = Mathf.Lerp(from, to, i / (float)arcSteps);
                path.Add(Polar(rIn, a));
            }

            for (int i = 1; i <= radialSteps; i++)
            {
                float r = Mathf.Lerp(rIn, rOut, i / (float)radialSteps);
                path.Add(Polar(r, to));
            }

            for (int i = 1; i <= arcSteps; i++)
            {
                float a = Mathf.Lerp(to, from, i / (float)arcSteps);
                path.Add(Polar(rOut, a));
            }

            for (int i = 1; i < radialSteps; i++)
            {
                float r = Mathf.Lerp(rOut, rIn, i / (float)radialSteps);
                path.Add(Polar(r, from));
            }

            b.SweepClosed(SubFrame, path, profile);
        }

        // ─── Understructure ─────────────────────────────────────────────────

        private static void BuildFrame(Builder b, ShelfShape s)
        {
            float outer = Mathf.Max(0.1f, s.Radius);
            float inner = Mathf.Max(0.03f, s.InnerRadius);
            float a0 = -s.HalfAngle;
            float a1 = s.HalfAngle;
            float top = -s.Thickness;

            // A very shallow ledge has no room for the rail and the brackets:
            // the deck and its trim are enough.
            if (outer - inner < 0.12f)
            {
                return;
            }

            // Mounting rail against the hull wall, below the deck.
            float railOuter = Mathf.Min(outer - 0.012f, outer - 0.01f);
            float railInner = Mathf.Max(inner + 0.02f, railOuter - 0.045f);
            b.SectorSolid(SubFrame, railInner, railOuter, a0, a1, top - 0.10f, top + 0.002f,
                s.Segments, !s.FullRing);

            // Curved under-beam along the free inner edge.
            float beamInner = Mathf.Min(inner + 0.02f, inner + 0.06f);
            float beamOuter = Mathf.Min(beamInner + 0.048f, outer - 0.02f);
            b.SectorSolid(SubFrame, beamInner, beamOuter, a0, a1, top - 0.050f, top + 0.001f,
                s.Segments, !s.FullRing);

            // Second longitudinal beam mid-span: the underside reads as a structure.
            if (outer - inner > 0.55f)
            {
                float mid = (inner + outer) * 0.5f;
                if (mid > beamOuter + 0.08f && mid < railInner - 0.08f)
                {
                    b.SectorSolid(SubFrame, mid - 0.022f, mid + 0.022f, a0, a1,
                        top - 0.040f, top + 0.001f, s.Segments, !s.FullRing);
                }
            }

            // Radial brackets: a vertical leg on the wall, a horizontal leg under
            // the deck and a diagonal brace. Bracket bolts are added later.
            int brackets = Mathf.Clamp(Mathf.RoundToInt(s.ArcLength / 1.15f), 1, 14);
            float bracketAngle = s.Angle / brackets;
            for (int i = 0; i < brackets; i++)
            {
                float a = a0 + ((i + 0.5f) * bracketAngle);
                if (s.FullRing && i == brackets - 1)
                {
                    a = a1 - (bracketAngle * 0.5f);
                }

                Vector3 leg = Polar((railInner + railOuter) * 0.5f, a) + (Vector3.up * (top - 0.115f));
                b.Box(SubFrame, leg, Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 0f),
                    new Vector3(0.030f, 0.21f, 0.070f));

                float hInner = beamOuter + 0.04f;
                float hOuter = railInner - 0.005f;
                if (hOuter > hInner + 0.1f)
                {
                    float hm = (hInner + hOuter) * 0.5f;
                    b.Box(SubFrame, Polar(hm, a) + (Vector3.up * (top - 0.021f)),
                        Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 0f),
                        new Vector3(hOuter - hInner, 0.038f, 0.052f));
                }

                Vector3 braceA = Polar(railInner + 0.012f, a) + (Vector3.up * (top - 0.205f));
                Vector3 braceB = Polar(beamOuter + 0.10f, a) + (Vector3.up * (top - 0.020f));
                b.Beam(SubFrame, braceA, braceB, 0.034f, 0.014f);
            }
        }

        // ─── Bolt heads ─────────────────────────────────────────────────────

        private static void BuildBolts(Builder b, ShelfShape s)
        {
            float outer = Mathf.Max(0.1f, s.Radius);
            float inner = Mathf.Max(0.03f, s.InnerRadius);
            float a0 = -s.HalfAngle;
            float a1 = s.HalfAngle;
            bool hasTrim = (outer - TrimWidth * 0.5f) > (inner + TrimWidth * 0.5f + 0.02f);
            bool hasFrame = (outer - inner) >= 0.12f;

            // Trim screws around the free edge.
            float trimR = inner + (TrimWidth * 0.5f);
            int trimCount = Mathf.Clamp(Mathf.RoundToInt(s.ArcLength / 0.45f), 2, 96);
            for (int i = 0; hasTrim && i < trimCount; i++)
            {
                float t = (i + 0.5f) / trimCount;
                float a = Mathf.Lerp(a0, a1, t);
                if (!s.FullRing && (t < 0.012f || t > 0.988f))
                {
                    continue;
                }

                Vector3 pnt = Polar(trimR, a) + (Vector3.up * (TrimHeight - 0.001f));
                b.Bolt(SubBolt, pnt, Vector3.up, 0.0085f, 0.0045f);
            }

            if (!hasFrame)
            {
                return;
            }

            // Wall-rail bolts, heads facing the bore (inward).
            float rail = outer - 0.034f;
            int railCount = Mathf.Clamp(Mathf.RoundToInt(s.ArcLength / 0.36f), 2, 120);
            for (int i = 0; i < railCount; i++)
            {
                float a = Mathf.Lerp(a0, a1, (i + 0.5f) / railCount);
                Vector3 pnt = Polar(rail, a) + (Vector3.up * (-s.Thickness - 0.062f));
                Vector3 axis = -new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                b.Bolt(SubBolt, pnt, axis, 0.013f, 0.012f);
            }

            // Larger bracket bolts on the vertical legs.
            int brackets = Mathf.Clamp(Mathf.RoundToInt(s.ArcLength / 1.15f), 1, 14);
            float bracketAngle = s.Angle / brackets;
            for (int i = 0; i < brackets; i++)
            {
                float a = a0 + ((i + 0.5f) * bracketAngle);
                Vector3 pnt = Polar(outer - 0.055f, a) + (Vector3.up * (-s.Thickness - 0.11f));
                Vector3 axis = -new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                b.Bolt(SubBolt, pnt, axis, 0.017f, 0.014f);
            }
        }

        // ─── Mass estimate ──────────────────────────────────────────────────

        /// <summary>
        /// Mass of the shelf from the same features the mesh builds: deck area,
        /// perimeter trim, wall rail, longitudinal beams and brackets.
        /// </summary>
        public static double EstimateMassKg(float radius, float depth, float arcLength)
        {
            float r = Mathf.Max(0.12f, radius);
            float d = Mathf.Clamp(depth, 0.02f, r - 0.02f);
            float arc = Mathf.Clamp(arcLength, 0.1f, 2f * Mathf.PI * r);
            float rIn = Mathf.Max(0.02f, r - d);
            float sector = arc / r;
            double area = 0.5d * sector * ((r * r) - (rIn * rIn));
            double deck = area * DeckKgPerM2;
            double trimLength = (2d * arc) + (2d * d);
            double steel = trimLength * SteelKgPerMeter;
            steel += arc * 5.2d;                       // wall rail + two under-beams
            int brackets = Mathf.Clamp(Mathf.RoundToInt(arc / 1.15f), 1, 14);
            steel += brackets * BracketKg;
            return deck + steel;
        }

        // ─── Builder ────────────────────────────────────────────────────────

        private sealed class Builder
        {
            public readonly List<Vector3> Vertices = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<Vector2> Uvs = new List<Vector2>();
            public readonly List<int>[] Triangles =
            {
                new List<int>(), new List<int>(), new List<int>(),
            };

            private readonly ShelfShape shape;

            public Builder(ShelfShape shape)
            {
                this.shape = shape;
            }

            private static Vector3 Polar(float radius, float angle)
            {
                return new Vector3(radius * Mathf.Cos(angle), 0f, radius * Mathf.Sin(angle));
            }

            private int Add(Vector3 position, Vector3 normal, Vector2 uv)
            {
                Vertices.Add(position);
                Normals.Add(normal);
                Uvs.Add(uv);
                return Vertices.Count - 1;
            }

            private void Tri(int sub, int a, int b, int c)
            {
                Triangles[sub].Add(a);
                Triangles[sub].Add(b);
                Triangles[sub].Add(c);
            }

            private Vector2 Planar(Vector3 p)
            {
                return new Vector2(p.x / TextureTile, p.z / TextureTile);
            }

            private Vector2 DeckUv(float radius, float angle)
            {
                float uRadius = Mathf.Max(0.1f, (shape.InnerRadius + shape.Radius) * 0.5f);
                return new Vector2(angle * uRadius / TextureTile, radius / TextureTile);
            }

            /// <summary>Flat quad, winding fixed by the desired normal.</summary>
            public void Quad(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
            {
                Vector3 cross = Vector3.Cross(b - a, c - a);
                if (cross.sqrMagnitude < 1e-12f)
                {
                    cross = Vector3.Cross(c - a, d - a);
                }

                if (normal.sqrMagnitude < 1e-8f)
                {
                    normal = cross.sqrMagnitude > 1e-12f ? cross.normalized : Vector3.up;
                }

                if (Vector3.Dot(cross, normal) < 0f)
                {
                    Vector3 swap = b;
                    b = d;
                    d = swap;
                }

                int ia = Add(a, normal, Planar(a));
                int ib = Add(b, normal, Planar(b));
                int ic = Add(c, normal, Planar(c));
                int id = Add(d, normal, Planar(d));
                Tri(sub, ia, ib, ic);
                Tri(sub, ia, ic, id);
            }

            private void QuadUv(int sub, Vector3 a, Vector2 ua, Vector3 b, Vector2 ub,
                Vector3 c, Vector2 uc, Vector3 d, Vector2 ud, Vector3 normal)
            {
                Vector3 cross = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(cross, normal) < 0f)
                {
                    Vector3 swap = b;
                    b = d;
                    d = swap;
                    Vector2 su = ub;
                    ub = ud;
                    ud = su;
                }

                int ia = Add(a, normal, ua);
                int ib = Add(b, normal, ub);
                int ic = Add(c, normal, uc);
                int id = Add(d, normal, ud);
                Tri(sub, ia, ib, ic);
                Tri(sub, ia, ic, id);
            }

            /// <summary>Horizontal annular sector (top or bottom face).</summary>
            public void SectorTop(int sub, float r0, float r1, float a0, float a1, float y,
                bool up, int segments)
            {
                segments = Mathf.Max(1, segments);
                Vector3 normal = up ? Vector3.up : Vector3.down;
                for (int i = 0; i < segments; i++)
                {
                    float t0 = i / (float)segments;
                    float t1 = (i + 1) / (float)segments;
                    float aa = Mathf.Lerp(a0, a1, t0);
                    float ab = Mathf.Lerp(a0, a1, t1);
                    Vector3 p00 = Polar(r0, aa) + (Vector3.up * y);
                    Vector3 p01 = Polar(r0, ab) + (Vector3.up * y);
                    Vector3 p10 = Polar(r1, aa) + (Vector3.up * y);
                    Vector3 p11 = Polar(r1, ab) + (Vector3.up * y);
                    QuadUv(sub, p00, DeckUv(r0, aa), p01, DeckUv(r0, ab),
                        p11, DeckUv(r1, ab), p10, DeckUv(r1, aa), normal);
                }
            }

            /// <summary>Vertical wall at a constant radius.</summary>
            public void CylinderWall(int sub, float radius, float y0, float y1, float a0, float a1,
                bool outward, int segments)
            {
                segments = Mathf.Max(1, segments);
                for (int i = 0; i < segments; i++)
                {
                    float aa = Mathf.Lerp(a0, a1, i / (float)segments);
                    float ab = Mathf.Lerp(a0, a1, (i + 1) / (float)segments);
                    Vector3 p00 = Polar(radius, aa) + (Vector3.up * y0);
                    Vector3 p01 = Polar(radius, ab) + (Vector3.up * y0);
                    Vector3 p10 = Polar(radius, aa) + (Vector3.up * y1);
                    Vector3 p11 = Polar(radius, ab) + (Vector3.up * y1);
                    float mid = (aa + ab) * 0.5f;
                    Vector3 normal = new Vector3(Mathf.Cos(mid), 0f, Mathf.Sin(mid))
                        * (outward ? 1f : -1f);
                    Quad(sub, p00, p01, p11, p10, normal);
                }
            }

            /// <summary>Vertical wall at a constant angle, from r0 to r1.</summary>
            public void RadialWall(int sub, float r0, float r1, float angle, float y0, float y1,
                float side, int segments)
            {
                segments = Mathf.Max(1, segments);
                Vector3 normal = new Vector3(-Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * side;
                for (int i = 0; i < segments; i++)
                {
                    float ra = Mathf.Lerp(r0, r1, i / (float)segments);
                    float rb = Mathf.Lerp(r0, r1, (i + 1) / (float)segments);
                    Vector3 p00 = Polar(ra, angle) + (Vector3.up * y0);
                    Vector3 p01 = Polar(rb, angle) + (Vector3.up * y0);
                    Vector3 p10 = Polar(ra, angle) + (Vector3.up * y1);
                    Vector3 p11 = Polar(rb, angle) + (Vector3.up * y1);
                    Quad(sub, p00, p01, p11, p10, normal);
                }
            }

            /// <summary>Closed curved box (annular sector solid).</summary>
            public void SectorSolid(int sub, float r0, float r1, float a0, float a1,
                float y0, float y1, int segments, bool caps = true)
            {
                SectorTop(sub, r0, r1, a0, a1, y1, true, segments);
                SectorTop(sub, r0, r1, a0, a1, y0, false, segments);
                CylinderWall(sub, r1, y0, y1, a0, a1, true, segments);
                CylinderWall(sub, r0, y0, y1, a0, a1, false, segments);
                if (caps)
                {
                    RadialWall(sub, r0, r1, a0, y0, y1, -1f, 2);
                    RadialWall(sub, r0, r1, a1, y0, y1, 1f, 2);
                }
            }

            /// <summary>Sweep a closed profile along a closed path (the trim loop).</summary>
            public void SweepClosed(int sub, List<Vector3> path, Vector2[] profile)
            {
                int n = path.Count;
                if (n < 3 || profile.Length < 3)
                {
                    return;
                }

                var lateral = new Vector3[n];
                for (int i = 0; i < n; i++)
                {
                    Vector3 prev = path[(i - 1 + n) % n];
                    Vector3 next = path[(i + 1) % n];
                    Vector3 tangent = next - prev;
                    tangent.y = 0f;
                    if (tangent.sqrMagnitude < 1e-8f)
                    {
                        tangent = Vector3.forward;
                    }

                    tangent.Normalize();
                    lateral[i] = new Vector3(-tangent.z, 0f, tangent.x);
                }

                for (int i = 0; i < n; i++)
                {
                    int j = (i + 1) % n;
                    for (int k = 0; k < profile.Length; k++)
                    {
                        int k2 = (k + 1) % profile.Length;
                        Vector3 p0 = path[i] + (lateral[i] * profile[k].x) + (Vector3.up * profile[k].y);
                        Vector3 p1 = path[i] + (lateral[i] * profile[k2].x) + (Vector3.up * profile[k2].y);
                        Vector3 p2 = path[j] + (lateral[j] * profile[k2].x) + (Vector3.up * profile[k2].y);
                        Vector3 p3 = path[j] + (lateral[j] * profile[k].x) + (Vector3.up * profile[k].y);
                        Quad(sub, p0, p1, p2, p3, Vector3.zero);
                    }
                }
            }

            /// <summary>Box with a full transform (brackets, legs).</summary>
            public void Box(int sub, Vector3 center, Quaternion rotation, Vector3 size)
            {
                Vector3 ex = rotation * new Vector3(size.x * 0.5f, 0f, 0f);
                Vector3 ey = rotation * new Vector3(0f, size.y * 0.5f, 0f);
                Vector3 ez = rotation * new Vector3(0f, 0f, size.z * 0.5f);

                Vector3 p000 = center - ex - ey - ez;
                Vector3 p001 = center - ex - ey + ez;
                Vector3 p010 = center - ex + ey - ez;
                Vector3 p011 = center - ex + ey + ez;
                Vector3 p100 = center + ex - ey - ez;
                Vector3 p101 = center + ex - ey + ez;
                Vector3 p110 = center + ex + ey - ez;
                Vector3 p111 = center + ex + ey + ez;

                Vector3 nx = rotation * Vector3.right;
                Vector3 ny = rotation * Vector3.up;
                Vector3 nz = rotation * Vector3.forward;
                Quad(sub, p100, p101, p111, p110, nx);
                Quad(sub, p000, p010, p011, p001, -nx);
                Quad(sub, p010, p110, p111, p011, ny);
                Quad(sub, p000, p001, p101, p100, -ny);
                Quad(sub, p001, p011, p111, p101, nz);
                Quad(sub, p000, p100, p110, p010, -nz);
            }

            /// <summary>Rectangular beam between two points (diagonal braces).</summary>
            public void Beam(int sub, Vector3 a, Vector3 b, float width, float height)
            {
                Vector3 dir = b - a;
                if (dir.sqrMagnitude < 1e-8f)
                {
                    return;
                }

                dir.Normalize();
                Vector3 side = Vector3.Cross(Vector3.up, dir);
                if (side.sqrMagnitude < 1e-6f)
                {
                    side = Vector3.right;
                }

                side.Normalize();
                Vector3 up = Vector3.Cross(dir, side).normalized;
                Vector3 ws = side * (width * 0.5f);
                Vector3 hu = up * (height * 0.5f);

                Vector3 a0 = a - ws - hu;
                Vector3 a1 = a + ws - hu;
                Vector3 a2 = a + ws + hu;
                Vector3 a3 = a - ws + hu;
                Vector3 b0 = b - ws - hu;
                Vector3 b1 = b + ws - hu;
                Vector3 b2 = b + ws + hu;
                Vector3 b3 = b - ws + hu;

                Quad(sub, a0, a1, b1, b0, -hu.normalized);
                Quad(sub, a3, b3, b2, a2, hu.normalized);
                Quad(sub, a0, b0, b3, a3, -ws.normalized);
                Quad(sub, a1, a2, b2, b1, ws.normalized);
                Quad(sub, a0, a3, a2, a1, -dir);
                Quad(sub, b0, b1, b2, b3, dir);
            }

            /// <summary>Hex bolt head along an arbitrary axis.</summary>
            public void Bolt(int sub, Vector3 center, Vector3 axis, float radius, float height)
            {
                axis.Normalize();
                Vector3 reference = Mathf.Abs(Vector3.Dot(axis, Vector3.up)) > 0.9f
                    ? Vector3.right
                    : Vector3.up;
                Vector3 right = Vector3.Cross(reference, axis).normalized;
                Vector3 up = Vector3.Cross(axis, right).normalized;
                Vector3 h = axis * (height * 0.5f);

                const int sides = 6;
                var bottom = new Vector3[sides];
                var top = new Vector3[sides];
                for (int i = 0; i < sides; i++)
                {
                    float angle = 2f * Mathf.PI * i / sides;
                    Vector3 radial = (right * Mathf.Cos(angle)) + (up * Mathf.Sin(angle));
                    bottom[i] = center - h + (radial * radius);
                    top[i] = center + h + (radial * radius);
                }

                for (int i = 0; i < sides; i++)
                {
                    int j = (i + 1) % sides;
                    Vector3 normal = (bottom[i] + bottom[j] - (center * 2f)).normalized;
                    Quad(sub, bottom[i], bottom[j], top[j], top[i], normal);
                }

                int cb = Add(center - h, -axis, Planar(center));
                int ct = Add(center + h, axis, Planar(center));
                for (int i = 0; i < sides; i++)
                {
                    int j = (i + 1) % sides;
                    int b0 = Add(bottom[i], -axis, Planar(bottom[i]));
                    int b1 = Add(bottom[j], -axis, Planar(bottom[j]));
                    int t0 = Add(top[i], axis, Planar(top[i]));
                    int t1 = Add(top[j], axis, Planar(top[j]));
                    Tri(sub, cb, b1, b0);
                    Tri(sub, ct, t0, t1);
                }
            }
        }

        private static List<Vector3> Circle(float radius, int segments)
        {
            segments = Mathf.Max(8, segments);
            var list = new List<Vector3>(segments);
            for (int i = 0; i < segments; i++)
            {
                float angle = (2f * Mathf.PI * i) / segments;
                list.Add(new Vector3(radius * Mathf.Cos(angle), 0f, radius * Mathf.Sin(angle)));
            }

            return list;
        }

        private static Vector3 Polar(float radius, float angle)
        {
            return new Vector3(radius * Mathf.Cos(angle), 0f, radius * Mathf.Sin(angle));
        }
    }
}
