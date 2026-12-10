using System.Collections.Generic;
using System.IO;
using System.Text;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>
/// M-07 underside contract: builds the plate at the default and maximum hatch,
/// finds bolts that touch nothing (floating in air) and I-beam/rib ends that
/// stop short of the girder, and writes top / under / side PNGs. The default
/// and maximum plates must both read floating=0 and openEnds=0.
/// Run with script run, no domain reload.
/// </summary>
public static class FloorUnderProbe
{
    public static string Run()
    {
        Directory.CreateDirectory("AgentScripts/out");
        var sb = new StringBuilder();
        Check(sb, 1.372f, 0.36f, "default");
        Check(sb, 1.372f, FloorMesh.MaxHoleRadius(1.372f), "maxhole");
        return sb.ToString();
    }

    private sealed class Piece
    {
        public readonly List<Vector3> Points = new List<Vector3>();
        public readonly List<int> TriangleStarts = new List<int>();
    }

    private static void Check(StringBuilder sb, float radius, float hole, string label)
    {
        var mesh = new Mesh();
        FloorShape shape = new FloorShape(radius, hole);
        FloorMesh.Fill(mesh, shape);
        Vector3[] v = mesh.vertices;
        int[][] tris = new int[mesh.subMeshCount][];
        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            tris[s] = mesh.GetTriangles(s);
        }

        // Every vertex -> a position id; positions -> union-find roots.
        int[] roots = BuildRoots(v, tris);

        sb.Append("== ").Append(label).Append(" R=").Append(shape.Radius.ToString("F3"))
            .Append(" h=").Append(shape.HoleRadius.ToString("F3")).Append(" ==\n");

        // ── Bolt audit ────────────────────────────────────────────────────
        List<Piece> bolts = Group(v, roots, tris[FloorMesh.SubBolt]);
        int floating = 0;
        for (int i = 0; i < bolts.Count; i++)
        {
            Piece bolt = bolts[i];
            Vector3 c = Vector3.zero;
            for (int k = 0; k < bolt.Points.Count; k++)
            {
                c += bolt.Points[k];
            }

            c /= bolt.Points.Count;
            float best = float.MaxValue;
            for (int s = 0; s < 3; s++)
            {
                best = Mathf.Min(best, Nearest(c, v, tris[s]));
            }

            if (best > 0.0045f)
            {
                floating++;
                sb.Append("  floatBolt #").Append(i)
                    .Append(" c=").Append(Format(c))
                    .Append(" r=").Append(Mathf.Sqrt((c.x * c.x) + (c.z * c.z)).ToString("F3"))
                    .Append(" y=").Append(c.y.ToString("F3"))
                    .Append(" gap=").Append(best.ToString("F4"))
                    .Append("\n");
            }
        }

        sb.Append("  bolts=").Append(bolts.Count).Append(" floating=").Append(floating).Append('\n');

