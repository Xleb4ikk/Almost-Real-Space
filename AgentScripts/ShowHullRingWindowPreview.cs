using System.Linq;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Places ONE M-05W state at the Scene view pivot for a visual check and frames
/// the Scene view. Removed by ClearHullRingWindowPreview.
/// unity command run_script --file AgentScripts/ShowHullRingWindowPreview.cs --entry ShowHullRingWindowPreview.Run --args '["glazed"]'
/// unity command run_script --file AgentScripts/ShowHullRingWindowPreview.cs --entry ShowHullRingWindowPreview.Run --args '["blanked"]'
/// </summary>
public static class ShowHullRingWindowPreview
{
    private const string ModelPath = "Assets/_Project/Models/Parts/HullRingWindow/HullRingWindow.fbx";

    public static int Run(string state)
    {
        return Show(state == "sealed");
    }

    public static int RunOpen()
    {
        return Show(false);
    }

    public static int RunSealed()
    {
        return Show(true);
    }

    private static int Show(bool sealedRing)
    {
        // The M-05W is procedural now: no FBX is needed.
        PartCatalog.EnsureHullRingMaterials();
        Clear();

        PartMetrics metrics = PartCatalog.MeasureHullRingWindow(2.5f, 1.0f, sealedRing);

        SceneView view = SceneView.lastActiveSceneView;
        Vector3 anchor = view != null ? view.pivot : Vector3.zero;
        anchor.y = Mathf.Max(1.5f, anchor.y);

        PartCatalog.PartVisual visual = PartCatalog.CreateVisual(
            PartKind.HullRingWindow, metrics, null,
            PartCatalog.HullRingHullMaterial, PartCatalog.HullRingPrimerMaterial,
            PartCatalog.HullRingSolderMaterial, null, withCollider: false, hullRingSealed: sealedRing);
        visual.Root.name = sealedRing ? "M-05W Preview Sealed" : "M-05W Preview Open";
        visual.Root.transform.position = anchor;

        if (view != null)
        {
            view.pivot = anchor;
            view.rotation = Quaternion.Euler(14f, 34f, 0f);
            view.size = 3.4f;
            view.Repaint();
        }

        Debug.Log("[Show] " + (sealedRing ? "sealed" : "open") + " ring at " + anchor
            + " mass=" + metrics.MassKg.ToString("F0") + " kg");
        return 2;
    }

    public static int Clear()
    {
        int removed = 0;
        foreach (GameObject go in Object.FindObjectsByType<GameObject>(
            FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (go != null && go.name.StartsWith("M-05W Preview"))
            {
                Object.DestroyImmediate(go);
                removed++;
            }
        }

        return removed;
    }

    /// <summary>Report which model parts are visible in the current preview.</summary>
    public static int Inspect()
    {
        ProceduralHullRing visual = Object.FindObjectsByType<ProceduralHullRing>(
            FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
        if (visual == null)
        {
            Debug.LogError("[Inspect] no preview ring");
            return -1;
        }

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("[Inspect] Sealed=" + visual.Sealed + " radius=" + visual.Radius
            + " height=" + visual.Height);
        sb.AppendLine("[Inspect] windows=" + visual.Windows + " fit=" + visual.HasWindows
            + " joinBottom=" + visual.JoinBottom + " joinTop=" + visual.JoinTop);
        foreach (Renderer renderer in visual.GetComponentsInChildren<Renderer>(true))
        {
            string name = renderer.name.ToLowerInvariant();
            if (true)
            {
                sb.AppendLine("[Inspect] " + renderer.name
                    + " enabled=" + renderer.enabled
                    + " active=" + renderer.gameObject.activeInHierarchy
                    + " mats=" + string.Join(",", System.Array.ConvertAll(
                        renderer.sharedMaterials, m => m != null ? m.name : "null")));
            }
        }

        Debug.Log(sb.ToString());
        return 0;
    }
}
