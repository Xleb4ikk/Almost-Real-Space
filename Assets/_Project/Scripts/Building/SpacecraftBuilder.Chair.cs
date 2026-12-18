using Galilego.Simulation.Player;
using Galilego.Spacecraft;
using Galilego.Universe;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// M-09 OPERATOR CHAIR placement (a part of SpacecraftBuilder).
    ///
    /// The chair is interior furniture, not a stack node: it stands on the deck
    /// inside an already placed hull ring. The player takes the chair into the
    /// hotbar, aims at the INNER wall of the ring or at the deck and presses RMB:
    ///   * the deck is the highest M-07 floor plate (or a supporting M-06 shelf)
    ///     of that ring at or below the aim, otherwise the ring's own bottom;
    ///   * the chair keeps a GLOBAL (site-axis) orientation: the aimed wall spot
    ///     chooses where it stands, never where it faces. Its footprint is clamped
    ///     so the whole rotated chair stays ChairWallGap inside the bore;
    ///   * the middle-button yaw turns the chair about its own vertical axis in
    ///     90° steps — it never slides around the ring with the wall angle.
    ///
    /// Only the wall-bound interior parts (Shelf, Floor, Ladder, Tv) follow the
    /// wall circle (PartCatalog.InteriorOrientation); the chair is the first
    /// Global kind, and future interior furniture defaults to the same rule.
    ///
    /// The chair is a real part of the vessel: mass and inertia come from the
    /// measured model, the visual carries one box collider, and blueprints,
    /// history and undo keep its position and global facing.
    /// </summary>
    public sealed partial class SpacecraftBuilder
    {
        /// <summary>Clearance between two chairs on the same deck, m (centre to centre).</summary>
        private const float ChairSpacing = 0.92f;

        /// <summary>Deck plate within this distance above the aim still counts as underfoot, m.</summary>
        private const float ChairDeckReach = 0.35f;

        private int chairCandidateHost = -1;
        private Vector3 chairCandidatePivot;
        private float chairCandidateYaw;
        private bool chairCandidateValid;

        // Scratch buffer for the chair's four rotated footprint corners (x, z
        // relative to the pivot). Reused every frame; never held across calls.
        private readonly Vector2[] chairFootprintCorners = new Vector2[4];

        /// <summary>A chair deck under the reticle: the part and the placement point on it.</summary>
        private readonly struct ChairDeckHit
        {
            public readonly int RingIndex;
            public readonly Vector3 Pivot;
            public readonly float Deck;
            public readonly bool FromShelf;

            public ChairDeckHit(int ringIndex, Vector3 pivot, float deck, bool fromShelf)
            {
                RingIndex = ringIndex;
                Pivot = pivot;
                Deck = deck;
                FromShelf = fromShelf;
            }
        }

        /// <summary>
        /// The chair in hand: aim at a floor/shelf top and the chair stands where
        /// the reticle points, or aim at the inner wall of a ring and it stands
        /// next to that wall. In both cases it keeps the global hand yaw; MMB
        /// yaw spins it in place instead of dragging it around the ring.
        /// </summary>
        private void UpdateChairPlacement()
        {
            aim = default;
            ghostVisible = false;
            ghostValid = false;
            chairCandidateHost = -1;
            chairCandidateValid = false;

            // Hide the previous generic ghost; the shelf/floor ghosts are told to
            // hide themselves the same way in their own update.
            if (ghost != null && ghost.Root != null)
            {
                ghost.Root.SetActive(false);
            }

            HideFairingSectionGhost();
            feedback.Hide();

            float yawDeg = PartCatalog.InteriorYawDegrees(PartKind.Chair, 0f, rotatePendingDeg);
            bool wallMount = TryFindShelfMount(out ShelfMount mount);
            bool deckHit = TryFindChairDeckHit(yawDeg, out ChairDeckHit hit);
            if (!wallMount && !deckHit)
            {
                aim.Visible = true;
                aim.Valid = false;
                aim.Name = PartCatalog.DisplayName(PartKind.Chair);
                aim.Reason = "прицельтесь в пол кольца или в его внутреннюю стенку";
                return;
            }

            PlacedPart ring;
            int ringIndex;
            float inner;
            float deck;
            float yaw;
            Vector3 pivot;
            float visualYaw;
            Vector3 visualPivot;
            string target;
            if (deckHit)
            {
                // The reticle is on a floor/shelf top: the chair stands exactly
                // there (pulled in only as far as its rotated footprint needs to
                // clear the bore) with the global hand yaw.
                ringIndex = hit.RingIndex;
                ring = parts[ringIndex];
                inner = Mathf.Max(0.05f,
                    ring.Metrics.Radius - PartCatalog.HullRingWallThickness(ring.Kind));
                deck = hit.Deck;
                pivot = hit.Pivot;
                yaw = yawDeg;
                visualYaw = PartCatalog.InteriorYawDegrees(PartKind.Chair, 0f, rotateVisualYawDeg);
                visualPivot = pivot;
                target = hit.FromShelf ? "Полка M-06" : "Пол M-07";
            }
            else
            {
                // The reticle is on the ring wall: stand near that wall spot, but
                // keep the chair's global orientation. MMB yaw changes only the
                // facing; the aimed wall angle stays fixed.
                ringIndex = mount.RingIndex;
                ring = parts[ringIndex];
                inner = mount.InnerRadius;
                float angle = mount.Angle;
                float rho = ChairWallPivotRadius(inner, angle, yawDeg);
                Vector3 planPivot = new Vector3(
                    ring.Pivot.x + (Mathf.Cos(angle) * rho),
                    0f,
                    ring.Pivot.z + (Mathf.Sin(angle) * rho));
                deck = ChairDeckY(ring, mount.Pivot.y, planPivot, yawDeg, inner);
                pivot = new Vector3(planPivot.x, deck, planPivot.z);
                yaw = yawDeg;
                visualYaw = PartCatalog.InteriorYawDegrees(PartKind.Chair, angle, rotateVisualYawDeg);
                float visualRho = ChairWallPivotRadius(inner, angle, visualYaw);
                visualPivot = new Vector3(
                    ring.Pivot.x + (Mathf.Cos(angle) * visualRho),
                    deck,
                    ring.Pivot.z + (Mathf.Sin(angle) * visualRho));
                target = ring.Kind == PartKind.HullRingWindow ? "Кольцо M-05W" : "Кольцо M-05";
            }

            PartMetrics metrics = PartCatalog.MeasureChair();

            chairCandidateHost = ringIndex;
            chairCandidatePivot = pivot;
            chairCandidateYaw = yaw;

            string reason = null;
            float ceiling = ChairCeilingY(ring, deck);
            float headroom = ceiling - deck;
            if (inner < PartCatalog.ChairMinBoreRadius)
            {
                reason = "кольцо узкое: нужно Ø ≥ "
                    + (2f * (PartCatalog.ChairMinBoreRadius + 0.138f)).ToString("F1") + " м";
            }
            else if (headroom < PartCatalog.ChairMinRingHeight)
            {
                reason = "низкий потолок: до потолка " + headroom.ToString("F2")
                    + " м, креслу нужно " + PartCatalog.ChairMinRingHeight.ToString("F2")
                    + " м — уберите крышку или опустите пол";
            }
            else if (!ChairSpotFree(ring, pivot, deck, yaw))
            {
                reason = "место занято: кресло, пол или полка";
            }

            chairCandidateValid = reason == null;

            EnsureGhost(PartKind.Chair, metrics, null);
            if (ghost != null && ghost.Root != null)
            {
                ghost.Root.transform.localPosition = visualPivot;
                ghost.Root.transform.localRotation = Quaternion.Euler(0f, visualYaw, 0f);
                ghost.Root.SetActive(true);
                ghost.SetMaterial(chairCandidateValid ? ghostMaterial : invalidMaterial);
            }

            ghostVisible = true;
            ghostValid = chairCandidateValid;
            lastPivot = pivot;
            lastMetrics = metrics;
            lastSnapFound = false;

            aim.Visible = true;
            aim.Valid = chairCandidateValid;
            aim.Connected = false;
            aim.Fitted = false;
            aim.CanFit = false;
            aim.Name = PartCatalog.DisplayName(PartKind.Chair);
            aim.TargetName = target;
            aim.Diameter = 0f;
            aim.NodeDiameter = 0f;
            aim.Reason = reason;
            feedback.Hide();
        }

        /// <summary>
        /// The nearest M-07 floor or M-06 shelf TOP under the reticle, if its
        /// parent is a hull ring. The chair's base stays on the deck and the whole
        /// rotated footprint inside the bore (the pivot is pulled in from the aim
        /// by the footprint's own reach along that direction). The chair keeps the
        /// global hand yaw — it does not turn to face the player or the wall.
        /// </summary>
        private bool TryFindChairDeckHit(float yawDeg, out ChairDeckHit hit)
        {
            hit = default;
            Camera camera = Camera.main;
            if (camera == null || Zone == null)
            {
                return false;
            }

            Vector3 origin = Zone.RenderToSite(camera.transform.position);
            Vector3 direction = Zone.transform.InverseTransformDirection(camera.transform.forward);

            int bestRing = -1;
            float bestT = BuildMath.SnapReach;
            Vector3 bestPivot = default;
            float bestDeck = 0f;
            bool bestShelf = false;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (p.Kind != PartKind.Floor && p.Kind != PartKind.Shelf)
                {
                    continue;
                }

                if (p.ParentIndex < 0 || p.ParentIndex >= parts.Count
                    || !PartCatalog.IsHullRing(parts[p.ParentIndex].Kind))
                {
                    continue;
                }

                float t;
                bool cross;
                if (p.Kind == PartKind.Floor)
                {
                    cross = BuildMath.RayFloor(p, origin, direction, out t);
                }
                else
                {
                    cross = BuildMath.RayShelf(p, origin, direction, out t);
                }

                if (!cross || t <= 0.02f || t >= bestT)
                {
                    continue;
                }

                Vector3 point = origin + (direction * t);
                if (Mathf.Abs(point.y - p.Pivot.y) > 0.001f)
                {
                    continue;                            // the underside does not accept a chair
                }

                PlacedPart ring = parts[p.ParentIndex];
                float inner = Mathf.Max(0.05f,
                    ring.Metrics.Radius - PartCatalog.HullRingWallThickness(ring.Kind));
                Vector3 delta = point - ring.Pivot;
                delta.y = 0f;
                float rho = delta.magnitude;
                if (rho > inner + 0.01f)
                {
                    continue;
                }

                Vector3 radial = delta.sqrMagnitude > 1e-4f ? delta / rho : Vector3.right;
                float wallAngle = Mathf.Atan2(radial.z, radial.x);
                float maxRho = ChairWallPivotRadius(inner, wallAngle, yawDeg);
                // Whole 0.1 m from the ring axis, so two chairs at the same "radius"
                // really are at the same radius.
                float safeRho = BuildGrid.ClampToGrid(rho, 0f, maxRho);
                Vector3 pivot = new Vector3(
                    ring.Pivot.x + (radial.x * safeRho),
                    p.Pivot.y,
                    ring.Pivot.z + (radial.z * safeRho));
                if (p.Kind == PartKind.Shelf && !ChairFootprintOnShelf(p, ring, pivot, yawDeg))
                {
                    continue;                            // the rotated base would overhang the ledge
                }

                bestRing = p.ParentIndex;
                bestT = t;
                bestPivot = pivot;
                bestDeck = p.Pivot.y;
                bestShelf = p.Kind == PartKind.Shelf;
            }

            if (bestRing < 0)
            {
                return false;
            }

            hit = new ChairDeckHit(bestRing, bestPivot, bestDeck, bestShelf);
            return true;
        }

        // ─── Footprint geometry (global orientation) ────────────────────────

        /// <summary>
        /// Fill the chair's footprint corners in its local frame (x, z relative
        /// to the pedestal pivot): ± half width and [-RearReach, +FrontReach].
        /// </summary>
        private void FillChairCorners(Vector2[] buffer)
        {
            PartCatalog.ChairTemplate chair = PartCatalog.Chair;
            float halfWidth = chair != null ? chair.Width * 0.5f : 0.36f;
            float rear = chair != null ? chair.RearReach : PartCatalog.ChairFallbackRadius;
            float front = chair != null ? chair.FrontReach : 0.36f;
            buffer[0] = new Vector2(-halfWidth, -rear);
            buffer[1] = new Vector2(halfWidth, -rear);
            buffer[2] = new Vector2(halfWidth, front);
            buffer[3] = new Vector2(-halfWidth, front);
        }

        /// <summary>Rotate a local (x, z) point by the chair's global yaw, degrees.</summary>
        private static Vector2 RotateChairPoint(Vector2 local, float yawDeg)
        {
            float rad = yawDeg * Mathf.Deg2Rad;
            float c = Mathf.Cos(rad);
            float s = Mathf.Sin(rad);
            return new Vector2((local.x * c) + (local.y * s), (-local.x * s) + (local.y * c));
        }

        /// <summary>
        /// Largest radial distance from the ring axis to the pivot along the
        /// aimed wall direction that keeps the whole rotated footprint
        /// ChairWallGap inside the bore. The footprint follows the global yaw, so
        /// this is a true rotated-rectangle fit, not the old wall-facing tangent.
        /// </summary>
        private float ChairWallPivotRadius(float innerRadius, float wallAngle, float yawDeg)
        {
            float limit = Mathf.Max(0.05f, innerRadius - PartCatalog.ChairWallGap);
            float ux = Mathf.Cos(wallAngle);
            float uz = Mathf.Sin(wallAngle);
            FillChairCorners(chairFootprintCorners);
            float rho = float.PositiveInfinity;
            for (int i = 0; i < chairFootprintCorners.Length; i++)
            {
                Vector2 q = RotateChairPoint(chairFootprintCorners[i], yawDeg);
                float along = (q.x * ux) + (q.y * uz);
                float q2 = (q.x * q.x) + (q.y * q.y);
                float disc = (along * along) + (limit * limit) - q2;
                if (disc < 0f)
                {
                    return 0f;                           // no pivot on this ray can fit the chair
                }

                float cornerMax = -along + Mathf.Sqrt(disc);
                if (cornerMax < rho)
                {
                    rho = cornerMax;
                }
            }

            return Mathf.Max(0f, rho);
        }

        /// <summary>
        /// Squared distance from the ring axis to the closest point of the
        /// rotated chair footprint (the exact OBB-vs-point distance; used to keep
        /// the base clear of a shelf's central hole and to test radial overlap).
        /// </summary>
        private float ChairFootprintClosestRadiusSquared(Vector2 pivotFromRing, float yawDeg)
        {
            PartCatalog.ChairTemplate chair = PartCatalog.Chair;
            float halfWidth = chair != null ? chair.Width * 0.5f : 0.36f;
            float rear = chair != null ? chair.RearReach : PartCatalog.ChairFallbackRadius;
            float front = chair != null ? chair.FrontReach : 0.36f;
            float rad = yawDeg * Mathf.Deg2Rad;
            float c = Mathf.Cos(rad);
            float s = Mathf.Sin(rad);
            // The ring axis in the chair's local frame: world point (-pivot)
            // rotated by the inverse yaw.
            float relX = -pivotFromRing.x;
            float relZ = -pivotFromRing.y;
            float lx = (relX * c) - (relZ * s);
            float lz = (relX * s) + (relZ * c);
            float cx = Mathf.Clamp(lx, -halfWidth, halfWidth);
            float cz = Mathf.Clamp(lz, -rear, front);
            float dx = lx - cx;
            float dz = lz - cz;
            return (dx * dx) + (dz * dz);
        }

        /// <summary>
        /// True when the whole rotated chair footprint stands on the shelf
        /// sector: every corner is between the shelf's inner edge and the bore,
        /// inside its arc (when the arc is not a full ring), and the closest
        /// point of the footprint clears the central hole.
        /// </summary>
        private bool ChairFootprintOnShelf(PlacedPart shelf, PlacedPart ring, Vector3 pivot, float yawDeg)
        {
            if (shelf.Kind != PartKind.Shelf || shelf.ShelfArc <= 0.01f)
            {
                return false;
            }

            float outer = Mathf.Max(0.05f, shelf.Metrics.Radius);   // host bore = outer edge
            float inner = Mathf.Max(0f, outer - shelf.ShelfDepth);
            float half = Mathf.Clamp(shelf.ShelfArc / (2f * outer), 0f, Mathf.PI);
            float outer2 = (outer + 1e-4f) * (outer + 1e-4f);
            float inner2 = Mathf.Max(0f, inner - 1e-4f) * Mathf.Max(0f, inner - 1e-4f);
            Vector2 relPivot = new Vector2(pivot.x - ring.Pivot.x, pivot.z - ring.Pivot.z);
            float halfDeg = half * Mathf.Rad2Deg;
            float shelfDeg = shelf.ShelfAngle * Mathf.Rad2Deg;
            bool fullRing = half >= Mathf.PI - 1e-3f;

            FillChairCorners(chairFootprintCorners);
            for (int i = 0; i < chairFootprintCorners.Length; i++)
            {
                Vector2 q = RotateChairPoint(chairFootprintCorners[i], yawDeg);
                float x = relPivot.x + q.x;
                float z = relPivot.y + q.y;
                float r2 = (x * x) + (z * z);
                if (r2 > outer2 || r2 < inner2)
                {
                    return false;
                }

                if (!fullRing)
                {
                    float cornerDeg = Mathf.Atan2(z, x) * Mathf.Rad2Deg;
                    if (Mathf.Abs(Mathf.DeltaAngle(shelfDeg, cornerDeg)) > halfDeg + 0.05f)
                    {
                        return false;
                    }
                }
            }

            return ChairFootprintClosestRadiusSquared(relPivot, yawDeg) >= inner2;
        }

        /// <summary>
        /// Plan-view overlap of the rotated chair footprint with a shelf's
        /// annular sector (used only when that shelf sits in the chair's height
        /// band, so a deck under the chair is never mistaken for an obstacle).
        /// </summary>
        private bool ChairFootprintOverlapsShelf(PlacedPart shelf, PlacedPart ring, Vector3 pivot, float yawDeg)
        {
            if (shelf.Kind != PartKind.Shelf || shelf.ShelfArc <= 0.01f)
            {
                return false;
            }

            float outer = Mathf.Max(0.05f, shelf.Metrics.Radius);
            float inner = Mathf.Max(0f, outer - shelf.ShelfDepth);
            float half = Mathf.Clamp(shelf.ShelfArc / (2f * outer), 0f, Mathf.PI);
            Vector2 relPivot = new Vector2(pivot.x - ring.Pivot.x, pivot.z - ring.Pivot.z);
            float minR2 = ChairFootprintClosestRadiusSquared(relPivot, yawDeg);
            float maxR2 = 0f;
            float footReach2 = 0f;

            FillChairCorners(chairFootprintCorners);
            for (int i = 0; i < chairFootprintCorners.Length; i++)
            {
                Vector2 q = RotateChairPoint(chairFootprintCorners[i], yawDeg);
                float x = relPivot.x + q.x;
                float z = relPivot.y + q.y;
                maxR2 = Mathf.Max(maxR2, (x * x) + (z * z));
                footReach2 = Mathf.Max(footReach2, (q.x * q.x) + (q.y * q.y));
            }

            float maxR = Mathf.Sqrt(maxR2);
            float minR = Mathf.Sqrt(minR2);
            if (maxR < inner - 0.001f || minR > outer + 0.001f)
            {
                return false;                            // no radial overlap
            }

            if (half >= Mathf.PI - 1e-3f)
            {
                return true;                             // full ring shelf: radial overlap is enough
            }

            float pivotRho = relPivot.magnitude;
            if (pivotRho <= Mathf.Sqrt(footReach2) + 1e-3f)
            {
                return true;                             // the footprint reaches the axis neighbourhood
            }

            // Angular interval of the footprint relative to the pivot direction;
            // compare it with the shelf's sector around that same direction.
            float pivotDeg = Mathf.Atan2(relPivot.y, relPivot.x) * Mathf.Rad2Deg;
            float minD = float.PositiveInfinity;
            float maxD = float.NegativeInfinity;
            for (int i = 0; i < chairFootprintCorners.Length; i++)
            {
                Vector2 q = RotateChairPoint(chairFootprintCorners[i], yawDeg);
                float x = relPivot.x + q.x;
                float z = relPivot.y + q.y;
                float deg = Mathf.Atan2(z, x) * Mathf.Rad2Deg;
                float d = Mathf.DeltaAngle(pivotDeg, deg);
                minD = Mathf.Min(minD, d);
                maxD = Mathf.Max(maxD, d);
            }

            if (maxD - minD > 180f)
            {
                return true;                             // footprint wraps the axis
            }

            float halfDeg = half * Mathf.Rad2Deg;
            float shelfRel = Mathf.DeltaAngle(pivotDeg, shelf.ShelfAngle * Mathf.Rad2Deg);
            return maxD >= shelfRel - halfDeg - 0.05f && minD <= shelfRel + halfDeg + 0.05f;
        }

        /// <summary>
        /// The deck the chair stands on. When the player is inside the ring, it is
        /// the support under the PLAYER'S feet — looking down through a floor hatch
        /// (or below the floor plate) must not drop the chair to a lower level.
        /// Otherwise it is the highest support at or below the aim. Both floor
        /// plates (M-07) and shelves (M-06) count; a shelf only when its sector
        /// carries the chair's whole rotated footprint (see ChairFootprintOnShelf).
        /// </summary>
        private float ChairDeckY(PlacedPart ring, float aimY, Vector3 pivotPlan, float yawDeg, float inner)
        {
            float baseY = ring.Pivot.y + ring.Metrics.Bottom;
            float aimDeck = HighestChairDeck(ring, aimY + ChairDeckReach, pivotPlan, yawDeg, baseY);

            Camera camera = Camera.main;
            if (camera != null && Zone != null)
            {
                Vector3 eye = Zone.RenderToSite(camera.transform.position);
                float dx = eye.x - ring.Pivot.x;
                float dz = eye.z - ring.Pivot.z;
                float horizontal = Mathf.Sqrt((dx * dx) + (dz * dz));
                float ringTop = ring.Pivot.y + ring.Metrics.Top;
                bool inside = horizontal <= ring.Metrics.Radius + 0.6f
                    && eye.y >= baseY - 0.2f
                    && eye.y <= ringTop + 1.8f;

                // "Below the chest" excludes a shelf the player is standing under:
                // only a surface at or below the feet can be the standing deck.
                if (inside)
                {
                    float playerDeck = HighestChairDeck(ring, eye.y - 1.0f, pivotPlan, yawDeg, baseY);
                    if (eye.y - playerDeck <= 3.0f)
                    {
                        return playerDeck;
                    }
                }
            }

            return aimDeck;
        }

        /// <summary>
        /// Highest floor plate or chair-carrying shelf of the ring at or below
        /// <paramref name="maxY"/>; the ring's bottom flange when there is none.
        /// </summary>
        private float HighestChairDeck(PlacedPart ring, float maxY, Vector3 pivotPlan,
            float yawDeg, float baseY)
        {
            float deck = baseY;
            int ringIndex = parts.IndexOf(ring);
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (p.ParentIndex != ringIndex)
                {
                    continue;
                }

                bool floor = p.Kind == PartKind.Floor;
                if (!floor && !ChairFootprintOnShelf(p, ring, pivotPlan, yawDeg))
                {
                    continue;
                }

                float top = p.Pivot.y;
                if (top >= baseY - 0.01f && top <= maxY && top > deck)
                {
                    deck = top;
                }
            }

            return deck;
        }

        /// <summary>
        /// Underside of the lowest REAL ceiling above the deck: an M-08 hull cap
        /// on the ring's axis, an M-07 floor above the deck, or a mounted launch
        /// lid (HullCaps = Always). The OPEN top rim of a ring is not
        /// a ceiling: a chair may stand on a high floor and rise above the rim,
        /// and RefreshHullCaps then leaves an auto lid off that ring
        /// (IsHullRingTopFree). Returns +inf when nothing covers the deck.
        /// </summary>
        private float ChairCeilingY(PlacedPart ring, float deck)
        {
            float ceiling = float.PositiveInfinity;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                float dx = p.Pivot.x - ring.Pivot.x;
                float dz = p.Pivot.z - ring.Pivot.z;
                if ((dx * dx) + (dz * dz) > 0.0004f)
                {
                    continue;                                  // another stack
                }

                if (p.Kind == PartKind.HullCap)
                {
                    // The M-08 pivot is the gasket face on the ring top: its bottom.
                    if (p.Pivot.y > deck + 0.01f)
                    {
                        ceiling = Mathf.Min(ceiling, p.Pivot.y);
                    }

                    continue;
                }

                if (p.Kind == PartKind.Floor)
                {
                    // A plate above this deck (another level, or an upper ring's
                    // floor at the joint). Its top is the conservative ceiling.
                    if (p.Pivot.y > deck + 0.05f)
                    {
                        ceiling = Mathf.Min(ceiling, p.Pivot.y);
                    }

                    continue;
                }

                if (PartCatalog.IsHullRing(p.Kind))
                {
                    float top = p.Pivot.y + p.Metrics.Top;
                    if (top > deck + 0.01f
                        && ProceduralHullCap.Find(RingVisual(i)) != null)
                    {
                        ceiling = Mathf.Min(ceiling, top);
                    }
                }
            }

            return ceiling;
        }

        /// <summary>
        /// The spot is free: no other chair on the same deck within ChairSpacing,
        /// no floor plate cutting through the chair's height band, and no shelf
        /// arc overlapping the rotated footprint. A shelf or a higher deck above
        /// the chair's head is fine.
        /// </summary>
        private bool ChairSpotFree(PlacedPart ring, Vector3 pivot, float deck, float yawDeg)
        {
            PartCatalog.ChairTemplate chair = PartCatalog.Chair;
            float height = chair != null ? chair.Metrics.Height : PartCatalog.ChairFallbackHeight;
            float top = deck + height;
            int ringIndex = parts.IndexOf(ring);

            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (p.ParentIndex != ringIndex)
                {
                    continue;
                }

                if (p.Kind == PartKind.Chair)
                {
                    float dx = p.Pivot.x - pivot.x;
                    float dz = p.Pivot.z - pivot.z;
                    if (Mathf.Abs(p.Pivot.y - deck) < 0.6f
                        && (dx * dx) + (dz * dz) < ChairSpacing * ChairSpacing)
                    {
                        return false;
                    }

                    continue;
                }

                if (p.Kind == PartKind.Joystick)
                {
                    // The joystick stand is small furniture on the same deck: leave
                    // the chair's pedestal clear of it (0.58 m matches the joystick side).
                    float dx = p.Pivot.x - pivot.x;
                    float dz = p.Pivot.z - pivot.z;
                    if (Mathf.Abs(p.Pivot.y - deck) < 0.6f && (dx * dx) + (dz * dz) < 0.58f * 0.58f)
                    {
                        return false;
                    }

                    continue;
                }

                if (p.Kind == PartKind.Floor)
                {
                    // The chosen deck itself is the floor under the chair; any
                    // plate above it and below the backrest is a low ceiling.
                    if (p.Pivot.y > deck + 0.05f && p.Pivot.y < top - 0.02f)
                    {
                        return false;
                    }

                    continue;
                }

                if (p.Kind != PartKind.Shelf)
                {
                    continue;
                }

                float shelfTop = p.Pivot.y;
                float shelfBottom = p.Pivot.y - Mathf.Max(p.Metrics.Height, 0.28f);
                if (shelfTop < deck + 0.05f || shelfBottom > top - 0.02f)
                {
                    continue;
                }

                if (ChairFootprintOverlapsShelf(p, ring, pivot, yawDeg))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>RMB on a free spot: install the chair as a real draft part.</summary>
        private void PlaceChair()
        {
            if (!chairCandidateValid || chairCandidateHost < 0 || chairCandidateHost >= parts.Count)
            {
                return;
            }

            PlacedPart ring = parts[chairCandidateHost];
            if (!PartCatalog.IsHullRing(ring.Kind))
            {
                return;
            }

            if (!ChairSpotFree(ring, chairCandidatePivot, chairCandidatePivot.y, chairCandidateYaw))
            {
                Debug.LogWarning("[Build] кресло M-09: место занято, установка отменена");
                return;
            }

            PartMetrics metrics = PartCatalog.MeasureChair();
            PlacedPart part = AddPart(
                PartKind.Chair, metrics, chairCandidatePivot, chairCandidateHost, false,
                null, Quaternion.Euler(0f, chairCandidateYaw, 0f), radial: true);
            if (part == null)
            {
                return;
            }

            CancelPartDrag();
            FinishPlacementKeepShape();
            HideGhost();
            feedback.Hide();
            Debug.Log(string.Format(
                "[Build] кресло M-09: {0:F0} кг, глобальный поворот {1:F0}°, настил y = {2:F2} м",
                metrics.MassKg, Mathf.Repeat(chairCandidateYaw, 360f), chairCandidatePivot.y));
        }

        // ─── Seating (runtime CockpitSeat) ──────────────────────────────────

        /// <summary>
        /// Seated eyes above the deck, m. The chair model's cushion top sits at
        /// 0.54 m (measured on Operator_Chair.obj: seat pad top 0.54 m, pedestal
        /// top 0.404 m) plus a 0.61 m torso — the 1.15 m the first-person camera
        /// already uses for a seated eye (FirstPersonCamera.SeatedEyeMeters).
        /// </summary>
        private const float ChairSeatEyeHeight = 1.15f;

        /// <summary>Air left beyond the player capsule around the chair box when picking where to stand up, m.</summary>
        private const float ChairStandMargin = 0.08f;

        /// <summary>
        /// Give a placed chair its runtime CockpitSeat: the eye anchor, the
        /// look direction and a stand-up spot clear of the chair box, the ring
        /// wall and the floor hatch. CockpitSeat is an Interactable, so the
        /// existing PlayerController aim raycast (its collider is on the same
        /// root) picks it up and InteractionHighlighter outlines the chair.
        /// Ghosts, icons and blueprint previews never come through AddPart and
        /// therefore carry no seat.
        /// </summary>
        private void ConfigureChairSeat(PlacedPart part, int hostIndex)
        {
            if (part == null || part.Visual == null || part.Visual.Root == null)
            {
                return;
            }

            Transform root = part.Visual.Root.transform;
            if (root.GetComponent<CockpitSeat>() != null)
            {
                return;
            }

            // The anchor is the seated player's EYE point in the chair frame:
            // local +Z is the seat's "up" (the chair model's +Y) and local +X
            // stays the chair's right. CockpitSeat/PlayerView subtract
            // EyeHeightMeters along +Z, so the feet land on the deck (y = 0).
            var anchorObject = new GameObject("SeatAnchor");
            Transform anchor = anchorObject.transform;
            anchor.SetParent(root, false);
            anchor.localPosition = new Vector3(0f, ChairSeatEyeHeight, 0f);
            anchor.localRotation = Quaternion.LookRotation(Vector3.up, Vector3.back);

            CockpitSeat seat = root.gameObject.AddComponent<CockpitSeat>();
            seat.Anchor = anchor;
            seat.EyeHeightMeters = ChairSeatEyeHeight;

            Quaternion anchorInverse = Quaternion.Inverse(anchor.localRotation);
            // Sitting turns the player to face where the chair faces (its +Z);
            // the mouse then looks around freely.
            seat.LocalLookDirection = anchorInverse * Vector3.forward;

            Vector3 standRoot = ChairStandDirection(part, hostIndex);
            Vector3 standLocal = anchorInverse * standRoot;
            standLocal.z = 0f;
            seat.StandOffsetMeters = standLocal;

            // Outline the whole chair through the shared InteractionHighlighter
            // when the player aims at it.
            seat.HighlightRoot = root;
            seat.HighlightNodeName = string.Empty;
        }

        /// <summary>
        /// Where to put the feet when standing up, in the chair root's local
        /// horizontal plane (x, z relative to the pivot; y = 0). Tries the four
        /// chair-axis directions first so the player stands in front of / beside
        /// the chair, and falls back to stepping toward the ring axis when the
        /// wall crowds the chair. Every candidate must keep the player capsule
        /// inside the bore and on the same deck (not over a floor hatch hole or
        /// off a shelf edge).
        /// </summary>
        private Vector3 ChairStandDirection(PlacedPart part, int hostIndex)
        {
            PartCatalog.ChairTemplate chair = PartCatalog.Chair;
            float halfWidth = chair != null ? chair.Width * 0.5f : 0.36f;
            float rear = chair != null ? chair.RearReach : PartCatalog.ChairFallbackRadius;
            float front = chair != null ? chair.FrontReach : 0.36f;
            float capsule = (float)PlayerSurfaceController.CapsuleRadius;
            float xLimit = halfWidth + capsule + ChairStandMargin;
            float zFront = front + capsule + ChairStandMargin;
            float zRear = rear + capsule + ChairStandMargin;

            bool hasRing = false;
            Vector2 ringAxis = Vector2.zero;
            float ringReach = 0f;
            if (hostIndex >= 0 && hostIndex < parts.Count)
            {
                PlacedPart ring = parts[hostIndex];
                if (PartCatalog.IsHullRing(ring.Kind))
                {
                    hasRing = true;
                    Vector3 axis = Quaternion.Inverse(part.Rotation) * (ring.Pivot - part.Pivot);
                    ringAxis = new Vector2(axis.x, axis.z);
                    float inner = Mathf.Max(0.05f,
                        ring.Metrics.Radius - PartCatalog.HullRingWallThickness(ring.Kind));
                    ringReach = Mathf.Max(0f, inner - capsule - ChairStandMargin);
                }
            }

            Vector3[] directions =
            {
                Vector3.forward,
                Vector3.right,
                Vector3.left,
                Vector3.back,
            };

            Vector3 fallback = Vector3.zero;
            bool hasFallback = false;
            for (int i = 0; i < directions.Length; i++)
            {
                Vector3 d = directions[i];
                Vector3 candidate = d * ChairStandExitDistance(d, xLimit, zFront, zRear);
                bool inBore = !hasRing || ChairPointInsideBore(candidate, ringAxis, ringReach);
                if (!hasFallback && inBore)
                {
                    fallback = candidate;
                    hasFallback = true;
                }

                if (inBore && ChairPointSupported(part, hostIndex, candidate, capsule))
                {
                    return candidate;
                }
            }

            if (hasRing)
            {
                Vector2 toAxis = -ringAxis;
                if (toAxis.sqrMagnitude > 1e-6f)
                {
                    toAxis.Normalize();
                    Vector3 d = new Vector3(toAxis.x, 0f, toAxis.y);
                    Vector3 candidate = d * ChairStandExitDistance(d, xLimit, zFront, zRear);
                    if (ChairPointInsideBore(candidate, ringAxis, ringReach))
                    {
                        if (ChairPointSupported(part, hostIndex, candidate, capsule))
                        {
                            return candidate;
                        }

                        if (!hasFallback)
                        {
                            fallback = candidate;
                            hasFallback = true;
                        }
                    }
                }
            }

            return hasFallback ? fallback : new Vector3(0f, 0f, zFront);
        }

        /// <summary>
        /// Distance along a horizontal direction from the pivot to leave the
        /// chair's box expanded by a player capsule plus ChairStandMargin.
        /// </summary>
        private static float ChairStandExitDistance(Vector3 direction, float xLimit, float zFront, float zRear)
        {
            float t = float.PositiveInfinity;
            if (direction.x > 1e-5f)
            {
                t = Mathf.Min(t, xLimit / direction.x);
            }
            else if (direction.x < -1e-5f)
            {
                t = Mathf.Min(t, -xLimit / direction.x);
            }

            if (direction.z > 1e-5f)
            {
                t = Mathf.Min(t, zFront / direction.z);
            }
            else if (direction.z < -1e-5f)
            {
                t = Mathf.Min(t, -zRear / direction.z);
            }

            return float.IsInfinity(t) ? 0f : t;
        }

        /// <summary>True when a chair-local horizontal point lies inside the ring bore for the player capsule.</summary>
        private static bool ChairPointInsideBore(Vector3 point, Vector2 ringAxis, float reach)
        {
            float dx = point.x - ringAxis.x;
            float dz = point.z - ringAxis.y;
            return (dx * dx) + (dz * dz) <= reach * reach;
        }

        /// <summary>
        /// True when the deck under the stand-up point is solid at the chair's
        /// level: the ring's own bottom flange, an M-07 floor plate (outside
        /// its hatch hole) or an M-06 shelf (inside its annulus with capsule
        /// clearance from the edges).
        /// </summary>
        private bool ChairPointSupported(PlacedPart part, int hostIndex, Vector3 rootLocalPoint, float capsule)
        {
            if (hostIndex < 0 || hostIndex >= parts.Count)
            {
                return true;
            }

            PlacedPart ring = parts[hostIndex];
            if (!PartCatalog.IsHullRing(ring.Kind))
            {
                return true;
            }

            float bottom = ring.Pivot.y + ring.Metrics.Bottom;
            if (part.Pivot.y <= bottom + 0.02f)
            {
                return true; // the ring's own bottom flange is a continuous deck
            }

            Vector3 site = part.Pivot + (part.Rotation * rootLocalPoint);
            float inner = Mathf.Max(0.05f,
                ring.Metrics.Radius - PartCatalog.HullRingWallThickness(ring.Kind));
            Vector2 relative = new Vector2(site.x - ring.Pivot.x, site.z - ring.Pivot.z);
            float rho = relative.magnitude;
            if (rho > inner + 0.01f)
            {
                return false;
            }

            bool hasDeckPart = false;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (p.ParentIndex != hostIndex || Mathf.Abs(p.Pivot.y - part.Pivot.y) > 0.06f)
                {
                    continue;
                }

                if (p.Kind == PartKind.Floor)
                {
                    hasDeckPart = true;
                    float hole = p.FloorHole > 0f ? p.FloorHole : PartCatalog.FloorDefaultHole;
                    if (rho >= hole + capsule && rho <= inner - (capsule * 0.5f))
                    {
                        return true;
                    }
                }
                else if (p.Kind == PartKind.Shelf)
                {
                    hasDeckPart = true;
                    if (ChairPointOnShelf(p, relative, rho, capsule))
                    {
                        return true;
                    }
                }
            }

            // Floor/shelf parts placed after the chair are not in the list yet
            // (blueprint restore order): do not reject every candidate then.
            return !hasDeckPart;
        }

        /// <summary>Stand-up point inside a shelf's annular sector with capsule clearance from its walls and hole.</summary>
        private static bool ChairPointOnShelf(PlacedPart shelf, Vector2 relative, float rho, float capsule)
        {
            if (shelf.ShelfArc <= 0.01f)
            {
                return false;
            }

            float outer = Mathf.Max(0.05f, shelf.Metrics.Radius);
            float inner = Mathf.Max(0f, outer - shelf.ShelfDepth);
            if (rho < inner + capsule || rho > outer - capsule)
            {
                return false;
            }

            float half = Mathf.Clamp(shelf.ShelfArc / (2f * outer), 0f, Mathf.PI);
            if (half >= Mathf.PI - 1e-3f)
            {
                return true;
            }

            float angle = Mathf.Atan2(relative.y, relative.x) * Mathf.Rad2Deg;
            float margin = Mathf.Asin(Mathf.Clamp(capsule / Mathf.Max(rho, 0.01f), 0f, 1f)) * Mathf.Rad2Deg;
            float halfDeg = half * Mathf.Rad2Deg;
            float shelfDeg = shelf.ShelfAngle * Mathf.Rad2Deg;
            return Mathf.Abs(Mathf.DeltaAngle(shelfDeg, angle)) <= halfDeg - margin;
        }

        /// <summary>
        /// If the local player is seated on a seat that belongs to this part
        /// (a chair about to be removed, undone or replaced), stand up first so
        /// the controller never keeps a reference to a destroyed anchor.
        /// </summary>
        private void StandUpIfSeatedIn(PlacedPart part)
        {
            if (part == null || part.Visual == null || part.Visual.Root == null)
            {
                return;
            }

            CockpitSeat seat = part.Visual.Root.GetComponentInChildren<CockpitSeat>(true);
            if (seat == null)
            {
                return;
            }

            PlayerController player = FindAnyObjectByType<PlayerController>();
            if (player != null && player.SeatedSeat == seat)
            {
                player.StandUp();
            }
        }
    }
}
