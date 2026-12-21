using Galilego.Core;
using UnityEngine;

namespace Galilego.Spacecraft
{
    /// <summary>
    /// Плоская крышка-заглушка верхнего торца кольца корпуса (M-05 / M-05W).
    ///
    /// Крышка САМА подбирает размер: пока задан <see cref="Host"/>, она берёт у кольца
    /// радиус, выступ фланца, радиус канала, число болтов, сегментацию и материалы,
    /// встаёт на его верхний торец и следит за ним (если кольцо изменилось — перестраивается;
    /// если сверху встало другое кольцо того же радиуса — прячется). Руками ничего
    /// настраивать не нужно: <c>ProceduralHullCap.Mount(ring)</c> — и готово.
    ///
    /// Устройство (геометрию строит <see cref="HullCapMesh"/>):
    ///  * сверху — алюминиевая плита с фаской, поясок под болты, утопленное поле,
    ///    круглый стальной люк с ручкой; болты стоят на том же круге, что и болты кольца;
    ///  * под плитой — чёрная резиновая прокладка (даёт тёмную полоску шва) и поясок,
    ///    входящий в канал кольца;
    ///  * снизу, со стороны кабины, — лайнер потолка со ступицей, кольцевой балкой и рёбрами.
    ///
    /// Выпуклый MeshCollider (по желанию) даёт игроку и пол сверху, и потолок изнутри.
    /// Ось — локальный Y, низ крышки в начале координат.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class ProceduralHullCap : MonoBehaviour
    {
        /// <summary>Имя дочернего объекта крышки под кольцом.</summary>
        public const string ChildName = "HullCap";

        public const int SubmeshCount = HullCapMesh.SubmeshCount;

        [Header("Размер (при заданном Host берётся у кольца)")]
        [Min(0.20f)] public float Radius = 1.5f;
        [Min(0f)] public float Overhang = 0.008f;
        [Min(0.05f)] public float BoreRadius = 1.372f;
        [Range(24, 256)] public int Segments = 120;
        [Range(0, 64)] public int BoltCount = 32;
        [Min(0.05f)] public float TextureMetersPerTile = 0.5f;

        [Header("Автоподбор")]
        [Tooltip("Кольцо, которое закрывает крышка. Задано — размер, положение и материалы берутся у него.")]
        public ProceduralHullRing Host;

        [Tooltip("Следить за кольцом и перестраиваться, когда оно изменилось.")]
        public bool FollowHost = true;

        [Header("Физика")]
        [Tooltip("Выпуклый коллайдер для игрока (ходит по крышке, упирается в неё изнутри).")]
        public bool BuildCollider = true;

        [Header("Материалы (при заданном Host берутся у кольца)")]
        public Material PlateMaterial;
        [Tooltip("Лайнер потолка: тот же, что внутри кольца.")]
        public Material CeilingMaterial;
        public Material SteelMaterial;
        [Tooltip("Резиновая прокладка.")]
        public Material GasketMaterial;

        private Mesh mesh;
        private Mesh colliderMesh;
        private MeshFilter filter;
        private MeshRenderer meshRenderer;
        private MeshCollider meshCollider;

        // Что кольцо показывало при последней подгонке: сравниваем, а не пересчитываем каждый кадр.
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

        /// <summary>Описание крышки для генератора меша.</summary>
        public HullCapShape Shape
        {
            get
            {
                return new HullCapShape
                {
                    Radius = Radius,
                    Overhang = Overhang,
                    BoreRadius = BoreRadius,
                    Segments = Segments,
                    BoltCount = BoltCount,
                    MetersPerTile = TextureMetersPerTile,
                };
            }
        }

        /// <summary>Размеры, выведенные из радиуса.</summary>
        public HullCapDims Dims
        {
            get { return HullCapMesh.Measure(Shape); }
        }

        /// <summary>Полная высота крышки над торцом кольца, м.</summary>
        public float Thickness
        {
            get { return Dims.Thickness; }
        }

        /// <summary>Оценка массы, кг. Билдер её в массу кольца не складывает.</summary>
        public double MassKg
        {
            get { return HullCapMesh.EstimateMassKg(Shape); }
        }

        // ─── Монтаж ──────────────────────────────────────────────────────────

        /// <summary>Крышка кольца или null.</summary>
        public static ProceduralHullCap Find(ProceduralHullRing ring)
        {
            if (ring == null)
            {
                return null;
            }

            Transform child = ring.transform.Find(ChildName);
            return child != null ? child.GetComponent<ProceduralHullCap>() : null;
        }

        /// <summary>
        /// Поставить крышку на верхний торец кольца: размер, положение и материалы
        /// подбираются у кольца. Повторный вызов не дублирует крышку, а подгоняет
        /// существующую.
        /// </summary>
        public static ProceduralHullCap Mount(ProceduralHullRing ring, bool withCollider = true)
        {
            if (ring == null)
            {
                return null;
            }

            ProceduralHullCap cap = Find(ring);
            if (cap != null)
            {
                cap.BuildCollider = withCollider;
                cap.FitToHost();
                cap.Rebuild();
                return cap;
            }

            // Объект собирается выключенным: OnEnable построит меш один раз,
            // когда хозяин и коллайдер уже заданы.
            var go = new GameObject(ChildName) { hideFlags = RuntimeAssetFlags.GeneratedHidden };
            go.SetActive(false);
            go.transform.SetParent(ring.transform, false);
            go.layer = ring.gameObject.layer;

            cap = go.AddComponent<ProceduralHullCap>();
            cap.Host = ring;
            cap.BuildCollider = withCollider;
            go.SetActive(true);
            return cap;
        }

        /// <summary>Снять крышку с кольца. true — крышка была.</summary>
        public static bool Unmount(ProceduralHullRing ring)
        {
            ProceduralHullCap cap = Find(ring);
            if (cap == null)
            {
                return false;
            }

            // Destroy срабатывает в конце кадра. Сразу прячем и отцепляем крышку, чтобы
            // повторный Find / GetComponentsInChildren в этом же кадре её уже не видели.
            GameObject go = cap.gameObject;
            go.SetActive(false);
            go.transform.SetParent(null, false);
            if (Application.isPlaying)
            {
                Destroy(go);
            }
            else
            {
                DestroyImmediate(go);
            }

            return true;
        }

        // ─── Автоподбор ──────────────────────────────────────────────────────

        /// <summary>
        /// Подогнать размеры, положение и материалы под кольцо-хозяина.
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

            // Крышка красится в краску кольца: на стыке нет ни одного чужого оттенка.
            Material hull = Host.HullMaterial;
            Material liner = Host.LinerMaterial != null ? Host.LinerMaterial : hull;
            Material steel = Host.SteelMaterial != null ? Host.SteelMaterial : hull;
            Material gasket = Host.GasketMaterial != null ? Host.GasketMaterial
                : (Host.RecessMaterial != null ? Host.RecessMaterial : steel);
            PlateMaterial = hull;
            CeilingMaterial = liner;
            SteelMaterial = steel;
            GasketMaterial = gasket;

            // Верхний торец кольца — это его высота в системе кольца.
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

            // Дёшево: несколько сравнений. Перестройка — только если кольцо изменилось.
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
                mesh = new Mesh { name = "HullCap", hideFlags = RuntimeAssetFlags.Generated };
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

            HullCapMesh.Fill(mesh, Shape);
            if (meshRenderer != null)
            {
                meshRenderer.sharedMaterials = BuildMaterialSlots();
            }

            RefreshCollider();
        }

