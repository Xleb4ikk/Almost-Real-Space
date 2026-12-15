using System.Collections.Generic;
using UnityEngine;

namespace Galilego.Spacecraft
{
    /// <summary>
    /// Geometry of the M-12 wall television: a thin flat panel bent to the bore
    /// of the hull ring it is mounted on. The part frame is the ring frame at
    /// the panel's height: +X points from the ring axis to the middle of the
    /// screen, +Y is up and +Z runs along the wall (to the viewer's left when
    /// looking at the screen from inside the ring).
    ///
    /// Layers, from the viewer (ring axis) toward the wall (larger radius):
    ///   * glossy black bezel face at rFace, with a recessed screen;
    ///   * a satin aluminium chamfer around the outer edge;
    ///   * the dark graphite housing and its chamfered perimeter walls;
    ///   * the screen itself is a separate mesh (UV 0..1) so the tablet / map
    ///     renderers can own its material and texture.
    ///
    /// Body submeshes: 0 body, 1 bezel, 2 trim, 3 accent.
    /// </summary>
    public static class TvMesh
    {
        // Overall housing, measured along the wall at the panel's outer radius.
        public const float Width = 1.15f;
        public const float Height = 0.70f;

        // Wide active screen: 1.04 x 0.60 m (the 512x320 tablet bitmap maps
        // onto it with less than 8 % horizontal stretch).
        public const float ScreenWidth = 1.04f;
        public const float ScreenHeight = 0.60f;

        // Thin flat-panel housing.
        public const float Depth = 0.058f;
        public const float WallGap = 0.003f;
        public const float ScreenRecess = 0.004f;
        public const float Chamfer = 0.008f;
        public const float BackChamfer = 0.007f;

        // Narrowest ring the panel can hug without bending past a semicircle.
        public const float MinBoreRadius = 0.75f;

        /// <summary>Vertical margin kept free between the panel and the ring rims, m.</summary>
        public const float RimMargin = 0.04f;

        public const int SubBody = 0;
        public const int SubBezel = 1;
        public const int SubTrim = 2;
        public const int SubAccent = 3;
        public const int SubmeshCount = 4;

        private const int Segments = 32;

        private const double PanelKgPerM2 = 24d;
        private const double MountKg = 2.2d;

        /// <summary>Outer dimensions of the housing at the reference radius.</summary>
        public static float EstimateMassKg(float wallRadius)
        {
            float r = Mathf.Max(MinBoreRadius, wallRadius);
            float arc = Width * (r - WallGap) / r;
            double area = arc * Height;
            return (float)((area * PanelKgPerM2) + MountKg);
        }

        /// <summary>Radial planes of the housing for a given bore radius.</summary>
        public static void Radii(float wallRadius, out float rBack, out float rEdgeFront,
            out float rFace, out float rScreen)
        {
            float r = Mathf.Max(MinBoreRadius, wallRadius);
            rBack = r - WallGap;
            rFace = rBack - Depth;
            rEdgeFront = rFace + (BackChamfer * 0.65f);
            rScreen = rFace + ScreenRecess;
        }

        public static float HalfAngle(float wallRadius)
        {
            float rBack, rEdgeFront, rFace, rScreen;
            Radii(wallRadius, out rBack, out rEdgeFront, out rFace, out rScreen);
            return (Width * 0.5f) / rBack;
        }

        public static float ScreenHalfAngle(float wallRadius)
        {
            float rBack, rEdgeFront, rFace, rScreen;
            Radii(wallRadius, out rBack, out rEdgeFront, out rFace, out rScreen);
            return (ScreenWidth * 0.5f) / rScreen;
        }

        public static float FrontRadius(float wallRadius)
        {
            float rBack, rEdgeFront, rFace, rScreen;
            Radii(wallRadius, out rBack, out rEdgeFront, out rFace, out rScreen);
            return rFace;
        }

        public static float ScreenRadius(float wallRadius)
        {
            float rBack, rEdgeFront, rFace, rScreen;
            Radii(wallRadius, out rBack, out rEdgeFront, out rFace, out rScreen);
            return rScreen;
        }

        public static float BackRadius(float wallRadius)
        {
            float rBack, rEdgeFront, rFace, rScreen;
            Radii(wallRadius, out rBack, out rEdgeFront, out rFace, out rScreen);
            return rBack;
        }

        // ─── Body mesh ──────────────────────────────────────────────────────

