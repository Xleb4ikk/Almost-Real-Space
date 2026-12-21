using System.IO;
using System.Text;
using Galilego.Building;
using Galilego.Spacecraft;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

/// <summary>
/// Offscreen studio renders of the M-11 porthole from a throw-away additive scene
/// (a copy of the BuilderPreview studio: fixed exposure 0 EV, Neutral tonemap,
/// no bloom, Lumen point lights), saved as PNGs next to the project.
///
///   unity command run_script --file AgentScripts/PortholeShot.cs --entry PortholeShot.Run
///
/// Writes Screenshots/porthole_row.png (all four stacks), porthole_close.png
/// (default + max glass), porthole_rim.png (low close-up of the max glass rim
/// where the armour ribs meet the collar), porthole_inside.png (from inside)
/// and porthole_angles.png (default glass at cone angles 10°, 30°, 45°, 60°).
/// </summary>
public static class PortholeShot
{
    private const int Width = 1280;
    private const int Height = 720;
    private const int Layer = 30;

    public static string Run()
    {
        PartCatalog.EnsureHullRingMaterials();
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        SceneManager.SetActiveScene(scene);

            var root = new GameObject("PortholeShotRig") { layer = Layer };
            VolumeProfile profile = null;
            try
            {
                GameObject row = BuildRow(root.transform, null, out string info);

                profile = CreateProfile();
                Camera camera = CreateCamera();
                BuildLights(root.transform);
                SetLayer(root, Layer);

                string rowShot = Render(camera, "porthole_row.png",
                    new Vector3(0f, 8.0f, 19.5f), new Vector3(0f, 0.95f, 0f), 28f, false);
                string close = Render(camera, "porthole_close.png",
                    new Vector3(0f, 4.8f, 8.8f), new Vector3(0f, 1.36f, 0f), 30f, false);
                string rim = Render(camera, "porthole_rim.png",
                    new Vector3(2.45f, 1.24f, 2.75f), new Vector3(2.2f, 1.16f, 0f), 38f, false);

                // Inside the default-glass stack (x = -2.2): from the cabin looking up at
                // the conical inner wall (funnel) rising from the ring bore to the glass.
                float insideX = -2.2f;
                string inside = Render(camera, "porthole_inside.png",
                    new Vector3(insideX, 0.14f, 1.02f), new Vector3(insideX, 1.02f, -0.80f), 82f, true);

                // Same default glass, four cone angles: 10°, 30°, 45°, 60°.
                Object.DestroyImmediate(row);
                GameObject angleRow = BuildRow(root.transform, new[] { 10f, 30f, 45f, 60f },
                    out string angleInfo);
                SetLayer(angleRow, Layer);
                string angles = Render(camera, "porthole_angles.png",
                    new Vector3(0f, 8.0f, 19.5f), new Vector3(0f, 1.05f, 0f), 28f, false);

                return info + "\n" + rowShot + "\n" + close + "\n" + rim + "\n" + inside
                    + "\n" + angleInfo + "\n" + angles;
            }
        finally
        {
            ReleaseRenderTexture();
            if (profile != null)
            {
                Object.DestroyImmediate(profile);
            }

            Scene outdoors = SceneManager.GetSceneByPath("Assets/_Project/Scenes/OutdoorsScene.unity");
            if (outdoors.IsValid() && outdoors.isLoaded)
            {
                SceneManager.SetActiveScene(outdoors);
            }

            if (scene.IsValid() && scene.isLoaded)
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }
    }

    private static RenderTexture rt;

