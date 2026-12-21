using Galilego.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace Galilego.Spacecraft
{
    /// <summary>
    /// M-12 wall television: a thin flat panel bent to the inner wall of a hull
    /// ring. Geometry lives in <see cref="TvMesh"/>; this component owns the
    /// reusable body/screen meshes, the four housing materials and the separate
    /// screen child renderer (the screen is its own renderer so the tablet and
    /// navigation controllers can bind their texture to it).
    ///
    /// The pivot is on the ring axis at the screen's vertical centre; local +X
    /// points to the middle of the wall spot, +Y is up.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class ProceduralTv : MonoBehaviour
    {
        [Header("Телевизор M-12")]
        [Tooltip("Радиус внутренней стенки кольца (обода), м. По нему гнётся панель.")]
        [Min(0.2f)] public float Radius = 1.372f;

        [Header("Материалы")]
        [Tooltip("Тёмный графитовый корпус.")]
        public Material BodyMaterial;

        [Tooltip("Глянцевая чёрная лицевая рамка вокруг экрана.")]
        public Material BezelMaterial;

        [Tooltip("Сатиновый алюминиевый фаски по краю панели.")]
        public Material TrimMaterial;

        [Tooltip("Светящаяся акцентная полоса и индикатор.")]
        public Material AccentMaterial;

        [Tooltip("Шаблон материала экрана (HDRP/Unlit); контроллер делает свою копию.")]
        public Material ScreenMaterial;

        public const int SubmeshCount = TvMesh.SubmeshCount;

        private Mesh bodyMesh;
        private Mesh screenMesh;
        private bool ownsBodyMesh;
        private bool ownsScreenMesh;
        private MeshFilter filter;
        private MeshRenderer meshRenderer;
        private GameObject screenObject;
        private MeshFilter screenFilter;
        private MeshRenderer screenRenderer;

        /// <summary>Screen child renderer (valid UVs, one material).</summary>
        public Renderer ScreenRenderer
        {
            get
            {
                Ensure();
                return screenRenderer;
            }
        }

        private void OnEnable()
        {
            Ensure();
            Rebuild();
        }

        private void OnValidate()
        {
            if (!isActiveAndEnabled)
            {
                return;
            }

            Radius = Mathf.Max(0.2f, Radius);
#if UNITY_EDITOR
            UnityEditor.EditorApplication.delayCall -= RebuildDelayed;
            UnityEditor.EditorApplication.delayCall += RebuildDelayed;
#else
            Rebuild();
#endif
        }

#if UNITY_EDITOR
        private void RebuildDelayed()
        {
            UnityEditor.EditorApplication.delayCall -= RebuildDelayed;
            if (this != null && isActiveAndEnabled)
            {
                Rebuild();
            }
        }
#endif

        private void Ensure()
        {
            if (filter == null)
            {
                filter = GetComponent<MeshFilter>();
            }

            if (meshRenderer == null)
            {
                meshRenderer = GetComponent<MeshRenderer>();
            }

            if (filter != null && filter.sharedMesh != null)
            {
                bodyMesh = filter.sharedMesh;
            }

            if (bodyMesh == null)
            {
                bodyMesh = new Mesh { hideFlags = RuntimeAssetFlags.Generated };
                ownsBodyMesh = true;
                if (filter != null)
                {
                    filter.sharedMesh = bodyMesh;
                }
            }

            if (screenObject == null)
            {
                Transform existing = transform.Find("TvScreen");
                if (existing != null)
                {
                    screenObject = existing.gameObject;
                }
                else
                {
                    screenObject = new GameObject("TvScreen");
                    screenObject.transform.SetParent(transform, false);
                }
            }

            if (screenFilter == null)
            {
                screenFilter = screenObject.GetComponent<MeshFilter>();
                if (screenFilter == null)
                {
                    screenFilter = screenObject.AddComponent<MeshFilter>();
                }
            }

            if (screenRenderer == null)
            {
                screenRenderer = screenObject.GetComponent<MeshRenderer>();
                if (screenRenderer == null)
                {
                    screenRenderer = screenObject.AddComponent<MeshRenderer>();
                }
            }

            if (screenFilter.sharedMesh != null)
            {
                screenMesh = screenFilter.sharedMesh;
            }

            if (screenMesh == null)
            {
                screenMesh = new Mesh { hideFlags = RuntimeAssetFlags.Generated };
                ownsScreenMesh = true;
                screenFilter.sharedMesh = screenMesh;
            }
        }

        private void OnDestroy()
        {
            DestroyOwnedMesh(ref bodyMesh, ref ownsBodyMesh);
            DestroyOwnedMesh(ref screenMesh, ref ownsScreenMesh);
        }

        private static void DestroyOwnedMesh(ref Mesh mesh, ref bool owned)
        {
            if (!owned || mesh == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(mesh);
            }
            else
            {
                DestroyImmediate(mesh);
            }

            mesh = null;
            owned = false;
        }

        /// <summary>
        /// Rebuild for the current radius. Meshes are reused: destroying a mesh
        /// under the HDRP GPU Resident Drawer gives invalid batch IDs.
        /// </summary>
        public void Rebuild()
        {
            Ensure();
            if (bodyMesh == null)
            {
                return;
            }

            float radius = Mathf.Max(0.2f, Radius);
            TvMesh.FillBody(bodyMesh, radius);
            TvMesh.FillScreen(screenMesh, radius);

            if (meshRenderer != null)
            {
                Material body = BodyMaterial;
                Material bezel = BezelMaterial != null ? BezelMaterial : body;
                Material trim = TrimMaterial != null ? TrimMaterial : bezel;
                Material accent = AccentMaterial != null ? AccentMaterial : bezel;
                meshRenderer.sharedMaterials = new[] { body, bezel, trim, accent };
            }

            if (screenRenderer != null)
            {
                screenRenderer.sharedMaterial = ScreenMaterial;
                screenRenderer.shadowCastingMode = ShadowCastingMode.Off;
                screenRenderer.receiveShadows = false;
                screenRenderer.lightProbeUsage = LightProbeUsage.Off;
                screenRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }
        }
    }
}
