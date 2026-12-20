using System.Collections.Generic;
using Galilego.Spacecraft;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// What the first click of a ladder resolved to: the surface it stands on and
    /// where the landing is. Everything the drag needs later (how far down the
    /// ladder may go, where the hatch is) derives from this.
    /// </summary>
    public readonly struct LadderMountInfo
    {
        public readonly LadderMount Mode;

        /// <summary>The part that was clicked (the ladder's parent): tank, ring or shelf.</summary>
        public readonly int HostIndex;

        /// <summary>Axis of the cylinder the ladder stands on (site axes, X/Z).</summary>
        public readonly float AxisX;

        public readonly float AxisZ;

        /// <summary>Radius of the wall contact line from the axis, m.</summary>
        public readonly float Radius;

        /// <summary>
        /// Radius of the part chain the ladder runs along: the outer skin for an
        /// exterior ladder, the ring BORE for an interior one and for a deck edge
        /// (the rim of the hole is smaller than the bore it hangs in).
        /// </summary>
        public readonly float HostRadius;

        /// <summary>Direction from the axis to the contact point, radians (atan2(z, x)).</summary>
        public readonly float Angle;

        /// <summary>Landing level — the floor the climber steps onto, m (site Y).</summary>
        public readonly float TopY;

        /// <summary>Lowest foot level the part chain allows, m (site Y).</summary>
        public readonly float BottomLimit;

        /// <summary>The shelf the ladder hangs from (DeckEdge), otherwise -1.</summary>
        public readonly int DeckIndex;

        public LadderMountInfo(LadderMount mode, int hostIndex, float axisX, float axisZ, float radius,
            float hostRadius, float angle, float topY, float bottomLimit, int deckIndex)
        {
            Mode = mode;
            HostIndex = hostIndex;
            AxisX = axisX;
            AxisZ = axisZ;
            Radius = radius;
            HostRadius = hostRadius;
            Angle = angle;
            TopY = topY;
            BottomLimit = bottomLimit;
            DeckIndex = deckIndex;
        }

        public LadderMountInfo With(float angle, float topY, float bottomLimit)
        {
            return new LadderMountInfo(Mode, HostIndex, AxisX, AxisZ, Radius, HostRadius,
                angle, topY, bottomLimit, DeckIndex);
        }

        /// <summary>Unit vector from the axis toward the wall contact point.</summary>
        public Vector3 WallDirection
        {
            get { return new Vector3(Mathf.Cos(Angle), 0f, Mathf.Sin(Angle)); }
        }

        /// <summary>Unit vector from the wall toward the climber (the part's local +Z).</summary>
        public Vector3 ClimberDirection
        {
            get { return Mode == LadderMount.Exterior ? WallDirection : -WallDirection; }
        }

        /// <summary>Part pivot: the wall contact line at landing level.</summary>
        public Vector3 Pivot
        {
            get
            {
                Vector3 w = WallDirection;
                return new Vector3(AxisX + (w.x * Radius), TopY, AxisZ + (w.z * Radius));
            }
        }

        public Quaternion Rotation
        {
            get { return Quaternion.LookRotation(ClimberDirection, Vector3.up); }
        }
    }

    /// <summary>
    /// Placement rules of the M-10 ladder, free of any scene state: they read the
    /// placed parts and return decisions, so they can be tested without Unity.
    ///
    /// A ladder stands on a CYLINDER: the outer skin of a hull ring, separator or
    /// cylindrical tank, the bore of a hull ring, or the rim of an M-06 deck hole.
    /// Along its length it may cross from one part to the next as long as they
    /// share the axis and the radius (ring → separator → tank …); a cone, an
    /// engine, the capsule, a fairing or an RCS block ends the chain.
    /// </summary>
    public static class LadderRules
    {
        /// <summary>Smallest wall radius a ladder is bolted to, m (its plates are flat).</summary>
        public const float MinWallRadius = 0.60f;

        /// <summary>A landing within this distance of a deck top snaps onto it, m.</summary>
        public const float DeckSnap = 0.30f;

        /// <summary>The foot within this distance of a floor snaps onto it, m.</summary>
        public const float FootSnap = 0.25f;

        /// <summary>The ladder turns onto a floor hatch within this angle, radians.</summary>
        public const float HatchSnap = 0.45f;

        private const float AxisTolerance = 0.03f;
        private const float ChainGap = 0.03f;
        private const float HitTolerance = 0.05f;

        /// <summary>
        /// A height on the build lattice, anchored to the wall chain's bottom (the
        /// part node the ladder stands against), exactly like every other size in
        /// the builder: 0 is the chain bottom, 1 cell is 0.1 m above it.
        /// </summary>
        private static float GridAround(float origin, float y)
        {
            return origin + (Mathf.Round((y - origin) / BuildGrid.Step) * BuildGrid.Step);
        }

        // ─── Resolving the first click ──────────────────────────────────────

        /// <summary>
        /// Resolve the part and the point under the aim into a mount. Returns
        /// false with a reason for every surface a ladder cannot stand on.
        /// </summary>
        public static bool TryClassify(IReadOnlyList<PlacedPart> parts, int index, Vector3 hit,
            out LadderMountInfo mount, out string reason)
        {
            mount = default;
            reason = null;
            if (index < 0 || index >= parts.Count)
            {
                reason = "прицельтесь в стенку кольца, бака или кромку полки";
                return false;
            }

            PlacedPart p = parts[index];
            float dx = hit.x - p.Pivot.x;
            float dz = hit.z - p.Pivot.z;
            float rho = Mathf.Sqrt((dx * dx) + (dz * dz));
            float angle = Mathf.Atan2(dz, dx);
            float y0 = p.Pivot.y + p.Metrics.Bottom;
            float y1 = p.Pivot.y + p.Metrics.Top;

            switch (p.Kind)
            {
                case PartKind.HullRing:
                case PartKind.HullRingWindow:
                {
                    float outer = p.Metrics.Radius;
                    float inner = Mathf.Max(0.05f, outer - PartCatalog.HullRingWallThickness(p.Kind));
                    if (Mathf.Abs(rho - outer) <= HitTolerance)
                    {
                        return Finish(parts, LadderMount.Exterior, index, p, outer, outer, angle, hit.y,
                            -1, out mount, out reason);
                    }

                    if (Mathf.Abs(rho - inner) <= HitTolerance)
                    {
                        return Finish(parts, LadderMount.Interior, index, p, inner, inner, angle, hit.y,
                            -1, out mount, out reason);
                    }

                    reason = "прицельтесь в стенку кольца, а не в торец";
                    return false;
                }

                case PartKind.FuelTank:
                    if (Mathf.Abs(p.Metrics.TopRadius - p.Metrics.Radius) > 0.002f)
                    {
                        reason = "конический бак: лестница ставится только на цилиндр";
                        return false;
                    }

                    if (Mathf.Abs(rho - p.Metrics.Radius) > HitTolerance || hit.y < y0 + 0.01f || hit.y > y1 - 0.01f)
                    {
                        reason = "прицельтесь в боковую стенку бака";
                        return false;
                    }

                    return Finish(parts, LadderMount.Exterior, index, p, p.Metrics.Radius, p.Metrics.Radius,
                        angle, hit.y, -1, out mount, out reason);

                case PartKind.Separator:
                    if (Mathf.Abs(rho - p.Metrics.Radius) > HitTolerance)
                    {
                        reason = "прицельтесь в боковую стенку отделителя";
                        return false;
                    }

                    return Finish(parts, LadderMount.Exterior, index, p, p.Metrics.Radius, p.Metrics.Radius,
                        angle, hit.y, -1, out mount, out reason);

                case PartKind.Shelf:
                    return ClassifyShelf(parts, index, p, hit, out mount, out reason);

                case PartKind.Floor:
                    reason = "на пол лестницу не ставят: прицельтесь в стенку кольца";
                    return false;

                case PartKind.Engine:
                    reason = "на двигатель лестницу не поставить: слишком сложная форма";
                    return false;

                case PartKind.Capsule:
                    reason = "на капсулу лестницу не поставить: слишком сложная форма";
                    return false;

                case PartKind.Fairing:
                    reason = "на обтекатель лестницу не поставить";
                    return false;

                case PartKind.RcsBlock:
                    reason = "на блок РСУ лестницу не поставить";
                    return false;

                case PartKind.HullCap:
                case PartKind.Porthole:
                    reason = "на крышку лестницу не поставить: прицельтесь в стенку";
                    return false;

                case PartKind.Chair:
                    reason = "на кресло лестницу не поставить: прицельтесь в стенку кольца";
                    return false;

                case PartKind.Ladder:
                    reason = "на лестницу не поставить: прицельтесь в стенку рядом";
                    return false;

                default:
                    reason = "на эту деталь лестницу не поставить";
                    return false;
            }
        }

        private static bool ClassifyShelf(IReadOnlyList<PlacedPart> parts, int index, PlacedPart shelf,
            Vector3 hit, out LadderMountInfo mount, out string reason)
        {
            mount = default;
            reason = null;
            float outer = shelf.Metrics.Radius;
            float rim = Mathf.Max(0.05f, outer - shelf.ShelfDepth);
            float dx = hit.x - shelf.Pivot.x;
            float dz = hit.z - shelf.Pivot.z;
            float angle = Mathf.Atan2(dz, dx);

            if (rim < 0.5f - 0.001f)
            {
                reason = "дыра полки уже Ø 1 м: лестнице там не встать";
                return false;
            }

            // The ladder is 0.62 m wide: on a short arc it must fit inside it.
            float half = Mathf.Clamp(shelf.ShelfArc / (2f * outer), 0f, Mathf.PI);
            bool fullRing = half >= Mathf.PI - 1e-3f;
            if (!fullRing)
            {
                float need = Mathf.Asin(Mathf.Clamp01((LadderMesh.HalfWidth + 0.04f) / rim));
                float delta = Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg,
                    shelf.ShelfAngle * Mathf.Rad2Deg)) * Mathf.Deg2Rad;
                if (delta > half - need)
                {
                    reason = "лестница шире этого края полки";
                    return false;
                }
            }

            // The shelf's own ring supplies the bore the ladder hangs in.
            return Finish(parts, LadderMount.DeckEdge, index, shelf, rim, outer, angle, shelf.Pivot.y,
                index, out mount, out reason);
        }

        private static bool Finish(IReadOnlyList<PlacedPart> parts, LadderMount mode, int host, PlacedPart p,
            float radius, float hostRadius, float angle, float topY, int deck,
            out LadderMountInfo mount, out string reason)
        {
            mount = default;
            reason = null;
            if (radius < MinWallRadius - 0.001f && mode != LadderMount.DeckEdge)
            {
                reason = "радиус меньше " + MinWallRadius.ToString("F1") + " м: лестница не встанет ровно";
                return false;
            }

            var probe = new LadderMountInfo(mode, host, p.Pivot.x, p.Pivot.z, radius, hostRadius, angle,
                topY, topY, deck);
            if (!Chain(parts, probe, out float bottom, out float top))
            {
                reason = "лестница ставится на кольца, баки и отделители одного радиуса";
                return false;
            }

            if (mode != LadderMount.DeckEdge)
            {
                // The bolts need wall under the plates.
                topY = Mathf.Min(topY, top);
                topY = SnapLanding(parts, probe, topY);
                topY = Mathf.Min(topY, top);
            }

            if (topY - bottom < LadderMesh.MinBelow)
            {
                reason = "ниже этой точки нет места для лестницы";
                return false;
            }

            mount = new LadderMountInfo(mode, host, p.Pivot.x, p.Pivot.z, radius, hostRadius, angle,
                topY, bottom, deck);
            float angleSnapped = mode == LadderMount.Exterior ? angle : SnapAngleToHatch(parts, mount);
            mount = mount.With(angleSnapped, topY, bottom);
            return true;
        }

        // ─── Part chain ─────────────────────────────────────────────────────

        private static bool AxisMatches(PlacedPart p, LadderMountInfo m)
        {
            return Mathf.Abs(p.Pivot.x - m.AxisX) < AxisTolerance
                && Mathf.Abs(p.Pivot.z - m.AxisZ) < AxisTolerance;
        }

        /// <summary>Whether the part is wall the ladder can be bolted to (same axis, same radius, a cylinder).</summary>
        private static bool IsHost(PlacedPart p, LadderMountInfo m)
        {
            if (p.Radial || p.Kind == PartKind.Ladder || !AxisMatches(p, m))
            {
                return false;
            }

            if (m.Mode == LadderMount.Exterior)
            {
                bool kind = p.Kind == PartKind.FuelTank || p.Kind == PartKind.Separator
                    || PartCatalog.IsHullRing(p.Kind);
                return kind
                    && Mathf.Abs(p.Metrics.TopRadius - p.Metrics.Radius) < 0.002f
                    && Mathf.Abs(p.Metrics.Radius - m.HostRadius) < 0.02f;
            }

            if (!PartCatalog.IsHullRing(p.Kind))
            {
                return false;
            }

            float bore = p.Metrics.Radius - PartCatalog.HullRingWallThickness(p.Kind);
            return Mathf.Abs(bore - m.HostRadius) < 0.02f;
        }

        /// <summary>
        /// The unbroken run of wall around the landing level: from the lowest to
        /// the highest part that is contiguous with the one holding the landing.
        /// </summary>
        public static bool Chain(IReadOnlyList<PlacedPart> parts, LadderMountInfo m,
            out float bottom, out float top)
        {
            bottom = 0f;
            top = 0f;
            bool found = false;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (!IsHost(p, m))
                {
                    continue;
                }

                float y0 = p.Pivot.y + p.Metrics.Bottom;
                float y1 = p.Pivot.y + p.Metrics.Top;
                if (m.TopY >= y0 - ChainGap && m.TopY <= y1 + ChainGap)
                {
                    bottom = y0;
                    top = y1;
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                return false;
            }

            bool grown = true;
            for (int pass = 0; grown && pass <= parts.Count; pass++)
            {
                grown = false;
                for (int i = 0; i < parts.Count; i++)
                {
                    PlacedPart p = parts[i];
                    if (!IsHost(p, m))
                    {
                        continue;
                    }

                    float y0 = p.Pivot.y + p.Metrics.Bottom;
                    float y1 = p.Pivot.y + p.Metrics.Top;
                    if (y1 >= bottom - ChainGap && y0 < bottom - 1e-4f)
                    {
                        bottom = y0;
                        grown = true;
                    }

                    if (y0 <= top + ChainGap && y1 > top + 1e-4f)
                    {
                        top = y1;
                        grown = true;
                    }
                }
            }

            return true;
        }

        // ─── Snapping ───────────────────────────────────────────────────────

        private static bool IsDeck(PlacedPart p)
        {
            return p.Kind == PartKind.Floor || p.Kind == PartKind.Shelf;
        }

        /// <summary>Landing height: onto a deck top of the same ring when one is near, else the build lattice.</summary>
        public static float SnapLanding(IReadOnlyList<PlacedPart> parts, LadderMountInfo m, float y)
        {
            if (m.Mode == LadderMount.Exterior)
            {
                return GridAround(m.BottomLimit, y);
            }

            float best = float.MaxValue;
            float bestY = y;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (!IsDeck(p) || !AxisMatches(p, m))
                {
                    continue;
                }

                float d = Mathf.Abs(p.Pivot.y - y);
                if (d < DeckSnap && d < best)
                {
                    best = d;
                    bestY = p.Pivot.y;
                }
            }

            return best < float.MaxValue ? bestY : GridAround(m.BottomLimit, y);
        }

        /// <summary>
        /// Turn the ladder onto the keyhole of the M-07 floor at its landing, so
        /// that the rails pass through the hatch dead centre.
        /// </summary>
        public static float SnapAngleToHatch(IReadOnlyList<PlacedPart> parts, LadderMountInfo m)
        {
            float best = HatchSnap;
            float angle = m.Angle;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (p.Kind != PartKind.Floor || !AxisMatches(p, m)
                    || Mathf.Abs(p.Pivot.y - m.TopY) > 0.06f)
                {
                    continue;
                }

                float delta = Mathf.DeltaAngle(m.Angle * Mathf.Rad2Deg, p.FloorAngle * Mathf.Rad2Deg)
                    * Mathf.Deg2Rad;
                if (Mathf.Abs(delta) < best)
                {
                    best = Mathf.Abs(delta);
                    angle = p.FloorAngle;
                }
            }

            return angle;
        }

        /// <summary>
        /// Foot level for an aimed height: not shorter than the minimum ladder,
        /// never below a deck that really carries the foot plates (a valid path
        /// cannot run through the floor), onto a deck near the aim when there is
        /// one, else the chain bottom or the build lattice.
        /// </summary>
        public static float SnapFoot(IReadOnlyList<PlacedPart> parts, LadderMountInfo m, float y)
        {
            float maxFoot = m.TopY - LadderMesh.MinBelow;

            // The highest deck under the landing that is solid under the rails is
            // the first floor the ladder can stand on: aiming below it must stop
            // there, not bury the rails in the deck.
            float floorLimit = m.BottomLimit;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (!IsDeck(p) || !AxisMatches(p, m) || i == m.DeckIndex)
                {
                    continue;
                }

                float deck = p.Pivot.y;
                if (deck <= floorLimit + 1e-3f || deck > maxFoot + 1e-4f)
                {
                    continue;
                }

                if (DeckHoldsFoot(p, m))
                {
                    floorLimit = deck;
                }
            }

            float foot = Mathf.Max(Mathf.Min(y, maxFoot), floorLimit);
            float best = FootSnap;
            float snapped = float.NaN;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (!IsDeck(p) || !AxisMatches(p, m) || i == m.DeckIndex)
                {
                    continue;
                }

                float d = Mathf.Abs(p.Pivot.y - foot);
                if (d < best && p.Pivot.y >= floorLimit - 1e-4f && p.Pivot.y <= maxFoot + 1e-4f
                    && DeckHoldsFoot(p, m))
                {
                    best = d;
                    snapped = p.Pivot.y;
                }
            }

            if (!float.IsNaN(snapped))
            {
                foot = snapped;
            }
            else if (Mathf.Abs(foot - m.BottomLimit) < FootSnap)
            {
                foot = m.BottomLimit;
            }
            else
            {
                foot = GridAround(m.BottomLimit, foot);
            }

            return Mathf.Clamp(foot, floorLimit, maxFoot);
        }

        // ─── Footprint tests ────────────────────────────────────────────────

        private static readonly float[] PathX = { -0.31f, 0f, 0.31f };
        private static readonly float[] PathZ = { -0.02f, 0.12f, 0.25f };
        private static readonly float[] FootX = { -LadderMesh.RailHalfSpan, LadderMesh.RailHalfSpan };
        private static readonly float[] FootZ = { 0.135f, 0.20f, 0.265f };

        private static Vector3 ToSite(LadderMountInfo m, float x, float z)
        {
            return m.Pivot + (m.Rotation * new Vector3(x, 0f, z));
        }

        /// <summary>The point is clear of the deck: outside its disc, inside its hatch, or off its arc.</summary>
        private static bool PointClearOfDeck(PlacedPart deck, Vector3 point, float margin)
        {
            float dx = point.x - deck.Pivot.x;
            float dz = point.z - deck.Pivot.z;
            float r = Mathf.Sqrt((dx * dx) + (dz * dz));
            if (deck.Kind == PartKind.Floor)
            {
                float radius = deck.Metrics.Radius;
                if (r > radius - 0.001f)
                {
                    return true;
                }

                float hole = Mathf.Max(0.01f, deck.FloorHole) - margin;
                float centre = Mathf.Max(0.02f, radius - (FloorMesh.SlotReach * deck.FloorHole));
                Vector3 local = Quaternion.Inverse(deck.Rotation) * (point - deck.Pivot);
                bool inSlot = local.x >= centre && Mathf.Abs(local.z) <= hole;
                float hx = local.x - centre;
                bool inHead = ((hx * hx) + (local.z * local.z)) <= (hole * hole);
                return inSlot || inHead;
            }

            // Shelf: a sector between the rim and the wall.
            float outer = deck.Metrics.Radius;
            float inner = Mathf.Max(0.02f, outer - deck.ShelfDepth);
            if (r < inner - 0.001f || r > outer + 0.001f)
            {
                return true;
            }

            float half = Mathf.Clamp(deck.ShelfArc / (2f * outer), 0f, Mathf.PI);
            if (half >= Mathf.PI - 1e-3f)
            {
                return false;
            }

            float a = Mathf.Atan2(dz, dx) * Mathf.Rad2Deg;
            return Mathf.Abs(Mathf.DeltaAngle(a, deck.ShelfAngle * Mathf.Rad2Deg)) > half * Mathf.Rad2Deg;
        }

        /// <summary>Whether the deck is solid under every foot plate (the foot cannot stand in a hatch).</summary>
        private static bool DeckHoldsFoot(PlacedPart deck, LadderMountInfo m)
        {
            for (int i = 0; i < FootX.Length; i++)
            {
                for (int j = 0; j < FootZ.Length; j++)
                {
                    if (PointClearOfDeck(deck, ToSite(m, FootX[i], FootZ[j]), -0.02f))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        // ─── Path validation ────────────────────────────────────────────────

        /// <summary>
        /// Re-resolve a mount with a new landing height: the drag may lift the
        /// landing onto a higher floor or drop it. The wall (host, radius, angle)
        /// stays; the landing is clamped to the chain and snapped to a deck. A
        /// deck-edge ladder keeps the rim it hangs from.
        /// </summary>
        public static bool Refit(IReadOnlyList<PlacedPart> parts, LadderMountInfo m, float landingY,
            out LadderMountInfo mount, out string reason)
        {
            mount = m;
            reason = null;
            if (m.HostIndex < 0 || m.HostIndex >= parts.Count)
            {
                reason = "хозяин лестницы пропал";
                return false;
            }

            if (m.Mode == LadderMount.DeckEdge)
            {
                // Hung from the deck rim: the rim is the landing, only the foot moves.
                return true;
            }

            if (!Chain(parts, m, out float bottom, out float top))
            {
                reason = "лестница ставится на кольца, баки и отделители одного радиуса";
                return false;
            }

            float target = Mathf.Clamp(landingY, bottom, top);
            return Finish(parts, m.Mode, m.HostIndex, parts[m.HostIndex], m.Radius, m.HostRadius,
                m.Angle, target, m.DeckIndex, out mount, out reason);
        }

        /// <summary>
        /// Two ladders collide when their plan footprints overlap: each is a
        /// rectangle in its own frame — the rails' width along the wall (x) and
        /// the standoff into the room (z). A plain distance between the wall
        /// points blocked a perfectly free spot 30° round a 1.5 m ring.
        /// </summary>
        private static bool LadderFramesOverlap(PlacedPart other, LadderMountInfo m)
        {
            if (other.Kind != PartKind.Ladder)
            {
                return false;
            }

            float halfX = LadderMesh.HalfWidth + 0.03f;
            float zMin = -0.05f;
            float zMax = LadderMesh.FrontZ + 0.03f;
            float halfZ = (zMax - zMin) * 0.5f;
            float centreZ = (zMax + zMin) * 0.5f;

            Vector3 aCentre = m.Pivot + (m.Rotation * new Vector3(0f, 0f, centreZ));
            Vector3 aRight = m.Rotation * Vector3.right;
            Vector3 aForward = m.Rotation * Vector3.forward;

            Vector3 bCentre = other.Pivot + (other.Rotation * new Vector3(0f, 0f, centreZ));
            Vector3 bRight = other.Rotation * Vector3.right;
            Vector3 bForward = other.Rotation * Vector3.forward;

            return !Separated(aCentre, aRight, halfX, aForward, halfZ,
                    bCentre, bRight, halfX, bForward, halfZ, aRight)
                && !Separated(aCentre, aRight, halfX, aForward, halfZ,
                    bCentre, bRight, halfX, bForward, halfZ, aForward)
                && !Separated(aCentre, aRight, halfX, aForward, halfZ,
                    bCentre, bRight, halfX, bForward, halfZ, bRight)
                && !Separated(aCentre, aRight, halfX, aForward, halfZ,
                    bCentre, bRight, halfX, bForward, halfZ, bForward);
        }

        /// <summary>Separating-axis test for two rectangles in the XZ plane.</summary>
        private static bool Separated(Vector3 aCentre, Vector3 aRight, float aHalfX,
            Vector3 aForward, float aHalfZ, Vector3 bCentre, Vector3 bRight, float bHalfX,
            Vector3 bForward, float bHalfZ, Vector3 axis)
        {
            axis.y = 0f;
            if (axis.sqrMagnitude < 1e-8f)
            {
                return false;
            }

            axis.Normalize();
            float radiusA = (aHalfX * Mathf.Abs(Vector3.Dot(aRight, axis)))
                + (aHalfZ * Mathf.Abs(Vector3.Dot(aForward, axis)));
            float radiusB = (bHalfX * Mathf.Abs(Vector3.Dot(bRight, axis)))
                + (bHalfZ * Mathf.Abs(Vector3.Dot(bForward, axis)));
            float distance = Mathf.Abs(Vector3.Dot(bCentre - aCentre, axis));
            return distance > radiusA + radiusB;
        }

        /// <summary>
        /// The ladder from the foot to the rail tips must not run into anything:
        /// decks above the foot (it may pass only through a floor hatch), other
        /// ladders, RCS blocks. Returns a player-facing reason otherwise.
        /// </summary>
        public static bool CheckPath(IReadOnlyList<PlacedPart> parts, LadderMountInfo m, float footY,
            float above, out string reason)
        {
            reason = null;
            float spanTop = m.TopY + above;

            if (footY < m.BottomLimit - 1e-3f)
            {
                reason = "ниже стенки нет";
                return false;
            }

            if (m.TopY - footY < LadderMesh.MinBelow - 1e-3f)
            {
                reason = "лестница короче минимальной (" + LadderMesh.MinBelow.ToString("F1") + " м)";
                return false;
            }

            Vector3 pivot = m.Pivot;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (p.Kind == PartKind.Ladder)
                {
                    float oy0 = p.Pivot.y + p.Metrics.Bottom;
                    float oy1 = p.Pivot.y + p.Metrics.Top;
                    if (oy0 < spanTop && oy1 > footY && LadderFramesOverlap(p, m))
                    {
                        reason = "здесь уже стоит лестница — отойдите по дуге";
                        return false;
                    }

                    continue;
                }

                if (p.Kind == PartKind.RcsBlock && m.Mode == LadderMount.Exterior)
                {
                    float hx = p.Pivot.x - pivot.x;
                    float hz = p.Pivot.z - pivot.z;
                    if (Mathf.Abs(p.Pivot.y - ((footY + spanTop) * 0.5f)) < ((spanTop - footY) * 0.5f) + 0.6f
                        && ((hx * hx) + (hz * hz)) < 0.9f * 0.9f)
                    {
                        reason = "мешает блок РСУ";
                        return false;
                    }

                    continue;
                }

                if (m.Mode == LadderMount.Exterior || !IsDeck(p) || !AxisMatches(p, m) || i == m.DeckIndex)
                {
                    continue;
                }

                // A deck slab inside the ladder's height: the ladder may only pass its hatch.
                float slabTop = p.Pivot.y + 0.01f;
                float slabBottom = p.Pivot.y - p.Metrics.Height - 0.01f;
                if (slabBottom >= spanTop || slabTop <= footY + 0.03f)
                {
                    continue;
                }

                for (int a = 0; a < PathX.Length; a++)
                {
                    for (int b = 0; b < PathZ.Length; b++)
                    {
                        if (!PointClearOfDeck(p, ToSite(m, PathX[a], PathZ[b]), 0.015f))
                        {
                            reason = p.Kind == PartKind.Floor
                                ? "лестница упирается в пол: нужен лаз шире или правее"
                                : "лестница упирается в полку";
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        // ─── Aiming helpers ─────────────────────────────────────────────────

        /// <summary>Lowest point of the assembly without ladders: where the ground is.</summary>
        public static float GroundY(IReadOnlyList<PlacedPart> parts)
        {
            float ground = float.MaxValue;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (p.Kind == PartKind.Ladder || p.Radial)
                {
                    continue;
                }

                ground = Mathf.Min(ground, p.Pivot.y + p.Metrics.Bottom);
            }

            return ground == float.MaxValue ? 0f : ground;
        }

        /// <summary>
        /// The free inner edge of an M-06 deck as an aim target. The edge itself is
        /// only 6 cm tall and impossible to hit, so the ray counts when it crosses
        /// the rim cylinder within a generous band around the deck level.
        /// </summary>
        public static bool RayShelfRim(PlacedPart shelf, Vector3 origin, Vector3 direction,
            out float distance)
        {
            distance = 0f;
            float outer = shelf.Metrics.Radius;
            float rim = outer - shelf.ShelfDepth;
            if (shelf.ShelfArc <= 0.001f || rim < 0.05f)
            {
                return false;
            }

            float ox = origin.x - shelf.Pivot.x;
            float oz = origin.z - shelf.Pivot.z;
            float a = (direction.x * direction.x) + (direction.z * direction.z);
            if (a < 1e-8f)
            {
                return false;
            }

            float b = 2f * ((ox * direction.x) + (oz * direction.z));
            float c = (ox * ox) + (oz * oz) - (rim * rim);
            float disc = (b * b) - (4f * a * c);
            if (disc < 0f)
            {
                return false;
            }

            float root = Mathf.Sqrt(disc);
            float t1 = (-b - root) / (2f * a);
            float t2 = (-b + root) / (2f * a);
            float t = t1 > 1e-3f ? t1 : t2;
            if (t < 1e-3f)
            {
                return false;
            }

            // Only from inside the hole (the far side of the rim), or from the deck
            // onto its own edge: a ray that passes the rim cylinder outside the
            // deck level is not aiming at the edge.
            float y = origin.y + (direction.y * t);
            if (y > shelf.Pivot.y + 0.10f || y < shelf.Pivot.y - 0.40f)
            {
                return false;
            }

            Vector3 hit = origin + (direction * t);
            float half = Mathf.Clamp(shelf.ShelfArc / (2f * outer), 0f, Mathf.PI);
            if (half < Mathf.PI - 1e-3f)
            {
                float angle = Mathf.Atan2(hit.z - shelf.Pivot.z, hit.x - shelf.Pivot.x) * Mathf.Rad2Deg;
                if (Mathf.Abs(Mathf.DeltaAngle(angle, shelf.ShelfAngle * Mathf.Rad2Deg)) > half * Mathf.Rad2Deg)
                {
                    return false;
                }
            }

            distance = t;
            return true;
        }
    }
}
