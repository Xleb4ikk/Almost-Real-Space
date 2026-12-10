// Post-fix check: trim-screw heads must sit countersunk, not proud.
using System;
using System.Collections.Generic;
using System.Text;
using Galilego.Spacecraft;
using UnityEngine;

public static class FloorTrimCheck
{
    public static string Report()
    {
        var sb = new StringBuilder();
        float[][] shapes =
        {
            new[] { 2.37f, 0.75f },
            new[] { 4.74f, 0.36f },
            new[] { 1.00f, 0.20f },
        };

        foreach (float[] s in shapes)
        {
            var shape = new FloorShape(s[0], s[1]);
            var mesh = new Mesh();
            FloorMesh.Fill(mesh, shape);
            int[] bolts = mesh.GetTriangles(3);
            Vector3[] v = mesh.vertices;
            var seen = new HashSet<int>();
            float yMin = float.MaxValue;
            float yMax = float.MinValue;
            int heads = 0;
            for (int i = 0; i < bolts.Length; i++)
            {
                int at = bolts[i];
                if (!seen.Add(at))
                {
                    continue;
                }

                float r = new Vector2(v[at].x, v[at].z).magnitude;
                if (v[at].y > 0.01f && r > shape.OuterRadius - 0.08f)
                {
                    yMin = Mathf.Min(yMin, v[at].y);
                    yMax = Mathf.Max(yMax, v[at].y);
                    heads++;
                }
            }

            sb.Append(shape.Radius.ToString("F2")).Append('/').Append(shape.HoleRadius.ToString("F2"))
                .Append(": verts=").Append(heads)
                .Append(" y=").Append(yMin.ToString("F4")).Append("..").Append(yMax.ToString("F4"))
                .Append(" crown=").Append(FloorMesh.TrimHeight.ToString("F4"))
                .Append(" proud=").Append(((yMax - FloorMesh.TrimHeight) * 1000f).ToString("F2")).Append(" mm\n");
        }

        return sb.ToString();
    }
}
