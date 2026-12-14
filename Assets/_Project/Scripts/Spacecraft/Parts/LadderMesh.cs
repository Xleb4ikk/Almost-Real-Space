using System.Collections.Generic;
using UnityEngine;

namespace Galilego.Spacecraft
{
    /// <summary>Where the ladder stands: what its brackets are bolted to.</summary>
    public enum LadderMount
    {
        /// <summary>Outer skin of a cylindrical part (convex wall, bolted all along).</summary>
        Exterior = 0,

        /// <summary>Bore of a hull ring (concave wall, bolted all along).</summary>
        Interior = 1,

        /// <summary>
        /// Hangs from the free edge of an M-06 deck (the rim of its central hole):
        /// bolted to the rim at the top only, the feet stand on the floor below.
        /// </summary>
        DeckEdge = 2
    }

    /// <summary>
    /// Shape of the ladder. Local axes: Y is up, +Z points at the climber (away
    /// from the wall), +X is to the climber's right. The origin is the wall
    /// contact line at LANDING level (the deck the climber steps onto); the rails
    /// reach Above metres over the landing and Below = Length - Above metres under
    /// it, down to the floor.
    /// </summary>
    public readonly struct LadderShape
    {
        public readonly float Length;
        public readonly float Above;
        public readonly float WallRadius;
        public readonly LadderMount Mount;

        public LadderShape(float length, float above, float wallRadius, LadderMount mount)
        {
            Above = Mathf.Clamp(above, 0.30f, 1.50f);
            Length = Mathf.Clamp(length, Above + LadderMesh.MinBelow, LadderMesh.MaxLength);
            WallRadius = Mathf.Max(LadderMesh.MinWallRadius, wallRadius);
            Mount = mount;
        }

        /// <summary>Rail length under the landing (down to the floor), m.</summary>
        public float Below
        {
            get { return Length - Above; }
        }

        /// <summary>The wall bows toward the climber (bore, deck rim) instead of away.</summary>
        public bool Concave
        {
            get { return Mount != LadderMount.Exterior; }
        }
    }

    /// <summary>Rung and bracket heights of one ladder (all relative to the landing, ≤ 0).</summary>
    public sealed class LadderLayout
    {
        public float[] Rungs;
        public float[] Brackets;
        public float Pitch;
    }

    /// <summary>
    /// Procedural ladder: two round rails with domed tips and a safety-orange band,
    /// round rungs welded into the rails with fillets, bracket clamps with wall
    /// plates and bolts, and foot plates. Rungs are spaced EVENLY between the top
    /// and bottom gap, whatever the length, so the ladder never looks stretched.
    ///
    /// Submeshes: 0 rails, 1 rungs, 2 brackets/feet, 3 bolts, 4 safety paint.
    /// Every joining piece ends INSIDE another solid piece (rung inside the rail,
    /// arm inside the plate and the clamp), never in open air.
    /// </summary>
    public static class LadderMesh
    {
        public const int SubRail = 0;
        public const int SubRung = 1;
        public const int SubBracket = 2;
        public const int SubBolt = 3;
        public const int SubSafety = 4;
        public const int SubmeshCount = 5;

        /// <summary>Rail centre line to the middle of the ladder, m (clear width ≈ 0.50 m).</summary>
        public const float RailHalfSpan = 0.27f;

        public const float RailRadius = 0.022f;
        public const float RungRadius = 0.0145f;

        /// <summary>Rung/rail axis distance from the wall contact line (toe clearance ≈ 0.18 m).</summary>
        public const float Standoff = 0.20f;

        /// <summary>Default rail length over the landing (the grab rails), m.</summary>
        public const float GrabHeight = 0.80f;

        public const float RungPitch = 0.30f;
        public const float TopRungGap = 0.28f;
        public const float BottomRungGap = 0.30f;

        /// <summary>Shortest ladder under the landing: two rungs with a sane pitch, m.</summary>
        public const float MinBelow = 0.90f;

