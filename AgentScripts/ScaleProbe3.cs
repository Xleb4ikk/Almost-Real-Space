using System.Collections.Generic;
using System.Text;
using Galilego.Simulation.ContactZone;
using Galilego.Universe;
using UnityEngine;

/// <summary>
/// Measures the authored site (pad, table, ladders, rails) to check that the world
/// the player compares parts against is itself at 1:1 metre scale.
/// Edit-mode probe: script run --file AgentScripts/ScaleProbe3.cs --entry ScaleProbe3.Run
/// </summary>
public static class ScaleProbe3
{
    public static string Run()
    {
        var sb = new StringBuilder();

        var zone = Object.FindAnyObjectByType<Galilego.Building.LaunchPadZone>();
        Transform siteRoot = zone != null ? zone.transform : null;
        if (siteRoot == null)
        {
            sb.AppendLine("no pad zone in the scene");
            return sb.ToString();
        }

        // Climb to the SurfaceSite object.
        var site = siteRoot.GetComponentInParent<SurfaceSite>();
        Transform root = site != null ? site.transform : zone.transform;

        var renderers = root.GetComponentsInChildren<Renderer>(true);
        Bounds total = new Bounds(root.position, Vector3.zero);
        bool first = true;
        var rows = new List<string>();
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null || r.GetComponent<MeshFilter>() == null)
            {
                continue;
            }

            if (first)
            {
                total = r.bounds;
                first = false;
            }
            else
            {
                total.Encapsulate(r.bounds);
            }

            rows.Add("  " + r.name + " @ " + r.transform.parent.name + "  size = " + r.bounds.size.ToString("F2")
                     + "  lossy = " + r.transform.lossyScale.ToString("F2"));
        }

        sb.Append("site root = ").Append(root.name).Append(", renders = ").Append(rows.Count)
          .Append(", total bounds size = ").AppendLine(total.size.ToString("F2"));

        // Largest 20 renderers: the pad, the table, the towers.
        rows.Sort((a, b) => b.Length.CompareTo(a.Length));
        int shown = 0;
        for (int i = 0; i < rows.Count && shown < 24; i++)
        {
            sb.AppendLine(rows[i]);
            shown++;
        }

        // Human-scale checks: railings and steps.
        var colliders = root.GetComponentsInChildren<Collider>(true);
        sb.Append("colliders on the site = ").AppendLine(colliders.Length.ToString());

        Debug.Log("[ScaleProbe3]\n" + sb);
        return sb.ToString();
    }
}