    private static GameObject BuildRow(Transform parent, float[] bezelOverride, out string info)
    {
        var row = new GameObject("PortholeRow") { layer = Layer };
        row.transform.SetParent(parent, false);
        PartMetrics ringMetrics = PartCatalog.MeasureHullRing(1.5f, 1.0f, true);
        var sb = new StringBuilder();
        float[] centers = { -6.6f, -2.2f, 2.2f, 6.6f };
        string[] tags = { "min", "default", "max", "glazed" };
        for (int i = 0; i < centers.Length; i++)
        {
            bool glazed = bezelOverride == null && i == 3;
            PartKind hostKind = glazed ? PartKind.HullRingWindow : PartKind.HullRing;
            PartMetrics hostMetrics = glazed
                ? PartCatalog.MeasureHullRingWindow(1.5f, 1.0f, true)
                : ringMetrics;
            PartCatalog.PartVisual ringVisual = PartCatalog.CreateVisual(
                hostKind, hostMetrics, null,
                PartCatalog.HullRingHullMaterial, PartCatalog.HullRingPrimerMaterial,
                PartCatalog.HullRingSolderMaterial, row.transform,
                withCollider: false, hullRingSealed: true);
            ringVisual.Root.transform.localPosition = new Vector3(centers[i], 0f, 0f);
            ringVisual.Root.transform.localRotation = Quaternion.identity;

            PartCatalog.PortholeGlassRange(1.5f, out _, out float maxGlass, hostKind);
            float glass = bezelOverride != null ? 0.825f : i == 0 ? 0.15f : i == 2 ? maxGlass : 0.825f;
            float bezel = bezelOverride != null ? bezelOverride[i] : 0f;
            PartMetrics metrics = PartCatalog.MeasurePorthole(hostMetrics.Radius, glass, hostKind, bezel);
            PartCatalog.PartVisual portVisual = PartCatalog.CreateVisual(
                PartKind.Porthole, metrics, null,
                PartCatalog.HullRingHullMaterial, PartCatalog.HullRingPrimerMaterial,
                PartCatalog.HullRingSolderMaterial, row.transform,
                withCollider: false, floorHole: glass, portholeBezelDegrees: bezel);
            portVisual.Root.transform.localPosition = new Vector3(centers[i], hostMetrics.Height, 0f);
            portVisual.Root.transform.localRotation = Quaternion.identity;
            float shownBezel = bezel > 0f ? bezel : PartCatalog.PortholeBezelDefaultDegrees;
            sb.AppendLine(string.Format("{0,-8} glass O{1:F2} m angle {2:F0}° H {3:F3} m mass {4:F0} kg (host {5})",
                bezelOverride != null ? "angle" : tags[i], glass * 2f, shownBezel,
                metrics.Height, metrics.MassKg, hostKind));
        }

        // Matte studio floor.
        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.name = "StudioFloor";
        floor.transform.SetParent(row.transform, false);
        floor.transform.localPosition = new Vector3(0f, -0.004f, 0f);
        floor.transform.localScale = new Vector3(4f, 1f, 4f);
        Object.DestroyImmediate(floor.GetComponent<Collider>());
        var floorMaterial = new Material(Shader.Find("HDRP/Unlit"))
        {
            name = "PortholeShotFloor",
            hideFlags = HideFlags.HideAndDontSave,
        };
        floorMaterial.SetColor("_UnlitColor", new Color(0.085f, 0.095f, 0.115f));
        floor.GetComponent<MeshRenderer>().sharedMaterial = floorMaterial;
        info = sb.ToString().TrimEnd();
        return row;
    }

    private static VolumeProfile CreateProfile()
    {
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.name = "PortholeShotProfile";
        profile.hideFlags = HideFlags.HideAndDontSave;
        var go = new GameObject("PortholeShotVolume");
        var volume = go.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 1500f;
        volume.weight = 1f;
        volume.profile = profile;

        var exposure = profile.Add<Exposure>(true);
        exposure.mode.value = ExposureMode.Fixed;
        exposure.fixedExposure.value = 0f;
        exposure.compensation.value = 0f;

        var tonemapping = profile.Add<Tonemapping>(true);
        tonemapping.mode.value = TonemappingMode.Neutral;

        var bloom = profile.Add<Bloom>(true);
        bloom.active = true;
        bloom.intensity.Override(0f);

        return profile;
    }

