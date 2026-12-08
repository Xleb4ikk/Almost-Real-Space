using System.Collections;
using System.Reflection;
using System.Text;
using Galilego.Building;
using UnityEngine;

/// <summary>
/// Declared size vs. drawn size vs. on-screen size of every hull ring in the live stack.
/// Ephemeral probe (Play mode), no domain reload.
/// </summary>
public static class RingScreenSizeProbe
{
    public static string Run()
    {
        var sb = new StringBuilder();
        var builder = Object.FindAnyObjectByType<SpacecraftBuilder>();
        var partsField = typeof(SpacecraftBuilder).GetField(
            "parts", BindingFlags.NonPublic | BindingFlags.Instance);
        var parts = partsField != null ? partsField.GetValue(builder) as IList : null;
        Camera cam = Camera.main;
        if (parts == null || cam == null || builder.Zone == null)
        {
            return "no parts / camera / zone";
        }

        Vector3 eye = builder.Zone.RenderToSite(cam.transform.position);
        float tanHalf = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        sb.Append("eye (site) ").Append(eye.ToString("F3"))
          .Append("  fov ").Append(cam.fieldOfView.ToString("F1"))
          .Append("  screen ").Append(Screen.width).Append("x").Append(Screen.height).AppendLine();

        for (int i = 0; i < parts.Count; i++)
        {
            var part = parts[i] as PlacedPart;
            if (part == null || !PartCatalog.IsHullRing(part.Kind) || part.Visual == null || part.Visual.Root == null)
            {
                continue;
            }

            Vector3 bottom = part.Pivot + new Vector3(0f, part.Metrics.Bottom, 0f);
            Vector3 top = part.Pivot + new Vector3(0f, part.Metrics.Top, 0f);
            float dx = eye.x - bottom.x;
            float dz = eye.z - bottom.z;
            float d = Mathf.Sqrt((dx * dx) + (dz * dz));

            var filter = part.Visual.Root.GetComponent<MeshFilter>();
            Vector3 meshSize = filter != null && filter.sharedMesh != null
                ? filter.sharedMesh.bounds.size
                : Vector3.zero;

            sb.Append("ring ").Append(i).Append("  declared Ø ").Append((part.Metrics.Radius * 2f).ToString("F3"))
              .Append(" x H ").Append(part.Metrics.Height.ToString("F3"))
              .Append("  mesh Ø ").Append(meshSize.x.ToString("F3"))
              .Append(" x H ").Append(meshSize.y.ToString("F3"))
              .Append("  distance ").Append(d.ToString("F2")).AppendLine();

            // Pinhole projection, camera axis horizontal (near the ground the camera looks level):
            // ndc = (height above the eye / distance) / tan(vfov/2).
            float yTop = (top.y - eye.y) / Mathf.Max(0.05f, d);
            float yBottom = (bottom.y - eye.y) / Mathf.Max(0.05f, d);
            float pxTop = (yTop / tanHalf) * (Screen.height * 0.5f);
            float pxBottom = (yBottom / tanHalf) * (Screen.height * 0.5f);
            sb.Append("   predicted on screen: ").Append(Mathf.RoundToInt(Mathf.Abs(pxTop - pxBottom)))
              .Append(" px tall  (top ").Append(Mathf.RoundToInt(Screen.height * 0.5f - pxTop))
              .Append(" px, bottom ").Append(Mathf.RoundToInt(Screen.height * 0.5f - pxBottom)).AppendLine(" px)");

            // The real projection, for comparison.
            Vector3 sTop = cam.WorldToScreenPoint(builder.Zone.SiteToRender(top));
            Vector3 sBottom = cam.WorldToScreenPoint(builder.Zone.SiteToRender(bottom));
            sb.Append("   WorldToScreenPoint: top y ").Append(Mathf.RoundToInt(Screen.height - sTop.y))
              .Append(", bottom y ").Append(Mathf.RoundToInt(Screen.height - sBottom.y))
              .Append(", height ").Append(Mathf.RoundToInt(Mathf.Abs(sTop.y - sBottom.y))).AppendLine(" px");
        }

        Debug.Log("[RingScreenSizeProbe]\n" + sb);
        return sb.ToString();
    }
}
