using Galilego.Building;
using Galilego.Spacecraft;
using UnityEditor;
using UnityEngine;

// Two glazed rings side by side (10 % and 90 % window share) plus a capture camera.
// Entry: ShowHullRingGlazingPreview.Run
public static class ShowHullRingGlazingPreview
{
    private const string Prefix = "GlazingPreview";

    public static int Run()
    {
        PartCatalog.EnsureHullRingMaterials();
        Clear();

        SceneView view = SceneView.lastActiveSceneView;
        Vector3 anchor = view != null ? view.pivot : new Vector3(0f, 30f, 0f);
        anchor = new Vector3(anchor.x, Mathf.Max(2f, anchor.y), anchor.z);

        Create("10", 0.1f, anchor + new Vector3(-2.6f, 1.6f, 0f));
        Create("90", 0.9f, anchor + new Vector3(2.6f, 1.6f, 0f));

        var cameraObject = new GameObject(Prefix + " Camera");
        Camera camera = cameraObject.AddComponent<Camera>();
        camera.fieldOfView = 38f;
        camera.nearClipPlane = 0.1f;
        camera.farClipPlane = 5000f;
        cameraObject.transform.position = anchor + new Vector3(0f, 2.2f, -8.5f);
        cameraObject.transform.LookAt(anchor + new Vector3(0f, 1.55f, 0f));

        Debug.Log("[GlazingPreview] anchor=" + anchor + " camera=" + cameraObject.transform.position);
        return 0;
    }

    public static int Clear()
    {
        GameObject[] all = Object.FindObjectsByType<GameObject>(FindObjectsSortMode.None);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i] != null && all[i].name.StartsWith(Prefix))
            {
                Object.DestroyImmediate(all[i]);
            }
        }

        return 0;
    }

    private static void Create(string label, float share, Vector3 position)
    {
        PartMetrics metrics = PartCatalog.MeasureHullRingWindow(1.8f, 1.4f, false, share);
        PartCatalog.PartVisual visual = PartCatalog.CreateVisual(
            PartKind.HullRingWindow, metrics, null,
            PartCatalog.HullRingHullMaterial, PartCatalog.HullRingPrimerMaterial,
            PartCatalog.HullRingSolderMaterial, null, withCollider: false,
            hullRingSealed: false, hullRingWindowShare: share);
        visual.Root.name = Prefix + " " + label;
        visual.Root.transform.position = position;
        visual.Root.transform.rotation = Quaternion.identity;
    }
}
