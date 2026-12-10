using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Visual + headless checks for the M-05 hull cap (ProceduralHullCap / HullCapMesh
/// and the SpacecraftBuilder.HullCap partial).
///
/// Show() builds two ring stacks with lids in a throw-away additive scene, frames
/// the Scene view and prints the measurements. Aim(...) re-frames the shot.
/// Close() discards the temporary scene. Logic() drives the builder's cap rules
/// on an uninitialized builder, like HullRingDiameterLockProbe does.
///
/// unity run_script --file AgentScripts/HullCapPreviewProbe.cs --entry HullCapPreviewProbe.Show
/// </summary>
public static class HullCapPreviewProbe
{
    private static Scene scene;
    private static GameObject root;
    private static ProceduralHullCap shownCap;

    public static string Show()
    {
        return ShowAt(float.NaN, 0f, 0f);
    }

    /// <summary>Show the demo at an explicit world position (NaN = above the scene view pivot).</summary>
    public static string ShowAt(float x, float y, float z)
    {
        Close();
        PartCatalog.EnsureHullRingMaterials();

        SceneView view = SceneView.lastActiveSceneView;
        Vector3 anchor = view != null ? view.pivot : Vector3.zero;
        anchor.y = Mathf.Max(1.5f, anchor.y);

        scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        SceneManager.SetActiveScene(scene);

        root = new GameObject("HullCapPreview");
        root.transform.position = float.IsNaN(x) ? anchor + new Vector3(0f, 40f, 0f) : new Vector3(x, y, z);

        PartMetrics metrics = PartCatalog.MeasureHullRing(1.5f, 1.0f, true);

        // A: two sealed M-05 rings, the lid on the free top end.
        ProceduralHullRing aLower = Ring(root.transform, metrics, new Vector3(-2.2f, 0f, 0f), PartKind.HullRing);
        aLower.JoinTop = true;
        aLower.Rebuild();

        ProceduralHullRing aUpper = Ring(root.transform, metrics, new Vector3(-2.2f, metrics.Height, 0f), PartKind.HullRing);
        aUpper.JoinBottom = true;
        aUpper.Rebuild();

        shownCap = ProceduralHullCap.Mount(aUpper, true);

        // B: one sealed M-05W glazed ring with the same lid.
        ProceduralHullRing glazed = Ring(root.transform, metrics, new Vector3(2.2f, 0f, 0f), PartKind.HullRingWindow);
        glazed.Rebuild();
        ProceduralHullCap.Mount(glazed, true);

        Aim(24f, 20f, 5.2f);

        var sb = new StringBuilder();
        sb.AppendLine("cap mounted=" + (shownCap != null)
            + " thickness=" + (shownCap != null ? shownCap.Thickness.ToString("F3") : "?") + " m"
            + " mass=" + (shownCap != null ? shownCap.MassKg.ToString("F1") : "?") + " kg");
        if (shownCap != null)
        {
            MeshFilter filter = shownCap.GetComponent<MeshFilter>();
            MeshCollider collider = shownCap.GetComponent<MeshCollider>();
            MeshRenderer renderer = shownCap.GetComponent<MeshRenderer>();
            sb.AppendLine("mesh=" + (filter != null && filter.sharedMesh != null ? filter.sharedMesh.name : "null")
                + " submeshes=" + (filter != null && filter.sharedMesh != null ? filter.sharedMesh.subMeshCount : 0)
                + " verts=" + (filter != null && filter.sharedMesh != null ? filter.sharedMesh.vertexCount : 0)
                + " bounds=" + (renderer != null ? renderer.bounds.size.ToString("F3") : "?"));
            sb.AppendLine("collider=" + (collider != null) + " convex=" + (collider != null && collider.convex)
                + " enabled=" + (collider != null && collider.enabled)
                + " renderer=" + (renderer != null && renderer.enabled)
                + " mats=" + (renderer != null
                    ? string.Join(",", System.Array.ConvertAll(renderer.sharedMaterials, m => m != null ? m.name : "null"))
                    : "?"));
            sb.AppendLine("dims: outer=" + shownCap.Dims.Outer.ToString("F3")
                + " gasket=" + shownCap.Dims.GasketHeight.ToString("F3")
                + " spigot=" + shownCap.Dims.SpigotDepth.ToString("F3")
                + " boltCircle=" + shownCap.Dims.BoltCircle.ToString("F3")
                + " hatchR=" + shownCap.Dims.HatchRadius.ToString("F3"));
        }

        sb.Append("stackA top=" + (aUpper.transform.position.y + aUpper.Height).ToString("F3")
            + " at=" + (root.transform.position + new Vector3(-2.2f, 0f, 0f)));
        Debug.Log("[HullCapPreview]\n" + sb);
        return sb.ToString();
    }

    /// <summary>Re-frame the scene view: pitch, yaw, size, and an optional height offset.</summary>
    public static string Aim(float pitch, float yaw, float size, float lift = 1.2f)
    {
        // Ephemeral run_script assemblies do not share statics: find the demo by name.
        if (root == null)
        {
            root = GameObject.Find("HullCapPreview");
        }

        SceneView view = SceneView.lastActiveSceneView;
        if (view == null || root == null)
        {
            return "no view/root";
        }

        Vector3 pivot = root.transform.position + new Vector3(0f, lift, 0f);
        view.pivot = pivot;
        view.rotation = Quaternion.Euler(pitch, yaw, 0f);
        view.size = size;
        view.Repaint();
        return "aim pitch=" + pitch + " yaw=" + yaw + " size=" + size + " pivot=" + pivot;
    }

    public static string Close()
    {
        shownCap = null;
        root = null;
        if (!scene.IsValid())
        {
            GameObject found = GameObject.Find("HullCapPreview");
            if (found != null)
            {
                scene = found.scene;
            }
        }

        if (scene.IsValid())
        {
            EditorSceneManager.CloseScene(scene, true);
            scene = default;
            return "closed";
        }

        return "nothing";
    }

    private static ProceduralHullRing Ring(Transform parent, PartMetrics metrics, Vector3 local,
        PartKind kind)
    {
        PartCatalog.PartVisual visual = PartCatalog.CreateVisual(
            kind, metrics, null,
            PartCatalog.HullRingHullMaterial, PartCatalog.HullRingPrimerMaterial,
            PartCatalog.HullRingSolderMaterial, parent,
            withCollider: true, hullRingSealed: true);
        visual.Root.transform.localPosition = local;
        visual.Root.transform.localRotation = Quaternion.identity;
        return visual.Root.GetComponent<ProceduralHullRing>();
    }

    // ─── Headless builder logic ──────────────────────────────────────────────

    /// <summary>
    /// The M-08 lid as a CATALOG part: AddPart on a ring, the auto-lid stand-down,
    /// the geometry of the visual, and ring removal taking the lid with it.
    /// </summary>
    public static string Part()
    {
        PartCatalog.EnsureHullRingMaterials();

        var builder = (SpacecraftBuilder)System.Runtime.Serialization.FormatterServices
            .GetUninitializedObject(typeof(SpacecraftBuilder));
        var parts = new List<PlacedPart>();
        typeof(SpacecraftBuilder).GetField("parts", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(builder, parts);
        typeof(SpacecraftBuilder).GetField("HullCaps")
            .SetValue(builder, HullCapMode.OnLaunch);

        PartMetrics ringMetrics = PartCatalog.MeasureHullRing(1.5f, 1.0f, true);
        PlacedPart ring = builder.AddPart(
            PartKind.HullRing, ringMetrics, Vector3.zero, -1, false,
            hullRingSealed: true);
        PartMetrics capMetrics = PartCatalog.MeasureHullCap(ringMetrics.Radius);
        PlacedPart cap = builder.AddPart(
            PartKind.HullCap, capMetrics, new Vector3(0f, ringMetrics.Height, 0f), 0, true);

        ProceduralHullRing ringVisual = ring.Visual.Root.GetComponent<ProceduralHullRing>();
        ProceduralHullCap capVisual = cap.Visual.Root.GetComponent<ProceduralHullCap>();
        MeshRenderer capRenderer = cap.Visual.Root.GetComponent<MeshRenderer>();
        MeshCollider capCollider = cap.Visual.Root.GetComponent<MeshCollider>();

        // At launch the ring's top is taken by the part: no second, auto lid.
        typeof(SpacecraftBuilder).GetMethod("HullCapsForLaunch", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(builder, null);
        bool noAutoLid = ProceduralHullCap.Find(ringVisual) == null;

        bool parented = cap.ParentIndex == 0 && cap.ParentOnTop && ring.TopOccupied
            && cap.BottomOccupied;
        bool geometry = capVisual != null && capVisual.Host == null
            && Mathf.Abs(capVisual.Radius - ringMetrics.Radius) < 1e-4f
            && Mathf.Abs(capVisual.BoreRadius
                - (ringMetrics.Radius - PartCatalog.HullRingWallThickness(PartKind.HullRing))) < 1e-4f;
        bool renderer = capRenderer != null && capRenderer.sharedMaterials.Length == 4
            && cap.Visual.Root.GetComponent<MeshFilter>() != null
            && cap.Visual.Root.GetComponent<MeshFilter>().sharedMesh != null
            && cap.Visual.Root.GetComponent<MeshFilter>().sharedMesh.subMeshCount == 4;
        bool collider = capCollider != null && capCollider.convex && capCollider.enabled;
        bool mass = capMetrics.MassKg > 20d && capMetrics.MassKg < 2000d;
        bool onTop = Mathf.Abs(cap.Pivot.y - (ring.Pivot.y + ringMetrics.Height)) < 1e-4f;
        bool footsteps = capVisual != null && capVisual.GetComponent<MeshCollider>() != null;

        int before = parts.Count;
        GameObject ringObject = ring.Visual != null ? ring.Visual.Root : null;
        GameObject capObject = cap.Visual != null ? cap.Visual.Root : null;
        ring.Visual = null;                     // RemoveAt would Destroy the visuals;
        cap.Visual = null;                      // in edit mode keep them and clean up by hand.
        builder.RemoveAt(0);
        bool ringTakesLid = before == 2 && parts.Count == 0;

        if (capObject != null)
        {
            Object.DestroyImmediate(capObject);
        }

        if (ringObject != null)
        {
            Object.DestroyImmediate(ringObject);
        }

        return string.Format(
            "parented={0} noAutoLid={1} geometry={2} renderer={3} collider={4} mass={5} onTop={6} ringTakesLid={7}"
            + " | cap {8:F0} kg Ø {9:F2} m H {10:F3} m, footsteps={11}",
            parented, noAutoLid, geometry, renderer, collider,
            mass.ToString() + "(" + capMetrics.MassKg.ToString("F0") + "kg)", onTop, ringTakesLid,
            capMetrics.MassKg, capMetrics.Radius * 2f, capMetrics.Height, footsteps);
    }

    /// <summary>
    /// The generous top aim used by the M-08: a wide ring's centre is empty air,
    /// so the reticle must catch the lid from anywhere over the ring's silhouette
    /// (looking down into the bore, or at the rim from the side), while a ray
    /// that misses the ring and an occupied top do not snap.
    /// </summary>
    public static string AimTest()
    {
        var parts = new List<PlacedPart>();
        PartMetrics ringMetrics = PartCatalog.MeasureHullRing(1.5f, 1.0f, true);
        parts.Add(new PlacedPart
        {
            Kind = PartKind.HullRing, Metrics = ringMetrics, Pivot = Vector3.zero,
        });

        Vector3 intoBore = new Vector3(0f, 2.5f, -1.5f);
        Vector3 farWall = new Vector3(0f, 0.2f, 1.2f);
        bool top = BuildMath.TryFindTopNodeAim(
                parts, intoBore, (farWall - intoBore).normalized, 1.05f, out BuildMath.SnapHit topHit)
            && topHit.PartIndex == 0 && topHit.OnTop
            && Mathf.Abs(topHit.Pivot.y - 1f) < 1e-4f;

        Vector3 atRim = new Vector3(0f, 1.2f, 4.5f);
        Vector3 rim = new Vector3(0f, 1.0f, 1.5f);
        bool side = BuildMath.TryFindTopNodeAim(
                parts, atRim, (rim - atRim).normalized, 1.05f, out BuildMath.SnapHit sideHit)
            && sideHit.PartIndex == 0;

        Vector3 missPoint = new Vector3(6f, 0.2f, 1.2f);
        bool miss = !BuildMath.TryFindTopNodeAim(
            parts, intoBore, (missPoint - intoBore).normalized, 1.05f, out _);

        parts[0].TopOccupied = true;
        bool occupied = !BuildMath.TryFindTopNodeAim(
            parts, intoBore, (farWall - intoBore).normalized, 1.05f, out _);

        return string.Format(
            "top={0} side={1} miss={2} occupied={3} | pivot={4}",
            top, side, miss, occupied, topHit.Pivot.ToString("F2"));
    }

    public static string Logic()
    {
        PartCatalog.EnsureHullRingMaterials();

        var builder = (SpacecraftBuilder)System.Runtime.Serialization.FormatterServices
            .GetUninitializedObject(typeof(SpacecraftBuilder));
        var parts = new List<PlacedPart>();
        FieldInfo partsField = typeof(SpacecraftBuilder).GetField(
            "parts", BindingFlags.Instance | BindingFlags.NonPublic);
        partsField.SetValue(builder, parts);

        FieldInfo modeField = typeof(SpacecraftBuilder).GetField("HullCaps");
        modeField.SetValue(builder, HullCapMode.OnLaunch);

        PartMetrics ringMetrics = PartCatalog.MeasureHullRing(1.5f, 1.0f, true);
        PartCatalog.PartVisual visual = PartCatalog.CreateVisual(
            PartKind.HullRing, ringMetrics, null,
            PartCatalog.HullRingHullMaterial, PartCatalog.HullRingPrimerMaterial,
            PartCatalog.HullRingSolderMaterial, null,
            withCollider: true, hullRingSealed: true);
        visual.Root.name = "HullCapLogicRing";

        ProceduralHullRing ring = visual.Root.GetComponent<ProceduralHullRing>();
        parts.Add(new PlacedPart
        {
            Kind = PartKind.HullRing, Metrics = ringMetrics, Pivot = Vector3.zero, Visual = visual,
        });

        MethodInfo launch = typeof(SpacecraftBuilder).GetMethod(
            "HullCapsForLaunch", BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo refresh = typeof(SpacecraftBuilder).GetMethod(
            "RefreshHullCaps", BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo afterFlight = typeof(SpacecraftBuilder).GetMethod(
            "HullCapsAfterFlight", BindingFlags.Instance | BindingFlags.NonPublic);

        launch.Invoke(builder, null);
        ProceduralHullCap cap = ProceduralHullCap.Find(ring);
        bool mountedAtLaunch = cap != null && cap.GetComponent<MeshRenderer>().enabled;

        // A tank standing on the top node: the lid is no longer needed.
        var tankMetrics = new PartMetrics(1.5f, 1.5f, 2f, 1f, 0f, 2f, 1000d, 1e6, 1e5);
        parts.Add(new PlacedPart
        {
            Kind = PartKind.FuelTank, Metrics = tankMetrics, Pivot = new Vector3(0f, 1.0f, 0f),
        });
        refresh.Invoke(builder, null);
        bool removedUnderTank = ProceduralHullCap.Find(ring) == null;

        // Tank gone: the lid comes back on the same free end.
        parts.RemoveAt(1);
        refresh.Invoke(builder, null);
        cap = ProceduralHullCap.Find(ring);
        bool restored = cap != null && cap.GetComponent<MeshRenderer>().enabled;

        // Back to the build pad: the top opens again (OnLaunch mode).
        afterFlight.Invoke(builder, null);
        bool removedInBuild = ProceduralHullCap.Find(ring) == null;

        // Always mode: a lid is there even in build mode.
        modeField.SetValue(builder, HullCapMode.Always);
        refresh.Invoke(builder, null);
        cap = ProceduralHullCap.Find(ring);
        bool mountedAlways = cap != null && cap.GetComponent<MeshRenderer>().enabled;

        // Off: nothing, ever.
        modeField.SetValue(builder, HullCapMode.Off);
        refresh.Invoke(builder, null);
        bool removedOff = ProceduralHullCap.Find(ring) == null;

        Object.DestroyImmediate(visual.Root);
        return string.Format(
            "mountedAtLaunch={0} removedUnderTank={1} restored={2} removedInBuild={3} mountedAlways={4} removedOff={5}",
            mountedAtLaunch, removedUnderTank, restored, removedInBuild, mountedAlways, removedOff);
    }
}
