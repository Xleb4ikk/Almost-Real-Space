using System.Collections.Generic;
using System.Linq;
using Galilego.Building;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Galilego.Building.EditorTools
{
    /// <summary>
    /// One-shot setup for the M-09 operator chair (menu Galilego → Building →
    /// Chair M-09 → Install):
    ///   1. Configures the OBJ importer (standard materials, 1 unit = 1 m, no
    ///      cameras/lights, readable mesh) and reimports it.
    ///   2. Creates the seven HDRP/Lit materials (charcoal frame, dark pads,
    ///      light shell, metal, cyan glow, red strip, amber accent) and remaps
    ///      the model's material slots onto them.
    ///   3. Saves the imported model as Operator_Chair.prefab.
    ///   4. Assigns it to the SpacecraftBuilder in OutdoorsScene.
    /// The tool is idempotent: re-running updates the materials, the prefab and
    /// the scene reference.
    /// </summary>
    public static class ChairSetupTool
    {
        private const string ModelPath = "Assets/_Project/Models/Parts/Chair/Operator_Chair.obj";
        private const string MaterialFolder = "Assets/_Project/Materials/Parts/Chair";
        private const string PrefabPath = "Assets/_Project/Models/Parts/Chair/Operator_Chair.prefab";
        private const string ScenePath = "Assets/_Project/Scenes/OutdoorsScene.unity";

        private sealed class MaterialSpec
        {
            public string Name;
            public Color Color;
            public float Metallic;
            public float Smoothness;
            public float Emission;
        }

        // Same palette the archive shipped in ChairMaterials.cs.
        private static readonly MaterialSpec[] Materials =
        {
            new MaterialSpec { Name = "Chair_Dark", Color = new Color(0.105f, 0.110f, 0.125f), Metallic = 0.50f, Smoothness = 0.45f },
            new MaterialSpec { Name = "Chair_Panel", Color = new Color(0.200f, 0.205f, 0.230f), Metallic = 0.10f, Smoothness = 0.35f },
            new MaterialSpec { Name = "Chair_Light", Color = new Color(0.740f, 0.750f, 0.780f), Metallic = 0.30f, Smoothness = 0.50f },
            new MaterialSpec { Name = "Chair_Metal", Color = new Color(0.420f, 0.440f, 0.470f), Metallic = 0.85f, Smoothness = 0.55f },
            new MaterialSpec { Name = "Chair_Glow", Color = new Color(0.250f, 0.900f, 1.000f), Metallic = 0f, Smoothness = 0.50f, Emission = 4f },
            new MaterialSpec { Name = "Chair_Red", Color = new Color(0.950f, 0.100f, 0.080f), Metallic = 0f, Smoothness = 0.50f, Emission = 3f },
            new MaterialSpec { Name = "Chair_Accent", Color = new Color(0.950f, 0.620f, 0.100f), Metallic = 0.20f, Smoothness = 0.45f },
        };

        [MenuItem("Galilego/Building/Chair M-09/Install")]
        public static void Install()
        {
            if (!AssetDatabase.LoadAssetAtPath<Object>(ModelPath))
            {
                Debug.LogError("[Chair] нет модели: " + ModelPath);
                return;
            }

            AssetDatabase.ImportAsset(ModelPath, ImportAssetOptions.ForceSynchronousImport);
            ConfigureImporter();
            EnsureMaterials();
            GameObject prefab = SavePrefab();
            BindScene(prefab);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Chair] готово: " + PrefabPath);
        }

        private static void ConfigureImporter()
        {
            var importer = AssetImporter.GetAtPath(ModelPath) as ModelImporter;
            if (importer == null)
            {
                Debug.LogError("[Chair] не ModelImporter: " + ModelPath);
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

                AssetDatabase.CreateFolder("Assets/_Project/Materials/Parts", "Chair");
            }

            Shader shader = Shader.Find("HDRP/Lit");
            if (shader == null)
            {
                Debug.LogError("[Chair] шейдер HDRP/Lit не найден.");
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
                if (spec.Emission > 0f)
                {
                    // HDRP/Lit: HDR emission is carried by _EmissiveColor; the LDR
                    // copy and the mode keep the inspector consistent.
                    Color emissive = spec.Color * spec.Emission;
                    material.SetColor("_EmissiveColor", emissive);
                    material.SetColor("_EmissiveColorLDR", spec.Color);
                    material.SetFloat("_EmissiveColorMode", 0f);
                    material.SetFloat("_EmissiveIntensity", spec.Emission);
                }
                else
                {
                    material.SetColor("_EmissiveColor", Color.black);
                    material.SetFloat("_EmissiveIntensity", 0f);
                }

                material.enableInstancing = true;
                EditorUtility.SetDirty(material);

                // Map the OBJ material slot onto this asset and remember the
                // mapping in the model's meta, exactly like the archive script.
                foreach (AssetImporter importer in AssetImportersForModel())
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

        private static IEnumerable<AssetImporter> AssetImportersForModel()
        {
            AssetImporter importer = AssetImporter.GetAtPath(ModelPath);
            if (importer != null)
            {
                yield return importer;
            }
        }

        private static GameObject SavePrefab()
        {
            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (model == null)
            {
                Debug.LogError("[Chair] модель не импортировалась: " + ModelPath);
                return null;
            }

            GameObject instance = Object.Instantiate(model);
            instance.name = "Operator_Chair";
            // Keep the imported root rotation/scale; only put it at the origin.
            instance.transform.position = Vector3.zero;

            Bounds bounds = WorldBounds(instance);
            Debug.Log(string.Format(
                "[Chair] модель: bounds min=({0:F3}, {1:F3}, {2:F3}) max=({3:F3}, {4:F3}, {5:F3}), size=({6:F3}, {7:F3}, {8:F3})",
                bounds.min.x, bounds.min.y, bounds.min.z,
                bounds.max.x, bounds.max.y, bounds.max.z,
                bounds.size.x, bounds.size.y, bounds.size.z));

            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(instance, PrefabPath);
            Object.DestroyImmediate(instance);
            return prefab;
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
                    Debug.LogError("[Chair] нет сцены: " + ScenePath);
                    return;
                }

                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            SpacecraftBuilder builder = Object
                .FindObjectsByType<SpacecraftBuilder>(FindObjectsInactive.Include)
                .FirstOrDefault();
            if (builder == null)
            {
                Debug.LogError("[Chair] в сцене нет SpacecraftBuilder.");
                return;
            }

            builder.ChairPrefab = prefab;
            EditorUtility.SetDirty(builder);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[Chair] ChairPrefab назначен на " + builder.gameObject.name);
        }
    }
}
