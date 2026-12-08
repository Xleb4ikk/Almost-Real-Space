using System.Collections;
using System.Reflection;
using System.Text;
using Galilego.Building;
using UnityEngine;

/// <summary>
/// Reads the LIVE build stack in Play mode and measures every part's real render size
/// (metrics vs. what is actually drawn). Ephemeral probe, no domain reload.
/// </summary>
public static class LiveRingProbe
{
    public static string Run()
    {
        var sb = new StringBuilder();
        var builder = Object.FindAnyObjectByType<SpacecraftBuilder>();
        if (builder == null)
        {
            return "no builder in the scene";
        }

        FieldInfo partsField = typeof(SpacecraftBuilder).GetField(
            "parts", BindingFlags.NonPublic | BindingFlags.Instance);
        var parts = partsField != null ? partsField.GetValue(builder) as IList : null;
        if (parts == null)
        {
            return "parts field not found";
        }

        sb.Append("parts = ").AppendLine(parts.Count.ToString());
        for (int i = 0; i < parts.Count; i++)
        {
            var part = parts[i] as PlacedPart;
            if (part == null)
            {
                continue;
            }

            sb.Append(i).Append(": ").Append(part.Kind.ToString())
              .Append("  metrics Ø ").Append((part.Metrics.Radius * 2f).ToString("F3"))
              .Append(" x H ").Append(part.Metrics.Height.ToString("F3"))
              .Append("  pivot ").Append(part.Pivot.ToString("F2"));

            PartCatalog.PartVisual visual = part.Visual;
            if (visual != null && visual.Root != null)
            {
                Renderer[] renderers = visual.Root.GetComponentsInChildren<Renderer>(true);
                bool first = true;
                var bounds = new Bounds(visual.Root.transform.position, Vector3.zero);
                int counted = 0;
                for (int r = 0; r < renderers.Length; r++)
                {
                    if (renderers[r] == null || renderers[r].gameObject.name.StartsWith("GlassOutline"))
                    {
                        continue;
                    }

                    if (first)
                    {
                        bounds = renderers[r].bounds;
                        first = false;
                    }
                    else
                    {
                        bounds.Encapsulate(renderers[r].bounds);
                    }

                    counted++;
                }

                sb.Append("  | drawn Ø ").Append(bounds.size.x.ToString("F3"))
                  .Append(" x H ").Append(bounds.size.y.ToString("F3"))
                  .Append("  scale ").Append(visual.Root.transform.lossyScale.ToString("F3"))
                  .Append("  renderers ").Append(counted);
            }

            sb.AppendLine();
        }

        // The camera, and where it is relative to the stack.
        Camera cam = Camera.main;
        if (cam != null)
        {
            sb.Append("camera ").Append(cam.transform.position.ToString("F3"))
              .Append("  fov ").Append(cam.fieldOfView.ToString("F1"))
              .Append("  near ").Append(cam.nearClipPlane.ToString("F3"));
        }

        Debug.Log("[LiveRingProbe]\n" + sb);
        return sb.ToString();
    }
}
