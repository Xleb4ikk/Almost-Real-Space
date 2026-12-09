using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>
/// Headless geometry check for the M-07 floor plate: builds the mesh for a few
/// radii/hatches, rasterizes a top view to AgentScripts/out, and reports mesh,
/// mass, centre-of-mass, collider and physics-definition state.
/// </summary>
public static class FloorMeshProbe
{
    public static string Run()
    {
        Directory.CreateDirectory("AgentScripts/out");
        var sb = new StringBuilder();

        Check(sb, 1.372f, 0.36f, "default");
        Check(sb, 1.372f, FloorMesh.MaxHoleRadius(1.372f), "maxhole");
        Check(sb, 1.372f, FloorMesh.MinHoleRadius(1.372f), "minhole");
        Check(sb, 0.60f, 0.16f, "small");

        // A real visual with colliders, exactly as the builder creates it.
        PartMetrics metrics = PartCatalog.MeasureFloor(1.372f, 0.36f);
        PartCatalog.PartVisual visual = PartCatalog.CreateVisual(
            PartKind.Floor, metrics, null, null, null, null, null, withCollider: true);
        if (visual != null && visual.Root != null)
        {
            visual.Root.transform.localRotation = Quaternion.Euler(0f, 45f, 0f);
            Physics.SyncTransforms();
            Collider[] colliders = visual.Root.GetComponentsInChildren<Collider>(true);
            float h = 0.36f;
            float c = 1.372f - (FloorMesh.SlotReach * h);
            Vector3 headLocal = new Vector3(c, -metrics.Height * 0.5f, 0f);
            Vector3 deckLocal = new Vector3(-1.372f * 0.45f, -metrics.Height * 0.5f, 0.20f);
            Vector3 head = visual.Root.transform.TransformPoint(headLocal);
            Vector3 deck = visual.Root.transform.TransformPoint(deckLocal);
            int headHits = 0;
            int deckHits = 0;
            for (int i = 0; i < colliders.Length; i++)
            {
                if (colliders[i].bounds.Contains(head))
                {
                    headHits++;
                }

                if (colliders[i].bounds.Contains(deck))
                {
                    deckHits++;
                }
            }

            sb.Append("visualColliders=").Append(colliders.Length);
            sb.Append(" hatchBoxes=").Append(headHits);
            sb.Append(" deckBoxes=").Append(deckHits);
            GameObject.DestroyImmediate(visual.Root);
        }
        else
        {
            sb.Append("visualColliders=null");
        }

        // Physics definition: floor must be InertiaOnly and PlayerPassthrough.
        var floorPart = new PlacedPart
        {
            Kind = PartKind.Floor,
            Metrics = metrics,
            Pivot = Vector3.zero,
            Radial = true,
            FloorHole = 0.36f,
            FloorAngle = 0.4f,
            PhysicsCenterLocal = new Vector3(PartCatalog.FloorMeshCenterRadius(1.372f, 0.36f), 0f, 0f),
        };
        PartDefinition[] defs = BuildMath.ToPartDefinitions(new List<PlacedPart> { floorPart });
        if (defs != null && defs.Length == 1)
        {
            sb.Append(" defShape=").Append(defs[0].Shape);
            sb.Append(" defInertiaOnly=").Append(defs[0].InertiaOnly);
            sb.Append(" defPass=").Append(defs[0].PlayerPassthrough);
            sb.Append(" defDims=").Append(defs[0].Dimensions);
            sb.Append(" defOffset=").Append(defs[0].Offset);
        }

        return sb.ToString();
    }

