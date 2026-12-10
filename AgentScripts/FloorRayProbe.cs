// Ray-probe: what geometry is actually under the teeth on the hatch wall.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

public static class FloorRayProbe
{
    public static string Report()
    {
        GameObject go = GameObject.Find("Ship/Пол корпуса M-07");
        Camera cam = Camera.main;
        if (go == null || cam == null)
        {
            return "no floor or camera";
        }

        var mf = go.GetComponent<MeshFilter>();
        Mesh mesh = mf.sharedMesh;
        Vector3[] v = mesh.vertices;
        Transform tr = mf.transform;
        var tris = new List<int[]>();
        var triSub = new List<int>();
        var triY = new List<string>();
        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            int[] idx = mesh.GetTriangles(s);
            for (int i = 0; i + 2 < idx.Length; i += 3)
            {
                tris.Add(new[] { idx[i], idx[i + 1], idx[i + 2] });
                triSub.Add(s);
                Vector3 a = v[idx[i]], b = v[idx[i + 1]], c = v[idx[i + 2]];
                triY.Add(string.Format("{0:F3}/{1:F3}/{2:F3}", a.y, b.y, c.y));
            }
        }

        var bySub = new Dictionary<int, int>();
        var byTri = new Dictionary<string, int>();
        var samples = new List<string>();
        int rays = 0;
        for (int y = 555; y <= 605; y += 2)
        {
            for (int x = 400; x <= 1100; x += 4)
            {
                Ray ray = cam.ScreenPointToRay(new Vector3(x, y, 0f));
                Vector3 o = tr.InverseTransformPoint(ray.origin);
                Vector3 d = tr.InverseTransformDirection(ray.direction);
                float best = float.MaxValue;
                int bestTri = -1;
                for (int i = 0; i < tris.Count; i++)
                {
                    int[] t = tris[i];
                    float hit = Intersect(o, d, v[t[0]], v[t[1]], v[t[2]]);
                    if (hit > 0f && hit < best)
                    {
                        best = hit;
                        bestTri = i;
                    }
                }

                rays++;
                if (bestTri < 0)
                {
                    continue;
                }

                int sub = triSub[bestTri];
                bySub.TryGetValue(sub, out int n);
                bySub[sub] = n + 1;
                string key = sub + " y" + triY[bestTri];
                byTri.TryGetValue(key, out int m);
                byTri[key] = m + 1;
                if (samples.Count < 8)
                {
                    Vector3 p = o + (d * best);
                    int[] t = tris[bestTri];
                    samples.Add(string.Format("x{0} y{1}: sub{2} at ({3:F3},{4:F3},{5:F3}) tri {6} {7} {8}",
                        x, y, sub, p.x, p.y, p.z,
                        F(v[t[0]]), F(v[t[1]]), F(v[t[2]])));
                }
            }
        }

        var sb = new StringBuilder();
        sb.Append("rays=").Append(rays).Append(" hits by submesh: ");
        foreach (var kv in bySub)
        {
            sb.Append(kv.Key).Append('=').Append(kv.Value).Append(' ');
        }

        sb.Append('\n');
        var ordered = new List<KeyValuePair<string, int>>(byTri);
        ordered.Sort((a, b) => b.Value.CompareTo(a.Value));
        for (int i = 0; i < Mathf.Min(12, ordered.Count); i++)
        {
            sb.Append("  ").Append(ordered[i].Key).Append(" n=").Append(ordered[i].Value).Append('\n');
        }

        foreach (string s in samples)
        {
            sb.Append(s).Append('\n');
        }

        return sb.ToString();
    }

    private static string F(Vector3 p)
    {
        return string.Format("({0:F3},{1:F3},{2:F3})", p.x, p.y, p.z);
    }

    private static float Intersect(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 e1 = b - a;
        Vector3 e2 = c - a;
        Vector3 p = Vector3.Cross(d, e2);
        float det = Vector3.Dot(e1, p);
        if (Mathf.Abs(det) < 1e-8f)
        {
            return -1f;
        }

        float inv = 1f / det;
        Vector3 t = o - a;
        float u = Vector3.Dot(t, p) * inv;
        if (u < -0.0001f || u > 1.0001f)
        {
            return -1f;
        }

        Vector3 q = Vector3.Cross(t, e1);
        float vv = Vector3.Dot(d, q) * inv;
        if (vv < -0.0001f || (u + vv) > 1.0001f)
        {
            return -1f;
        }

        float dist = Vector3.Dot(e2, q) * inv;
        return dist > 0f ? dist : -1f;
    }
}