        public const float MaxLength = 40f;

        /// <summary>Flat wall plates need a wall that does not curve away under them.</summary>
        public const float MinWallRadius = 0.50f;

        public const float FootThickness = 0.012f;
        public const float FootSize = 0.13f;

        /// <summary>Longest gap between two bracket pairs, m.</summary>
        public const float BracketSpan = 1.20f;

        private const float PlateHalfWidth = 0.045f;
        private const float PlateHalfThickness = 0.005f;
        private const float ArmHalf = 0.014f;
        private const float ClampRadius = RailRadius + 0.007f;
        private const float ClampHeight = 0.036f;

        private const double AluminiumKgPerM3 = 2700d;
        private const double SteelKgPerM3 = 7850d;

        // ─── Public geometry helpers (builder, colliders, ray tests) ────────

        /// <summary>Half of the overall width including the rails, m.</summary>
        public static float HalfWidth
        {
            get { return RailHalfSpan + RailRadius; }
        }

        /// <summary>Front of the ladder (the outer face of the rails), m from the wall line.</summary>
        public static float FrontZ
        {
            get { return Standoff + RailRadius; }
        }

        /// <summary>Distance of a wall point at lateral offset x from the wall contact line, along +Z.</summary>
        public static float WallZ(LadderShape s, float x)
        {
            float sag = Sag(s.WallRadius, x);
            return s.Concave ? sag : -sag;
        }

        /// <summary>Wall normal (XZ) at lateral x, pointing from the wall into the free space.</summary>
        public static void WallNormal(LadderShape s, float x, out float nx, out float nz)
        {
            float r = s.WallRadius;
            x = Mathf.Clamp(x, -0.9f * r, 0.9f * r);
            float c = Mathf.Sqrt((r * r) - (x * x));
            if (s.Concave)
            {
                nx = -x / r;
                nz = c / r;
            }
            else
            {
                nx = x / r;
                nz = c / r;
            }
        }

        private static float Sag(float radius, float x)
        {
            x = Mathf.Clamp(Mathf.Abs(x), 0f, 0.9f * radius);
            return radius - Mathf.Sqrt((radius * radius) - (x * x));
        }

        /// <summary>Number of rungs for a rail length under the landing.</summary>
        public static int RungCount(float below)
        {
            float span = Mathf.Max(0.05f, below - TopRungGap - BottomRungGap);
            return Mathf.Max(2, Mathf.RoundToInt(span / RungPitch) + 1);
        }

        public static LadderLayout Layout(LadderShape s)
        {
            float below = s.Below;
            int n = RungCount(below);
            float span = below - TopRungGap - BottomRungGap;
            var layout = new LadderLayout { Rungs = new float[n], Pitch = span / (n - 1) };
            for (int i = 0; i < n; i++)
            {
                layout.Rungs[i] = -TopRungGap - (layout.Pitch * i);
            }

            if (s.Mount == LadderMount.DeckEdge)
            {
                // Hung from the deck rim: one bracket pair in the middle of the rim face.
                layout.Brackets = new[] { -0.03f };
            }
            else
            {
                float first = -0.14f;
                float last = -below + 0.16f;
                int count = Mathf.Max(2, Mathf.CeilToInt((first - last) / BracketSpan) + 1);
                layout.Brackets = new float[count];
                for (int i = 0; i < count; i++)
                {
                    layout.Brackets[i] = Mathf.Lerp(first, last, i / (float)(count - 1));
                }
            }

            return layout;
        }

