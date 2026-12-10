// What the *scene* mesh actually contains right now (not a fresh Fill).
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

public static class FloorSceneCheck
{
    public static string Report()
    {
        GameObject go = GameObject.Find("Ship/Пол корпуса M-07");
        if (go == null)
        {
            return "no floor";
        }

        var mf = go.GetComponent<MeshFilter>();
        Mesh mesh = mf.sharedMesh;
        Vector3[] v = mesh.vertices;
        var sb = new StringBuilder();
        sb.Append("mesh=").Append(mesh.name)
            .Append(" verts=").Append(mesh.vertexCount).Append('\n');

        float maxY = float.MinValue;
        float minY = float.MaxValue;
        int heads = 0;
        var seen = new HashSet<int>();
        int[] bolts = mesh.GetTriangles(3);
        for (int i = 0; i < bolts.Length; i++)
        {
            int at = bolts[i];
            if (!seen.Add(at))
            {
                continue;
            }

            Vector3 p = v[at];
            float r = new Vector2(p.x, p.z).magnitude;
            if (p.y > 0.005f && p.y < 0.05f)
            {
                maxY = Mathf.Max(maxY, p.y);
                minY = Mathf.Min(minY, p.y);
                heads++;
            }
        }

        sb.Append("bolt verts above deck: ").Append(heads)
            .Append(" y=").Append(minY.ToString("F4")).Append("..").Append(maxY.ToString("F4")).Append('\n');

        // Surface at the notch line: sample the mesh triangles near the rim, top of
        // the cut wall, and list distinct y values of submesh-1 vertices there.
        var ys = new SortedDictionary<int, int>();
        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            int[] idx = mesh.GetTriangles(s);
            for (int i = 0; i < idx.Length; i++)
            {
                Vector3 p = v[idx[i]];
                float r = new Vector2(p.x, p.z).magnitude;
                if (r > 2.25f && p.y > -0.02f && p.y < 0.03f)
                {
                    int key = (int)Math.Round(p.y * 10000f) * 10 + s;
                    ys.TryGetValue(key, out int n);
                    ys[key] = n + 1;
                }
            }
        }

        sb.Append("surface bands near rim (y*10^4, submesh -> verts):\n");
        foreach (var kv in ys)
        {
            sb.Append("  ").Append(kv.Key / 10).Append(" sub").Append(kv.Key % 10)
                .Append(" n=").Append(kv.Value).Append('\n');
        }

        return sb.ToString();
    }
}
