using System.Linq;
using Galilego.Building;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// M-05W glazing seen from both sides: one shot camera outside, one inside the
/// ring looking out through a window. Captures via the CLI afterwards.
/// unity command run_script --file AgentScripts/GlassSidesTest.cs --entry GlassSidesTest.Run
/// </summary>
public static class GlassSidesTest
{
    public static int Run()
    {
        SpacecraftBuilder builder = Object.FindObjectsByType<SpacecraftBuilder>(
            FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
        Camera playerCamera = Camera.main;
        if (builder == null || playerCamera == null || builder.ShipTransform == null)
        {
            Debug.LogError("[Sides] builder/camera/ship missing");
            return 1;
        }

        foreach (GameObject go in Object.FindObjectsByType<GameObject>(
            FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (go.name.StartsWith("M05W Sides"))
            {
                Object.Destroy(go);
            }
        }

        PartCatalog.EnsureHullRingMaterials();
        PartMetrics metrics = PartCatalog.MeasureHullRingWindow(2.0f, 1.0f, true);
        Transform ship = builder.ShipTransform;
        Vector3 point = builder.Zone != null
            ? builder.Zone.transform.position + (builder.Zone.transform.up * 2.5f)
            : playerCamera.transform.position + (playerCamera.transform.forward * 8f);

        PartCatalog.PartVisual visual = PartCatalog.CreateVisual(
            PartKind.HullRingWindow, metrics, null,
            PartCatalog.HullRingHullMaterial, PartCatalog.HullRingPrimerMaterial,
            PartCatalog.HullRingSolderMaterial, null, withCollider: false, hullRingSealed: true);
        visual.Root.name = "M05W Sides Ring";
        visual.Root.transform.rotation = builder.ShipTransform.rotation;
        visual.Root.transform.position = point;

        Transform root = visual.Root.transform;

        // The two glazing panes are the only renderers whose material is the glass.
        var glass = new System.Collections.Generic.List<Renderer>();
        foreach (Renderer renderer in visual.Root.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer.name.ToLowerInvariant().Contains("glass"))
            {
                glass.Add(renderer);
            }
        }

        if (glass.Count == 0)
        {
            Debug.LogError("[Sides] no glass renderers");
            return 2;
        }

        Bounds paneBounds = glass[0].bounds;
        Vector3 paneCenter = paneBounds.center;
        Vector3 outward = (paneCenter - root.position);
        outward.y = 0f;
        outward.Normalize();

        Vector3 center = root.position + (root.up * 0.5f);
        Vector3 panePoint = center + (outward * 2.4f);

        Light sun = RenderSettings.sun;
        if (sun == null)
        {
            foreach (Light light in Object.FindObjectsByType<Light>(
                FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (light.type == LightType.Directional)
                {
                    sun = light;
                    break;
                }
            }
        }

        Vector3 sunDir = sun != null ? -sun.transform.forward : root.up;

        MakeCamera("M05W Sides Outside",
            center + (sunDir * 7.5f) + (root.up * 1.2f) + (root.right * 2.6f), center, root.up);
        MakeCamera("M05W Sides Inside",
            center - (outward * 0.9f), panePoint, root.up);

        Debug.Log("[Sides] glass renderers=" + glass.Count
            + " paneCenter=" + paneCenter.ToString("F2")
            + " outward=" + outward.ToString("F2")
            + " materials=" + string.Join(",", glass[0].sharedMaterials.Select(m => m != null ? m.name : "null")));
        return 3;
    }

    public static int Clear()
    {
        foreach (GameObject go in Object.FindObjectsByType<GameObject>(
            FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (go.name.StartsWith("M05W Sides"))
            {
                Object.Destroy(go);
            }
        }

        return 0;
    }

    private static void MakeCamera(string name, Vector3 position, Vector3 target, Vector3 up)
    {
        var go = new GameObject(name);
        var camera = go.AddComponent<Camera>();
        camera.fieldOfView = 45f;
        camera.nearClipPlane = 0.03f;
        camera.farClipPlane = 500f;
        camera.allowHDR = true;
        go.AddComponent<HDAdditionalCameraData>().clearColorMode =
            HDAdditionalCameraData.ClearColorMode.Sky;
        go.transform.position = position;
        go.transform.rotation = Quaternion.LookRotation(target - position, up);
    }
}
