using System.Collections.Generic;
using System.Linq;
using System.Text;
using Galilego.Building;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Galilego.Building.EditorTools
{
    /// <summary>
    /// One-shot setup for the M-13 flight joystick (menu Galilego → Building →
    /// Joystick M-13 → Install):
    ///   1. Configures the FBX importer (standard materials, 1 unit = 1 m, no
    ///      cameras/lights/animation, readable mesh) and reimports it.
    ///   2. Creates the three HDRP/Lit materials (base grey, dark pit, dark lever)
    ///      and remaps the model's material slots onto them.
    ///   3. Saves the imported model as Joystick_Lever.prefab (the Lever_Pivot /
    ///      Lever_Twist hierarchy stays intact for the runtime tilt + twist).
    ///   4. Assigns it to the SpacecraftBuilder in OutdoorsScene.
    /// The tool is idempotent: re-running updates materials, prefab and scene.
    /// </summary>
    public static class JoystickSetupTool
    {
        private const string ModelPath = "Assets/_Project/Models/Parts/Joystick/joystick_lever.fbx";
        private const string MaterialFolder = "Assets/_Project/Materials/Parts/Joystick";
        private const string PrefabPath = "Assets/_Project/Models/Parts/Joystick/Joystick_Lever.prefab";
        private const string ScenePath = "Assets/_Project/Scenes/OutdoorsScene.unity";
        private const string RootName = "Joystick_Lever";

        /// <summary>Lever pivot height above the base bottom (authored in joystick_lever.glb), m.</summary>
        private const float PivotHeightMeters = 0.036f;

        private sealed class MaterialSpec
        {
            public string Name;
            public Color Color;
            public float Metallic;
            public float Smoothness;
        }

        // The palette shipped with the model (joystick_lever.glb): base grey,
        // near-black pit and dark lever. Metallic/smoothness are tuned for HDRP
        // so the base reads as painted alloy and the grip as rubber.
        private static readonly MaterialSpec[] Materials =
        {
            new MaterialSpec { Name = "Base_Grey", Color = new Color(0.620f, 0.640f, 0.660f), Metallic = 0.25f, Smoothness = 0.52f },
            new MaterialSpec { Name = "Pit_Dark", Color = new Color(0.015f, 0.015f, 0.018f), Metallic = 0.05f, Smoothness = 0.20f },
            new MaterialSpec { Name = "Lever_Dark", Color = new Color(0.020f, 0.022f, 0.026f), Metallic = 0.10f, Smoothness = 0.38f },
        };

        [MenuItem("Galilego/Building/Joystick M-13/Install")]
        public static void Install()
        {
            if (!AssetDatabase.LoadAssetAtPath<Object>(ModelPath))
            {
                Debug.LogError("[Joystick] нет модели: " + ModelPath);
                return;
            }

            AssetDatabase.ImportAsset(ModelPath, ImportAssetOptions.ForceSynchronousImport);
            ConfigureImporter();
            EnsureMaterials();
            GameObject prefab = SavePrefab();
            BindScene(prefab);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Joystick] готово: " + PrefabPath);
        }

        private static void ConfigureImporter()
        {
            var importer = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
            if (importer == null)
            {
                Debug.LogError("[Joystick] не ModelImporter: " + ModelPath);
                return;
            }

            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
            importer.importCameras = false;
            importer.importLights = false;
            importer.importAnimation = false;
            importer.isReadable = true;
            importer.globalScale = 1f;
            importer.useFileUnits = true;
            importer.SaveAndReimport();
        }

        private static void EnsureMaterials()
        {
            if (!AssetDatabase.IsValidFolder(MaterialFolder))
            {
                if (!AssetDatabase.IsValidFolder("Assets/_Project/Materials/Parts"))
                {
                    AssetDatabase.CreateFolder("Assets/_Project/Materials", "Parts");
                }

                AssetDatabase.CreateFolder("Assets/_Project/Materials/Parts", "Joystick");
            }

            Shader shader = Shader.Find("HDRP/Lit");
            if (shader == null)
            {
                Debug.LogError("[Joystick] шейдер HDRP/Lit не найден.");
                return;
            }

            var importers = new HashSet<AssetImporter>();
            foreach (MaterialSpec spec in Materials)
            {
                string path = MaterialFolder + "/" + spec.Name + ".mat";
                var material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null)
                {
                    material = new Material(shader);
                    AssetDatabase.CreateAsset(material, path);
                }

                material.shader = shader;
                material.SetColor("_BaseColor", spec.Color);
                material.SetFloat("_Metallic", spec.Metallic);
                material.SetFloat("_Smoothness", spec.Smoothness);
                material.SetFloat("_SmoothnessTextureChannel", 0f);
                material.SetColor("_EmissiveColor", Color.black);
                material.SetFloat("_EmissiveIntensity", 0f);
                material.enableInstancing = true;
                EditorUtility.SetDirty(material);

                AssetImporter importer = AssetImporter.GetAtPath(ModelPath);
                if (importer != null)
                {
                    importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), spec.Name), material);
                    importers.Add(importer);
                }
            }

            foreach (AssetImporter importer in importers)
            {
                importer.SaveAndReimport();
            }
        }

        private static GameObject SavePrefab()
        {
            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (model == null)
            {
                Debug.LogError("[Joystick] модель не импортировалась: " + ModelPath);
                return null;
            }

            GameObject instance = Object.Instantiate(model);
            instance.name = RootName;
            instance.transform.position = Vector3.zero;

            // Blender's FBX exporter bakes the Y-up conversion into the lever
            // children as a -90° X rotation on Lever_Twist and mirrored offsets,
            // which leaves the stick lying along +Z. The authored hierarchy is
            // clean Y-up (see joystick_lever.glb): restore the pivot at y=0.036
            // and put both twist and stick back on that pivot, unrotated.
            Transform pivot = FindDeep(instance.transform, "Lever_Pivot");
            Transform twist = FindDeep(instance.transform, "Lever_Twist");
            Transform stick = FindDeep(instance.transform, "Lever_Stick");
            if (pivot == null || twist == null || stick == null)
            {
                Debug.LogError("[Joystick] в модели нет Lever_Pivot / Lever_Twist / Lever_Stick — анимация рычага не заработает.");
            }
            else
            {
                pivot.localPosition = new Vector3(0f, PivotHeightMeters, 0f);
                pivot.localRotation = Quaternion.identity;
                twist.localPosition = Vector3.zero;
                twist.localRotation = Quaternion.identity;
                stick.localPosition = Vector3.zero;
                stick.localRotation = Quaternion.identity;
            }

            Bounds bounds = WorldBounds(instance);
            var names = new StringBuilder();
            foreach (Transform t in instance.GetComponentsInChildren<Transform>(true))
            {
                if (names.Length > 0)
                {
                    names.Append(" | ");
                }

                names.Append(t.name).Append(" @ ").Append(t.localPosition.ToString("F3"))
                    .Append(" rot ").Append(t.localEulerAngles.ToString("F1"));
            }

            Debug.Log(string.Format(
                "[Joystick] модель: bounds min=({0:F3}, {1:F3}, {2:F3}) max=({3:F3}, {4:F3}, {5:F3}), size=({6:F3}, {7:F3}, {8:F3}) | {9}",
                bounds.min.x, bounds.min.y, bounds.min.z,
                bounds.max.x, bounds.max.y, bounds.max.z,
                bounds.size.x, bounds.size.y, bounds.size.z, names));

            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(instance, PrefabPath);
            Object.DestroyImmediate(instance);
            return prefab;
        }

        private static Transform FindDeep(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == name)
                {
                    return t;
                }
            }

            return null;
        }

        private static Bounds WorldBounds(GameObject root)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            bool has = false;
            Bounds bounds = default;
            foreach (Renderer renderer in renderers)
            {
                if (renderer == null)
                {
                    continue;
                }

                if (!has)
                {
                    bounds = renderer.bounds;
                    has = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }

            return bounds;
        }

        private static void BindScene(GameObject prefab)
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (!System.IO.File.Exists(ScenePath))
                {
                    Debug.LogError("[Joystick] нет сцены: " + ScenePath);
                    return;
                }

                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            SpacecraftBuilder builder = Object
                .FindObjectsByType<SpacecraftBuilder>(FindObjectsInactive.Include)
                .FirstOrDefault();
            if (builder == null)
            {
                Debug.LogError("[Joystick] в сцене нет SpacecraftBuilder.");
                return;
            }

            builder.JoystickPrefab = prefab;
            EditorUtility.SetDirty(builder);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[Joystick] JoystickPrefab назначен на " + builder.gameObject.name);
        }
    }
}
