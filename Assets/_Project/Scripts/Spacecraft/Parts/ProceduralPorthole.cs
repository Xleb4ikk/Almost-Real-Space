using System.Collections.Generic;
using Galilego.Core;
using UnityEngine;

namespace Galilego.Spacecraft
{
    /// <summary>
    /// Верхний иллюминатор M-11: плита-основание вместо крышки M-08 с круглым армированным
    /// стеклом по центру. Встаёт на верхний торец кольца корпуса; радиус плиты — радиус
    /// верха нижней детали, диаметр стекла игрок меняет, высота купола следует за ним.
    ///
    /// Устройство (геометрию строит <see cref="PortholeMesh"/>):
    ///  * плита: алюминиевая, с болтами по кругу кольца, прокладкой и поясками, как у M-08;
    ///  * вся площадь верха — наклонный конусный стальной обод на болтах (склон от края
    ///    плиты к кромке стекла, как у наконечника ракеты с окном в вершине), плоской
    ///    полки вокруг окна нет;
    ///  * в проёме — умеренно выпуклое стекло (стрела = 0,4 радиуса стекла);
    ///  * поверх стекла — редкое армирование: ступица, несколько меридианов, 1–3 кольца;
    ///  * снизу, со стороны кабины, — не плоский потолок, а наклонная внутренняя стенка-
    ///    воронка от юбки у кольца к кромке стекла (у стекла — стальной откос, ниже —
    ///    лайнер в цвет кабинета кольца); полость конуса открыта.
    ///
    /// Если задан <see cref="Host"/>, компонент сам подбирает размер плиты, положение и
    /// материалы по кольцу (как <see cref="ProceduralHullCap"/>). Каталожная деталь Host не
    /// имеет: размеры ей выставляет каталог. Ось — локальный Y, низ детали в начале координат.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class ProceduralPorthole : MonoBehaviour
    {
        public const int SubmeshCount = PortholeMesh.SubmeshCount;

        [Header("Размер (при заданном Host плита берётся у кольца)")]
        [Min(0.20f)] public float Radius = 1.5f;
        [Min(0f)] public float Overhang = 0.008f;
        [Min(0.05f)] public float BoreRadius = 1.372f;
        [Range(24, 256)] public int Segments = 120;
        [Range(0, 64)] public int BoltCount = 32;
        [Min(0.05f)] public float TextureMetersPerTile = 0.5f;

        [Header("Стекло")]
        [Tooltip("Радиус светового проёма, м. 0 — по умолчанию (чуть больше половины радиуса кольца). "
            + "Зажимается в допустимый для кольца диапазон.")]
        [Min(0f)] public float GlassRadius = 0f;
        [Tooltip("Угол наклона стального конуса вокруг окна к плите, градусы: 10…60, по умолчанию 30.")]
        [Range(PortholeMesh.BezelMinDegrees, PortholeMesh.BezelMaxDegrees)]
        public float BezelDegrees = PortholeMesh.BezelDefaultDegrees;

        [Header("Автоподбор")]
        [Tooltip("Кольцо, которое закрывает иллюминатор. Задано — плита, положение и материалы берутся у него.")]
        public ProceduralHullRing Host;

        [Tooltip("Следить за кольцом и перестраиваться, когда оно изменилось.")]
        public bool FollowHost = true;

        [Header("Физика")]
        [Tooltip("Коллайдеры для игрока: набор выпуклых тел (кольцо с воронкой, купол, ступица).")]
        public bool BuildCollider = true;

        [Header("Материалы")]
        public Material PlateMaterial;
        [Tooltip("Лайнер внутренней воронки: тот же, что внутри кольца.")]
        public Material CeilingMaterial;
        [Tooltip("Сталь конусного обода, болтов и стального откоса у стекла.")]
        public Material SteelMaterial;
        [Tooltip("Резиновая прокладка.")]
        public Material GasketMaterial;
        [Tooltip("Стекло (прозрачное).")]
        public Material GlassMaterial;
        [Tooltip("Армирующий каркас стекла.")]
        public Material ArmorMaterial;

        private Mesh mesh;
        private MeshFilter filter;
        private MeshRenderer meshRenderer;

        // Коллайдер игрока — набор выпуклых тел на дочернем объекте (полость купола
        // нельзя описать одним выпуклым мешем). Меши и компоненты переиспользуются.
        private GameObject collisionRoot;
        private readonly List<Mesh> colliderMeshes = new List<Mesh>();
        private readonly List<MeshCollider> meshColliders = new List<MeshCollider>();
        private bool colliderValid;
        private PortholeShape builtColliderShape;

        // Что кольцо показывало при последней подгонке.
        private float seenRadius;
        private float seenOverhang;
        private float seenBore;
        private float seenHeight;
        private int seenSegments;
        private int seenBolts;
        private bool seenCovered;
        private Material seenHull;
        private Material seenLiner;
        private Material seenSteel;
        private Material seenGasket;
        private bool fitted;

        /// <summary>Описание иллюминатора для генератора меша.</summary>
        public PortholeShape Shape
        {
            get
            {
                return new PortholeShape
                {
                    Radius = Radius,
                    Overhang = Overhang,
                    BoreRadius = BoreRadius,
                    GlassRadius = GlassRadius,
                    BezelDegrees = BezelDegrees,
                    Segments = Segments,
                    BoltCount = BoltCount,
                    MetersPerTile = TextureMetersPerTile,
                };
            }
        }

        /// <summary>Размеры, выведенные из радиуса кольца и стекла.</summary>
        public PortholeDims Dims
        {
            get { return PortholeMesh.Measure(Shape); }
        }

        /// <summary>Радиус стекла после зажима в допустимый диапазон, м.</summary>
        public float EffectiveGlassRadius
        {
            get { return Dims.Glass; }
        }

        /// <summary>Полная высота детали над торцом кольца, м. Следует за диаметром стекла.</summary>
        public float Height
        {
            get { return Dims.Height; }
        }

        /// <summary>Оценка массы, кг.</summary>
        public double MassKg
        {
            get { return PortholeMesh.EstimateMassKg(Shape); }
        }

        // ─── Автоподбор ──────────────────────────────────────────────────────

        /// <summary>
        /// Подогнать плиту, положение и материалы под кольцо-хозяина.
        /// Возвращает true, если что-то изменилось и меш надо перестроить.
        /// </summary>
        public bool FitToHost()
        {
            if (Host == null)
            {
                return false;
            }

            Radius = Host.Radius;
            Overhang = Host.FlangeOverhang;
            BoreRadius = Host.InnerRadius;
            Segments = Host.Segments;
            BoltCount = Host.BoltCount;
            TextureMetersPerTile = Host.TextureMetersPerTile;

            Material hull = Host.HullMaterial;
            Material liner = Host.LinerMaterial != null ? Host.LinerMaterial : hull;
            Material steel = Host.FrameMaterial != null ? Host.FrameMaterial
                : (Host.SteelMaterial != null ? Host.SteelMaterial : hull);
            Material gasket = Host.GasketMaterial != null ? Host.GasketMaterial
                : (Host.RecessMaterial != null ? Host.RecessMaterial : steel);
            PlateMaterial = hull;
            CeilingMaterial = liner;
            SteelMaterial = steel;
            GasketMaterial = gasket;
            if (GlassMaterial == null)
            {
                GlassMaterial = Host.GlassMaterial;
            }

            transform.localPosition = new Vector3(0f, Host.Height, 0f);
            transform.localRotation = Quaternion.identity;

            bool changed = !fitted
                || !Mathf.Approximately(seenRadius, Radius)
                || !Mathf.Approximately(seenOverhang, Overhang)
                || !Mathf.Approximately(seenBore, BoreRadius)
                || !Mathf.Approximately(seenHeight, Host.Height)
                || seenSegments != Segments
                || seenBolts != BoltCount
                || seenHull != hull
                || seenLiner != liner
                || seenSteel != steel
                || seenGasket != gasket;

            bool covered = Host.JoinTop;
            if (covered != seenCovered || !fitted)
            {
                SetVisible(!covered);
            }

            seenRadius = Radius;
            seenOverhang = Overhang;
            seenBore = BoreRadius;
            seenHeight = Host.Height;
            seenSegments = Segments;
            seenBolts = BoltCount;
            seenCovered = covered;
            seenHull = hull;
            seenLiner = liner;
            seenSteel = steel;
            seenGasket = gasket;
            fitted = true;
            return changed;
        }

        private void SetVisible(bool visible)
        {
            Ensure();
            if (meshRenderer != null)
            {
                meshRenderer.enabled = visible;
            }

            for (int i = 0; i < meshColliders.Count; i++)
            {
                if (meshColliders[i] != null)
                {
                    meshColliders[i].enabled = visible;
                }
            }
        }

        // ─── Жизненный цикл ──────────────────────────────────────────────────

        private void OnEnable()
        {
            Ensure();
            if (Host != null)
            {
                FitToHost();
            }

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
                Ensure();
                if (Host != null)
                {
                    FitToHost();
                }

                Rebuild();
            }
        }
#endif