    private static Camera CreateCamera()
    {
        var cameraGo = new GameObject("PortholeShotCamera");
        cameraGo.transform.SetParent(GameObject.Find("PortholeShotRig").transform, false);
        var camera = cameraGo.AddComponent<Camera>();
        camera.enabled = false;
        camera.cullingMask = 1 << Layer;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.045f, 0.05f, 0.065f);
        camera.nearClipPlane = 0.02f;
        camera.farClipPlane = 300f;
        camera.allowHDR = true;
        camera.useOcclusionCulling = false;

        var hd = cameraGo.AddComponent<HDAdditionalCameraData>();
        hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
        hd.backgroundColorHDR = new Color(0.045f, 0.05f, 0.065f);
        hd.antialiasing = HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        hd.volumeLayerMask = (1 << 0) | (1 << Layer);

        rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32)
        {
            name = "PortholeShotRT",
            antiAliasing = 1,
            hideFlags = HideFlags.HideAndDontSave,
        };
        rt.Create();
        camera.targetTexture = rt;
        return camera;
    }

    private static void BuildLights(Transform parent)
    {
        // Lumen point lights, same studio recipe as BuilderPreview (key, fill, top, rim).
        PointLight(parent, "Key", new Vector3(5.5f, 9.5f, 11f), 5200f, 40f, new Color(1f, 0.965f, 0.92f));
        PointLight(parent, "Fill", new Vector3(-10f, 6.5f, 8f), 2400f, 40f, new Color(0.78f, 0.86f, 1f));
        PointLight(parent, "Top", new Vector3(0f, 12f, 1f), 3000f, 40f, new Color(1f, 0.95f, 0.88f));
        PointLight(parent, "Rim", new Vector3(0f, 5f, -11f), 2200f, 40f, new Color(0.66f, 0.79f, 1f));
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

    private static void PointLight(Transform parent, string name, Vector3 localPosition,
        float lumens, float range, Color color)
    {
        var go = new GameObject("Light_" + name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        var light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = color;
        light.range = range;
        light.lightUnit = LightUnit.Lumen;
        light.intensity = lumens;
        light.shadows = LightShadows.None;
    }

    private static string Render(Camera camera, string fileName, Vector3 position, Vector3 target,
        float fov, bool addInteriorLight)
    {
        camera.transform.position = position;
        camera.transform.rotation = Quaternion.LookRotation((target - position).normalized, Vector3.up);
        camera.fieldOfView = fov;

        GameObject inside = null;
        if (addInteriorLight)
        {
            inside = new GameObject("InsideLight") { layer = Layer };
            inside.transform.SetParent(GameObject.Find("PortholeShotRig").transform, false);
            inside.transform.position = new Vector3(position.x + 0.35f, 0.78f, 0.05f);
            var light = inside.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.95f, 0.88f);
            light.range = 8f;
            light.lightUnit = LightUnit.Lumen;
            light.intensity = 18f;
            light.shadows = LightShadows.None;
        }

        Texture2D tex = null;
        RenderTexture previous = RenderTexture.active;
        try
        {
            camera.Render();
            camera.Render();
            RenderTexture.active = rt;
            tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            tex.Apply();
            byte[] png = tex.EncodeToPNG();
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string folder = Path.Combine(projectRoot, "Screenshots");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, fileName);
            File.WriteAllBytes(path, png);
            return fileName + " " + png.Length + " bytes -> " + path;
        }
        finally
        {
            RenderTexture.active = previous;
            if (tex != null)
            {
                Object.DestroyImmediate(tex);
            }

            if (inside != null)
            {
                Object.DestroyImmediate(inside);
            }
        }
    }

    private static void ReleaseRenderTexture()
    {
        if (rt != null)
        {
            rt.Release();
            Object.DestroyImmediate(rt);
            rt = null;
        }
    }
}
