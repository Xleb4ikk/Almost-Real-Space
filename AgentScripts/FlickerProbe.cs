// Read-only diagnostic: finds coplanar / near-coplanar overlapping triangles in
// the placed M-07 floor mesh. These pairs are the z-fighting candidates that
// make the plate shimmer. Nothing is modified.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

public static class FlickerProbe
{
    private struct Tri
    {
        public int Sub;
        public Vector3 A, B, C;
        public Vector3 N;
        public float D;
        public Vector3 Centroid;
        public float Area;
    }

    public static string Report()
    {
        var sb = new StringBuilder();
        MeshFilter mf = null;
        GameObject go = GameObject.Find("Ship/Пол корпуса M-07");
        if (go != null)
        {
            mf = go.GetComponent<MeshFilter>();
        }

        if (mf == null)
        {
            var all = UnityEngine.Object.FindObjectsByType<MeshFilter>(FindObjectsSortMode.None);
            foreach (var candidate in all)
            {
                if (candidate.sharedMesh != null && candidate.sharedMesh.vertexCount > 2000)
                {
                    mf = candidate;
                    go = candidate.gameObject;
                    break;
                }
            }
        }

        if (mf == null || mf.sharedMesh == null)
        {
            return "FlickerProbe: no floor mesh found";
        }

        Mesh mesh = mf.sharedMesh;
        sb.Append("object: ").Append(go.name).Append("  active=").Append(go.activeInHierarchy)
            .Append("  renderer=").Append(go.GetComponent<MeshRenderer>() != null).Append('\n');
        sb.Append("mesh: ").Append(mesh.name).Append("  verts=").Append(mesh.vertexCount)
            .Append("  submeshes=").Append(mesh.subMeshCount).Append('\n');

        Vector3[] v = mesh.vertices;
        var tris = new List<Tri>();
        for (int sub = 0; sub < mesh.subMeshCount; sub++)
        {
            int[] idx = mesh.GetTriangles(sub);
            for (int i = 0; i + 2 < idx.Length; i += 3)
            {
                Vector3 a = v[idx[i]];
                Vector3 b = v[idx[i + 1]];
                Vector3 c = v[idx[i + 2]];
                Vector3 cross = Vector3.Cross(b - a, c - a);
                float area = cross.magnitude * 0.5f;
                if (area < 1e-9f)
                {
                    continue;
                }

                Vector3 n = cross / (area * 2f);
                var t = new Tri
                {
                    Sub = sub, A = a, B = b, C = c, N = n, D = Vector3.Dot(n, a),
                    Centroid = (a + b + c) / 3f, Area = area,
                };
                tris.Add(t);
            }
        }

        sb.Append("triangles=").Append(tris.Count).Append('\n');

        // Bucket by canonical normal + plane distance: only same-plane faces collide.
        var buckets = new Dictionary<long, List<int>>();
        for (int i = 0; i < tris.Count; i++)
        {
            Tri t = tris[i];
            Vector3 n = t.N;
            if (n.x < -1e-4f || (Mathf.Abs(n.x) <= 1e-4f && (n.y < -1e-4f || (Mathf.Abs(n.y) <= 1e-4f && n.z < 0f))))
            {
                n = -n;
            }

            long qx = (long)Math.Round(n.x * 1000f);
            long qy = (long)Math.Round(n.y * 1000f);
            long qz = (long)Math.Round(n.z * 1000f);
            long key = (((qx * 10007L) + qy) * 10007L) + qz;
            if (!buckets.TryGetValue(key, out List<int> list))
            {
                list = new List<int>();
                buckets[key] = list;
            }

            list.Add(i);
        }

        var pairsBySub = new Dictionary<string, int>();
        var worstBySub = new Dictionary<string, float>();
        var samples = new List<string>();
        var details = new List<string>();
        int coplanarPairs = 0;
        int nearPairs = 0;
        int checkedPairs = 0;
        int sameFacing = 0;
        int oppositeFacing = 0;

        foreach (var list in buckets.Values)
        {
            for (int i = 0; i < list.Count; i++)
            {
                for (int j = i + 1; j < list.Count; j++)
                {
                    Tri a = tris[list[i]];
                    Tri b = tris[list[j]];
                    checkedPairs++;
                    float gap = Mathf.Abs(a.D - b.D);

                    // Same plane (within 0.6 mm) and opposing sides of it: a real z-fight.
                    bool samePlane = gap < 0.0006f;
                    bool nearPlane = gap < 0.002f;
                    if (!nearPlane)
                    {
                        continue;
                    }

                    float overlap = Overlap(a, b, out Vector3 where);
                    if (overlap <= 0.000001f)
                    {
                        continue;
                    }

                    string key = a.Sub + "-" + b.Sub;
                    if (samePlane)
                    {
                        coplanarPairs++;
                        bool facing = Vector3.Dot(a.N, b.N) > 0f;
                        if (facing)
                        {
                            sameFacing++;
                        }
                        else
                        {
                            oppositeFacing++;
                        }

                        pairsBySub.TryGetValue(key, out int count);
                        pairsBySub[key] = count + 1;
                        worstBySub.TryGetValue(key, out float worst);
                        if (overlap > worst)
                        {
                            worstBySub[key] = overlap;
                        }

                        if (samples.Count < 25)
                        {
                            samples.Add(string.Format(
                                "  sub {0}/{1} gap={2:F4} mm overlap={3:F2} cm2 at ({4:F3},{5:F3},{6:F3}) same={7}",
                                a.Sub, b.Sub, gap * 1000f, overlap * 10000f, where.x, where.y, where.z, facing));
                        }

                        if (facing && overlap > 0.0001f && details.Count < 8)
                        {
                            details.Add(string.Format(
                                "PAIR sub {0}/{1} overlap={2:F2} cm2\n   A {3} {4} {5}  n={6}\n   B {7} {8} {9}  n={10}",
                                a.Sub, b.Sub, overlap * 10000f,
                                F(a.A), F(a.B), F(a.C), F(a.N),
                                F(b.A), F(b.B), F(b.C), F(b.N)));
                        }
                    }
                    else
                    {
                        nearPairs++;
                    }
                }
            }
        }

        sb.Append("bucket pairs checked=").Append(checkedPairs).Append('\n');
        sb.Append("COPLANAR overlapping pairs=").Append(coplanarPairs)
            .Append("  same-facing=").Append(sameFacing)
            .Append(" opposite=").Append(oppositeFacing).Append('\n');
        foreach (var kv in pairsBySub)
        {
            sb.Append("  sub ").Append(kv.Key).Append(": pairs=").Append(kv.Value)
                .Append(" worst=").Append(worstBySub[kv.Key].ToString("F2")).Append(" cm2\n");
        }

        sb.Append("near (0.6..2 mm) overlapping pairs=").Append(nearPairs).Append('\n');
        if (samples.Count > 0)
        {
            sb.Append("samples:\n");
            foreach (string s in samples)
            {
                sb.Append(s).Append('\n');
            }
        }

        if (details.Count > 0)
        {
            sb.Append("same-facing detail:\n");
            foreach (string d in details)
            {
                sb.Append(d).Append('\n');
            }
        }

        return sb.ToString();
    }