    private static void Check(StringBuilder sb, float radius, float hole, string label)
    {
        var mesh = new Mesh();
        var shape = new FloorShape(radius, hole);
        FloorMesh.Fill(mesh, shape);

        Vector3[] vertices = mesh.vertices;
        bool finite = true;
        float maxAbs = 0f;
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 v = vertices[i];
            if (float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z)
                || float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z))
            {
                finite = false;
            }

            maxAbs = Mathf.Max(maxAbs, Mathf.Abs(v.x), Mathf.Abs(v.z));
        }

        sb.Append(label).Append(": R=").Append(shape.Radius.ToString("F3"));
        sb.Append(" h=").Append(shape.HoleRadius.ToString("F3"));
        sb.Append(" c=").Append(shape.HoleCenterRadius.ToString("F3"));
        sb.Append(" verts=").Append(vertices.Length);
        sb.Append(" tris=");
        for (int sub = 0; sub < mesh.subMeshCount; sub++)
        {
            if (sub > 0)
            {
                sb.Append('/');
            }

            sb.Append(mesh.GetTriangles(sub).Length / 3);
        }

        sb.Append(" finite=").Append(finite);
        sb.Append(" maxR=").Append(maxAbs.ToString("F3"));
        sb.Append(" mass=").Append(FloorMesh.EstimateMassKg(radius, hole).ToString("F1"));
        sb.Append(" comX=").Append(FloorMesh.CenterRadius(radius, hole).ToString("F3"));
        sb.Append(" bounds=").Append(mesh.bounds.size);
        sb.Append('\n');

        int badWinding = 0;
        Vector3[] normals = mesh.normals;
        for (int sub = 0; sub < mesh.subMeshCount; sub++)
        {
            int[] indices = mesh.GetTriangles(sub);
            for (int i = 0; i < indices.Length; i += 3)
            {
                Vector3 a = vertices[indices[i]];
                Vector3 b = vertices[indices[i + 1]];
                Vector3 c = vertices[indices[i + 2]];
                Vector3 n = normals[indices[i]];
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), n) < -1e-5f)
                {
                    badWinding++;
                }
            }
        }

        sb.Append("badWinding=").Append(badWinding);
        sb.Append('\n');
        Rasterize(mesh, shape, "AgentScripts/out/floor_mesh_" + label + ".png");
    }

    private static void Rasterize(Mesh mesh, FloorShape shape, string path)
    {
        const int size = 1024;
        var pixels = new Color[size * size];
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i] = new Color(0.055f, 0.062f, 0.072f, 1f);
        }

        float scale = (size * 0.44f) / shape.Radius;
        float cx = size * 0.5f;
        float cy = size * 0.5f;
        Vector3[] vertices = mesh.vertices;

        var triangles = new List<Tri>();
        for (int sub = 0; sub < mesh.subMeshCount; sub++)
        {
            int[] indices = mesh.GetTriangles(sub);
            for (int i = 0; i < indices.Length; i += 3)
            {
                Vector3 a = vertices[indices[i]];
                Vector3 b = vertices[indices[i + 1]];
                Vector3 c = vertices[indices[i + 2]];
                triangles.Add(new Tri
                {
                    A = a,
                    B = b,
                    C = c,
                    Y = (a.y + b.y + c.y) / 3f,
                    Sub = sub,
                });
            }
        }

        // Painter's algorithm from the underside up: the deck hides the beams,
        // the trim/bolts stay on top.
        triangles.Sort((p, q) => p.Y.CompareTo(q.Y));
        for (int i = 0; i < triangles.Count; i++)
        {
            Tri t = triangles[i];
            Color color = ColorFor(t.Sub);
            if (t.Sub == FloorMesh.SubFrame && t.Y > -0.01f)
            {
                color = new Color(0.23f, 0.25f, 0.28f, 1f);
            }

            FillTriangle(pixels, size, cx, cy, scale, t.A, t.B, t.C, color);
        }

        // Bore circle and the +X hatch axis.
        for (int a = 0; a < 720; a++)
        {
            float angle = Mathf.PI * 2f * a / 720f;
            int x = Mathf.RoundToInt(cx + (Mathf.Cos(angle) * shape.Radius * scale));
            int y = Mathf.RoundToInt(cy - (Mathf.Sin(angle) * shape.Radius * scale));
            Plot(pixels, size, x, y, new Color(0.72f, 0.82f, 0.92f, 1f));
        }

        int axisX = Mathf.RoundToInt(cx + (shape.Radius * 0.90f * scale));
        int axisY = Mathf.RoundToInt(cy);
        for (int i = 0; i < 18; i++)
        {
            Plot(pixels, size, axisX + i, axisY, new Color(0.95f, 0.55f, 0.10f, 1f));
        }

        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.SetPixels(pixels);
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
    }

    private struct Tri
    {
        public Vector3 A;
        public Vector3 B;
        public Vector3 C;
        public float Y;
        public int Sub;
    }

    private static Color ColorFor(int sub)
    {
        switch (sub)
        {
            case FloorMesh.SubDeck: return new Color(0.58f, 0.60f, 0.63f, 1f);
            case FloorMesh.SubFrame: return new Color(0.14f, 0.15f, 0.17f, 1f);
            case FloorMesh.SubSafety: return new Color(0.84f, 0.46f, 0.06f, 1f);
            default: return new Color(0.95f, 0.96f, 0.98f, 1f);
        }
    }

    private static void FillTriangle(Color[] pixels, int size, float cx, float cy, float scale,
        Vector3 a, Vector3 b, Vector3 c, Color color)
    {
        // Top view: local +X up, local +Z right (Y is the plate axis).
        Vector2 pa = new Vector2(cx + (a.z * scale), cy - (a.x * scale));
        Vector2 pb = new Vector2(cx + (b.z * scale), cy - (b.x * scale));
        Vector2 pc = new Vector2(cx + (c.z * scale), cy - (c.x * scale));
        float area = Edge(pa, pb, pc);
        if (Mathf.Abs(area) < 1e-6f)
        {
            return;
        }

        int minX = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(pa.x, pb.x, pc.x) - 1f), 0, size - 1);
        int maxX = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(pa.x, pb.x, pc.x) + 1f), 0, size - 1);
        int minY = Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(pa.y, pb.y, pc.y) - 1f), 0, size - 1);
        int maxY = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(pa.y, pb.y, pc.y) + 1f), 0, size - 1);

        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                float w0 = Edge(pb, pc, p) / area;
                float w1 = Edge(pc, pa, p) / area;
                float w2 = Edge(pa, pb, p) / area;
                if (w0 >= -0.0005f && w1 >= -0.0005f && w2 >= -0.0005f)
                {
                    pixels[(y * size) + x] = color;
                }
            }
        }
    }

    private static float Edge(Vector2 a, Vector2 b, Vector2 p)
    {
        return (p.x - a.x) * (b.y - a.y) - (p.y - a.y) * (b.x - a.x);
    }

    private static void Plot(Color[] pixels, int size, int x, int y, Color color)
    {
        if (x < 0 || y < 0 || x >= size || y >= size)
        {
            return;
        }

        pixels[(y * size) + x] = color;
    }
}