        // ── Frame pieces: open beam ends ──────────────────────────────────
        var frameTris = new List<int>(tris[FloorMesh.SubFrame]);
        frameTris.AddRange(tris[FloorMesh.SubSafety]);
        List<Piece> pieces = Group(v, roots, frameTris.ToArray());
        int openEnds = 0;
        for (int i = 0; i < pieces.Count; i++)
        {
            Piece piece = pieces[i];
            Vector3 c = Vector3.zero;
            Vector3 lo = piece.Points[0];
            Vector3 hi = piece.Points[0];
            for (int k = 0; k < piece.Points.Count; k++)
            {
                c += piece.Points[k];
                lo = Vector3.Min(lo, piece.Points[k]);
                hi = Vector3.Max(hi, piece.Points[k]);
            }

            c /= piece.Points.Count;
            Vector3 size = hi - lo;
            float length = Mathf.Max(size.x, size.z);
            if (length < 0.35f || size.y < 0.055f || size.y > 0.11f)
            {
                continue;
            }

            // Long axis: farthest horizontal point from the centroid.
            Vector3 direction = Vector3.forward;
            float far = 0f;
            for (int k = 0; k < piece.Points.Count; k++)
            {
                Vector3 d = piece.Points[k] - c;
                d.y = 0f;
                if (d.sqrMagnitude > far)
                {
                    far = d.sqrMagnitude;
                    direction = d.normalized;
                }
            }

            float min = float.MaxValue;
            float max = float.MinValue;
            float spread = 0f;
            for (int k = 0; k < piece.Points.Count; k++)
            {
                Vector3 d = piece.Points[k] - c;
                float t = Vector3.Dot(d, direction);
                min = Mathf.Min(min, t);
                max = Mathf.Max(max, t);
                d -= direction * t;
                d.y = 0f;
                spread = Mathf.Max(spread, d.magnitude);
            }

            // Ring arcs (the girder web, the cut-wall strip) are not beams: their
            // bbox spans the disc and their "ends" are on the far side.
            if (spread > 0.12f)
            {
                continue;
            }

            for (int end = -1; end <= 1; end += 2)
            {
                Vector3 at = c + (direction * (end < 0 ? min : max));
                float best = float.MaxValue;

                // Deck underside.
                int[] deck = tris[FloorMesh.SubDeck];
                for (int k = 0; k < deck.Length; k += 3)
                {
                    best = Mathf.Min(best, PointTriangle(at, v[deck[k]], v[deck[k + 1]],
                        v[deck[k + 2]], out _));
                }

                // Other frame pieces (not this one).
                for (int k = 0; k < frameTris.Count; k += 3)
                {
                    if (piece.TriangleStarts.Contains(k))
                    {
                        continue;
                    }

                    best = Mathf.Min(best, PointTriangle(at, v[frameTris[k]], v[frameTris[k + 1]],
                        v[frameTris[k + 2]], out _));
                }

                if (best > 0.012f)
                {
                    openEnds++;
                    sb.Append("  openEnd #").Append(i)
                        .Append(" at=").Append(Format(at))
                        .Append(" r=").Append(Mathf.Sqrt((at.x * at.x) + (at.z * at.z)).ToString("F3"))
                        .Append(" gap=").Append(best.ToString("F3"))
                        .Append(" size=").Append(Format(size))
                        .Append("\n");
                }
            }
        }

        sb.Append("  framePieces=").Append(pieces.Count).Append(" openEnds=").Append(openEnds)
            .Append('\n');