    private static string F(Vector3 v)
    {
        return string.Format("({0:F4},{1:F4},{2:F4})", v.x, v.y, v.z);
    }

    /// <summary>Area of the 2D overlap of two coplanar triangles, plus a point inside it.</summary>
    private static float Overlap(Tri a, Tri b, out Vector3 where)
    {
        where = (a.Centroid + b.Centroid) * 0.5f;
        Vector3 n = a.N;
        float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
        int drop = ax > ay ? (ax > az ? 0 : 2) : (ay > az ? 1 : 2);
        Vector2 pa0 = To2(a.A, drop), pa1 = To2(a.B, drop), pa2 = To2(a.C, drop);
        Vector2 pb0 = To2(b.A, drop), pb1 = To2(b.B, drop), pb2 = To2(b.C, drop);

        var poly = new List<Vector2> { pa0, pa1, pa2 };
        poly = Clip(poly, pb0, pb1);
        poly = Clip(poly, pb1, pb2);
        poly = Clip(poly, pb2, pb0);
        if (poly.Count < 3)
        {
            return 0f;
        }

        float area = 0f;
        Vector2 centroid = Vector2.zero;
        for (int i = 0; i < poly.Count; i++)
        {
            Vector2 p = poly[i];
            Vector2 q = poly[(i + 1) % poly.Count];
            area += (p.x * q.y) - (q.x * p.y);
            centroid += p;
        }

        area = Mathf.Abs(area) * 0.5f;
        centroid /= poly.Count;
        Vector3 point = From2(centroid, drop, a.A, a.B, a.C, drop);
        where = point;
        return area;
    }

    private static List<Vector2> Clip(List<Vector2> poly, Vector2 a, Vector2 b)
    {
        var result = new List<Vector2>();
        if (poly.Count == 0)
        {
            return result;
        }

        Vector2 edge = b - a;
        for (int i = 0; i < poly.Count; i++)
        {
            Vector2 p = poly[i];
            Vector2 q = poly[(i + 1) % poly.Count];
            float dp = (edge.x * (p.y - a.y)) - (edge.y * (p.x - a.x));
            float dq = (edge.x * (q.y - a.y)) - (edge.y * (q.x - a.x));
            if (dp <= 0f)
            {
                result.Add(p);
            }

            if ((dp < 0f && dq > 0f) || (dp > 0f && dq < 0f))
            {
                float t = dp / (dp - dq);
                result.Add(Vector2.Lerp(p, q, t));
            }
        }

        return result;
    }

    private static Vector2 To2(Vector3 p, int drop)
    {
        return drop == 0 ? new Vector2(p.y, p.z) : (drop == 1 ? new Vector2(p.x, p.z) : new Vector2(p.x, p.y));
    }

    private static Vector3 From2(Vector2 p, int drop, Vector3 a, Vector3 b, Vector3 c, int unused)
    {
        // Reconstruct the missing coordinate on the triangle's plane: n . x = n . a.
        Vector3 n = Vector3.Cross(b - a, c - a);
        float rhs = Vector3.Dot(n, a);
        if (drop == 0)
        {
            return new Vector3((rhs - (n.y * p.x) - (n.z * p.y)) / n.x, p.x, p.y);
        }

        if (drop == 1)
        {
            return new Vector3(p.x, (rhs - (n.x * p.x) - (n.z * p.y)) / n.y, p.y);
        }

        return new Vector3(p.x, p.y, (rhs - (n.x * p.x) - (n.y * p.y)) / n.z);
    }
}
