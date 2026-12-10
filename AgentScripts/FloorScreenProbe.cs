// Read-only diagnostic: what surface is on screen at the flicker band.
// Projects the floor mesh with the game camera and reports, per scanline,
// which submesh wins the depth test and where two submeshes fight.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

public static class FloorScreenProbe
{
    public static string Report()
    {
        var sb = new StringBuilder();
        Camera cam = Camera.main;
        if (cam == null)
        {
            return "no main camera";
        }

        GameObject go = GameObject.Find("Ship/Пол корпуса M-07");
        MeshFilter mf = go != null ? go.GetComponent<MeshFilter>() : null;
        if (mf == null || mf.sharedMesh == null)
        {
            return "no floor mesh";
        }

        Mesh mesh = mf.sharedMesh;
        Vector3[] v = mesh.vertices;
        int w = Screen.width;
        int h = Screen.height;
        var verts = new Vector3[mesh.vertexCount];
        for (int i = 0; i < v.Length; i++)
        {
            verts[i] = cam.WorldToScreenPoint(mf.transform.TransformPoint(v[i]));
        }

        sb.Append("camera ").Append(cam.name).Append(" screen=").Append(w).Append('x').Append(h)
            .Append(" pos=").Append(mf.transform.InverseTransformPoint(cam.transform.position))
            .Append(" (local to floor)\n");

        // Depth + submesh buffers at reduced resolution for speed (every 2nd pixel).
        int step = 2;
        int bw = w / step + 1;
        int bh = h / step + 1;
        var depth = new float[bw * bh];
        var sub = new sbyte[bw * bh];
        for (int i = 0; i < depth.Length; i++)
        {
            depth[i] = float.MaxValue;
            sub[i] = -1;
        }

        var counts = new int[mesh.subMeshCount];
        for (int s = 0; s < mesh.subMeshCount; s++)
        {
            int[] idx = mesh.GetTriangles(s);
            for (int k = 0; k + 2 < idx.Length; k += 3)
            {
                Vector3 a = verts[idx[k]];
                Vector3 b = verts[idx[k + 1]];
                Vector3 c = verts[idx[k + 2]];
                if (a.z <= 0f || b.z <= 0f || c.z <= 0f)
                {
                    continue;
                }

                float minX = Mathf.Min(a.x, Mathf.Min(b.x, c.x));
                float maxX = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
                float minY = Mathf.Min(a.y, Mathf.Min(b.y, c.y));
                float maxY = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
                int x0 = Mathf.Clamp(Mathf.FloorToInt(minX / step), 0, bw - 1);
                int x1 = Mathf.Clamp(Mathf.CeilToInt(maxX / step), 0, bw - 1);
                int y0 = Mathf.Clamp(Mathf.FloorToInt(minY / step), 0, bh - 1);
                int y1 = Mathf.Clamp(Mathf.CeilToInt(maxY / step), 0, bh - 1);
                float area = ((b.x - a.x) * (c.y - a.y)) - ((c.x - a.x) * (b.y - a.y));
                if (Mathf.Abs(area) < 1e-6f)
                {
                    continue;
                }

                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        float px = (x * step) + 0.5f;
                        float py = (y * step) + 0.5f;
                        float w0 = (((b.x - px) * (c.y - py)) - ((c.x - px) * (b.y - py))) / area;
                        float w1 = (((c.x - px) * (a.y - py)) - ((a.x - px) * (c.y - py))) / area;
                        float w2 = 1f - w0 - w1;
                        if (w0 < -0.001f || w1 < -0.001f || w2 < -0.001f)
                        {
                            continue;
                        }

                        float d = (w0 * a.z) + (w1 * b.z) + (w2 * c.z);
                        int at = (y * bw) + x;
                        if (d < depth[at])
                        {
                            depth[at] = d;
                            sub[at] = (sbyte)s;
                            counts[s]++;
                        }
                    }
                }
            }
        }

        sb.Append("wins per submesh: ");
        for (int s = 0; s < counts.Length; s++)
        {
            sb.Append(s).Append('=').Append(counts[s]).Append(' ');
        }

        sb.Append('\n');

        // Vertical scanlines through the plate edge.
        int[] columns = { 450, 650, 850, 1050, 1250 };
        for (int c = 0; c < columns.Length; c++)
        {
            int x = Mathf.Clamp(columns[c] / step, 0, bw - 1);
            var runs = new StringBuilder();
            int last = -999;
            int startRow = -1;
            for (int y = bh - 1; y >= 0; y--)
            {
                int s = sub[(y * bw) + x];
                if (s != last)
                {
                    if (last != -999)
                    {
                        runs.Append(last).Append(" y").Append(startRow * step).Append('-')
                            .Append((y + 1) * step).Append("  ");
                    }

                    last = s;
                    startRow = y;
                }
            }

            sb.Append("x=").Append(columns[c]).Append(": ").Append(runs).Append('\n');
        }

        // Depth gaps between the first and second surface at each pixel are not
        // kept, but a colour map makes the layering visible.
        var tex = new Texture2D(bw, bh, TextureFormat.RGBA32, false);
        Color[] deck = { new Color(0.35f, 0.35f, 0.38f), new Color(0.15f, 0.35f, 0.9f),
            new Color(1f, 0.55f, 0.1f), new Color(1f, 1f, 1f) };
        for (int y = 0; y < bh; y++)
        {
            for (int x = 0; x < bw; x++)
            {
                int s = sub[(y * bw) + x];
                tex.SetPixel(x, y, s >= 0 ? deck[s] : Color.black);
            }
        }

        tex.Apply(false);
        string path = "Assets/Screenshots/floor_submesh.png";
        System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.Destroy(tex);
        sb.Append("wrote ").Append(path).Append('\n');
        return sb.ToString();
    }
}
