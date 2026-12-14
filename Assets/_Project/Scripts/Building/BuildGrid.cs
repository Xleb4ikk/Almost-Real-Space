using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// The build lattice: nothing in the builder lands or sizes between two
    /// cells. The player places parts in whole 0.1 m steps, and every size the
    /// left-button drags and the size editors change is a whole number of those steps,
    /// so a part can always be matched to its neighbour.
    ///
    /// Two different anchors, because they answer two different questions:
    ///   • X/Z are absolute SITE axes (the pad has its own lattice): a tank
    ///     placed twice at "x = 1.3" really is in the same place.
    ///   • Y is anchored to the surface a part stands on (the pad top under the
    ///     part, the host's ring bottom, the tank's base): 0 cells is exactly
    ///     contact, 1 cell is exactly 0.1 m above it. A lattice anchored to the
    ///     pad's own Y would either float the first part or bury it, because the
    ///     pad mesh is not obliged to sit on a round coordinate.
    ///
    /// Node snapping is not affected: a part taking another part's node keeps
    /// the node's exact pivot, otherwise the joint would open by a few
    /// millimetres. Blueprints and undo store absolute pivots and never go
    /// through here.
    /// </summary>
    public static class BuildGrid
    {
        /// <summary>Cell size of the build lattice, m. The single source of the step.</summary>
        public const float Step = 0.1f;

        private const double StepD = 0.1d;
        private const double Epsilon = 1e-5d;

        /// <summary>Nearest cell to a length (sizes, diameters, heights).</summary>
        public static float Snap(float meters)
        {
            return Snap(meters, Step);
        }

        /// <summary>Nearest step to a length, for the few details that step by half a cell (a hatch radius moves the shown Ø by 0.1 m).</summary>
        public static float Snap(float meters, float step)
        {
            if (step <= 0f)
            {
                return meters;
            }

            return (float)(System.Math.Round(meters / step) * step);
        }

        /// <summary>Nearest cell to a point: X/Z on the site lattice, Y left alone.</summary>
        public static Vector3 SnapXZ(Vector3 point)
        {
            return new Vector3(Snap(point.x), point.y, Snap(point.z));
        }

        /// <summary>
        /// Nearest cell to a height measured from a surface: 0 is the surface
        /// itself, so the part still rests on it instead of hovering half a cell.
        /// </summary>
        public static float SnapFrom(float origin, float meters)
        {
            return origin + Snap(meters - origin);
        }

        /// <summary>
        /// Largest cell not above a length: a fit (a ring shrunk into the gap
        /// under a stack) must stay on the lattice and must not grow past the gap.
        /// </summary>
        public static float FloorToGrid(float meters)
        {
            return (float)(System.Math.Floor((meters / StepD) + Epsilon) * StepD);
        }

        /// <summary>
        /// Snap into [min, max] keeping the result on the lattice: the bounds
        /// become the nearest cells that still respect the physical limit (a
        /// hatch cannot be smaller than the coaming, a shelf cannot be deeper
        /// than the bore). Falls back to a plain clamp when the range is
        /// narrower than one cell.
        /// </summary>
        public static float ClampToGrid(float value, float min, float max)
        {
            float lo = (float)(System.Math.Ceiling((min / StepD) - Epsilon) * StepD);
            float hi = (float)(System.Math.Floor((max / StepD) + Epsilon) * StepD);
            if (lo > hi)
            {
                return Mathf.Clamp(value, min, max);
            }

            return Mathf.Clamp(Snap(value), lo, hi);
        }
    }
}
