using Galilego.Core;
using UnityEngine;

namespace Galilego.Spacecraft
{
    /// <summary>
    /// M-10 ladder. Length is the rail length from the foot to the rail tips,
    /// Above the part of it over the landing, WallRadius the radius of the
    /// cylinder it is bolted to (its plates follow that curvature), Mount what
    /// it stands on. The visual is built with the climber side along local +Z and
    /// the landing contact line at the part pivot; the part rotation carries the
    /// facing, so turning the ladder never rebuilds the mesh.
    ///
    /// Geometry and mass live in <see cref="LadderMesh"/>; this component owns
    /// the reusable mesh and the five material slots (rails, rungs, brackets,
    /// bolts, safety paint).
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class ProceduralLadder : MonoBehaviour
    {
        [Header("Лестница M-10")]
        [Tooltip("Полная длина реек от пяток до верхних концов, м.")]
        [Min(1f)] public float Length = 3.2f;

        [Tooltip("Часть реек над площадкой (поручни), м.")]
        [Range(0.3f, 1.5f)] public float Above = LadderMesh.GrabHeight;

        [Tooltip("Радиус стенки, к которой крепится лестница, м.")]
        [Min(0.5f)] public float WallRadius = 1.5f;

        [Tooltip("К чему крепится: оболочка снаружи, стенка кольца изнутри, кромка полки.")]
        public LadderMount Mount = LadderMount.Exterior;

        [Header("Материалы")]
        [Tooltip("Анодированный алюминий: рейки.")]
        public Material RailMaterial;

        [Tooltip("Алюминиевые ступени.")]
        public Material RungMaterial;

        [Tooltip("Тёмная сталь: кронштейны, пластины, опоры.")]
        public Material BracketMaterial;

        [Tooltip("Шляпки болтов.")]
        public Material BoltMaterial;

        [Tooltip("Оранжевая предохранительная краска на концах реек.")]
        public Material SafetyMaterial;

        /// <summary>Submesh count of the generated mesh.</summary>
        public static int SubmeshCount
        {
            get { return LadderMesh.SubmeshCount; }
        }

        /// <summary>Current shape description for the mesh builder.</summary>
        public LadderShape Shape
        {
            get { return new LadderShape(Length, Above, WallRadius, Mount); }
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

            LadderMesh.Fill(mesh, Shape);
            if (meshRenderer != null)
            {
                meshRenderer.sharedMaterials = BuildMaterialSlots();
            }
        }

        private Material[] BuildMaterialSlots()
        {
            Material rail = RailMaterial;
            Material rung = RungMaterial != null ? RungMaterial : rail;
            Material bracket = BracketMaterial != null ? BracketMaterial : rail;
            Material bolt = BoltMaterial != null ? BoltMaterial : bracket;
            Material safety = SafetyMaterial != null ? SafetyMaterial : bracket;
            return new[] { rail, rung, bracket, bolt, safety };
        }
    }
}
