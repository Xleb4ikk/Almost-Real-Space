using System.Linq;
using System.Reflection;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

/// <summary>
/// Live Play-mode view of the M-05W: places one ring in front of the player,
/// clears the hand ghost and renders it through a temporary shot camera so the
/// glazing and the liner state can be inspected without the held-part ghost.
/// unity command run_script --file AgentScripts/PlayShowHullRingWindow.cs --entry PlayShowHullRingWindow.Open
/// </summary>
public static class PlayShowHullRingWindow
{
    private const string ShotCameraName = "M05W Shot Camera";

    public static int Open()
    {
        SpacecraftBuilder builder = FindBuilder();
        Camera playerCamera = Camera.main;
        if (builder == null || playerCamera == null || builder.Zone == null)
        {
            Debug.LogError("[PlayShow] builder/camera/zone missing");
            return 1;
        }

        if (builder.Runner != null)
        {
            builder.Runner.Paused = true;
        }

        builder.ClearSelection();
        typeof(SpacecraftBuilder)
            .GetMethod("HideGhost", BindingFlags.NonPublic | BindingFlags.Instance)
            ?.Invoke(builder, null);

        PartMetrics metrics = PartCatalog.MeasureHullRingWindow(2.0f, 1.0f, false);
        Vector3 world = playerCamera.transform.position + (playerCamera.transform.forward * 6.5f);
        Vector3 site = builder.Zone.RenderToSite(world);
        var pivot = new Vector3(site.x, site.y - metrics.Bottom, site.z);

        PlacedPart part = builder.AddPart(PartKind.HullRingWindow, metrics, pivot, -1, false);
        if (part == null)
        {
            Debug.LogError("[PlayShow] AddPart failed");
            return 2;
        }

        var visual = part.Visual.Root.GetComponent<HullRingWindowVisual>();
        Transform ring = part.Visual.Root.transform;

        GameObject shotGo = GameObject.Find(ShotCameraName);
        if (shotGo == null)
        {
            shotGo = new GameObject(ShotCameraName);
        }

        var shot = shotGo.GetOrAddComponent<Camera>();
        shot.fieldOfView = 38f;
        shot.nearClipPlane = 0.05f;
        shot.farClipPlane = 500f;
        shot.allowHDR = true;
        shotGo.GetOrAddComponent<HDAdditionalCameraData>().clearColorMode =
            HDAdditionalCameraData.ClearColorMode.Sky;

        Vector3 center = ring.position + (ring.up * 0.5f);
        shotGo.transform.position = center - (ring.forward * 6.2f) + (ring.up * 1.4f) + (ring.right * 3.0f);
        shotGo.transform.LookAt(center);

        Debug.Log("[PlayShow] placed open: mass=" + part.Metrics.MassKg.ToString("F0")
            + " sealed=" + (visual != null && visual.Sealed)
            + " glass=" + CountActive(part.Visual.Root, "glass")
            + " liner=" + CountActive(part.Visual.Root, "liner")
            + " ringUp=" + ring.up.ToString("F2")
            + " ringForward=" + ring.forward.ToString("F2")
            + " shot=" + shotGo.transform.position.ToString("F2"));
        return 3;
    }

    public static int Toggle()
    {
        SpacecraftBuilder builder = FindBuilder();
        if (builder == null || builder.Parts.Count == 0)
        {
            Debug.LogError("[PlayShow] nothing placed");
            return 1;
        }

        int index = builder.Parts.Count - 1;
        PlacedPart part = builder.Parts[index];
        MethodInfo toggle = typeof(SpacecraftBuilder).GetMethod(
            "ToggleHullRingSeal", BindingFlags.NonPublic | BindingFlags.Instance);
        bool ok = toggle != null && (bool)toggle.Invoke(builder, new object[] { index });
        Debug.Log("[PlayShow] toggled=" + ok + " sealed=" + part.Sealed
            + " mass=" + part.Metrics.MassKg.ToString("F0")
            + " glass=" + CountActive(part.Visual.Root, "glass")
            + " liner=" + CountActive(part.Visual.Root, "liner"));
        return 2;
    }

    public static int Resume()
    {
        SpacecraftBuilder builder = FindBuilder();
        if (builder != null && builder.Runner != null)
        {
            builder.Runner.Paused = false;
        }

        GameObject shot = GameObject.Find(ShotCameraName);
        if (shot != null)
        {
            Object.Destroy(shot);
        }

        return 0;
    }

    private static SpacecraftBuilder FindBuilder()
    {
        return Object.FindObjectsByType<SpacecraftBuilder>(
            FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
    }

    private static int CountActive(GameObject root, string namePart)
    {
        int count = 0;
        foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer != null && renderer.name.ToLowerInvariant().Contains(namePart)
                && renderer.enabled && renderer.gameObject.activeInHierarchy)
            {
                count++;
            }
        }

        return count;
    }

    private static T GetOrAddComponent<T>(this GameObject go) where T : Component
    {
        T component = go.GetComponent<T>();
        return component != null ? component : go.AddComponent<T>();
    }
}
