using Galilego.Core;
using UnityEngine;

namespace Galilego.Spacecraft
{
    /// <summary>
    /// M-07 circular floor plate inside a hull ring. Radius is the ring bore (the
    /// plate's outer edge), HoleRadius is the round head of the keyhole hatch at
    /// the wall. The walking surface is local y = 0 and the hatch faces local +X;
    /// the part rotation points it at the chosen wall angle.
    ///
    /// Geometry and mass live in <see cref="FloorMesh"/>; this component owns the
    /// reusable mesh and the four material slots (deck, frame/trim, safety paint,
    /// bolts).
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class ProceduralFloor : MonoBehaviour
    {
        [Header("Пол M-07")]
        [Tooltip("Радиус внутренней стенки кольца (наружный край пола), м.")]
        [Min(0.15f)] public float Radius = 1.372f;

        [Tooltip("Радиус круглой головы лаза, м. Ширина паза равна 2R.")]
        [Min(0.05f)] public float HoleRadius = FloorMesh.DefaultHoleRadius;

        [Tooltip("Толщина настила, м.")]
        [Min(0.03f)] public float Thickness = FloorMesh.Thickness;

        [Tooltip("Сегментов по окружности; 0 — подобрать по радиусу.")]
        [Range(0, 320)] public int Segments;

        [Header("Материалы")]
        [Tooltip("Сатинированный алюминий с мелким рифлением «монета».")]
        public Material DeckMaterial;

        [Tooltip("Тёмная анодированная сталь: обвязка, рама, рёбра.")]
        public Material FrameMaterial;

        [Tooltip("Оранжевая предохранительная краска лаза.")]
        public Material SafetyMaterial;

        [Tooltip("Шляпки болтов.")]
        public Material BoltMaterial;

        /// <summary>Submesh count of the generated mesh.</summary>
        public static int SubmeshCount
        {
            get { return FloorMesh.SubmeshCount; }
        }

        /// <summary>Current shape description for the mesh builder.</summary>
        public FloorShape Shape
        {
            get { return new FloorShape(Radius, HoleRadius, Thickness, Segments); }
        }

        private Mesh mesh;
        private bool ownsMesh;
        private MeshFilter filter;
        private MeshRenderer meshRenderer;
        private FloorShape builtShape;
        private bool hasBuilt;

        private void OnEnable()
        {
            Ensure();
            if (!hasBuilt || !SameShape(builtShape, Shape))
            {
                Rebuild();
            }
            else if (meshRenderer != null)
            {
                meshRenderer.sharedMaterials = BuildMaterialSlots();
            }
        }

        private void OnValidate()
        {
            if (!isActiveAndEnabled)
            {
                return;
            }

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
                mesh = filter.sharedMesh;
            }

            if (mesh == null)
            {
                mesh = new Mesh { hideFlags = RuntimeAssetFlags.Generated };
                ownsMesh = true;
                if (filter != null)
                {
                    filter.sharedMesh = mesh;
                }

                hasBuilt = false;
            }
        }

        private void OnDestroy()
        {
            if (!ownsMesh || mesh == null)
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
            ownsMesh = false;
        }

        /// <summary>
        /// Rebuild for the current parameters. The mesh is reused: destroying a
        /// mesh under the GPU Resident Drawer (HDRP) gives invalid batch IDs.
        /// </summary>
        public void Rebuild()
        {
            Ensure();
            if (mesh == null)
            {
                return;
            }

            FloorShape shape = Shape;
            FloorMesh.Fill(mesh, shape);
            builtShape = shape;
            hasBuilt = true;
            if (meshRenderer != null)
            {
                meshRenderer.sharedMaterials = BuildMaterialSlots();
            }
        }

        private static bool SameShape(FloorShape a, FloorShape b)
        {
            return a.Radius == b.Radius && a.HoleRadius == b.HoleRadius
                && a.Thickness == b.Thickness && a.Segments == b.Segments;
        }

        private Material[] BuildMaterialSlots()
        {
            Material deck = DeckMaterial;
            Material frame = FrameMaterial != null ? FrameMaterial : deck;
            Material safety = SafetyMaterial != null ? SafetyMaterial : frame;
            Material bolt = BoltMaterial != null ? BoltMaterial : frame;
            return new[] { deck, frame, safety, bolt };
        }
    }
}