        /// <summary>Approximate mass: aluminium tube rails, aluminium rungs, steel brackets, kg.</summary>
        public static double EstimateMassKg(LadderShape s)
        {
            LadderLayout layout = Layout(s);
            double railArea = System.Math.PI * ((RailRadius * RailRadius) - (0.019d * 0.019d));
            double rails = 2d * s.Length * railArea * AluminiumKgPerM3;
            double rungArea = System.Math.PI * RungRadius * RungRadius;
            double rungs = layout.Rungs.Length * (2d * RailHalfSpan) * rungArea * AluminiumKgPerM3;
            double plate = 2d * PlateHalfWidth * 0.12d * (2d * PlateHalfThickness) * SteelKgPerM3;
            double arm = (Standoff * 2d * ArmHalf * 2d * ArmHalf) * SteelKgPerM3;
            double clamp = System.Math.PI * ((ClampRadius * ClampRadius) - (RailRadius * RailRadius))
                * ClampHeight * SteelKgPerM3;
            double brackets = layout.Brackets.Length * 2d * (plate + arm + clamp);
            double feet = 2d * FootSize * FootSize * FootThickness * SteelKgPerM3;
            return rails + rungs + brackets + feet;
        }

        // ─── Mesh ───────────────────────────────────────────────────────────

