using UnityEngine;

namespace Galilego.Spacecraft
{
    /// <summary>
    /// Кольцо корпуса: M-05 (Windows = 0) и остеклённое M-05W (Windows = 2).
    /// Ось — локальный Y, низ кольца в начале координат. Геометрию строит
    /// <see cref="HullRingMesh"/>; компонент хранит параметры, материалы и
    /// вспышку сварного шва после запайки.
    ///
    /// Состояния:
    ///  * Sealed = false — полость открыта (под провода и трубы);
    ///  * Sealed = true  — вварен сплошной внутренний лайнер вровень с губами
    ///    фланцев: без панелей, рамок и видимых швов. Окна остаются окнами.
    ///
    /// Стык: JoinBottom / JoinTop — вплотную стоит другое кольцо того же радиуса.
    /// У такого торца нет фланца, обшивка, полость и лайнер идут насквозь,
    /// и два кольца выглядят одной монолитной трубой.
    ///
    /// 9 подмешей (см. HullRingMesh.Sub*): 0 корпус, 1 грунт полости, 2 лайнер,
    /// 3 шов, 4 сталь болтов, 5 рама окна, 6 стекло, 7 уплотнитель, 8 откос окна.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class ProceduralHullRing : MonoBehaviour
    {
        /// <summary>Сколько подмешей и слотов материалов у кольца.</summary>
        public const int SubmeshCount = HullRingMesh.SubmeshCount;

        [Header("Кольцо")]
        [Min(0.20f)] public float Radius = 2.5f;
        [Min(0.10f)] public float Height = 1f;
        [Range(24, 256)] public int Segments = 120;

        [Tooltip("0 — M-05, 2 — M-05W (два окна).")]
        [Range(0, 6)] public int Windows;

        [Tooltip("Доля окружности под окна: 0.1–0.9 (2 × 54° = 0.30).")]
        [Range(0.1f, 0.9f)] public float WindowShare = HullRingMesh.DefaultWindowsShare;

        [Header("Двойная стенка")]
        [Min(0.002f)] public float OuterSkin = 0.016f;
        [Min(0.005f)] public float Cavity = HullRingMesh.StandardCavity;
        [Min(0.002f)] public float InnerLiner = 0.016f;

        [Header("Состояние")]
        [Tooltip("Вварить внутренний лайнер: полость закрыта, стена гладкая.")]
        public bool Sealed = true;

        [Tooltip("Снизу вплотную стоит кольцо того же радиуса: фланца нет, шва нет.")]
        public bool JoinBottom;

        [Tooltip("Сверху вплотную стоит кольцо того же радиуса: фланца нет, шва нет.")]
        public bool JoinTop;

        [Header("Фланцы свободных торцов")]
        [Min(0.005f)] public float FlangeHeight = 0.075f;
        [Min(0f)] public float FlangeOverhang = 0.008f;
        [Range(0, 64)] public int BoltCount = 32;

        [Header("Материалы")]
        public Material HullMaterial;
        public Material PrimerMaterial;
        public Material LinerMaterial;
        [Tooltip("Шов лайнера: цвет лайнера, светится только после запайки.")]
        public Material SolderMaterial;
        public Material SteelMaterial;
        [Tooltip("Рама окна (сатинированная сталь).")]
        public Material FrameMaterial;
        public Material GlassMaterial;
        [Tooltip("Зелёная обводка остекления под прицелом (LineRenderer).")]
        public Material GlassOutlineMaterial;
        public Material GasketMaterial;
        [Tooltip("Откос окна (тёмный).")]
        public Material RecessMaterial;
        [Tooltip("Не используется: индикаторной полосы больше нет. Поле оставлено для совместимости.")]
        public Material IndicatorMaterial;

        [Header("УФ")]
        [Min(0.05f)] public float TextureMetersPerTile = 0.5f;

        // Вспышка шва после запайки.
        private const float WeldGlowSeconds = 1.8f;
        private static readonly Color WeldHot = new Color(1.00f, 0.42f, 0.08f, 1f);
        private float weldGlow;
        private MaterialPropertyBlock weldBlock;

        private Mesh mesh;
        private MeshFilter filter;
        private MeshRenderer meshRenderer;
        private bool glassHighlight;
        private GameObject glassOutlineRoot;
        private LineRenderer[] glassOutlineLines;

        /// <summary>Радиус внутренней поверхности лайнера, м.</summary>
        public float InnerRadius
        {
            get { return Mathf.Max(0.05f, Radius - OuterSkin - Cavity - InnerLiner); }
        }

        /// <summary>Наружный радиус полости (внутренняя поверхность наружной обшивки), м.</summary>
        public float CavityOuterRadius
        {
            get { return Radius - OuterSkin; }
        }

        /// <summary>Внутренний радиус полости (под лайнером), м.</summary>
        public float CavityInnerRadius
        {
            get { return InnerRadius + InnerLiner; }
        }

        /// <summary>Полная толщина стены, м.</summary>
        public float WallThickness
        {
            get { return OuterSkin + Cavity + InnerLiner; }
        }

        /// <summary>Окна реально построены (кольцо достаточно высокое).</summary>
        public bool HasWindows
        {
            get { return Windows > 0 && HullRingMesh.WindowsFit(Radius, Height, WindowShare); }
        }

        private void OnEnable()
        {
            Ensure();
            Rebuild();
        }

        private void OnValidate()
        {
            Ensure();
            Rebuild();
        }

        private void OnDisable()
        {
            weldGlow = 0f;
            if (glassOutlineRoot != null)
            {
                glassOutlineRoot.SetActive(false);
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

            if (filter != null && filter.sharedMesh != null)
            {
                mesh = filter.sharedMesh;
            }

            if (mesh == null)
            {
                mesh = new Mesh { name = "HullRing" };
                if (filter != null)
                {
                    filter.sharedMesh = mesh;
                }
            }
        }

        /// <summary>Описание кольца для генератора меша.</summary>
        public HullRingShape Shape
        {
            get
            {
                return new HullRingShape
                {
                    Radius = Radius,
                    Height = Height,
                    OuterSkin = OuterSkin,
                    Cavity = Cavity,
                    InnerLiner = InnerLiner,
                    FlangeHeight = FlangeHeight,
                    FlangeOverhang = FlangeOverhang,
                    Segments = Segments,
                    BoltCount = BoltCount,
                    Windows = Windows,
                    WindowsShare = WindowShare,
                    Sealed = Sealed,
                    JoinBottom = JoinBottom,
                    JoinTop = JoinTop,
                    MetersPerTile = TextureMetersPerTile,
                };
            }
        }

        /// <summary>Перестроить меш по текущим размерам и состоянию.</summary>
        public void Rebuild()
        {
            Ensure();
            if (mesh == null)
            {
                return;
            }

            HullRingMesh.Fill(mesh, Shape);

            if (meshRenderer != null)
            {
                meshRenderer.sharedMaterials = BuildMaterialSlots();
            }

            RefreshGlassOutline();
        }

        private Material[] BuildMaterialSlots()
        {
            Material hull = HullMaterial;
            Material steel = SteelMaterial != null ? SteelMaterial : hull;
            Material liner = LinerMaterial != null ? LinerMaterial : hull;
            return new[]
            {
                hull,
                PrimerMaterial != null ? PrimerMaterial : hull,
                liner,
                SolderMaterial != null ? SolderMaterial : liner,
                steel,
                FrameMaterial != null ? FrameMaterial : steel,
                GlassMaterial != null ? GlassMaterial : liner,
                GasketMaterial != null ? GasketMaterial : steel,
                RecessMaterial != null ? RecessMaterial : (PrimerMaterial != null ? PrimerMaterial : hull),
            };
        }

        /// <summary>Стекло сейчас в прицеле (обводка показана).</summary>
        public bool GlassHighlightActive { get { return glassHighlight; } }

        /// <summary>
        /// Показать/убрать зелёную обводку остекления. Само стекло не трогается:
        /// материал панели не подменяется, поэтому при наведении оно не «пропадает».
        /// </summary>
        public void SetGlassHighlight(bool on)
        {
            if (glassHighlight == on)
            {
                return;
            }

            glassHighlight = on;
            RefreshGlassOutline();
        }

        /// <summary>
        /// Build the pane outline: one closed LineRenderer per window, following the
        /// same rounded-rect loop the mesh cut (a few mm proud of the bezel). Cheap
        /// and rebuilt only on a highlight change or a window-share change.
        /// </summary>
        private void RefreshGlassOutline()
        {
            HullRingMesh.WindowOutlines(Radius, Height, Windows, WindowShare, out Vector3[][] outlines);
            if (!glassHighlight || outlines == null || outlines.Length == 0 || !isActiveAndEnabled)
            {
                if (glassOutlineRoot != null)
                {
                    glassOutlineRoot.SetActive(false);
                }

                return;
            }

            if (glassOutlineRoot == null)
            {
                glassOutlineRoot = new GameObject("GlassOutline");
                glassOutlineRoot.transform.SetParent(transform, false);
            }

            glassOutlineRoot.SetActive(true);
            if (glassOutlineLines == null || glassOutlineLines.Length != outlines.Length)
            {
                glassOutlineLines = new LineRenderer[outlines.Length];
            }

            for (int w = 0; w < outlines.Length; w++)
            {
                LineRenderer line = glassOutlineLines[w];
                if (line == null)
                {
                    var go = new GameObject("Pane " + w);
                    go.transform.SetParent(glassOutlineRoot.transform, false);
                    line = go.AddComponent<LineRenderer>();
                    line.useWorldSpace = false;
                    line.loop = true;
                    line.widthMultiplier = 0.022f;
                    line.numCapVertices = 0;
                    line.numCornerVertices = 2;
                    line.alignment = LineAlignment.View;
                    line.textureMode = LineTextureMode.Stretch;
                    line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    line.receiveShadows = false;
                    line.sharedMaterial = GlassOutlineMaterial;
                    glassOutlineLines[w] = line;
                }

                Vector3[] points = outlines[w];
                line.positionCount = points.Length;
                for (int i = 0; i < points.Length; i++)
                {
                    line.SetPosition(i, points[i]);
                }
            }
        }

        /// <summary>Задать долю окружности под окна и перестроить, если она изменилась.</summary>
        public bool SetWindowShare(float share)
        {
            share = Mathf.Clamp(share, 0.1f, 0.9f);
            if (Mathf.Abs(WindowShare - share) < 1e-4f)
            {
                return false;
            }

            WindowShare = share;
            Rebuild();
            return true;
        }

        /// <summary>
        /// Запаять / распаять. animate = true — шов на секунду вспыхивает раскалённым
        /// и остывает (только у игрока, не в превью и не при отмене действия).
        /// </summary>
        public void SetSealed(bool value, bool animate)
        {
            bool changed = Sealed != value;
            Sealed = value;
            Rebuild();
            if (animate && changed && value && Application.isPlaying)
            {
                weldGlow = 1f;
                ApplyWeldGlow();
            }
            else
            {
                weldGlow = 0f;
                ClearWeldGlow();
            }
        }

        /// <summary>Задать стык и перестроить, только если он изменился.</summary>
        public bool SetJoins(bool bottom, bool top)
        {
            if (JoinBottom == bottom && JoinTop == top)
            {
                return false;
            }

            JoinBottom = bottom;
            JoinTop = top;
            Rebuild();
            return true;
        }

        private void Update()
        {
            if (weldGlow <= 0f)
            {
                return;
            }

            weldGlow = Mathf.Max(0f, weldGlow - (Time.deltaTime / WeldGlowSeconds));
            if (weldGlow <= 0f)
            {
                ClearWeldGlow();
            }
            else
            {
                ApplyWeldGlow();
            }
        }

        private void ApplyWeldGlow()
        {
            if (meshRenderer == null)
            {
                return;
            }

            if (weldBlock == null)
            {
                weldBlock = new MaterialPropertyBlock();
            }

            // Cubic fall-off: a white-hot flash that cools quickly, then a long warm tail.
            float k = weldGlow * weldGlow * weldGlow;
            Color emissive = WeldHot * (k * 6f);
            meshRenderer.GetPropertyBlock(weldBlock, HullRingMesh.SubWeld);
            weldBlock.SetColor("_EmissiveColor", emissive);
            weldBlock.SetColor("_EmissiveColorLDR", WeldHot * k);
            meshRenderer.SetPropertyBlock(weldBlock, HullRingMesh.SubWeld);
        }

        private void ClearWeldGlow()
        {
            if (meshRenderer != null)
            {
                meshRenderer.SetPropertyBlock(null, HullRingMesh.SubWeld);
            }
        }

        /// <summary>
        /// Оценка массы кольца, кг: обшивка + (если запаяно) лайнер + фланцы,
        /// которые считаются не сплошным бруском, а наборным каркасом (18 % объёма).
        /// Болты — сталь. Нужна билдеру для метрик массы и прочности стыка.
        /// </summary>
        public static double EstimateMassKg(float radius, float height, bool sealedRing)
        {
            const double AluminumDensity = 2700d;
            const double SteelDensity = 7850d;
            const float Outer = 0.016f;
            const float Cavity = 0.096f;
            const float Liner = 0.016f;
            const float Flange = 0.075f;
            const float Overhang = 0.008f;
            const int Bolts = 32;

            radius = Mathf.Max(0.20f, radius);
            height = Mathf.Max(0.10f, height);
            float innerRadius = Mathf.Max(0.05f, radius - Outer - Cavity - Liner);

            double outerArea = 2d * Mathf.PI * radius * height;
            double linerArea = 2d * Mathf.PI * innerRadius * height;
            double skinVolume = (outerArea * Outer) + (sealedRing ? linerArea * Liner : 0d);

            // Two bolted flanges: an annular disc of the full wall width. Real
            // frames are formed sheet with lightening holes, not a solid billet.
            double flangeArea = Mathf.PI * (((radius + Overhang) * (radius + Overhang))
                - (innerRadius * innerRadius));
            double flangeVolume = 2d * flangeArea * Flange * 0.18d;

            float boltRadius = Mathf.Clamp(radius * 0.0033f, 0.003f, 0.02f);
            double boltArea = 2.5980762d * boltRadius * boltRadius;      // regular hexagon
            double boltVolume = Bolts * boltArea * boltRadius * 0.95d;

            return (skinVolume + flangeVolume) * AluminumDensity + (boltVolume * SteelDensity);
        }

        /// <summary>
        /// Оценка массы остеклённого кольца M-05W, кг. Тот же корпус, фланцы и
        /// болты, что у M-05, но в проёмах окон (share окружности, по умолчанию
        /// 2 × 54°) обшивка вырезана и вставлено 10-мм стекло. Запайка
        /// (sealedRing) ставит панели лайнера только на металлические секторы —
        /// как у M-05; стекло остаётся стеклом. Плюс резиновый уплотнитель по
        /// периметру окон.
        /// </summary>
        public static double EstimateWindowMassKg(
            float radius, float height, bool sealedRing, float share)
        {
            const double AluminumDensity = 2700d;
            const double GlassDensity = 2500d;
            const double RubberDensity = 1100d;
            const float Outer = 0.016f;
            const float Liner = 0.016f;
            const float GlassThickness = 0.010f;
            float WindowArc = Mathf.Clamp(share, 0.05f, 0.95f);   // доля окружности под окна
            const float Flange = 0.075f;
            const float GasketSection = 0.020f;

            radius = Mathf.Max(0.20f, radius);
            height = Mathf.Max(0.10f, height);
            float innerRadius = Mathf.Max(0.05f, radius - 0.128f);
            float panelHeight = Mathf.Max(0.02f, height - (2f * Flange));

            double sealedMass = EstimateMassKg(radius, height, true);
            double arc = 2d * Mathf.PI * WindowArc;

            // Обшивка и лайнер вырезаны в проёмах окон.
            double removedSkin = arc * radius * panelHeight * Outer * AluminumDensity;
            double removedLiner = arc * innerRadius * panelHeight * Liner * AluminumDensity;

            // Стекло в проёмах — постоянное.
            double glass = arc * (radius - Outer) * panelHeight * GlassThickness * GlassDensity;

            // Уплотнитель по периметру двух стёкол.
            double gasket = 2d * ((arc * (radius - Outer)) + panelHeight)
                * GasketSection * GasketSection * RubberDensity;

            // Запайка: лайнер на металлических секторах (252°); распаяно — полость открыта.
            double metalLiner = sealedRing
                ? (1d - WindowArc) * 2d * Mathf.PI * innerRadius * panelHeight * Liner * AluminumDensity
                : 0d;

            return System.Math.Max(0d,
                sealedMass - removedSkin - removedLiner + glass + gasket + metalLiner);
        }

        /// <summary>Создать отдельный меш (для превью/иконок).</summary>
        public static Mesh BuildHullRing(HullRingShape shape)
        {
            var result = new Mesh();
            HullRingMesh.Fill(result, shape);
            return result;
        }
    }
}
