using System.Linq;
using System.Reflection;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;

/// <summary>
/// Play-mode probe of the glazing interaction: the analytic aim must report "on
/// glass" only when the crosshair is inside a window, the width drag must rebuild
/// the pane and the mass, and the highlight must swap the glass material.
/// Entry: PlayHullRingGlassProbe.Run
/// </summary>
public static class PlayHullRingGlassProbe
{
    private static int failures;

    public static int Run()
    {
        failures = 0;
        SpacecraftBuilder builder = Object.FindObjectsByType<SpacecraftBuilder>(
            FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
        Camera camera = Camera.main;
        if (builder == null || camera == null || builder.Zone == null)
        {
            Debug.LogError("[GlassProbe] builder/camera/zone missing");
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

        PartMetrics metrics = PartCatalog.MeasureHullRingWindow(2.0f, 1.0f, false, 0.3f);
        Vector3 world = camera.transform.position + (camera.transform.forward * 8f);
        Vector3 site = builder.Zone.RenderToSite(world);
        var pivot = new Vector3(site.x, site.y - metrics.Bottom, site.z);
        PlacedPart part = builder.AddPart(
            PartKind.HullRingWindow, metrics, pivot, -1, false,
            hullRingWindowShare: PartCatalog.HullRingWindowShareDefault);
        if (part == null || part.Visual == null || part.Visual.Root == null)
        {
            Debug.LogError("[GlassProbe] ring placement failed");
            return 2;
        }

        Transform ring = part.Visual.Root.transform;
        var mesh = part.Visual.Root.GetComponent<ProceduralHullRing>();
        var renderer = part.Visual.Root.GetComponent<MeshRenderer>();
        Vector3 centre = ring.position + (ring.up * (part.Metrics.Height * 0.5f));

        int index = builder.Parts.Count - 1;
        MethodInfo find = FindOutBool("FindAimedHullRingIndex");
        if (find == null)
        {
            Debug.LogError("[GlassProbe] FindAimedHullRingIndex(out bool) not found");
            return 3;
        }

        // Straight at the near window: from -Z, looking along +Z.
        camera.transform.position = centre - (ring.forward * 7f);
        camera.transform.LookAt(centre);
        object[] aimGlass = { false };
        int hitGlass = (int)find.Invoke(builder, aimGlass);

        // Straight at the metal between the windows: from -X.
        camera.transform.position = centre - (ring.right * 7f);
        camera.transform.LookAt(centre);
        object[] aimWall = { false };
        int hitWall = (int)find.Invoke(builder, aimWall);

        failures += Check("aim hits the ring from -Z", hitGlass == index);
        failures += Check("glass reported at the window", (bool)aimGlass[0]);
        failures += Check("aim hits the ring from -X", hitWall == index);
        failures += Check("wall reported between windows", !(bool)aimWall[0]);

        // Width drag: 30 % -> 90 %.
        int glassBefore = GlassTriangles(part);
        MethodInfo apply = typeof(SpacecraftBuilder).GetMethod(
            "ApplyHullRingWindowShare", BindingFlags.NonPublic | BindingFlags.Instance);
        apply?.Invoke(builder, new object[] { index, 0.9f });
        int glassAfter = GlassTriangles(part);

        failures += Check("share stored on the part", Mathf.Abs(part.WindowShare - 0.9f) < 1e-4f);
        failures += Check("share stored on the visual", Mathf.Abs(mesh.WindowShare - 0.9f) < 1e-4f);
        failures += Check("glass triangles grew", glassAfter > glassBefore);

        // The aim outline: two closed lines on the panes, following the share,
        // gone as soon as the aim leaves. The glass material is NOT touched.
        Material glassBeforeAim = renderer.sharedMaterials[HullRingMesh.SubGlass];
        mesh.SetGlassHighlight(true);
        int outlineAt90 = CountOutlineLines(mesh.gameObject);
        float wide = OutlineHalfWidth(mesh.gameObject);
        apply?.Invoke(builder, new object[] { index, 0.3f });
        float narrow = OutlineHalfWidth(mesh.gameObject);
        mesh.SetGlassHighlight(false);
        int outlineAfter = CountOutlineLines(mesh.gameObject);
        Material glassAfterAim = renderer.sharedMaterials[HullRingMesh.SubGlass];

        failures += Check("outline has two panes", outlineAt90 == 2);
        failures += Check("outline follows the share", wide > narrow + 0.1f);
        failures += Check("outline hidden after the aim", outlineAfter == 0);
        failures += Check("glass material untouched", glassBeforeAim == glassAfterAim);

        Debug.Log(string.Format(
            "[GlassProbe] aimGlass={0} onGlass={1} aimWall={2} onWall={3} tris {4}->{5} mass={6:F0} kg outline={7} wide={8:F2} narrow={9:F2}",
            hitGlass, aimGlass[0], hitWall, aimWall[0], glassBefore, glassAfter, part.Metrics.MassKg,
            outlineAt90, wide, narrow));
        Debug.Log("[GlassProbe] " + (failures == 0 ? "PASS" : failures + " FAIL"));
        return failures;
    }

    private static MethodInfo FindOutBool(string name)
    {
        MethodInfo[] all = typeof(SpacecraftBuilder).GetMethods(
            BindingFlags.NonPublic | BindingFlags.Instance);
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i].Name != name)
            {
                continue;
            }

            ParameterInfo[] ps = all[i].GetParameters();
            if (ps.Length == 1 && ps[0].ParameterType == typeof(bool).MakeByRefType())
            {
                return all[i];
            }
        }

        return null;
    }

    private static int CountOutlineLines(GameObject root)
    {
        int count = 0;
        LineRenderer[] lines = root.GetComponentsInChildren<LineRenderer>(true);
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i] != null && lines[i].gameObject.activeInHierarchy && lines[i].positionCount > 2)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Half width of the outline in ring-local X (the panes sit on ±Z).</summary>
    private static float OutlineHalfWidth(GameObject root)
    {
        float best = 0f;
        LineRenderer[] lines = root.GetComponentsInChildren<LineRenderer>(true);
        for (int i = 0; i < lines.Length; i++)
        {
            LineRenderer line = lines[i];
            if (line == null || !line.gameObject.activeInHierarchy)
            {
                continue;
            }

            for (int p = 0; p < line.positionCount; p++)
            {
                best = Mathf.Max(best, Mathf.Abs(line.GetPosition(p).x));
            }
        }

        return best;
    }

    private static int GlassTriangles(PlacedPart part)
    {
        var filter = part.Visual.Root.GetComponent<MeshFilter>();
        return filter != null && filter.sharedMesh != null
            ? filter.sharedMesh.GetTriangles(HullRingMesh.SubGlass).Length / 3
            : -1;
    }

    private static int Check(string what, bool ok)
    {
        Debug.Log("[GlassProbe] " + (ok ? "PASS " : "FAIL ") + what);
        return ok ? 0 : 1;
    }
}