        /// <summary>Fill an existing mesh (reused — HDRP does not like destroyed meshes).</summary>
        public static void Fill(Mesh target, LadderShape shape)
        {
            if (target == null)
            {
                return;
            }

            var b = new Builder();
            LadderLayout layout = Layout(shape);
            BuildRails(b, shape);
            BuildRungs(b, shape, layout);
            BuildBrackets(b, shape, layout);
            BuildFeet(b, shape);

            target.Clear();
            target.name = "Ladder_" + shape.Length.ToString("F2") + "_" + shape.Mount;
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

        private static void BuildRails(Builder b, LadderShape s)
        {
            float bottom = -s.Below + FootThickness;
            float top = s.Above - RailRadius;
            for (int side = -1; side <= 1; side += 2)
            {
                var foot = new Vector3(side * RailHalfSpan, bottom, Standoff);
                var tip = new Vector3(side * RailHalfSpan, top, Standoff);

                // Tube with a domed tip. The dome starts exactly where the
                // straight part ends, with the same normals: no visible seam.
                var profile = new List<Builder.Pp>
                {
                    new Builder.Pp(0f, 0f, 0f, -1f),
                    new Builder.Pp(RailRadius, 0f, 0f, -1f),
                    new Builder.Pp(RailRadius, 0f, 1f, 0f),
                };
                const int domeRings = 7;
                float length = top - bottom;
                for (int i = 0; i <= domeRings; i++)
                {
                    float theta = (Mathf.PI * 0.5f) * (1f - (i / (float)domeRings));
                    float sin = Mathf.Sin(theta);
                    float cos = Mathf.Cos(theta);
                    profile.Add(new Builder.Pp(RailRadius * sin, length + (RailRadius * cos), sin, cos));
                }

                b.Lathe(SubRail, foot, Vector3.up, profile, 20, 1f);

                // Safety-orange band near the tip of the grab rail.
                float bandY = s.Above - 0.20f;
                b.Tube(SubSafety, new Vector3(foot.x, bandY, foot.z),
                    new Vector3(foot.x, bandY + 0.055f, foot.z), RailRadius + 0.0028f, 20, true, true);
            }
        }

        private static void BuildRungs(Builder b, LadderShape s, LadderLayout layout)
        {
            // Weld fillet at each rung end: a short cone from the rail surface
            // (slightly fatter than the rung) down to the rung radius.
            const float filletLength = 0.018f;
            const float filletRadius = RungRadius + 0.0075f;
            float railInner = RailHalfSpan - RailRadius + 0.0015f;

            for (int i = 0; i < layout.Rungs.Length; i++)
            {
                float y = layout.Rungs[i];
                b.Tube(SubRung, new Vector3(-RailHalfSpan, y, Standoff),
                    new Vector3(RailHalfSpan, y, Standoff), RungRadius, 14, false, false);

                for (int side = -1; side <= 1; side += 2)
                {
                    var start = new Vector3(side * railInner, y, Standoff);
                    Vector3 toCentre = new Vector3(-side, 0f, 0f);
                    float slope = (filletRadius - RungRadius) / filletLength;
                    float norm = 1f / Mathf.Sqrt(1f + (slope * slope));
                    var profile = new List<Builder.Pp>
                    {
                        new Builder.Pp(filletRadius, 0f, norm, slope * norm),
                        new Builder.Pp(RungRadius, filletLength, norm, slope * norm),
                    };
                    b.Lathe(SubRung, start, toCentre, profile, 14, 1f);
                }
            }
        }

        private static void BuildBrackets(Builder b, LadderShape s, LadderLayout layout)
        {
            bool rimOnly = s.Mount == LadderMount.DeckEdge;
            float halfHeight = rimOnly ? 0.025f : 0.060f;

            for (int i = 0; i < layout.Brackets.Length; i++)
            {
                float y = layout.Brackets[i];
                for (int side = -1; side <= 1; side += 2)
                {
                    float x = side * RailHalfSpan;
                    float wallZ = WallZ(s, x);
                    WallNormal(s, x, out float nx, out float nz);

                    // Orthonormal frame of the wall plate: az — out of the wall,
                    // ay — up, ax = ay × az (so ax × ay = az).
                    var az = new Vector3(nx, 0f, nz);
                    var ay = Vector3.up;
                    Vector3 ax = Vector3.Cross(ay, az);

                    var wallPoint = new Vector3(x, y, wallZ);
                    Vector3 plateCenter = wallPoint + (az * PlateHalfThickness);
                    b.Box(SubBracket, plateCenter, ax, ay, az,
                        PlateHalfWidth, halfHeight, PlateHalfThickness);

                    // Four bolt heads on the plate face.
                    Vector3 face = plateCenter + (az * PlateHalfThickness);
                    float bx = PlateHalfWidth - 0.017f;
                    float by = halfHeight - 0.017f;
                    for (int sx = -1; sx <= 1; sx += 2)
                    {
                        for (int sy = -1; sy <= 1; sy += 2)
                        {
                            if (rimOnly && sy > 0)
                            {
                                // The rim face is only 60 mm tall: two bolts fit, not four.
                                continue;
                            }

                            b.Prism(SubBolt, face + (ax * (sx * bx)) + (ay * (sy * by)), az,
                                0.0075f, 0.0065f, 6);
                        }
                    }

                    // Arm from inside the plate to the rail axis (ends inside both).
                    Vector3 from = plateCenter;
                    var to = new Vector3(x, y, Standoff);
                    Vector3 d = to - from;
                    float armLength = d.magnitude;
                    Vector3 dir = d / armLength;
                    Vector3 armUp = Vector3.up;
                    Vector3 armRight = Vector3.Cross(armUp, dir);
                    b.Box(SubBracket, (from + to) * 0.5f, armRight, armUp, dir,
                        ArmHalf, ArmHalf, armLength * 0.5f);

                    // Clamp collar around the rail.
                    b.Tube(SubBracket, new Vector3(x, y - (ClampHeight * 0.5f), Standoff),
                        new Vector3(x, y + (ClampHeight * 0.5f), Standoff), ClampRadius, 20, true, true);
                }
            }
        }

        private static void BuildFeet(Builder b, LadderShape s)
        {
            float floor = -s.Below;
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * RailHalfSpan;
                float half = FootSize * 0.5f;
                b.Box(SubBracket, new Vector3(x, floor + (FootThickness * 0.5f), Standoff),
                    Vector3.right, Vector3.up, Vector3.forward, half, FootThickness * 0.5f, half);

                // Collar welded around the rail foot.
                b.Tube(SubBracket, new Vector3(x, floor + FootThickness - 0.002f, Standoff),
                    new Vector3(x, floor + FootThickness + 0.030f, Standoff), RailRadius + 0.011f, 20, false, true);

                float top = floor + FootThickness;
                float k = half - 0.017f;
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        b.Prism(SubBolt, new Vector3(x + (sx * k), top, Standoff + (sz * k)),
                            Vector3.up, 0.0085f, 0.007f, 6);
                    }
                }
            }
        }

        // ─── Geometry builder ───────────────────────────────────────────────

        internal sealed class Builder
        {
            /// <summary>Lathe profile point: radius, distance along the axis, normal (radial, axial).</summary>
            internal readonly struct Pp
            {
                public readonly float R;
                public readonly float A;
                public readonly float Nr;
                public readonly float Na;

                public Pp(float r, float a, float nr, float na)
                {
                    R = r;
                    A = a;
                    Nr = nr;
                    Na = na;
                }
            }

            public readonly List<Vector3> Vertices = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<Vector2> Uvs = new List<Vector2>();
            public readonly List<int>[] Triangles = new List<int>[SubmeshCount];

            public Builder()
            {
                for (int i = 0; i < SubmeshCount; i++)
                {
                    Triangles[i] = new List<int>();
                }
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
                List<int> t = Triangles[sub];
                t.Add(a);
                t.Add(b);
                t.Add(c);
            }

            /// <summary>Two perpendicular unit vectors with u × v = axis.</summary>
            private static void Basis(Vector3 axis, out Vector3 u, out Vector3 v)
            {
                Vector3 reference = Mathf.Abs(axis.y) < 0.99f ? Vector3.up : Vector3.right;
                u = (reference - (axis * Vector3.Dot(reference, axis))).normalized;
                v = Vector3.Cross(axis, u);
            }

            /// <summary>
            /// Surface of revolution around an axis. The profile runs from the start
            /// toward the end; faces look to the side the normals point to when the
            /// profile is walked with its outside on the right of (radius, axis).
            /// Duplicate a point with two normals for a sharp edge.
            /// </summary>
            public void Lathe(int sub, Vector3 origin, Vector3 axis, List<Pp> profile, int segments,
                float uvScale)
            {
                axis = axis.normalized;
                Basis(axis, out Vector3 u, out Vector3 v);
                int ring = segments + 1;
                int first = Vertices.Count;
                for (int p = 0; p < profile.Count; p++)
                {
                    Pp pt = profile[p];
                    for (int j = 0; j <= segments; j++)
                    {
                        float phi = (2f * Mathf.PI * j) / segments;
                        Vector3 dir = (u * Mathf.Cos(phi)) + (v * Mathf.Sin(phi));
                        Vector3 position = origin + (axis * pt.A) + (dir * pt.R);
                        Vector3 normal = ((dir * pt.Nr) + (axis * pt.Na)).normalized;
                        Add(position, normal, new Vector2((j / (float)segments) * uvScale, pt.A * uvScale));
                    }
                }

                for (int p = 0; p + 1 < profile.Count; p++)
                {
                    Pp a = profile[p];
                    Pp c = profile[p + 1];
                    float dr = c.R - a.R;
                    float da = c.A - a.A;
                    if ((dr * dr) + (da * da) < 1e-10f)
                    {
                        continue;
                    }

                    // A ring of radius 0 (cap centre, dome pole) collapses to a point:
                    // the triangle that would touch it twice has no area, skip it.
                    bool startIsPoint = a.R < 1e-6f;
                    bool endIsPoint = c.R < 1e-6f;
                    for (int j = 0; j < segments; j++)
                    {
                        int a0 = first + (p * ring) + j;
                        int a1 = a0 + 1;
                        int c0 = first + ((p + 1) * ring) + j;
                        int c1 = c0 + 1;
                        if (!startIsPoint)
                        {
                            Tri(sub, a0, a1, c0);
                        }

                        if (!endIsPoint)
                        {
                            Tri(sub, a1, c1, c0);
                        }
                    }
                }
            }

            /// <summary>Straight tube (or solid rod) between two points, optional flat caps.</summary>
            public void Tube(int sub, Vector3 p0, Vector3 p1, float radius, int segments,
                bool capStart, bool capEnd)
            {
                Vector3 d = p1 - p0;
                float length = d.magnitude;
                if (length < 1e-5f)
                {
                    return;
                }

                var profile = new List<Pp>();
                if (capStart)
                {
                    profile.Add(new Pp(0f, 0f, 0f, -1f));
                    profile.Add(new Pp(radius, 0f, 0f, -1f));
                }

                profile.Add(new Pp(radius, 0f, 1f, 0f));
                profile.Add(new Pp(radius, length, 1f, 0f));
                if (capEnd)
                {
                    profile.Add(new Pp(radius, length, 0f, 1f));
                    profile.Add(new Pp(0f, length, 0f, 1f));
                }

                Lathe(sub, p0, d / length, profile, segments, 1f);
            }

            /// <summary>
            /// Box with flat faces. (ax, ay, az) must be an orthonormal frame with
            /// ax × ay = az; half-extents are along those axes.
            /// </summary>
            public void Box(int sub, Vector3 center, Vector3 ax, Vector3 ay, Vector3 az,
                float hx, float hy, float hz)
            {
                Face(sub, center, az, ax, ay, hz, hx, hy);
                Face(sub, center, -az, ay, ax, hz, hy, hx);
                Face(sub, center, ax, ay, az, hx, hy, hz);
                Face(sub, center, -ax, az, ay, hx, hz, hy);
                Face(sub, center, ay, az, ax, hy, hz, hx);
                Face(sub, center, -ay, ax, az, hy, hx, hz);
            }

            /// <summary>One quad: outward normal n, in-plane axes p, q with p × q = n.</summary>
            private void Face(int sub, Vector3 center, Vector3 n, Vector3 p, Vector3 q,
                float hn, float hp, float hq)
            {
                Vector3 origin = center + (n * hn) - (p * hp) - (q * hq);
                Vector3 pe = p * (2f * hp);
                Vector3 qe = q * (2f * hq);
                int a = Add(origin, n, new Vector2(0f, 0f));
                int b = Add(origin + pe, n, new Vector2(2f * hp, 0f));
                int c = Add(origin + pe + qe, n, new Vector2(2f * hp, 2f * hq));
                int d = Add(origin + qe, n, new Vector2(0f, 2f * hq));
                Tri(sub, a, b, c);
                Tri(sub, a, c, d);
            }

            /// <summary>
            /// Flat-shaded prism (hex bolt head) standing on a surface: base at
            /// the point, rising along the axis; the base itself is not built.
            /// </summary>
            public void Prism(int sub, Vector3 baseCenter, Vector3 axis, float radius, float height, int sides)
            {
                axis = axis.normalized;
                Basis(axis, out Vector3 u, out Vector3 v);
                Vector3 top = baseCenter + (axis * height);
                for (int i = 0; i < sides; i++)
                {
                    float a0 = (2f * Mathf.PI * i) / sides;
                    float a1 = (2f * Mathf.PI * (i + 1)) / sides;
                    Vector3 d0 = (u * Mathf.Cos(a0)) + (v * Mathf.Sin(a0));
                    Vector3 d1 = (u * Mathf.Cos(a1)) + (v * Mathf.Sin(a1));
                    Vector3 side = (d0 + d1).normalized;
                    int s00 = Add(baseCenter + (d0 * radius), side, Vector2.zero);
                    int s01 = Add(baseCenter + (d1 * radius), side, Vector2.zero);
                    int s10 = Add(top + (d0 * radius), side, Vector2.zero);
                    int s11 = Add(top + (d1 * radius), side, Vector2.zero);
                    Tri(sub, s00, s01, s10);
                    Tri(sub, s01, s11, s10);

                    int c = Add(top, axis, Vector2.zero);
                    int t0 = Add(top + (d0 * radius), axis, Vector2.zero);
                    int t1 = Add(top + (d1 * radius), axis, Vector2.zero);
                    Tri(sub, c, t0, t1);
                }
            }
        }
    }
}
