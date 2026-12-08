using System.Text;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>
/// Where a placed ring actually lives in the hierarchy, and what scale it inherits.
/// Edit-mode probe: script run --file AgentScripts/ScaleProbe2.cs --entry ScaleProbe2.Run
/// </summary>
public static class ScaleProbe2
{
    public static string Run()
    {
        var sb = new StringBuilder();

        var builder = Object.FindAnyObjectByType<SpacecraftBuilder>();
        if (builder == null)
        {
            sb.AppendLine("builder: not in the scene");
        }
        else
        {
            Transform ship = builder.ShipTransform;
            sb.Append("ShipTransform = ").AppendLine(ship != null ? ship.name : "null");
            Transform t = ship;
            for (int i = 0; i < 6 && t != null; i++)
            {
                sb.Append("  '").Append(t.name).Append("' localScale = ")
                  .Append(t.localScale.ToString("F3")).Append("  lossyScale = ")
                  .AppendLine(t.lossyScale.ToString("F3"));
                t = t.parent;
            }

            // The placed-part path: parent = ShipTransform, then the ring's own transform.
            if (ship != null)
            {
                var go = new GameObject("ScaleProbePlacedRing");
                go.transform.SetParent(ship, false);
                var ring = go.AddComponent<ProceduralHullRing>();
                ring.Radius = 2.5f;      // Ø 5 m, exactly what the size editor writes
                ring.Height = 1f;
                ring.Windows = 0;
                ring.Sealed = false;
                ring.Rebuild();
                var renderer = go.GetComponent<Renderer>();
                sb.Append("placed-under-ShipTransform renderer world size = ")
                  .AppendLine(renderer != null ? renderer.bounds.size.ToString("F3") : "null");
                sb.AppendLine("  ghost path parent (Zone.transform) scale = " +
                              (builder.Zone != null ? builder.Zone.transform.lossyScale.ToString("F3") : "null"));
                Object.DestroyImmediate(go);
            }
        }

        // Camera projection: vertical fov, physical properties, game-view aspect.
        Camera cam = Camera.main;
        if (cam == null)
        {
            var fpc = Object.FindAnyObjectByType<Galilego.Universe.FirstPersonCamera>();
            cam = fpc != null ? fpc.GetComponent<Camera>() : null;
        }

        if (cam != null)
        {
            sb.Append("main camera: fov(vertical) = ").Append(cam.fieldOfView.ToString("F2"))
              .Append(" deg, physical = ").Append(cam.usePhysicalProperties)
              .Append(", aspect = ").Append(cam.aspect.ToString("F3"))
              .Append(", near = ").Append(cam.nearClipPlane.ToString("F3"))
              .AppendLine();
            float v = cam.fieldOfView * Mathf.Deg2Rad;
            float h = 2f * Mathf.Atan(Mathf.Tan(v * 0.5f) * cam.aspect);
            sb.Append("  => horizontal fov = ").Append((h * Mathf.Rad2Deg).ToString("F1")).AppendLine(" deg");
            if (cam.usePhysicalProperties)
            {
                sb.Append("  focal = ").Append(cam.focalLength.ToString("F1")).Append(" mm, sensor = ")
                  .Append(cam.sensorSize.ToString("F1")).AppendLine(" mm");
            }
        }

        sb.Append("game view: ").Append(Screen.width).Append(" x ").AppendLine(Screen.height.ToString());

        Debug.Log("[ScaleProbe2]\n" + sb);
        return sb.ToString();
    }
}