        Raster(mesh, shape, "AgentScripts/out/floor_under_" + label + ".png", true, false);
        Raster(mesh, shape, "AgentScripts/out/floor_top_" + label + ".png", false, false);
        Raster(mesh, shape, "AgentScripts/out/floor_side_" + label + ".png", false, true);
    }

    private static int[] BuildRoots(Vector3[] v, int[][] tris)
    {
        const float eps = 0.0002f;
        var map = new Dictionary<(int, int, int), int>();
        var parent = new List<int>();
        var vertexIds = new int[v.Length];

        int Find(int a)
        {
            while (parent[a] != a)
            {
                parent[a] = parent[parent[a]];
                a = parent[a];
            }
            return a;
        }

        void Union(int a, int b)
        {
            a = Find(a);
            b = Find(b);
            if (a != b)
            {
                parent[b] = a;
            }
        }

        for (int i = 0; i < v.Length; i++)
        {
            var key = (
                (int)Mathf.Round(v[i].x / eps),
                (int)Mathf.Round(v[i].y / eps),
                (int)Mathf.Round(v[i].z / eps));
            if (!map.TryGetValue(key, out int id))
            {
                id = parent.Count;
                map[key] = id;
                parent.Add(id);
            }

            vertexIds[i] = id;
        }

        for (int s = 0; s < tris.Length; s++)
        {
            int[] t = tris[s];
            for (int k = 0; k < t.Length; k += 3)
            {
                Union(vertexIds[t[k]], vertexIds[t[k + 1]]);
                Union(vertexIds[t[k]], vertexIds[t[k + 2]]);
            }
        }

        var roots = new int[v.Length];
        for (int i = 0; i < v.Length; i++)
        {
            roots[i] = Find(vertexIds[i]);
        }

        return roots;
    }

    private static List<Piece> Group(Vector3[] v, int[] roots, int[] tris)
    {
        var byRoot = new Dictionary<int, Piece>();
        for (int k = 0; k < tris.Length; k += 3)
        {
            int root = roots[tris[k]];
            if (!byRoot.TryGetValue(root, out Piece piece))
            {
                piece = new Piece();
                byRoot[root] = piece;
            }

            piece.TriangleStarts.Add(k);
            for (int i = 0; i < 3; i++)
            {
                piece.Points.Add(v[tris[k + i]]);
            }
        }

        return new List<Piece>(byRoot.Values);
    }

    private static float Nearest(Vector3 p, Vector3[] v, int[] t)
    {
        float best = float.MaxValue;
        for (int k = 0; k < t.Length; k += 3)
        {
            best = Mathf.Min(best, PointTriangle(p, v[t[k]], v[t[k + 1]], v[t[k + 2]], out _));
        }

        return best;
    }

    private static float PointTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c,
        out Vector3 closest)
    {
        Vector3 ab = b - a;
        Vector3 ac = c - a;
        Vector3 ap = p - a;
        float d1 = Vector3.Dot(ab, ap);
        float d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0f && d2 <= 0f)
        {
            closest = a;
            return Vector3.Distance(p, a);
        }

        Vector3 bp = p - b;
        float d3 = Vector3.Dot(ab, bp);
        float d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0f && d4 <= d3)
        {
            closest = b;
            return Vector3.Distance(p, b);
        }

        float vc = (d1 * d4) - (d3 * d2);
        if (vc <= 0f && d1 >= 0f && d3 <= 0f)
        {
            float t = d1 / (d1 - d3);
            closest = a + (ab * t);
            return Vector3.Distance(p, closest);
        }

        Vector3 cp = p - c;
        float d5 = Vector3.Dot(ab, cp);
        float d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0f && d5 <= d6)
        {
            closest = c;
            return Vector3.Distance(p, c);
        }

        float vb = (d5 * d2) - (d1 * d6);
        if (vb <= 0f && d2 >= 0f && d6 <= 0f)
        {
            float t = d2 / (d2 - d6);
            closest = a + (ac * t);
            return Vector3.Distance(p, closest);
        }

        float va = (d3 * d6) - (d5 * d4);
        if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f)
        {
            float t = (d4 - d3) / ((d4 - d3) + (d5 - d6));
            closest = b + ((c - b) * t);
            return Vector3.Distance(p, closest);
        }

        float denom = 1f / (va + vb + vc);
        float vv = vb * denom;
        float ww = vc * denom;
        closest = a + (ab * vv) + (ac * ww);
        return Vector3.Distance(p, closest);
    }

    private static string Format(Vector3 p)
    {
        return "(" + p.x.ToString("F2") + "," + p.y.ToString("F3") + "," + p.z.ToString("F2") + ")";
    }

    // ── Orthographic z-buffer rasterizer ─────────────────────────────────

    private static void Raster(Mesh mesh, FloorShape shape, string path, bool below, bool side)
    {
        const int size = 1400;
        var pixels = new Color32[size * size];
        var depth = new float[size * size];
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i] = new Color32(9, 10, 12, 255);
            depth[i] = float.NegativeInfinity;
        }

        Vector3[] v = mesh.vertices;
        float extent = shape.Radius * 1.05f;
        float scale = (size * 0.46f) / extent;
        float cx = size * 0.5f;
        float cy = size * 0.5f;
        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            int[] t = mesh.GetTriangles(s);
            for (int k = 0; k < t.Length; k += 3)
            {
                Vector3 a = v[t[k]];
                Vector3 b = v[t[k + 1]];
                Vector3 c = v[t[k + 2]];
                Vector2 pa = Project(a, cx, cy, scale, below, side);
                Vector2 pb = Project(b, cx, cy, scale, below, side);
                Vector2 pc = Project(c, cx, cy, scale, below, side);
                float da = Depth(a, below, side);
                float db = Depth(b, below, side);
                float dc = Depth(c, below, side);
                Fill(pixels, depth, size, pa, pb, pc, da, db, dc, ColorFor(s, a, b, c, below));
            }
        }

        for (int a = 0; a < 2000; a++)
        {
            float ang = Mathf.PI * 2f * a / 2000f;
            int x = Mathf.RoundToInt(cx + (Mathf.Cos(ang) * shape.Radius * scale));
            int y = Mathf.RoundToInt(cy + (Mathf.Sin(ang) * shape.Radius * scale));
            Plot(pixels, size, x, y, new Color32(90, 150, 210, 255));
        }

        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.SetPixels32(pixels);
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
    }

    private static Vector2 Project(Vector3 p, float cx, float cy, float scale, bool below, bool side)
    {
        if (side)
        {
            return new Vector2(cx + (p.x * scale), cy - (p.y * scale));
        }

        return new Vector2(cx + (p.z * scale * (below ? -1f : 1f)), cy - (p.x * scale));
    }

    private static float Depth(Vector3 p, bool below, bool side)
    {
        if (side)
        {
            return p.z;
        }

        return below ? -p.y : p.y;
    }

    private static Color32 ColorFor(int sub, Vector3 a, Vector3 b, Vector3 c, bool below)
    {
        Vector3 n = Vector3.Cross(b - a, c - a).normalized;
        float shade = 0.6f + (0.4f * Mathf.Abs(Vector3.Dot(n, below ? Vector3.down : Vector3.up)));
        switch (sub)
        {
            case FloorMesh.SubDeck: return Mul(150, 156, 164, shade);
            case FloorMesh.SubFrame: return Mul(92, 100, 112, shade);
            case FloorMesh.SubSafety: return Mul(220, 110, 20, shade);
            default: return Mul(255, 245, 210, Mathf.Max(shade, 0.85f));
        }
    }

    private static Color32 Mul(float r, float g, float b, float k)
    {
        return new Color32((byte)(r * k), (byte)(g * k), (byte)(b * k), 255);
    }

    private static void Fill(Color32[] pixels, float[] depth, int size, Vector2 a, Vector2 b,
        Vector2 c, float da, float db, float dc, Color32 color)
    {
        float area = ((b.x - a.x) * (c.y - a.y)) - ((b.y - a.y) * (c.x - a.x));
        if (Mathf.Abs(area) < 1e-5f)
        {
            return;
        }

        int minX = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.x, b.x, c.x)), 0, size - 1);
        int maxX = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.x, b.x, c.x)), 0, size - 1);
        int minY = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.y, b.y, c.y)), 0, size - 1);
        int maxY = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.y, b.y, c.y)), 0, size - 1);
        for (int y = minY; y <= maxY; y++)
        {
            int row = y * size;
            for (int x = minX; x <= maxX; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                float w0 = (((b.x - p.x) * (c.y - p.y)) - ((b.y - p.y) * (c.x - p.x))) / area;
                float w1 = (((c.x - p.x) * (a.y - p.y)) - ((c.y - p.y) * (a.x - p.x))) / area;
                float w2 = 1f - w0 - w1;
                if (w0 < -0.001f || w1 < -0.001f || w2 < -0.001f)
                {
                    continue;
                }

                float d = (w0 * da) + (w1 * db) + (w2 * dc);
                if (d > depth[row + x] + 0.0002f)
                {
                    depth[row + x] = d;
                    pixels[row + x] = color;
                }
            }
        }
    }

    private static void Plot(Color32[] pixels, int size, int x, int y, Color32 color)
    {
        if (x < 0 || y < 0 || x >= size || y >= size)
        {
            return;
        }

        pixels[(y * size) + x] = color;
    }
}
