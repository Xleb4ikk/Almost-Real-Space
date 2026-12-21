using Galilego.Core;
using UnityEngine;

namespace Galilego.Spacecraft
{
    /// <summary>
    /// M-06 arc shelf around the inner wall of a hull ring. The parameters define
    /// the sector: Radius — the wall radius, ArcLength — length along that wall,
    /// Depth — how far it reaches toward the ship axis. The top face is at local
    /// y = 0 and the pivot is the ring centre, so a part placed at the ring base
    /// plus a height has its deck exactly at that height.
    ///
    /// Geometry and mass live in <see cref="ShelfMesh"/>; this component owns the
    /// reusable mesh and the four material slots (deck, frame, bolts, seam).
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class ProceduralShelf : MonoBehaviour
    {
        [Header("Полка M-06")]
        [Tooltip("Радиус внутренней стенки кольца (наружный край полки), м.")]
        [Min(0.12f)] public float Radius = 1.37f;

        [Tooltip("Длина дуги по стене кольца, м. 2πR — полное кольцо.")]
        [Min(0.1f)] public float ArcLength = ShelfMesh.DefaultArc;

        [Tooltip("Глубина от стены к центру, м.")]
        [Min(0.05f)] public float Depth = ShelfMesh.DefaultDepth;

        [Tooltip("Толщина настила, м.")]
        [Min(0.012f)] public float Thickness = ShelfMesh.Thickness;

        [Tooltip("Сегментов по дуге; 0 — подобрать по длине.")]
        [Range(0, 320)] public int Segments;

        [Header("Материалы")]
        [Tooltip("Сатинированный алюминий с алмазным рифлением.")]
        public Material DeckMaterial;

        [Tooltip("Тёмная анодированная сталь: рама, рёбра, кронштейны.")]
        public Material FrameMaterial;

        [Tooltip("Шляпки болтов.")]
        public Material BoltMaterial;

        /// <summary>Submesh count of the generated mesh.</summary>
        public static int SubmeshCount
        {
            get { return ShelfMesh.SubmeshCount; }
        }

        /// <summary>Free inner edge of the shelf (edge of the central hole).</summary>
        public float InnerRadius
        {
            get { return Mathf.Max(0.02f, Radius - Depth); }
        }

        /// <summary>Current sector description for the mesh builder.</summary>
        public ShelfShape Shape
        {
            get { return new ShelfShape(Radius, ArcLength, Depth, Thickness, Segments); }
        }

        private Mesh mesh;
        private bool ownsMesh;
        private MeshFilter filter;
        private MeshRenderer meshRenderer;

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

            ShelfMesh.Fill(mesh, Shape);
            if (meshRenderer != null)
            {
                meshRenderer.sharedMaterials = BuildMaterialSlots();
            }
        }

        private Material[] BuildMaterialSlots()
        {
            Material deck = DeckMaterial;
            Material frame = FrameMaterial != null ? FrameMaterial : deck;
            Material bolt = BoltMaterial != null ? BoltMaterial : frame;
            return new[] { deck, frame, bolt };
        }
    }
}
