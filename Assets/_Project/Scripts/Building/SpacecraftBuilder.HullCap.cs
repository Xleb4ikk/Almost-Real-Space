using System.Collections.Generic;
using Galilego.Spacecraft;
using Galilego.Universe;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>Когда закрывать верхний торец стопки колец плоской крышкой.</summary>
    public enum HullCapMode
    {
        /// <summary>Крышек нет.</summary>
        Off = 0,

        /// <summary>
        /// Крышка ставится при запуске (капсула «достроена») и снимается при возврате
        /// к стройке. В режиме стройки сверху можно заходить внутрь колец.
        /// </summary>
        OnLaunch = 1,

        /// <summary>Крышка всегда есть на свободном верхнем торце, исчезает, когда сверху что-то встало.</summary>
        Always = 2,
    }

    /// <summary>
    /// Крышка-заглушка капсулы из колец корпуса (часть SpacecraftBuilder).
    ///
    /// Крышка — не отдельная деталь каталога, а оснастка верхнего кольца
    /// (<see cref="ProceduralHullCap"/>): у неё нет PartKind, она не попадает ни в чертежи,
    /// ни в историю, ни в расчёт ΔV. Билдер решает только одно — на каких кольцах она
    /// сейчас нужна. Решает геометрия, как и у стыков колец (RefreshHullRingJoins):
    /// крышка нужна кольцу, у которого верхний торец свободен — ничего не стоит сверху,
    /// ни кольцо того же радиуса, ни бак, ни разделитель, ни обтекатель.
    /// Размер крышка подбирает сама по кольцу, на котором стоит.
    /// </summary>
    public sealed partial class SpacecraftBuilder
    {
        [Header("Крышка капсулы из колец")]
        [Tooltip("Когда закрывать свободный верхний торец стопки колец плоской крышкой, которая сама подбирает размер. "
            + "OnLaunch — при запуске (в стройке можно заходить в кольца сверху); Always — всегда; Off — не ставить.")]
        public HullCapMode HullCaps = HullCapMode.OnLaunch;

        // Физика включена: капсула достроена, крышки должны стоять (режим OnLaunch).
        private bool hullCapsClosed;

        /// <summary>
        /// How far past the part's top radius the M-08 still snaps to its top:
        /// slightly more than the radius so aiming at the rim of a wide ring
        /// works, but not so far that the neighbouring part steals the aim.
        /// </summary>
        private const float HullCapAimScale = 1.05f;

        // Хотя бы раз ставили крышку: только тогда есть что снимать при выключенном режиме.
        private bool hullCapsEverMounted;

        private bool HullCapsWanted
        {
            get
            {
                return HullCaps == HullCapMode.Always
                    || (HullCaps == HullCapMode.OnLaunch && hullCapsClosed);
            }
        }

        /// <summary>Перед включением физики: капсула достроена — закрыть верхние торцы.</summary>
        private void HullCapsForLaunch()
        {
            hullCapsClosed = true;
            RefreshHullCaps();
        }

        /// <summary>Возврат к стройке: снова открыть верх (режим OnLaunch).</summary>
        private void HullCapsAfterFlight()
        {
            hullCapsClosed = false;
            RefreshHullCaps();
        }

        /// <summary>
        /// Привести крышки в соответствие с чертежом: поставить на кольца со свободным верхом,
        /// снять с остальных. Дёшево и идемпотентно: у кольца, у которого всё уже как надо,
        /// ничего не пересоздаётся (существующая крышка сама следит за своим кольцом).
        /// </summary>
        private void RefreshHullCaps()
        {
            bool wanted = HullCapsWanted;
            if (!wanted && !hullCapsEverMounted)
            {
                return;
            }

            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart part = parts[i];
                if (!PartCatalog.IsHullRing(part.Kind))
                {
                    continue;
                }

                ProceduralHullRing ring = RingVisual(i);
                if (ring == null)
                {
                    continue;
                }

                ProceduralHullCap cap = ProceduralHullCap.Find(ring);
                bool needed = wanted && BuildMath.IsUprightRotation(part.Rotation)
                    && !ring.JoinTop && IsHullRingTopFree(i);
                if (needed && cap == null)
                {
                    ProceduralHullCap.Mount(ring, true);
                    hullCapsEverMounted = true;
                    RecaptureHullRingRenderers(part);
                }
                else if (!needed && cap != null)
                {
                    ProceduralHullCap.Unmount(ring);
                    RecaptureHullRingRenderers(part);
                }
            }
        }

        /// <summary>
        /// Верхний торец кольца свободен: к нему ничего не пристыковано и вплотную сверху
        /// ничего не стоит. Полки и полы лежат внутри кольца и торец не закрывают.
        /// </summary>
        private bool IsHullRingTopFree(int index)
        {
            PlacedPart ring = parts[index];
            if (ring.TopOccupied || !BuildMath.IsUprightRotation(ring.Rotation))
            {
                return false;
            }

            float top = ring.Pivot.y + ring.Metrics.Top;
            float reach = ring.Metrics.Radius * 0.5f;

            // A chair standing above the rim would be pierced by the launch lid:
            // leave the ring open instead. The chair is a radial part, so the
            // generic "something standing on the top plane" test below skips it.
            for (int j = 0; j < parts.Count; j++)
            {
                PlacedPart chair = parts[j];
                if (chair.Kind == PartKind.Chair && chair.ParentIndex == index
                    && chair.Pivot.y + chair.Metrics.Top > top - 0.02f)
                {
                    return false;
                }
            }

            for (int j = 0; j < parts.Count; j++)
            {
                PlacedPart other = parts[j];
                if (j == index || other.Radial
                    || other.Kind == PartKind.Shelf || other.Kind == PartKind.Floor)
                {
                    continue;
                }

                float bottom = other.Pivot.y + other.Metrics.Bottom;
                if (Mathf.Abs(bottom - top) > 0.03f)
                {
                    continue;
                }

                float dx = other.Pivot.x - ring.Pivot.x;
                float dz = other.Pivot.z - ring.Pivot.z;
                if ((dx * dx) + (dz * dz) <= reach * reach)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Визуал кольца получил или потерял дочернюю крышку: обновить список его
        /// рендереров (выделение, подсветка удаления, призрак красят именно его) и
        /// запомнить «родные» материалы. Обводка стекла в красимый набор не входит.
        /// </summary>
        private void RecaptureHullRingRenderers(PlacedPart part)
        {
            if (part == null || part.Visual == null || part.Visual.Root == null)
            {
                return;
            }

            Renderer[] all = part.Visual.Root.GetComponentsInChildren<Renderer>(true);
            var paintable = new List<Renderer>(all.Length);
            for (int i = 0; i < all.Length; i++)
            {
                if (!all[i].gameObject.name.StartsWith("GlassOutline"))
                {
                    paintable.Add(all[i]);
                }
            }

            part.Visual.Renderers = paintable.ToArray();
            part.Visual.CaptureNatural();
            if (part.Visual == selectedVisual)
            {
                part.Visual.SetMaterial(selectMaterial);
            }
        }
    }
}