        public static void FillBody(Mesh target, float wallRadius)
        {
            if (target == null)
            {
                return;
            }

            float rBack, rEdgeFront, rFace, rScreen;
            Radii(wallRadius, out rBack, out rEdgeFront, out rFace, out rScreen);

            var b = new Builder();
            float halfBody = (Width * 0.5f) / rBack;
            float halfH = Height * 0.5f;
            float chamferY = Chamfer;
            float chamferAngle = Chamfer / rFace;
            float halfBevel = Mathf.Max(0.01f, halfBody - chamferAngle);
            float halfBevelY = Mathf.Max(0.02f, halfH - chamferY);
            float halfScreen = (ScreenWidth * 0.5f) / rScreen;
            float halfScreenY = ScreenHeight * 0.5f;

            // Housing: back face facing the wall, perimeter walls from the wall
            // to the chamfer.
            AddCurvedRect(b, SubBody, rBack, rBack, -halfBody, halfBody, -halfH, halfH,
                Segments, false);

            AddSideWall(b, SubBody, rBack, rEdgeFront, halfBody, -halfH, halfH, true);
            AddSideWall(b, SubBody, rBack, rEdgeFront, -halfBody, -halfH, halfH, false);
            AddTopBottomWall(b, SubBody, rBack, rEdgeFront, -halfBody, halfBody, halfH, true);
            AddTopBottomWall(b, SubBody, rBack, rEdgeFront, -halfBody, halfBody, -halfH, false);

            // Satin chamfer: four trapezoids around the perimeter, outer edge at
            // rEdgeFront, inner edge at the bezel face.
            BuildChamfer(b, rEdgeFront, rFace, halfBody, halfH, halfBevel, halfBevelY);

            // Glossy black bezel face between the chamfer and the screen aperture.
            AddCurvedRect(b, SubBezel, rFace, rFace, -halfBevel, halfBevel, halfScreenY, halfBevelY,
                Segments, true);
            AddCurvedRect(b, SubBezel, rFace, rFace, -halfBevel, halfBevel, -halfBevelY, -halfScreenY,
                Segments, true);
            AddCurvedRect(b, SubBezel, rFace, rFace, halfScreen, halfBevel, -halfScreenY, halfScreenY,
                2, true);
            AddCurvedRect(b, SubBezel, rFace, rFace, -halfBevel, -halfScreen, -halfScreenY, halfScreenY,
                2, true);

            // Screen recess lip: a narrow wall from the bezel face down to the
            // recessed screen plane.
            BuildScreenLip(b, rFace, rScreen, halfScreen, halfScreenY);

            // Accent light bar and power dot on the bottom bezel. They sit a
            // fraction of a millimetre proud of the bezel so they never z-fight.
            float rAccent = rFace - 0.0008f;
            float bottomBezelMid = -((halfBevelY + halfScreenY) * 0.5f);
            float barHalfY = 0.0035f;
            float barHalfAngle = 0.085f / rAccent;
            AddCurvedRect(b, SubAccent, rAccent, rAccent, -barHalfAngle, barHalfAngle,
                bottomBezelMid - barHalfY, bottomBezelMid + barHalfY, 6, true);

            float dotAngle = -(halfScreen + (0.013f / rFace));
            float dotHalfAngle = 0.0035f / rAccent;
            AddCurvedRect(b, SubAccent, rAccent, rAccent, dotAngle - dotHalfAngle, dotAngle + dotHalfAngle,
                bottomBezelMid - 0.0035f, bottomBezelMid + 0.0035f, 1, true);

            target.Clear();
            target.name = "TvBody";
            target.indexFormat = UnityEngine.Rendering.IndexFormat.UInt16;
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

        // ─── Screen mesh ────────────────────────────────────────────────────

        /// <summary>
        /// Active screen surface: valid UVs 0..1, u = 0 at the viewer's left,
        /// v = 0 at the bottom. Faces the ring axis.
        /// </summary>
        public static void FillScreen(Mesh target, float wallRadius)
        {
            if (target == null)
            {
                return;
            }

            float rBack, rEdgeFront, rFace, rScreen;
            Radii(wallRadius, out rBack, out rEdgeFront, out rFace, out rScreen);
            float halfScreen = (ScreenWidth * 0.5f) / rScreen;
            float halfH = ScreenHeight * 0.5f;

            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var uv = new List<Vector2>();
            var tri = new List<int>();
            int cols = Segments;
            int rows = 4;

            for (int ix = 0; ix <= cols; ix++)
            {
                float t = ix / (float)cols;
                // -halfScreen is the viewer's right, +halfScreen the left.
                float phi = Mathf.Lerp(-halfScreen, halfScreen, t);
                float u = 1f - t;
                Vector3 inward = Inward(phi);
                for (int iy = 0; iy <= rows; iy++)
                {
                    float s = iy / (float)rows;
                    float y = Mathf.Lerp(-halfH, halfH, s);
                    v.Add(Polar(rScreen, phi, y));
                    n.Add(inward);
                    uv.Add(new Vector2(u, s));
                }
            }

            int stride = rows + 1;
            for (int ix = 0; ix < cols; ix++)
            {
                for (int iy = 0; iy < rows; iy++)
                {
                    int a = (ix * stride) + iy;
                    int b = ((ix + 1) * stride) + iy;
                    int c = ((ix + 1) * stride) + iy + 1;
                    int d = (ix * stride) + iy + 1;
                    Vector3 na = n[a];
                    if (Vector3.Dot(Vector3.Cross(v[b] - v[a], v[c] - v[a]), na) >= 0f)
                    {
                        tri.Add(a); tri.Add(b); tri.Add(c);
                        tri.Add(a); tri.Add(c); tri.Add(d);
                    }
                    else
                    {
                        tri.Add(a); tri.Add(c); tri.Add(b);
                        tri.Add(a); tri.Add(d); tri.Add(c);
                    }
                }
            }

            target.Clear();
            target.name = "TvScreen";
            target.indexFormat = UnityEngine.Rendering.IndexFormat.UInt16;
            target.SetVertices(v);
            target.SetNormals(n);
            target.SetUVs(0, uv);
            target.subMeshCount = 1;
            target.SetTriangles(tri, 0, false);
            target.RecalculateTangents();
            target.RecalculateBounds();
        }

        // ─── Screen ray / UV ────────────────────────────────────────────────

        /// <summary>
        /// Ray against the active screen surface in the part's LOCAL frame (the
        /// same frame the mesh is built in). Returns the texture UV 0..1 and the
        /// distance along the ray. Used by the world pointer on the part screen.
        /// </summary>
        public static bool TryRayScreen(Vector3 origin, Vector3 direction, float wallRadius,
            out float u, out float v, out float distance)
        {
            u = 0f;
            v = 0f;
            distance = 0f;

            float rScreen = ScreenRadius(wallRadius);
            float a = (direction.x * direction.x) + (direction.z * direction.z);
            if (a < 1e-10f)
            {
                return false;
            }

            float b = 2f * ((origin.x * direction.x) + (origin.z * direction.z));
            float c = (origin.x * origin.x) + (origin.z * origin.z) - (rScreen * rScreen);
            float disc = (b * b) - (4f * a * c);
            if (disc < 0f)
            {
                return false;
            }

            float root = Mathf.Sqrt(disc);
            float t0 = (-b - root) / (2f * a);
            float t1 = (-b + root) / (2f * a);
            float best = -1f;
            if (t0 > 1e-4f)
            {
                best = t0;
            }
            else if (t1 > 1e-4f)
            {
                best = t1;
            }

            if (best < 0f)
            {
                return false;
            }

            Vector3 p = origin + (direction * best);
            float halfH = ScreenHeight * 0.5f;
            if (p.y < -halfH || p.y > halfH)
            {
                return false;
            }

            float phi = Mathf.Atan2(p.z, p.x);
            float halfScreen = (ScreenWidth * 0.5f) / rScreen;
            if (phi < -halfScreen || phi > halfScreen)
            {
                return false;
            }

            // Viewer's left is +Z = +phi.
            u = 0.5f - (phi / (2f * halfScreen));
            v = (p.y + halfH) / ScreenHeight;
            distance = best;
            return true;
        }

        // ─── Builders ───────────────────────────────────────────────────────

        private static Vector3 Polar(float r, float phi, float y)
        {
            return new Vector3(r * Mathf.Cos(phi), y, r * Mathf.Sin(phi));
        }

        private static Vector3 Radial(float phi)
        {
            return new Vector3(Mathf.Cos(phi), 0f, Mathf.Sin(phi));
        }

        private static Vector3 Inward(float phi)
        {
            return new Vector3(-Mathf.Cos(phi), 0f, -Mathf.Sin(phi));
        }

        private static Vector3 Tangent(float phi)
        {
            return new Vector3(-Mathf.Sin(phi), 0f, Mathf.Cos(phi));
        }

        /// <summary>
        /// Curved rectangular patch at a constant radius (or two radii for a
        /// radial transition) in the cylindrical surface. inward = true faces
        /// the ring axis, false faces the wall.
        /// </summary>
        private static void AddCurvedRect(Builder b, int sub, float r0, float r1,
            float phi0, float phi1, float y0, float y1, int segments, bool inward)
        {
            segments = Mathf.Max(1, segments);
            for (int i = 0; i < segments; i++)
            {
                float ta = i / (float)segments;
                float tb = (i + 1) / (float)segments;
                float pa = Mathf.Lerp(phi0, phi1, ta);
                float pb = Mathf.Lerp(phi0, phi1, tb);
                float ra = Mathf.Lerp(r0, r1, ta);
                float rb = Mathf.Lerp(r0, r1, tb);
                Vector3 na = inward ? Inward(pa) : Radial(pa);
                Vector3 nb = inward ? Inward(pb) : Radial(pb);
                Vector3 a = Polar(ra, pa, y0);
                Vector3 bb = Polar(rb, pb, y0);
                Vector3 c = Polar(rb, pb, y1);
                Vector3 d = Polar(ra, pa, y1);
                Vector2 ua = new Vector2(ta, 0f);
                Vector2 ub = new Vector2(tb, 0f);
                Vector2 uc = new Vector2(tb, 1f);
                Vector2 ud = new Vector2(ta, 1f);
                b.Quad(sub, a, bb, c, d, na, nb, nb, na, ua, ub, uc, ud);
            }
        }

        private static void AddSideWall(Builder b, int sub, float r0, float r1,
            float phi, float y0, float y1, bool positiveSide)
        {
            Vector3 n = positiveSide ? Tangent(phi) : -Tangent(phi);
            Vector3 a = Polar(r0, phi, y0);
            Vector3 bb = Polar(r1, phi, y0);
            Vector3 c = Polar(r1, phi, y1);
            Vector3 d = Polar(r0, phi, y1);
            Vector2 z0 = new Vector2(0f, 0f);
            Vector2 z1 = new Vector2(1f, 0f);
            Vector2 z2 = new Vector2(1f, 1f);
            Vector2 z3 = new Vector2(0f, 1f);
            b.Quad(sub, a, bb, c, d, n, n, n, n, z0, z1, z2, z3);
        }

        private static void AddTopBottomWall(Builder b, int sub, float r0, float r1,
            float phi0, float phi1, float y, bool top)
        {
            Vector3 n = top ? Vector3.up : Vector3.down;
            const int seg = 8;
            for (int i = 0; i < seg; i++)
            {
                float pa = Mathf.Lerp(phi0, phi1, i / (float)seg);
                float pb = Mathf.Lerp(phi0, phi1, (i + 1) / (float)seg);
                Vector3 a = Polar(r0, pa, y);
                Vector3 bb = Polar(r1, pa, y);
                Vector3 c = Polar(r1, pb, y);
                Vector3 d = Polar(r0, pb, y);
                Vector2 z = Vector2.zero;
                b.Quad(sub, a, bb, c, d, n, n, n, n, z, z, z, z);
            }
        }

        private static void BuildChamfer(Builder b, float rOuter, float rInner,
            float halfBody, float halfH, float halfBevel, float halfBevelY)
        {
            // Top and bottom: split along the arc so the chamfer follows the curve.
            const int arcSeg = 16;
            for (int side = -1; side <= 1; side += 2)
            {
                float yo = side * halfH;
                float yi = side * halfBevelY;
                float outerSign = side > 0 ? 1f : -1f;
                for (int i = 0; i < arcSeg; i++)
                {
                    float ta = i / (float)arcSeg;
                    float tb = (i + 1) / (float)arcSeg;
                    float oa = Mathf.Lerp(-halfBody, halfBody, ta);
                    float ob = Mathf.Lerp(-halfBody, halfBody, tb);
                    float ia = Mathf.Lerp(-halfBevel, halfBevel, ta);
                    float ib = Mathf.Lerp(-halfBevel, halfBevel, tb);
                    Vector3 n = Vector3.Cross(Polar(rInner, ib, yi) - Polar(rOuter, oa, yo),
                        Polar(rInner, ia, yi) - Polar(rOuter, oa, yo)).normalized;
                    if (n.sqrMagnitude < 0.01f)
                    {
                        n = (Inward(oa) + new Vector3(0f, outerSign, 0f)).normalized;
                    }

                    Vector3 a = Polar(rOuter, oa, yo);
                    Vector3 bb = Polar(rOuter, ob, yo);
                    Vector3 c = Polar(rInner, ib, yi);
                    Vector3 d = Polar(rInner, ia, yi);
                    Vector2 z = Vector2.zero;
                    b.Quad(sub: SubTrim, a, bb, c, d, n, n, n, n, z, z, z, z);
                }
            }

            // Left / right sides: straight in y, curved radially not needed.
            for (int side = -1; side <= 1; side += 2)
            {
                float po = side * halfBody;
                float pi = side * halfBevel;
                float outwardSign = side > 0 ? 1f : -1f;
                Vector3 n = (Inward(pi) + (Tangent(pi) * outwardSign)).normalized;
                Vector3 a = Polar(rOuter, po, -halfH);
                Vector3 bb = Polar(rOuter, po, halfH);
                Vector3 c = Polar(rInner, pi, halfBevelY);
                Vector3 d = Polar(rInner, pi, -halfBevelY);
                Vector2 z = Vector2.zero;
                b.Quad(SubTrim, a, bb, c, d, n, n, n, n, z, z, z, z);
            }
        }

        private static void BuildScreenLip(Builder b, float rFace, float rScreen,
            float halfScreen, float halfScreenY)
        {
            // Top and bottom lips.
            for (int side = -1; side <= 1; side += 2)
            {
                float y = side * halfScreenY;
                Vector3 n = side > 0 ? Vector3.down : Vector3.up;
                const int seg = 8;
                for (int i = 0; i < seg; i++)
                {
                    float pa = Mathf.Lerp(-halfScreen, halfScreen, i / (float)seg);
                    float pb = Mathf.Lerp(-halfScreen, halfScreen, (i + 1) / (float)seg);
                    Vector3 a = Polar(rFace, pa, y);
                    Vector3 bb = Polar(rFace, pb, y);
                    Vector3 c = Polar(rScreen, pb, y);
                    Vector3 d = Polar(rScreen, pa, y);
                    Vector2 z = Vector2.zero;
                    b.Quad(SubBezel, a, bb, c, d, n, n, n, n, z, z, z, z);
                }
            }

            // Left / right lips.
            for (int side = -1; side <= 1; side += 2)
            {
                float phi = side * halfScreen;
                Vector3 n = side > 0 ? -Tangent(phi) : Tangent(phi);
                Vector3 a = Polar(rFace, phi, -halfScreenY);
                Vector3 bb = Polar(rFace, phi, halfScreenY);
                Vector3 c = Polar(rScreen, phi, halfScreenY);
                Vector3 d = Polar(rScreen, phi, -halfScreenY);
                Vector2 z = Vector2.zero;
                b.Quad(SubBezel, a, bb, c, d, n, n, n, n, z, z, z, z);
            }
        }

        private sealed class Builder
        {
            public readonly List<Vector3> Vertices = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<Vector2> Uvs = new List<Vector2>();
            public readonly List<int>[] Triangles =
            {
                new List<int>(), new List<int>(), new List<int>(), new List<int>(),
            };

            public void Quad(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d,
                Vector3 na, Vector3 nb, Vector3 nc, Vector3 nd,
                Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
            {
                int i = Vertices.Count;
                Vertices.Add(a); Vertices.Add(b); Vertices.Add(c); Vertices.Add(d);
                Normals.Add(na); Normals.Add(nb); Normals.Add(nc); Normals.Add(nd);
                Uvs.Add(ua); Uvs.Add(ub); Uvs.Add(uc); Uvs.Add(ud);

                if (Vector3.Dot(Vector3.Cross(b - a, c - a), na) >= 0f)
                {
                    Triangles[sub].Add(i); Triangles[sub].Add(i + 1); Triangles[sub].Add(i + 2);
                    Triangles[sub].Add(i); Triangles[sub].Add(i + 2); Triangles[sub].Add(i + 3);
                }
                else
                {
                    Triangles[sub].Add(i); Triangles[sub].Add(i + 2); Triangles[sub].Add(i + 1);
                    Triangles[sub].Add(i); Triangles[sub].Add(i + 3); Triangles[sub].Add(i + 2);
                }
            }
        }
    }
}
