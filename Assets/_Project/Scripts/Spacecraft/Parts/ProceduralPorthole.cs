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
    ///  * снизу, со стороны кабины, — потолочный лайнер, стальной откос проёма и рёбра.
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
        [Tooltip("Выпуклый коллайдер для игрока (ходит по плите, упирается в неё изнутри).")]
        public bool BuildCollider = true;

        [Header("Материалы")]
        public Material PlateMaterial;
        [Tooltip("Лайнер потолка: тот же, что внутри кольца.")]
        public Material CeilingMaterial;
        [Tooltip("Сталь конусного обода, болтов и откоса проёма.")]
        public Material SteelMaterial;
        [Tooltip("Резиновая прокладка.")]
        public Material GasketMaterial;
        [Tooltip("Стекло (прозрачное).")]
        public Material GlassMaterial;
        [Tooltip("Армирующий каркас стекла.")]
        public Material ArmorMaterial;

        private Mesh mesh;
        private Mesh colliderMesh;
        private MeshFilter filter;
        private MeshRenderer meshRenderer;
        private MeshCollider meshCollider;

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

            if (meshCollider != null)
            {
                meshCollider.enabled = visible;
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
            DestroyMesh(colliderMesh);
            mesh = null;
            colliderMesh = null;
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
                mesh = new Mesh { name = "Porthole", hideFlags = HideFlags.DontSave };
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

        private void RefreshCollider()
        {
            if (!BuildCollider)
            {
                if (meshCollider != null)
                {
                    if (Application.isPlaying)
                    {
                        Destroy(meshCollider);
                    }
                    else
                    {
                        DestroyImmediate(meshCollider);
                    }

                    meshCollider = null;
                }

                return;
            }

            if (colliderMesh == null)
            {
                colliderMesh = new Mesh { name = "PortholeCollider", hideFlags = HideFlags.DontSave };
            }

            PortholeMesh.FillCollider(colliderMesh, Shape);

            if (meshCollider == null)
            {
                meshCollider = GetComponent<MeshCollider>();
                if (meshCollider == null)
                {
                    meshCollider = gameObject.AddComponent<MeshCollider>();
                }
            }

            // Выпуклый и перекукленный заново: порядок как у крышки (см. ProceduralHullCap.RefreshCollider) —
            // сначала обнуляем меш, потом включаем выпуклость, и только затем даём призму.
            meshCollider.sharedMesh = null;
            meshCollider.convex = true;
            meshCollider.sharedMesh = colliderMesh;
            meshCollider.enabled = !(Host != null && Host.JoinTop);
        }
    }
}
