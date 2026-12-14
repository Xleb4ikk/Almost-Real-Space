using Galilego.Spacecraft;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// M-09 OPERATOR CHAIR placement (a part of SpacecraftBuilder).
    ///
    /// The chair is interior furniture, not a stack node: it stands on the deck
    /// inside an already placed hull ring, with its back to the wall and facing
    /// the ring axis. The player takes the chair into the hotbar, aims at the
    /// INNER wall of the ring and presses RMB:
    ///   * the deck is the highest M-07 floor plate of that ring at or below the
    ///     aim, otherwise the ring's own bottom (the top of the part below);
    ///   * the chair is turned to face the axis — its pedestal sits ChairWallGap
    ///     off the wall, so the leaning backrest does not cut into the liner.
    ///
    /// The chair is a real part of the vessel: mass and inertia come from the
    /// measured model, the visual carries one box collider, and blueprints,
    /// history and undo keep its position and facing.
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

        /// <summary>A chair deck under the reticle: the part and the placement point on it.</summary>
        private readonly struct ChairDeckHit
        {
            public readonly int RingIndex;
            public readonly Vector3 Pivot;
            public readonly float Deck;
            public readonly float Yaw;
            public readonly bool FromShelf;

            public ChairDeckHit(int ringIndex, Vector3 pivot, float deck, float yaw, bool fromShelf)
            {
                RingIndex = ringIndex;
                Pivot = pivot;
                Deck = deck;
                Yaw = yaw;
                FromShelf = fromShelf;
            }
        }

        /// <summary>
        /// The chair in hand: aim at a floor/shelf top and the chair stands where
        /// the reticle points, facing the player; aiming at the inner wall of a
        /// ring puts it back to that wall, facing the axis.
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

            bool wallMount = TryFindShelfMount(out ShelfMount mount);
            bool deckHit = TryFindChairDeckHit(out ChairDeckHit hit);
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
            float angle;
            float deck;
            float yaw;
            Vector3 pivot;
            float visualYaw;
            Vector3 visualPivot;
            string target;
            if (deckHit)
            {
                // The reticle is on a floor/shelf top: the chair stands exactly
                // there and faces the player. The hit is already clamped so the
                // leaning backrest stays inside the bore.
                ringIndex = hit.RingIndex;
                ring = parts[ringIndex];
                inner = Mathf.Max(0.05f,
                    ring.Metrics.Radius - PartCatalog.HullRingWallThickness(ring.Kind));
                deck = hit.Deck;
                pivot = hit.Pivot;
                float dx = pivot.x - ring.Pivot.x;
                float dz = pivot.z - ring.Pivot.z;
                angle = Mathf.Abs(dx) + Mathf.Abs(dz) > 1e-4f ? Mathf.Atan2(dz, dx) : 0f;
                // Middle-button rotation spins the chair in place on the deck.
                yaw = hit.Yaw + rotatePendingDeg;
                visualYaw = hit.Yaw + rotateVisualYawDeg;
                visualPivot = pivot;
                target = hit.FromShelf ? "Полка M-06" : "Пол M-07";
            }
            else
            {
                // The reticle is on the ring wall: back to the wall, facing the axis.
                ringIndex = mount.RingIndex;
                ring = parts[ringIndex];
                inner = mount.InnerRadius;
                // Middle-button rotation moves the wall-mounted chair around the ring.
                angle = mount.Angle - (rotatePendingDeg * Mathf.Deg2Rad);
                deck = ChairDeckY(ring, mount.Pivot.y, angle);
                float rho = Mathf.Max(0f, PartCatalog.ChairTangentRadius(inner));
                pivot = new Vector3(
                    ring.Pivot.x + (Mathf.Cos(angle) * rho),
                    deck,
                    ring.Pivot.z + (Mathf.Sin(angle) * rho));
                yaw = ChairYawFacingAxis(angle);
                float visualAngle = mount.Angle - (rotateVisualYawDeg * Mathf.Deg2Rad);
                visualYaw = ChairYawFacingAxis(visualAngle);
                visualPivot = new Vector3(
                    ring.Pivot.x + (Mathf.Cos(visualAngle) * rho),
                    ChairDeckY(ring, mount.Pivot.y, visualAngle),
                    ring.Pivot.z + (Mathf.Sin(visualAngle) * rho));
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
            else if (!ChairSpotFree(ring, pivot, deck, angle, inner))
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
        /// parent is a hull ring. The chair's base is kept on the deck and its
        /// backrest inside the bore (the pivot is pulled in from the wall by the
        /// rear reach); the chair faces the player.
        /// </summary>
        private bool TryFindChairDeckHit(out ChairDeckHit hit)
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
            Vector3 bestPoint = default;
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
                float dx = point.x - ring.Pivot.x;
                float dz = point.z - ring.Pivot.z;
                float rho = Mathf.Sqrt((dx * dx) + (dz * dz));
                if (rho > inner + 0.01f)
                {
                    continue;
                }

                float angle = Mathf.Atan2(dz, dx);
                if (p.Kind == PartKind.Shelf && !IsChairDeckShelf(p, angle))
                {
                    continue;                            // the base would overhang the ledge
                }

                bestRing = p.ParentIndex;
                bestT = t;
                bestPoint = point;
                bestDeck = p.Pivot.y;
                bestShelf = p.Kind == PartKind.Shelf;
            }

            if (bestRing < 0)
            {
                return false;
            }

            PlacedPart host = parts[bestRing];
            float bore = Mathf.Max(0.05f,
                host.Metrics.Radius - PartCatalog.HullRingWallThickness(host.Kind));
            float maxRho = Mathf.Max(0f, PartCatalog.ChairTangentRadius(bore));
            Vector3 delta = bestPoint - host.Pivot;
            delta.y = 0f;
            Vector3 radial = delta.sqrMagnitude > 1e-4f ? delta.normalized : Vector3.right;
            // Whole 0.1 m from the ring axis, so two chairs at the same "radius"
            // really are at the same radius.
            float safeRho = BuildGrid.ClampToGrid(delta.magnitude, 0f, maxRho);
            Vector3 pivot = new Vector3(
                host.Pivot.x + (radial.x * safeRho),
                bestDeck,
                host.Pivot.z + (radial.z * safeRho));

            // Face the player: a chair dropped on a deck looks wrong from behind.
            Vector3 toEye = origin - pivot;
            toEye.y = 0f;
            float yaw = toEye.sqrMagnitude > 0.04f
                ? Mathf.Atan2(toEye.x, toEye.z) * Mathf.Rad2Deg
                : ChairYawFacingAxis(Mathf.Atan2(radial.z, radial.x));

            hit = new ChairDeckHit(bestRing, pivot, bestDeck, yaw, bestShelf);
            return true;
        }

        /// <summary>
        /// Yaw that turns the chair's authored +Z (front) toward the ring axis.
        /// The mount angle points from the axis to the wall, so the inward
        /// direction is its opposite.
        /// </summary>
        private static float ChairYawFacingAxis(float outwardAngle)
        {
            return Mathf.Atan2(-Mathf.Cos(outwardAngle), -Mathf.Sin(outwardAngle)) * Mathf.Rad2Deg;
        }

        /// <summary>
        /// The deck the chair stands on. When the player is inside the ring, it is
        /// the support under the PLAYER'S feet — looking down through a floor hatch
        /// (or below the floor plate) must not drop the chair to a lower level.
        /// Otherwise it is the highest support at or below the aim. Both floor
        /// plates (M-07) and shelves (M-06) count; see IsChairDeckShelf.
        /// </summary>
        private float ChairDeckY(PlacedPart ring, float aimY, float angle)
        {
            float baseY = ring.Pivot.y + ring.Metrics.Bottom;
            float aimDeck = HighestChairDeck(ring, aimY + ChairDeckReach, angle, baseY);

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
                    float playerDeck = HighestChairDeck(ring, eye.y - 1.0f, angle, baseY);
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
        private float HighestChairDeck(PlacedPart ring, float maxY, float angle, float baseY)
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
                if (!floor && !IsChairDeckShelf(p, angle))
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
        /// lid (HullCaps = Always / at launch). The OPEN top rim of a ring is not
        /// a ceiling: a chair may stand on a high floor and rise above the rim,
        /// and RefreshHullCaps then leaves the launch lid off that ring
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
        /// An M-06 shelf that can serve as the chair's deck: the base sits fully on
        /// the annular sector — the radial depth reaches the base's front edge and
        /// the arc covers the whole footprint. A complete deck ring (arc = 2πR) is
        /// the common case; a short work ledge only counts when the chair is well
        /// inside its angles.
        /// </summary>
        private static bool IsChairDeckShelf(PlacedPart shelf, float angle)
        {
            if (shelf.Kind != PartKind.Shelf || shelf.ShelfArc <= 0.01f)
            {
                return false;
            }

            PartCatalog.ChairTemplate chair = PartCatalog.Chair;
            float baseRadius = chair != null ? chair.BaseRadius : 0.36f;
            float wall = Mathf.Max(0.05f, shelf.Metrics.Radius);   // host bore = outer edge
            float rho = PartCatalog.ChairTangentRadius(wall);
            float innerEdge = rho - baseRadius;                    // innermost point of the base
            if (shelf.ShelfDepth + 0.02f < wall - innerEdge)
            {
                return false;                                      // base overhangs the free edge
            }

            float half = Mathf.Clamp(shelf.ShelfArc / (2f * wall), 0f, Mathf.PI);
            if (half >= Mathf.PI - 1e-3f)
            {
                return true;                                       // complete deck ring
            }

            float halfBase = Mathf.Atan2(baseRadius, Mathf.Max(0.1f, rho));
            float delta = Mathf.Abs(Mathf.DeltaAngle(
                shelf.ShelfAngle * Mathf.Rad2Deg, angle * Mathf.Rad2Deg)) * Mathf.Deg2Rad;
            return delta <= half - halfBase;
        }

        /// <summary>
        /// The spot is free: no other chair on the same deck within ChairSpacing,
        /// no floor plate cutting through the chair's height band, and no shelf
        /// arc over it. A shelf or a higher deck above the chair's head is fine.
        /// </summary>
        private bool ChairSpotFree(PlacedPart ring, Vector3 pivot, float deck, float angle, float inner)
        {
            PartCatalog.ChairTemplate chair = PartCatalog.Chair;
            float height = chair != null ? chair.Metrics.Height : PartCatalog.ChairFallbackHeight;
            float rho = Mathf.Max(0.1f, PartCatalog.ChairTangentRadius(inner));
            float halfAngle = Mathf.Atan2((chair != null ? chair.BaseRadius : 0.36f), rho);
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

                float hostRadius = Mathf.Max(0.05f, p.Metrics.Radius);
                float otherHalf = Mathf.Clamp(p.ShelfArc / (2f * hostRadius), 0f, Mathf.PI);
                float delta = Mathf.Abs(Mathf.DeltaAngle(
                    p.ShelfAngle * Mathf.Rad2Deg, angle * Mathf.Rad2Deg)) * Mathf.Deg2Rad;
                if (delta < otherHalf + halfAngle)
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

            float inner = Mathf.Max(0.05f,
                ring.Metrics.Radius - PartCatalog.HullRingWallThickness(ring.Kind));
            float angle = Mathf.Atan2(
                chairCandidatePivot.z - ring.Pivot.z,
                chairCandidatePivot.x - ring.Pivot.x);
            if (!ChairSpotFree(ring, chairCandidatePivot, chairCandidatePivot.y, angle, inner))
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
                "[Build] кресло M-09: {0:F0} кг, лицом к оси кольца, на настиле y = {1:F2} м",
                metrics.MassKg, chairCandidatePivot.y));
        }
    }
}
