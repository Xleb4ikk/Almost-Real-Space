using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>Places an M-06 shelf in front of the game camera for a visual check.</summary>
public static class ShelfProbeView
{
    public static string Run()
    {
        Camera camera = Camera.main;
        if (camera == null)
        {
            return "no camera";
        }

        var root = new GameObject("Shelf Probe View");
        var shelf = root.AddComponent<ProceduralShelf>();
        shelf.Radius = 1.372f;
        shelf.ArcLength = 2f;
        shelf.Depth = 0.872f;
        shelf.Thickness = ShelfMesh.Thickness;
        PartCatalog.ApplyShelfMaterials(shelf, null, null);
        shelf.Rebuild();

        Vector3 eye = camera.transform.position;
        Vector3 right = camera.transform.right;
        Vector3 forward = camera.transform.forward;
        root.transform.position = eye + (forward * 2.6f) - (right * 0.75f) + (Vector3.down * 0.35f);
        root.transform.rotation = Quaternion.identity;
        return "spawned at " + root.transform.position;
    }
}
