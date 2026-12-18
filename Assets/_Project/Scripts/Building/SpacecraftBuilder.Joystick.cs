using Galilego.Universe;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// M-13 FLIGHT JOYSTICK placement (a part of SpacecraftBuilder).
    ///
    /// The joystick is interior furniture like the M-09 operator chair: it
    /// stands on a deck inside an installed hull ring (an M-07 floor plate, a
    /// carrying M-06 shelf, or the ring's own bottom flange), keeps a GLOBAL
    /// yaw (the aimed wall spot chooses only the position; MMB turns it in place
    /// in 90° steps) and is clamped so its whole rotated square footprint stays
    /// inside the bore. Only the wall-bound kinds (shelf, floor, ladder, TV)
    /// follow the ring wall.
    ///
    /// The joystick is a real part: 3.2 kg, an imported Joystick_Lever model
    /// with a box collider and a contact-zone box, saved in blueprints, launch
    /// history and undo. A placed joystick gets the runtime JoystickLever
    /// component in AddPart (ghosts, icons and previews stay plain models).
    /// </summary>
    public sealed partial class SpacecraftBuilder
    {
        private int joystickCandidateHost = -1;
        private Vector3 joystickCandidatePivot;
        private float joystickCandidateYaw;
        private bool joystickCandidateValid;

        /// <summary>Deck-under-reticle result for the joystick placement scan.</summary>
        private readonly struct JoystickDeckHit
        {
            public readonly int RingIndex;
            public readonly Vector3 Pivot;
            public readonly float Deck;
            public readonly bool FromShelf;

            public JoystickDeckHit(int ringIndex, Vector3 pivot, float deck, bool fromShelf)
            {
                RingIndex = ringIndex;
                Pivot = pivot;
                Deck = deck;
                FromShelf = fromShelf;
            }
        }

        private static Vector2[] JoystickCorners()
        {
            PartCatalog.JoystickTemplate joystick = PartCatalog.Joystick;
            float hw = (joystick != null ? joystick.Width : PartCatalog.JoystickFallbackWidth) * 0.5f;
            float hd = (joystick != null ? joystick.Depth : PartCatalog.JoystickFallbackWidth) * 0.5f;
            return new[]
            {
                new Vector2(-hw, -hd),
                new Vector2(hw, -hd),
                new Vector2(hw, hd),
                new Vector2(-hw, hd),
            };
        }

        private static Vector2 RotateJoystickPoint(Vector2 local, float yawDeg)
        {
            float rad = yawDeg * Mathf.Deg2Rad;
            float c = Mathf.Cos(rad);
            float s = Mathf.Sin(rad);
            return new Vector2((local.x * c) + (local.y * s), (-local.x * s) + (local.y * c));
        }

        /// <summary>Bounding-circle radius of the rotated joystick footprint, m.</summary>
        private static float JoystickFootprintRadius(float yawDeg)
        {
            PartCatalog.JoystickTemplate joystick = PartCatalog.Joystick;
            float hw = (joystick != null ? joystick.Width : PartCatalog.JoystickFallbackWidth) * 0.5f;
            float hd = (joystick != null ? joystick.Depth : PartCatalog.JoystickFallbackWidth) * 0.5f;
            Vector2[] corners = JoystickCorners();
            float max = 0f;
            for (int i = 0; i < corners.Length; i++)
            {
                Vector2 q = RotateJoystickPoint(corners[i], yawDeg);
                max = Mathf.Max(max, Mathf.Sqrt((q.x * q.x) + (q.y * q.y)));
            }

            return Mathf.Max(0.05f, max);
        }

        /// <summary>
        /// The joystick in hand: aim at a floor/shelf top and it stands at the
        /// reticle point, or aim at the inner wall of a ring and it stands next
        /// to that wall. Global yaw; MMB turns it in place in 90° steps.
        /// </summary>
        private void UpdateJoystickPlacement()
        {
            aim = default;
            ghostVisible = false;
            ghostValid = false;
            joystickCandidateHost = -1;
            joystickCandidateValid = false;

            if (ghost != null && ghost.Root != null)
            {
                ghost.Root.SetActive(false);
            }

            HideFairingSectionGhost();
            feedback.Hide();

            float yawDeg = PartCatalog.InteriorYawDegrees(PartKind.Joystick, 0f, rotatePendingDeg);
            bool wallMount = TryFindShelfMount(out ShelfMount mount);
            bool deckHit = TryFindJoystickDeckHit(yawDeg, out JoystickDeckHit hit);
            if (!wallMount && !deckHit)
            {
                aim.Visible = true;
                aim.Valid = false;
                aim.Name = PartCatalog.DisplayName(PartKind.Joystick);
                aim.Reason = "прицельтесь в пол/полку кольца или в его внутреннюю стенку";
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
                ringIndex = hit.RingIndex;
                ring = parts[ringIndex];
                inner = Mathf.Max(0.05f,
                    ring.Metrics.Radius - PartCatalog.HullRingWallThickness(ring.Kind));
                deck = hit.Deck;
                pivot = hit.Pivot;
                yaw = yawDeg;
                visualYaw = PartCatalog.InteriorYawDegrees(PartKind.Joystick, 0f, rotateVisualYawDeg);
                visualPivot = pivot;
                target = hit.FromShelf ? "Полка M-06" : "Пол M-07";
            }
            else
            {
                ringIndex = mount.RingIndex;
                ring = parts[ringIndex];
                inner = mount.InnerRadius;
                float angle = mount.Angle;
                float rho = Mathf.Max(0f, inner - JoystickFootprintRadius(yawDeg) - PartCatalog.JoystickWallGap);
                Vector3 planPivot = new Vector3(
                    ring.Pivot.x + (Mathf.Cos(angle) * rho),
                    0f,
                    ring.Pivot.z + (Mathf.Sin(angle) * rho));
                deck = JoystickDeckY(ring, mount.Pivot.y, planPivot, yawDeg, inner);
                pivot = new Vector3(planPivot.x, deck, planPivot.z);
                yaw = yawDeg;
                visualYaw = PartCatalog.InteriorYawDegrees(PartKind.Joystick, 0f, rotateVisualYawDeg);
                float visualRho = Mathf.Max(0f, inner - JoystickFootprintRadius(visualYaw) - PartCatalog.JoystickWallGap);
                visualPivot = new Vector3(
                    ring.Pivot.x + (Mathf.Cos(angle) * visualRho),
                    deck,
                    ring.Pivot.z + (Mathf.Sin(angle) * visualRho));
                target = ring.Kind == PartKind.HullRingWindow ? "Кольцо M-05W" : "Кольцо M-05";
            }

            PartMetrics metrics = PartCatalog.MeasureJoystick();
            joystickCandidateHost = ringIndex;
            joystickCandidatePivot = pivot;
            joystickCandidateYaw = yaw;

            string reason = null;
            float ceiling = ChairCeilingY(ring, deck);
            float headroom = ceiling - deck;
            if (inner < PartCatalog.JoystickMinBoreRadius)
            {
                reason = "кольцо узкое: нужно Ø ≥ "
                    + (2f * (PartCatalog.JoystickMinBoreRadius + 0.14f)).ToString("F1") + " м";
            }
            else if (headroom < PartCatalog.JoystickMinRingHeight)
            {
                reason = "низкий потолок: до потолка " + headroom.ToString("F2")
                    + " м, джойстику нужно " + PartCatalog.JoystickMinRingHeight.ToString("F2")
                    + " м — уберите крышку или опустите пол";
            }
            else if (!JoystickSpotFree(ring, pivot, deck, yawDeg))
            {
                reason = "место занято: кресло, джойстик, пол или полка";
            }

            joystickCandidateValid = reason == null;

            EnsureGhost(PartKind.Joystick, metrics, null);
            if (ghost != null && ghost.Root != null)
            {
                ghost.Root.transform.localPosition = visualPivot;
                ghost.Root.transform.localRotation = Quaternion.Euler(0f, visualYaw, 0f);
                ghost.Root.SetActive(true);
                ghost.SetMaterial(joystickCandidateValid ? ghostMaterial : invalidMaterial);
            }

            ghostVisible = true;
            ghostValid = joystickCandidateValid;
            lastPivot = pivot;
            lastMetrics = metrics;
            lastSnapFound = false;

            aim.Visible = true;
            aim.Valid = joystickCandidateValid;
            aim.Connected = false;
            aim.Fitted = false;
            aim.CanFit = false;
            aim.Name = PartCatalog.DisplayName(PartKind.Joystick);
            aim.TargetName = target;
            aim.Diameter = 0f;
            aim.NodeDiameter = 0f;
            aim.Reason = reason;
            feedback.Hide();
        }

        /// <summary>Nearest M-07 floor or M-06 shelf top under the reticle inside a hull ring.</summary>
        private bool TryFindJoystickDeckHit(float yawDeg, out JoystickDeckHit hit)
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
            float footRadius = JoystickFootprintRadius(yawDeg);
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
                bool cross = p.Kind == PartKind.Floor
                    ? BuildMath.RayFloor(p, origin, direction, out t)
                    : BuildMath.RayShelf(p, origin, direction, out t);
                if (!cross || t <= 0.02f || t >= bestT)
                {
                    continue;
                }

                Vector3 point = origin + (direction * t);
                if (Mathf.Abs(point.y - p.Pivot.y) > 0.001f)
                {
                    continue;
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

                float maxRho = inner - footRadius - PartCatalog.JoystickWallGap;
                if (maxRho < 0f)
                {
                    continue;
                }

                Vector3 radial = delta.sqrMagnitude > 1e-4f ? delta / rho : Vector3.right;
                float safeRho = Mathf.Clamp(rho, 0f, maxRho);
                Vector3 pivot = new Vector3(
                    ring.Pivot.x + (radial.x * safeRho),
                    p.Pivot.y,
                    ring.Pivot.z + (radial.z * safeRho));
                if (p.Kind == PartKind.Shelf && !JoystickFootprintOnShelf(p, ring, pivot, yawDeg))
                {
                    continue;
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

            hit = new JoystickDeckHit(bestRing, bestPivot, bestDeck, bestShelf);
            return true;
        }

        // ─── Footprint geometry (global orientation) ────────────────────────

        private static float JoystickClosestRadiusSquared(Vector2 pivotFromRing, float yawDeg, float halfW, float halfD)
        {
            float rad = yawDeg * Mathf.Deg2Rad;
            float c = Mathf.Cos(rad);
            float s = Mathf.Sin(rad);
            float relX = -pivotFromRing.x;
            float relZ = -pivotFromRing.y;
            float lx = (relX * c) - (relZ * s);
            float lz = (relX * s) + (relZ * c);
            float cx = Mathf.Clamp(lx, -halfW, halfW);
            float cz = Mathf.Clamp(lz, -halfD, halfD);
            float dx = lx - cx;
            float dz = lz - cz;
            return (dx * dx) + (dz * dz);
        }

        /// <summary>True when the whole rotated square base stands on the shelf sector.</summary>
        private static bool JoystickFootprintOnShelf(PlacedPart shelf, PlacedPart ring, Vector3 pivot, float yawDeg)
        {
            if (shelf.Kind != PartKind.Shelf || shelf.ShelfArc <= 0.01f)
            {
                return false;
            }

            PartCatalog.JoystickTemplate joystick = PartCatalog.Joystick;
            float hw = (joystick != null ? joystick.Width : PartCatalog.JoystickFallbackWidth) * 0.5f;
            float hd = (joystick != null ? joystick.Depth : PartCatalog.JoystickFallbackWidth) * 0.5f;
            float outer = Mathf.Max(0.05f, shelf.Metrics.Radius);
            float inner = Mathf.Max(0f, outer - shelf.ShelfDepth);
            float half = Mathf.Clamp(shelf.ShelfArc / (2f * outer), 0f, Mathf.PI);
            float outer2 = (outer + 1e-4f) * (outer + 1e-4f);
            float inner2 = Mathf.Max(0f, inner - 1e-4f) * Mathf.Max(0f, inner - 1e-4f);
            Vector2 relPivot = new Vector2(pivot.x - ring.Pivot.x, pivot.z - ring.Pivot.z);
            float halfDeg = half * Mathf.Rad2Deg;
            float shelfDeg = shelf.ShelfAngle * Mathf.Rad2Deg;
            bool fullRing = half >= Mathf.PI - 1e-3f;

            Vector2[] corners = JoystickCorners();
            for (int i = 0; i < corners.Length; i++)
            {
                Vector2 q = RotateJoystickPoint(corners[i], yawDeg);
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

            return JoystickClosestRadiusSquared(relPivot, yawDeg, hw, hd) >= inner2;
        }

        /// <summary>Any overlap between the rotated joystick footprint and a shelf sector.</summary>
        private static bool JoystickFootprintOverlapsShelf(PlacedPart shelf, PlacedPart ring, Vector3 pivot, float yawDeg)
        {
            if (shelf.Kind != PartKind.Shelf || shelf.ShelfArc <= 0.01f)
            {
                return false;
            }

            PartCatalog.JoystickTemplate joystick = PartCatalog.Joystick;
            float hw = (joystick != null ? joystick.Width : PartCatalog.JoystickFallbackWidth) * 0.5f;
            float hd = (joystick != null ? joystick.Depth : PartCatalog.JoystickFallbackWidth) * 0.5f;
            float outer = Mathf.Max(0.05f, shelf.Metrics.Radius);
            float inner = Mathf.Max(0f, outer - shelf.ShelfDepth);
            float half = Mathf.Clamp(shelf.ShelfArc / (2f * outer), 0f, Mathf.PI);
            float halfDeg = half * Mathf.Rad2Deg;
            float shelfDeg = shelf.ShelfAngle * Mathf.Rad2Deg;
            bool fullRing = half >= Mathf.PI - 1e-3f;

            Vector2 relPivot = new Vector2(pivot.x - ring.Pivot.x, pivot.z - ring.Pivot.z);
            float footprintRadius = JoystickFootprintRadius(yawDeg);
            if (relPivot.magnitude > outer + footprintRadius + 0.01f)
            {
                return false;
            }

            // A 5×5 grid over the square base: any hint of the base inside the
            // shelf's annulus (+ arc, unless it is a full ring) is an overlap.
            for (int ix = 0; ix <= 4; ix++)
            {
                for (int iz = 0; iz <= 4; iz++)
                {
                    float lx = ((-1f + (ix * 0.5f)) * hw);
                    float lz = ((-1f + (iz * 0.5f)) * hd);
                    Vector2 q = RotateJoystickPoint(new Vector2(lx, lz), yawDeg);
                    float wx = relPivot.x + q.x;
                    float wz = relPivot.y + q.y;
                    float wr = Mathf.Sqrt((wx * wx) + (wz * wz));
                    if (wr < inner - 1e-4f || wr > outer + 1e-4f)
                    {
                        continue;
                    }

                    if (fullRing
                        || Mathf.Abs(Mathf.DeltaAngle(shelfDeg, Mathf.Atan2(wz, wx) * Mathf.Rad2Deg)) <= halfDeg)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private float JoystickDeckY(PlacedPart ring, float aimY, Vector3 pivotPlan, float yawDeg, float inner)
        {
            float baseY = ring.Pivot.y + ring.Metrics.Bottom;
            float aimDeck = HighestJoystickDeck(ring, aimY + ChairDeckReach, pivotPlan, yawDeg, baseY);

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
                if (inside)
                {
                    float playerDeck = HighestJoystickDeck(ring, eye.y - 1.0f, pivotPlan, yawDeg, baseY);
                    if (eye.y - playerDeck <= 3.0f)
                    {
                        return playerDeck;
                    }
                }
            }

            return aimDeck;
        }

        private float HighestJoystickDeck(PlacedPart ring, float maxY, Vector3 pivotPlan,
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
                bool shelf = p.Kind == PartKind.Shelf && JoystickFootprintOnShelf(p, ring, pivotPlan, yawDeg);
                if (!floor && !shelf)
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

        private bool JoystickSpotFree(PlacedPart ring, Vector3 pivot, float deck, float yawDeg)
        {
            PartCatalog.JoystickTemplate joystick = PartCatalog.Joystick;
            float height = joystick != null ? joystick.Metrics.Height : PartCatalog.JoystickFallbackHeight;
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
                    if (Mathf.Abs(p.Pivot.y - deck) < 0.6f && (dx * dx) + (dz * dz) < 0.58f * 0.58f)
                    {
                        return false;
                    }

                    continue;
                }

                if (p.Kind == PartKind.Joystick)
                {
                    float dx = p.Pivot.x - pivot.x;
                    float dz = p.Pivot.z - pivot.z;
                    if (Mathf.Abs(p.Pivot.y - deck) < 0.6f && (dx * dx) + (dz * dz) < 0.42f * 0.42f)
                    {
                        return false;
                    }

                    continue;
                }

                if (p.Kind == PartKind.Floor)
                {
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
                float shelfBottom = p.Pivot.y - Mathf.Max(p.Metrics.Height, 0.274f);
                if (shelfTop < deck + 0.05f || shelfBottom > top - 0.02f)
                {
                    continue;
                }

                if (JoystickFootprintOverlapsShelf(p, ring, pivot, yawDeg))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>RMB on a free deck spot: install the joystick as a real draft part.</summary>
        private void PlaceJoystick()
        {
            if (!joystickCandidateValid || joystickCandidateHost < 0 || joystickCandidateHost >= parts.Count)
            {
                return;
            }

            PlacedPart ring = parts[joystickCandidateHost];
            if (!PartCatalog.IsHullRing(ring.Kind))
            {
                return;
            }

            if (!JoystickSpotFree(ring, joystickCandidatePivot, joystickCandidatePivot.y, joystickCandidateYaw))
            {
                Debug.LogWarning("[Build] джойстик M-13: место занято, установка отменена");
                return;
            }

            PartMetrics metrics = PartCatalog.MeasureJoystick();
            PlacedPart part = AddPart(
                PartKind.Joystick, metrics, joystickCandidatePivot, joystickCandidateHost, false,
                null, Quaternion.Euler(0f, joystickCandidateYaw, 0f), radial: true);
            if (part == null)
            {
                return;
            }

            CancelPartDrag();
            FinishPlacementKeepShape();
            HideGhost();
            feedback.Hide();
            Debug.Log(string.Format(
                "[Build] джойстик M-13: {0:F1} кг, глобальный поворот {1:F0}°, настил y = {2:F2} м",
                metrics.MassKg, Mathf.Repeat(joystickCandidateYaw, 360f), joystickCandidatePivot.y));
        }

        /// <summary>Attach the runtime control to a placed joystick (ghosts never reach AddPart).</summary>
        private void ConfigureJoystick(PlacedPart part)
        {
            if (part == null || part.Visual == null || part.Visual.Root == null)
            {
                return;
            }

            JoystickLever lever = part.Visual.Root.GetComponent<JoystickLever>();
            if (lever == null)
            {
                lever = part.Visual.Root.AddComponent<JoystickLever>();
            }

            lever.Initialize();
        }
    }
}
