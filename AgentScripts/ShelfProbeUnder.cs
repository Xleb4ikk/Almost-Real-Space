using System.IO;
using System.Reflection;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Renders the M-06 shelf from below through the private inventory studio rig.</summary>
public static class ShelfProbeUnder
{
    public static string Run()
    {
        BuilderUI ui = Object.FindAnyObjectByType<BuilderUI>();
        if (ui == null)
        {
            return "no builder UI";
        }

        object preview = typeof(BuilderUI)
            .GetField("preview", BindingFlags.NonPublic | BindingFlags.Instance)
            ?.GetValue(ui);
        if (preview == null)
        {
            return "no preview";
        }

        System.Type t = preview.GetType();
        const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
        t.GetMethod("EnsureRig", Flags)?.Invoke(preview, null);
        Camera camera = (Camera)t.GetField("camera", Flags)?.GetValue(preview);
        Transform spinner = (Transform)t.GetField("spinner", Flags)?.GetValue(preview);
        GameObject floor = (GameObject)t.GetField("floor", Flags)?.GetValue(preview);
        var visual = (PartCatalog.PartVisual)t.GetField("visual", Flags)?.GetValue(preview);
        if (camera == null || spinner == null)
        {
            return "no rig";
        }

        if (visual != null && visual.Root != null)
        {
            visual.Root.SetActive(false);
        }

        if (floor != null)
        {
            floor.SetActive(false);
        }

        spinner.localPosition = Vector3.zero;
        spinner.localRotation = Quaternion.identity;

        PartMetrics metrics = PartCatalog.MeasureShelf(1.372f, 2f, 0.872f);
        PartCatalog.PartVisual shelf = PartCatalog.CreateVisual(
            PartKind.Shelf, metrics, null, null, null, null, spinner, withCollider: false);
        if (shelf == null || shelf.Root == null)
        {
            return "no shelf";
        }

        SetLayer(shelf.Root, 31);
        Renderer[] renderers = shelf.Root.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < renderers.Length; i++)
        {
            renderers[i].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderers[i].receiveShadows = false;
            renderers[i].lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        }

        Transform rig = spinner.parent;
        t.GetMethod("BuildStudioLights", Flags)?.Invoke(preview, new object[] { 1.4f, PartKind.Shelf });

        // Extra soft light under the deck so the brackets and the underside read.
        var under = new GameObject("ShelfUnderFill") { layer = 31 };
        under.transform.SetParent(rig, false);
        under.transform.localPosition = new Vector3(0.75f, -1.4f, 0.3f);
        var light = under.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(0.80f, 0.88f, 1f);
        light.range = 8f;
        light.intensity = 1.6e4f;
        light.lightUnit = LightUnit.Lumen;
        light.shadows = LightShadows.None;

        Vector3 target = rig.position + new Vector3(0.78f, 0f, 0f);
        camera.transform.position = target + new Vector3(-2.5f, -1.25f, 3.0f);
        camera.transform.LookAt(target, Vector3.up);

        object[] args = { null, "ShelfUnder", false };
        t.GetMethod("RenderKeyed", Flags)?.Invoke(preview, args);
        Texture2D texture = args[0] as Texture2D;
        if (texture == null)
        {
            return "no texture";
        }

        Directory.CreateDirectory(@"C:\tmp");
        File.WriteAllBytes(@"C:\tmp\shelf_under.png", texture.EncodeToPNG());
        return "saved " + texture.width + "x" + texture.height;
    }

    private static void SetLayer(GameObject go, int layer)
    {
        go.layer = layer;
        Transform t = go.transform;
        for (int i = 0; i < t.childCount; i++)
        {
            SetLayer(t.GetChild(i).gameObject, layer);
        }
    }
}
