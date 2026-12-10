// Offline look at the fixed trim edge: a temp floor + camera at the same local
// pose the player had, rendered through the real HDRP floor materials.
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

public static class TrimRender
{
    private static GameObject root;

    public static string Build()
    {
        Cleanup();
        PartCatalog.EnsureFloorMaterials();
        var shape = new FloorShape(2.37f, 0.75f);
        var mesh = new Mesh { name = "TrimRenderFloor" };
        FloorMesh.Fill(mesh, shape);

        root = new GameObject("TrimRenderRoot");
        var filter = root.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;
        var renderer = root.AddComponent<MeshRenderer>();
        renderer.sharedMaterials = new[]
        {
            PartCatalog.FloorDeckMaterial, PartCatalog.FloorFrameMaterial,
            PartCatalog.FloorSafetyMaterial, PartCatalog.FloorBoltMaterial,
        };

        var camGo = new GameObject("TrimRenderCam");
        camGo.transform.SetParent(root.transform, false);
        camGo.transform.localPosition = new Vector3(1.72f, -0.02f, -0.21f);
        camGo.transform.localRotation = Quaternion.LookRotation(
            new Vector3(0f, 0.06f, -1f), Vector3.up);
        var cam = camGo.AddComponent<Camera>();
        cam.fieldOfView = 60f;
        cam.nearClipPlane = 0.03f;
        cam.farClipPlane = 1000f;
        return "built; render with capture_game_view --camera TrimRenderCam";
    }

    public static string Cleanup()
    {
        if (root != null)
        {
            Object.DestroyImmediate(root);
            root = null;
            return "cleaned";
        }

        GameObject found = GameObject.Find("TrimRenderRoot");
        if (found != null)
        {
            Object.DestroyImmediate(found);
            return "cleaned (found)";
        }

        return "nothing";
    }
}