        private Material[] BuildMaterialSlots()
        {
            Material plate = PlateMaterial;
            Material steel = SteelMaterial != null ? SteelMaterial : plate;
            Material ceiling = CeilingMaterial != null ? CeilingMaterial : plate;
            Material gasket = GasketMaterial != null ? GasketMaterial : steel;
            return new[] { plate, ceiling, steel, gasket };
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
                colliderMesh = new Mesh { name = "HullCapCollider", hideFlags = RuntimeAssetFlags.Generated };
            }

            HullCapMesh.FillCollider(colliderMesh, Shape);

            if (meshCollider == null)
            {
                meshCollider = GetComponent<MeshCollider>();
                if (meshCollider == null)
                {
                    meshCollider = gameObject.AddComponent<MeshCollider>();
                }
            }

            // Выпуклый и перекукленный заново: сброс sharedMesh заставляет PhysX пересчитать оболочку.
            // Порядок важен: новый MeshCollider наследует меш от MeshFilter (11k вершин плиты),
            // и включение convex на нём сыплет в консоль «maximum polygons limit» — сначала
            // обнуляем меш, потом включаем выпуклость, и только затем даём призму.
            meshCollider.sharedMesh = null;
            meshCollider.convex = true;
            meshCollider.sharedMesh = colliderMesh;
            meshCollider.enabled = !(Host != null && Host.JoinTop);
        }
    }
}
