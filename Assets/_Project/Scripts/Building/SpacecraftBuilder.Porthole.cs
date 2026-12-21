using Galilego.Spacecraft;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// M-11 верхний иллюминатор (часть SpacecraftBuilder).
    ///
    /// Иллюминатор — универсальная крышка верха стопки, как M-08: прицел на верхнюю деталь,
    /// плита берёт радиус её верха. В руке две настройки (общий жест «ЛКМ — форма детали»,
    /// см. SpacecraftBuilder.StackShape.cs): ←/→ меняет диаметр стекла шагом 0,1 м,
    /// ↑/↓ — угол наклона стального конуса вокруг окна шагом 5° (10°…60°, по умолчанию 30°).
    /// Выпуклость купола не настраивается (стрела = 0,4 радиуса стекла).
    ///
    /// Ожидаемые радиус стекла (stackPendingRadius) и угол конуса (stackPendingAngle)
    /// сохраняются для следующей детали, как размеры бака; смена слота их сбрасывает.
    /// Диаметр стекла в призраке и установленной детали зажимается под конкретное кольцо
    /// (PartCatalog.ClampPortholeGlass), угол — в общий диапазон (ClampPortholeBezel).
    /// Радиус стекла хранится в FloorHole, угол конуса — в FloorAngle (градусы).
    /// </summary>
    public sealed partial class SpacecraftBuilder
    {
        /// <summary>Угол конуса, с которого начинается драг: текущий в призраке или 30°.</summary>
        private float CurrentPortholeBezel()
        {
            if (lastPortholeBezel > 0f)
            {
                return lastPortholeBezel;
            }

            return PartCatalog.PortholeBezelDefaultDegrees;
        }

        /// <summary>
        /// Угол конуса после steps шагов по вертикали (шаг 5°, пределы 10°…60°). Чистая функция
        /// состояния прицела (призрак не двигается, пока ЛКМ зажата: взгляд заморожен).
        /// </summary>
        private static float ComputePortholeBezel(float startDegrees, int stepsY)
        {
            return Mathf.Clamp(
                (Mathf.Round(startDegrees / PartCatalog.PortholeBezelStepDegrees)
                    * PartCatalog.PortholeBezelStepDegrees)
                    + (stepsY * PartCatalog.PortholeBezelStepDegrees),
                PartCatalog.PortholeBezelMinDegrees, PartCatalog.PortholeBezelMaxDegrees);
        }

        /// <summary>Радиус стекла, с которого начинается драг: текущий в призраке или по умолчанию.</summary>
        private float CurrentPortholeGlass()
        {
            if (lastPortholeGlass > 0f)
            {
                return lastPortholeGlass;
            }

            float host = lastMetrics.Radius > 0.05f
                ? lastMetrics.Radius
                : PartCatalog.PortholeDefaultRadius;
            return PartCatalog.PortholeDefaultGlass(host, HostKindForPorthole());
        }

        /// <summary>
        /// Радиус стекла после steps шагов по диаметру от стартового: 0,1 м на шаг, в границах,
        /// которые держит прицельное кольцо. Чистая функция состояния прицела (призрак не
        /// двигается, пока ЛКМ зажата: взгляд заморожен в SyncDragLook).
        /// </summary>
        private float ComputePortholeGlass(float startGlass, int stepsX)
        {
            float host = lastMetrics.Radius > 0.05f
                ? lastMetrics.Radius
                : PartCatalog.PortholeDefaultRadius;
            PartCatalog.PortholeGlassRange(host, out float min, out float max, HostKindForPorthole());
            float diameter = Mathf.Clamp(
                BuildGrid.Snap((startGlass * 2f) + (stepsX * BuildGrid.Step)),
                min * 2f, max * 2f);
            return diameter * 0.5f;
        }

        /// <summary>Тип детали под прицелом (остеклённое кольцо имеет более толстую стенку).</summary>
        private PartKind HostKindForPorthole()
        {
            if (lastSnapFound && lastSnap.PartIndex >= 0 && lastSnap.PartIndex < parts.Count)
            {
                return parts[lastSnap.PartIndex].Kind;
            }

            return PartKind.HullRing;
        }
    }
}
