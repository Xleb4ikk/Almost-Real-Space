using Galilego.Spacecraft;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// M-11 верхний иллюминатор в каталоге деталей: метрики, материалы и сборка визуала.
    /// Универсальная крышка с армированным стеклом: ставится на верх стопки (как M-08),
    /// плита берёт радиус верхней детали. Вся площадь верха — стальной конус вокруг окна.
    /// Игрок меняет ЛКМ ←/→ диаметр стекла и ЛКМ ↑/↓ угол конуса; выпуклость купола
    /// (стрела 0,4 радиуса окна) фиксирована. Радиус стекла хранится в PlacedPart.FloorHole,
    /// угол конуса — в PlacedPart.FloorAngle (чертежи и история оба поля уже сохраняют).
    /// </summary>
    public static partial class PartCatalog
    {
        public const float PortholeDefaultRadius = HullRingDefaultRadius;
        public const double PortholeJointNewtons = 1.0e8d;

        public const float PortholeBezelDefaultDegrees = PortholeMesh.BezelDefaultDegrees;
        public const float PortholeBezelMinDegrees = PortholeMesh.BezelMinDegrees;
        public const float PortholeBezelMaxDegrees = PortholeMesh.BezelMaxDegrees;
        public const float PortholeBezelStepDegrees = PortholeMesh.BezelStepDegrees;

        /// <summary>Зажать угол конуса (≤ 0 — по умолчанию 30°) в допустимый диапазон, градусы.</summary>
        public static float ClampPortholeBezel(float bezelDegrees)
        {
            return Mathf.Clamp(bezelDegrees > 0f ? bezelDegrees : PortholeBezelDefaultDegrees,
                PortholeBezelMinDegrees, PortholeBezelMaxDegrees);
        }

        /// <summary>Крышки верха стопки: плоская M-08 и иллюминатор M-11 (одна посадка, один радиус).</summary>
        public static bool IsCap(PartKind kind)
        {
            return kind == PartKind.HullCap || kind == PartKind.Porthole;
        }

        /// <summary>
        /// Форма иллюминатора для верха радиуса radius. hostKind задаёт толщину стенки кольца
        /// (остеклённое M-05W толще), от неё зависит радиус канала и наибольшее стекло.
        /// glassRadius ≤ 0 — стекло по умолчанию, bezelDegrees ≤ 0 — угол конуса по умолчанию.
        /// </summary>
        public static PortholeShape PortholeShapeFor(float radius, float glassRadius = 0f,
            PartKind hostKind = PartKind.HullRing, float bezelDegrees = 0f)
        {
            radius = Mathf.Clamp(radius, HullRingMinRadius, HullRingMaxRadius);
            return new PortholeShape
            {
                Radius = radius,
                Overhang = HullCapOverhang,
                BoreRadius = Mathf.Max(0.05f, radius - HullRingWallThickness(hostKind)),
                GlassRadius = glassRadius,
                BezelDegrees = ClampPortholeBezel(bezelDegrees),
                Segments = HullCapSegments,
                BoltCount = HullCapBolts,
                MetersPerTile = HullCapMetersPerTile,
            };
        }

        /// <summary>Допустимые радиусы стекла для верха этого радиуса, м.</summary>
        public static void PortholeGlassRange(float radius, out float min, out float max,
            PartKind hostKind = PartKind.HullRing)
        {
            PortholeMesh.GlassRange(PortholeShapeFor(radius, 0f, hostKind), out min, out max);
        }

        /// <summary>Стекло по умолчанию для верха этого радиуса, м.</summary>
        public static float PortholeDefaultGlass(float radius, PartKind hostKind = PartKind.HullRing)
        {
            return PortholeMesh.DefaultGlass(PortholeShapeFor(radius, 0f, hostKind));
        }

        /// <summary>Зажать радиус стекла (≤ 0 — по умолчанию) в диапазон для этого верха, м.</summary>
        public static float ClampPortholeGlass(float radius, float glass,
            PartKind hostKind = PartKind.HullRing)
        {
            return PortholeMesh.ClampGlass(PortholeShapeFor(radius, 0f, hostKind), glass);
        }

        /// <summary>
        /// Метрики иллюминатора. Точка привязки — низ детали (лицо прокладки, садится на верхний
        /// узел). Высота и масса следуют за стеклом (купол ≈ 0,4 его радиуса) и углом конуса.
        /// </summary>
        public static PartMetrics MeasurePorthole(float radius, float glassRadius = 0f,
            PartKind hostKind = PartKind.HullRing, float bezelDegrees = 0f)
        {
            PortholeShape shape = PortholeShapeFor(radius, glassRadius, hostKind, bezelDegrees);
            PortholeDims dims = PortholeMesh.Measure(shape);
            double mass = PortholeMesh.EstimateMassKg(shape);
            return new PartMetrics(
                dims.Radius, dims.Radius, dims.Height, dims.Height * 0.5f,
                0f, dims.Height, mass, PortholeJointNewtons, 1e12d);
        }

        // ─── M-11 материалы ──────────────────────────────────────────────────

        public static Material PortholeArmorMaterial { get; private set; }

        /// <summary>Создать материалы иллюминатора по требованию (строитель, иконки, тесты).</summary>
        public static void EnsurePortholeMaterials()
        {
            EnsureHullRingMaterials();
            if (PortholeArmorMaterial != null)
            {
                return;
            }

            // Тёмная бронза: пруток каркаса читается на фоне стекла и стали.
            PortholeArmorMaterial = CreateHullRingMaterial(
                "PortholeArmor", new Color(0.46f, 0.31f, 0.17f), 1f, 0.52f);
        }

        // ─── M-11 визуал ─────────────────────────────────────────────────────

        /// <summary>
        /// Собрать иллюминатор как каталожную деталь: автономный ProceduralPorthole без Host.
        /// Строится выключенным, чтобы OnEnable отработал один раз с готовыми полями.
        /// </summary>
        private static void BuildPortholeVisual(GameObject root, PartMetrics metrics, float glass,
            Material tankSide, bool withCollider, float bezelDegrees)
        {
            EnsurePortholeMaterials();
            PortholeShape shape = PortholeShapeFor(metrics.Radius, glass, PartKind.HullRing, bezelDegrees);
            root.SetActive(false);
            var porthole = root.AddComponent<ProceduralPorthole>();
            porthole.Radius = shape.Radius;
            porthole.Overhang = shape.Overhang;
            porthole.BoreRadius = shape.BoreRadius;
            porthole.Segments = shape.Segments;
            porthole.BoltCount = shape.BoltCount;
            porthole.TextureMetersPerTile = shape.MetersPerTile;
            porthole.GlassRadius = glass;
            porthole.BezelDegrees = shape.BezelDegrees;
            porthole.PlateMaterial = HullRingHullMaterial != null ? HullRingHullMaterial : tankSide;
            porthole.CeilingMaterial = HullRingLinerMaterial != null
                ? HullRingLinerMaterial : porthole.PlateMaterial;
            porthole.SteelMaterial = HullRingWindowBracketMaterial != null
                ? HullRingWindowBracketMaterial
                : (HullRingSteelMaterial != null ? HullRingSteelMaterial : porthole.PlateMaterial);
            porthole.GasketMaterial = HullRingWindowGasketMaterial != null
                ? HullRingWindowGasketMaterial : porthole.SteelMaterial;
            porthole.GlassMaterial = HullRingWindowGlassMaterial;
            porthole.ArmorMaterial = PortholeArmorMaterial != null
                ? PortholeArmorMaterial : porthole.SteelMaterial;
            porthole.BuildCollider = withCollider;
            root.SetActive(true);
        }
    }
}