        private void Update()
        {
            if (!FollowHost || Host == null)
            {
                return;
            }

            if (FitToHost())
            {
                Rebuild();
            }
        }

        private void OnDestroy()
        {
            DestroyMesh(mesh);
            for (int i = 0; i < colliderMeshes.Count; i++)
            {
                DestroyMesh(colliderMeshes[i]);
            }

            colliderMeshes.Clear();
            meshColliders.Clear();
            mesh = null;
            collisionRoot = null;
        }

        private static void DestroyMesh(Mesh m)
        {
            if (m == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(m);
            }
            else
            {
                DestroyImmediate(m);
            }
        }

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

            if (mesh == null)
            {
                mesh = new Mesh { name = "Porthole", hideFlags = RuntimeAssetFlags.Generated };
                if (filter != null)
                {
                    filter.sharedMesh = mesh;
                }
            }
        }

        /// <summary>Перестроить меш и коллайдер по текущим размерам. Меш переиспользуется.</summary>
        public void Rebuild()
        {
            Ensure();
            if (mesh == null)
            {
                return;
            }

            PortholeMesh.Fill(mesh, Shape);
            if (meshRenderer != null)
            {
                meshRenderer.sharedMaterials = BuildMaterialSlots();
            }

            RefreshCollider();
        }

        /// <summary>Порядок слотов совпадает с подмешами PortholeMesh.Sub*.</summary>
        private Material[] BuildMaterialSlots()
        {
            Material plate = PlateMaterial;
            Material steel = SteelMaterial != null ? SteelMaterial : plate;
            Material ceiling = CeilingMaterial != null ? CeilingMaterial : plate;
            Material gasket = GasketMaterial != null ? GasketMaterial : steel;
            Material glass = GlassMaterial != null ? GlassMaterial : steel;
            Material armor = ArmorMaterial != null ? ArmorMaterial : steel;
            return new[] { plate, ceiling, steel, gasket, glass, armor };
        }

        /// <summary>
        /// Коллайдер игрока: набор выпуклых тел по реальной форме детали (кольцо с
        /// конусом, оболочка купола, ступица) на дочернем объекте. Проём и полость
        /// купола открыты из кабины: игрок входит в откос и упирается в стекло изнутри,
        /// а снаружи оболочка замкнута. Параметры следуют за настройками (радиус стекла,
        /// угол конуса, высота). Меши и компоненты переиспользуются; повторный вызов с
        /// теми же размерами ничего не перепекает.
        /// </summary>
        private void RefreshCollider()
        {
            if (!BuildCollider)
            {
                ClearCollider();
                return;
            }

            PortholeShape shape = Shape;
            bool same = colliderValid
                && Mathf.Approximately(builtColliderShape.Radius, shape.Radius)
                && Mathf.Approximately(builtColliderShape.Overhang, shape.Overhang)
                && Mathf.Approximately(builtColliderShape.BoreRadius, shape.BoreRadius)
                && Mathf.Approximately(builtColliderShape.GlassRadius, shape.GlassRadius)
                && Mathf.Approximately(builtColliderShape.BezelDegrees, shape.BezelDegrees);
            if (!same)
            {
                BuildColliderSet(shape);
                builtColliderShape = shape;
                colliderValid = true;
            }

            bool visible = !(Host != null && Host.JoinTop);
            for (int i = 0; i < meshColliders.Count; i++)
            {
                MeshCollider collider = meshColliders[i];
                if (collider != null)
                {
                    collider.enabled = visible;
                }
            }
        }

        private void BuildColliderSet(PortholeShape shape)
        {
            if (collisionRoot == null)
            {
                collisionRoot = new GameObject("PortholeCollision");
                collisionRoot.transform.SetParent(transform, false);
                collisionRoot.transform.localPosition = Vector3.zero;
                collisionRoot.transform.localRotation = Quaternion.identity;
                collisionRoot.transform.localScale = Vector3.one;
            }

            int count = PortholeMesh.FillColliders(shape, colliderMeshes);
            for (int i = colliderMeshes.Count - 1; i >= count; i--)
            {
                DestroyMesh(colliderMeshes[i]);
                colliderMeshes.RemoveAt(i);
            }

            while (meshColliders.Count < count)
            {
                MeshCollider added = collisionRoot.AddComponent<MeshCollider>();
                added.convex = true;
                meshColliders.Add(added);
            }

            for (int i = meshColliders.Count - 1; i >= count; i--)
            {
                DestroyCollider(meshColliders[i]);
                meshColliders.RemoveAt(i);
            }

            for (int i = 0; i < count; i++)
            {
                MeshCollider collider = meshColliders[i];
                // Порядок как у крышки (см. ProceduralHullCap.RefreshCollider): сначала
                // обнуляем меш, потом включаем выпуклость, и только затем даём
                // пересобранную оболочку — иначе PhysX оставит старую запечённую.
                collider.sharedMesh = null;
                collider.convex = true;
                collider.sharedMesh = colliderMeshes[i];
            }
        }

        private void ClearCollider()
        {
            colliderValid = false;
            for (int i = 0; i < meshColliders.Count; i++)
            {
                DestroyCollider(meshColliders[i]);
            }

            meshColliders.Clear();
            for (int i = 0; i < colliderMeshes.Count; i++)
            {
                DestroyMesh(colliderMeshes[i]);
            }

            colliderMeshes.Clear();
            if (collisionRoot != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(collisionRoot);
                }
                else
                {
                    DestroyImmediate(collisionRoot);
                }

                collisionRoot = null;
            }
        }

        private static void DestroyCollider(MeshCollider collider)
        {
            if (collider == null)
            {
                return;
            }

            collider.enabled = false;
            if (Application.isPlaying)
            {
                Destroy(collider);
            }
            else
            {
                DestroyImmediate(collider);
            }
        }
    }
}
