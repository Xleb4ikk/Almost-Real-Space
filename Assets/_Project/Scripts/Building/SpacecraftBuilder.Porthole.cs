using Galilego.Spacecraft;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// M-11 верхний иллюминатор (часть SpacecraftBuilder).
    ///
    /// Иллюминатор — универсальная крышка верха стопки, как M-08: прицел на верхнюю деталь,
    /// плита берёт радиус её верха. Единственная настройка в руке — диаметр стекла: ЛКМ
    /// зажата, ←/→ меняет его шагом 0,1 м (общий жест «ЛКМ — форма детали», см.
    /// SpacecraftBuilder.StackShape.cs). Высоту игрок не задаёт: купол умеренно выпуклый, его высота следует за диаметром окна.
    ///
    /// Ожидающий радиус стекла живёт в stackPendingRadius (0 — по умолчанию для кольца) и,
    /// как размеры бака, сохраняется для следующей детали; смена слота сбрасывает его.
    /// Радиус в призраке и в установленной детали зажимается в диапазон, который выдерживает
    /// именно это кольцо (PartCatalog.ClampPortholeGlass), поэтому на узком кольце стекло
    /// не выйдет за канал, а на широком дойдёт почти до края плиты.
    /// </summary>
    public sealed partial class SpacecraftBuilder
    {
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
