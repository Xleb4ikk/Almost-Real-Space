using System;
using System.Collections.Generic;
using Galilego.Spacecraft;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// Pure construction math (no MonoBehaviour — testable without Play):
    /// pad polygon, cylinder intersection, snap search by nodes near the camera
    /// ray, draft-to-PartDefinition[] conversion for physics.
    /// All coordinates are SITE axes: x — north, y — zenith, z — east.
    /// Radial parts are never rotated: their cylinders always stand along Y, so
    /// intersection is a circle in plan × an interval in height.
    /// </summary>
    public static class BuildMath
    {
        /// <summary>Node contact is not an intersection: clearance along the normal, m.</summary>
        public const float ContactSkin = 0.02f;

        /// <summary>Maximum ray distance for snapping and placement, m.</summary>
        public const float SnapReach = 25f;

        /// <summary>Distance of the fallback point when the ray hits nothing, m.</summary>
        public const float AirFallbackDistance = 6f;

        // ─── Pad polygon ────────────────────────────────────────────────

        /// <summary>Point inside a closed polygon (x = north, y = east).</summary>
        public static bool InsidePolygon(IReadOnlyList<Vector2> polygon, Vector2 point)
        {
            if (polygon == null || polygon.Count < 3)
            {
                return false;
            }

            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                Vector2 a = polygon[i];
                Vector2 b = polygon[j];
                if (((a.y > point.y) != (b.y > point.y))
                    && (point.x < ((b.x - a.x) * (point.y - a.y) / (b.y - a.y)) + a.x))
                {
                    inside = !inside;
                }
            }

            return inside;
        }

        /// <summary>
        /// The part's WHOLE footprint inside the polygon: center and base circle
        /// (otherwise half the tank would hang off the pad edge).
        /// </summary>
        public static bool FootprintInside(IReadOnlyList<Vector2> polygon, Vector2 center, float radius)
        {
            if (!InsidePolygon(polygon, center))
            {
                return false;
            }

            const int samples = 8;
            for (int i = 0; i < samples; i++)
            {
                float angle = (2f * Mathf.PI * i) / samples;
                var p = new Vector2(
                    center.x + (radius * Mathf.Cos(angle)),
                    center.y + (radius * Mathf.Sin(angle)));
                if (!InsidePolygon(polygon, p))
                {
                    return false;
                }
            }

            return true;
        }

        // ─── Intersections ─────────────────────────────────────────────────────

        /// <summary>
        /// Whether two bodies of revolution (cylinders/truncated cones) overlap:
        /// intervals along Y and circles in plan. A part's radius changes linearly
        /// between bottom and top, so the sum of radii is also linear and reaches
        /// its maximum over the overlap interval at one of its ends: check both.
        /// Node contact (intervals touching) is not an intersection.
        /// </summary>
        public static bool CylindersOverlap(
            Vector3 centerA, PartMetrics a,
            Vector3 centerB, PartMetrics b)
        {
            float lo = Mathf.Max(centerA.y + a.Bottom, centerB.y + b.Bottom);
            float hi = Mathf.Min(centerA.y + a.Top, centerB.y + b.Top);
            if (hi - lo <= ContactSkin)
            {
                return false;
            }

            float sumAtLo = RadiusAtHeight(centerA, a, lo) + RadiusAtHeight(centerB, b, lo);
            float sumAtHi = RadiusAtHeight(centerA, a, hi) + RadiusAtHeight(centerB, b, hi);
            float dx = centerA.x - centerB.x;
            float dz = centerA.z - centerB.z;
            float maxSum = Mathf.Max(sumAtLo, sumAtHi) - ContactSkin;
            return ((dx * dx) + (dz * dz)) < (maxSum * maxSum);
        }

        /// <summary>Part radius at height y (site axes): linear between the ends.</summary>
        public static float RadiusAtHeight(Vector3 center, PartMetrics m, float y)
        {
            float span = m.Top - m.Bottom;
            if (span <= 1e-4f)
            {
                return m.Radius;
            }

            float t = Mathf.Clamp01((y - (center.y + m.Bottom)) / span);
            return Mathf.Lerp(m.Radius, m.TopRadius, t);
        }

        /// <summary>Whether the probe part overlaps the already placed ones.</summary>
        public static bool OverlapsAny(
            IReadOnlyList<PlacedPart> parts, Vector3 pivot, PartMetrics probe, int ignoreIndex)
        {
            return OverlapsAny(parts, pivot, probe, Quaternion.identity, ignoreIndex);
        }

        /// <summary>
        /// Whether the probe part, rotated by <paramref name="rotation"/> in its
        /// pivot frame, overlaps the placed ones. Upright bodies of revolution
        /// (yaw-only rotation) keep the exact analytic test; a tilted probe or host
        /// falls back to oriented bounding boxes with the same contact skin.
        /// </summary>
        public static bool OverlapsAny(
            IReadOnlyList<PlacedPart> parts, Vector3 pivot, PartMetrics probe,
            Quaternion rotation, int ignoreIndex)
        {
            bool probeUpright = IsUprightRotation(rotation);
            for (int i = 0; i < parts.Count; i++)
            {
                if (i == ignoreIndex)
                {
                    continue;
                }

                // Radial attachments (RCS blocks) sit on a host's side and are not
                // stack bodies: they must not block a tank placed above/below.
                if (parts[i].Radial)
                {
                    continue;
                }

                PlacedPart other = parts[i];
                if (probeUpright && IsUprightRotation(other.Rotation))
                {
                    if (CylindersOverlap(pivot, probe, other.Pivot, other.Metrics))
                    {
                        return true;
                    }
                }
                else if (TiltedPartsOverlap(pivot, probe, rotation,
                    other.Pivot, other.Metrics, other.Rotation))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Rotation keeps the part's own +Y axis up (yaw-only quarter turn).</summary>
        public static bool IsUprightRotation(Quaternion rotation)
        {
            return (rotation * Vector3.up).y > 0.999f;
        }

        /// <summary>
        /// Lowest local Y of a body of revolution rotated by <paramref name="rotation"/>.
        /// The shape has flat end rings; a tilted ring reaches radius·sin(tilt)
        /// below its centre, which is what makes a part lie on its side.
        /// </summary>
        public static float RotatedLocalMinY(PartMetrics m, Quaternion rotation)
        {
            Vector3 up = rotation * Vector3.up;
            float tilt = Mathf.Sqrt(Mathf.Max(0f, 1f - (up.y * up.y)));
            float bottom = (m.Bottom * up.y) - (m.Radius * tilt);
            float top = (m.Top * up.y) - (m.TopRadius * tilt);
            return Mathf.Min(bottom, top);
        }

        /// <summary>Highest local Y of a body of revolution rotated by <paramref name="rotation"/>.</summary>
        public static float RotatedLocalMaxY(PartMetrics m, Quaternion rotation)
        {
            Vector3 up = rotation * Vector3.up;
            float tilt = Mathf.Sqrt(Mathf.Max(0f, 1f - (up.y * up.y)));
            float bottom = (m.Bottom * up.y) + (m.Radius * tilt);
            float top = (m.Top * up.y) + (m.TopRadius * tilt);
            return Mathf.Max(bottom, top);
        }

        /// <summary>
        /// Whole footprint of a rotated body of revolution inside the pad polygon:
        /// the axis points and 8 points on each end ring. A tilted tank lies on its
        /// side, so its length joins its diameter in the footprint.
        /// </summary>
        public static bool RotatedFootprintInside(
            IReadOnlyList<Vector2> polygon, Vector3 pivot, PartMetrics m, Quaternion rotation)
        {
            Vector3 axisBottom = pivot + (rotation * new Vector3(0f, m.Bottom, 0f));
            Vector3 axisTop = pivot + (rotation * new Vector3(0f, m.Top, 0f));
            if (!InsidePolygon(polygon, new Vector2(axisBottom.x, axisBottom.z))
                || !InsidePolygon(polygon, new Vector2(axisTop.x, axisTop.z)))
            {
                return false;
            }

            const int samples = 8;
            for (int ring = 0; ring < 2; ring++)
            {
                float y = ring == 0 ? m.Bottom : m.Top;
                float radius = ring == 0 ? m.Radius : m.TopRadius;
                for (int i = 0; i < samples; i++)
                {
                    float angle = (2f * Mathf.PI * i) / samples;
                    Vector3 local = new Vector3(radius * Mathf.Cos(angle), y, radius * Mathf.Sin(angle));
                    Vector3 world = pivot + (rotation * local);
                    if (!InsidePolygon(polygon, new Vector2(world.x, world.z)))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>Conservative overlap of two bodies where at least one is tilted: OBB SAT.</summary>
        private static bool TiltedPartsOverlap(
            Vector3 pivotA, PartMetrics a, Quaternion rotA,
            Vector3 pivotB, PartMetrics b, Quaternion rotB)
        {
            float midA = 0.5f * (a.Bottom + a.Top);
            float midB = 0.5f * (b.Bottom + b.Top);
            Vector3 centerA = pivotA + (rotA * new Vector3(0f, midA, 0f));
            Vector3 centerB = pivotB + (rotB * new Vector3(0f, midB, 0f));
            float radiusA = Mathf.Max(a.Radius, a.TopRadius);
            float radiusB = Mathf.Max(b.Radius, b.TopRadius);
            var halfA = new Vector3(radiusA, 0.5f * Mathf.Abs(a.Top - a.Bottom), radiusA);
            var halfB = new Vector3(radiusB, 0.5f * Mathf.Abs(b.Top - b.Bottom), radiusB);
            Vector3[] axesA =
            {
                rotA * Vector3.right, rotA * Vector3.up, rotA * Vector3.forward,
            };
            Vector3[] axesB =
            {
                rotB * Vector3.right, rotB * Vector3.up, rotB * Vector3.forward,
            };

            for (int i = 0; i < 3; i++)
            {
                if (ObbSeparated(axesA[i], centerA, halfA, axesA, centerB, halfB, axesB))
                {
                    return false;
                }
            }

            for (int j = 0; j < 3; j++)
            {
                if (ObbSeparated(axesB[j], centerA, halfA, axesA, centerB, halfB, axesB))
                {
                    return false;
                }
            }

            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    Vector3 axis = Vector3.Cross(axesA[i], axesB[j]);
                    if (ObbSeparated(axis, centerA, halfA, axesA, centerB, halfB, axesB))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static bool ObbSeparated(
            Vector3 axis, Vector3 centerA, Vector3 halfA, Vector3[] axesA,
            Vector3 centerB, Vector3 halfB, Vector3[] axesB)
        {
            float length = axis.magnitude;
            if (length < 1e-6f)
            {
                return false;
            }

            axis /= length;
            float reachA = (Mathf.Abs(Vector3.Dot(axis, axesA[0])) * halfA.x)
                + (Mathf.Abs(Vector3.Dot(axis, axesA[1])) * halfA.y)
                + (Mathf.Abs(Vector3.Dot(axis, axesA[2])) * halfA.z);
            float reachB = (Mathf.Abs(Vector3.Dot(axis, axesB[0])) * halfB.x)
                + (Mathf.Abs(Vector3.Dot(axis, axesB[1])) * halfB.y)
                + (Mathf.Abs(Vector3.Dot(axis, axesB[2])) * halfB.z);
            float distance = Mathf.Abs(Vector3.Dot(axis, centerB - centerA));
            return distance >= reachA + reachB - ContactSkin;
        }

        // ─── Snapping ────────────────────────────────────────────────────────────

        /// <summary>Where a snap was found: the partner part, the node it takes and the aligned pose.</summary>
        public readonly struct SnapHit
        {
            public readonly int PartIndex;

            /// <summary>true — the ghost's bottom sits on the partner's TOP.</summary>
            public readonly bool OnTop;

            /// <summary>Desired ghost pivot (site axes).</summary>
            public readonly Vector3 Pivot;

            /// <summary>
            /// Desired ghost rotation (site axes): the ghost axis is aligned with
            /// the partner axis so the two ends meet face to face. Equal to the
            /// in-hand rotation when the axes already match.
            /// </summary>
            public readonly Quaternion Rotation;

            public SnapHit(int partIndex, bool onTop, Vector3 pivot, Quaternion rotation)
            {
                PartIndex = partIndex;
                OnTop = onTop;
                Pivot = pivot;
                Rotation = rotation;
            }

            public SnapHit(int partIndex, bool onTop, Vector3 pivot)
                : this(partIndex, onTop, pivot, Quaternion.identity)
            {
            }
        }

        /// <summary>World-space point of a part's top (true) or bottom node, following its rotation.</summary>
        public static Vector3 NodePoint(PlacedPart part, bool top)
        {
            return part.Pivot + (part.Rotation
                * new Vector3(0f, top ? part.Metrics.Top : part.Metrics.Bottom, 0f));
        }

        /// <summary>
        /// The smallest rotation of <paramref name="ghostRotation"/> that lays the
        /// ghost's axis along the partner's axis (same direction: a stack keeps
        /// its tube direction). A half-turn flips about the ghost's own right
        /// axis so the yaw around the axis stays readable.
        /// </summary>
        public static Quaternion SnapRotationAligned(Quaternion ghostRotation, Quaternion partnerRotation)
        {
            Vector3 ghostAxis = ghostRotation * Vector3.up;
            Vector3 partnerAxis = partnerRotation * Vector3.up;
            float dot = Vector3.Dot(ghostAxis, partnerAxis);
            if (dot > 0.99999f)
            {
                return ghostRotation;
            }

            if (dot < -0.99999f)
            {
                return Quaternion.AngleAxis(180f, ghostRotation * Vector3.right) * ghostRotation;
            }

            return Quaternion.FromToRotation(ghostAxis, partnerAxis) * ghostRotation;
        }

        /// <summary>
        /// A free node under the aiming RETICLE the ghost can stick to: a
        /// candidate is a node inside the reticle cone (perpendicular distance
        /// ≤ along × coneTangent, range ≤ SnapReach); the node closest BY ANGLE
        /// to the reticle center wins, distance only breaks near-ties:
        /// "reticle aimed at a node" means the node under the center, not any
        /// node the edge touched. Candidates: ghost bottom onto the partner's
        /// top and ghost top under the partner's bottom.
        /// </summary>
        public static bool TryFindSnap(
            IReadOnlyList<PlacedPart> parts, PartMetrics ghost,
            Vector3 rayOrigin, Vector3 rayDirection, float coneTangent,
            out SnapHit hit)
        {
            return TryFindSnap(parts, ghost, Quaternion.identity,
                rayOrigin, rayDirection, coneTangent, out hit);
        }

        /// <summary>
        /// A free node under the aiming RETICLE the ghost can stick to, in ANY
        /// rotation of the ghost and of the partner: every part's top/bottom
        /// nodes follow its own rotation (NodePoint), and the snap aligns the
        /// ghost's axis with the partner's axis so the two ends meet face to
        /// face (SnapRotationAligned). A candidate is a node inside the reticle
        /// cone (perpendicular distance ≤ along × coneTangent, range ≤ SnapReach);
        /// the node closest BY ANGLE to the reticle center wins, distance only
        /// breaks near-ties. Candidates: ghost bottom onto the partner's top and
        /// ghost top under the partner's bottom.
        /// </summary>
        public static bool TryFindSnap(
            IReadOnlyList<PlacedPart> parts, PartMetrics ghost, Quaternion ghostRotation,
            Vector3 rayOrigin, Vector3 rayDirection, float coneTangent,
            out SnapHit hit)
        {
            hit = default;
            bool found = false;
            float bestOffset = float.MaxValue;
            float bestT = float.MaxValue;

            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];

                if (!p.TopOccupied)
                {
                    Vector3 node = NodePoint(p, true);
                    if (RayHitsNode(rayOrigin, rayDirection, node, coneTangent, out float t, out float offset)
                        && IsCloserToCenter(offset, t, found, bestOffset, bestT))
                    {
                        Quaternion aligned = SnapRotationAligned(ghostRotation, p.Rotation);
                        bestOffset = offset;
                        bestT = t;
                        hit = new SnapHit(i, true,
                            node - (aligned * new Vector3(0f, ghost.Bottom, 0f)), aligned);
                        found = true;
                    }
                }

                if (!p.BottomOccupied)
                {
                    Vector3 node = NodePoint(p, false);
                    if (RayHitsNode(rayOrigin, rayDirection, node, coneTangent, out float t, out float offset)
                        && IsCloserToCenter(offset, t, found, bestOffset, bestT))
                    {
                        Quaternion aligned = SnapRotationAligned(ghostRotation, p.Rotation);
                        bestOffset = offset;
                        bestT = t;
                        hit = new SnapHit(i, false,
                            node - (aligned * new Vector3(0f, ghost.Top, 0f)), aligned);
                        found = true;
                    }
                }
            }

            return found;
        }

        /// <summary>
        /// Generous top-node aim for a flat lid (the M-08 cap): the NEAREST free
        /// top in front of the reticle wins when the crosshair is anywhere over
        /// the part's silhouette — either the ray crosses the part's top plane
        /// inside its top radius, or the axis node lies within that radius of the
        /// ray. The strict <see cref="TryFindSnap"/> cone needs the crosshair on
        /// the axis point in empty air above a wide bore, which made a lid on a
        /// ring nearly impossible to place. The returned pivot is the top node
        /// itself (the lid's bottom is its pivot, so Bottom = 0).
        /// </summary>
        public static bool TryFindTopNodeAim(
            IReadOnlyList<PlacedPart> parts, Vector3 rayOrigin, Vector3 rayDirection,
            float toleranceScale, out SnapHit hit)
        {
            return TryFindTopNodeAim(parts, rayOrigin, rayDirection, toleranceScale,
                Quaternion.identity, out hit);
        }

        /// <summary>
        /// Same generous top-node aim, aware of the ghost pose: the returned
        /// rotation aligns the ghost axis with the partner axis (a lid on a
        /// tilted ring lies square to that ring's face).
        /// </summary>
        public static bool TryFindTopNodeAim(
            IReadOnlyList<PlacedPart> parts, Vector3 rayOrigin, Vector3 rayDirection,
            float toleranceScale, Quaternion ghostRotation, out SnapHit hit)
        {
            hit = default;
            bool found = false;
            float bestAlong = float.MaxValue;

            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (p.TopOccupied || p.Radial)
                {
                    continue;
                }

                float radius = Mathf.Max(0.05f, p.Metrics.TopRadius);
                Vector3 axis = p.Rotation * Vector3.up;
                Vector3 node = NodePoint(p, true);
                Vector3 d = node - rayOrigin;
                float along = Vector3.Dot(d, rayDirection);
                if (along < 0.2f || along > SnapReach)
                {
                    continue;
                }

                Vector3 lateral = d - (rayDirection * along);
                bool nearNode = lateral.sqrMagnitude <= (radius * toleranceScale) * (radius * toleranceScale);
                bool throughTop = false;

                // Looking down into a wide ring: the ray crosses the top face
                // (the plane through the node, square to the part axis) inside
                // the opening before it reaches the far wall.
                float denom = Vector3.Dot(rayDirection, axis);
                if (Mathf.Abs(denom) > 1e-4f)
                {
                    float t = Vector3.Dot(d, axis) / denom;
                    if (t >= 0.2f && t <= SnapReach)
                    {
                        Vector3 point = rayOrigin + (rayDirection * t);
                        Vector3 radial = point - node;
                        radial -= axis * Vector3.Dot(radial, axis);
                        if (radial.sqrMagnitude <= radius * radius)
                        {
                            throughTop = true;
                            along = t;
                        }
                    }
                }

                if (!nearNode && !throughTop)
                {
                    continue;
                }

                if (along < bestAlong)
                {
                    bestAlong = along;
                    Quaternion aligned = SnapRotationAligned(ghostRotation, p.Rotation);
                    hit = new SnapHit(i, true, node, aligned);
                    found = true;
                }
            }

            return found;
        }

        /// <summary>
        /// Which of the two caught nodes is closer to the reticle center: a
        /// smaller angular offset beats distance; on near-equal offset — the closer along the ray.
        /// </summary>
        private static bool IsCloserToCenter(
            float offset, float t, bool found, float bestOffset, float bestT)
        {
            return !found
                || offset < bestOffset - 1e-6f
                || (offset < bestOffset + 1e-6f && t < bestT);
        }

        /// <summary>
        /// Node inside the aiming cone: the perpendicular distance to the ray is
        /// no more than along × coneTangent — the same condition as "node pixel
        /// inside the reticle" on screen (perspective projection preserves the
        /// aspect ratio); offset is the node's angular offset from the reticle
        /// center (lateral/along). Nodes closer than 0.2 m are not caught: a
        /// point behind the camera / at point blank gives garbage hits.
        /// </summary>
        private static bool RayHitsNode(
            Vector3 rayOrigin, Vector3 rayDirection, Vector3 node,
            float coneTangent, out float t, out float offset)
        {
            t = 0f;
            offset = 0f;
            Vector3 d = node - rayOrigin;
            float along = Vector3.Dot(d, rayDirection);
            if (along < 0.2f || along > SnapReach)
            {
                return false;
            }

            Vector3 lateral = d - (rayDirection * along);
            float lateralLength = lateral.magnitude;
            if (lateralLength > along * coneTangent)
            {
                return false;
            }

            t = along;
            offset = lateralLength / along;
            return true;
        }

        /// <summary>
        /// Second snap pass: the ghost already stands at a free point (floating
        /// over or next to the stack) — if its bottom passed right over a free
        /// part TOP (or its top under the part's bottom) and the centers nearly
        /// match in XZ, it snaps edge-to-edge. This guarantees "no need to catch
        /// millimeters": a tank placed with a gap over an engine still lands on it.
        /// </summary>
        public static bool TryFindProximitySnap(
            IReadOnlyList<PlacedPart> parts, PartMetrics ghost, Vector3 pivot, out SnapHit hit)
        {
            return TryFindProximitySnap(parts, ghost, Quaternion.identity, pivot, out hit);
        }

        /// <summary>
        /// Second snap pass in any rotation: the ghost already stands at a free
        /// point (floating over or next to the stack, possibly tilted) — if its
        /// rotated bottom end passed right over a free part TOP (or its rotated
        /// top end under the part's bottom) and the end centres nearly match in
        /// the plane square to the partner axis, it snaps face to face and takes
        /// the aligned rotation. This guarantees "no need to catch millimeters":
        /// a tank placed with a gap over an engine still lands on it.
        /// </summary>
        public static bool TryFindProximitySnap(
            IReadOnlyList<PlacedPart> parts, PartMetrics ghost, Quaternion ghostRotation,
            Vector3 pivot, out SnapHit hit)
        {
            hit = default;
            bool found = false;
            float bestGap = float.MaxValue;
            Vector3 ghostBottom = pivot + (ghostRotation * new Vector3(0f, ghost.Bottom, 0f));
            Vector3 ghostTop = pivot + (ghostRotation * new Vector3(0f, ghost.Top, 0f));

            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                Vector3 axis = p.Rotation * Vector3.up;

                // Tolerance follows the CONTACTING ends (a cone has different
                // radii): ghost bottom to partner top and ghost top to its bottom.
                if (!p.TopOccupied)
                {
                    float reach = Mathf.Max(0.05f, Mathf.Min(ghost.Radius, p.Metrics.TopRadius) * 0.85f);
                    Vector3 node = NodePoint(p, true);
                    Vector3 d = ghostBottom - node;
                    float gap = Vector3.Dot(d, axis);
                    Vector3 lateral = d - (axis * gap);
                    if (lateral.sqrMagnitude <= reach * reach
                        && gap >= -0.25f && gap <= 1.5f && Mathf.Abs(gap) < Mathf.Abs(bestGap))
                    {
                        bestGap = gap;
                        Quaternion aligned = SnapRotationAligned(ghostRotation, p.Rotation);
                        hit = new SnapHit(i, true,
                            node - (aligned * new Vector3(0f, ghost.Bottom, 0f)), aligned);
                        found = true;
                    }
                }

                if (!p.BottomOccupied)
                {
                    float reach = Mathf.Max(0.05f, Mathf.Min(ghost.TopRadius, p.Metrics.Radius) * 0.85f);
                    Vector3 node = NodePoint(p, false);
                    Vector3 d = node - ghostTop;
                    float gap = Vector3.Dot(d, axis);
                    Vector3 lateral = d - (axis * gap);
                    if (lateral.sqrMagnitude <= reach * reach
                        && gap >= -0.25f && gap <= 1.5f && Mathf.Abs(gap) < Mathf.Abs(bestGap))
                    {
                        bestGap = gap;
                        Quaternion aligned = SnapRotationAligned(ghostRotation, p.Rotation);
                        hit = new SnapHit(i, false,
                            node - (aligned * new Vector3(0f, ghost.Top, 0f)), aligned);
                        found = true;
                    }
                }
            }

            return found;
        }

        // ─── Ray hitting a part (aim-based removal) ──────────────────

        /// <summary>
        /// The center ray is tested first: if it hits a part, the nearest one
        /// exactly at the reticle center is chosen. This keeps the ring probes
        /// from pulling the choice to a neighboring part (e.g. an engine under a
        /// tank), even if several peripheral rays graze its edge. Only when the
        /// center ray misses every part do we choose by majority vote of the
        /// ring probes. votes is a caller buffer (indexed by parts; length ≥
        /// parts.Count): no per-frame allocations. Pure math — visuals need no
        /// colliders, and they don't pollute the placement ray.
        /// </summary>
        public static bool TryRaycastParts(
            IReadOnlyList<PlacedPart> parts, Vector3 rayOrigin,
            IReadOnlyList<Vector3> rayDirections, int[] votes,
            float maxDistance, out int index, out float distance)
        {
            index = -1;
            distance = maxDistance;
            for (int i = 0; i < parts.Count; i++)
            {
                votes[i] = 0;
            }

            // The center ray has priority over the ring periphery. Otherwise,
            // aiming at the tank's lower edge could let several ring rays hit
            // the engine below and win the vote while the reticle looks at the tank.
            if (rayDirections.Count > 0)
            {
                int centerNearest = -1;
                float centerDistance = maxDistance;
                for (int i = 0; i < parts.Count; i++)
                {
                    if (RayPart(parts[i], rayOrigin, rayDirections[0], out float t)
                        && t < centerDistance)
                    {
                        centerDistance = t;
                        centerNearest = i;
                    }
                }

                if (centerNearest >= 0)
                {
                    index = centerNearest;
                    distance = centerDistance;
                    votes[index] = 1;
                    return true;
                }
            }

            // Center ray empty — allow choosing by the reticle ring.
            for (int s = 1; s < rayDirections.Count; s++)
            {
                int nearest = -1;
                float nearestT = maxDistance;
                for (int i = 0; i < parts.Count; i++)
                {
                    if (RayPart(parts[i], rayOrigin, rayDirections[s], out float t)
                        && t < nearestT)
                    {
                        nearestT = t;
                        nearest = i;
                    }
                }

                if (nearest >= 0)
                {
                    votes[nearest]++;
                }
            }

            int bestVotes = 0;
            for (int i = 0; i < parts.Count; i++)
            {
                int v = votes[i];
                if (v == 0)
                {
                    continue;
                }

                bool better;
                if (index < 0 || v > bestVotes)
                {
                    better = true;
                }
                else if (v < bestVotes)
                {
                    better = false;
                }
                else
                {
                    better = MinHitDistance(parts, rayOrigin, rayDirections, i, maxDistance)
                        < MinHitDistance(parts, rayOrigin, rayDirections, index, maxDistance);
                }

                if (better)
                {
                    index = i;
                    bestVotes = v;
                }
            }

            if (index >= 0)
            {
                distance = MinHitDistance(parts, rayOrigin, rayDirections, index, maxDistance);
            }

            return index >= 0;
        }

        /// <summary>Minimum part hit distance over the probes (or maxDistance).</summary>
        private static float MinHitDistance(
            IReadOnlyList<PlacedPart> parts, Vector3 rayOrigin,
            IReadOnlyList<Vector3> rayDirections, int partIndex, float maxDistance)
        {
            PlacedPart p = parts[partIndex];
            float best = maxDistance;
            for (int s = 0; s < rayDirections.Count; s++)
            {
                if (RayPart(p, rayOrigin, rayDirections[s], out float t)
                    && t < best)
                {
                    best = t;
                }
            }

            return best;
        }

        /// <summary>
        /// The nearest visible surface of a placed part. A hull ring is a hollow
        /// tube (open bore); every other part is a solid body of revolution.
        /// </summary>
        private static bool RayPart(
            PlacedPart part, Vector3 rayOrigin, Vector3 rayDirection, out float distance)
        {
            if (part.Kind == PartKind.Shelf)
            {
                return RayShelf(part, rayOrigin, rayDirection, out distance);
            }

            if (part.Kind == PartKind.Floor)
            {
                return RayFloor(part, rayOrigin, rayDirection, out distance);
            }

            if (part.Kind == PartKind.Ladder)
            {
                return RayLadder(part, rayOrigin, rayDirection, out distance);
            }

            if (part.Kind == PartKind.Tv)
            {
                return RayTv(part, rayOrigin, rayDirection, out distance);
            }

            if (part.Kind == PartKind.Joystick)
            {
                return RayJoystick(part, rayOrigin, rayDirection, out distance);
            }

            // Work in the part's own frame so a tilted (pitched) stack part is hit
            // where it is drawn, not where its upright metrics would have been.
            Quaternion inverse = Quaternion.Inverse(part.Rotation);
            Vector3 localOrigin = inverse * (rayOrigin - part.Pivot);
            Vector3 localDirection = inverse * rayDirection;
            Vector3 baseCenter = new Vector3(0f, part.Metrics.Bottom, 0f);
            if (PartCatalog.IsHullRing(part.Kind))
            {
                float inner = Mathf.Max(0.05f,
                    part.Metrics.Radius - PartCatalog.HullRingWallThickness(part.Kind));
                return RayHollowCylinder(localOrigin, localDirection, baseCenter,
                    part.Metrics.Radius, inner, part.Metrics.Height, out distance);
            }

            return RayFrustum(localOrigin, localDirection, baseCenter,
                part.Metrics.Radius, part.Metrics.TopRadius, part.Metrics.Height, out distance);
        }

        /// <summary>
        /// Ray against the M-10 ladder: its bounding box in the part frame, a few
        /// centimetres fat. The rungs are 29 mm thin: a plain mesh test would make
        /// the ladder impossible to aim at for deletion.
        /// </summary>
        private static bool RayLadder(PlacedPart part, Vector3 rayOrigin, Vector3 rayDirection,
            out float distance)
        {
            distance = 0f;
            Quaternion inverse = Quaternion.Inverse(part.Rotation);
            Vector3 o = inverse * (rayOrigin - part.Pivot);
            Vector3 d = inverse * rayDirection;
            float half = LadderMesh.HalfWidth + 0.05f;
            var min = new Vector3(-half, part.Metrics.Bottom - 0.02f, -0.06f);
            var max = new Vector3(half, part.Metrics.Top + 0.02f, LadderMesh.FrontZ + 0.05f);

            float tNear = 0f;
            float tFar = float.MaxValue;
            for (int axis = 0; axis < 3; axis++)
            {
                float origin = axis == 0 ? o.x : (axis == 1 ? o.y : o.z);
                float dir = axis == 0 ? d.x : (axis == 1 ? d.y : d.z);
                float lo = axis == 0 ? min.x : (axis == 1 ? min.y : min.z);
                float hi = axis == 0 ? max.x : (axis == 1 ? max.y : max.z);
                if (Mathf.Abs(dir) < 1e-8f)
                {
                    if (origin < lo || origin > hi)
                    {
                        return false;
                    }

                    continue;
                }

                float t0 = (lo - origin) / dir;
                float t1 = (hi - origin) / dir;
                if (t0 > t1)
                {
                    float swap = t0;
                    t0 = t1;
                    t1 = swap;
                }

                tNear = Mathf.Max(tNear, t0);
                tFar = Mathf.Min(tFar, t1);
                if (tNear > tFar)
                {
                    return false;
                }
            }

            if (tNear < 1e-4f)
            {
                return false;
            }

            distance = tNear;
            return true;
        }

        /// <summary>
        /// Ray against the M-13 joystick stand: its base box (width × height ×
        /// depth) in the part frame, slightly fat so the small stick is easy to
        /// pick for deletion and empty-hand interactions.
        /// </summary>
        private static bool RayJoystick(PlacedPart part, Vector3 rayOrigin, Vector3 rayDirection,
            out float distance)
        {
            distance = 0f;
            Quaternion inverse = Quaternion.Inverse(part.Rotation);
            Vector3 o = inverse * (rayOrigin - part.Pivot);
            Vector3 d = inverse * rayDirection;
            PartCatalog.JoystickTemplate joystick = PartCatalog.Joystick;
            float halfW = ((joystick != null ? joystick.Width : PartCatalog.JoystickFallbackWidth) * 0.5f) + 0.015f;
            float halfD = ((joystick != null ? joystick.Depth : PartCatalog.JoystickFallbackWidth) * 0.5f) + 0.015f;
            var min = new Vector3(-halfW, -0.005f, -halfD);
            var max = new Vector3(halfW, Mathf.Max(0.05f, part.Metrics.Height) + 0.01f, halfD);

            float tNear = 0f;
            float tFar = float.MaxValue;
            for (int axis = 0; axis < 3; axis++)
            {
                float origin = axis == 0 ? o.x : (axis == 1 ? o.y : o.z);
                float dir = axis == 0 ? d.x : (axis == 1 ? d.y : d.z);
                float lo = axis == 0 ? min.x : (axis == 1 ? min.y : min.z);
                float hi = axis == 0 ? max.x : (axis == 1 ? max.y : max.z);
                if (Mathf.Abs(dir) < 1e-8f)
                {
                    if (origin < lo || origin > hi)
                    {
                        return false;
                    }

                    continue;
                }

                float t0 = (lo - origin) / dir;
                float t1 = (hi - origin) / dir;
                if (t0 > t1)
                {
                    float swap = t0;
                    t0 = t1;
                    t1 = swap;
                }

                tNear = Mathf.Max(tNear, t0);
                tFar = Mathf.Min(tFar, t1);
                if (tNear > tFar)
                {
                    return false;
                }
            }

            if (tNear < 1e-4f)
            {
                return false;
            }

            distance = tNear;
            return true;
        }

        /// <summary>
        /// Ray against the M-12 wall television: the curved front/back shell in
        /// the part frame, limited to the panel's arc and height. Without this
        /// the solid body of revolution would block the whole bore and hide the
        /// wall and furniture behind the panel from the aim.
        /// </summary>
        private static bool RayTv(PlacedPart part, Vector3 rayOrigin, Vector3 rayDirection,
            out float distance)
        {
            distance = 0f;
            if (part.Metrics.Radius <= 0.05f)
            {
                return false;
            }

            Quaternion inverse = Quaternion.Inverse(part.Rotation);
            Vector3 o = inverse * (rayOrigin - part.Pivot);
            Vector3 d = inverse * rayDirection;

            float rBack, rEdgeFront, rFace, rScreen;
            TvMesh.Radii(part.Metrics.Radius, out rBack, out rEdgeFront, out rFace, out rScreen);
            float half = TvMesh.HalfAngle(part.Metrics.Radius) + 0.002f;
            float halfH = (TvMesh.Height * 0.5f) + 0.002f;
            float a = (d.x * d.x) + (d.z * d.z);
            if (a < 1e-10f)
            {
                return false;
            }

            float b = 2f * ((o.x * d.x) + (o.z * d.z));
            float best = float.MaxValue;
            for (int side = 0; side < 2; side++)
            {
                float r = side == 0 ? rFace : rBack;
                float c = (o.x * o.x) + (o.z * o.z) - (r * r);
                float disc = (b * b) - (4f * a * c);
                if (disc < 0f)
                {
                    continue;
                }

                float root = Mathf.Sqrt(disc);
                for (int k = 0; k < 2; k++)
                {
                    float t = (k == 0 ? -b - root : -b + root) / (2f * a);
                    if (t < 1e-4f || t >= best)
                    {
                        continue;
                    }

                    float y = o.y + (d.y * t);
                    if (y < -halfH || y > halfH)
                    {
                        continue;
                    }

                    float x = o.x + (d.x * t);
                    float z = o.z + (d.z * t);
                    float phi = Mathf.Atan2(z, x);
                    if (phi >= -half && phi <= half)
                    {
                        best = t;
                    }
                }
            }

            if (best == float.MaxValue)
            {
                return false;
            }

            distance = best;
            return true;
        }

        /// <summary>
        /// Ray against the M-06 deck: the top or bottom plane, limited to the
        /// annular sector. Without this a shelf would be picked as a solid disc
        /// of its bore radius and would block the aim at everything inside the ring.
        /// </summary>
        internal static bool RayShelf(PlacedPart part, Vector3 rayOrigin, Vector3 rayDirection, out float distance)
        {
            distance = 0f;
            if (part.ShelfArc <= 0.001f || part.Metrics.Radius <= 0.05f)
            {
                return false;
            }

            float top = part.Pivot.y;
            float bottom = top - part.Metrics.Height;
            float outer = part.Metrics.Radius;
            float inner = Mathf.Max(0.02f, outer - part.ShelfDepth);
            float half = Mathf.Clamp(part.ShelfArc / (2f * outer), 0f, Mathf.PI);
            float best = float.MaxValue;

            for (int plane = 0; plane < 2; plane++)
            {
                float y = plane == 0 ? top : bottom;
                if (Mathf.Abs(rayDirection.y) < 1e-6f)
                {
                    continue;
                }

                float t = (y - rayOrigin.y) / rayDirection.y;
                if (t < 1e-4f || t >= best)
                {
                    continue;
                }

                Vector3 p = rayOrigin + (rayDirection * t);
                float dx = p.x - part.Pivot.x;
                float dz = p.z - part.Pivot.z;
                float r = Mathf.Sqrt((dx * dx) + (dz * dz));
                if (r < inner || r > outer)
                {
                    continue;
                }

                float a = Mathf.Atan2(dz, dx) * Mathf.Rad2Deg;
                if (Mathf.Abs(Mathf.DeltaAngle(a, part.ShelfAngle * Mathf.Rad2Deg)) <= half * Mathf.Rad2Deg)
                {
                    best = t;
                }
            }

            if (best == float.MaxValue)
            {
                return false;
            }

            distance = best;
            return true;
        }

        /// <summary>
        /// Ray against the M-07 floor: the top or bottom plane of the disc, with
        /// the keyhole hatch removed. Without the cut test a floor would be a
        /// solid lid and would hide everything below it from the aim.
        /// </summary>
        internal static bool RayFloor(PlacedPart part, Vector3 rayOrigin, Vector3 rayDirection,
            out float distance)
        {
            distance = 0f;
            if (part.Metrics.Radius <= 0.05f)
            {
                return false;
            }

            float top = part.Pivot.y;
            float bottom = top - part.Metrics.Height;
            float radius = part.Metrics.Radius;
            float hole = Mathf.Max(0.01f, part.FloorHole);
            float center = Mathf.Max(0.02f, radius - (FloorMesh.SlotReach * hole));
            float best = float.MaxValue;

            for (int plane = 0; plane < 2; plane++)
            {
                float y = plane == 0 ? top : bottom;
                if (Mathf.Abs(rayDirection.y) < 1e-6f)
                {
                    continue;
                }

                float t = (y - rayOrigin.y) / rayDirection.y;
                if (t < 1e-4f || t >= best)
                {
                    continue;
                }

                Vector3 p = rayOrigin + (rayDirection * t);
                Vector3 local = Quaternion.Inverse(part.Rotation) * (p - part.Pivot);
                float r = Mathf.Sqrt((local.x * local.x) + (local.z * local.z));
                if (r > radius)
                {
                    continue;
                }

                bool inSlot = local.x >= center && Mathf.Abs(local.z) <= hole;
                float dx = local.x - center;
                bool inHead = ((dx * dx) + (local.z * local.z)) <= (hole * hole);
                if (inSlot || inHead)
                {
                    continue;
                }

                best = t;
            }

            if (best == float.MaxValue)
            {
                return false;
            }

            distance = best;
            return true;
        }

        /// <summary>
        /// Ray intersection with a vertical body of revolution: side (truncated
        /// cone; equal radii — cylinder) + flat end caps. The quadratic equation
        /// comes from substituting the generatrix r(y) = r0 + k·y into x² + z² = r(y)².
        /// </summary>
        public static bool RayFrustum(
            Vector3 rayOrigin, Vector3 rayDirection,
            Vector3 baseCenter, float bottomRadius, float topRadius, float height,
            out float distance)
        {
            distance = 0f;
            float safeHeight = Mathf.Max(height, 1e-6f);
            float k = (topRadius - bottomRadius) / safeHeight;
            float ox = rayOrigin.x - baseCenter.x;
            float oz = rayOrigin.z - baseCenter.z;
            float oy = rayOrigin.y - baseCenter.y;
            float m = bottomRadius + (k * oy);          // radius at the ray's start height
            float dx = rayDirection.x;
            float dy = rayDirection.y;
            float dz = rayDirection.z;

            float a = (dx * dx) + (dz * dz) - (k * k * dy * dy);
            float b = 2f * (((ox * dx) + (oz * dz)) - (m * k * dy));
            float c = (ox * ox) + (oz * oz) - (m * m);

            float best = -1f;
            const float eps = 1e-8f;

            // Side: quadratic equation (degenerates to linear when the ray is
            // parallel to the cone's generatrix).
            if (Mathf.Abs(a) > eps)
            {
                float disc = (b * b) - (4f * a * c);
                if (disc >= 0f)
                {
                    float sq = Mathf.Sqrt(disc);
                    float t0 = (-b - sq) / (2f * a);
                    float t1 = (-b + sq) / (2f * a);
                    for (int i = 0; i < 2; i++)
                    {
                        float t = i == 0 ? t0 : t1;
                        if (t < 0f)
                        {
                            continue;
                        }

                        float y = oy + (dy * t);
                        if (y >= 0f && y <= height && (best < 0f || t < best))
                        {
                            best = t;
                        }
                    }
                }
            }
            else if (Mathf.Abs(b) > eps)
            {
                float t = -c / b;
                float y = oy + (dy * t);
                if (t >= 0f && y >= 0f && y <= height)
                {
                    best = t;
                }
            }

            // End caps: needed to look at the part from above/below.
            if (Mathf.Abs(dy) > 1e-6f)
            {
                for (int cap = 0; cap < 2; cap++)
                {
                    float capY = baseCenter.y + (cap == 0 ? 0f : height);
                    float t = (capY - rayOrigin.y) / dy;
                    if (t < 0f)
                    {
                        continue;
                    }

                    float x = rayOrigin.x + (dx * t) - baseCenter.x;
                    float z = rayOrigin.z + (dz * t) - baseCenter.z;
                    float radius = cap == 0 ? bottomRadius : topRadius;
                    if ((x * x) + (z * z) <= radius * radius && (best < 0f || t < best))
                    {
                        best = t;
                    }
                }
            }

            if (best < 0f)
            {
                return false;
            }

            distance = best;
            return true;
        }

        /// <summary>
        /// Ray intersection with the visible surface of a hollow cylinder: the outer
        /// skin, the inner wall (bore) or the annular lip of an end, whichever comes
        /// first. <see cref="RayFrustum"/> treats a hull ring as a solid body and
        /// seals its bore: from inside a ring stack the first hit is the far outer
        /// wall of the ring whose vertical span contains the eye, so sealing picked
        /// the ring at the camera's height instead of the one under the crosshair.
        /// A hull ring is a thin-walled tube — nothing exists across its opening.
        /// </summary>
        public static bool RayHollowCylinder(
            Vector3 rayOrigin, Vector3 rayDirection,
            Vector3 baseCenter, float outerRadius, float innerRadius, float height,
            out float distance)
        {
            distance = 0f;
            float h = Mathf.Max(height, 1e-6f);
            float rOut = Mathf.Max(outerRadius, 1e-6f);
            float rIn = Mathf.Clamp(innerRadius, 0f, rOut - 1e-5f);

            float ox = rayOrigin.x - baseCenter.x;
            float oy = rayOrigin.y - baseCenter.y;
            float oz = rayOrigin.z - baseCenter.z;
            float dx = rayDirection.x;
            float dy = rayDirection.y;
            float dz = rayDirection.z;

            float a = (dx * dx) + (dz * dz);
            float b = 2f * ((ox * dx) + (oz * dz));
            float cOut = (ox * ox) + (oz * oz) - (rOut * rOut);
            float cIn = (ox * ox) + (oz * oz) - (rIn * rIn);
            float best = float.MaxValue;

            // Walls: the outer skin and the liner are both real surfaces. From
            // outside the near outer wall wins; from inside the bore the inner wall.
            if (a > 1e-10f)
            {
                for (int side = 0; side < 2; side++)
                {
                    if (side == 1 && rIn <= 1e-4f)
                    {
                        continue;               // solid: no bore surface
                    }

                    float disc = (b * b) - (4f * a * (side == 0 ? cOut : cIn));
                    if (disc < 0f)
                    {
                        continue;
                    }

                    float sq = Mathf.Sqrt(disc);
                    float t0 = (-b - sq) / (2f * a);
                    float t1 = (-b + sq) / (2f * a);
                    for (int i = 0; i < 2; i++)
                    {
                        float t = i == 0 ? t0 : t1;
                        if (t < 1e-4f || t >= best)
                        {
                            continue;
                        }

                        float y = oy + (dy * t);
                        if (y >= 0f && y <= h)
                        {
                            best = t;
                        }
                    }
                }
            }

            // End lips: an annulus between the liner and the outer skin. The bore
            // itself is open — the first visible surface there is the inner wall.
            if (Mathf.Abs(dy) > 1e-6f)
            {
                for (int cap = 0; cap < 2; cap++)
                {
                    float t = ((cap == 0 ? 0f : h) - oy) / dy;
                    if (t < 1e-4f || t >= best)
                    {
                        continue;
                    }

                    float x = ox + (dx * t);
                    float z = oz + (dz * t);
                    float rho2 = (x * x) + (z * z);
                    if (rho2 >= rIn * rIn && rho2 <= rOut * rOut)
                    {
                        best = t;
                    }
                }
            }

            if (best == float.MaxValue)
            {
                return false;
            }

            distance = best;
            return true;
        }

        // ─── Assembly for physics ───────────────────────────────────────────────

        /// <summary>Lowest site Y of a placed part (a tilted stack part reaches below its pivot).</summary>
        public static float PartMinY(PlacedPart part)
        {
            return part.Radial
                ? part.Pivot.y + part.Metrics.Bottom
                : part.Pivot.y + RotatedLocalMinY(part.Metrics, part.Rotation);
        }

        /// <summary>Highest site Y of a placed part.</summary>
        public static float PartMaxY(PlacedPart part)
        {
            return part.Radial
                ? part.Pivot.y + part.Metrics.Top
                : part.Pivot.y + RotatedLocalMaxY(part.Metrics, part.Rotation);
        }

        /// <summary>Lowest point of the assembly (bottom of the lowest part), site axes.</summary>
        public static Vector3 VesselBottom(IReadOnlyList<PlacedPart> parts)
        {
            Vector3 best = Vector3.zero;
            bool has = false;
            for (int i = 0; i < parts.Count; i++)
            {
                // A ladder hangs on the hull: it must not move the assembly bottom.
                if (parts[i].Kind == PartKind.Ladder)
                {
                    continue;
                }

                Vector3 pivot = parts[i].Pivot;
                float bottom = PartMinY(parts[i]);
                if (!has || bottom < best.y)
                {
                    best = new Vector3(pivot.x, bottom, pivot.z);
                    has = true;
                }
            }

            return best;
        }

        /// <summary>Total assembly mass, kg.</summary>
        public static double TotalMass(IReadOnlyList<PlacedPart> parts)
        {
            double mass = 0d;
            for (int i = 0; i < parts.Count; i++)
            {
                mass += parts[i].Metrics.MassKg;
            }

            return mass;
        }

        /// <summary>
        /// Dry assembly mass for ThrustSource: only the propellant that burns at
        /// the engine's O/F ratio (BipropellantMix) is subtracted from the total.
        /// Propellant burns in pairs (oxidizer + fuel), so an excess of one
        /// component without the other is dead weight: it stays in the mass after
        /// burnout and must not be subtracted. If tanks are filled unevenly, the
        /// excess is not subtracted either.
        /// </summary>
        public static double EffectiveDryMass(IReadOnlyList<PlacedPart> parts, BipropellantMix mix)
        {
            double total = 0d;
            double oxidizer = 0d;
            double fuel = 0d;
            for (int i = 0; i < parts.Count; i++)
            {
                PartMetrics m = parts[i].Metrics;
                total += m.MassKg;
                if (m.Load == null)
                {
                    continue;
                }

                for (int c = 0; c < m.Load.Count; c++)
                {
                    Propellant p = m.Load.Component(c);
                    double kg = m.Load.ComponentMassKg(c, m.VolumeM3, 1d);
                    if (p == mix.Oxidizer)
                    {
                        oxidizer += kg;
                    }
                    else if (p == mix.Fuel)
                    {
                        fuel += kg;
                    }
                }
            }

            return total - mix.BurnableMassKg(oxidizer, fuel);
        }

        /// <summary>
        /// Draft → PartDefinition[] for VesselStep/contact zone: Offset is the
        /// part center from the assembly BOTTOM (vessel space: y is site up),
        /// ParentIndex from snapping. Shape is a body of revolution: a cylinder,
        /// or a truncated cone for the adapter tank (Dimensions.z — top radius).
        /// Radial parts (RCS blocks) are boxes with the part rotation; their body
        /// is centred on PhysicsCenterLocal, not on the hull contact pivot. Offset is
        /// the BODY centre: the part pivot plus the metrics centre (the pivot is the
        /// part bottom for tanks, engines and the capsule) and PhysicsCenterLocal.
        /// </summary>
        public static PartDefinition[] ToPartDefinitions(IReadOnlyList<PlacedPart> parts)
        {
            if (parts == null || parts.Count == 0)
            {
                return null;
            }

            Vector3 bottom = VesselBottom(parts);
            var defs = new PartDefinition[parts.Count];
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                bool shelf = p.Kind == PartKind.Shelf;
                bool floor = p.Kind == PartKind.Floor;
                bool ladder = p.Kind == PartKind.Ladder;
                bool tv = p.Kind == PartKind.Tv;
                bool flat = shelf || floor || ladder || tv;
                bool box = p.Kind == PartKind.RcsBlock;
                bool chair = p.Kind == PartKind.Chair;
                bool joystick = p.Kind == PartKind.Joystick;
                Vector3 localCenter = new Vector3(0f, p.Metrics.Center, 0f) + p.PhysicsCenterLocal;
                if (chair && PartCatalog.Chair != null)
                {
                    // The chair's measured bounds sit slightly behind the pivot
                    // (the backrest leans out), and that is its real mass centre.
                    localCenter.z += PartCatalog.Chair.CenterZ;
                }
                else if (joystick && PartCatalog.Joystick != null)
                {
                    localCenter.z += PartCatalog.Joystick.CenterZ;
                }

                Vector3 center = p.Pivot + p.Rotation * localCenter;
                float centerY = center.y - bottom.y;
                Vector3 localBottom = p.Rotation * new Vector3(0f, p.Metrics.Bottom, 0f);
                float bottomY = p.Pivot.y + localBottom.y - bottom.y;
                bool frustum = !box && !flat && !chair && !joystick && p.Metrics.TopRadius > 0.01f
                    && Mathf.Abs(p.Metrics.TopRadius - p.Metrics.Radius) > 1e-3f;

                PartShape shape;
                Vector3 dimensions;
                if (chair)
                {
                    // Furniture: one box of the measured footprint and height.
                    // Unlike the shelf it does not wall off a cabin — it is a
                    // small obstacle, so the contact zone really builds it.
                    PartCatalog.ChairTemplate template = PartCatalog.Chair;
                    shape = PartShape.Box;
                    dimensions = template != null
                        ? new Vector3(template.Width, template.Metrics.Height, template.Depth)
                        : new Vector3(p.Metrics.Radius * 2f, p.Metrics.Height, p.Metrics.Radius * 2f);
                }
                else if (joystick)
                {
                    // A small solid control stand: the contact zone gets the real
                    // base box, so the pilot's feet/body meet it in the cabin.
                    PartCatalog.JoystickTemplate template = PartCatalog.Joystick;
                    shape = PartShape.Box;
                    dimensions = template != null
                        ? new Vector3(template.Width, template.Metrics.Height, template.Depth)
                        : new Vector3(p.Metrics.Radius * 2f, p.Metrics.Height, p.Metrics.Radius * 2f);
                }
                else if (ladder)
                {
                    // A thin frame: the inertia is a box of its bounds (rails + standoff).
                    // The contact zone builds no collider (InertiaOnly): the exact rail
                    // boxes on the visual are what the player meets.
                    shape = PartShape.Box;
                    dimensions = new Vector3(2f * LadderMesh.HalfWidth, p.Metrics.Height,
                        LadderMesh.FrontZ);
                }
                else if (tv)
                {
                    // A thin curved panel against the ring wall. Its inertia is a
                    // box of the housing thickness, height and chord; the contact
                    // zone builds no collider (InertiaOnly) — the chord boxes on
                    // the visual are what the player meets, and a solid body would
                    // wall off the bore.
                    float r = Mathf.Max(TvMesh.MinBoreRadius, p.Metrics.Radius);
                    float half = TvMesh.HalfAngle(r);
                    float rMid = PartCatalog.TvMeshCenterRadius(r);
                    float chord = 2f * rMid * Mathf.Sin(Mathf.Clamp(half, 0.02f, Mathf.PI * 0.5f));
                    shape = PartShape.Box;
                    dimensions = new Vector3(TvMesh.Depth + 0.01f, TvMesh.Height,
                        Mathf.Max(0.1f, chord));
                }
                else if (floor)
                {
                    // A full disc with a hatch: the inertia is a cylinder of the
                    // bore radius. The contact zone builds no collider (InertiaOnly),
                    // because a solid disc would seal the hatch and the bore.
                    shape = PartShape.Cylinder;
                    dimensions = new Vector3(Mathf.Max(0.1f, p.Metrics.Radius),
                        p.Metrics.Height, 0f);
                }
                else if (shelf)
                {
                    // The deck is a flat sector. Its inertia is carried by a box
                    // of the sector's bounds (a cylinder for a complete ring); the
                    // contact zone builds no collider for it — the exact chord
                    // boxes on the visual are the player's floor. InertiaOnly.
                    float radius = Mathf.Max(0.1f, p.Metrics.Radius);
                    float angle = Mathf.Clamp(p.ShelfArc / radius, 0.02f, Mathf.PI * 2f);
                    if (angle >= (Mathf.PI * 2f) - 1e-3f)
                    {
                        shape = PartShape.Cylinder;
                        dimensions = new Vector3(radius, p.Metrics.Height, 0f);
                    }
                    else
                    {
                        shape = PartShape.Box;
                        dimensions = new Vector3(
                            Mathf.Max(0.05f, p.ShelfDepth),
                            p.Metrics.Height,
                            Mathf.Max(0.05f, 2f * radius * Mathf.Sin(angle * 0.5f)));
                    }
                }
                else
                {
                    shape = box ? PartShape.Box : (frustum ? PartShape.Frustum : PartShape.Cylinder);
                    dimensions = box
                        ? RcsBlockPlacement.BodySize
                        : (frustum
                            ? new Vector3(p.Metrics.Radius, p.Metrics.Height, p.Metrics.TopRadius)
                            : new Vector3(p.Metrics.Radius, p.Metrics.Height, 0f));
                }

                defs[i] = new PartDefinition
                {
                    Name = PartCatalog.DisplayName(p.Kind, p.EngineSpec),
                    MassKg = p.Metrics.MassKg,
                    JointStrengthNewtons = p.Metrics.JointStrengthNewtons,
                    BreakTorqueNm = p.Metrics.BreakTorqueNm,
                    Offset = new Vector3(center.x - bottom.x, centerY, center.z - bottom.z),
                    Shape = shape,
                    Dimensions = dimensions,
                    Orientation = new Vector4(
                        p.Rotation.x, p.Rotation.y, p.Rotation.z, p.Rotation.w),
                    ParentIndex = p.ParentIndex,
                    JointAnchor = new Vector3(0f, bottomY - centerY, 0f),
                    EngineOffset = new Vector3(0f, bottomY - centerY, 0f),
                    PlayerPassthrough = p.Kind == PartKind.Capsule || PartCatalog.IsHullRing(p.Kind) || flat,
                    IsCrewCapsule = p.Kind == PartKind.Capsule,
                    InertiaOnly = flat,
                };
            }

            return defs;
        }
    }
}
