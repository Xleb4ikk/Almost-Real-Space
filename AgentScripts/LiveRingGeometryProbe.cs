using System.Collections;
using System.Reflection;
using System.Text;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>
/// Per-submesh geometry of the placed hull ring in Play mode: which submesh, if any,
/// sticks out of the part's declared size. Ephemeral probe, no domain reload.
/// </summary>
public static class LiveRingGeometryProbe
{
    public static string Run()
    {
        var sb = new StringBuilder();
        var builder = Object.FindAnyObjectByType<SpacecraftBuilder>();
        var partsField = typeof(SpacecraftBuilder).GetField(
            "parts", BindingFlags.NonPublic | BindingFlags.Instance);
        var parts = partsField != null ? partsField.GetValue(builder) as IList : null;
        if (parts == null)
        {
            return "no parts";
        }

        for (int i = 0; i < parts.Count; i++)
        {
            var part = parts[i] as PlacedPart;
            if (part == null || !PartCatalog.IsHullRing(part.Kind) || part.Visual == null || part.Visual.Root == null)
            {
                continue;
            }

            GameObject root = part.Visual.Root;
            sb.Append("part ").Append(i).Append(": ").Append(part.Kind)
              .Append(" metrics Ø ").Append((part.Metrics.Radius * 2f).ToString("F3"))
              .Append(" x H ").Append(part.Metrics.Height.ToString("F3")).AppendLine();
            sb.Append("  root '").Append(root.name).Append("' localPos ").Append(root.transform.localPosition.ToString("F3"))
              .Append(" localRot ").Append(root.transform.localEulerAngles.ToString("F2"))
              .Append(" lossy ").Append(root.transform.lossyScale.ToString("F3")).AppendLine();

            var ring = root.GetComponent<ProceduralHullRing>();
            if (ring != null)
            {
                sb.Append("  ring: R ").Append(ring.Radius.ToString("F3"))
                  .Append(" H ").Append(ring.Height.ToString("F3"))
                  .Append(" windows ").Append(ring.Windows)
                  .Append(" sealed ").Append(ring.Sealed)
                  .Append(" joinB ").Append(ring.JoinBottom)
                  .Append(" joinT ").Append(ring.JoinTop).AppendLine();
            }

            var filter = root.GetComponent<MeshFilter>();
            Mesh mesh = filter != null ? filter.sharedMesh : null;
            if (mesh == null)
            {
                sb.AppendLine("  no mesh");
                continue;
            }

            sb.Append("  mesh '").Append(mesh.name).Append("' verts ").Append(mesh.vertexCount)
              .Append(" bounds ").Append(mesh.bounds.size.ToString("F3")).AppendLine();

            Vector3[] verts = mesh.vertices;
            int subCount = mesh.subMeshCount;
            for (int s = 0; s < subCount; s++)
            {
                int[] idx = mesh.GetIndices(s);
                if (idx == null || idx.Length == 0)
                {
                    continue;
                }

                var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                for (int k = 0; k < idx.Length; k++)
                {
                    Vector3 v = verts[idx[k]];
                    min = Vector3.Min(min, v);
                    max = Vector3.Max(max, v);
                }

                sb.Append("    sub ").Append(s).Append("  min ").Append(min.ToString("F2"))
                  .Append("  max ").Append(max.ToString("F2"))
                  .Append("  size ").Append((max - min).ToString("F3")).AppendLine();
            }

            var renderer = root.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                sb.Append("  renderer world bounds size ").Append(renderer.bounds.size.ToString("F3")).AppendLine();
            }
        }

        Debug.Log("[LiveRingGeometryProbe]\n" + sb);
        return sb.ToString();
    }
}
