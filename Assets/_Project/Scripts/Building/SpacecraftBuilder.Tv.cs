using Galilego.Spacecraft;
using Galilego.Tablet;
using Galilego.UI;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// M-12 WALL TELEVISION placement (a part of SpacecraftBuilder).
    ///
    /// The TV is a thin curved flat panel mounted on the INNER wall of an
    /// installed hull ring: its bend radius follows the ring's bore radius, its
    /// height and angle follow the aimed wall point (clamped to the rims and
    /// snapped to the 0.1 m lattice). It is never mounted over the glazing of
    /// an M-05W: the full footprint is tested against the same window layout
    /// the ring mesh is cut from. Overlapping an existing TV is refused.
    ///
    /// The panel shows the ship data tablet by default. While the hand is empty
    /// in build mode, aiming at a placed TV and pressing RMB toggles it to the
    /// navigation screen and back (the mode is part of the draft, blueprints,
    /// launch history and undo/redo). During flight the TV behaves as a normal
    /// interactive screen.
    /// </summary>
    public sealed partial class SpacecraftBuilder
    {
        private readonly struct TvMount
        {
            /// <summary>Ring centre on its bottom face (site axes).</summary>
            public readonly Vector3 BaseCenter;
            public readonly int RingIndex;
            public readonly float Angle;
            public readonly float InnerRadius;
            public readonly float RingHeight;
            public readonly float Surface;

            public TvMount(Vector3 baseCenter, int ringIndex, float angle, float innerRadius,
                float ringHeight, float surface)
            {
                BaseCenter = baseCenter;
                RingIndex = ringIndex;
                Angle = angle;
                InnerRadius = innerRadius;
                RingHeight = ringHeight;
                Surface = surface;
            }
        }

        private int tvCandidateHost = -1;
        private Vector3 tvCandidatePivot;
        private float tvCandidateAngle;
        private float tvCandidateYaw;
        private float tvCandidateInner;
        private bool tvCandidateValid;

        // Placed TV under the crosshair while the hand is empty (-1 — none):
        // RMB toggles the data / navigation screen.
        private int tvAimTarget = -1;
        private GUIStyle tvPromptStyle;

        // ─── Placement ──────────────────────────────────────────────────────

        /// <summary>
        /// The TV in hand: aim at the inner wall of a hull ring, show the bent
        /// panel at the aimed height/angle, green when it fits, red otherwise.
        /// </summary>
        private void UpdateTvPlacement()
        {
            aim = default;
            ghostVisible = false;
            ghostValid = false;
            tvCandidateHost = -1;
            tvCandidateValid = false;

            if (ghost != null && ghost.Root != null)
            {
                ghost.Root.SetActive(false);
            }

            HideFairingSectionGhost();
            feedback.Hide();

            if (!TryFindTvMount(out TvMount mount))
            {
                aim.Visible = true;
                aim.Valid = false;
                aim.Name = PartCatalog.DisplayName(PartKind.Tv);
                aim.Reason = "прицельтесь во внутреннюю стенку кольца M-05/M-05W";
                return;
            }

            PlacedPart host = parts[mount.RingIndex];
            float inner = mount.InnerRadius;
            float angle = mount.Angle - (rotatePendingDeg * Mathf.Deg2Rad);
            float yaw = PartCatalog.InteriorYawDegrees(PartKind.Tv, mount.Angle, rotatePendingDeg);
            float visualYaw = PartCatalog.InteriorYawDegrees(
                PartKind.Tv, mount.Angle, rotateVisualYawDeg);
            float height = TvMesh.Height;
            string target = host.Kind == PartKind.HullRingWindow ? "Кольцо M-05W" : "Кольцо M-05";

            string reason = null;
            if (inner < TvMesh.MinBoreRadius)
            {
                reason = "кольцо узкое: нужен обод Ø ≥ " + (2f * TvMesh.MinBoreRadius).ToString("F1") + " м";
            }
            else if (mount.RingHeight < PartCatalog.TvMinRingHeight)
            {
                reason = "кольцо низкое: нужно H ≥ " + PartCatalog.TvMinRingHeight.ToString("F2") + " м";
            }

            float minCenter = TvMesh.RimMargin + (height * 0.5f);
            float maxCenter = mount.RingHeight - TvMesh.RimMargin - (height * 0.5f);
            float centerRel = BuildGrid.ClampToGrid(mount.Surface, minCenter, maxCenter);
            Vector3 pivot = mount.BaseCenter + new Vector3(0f, centerRel, 0f);

            if (reason == null && TvGlassOverlap(host, angle, centerRel, inner, host.WindowShare))
            {
                reason = "на стекле не вешается — выберите металлическую стенку";
                target += " · стекло";
            }

            if (reason == null && !TvSpotFree(mount.RingIndex, angle, centerRel, inner))
            {
                reason = "на этом месте уже висит телевизор";
            }

            tvCandidateHost = mount.RingIndex;
            tvCandidatePivot = pivot;
            tvCandidateAngle = angle;
            tvCandidateYaw = yaw;
            tvCandidateInner = inner;
            tvCandidateValid = reason == null;

            PartMetrics metrics = PartCatalog.MeasureTv(inner);
            EnsureGhost(PartKind.Tv, metrics, null);
            if (ghost != null && ghost.Root != null)
            {
                ghost.Root.transform.localPosition = pivot;
                ghost.Root.transform.localRotation = Quaternion.Euler(0f, visualYaw, 0f);
                ghost.Root.SetActive(true);
                ghost.SetMaterial(tvCandidateValid ? ghostMaterial : invalidMaterial);
            }

            ghostVisible = true;
            ghostValid = tvCandidateValid;
            lastPivot = pivot;
            lastMetrics = metrics;
            lastSnapFound = false;
            lastRotation = Quaternion.Euler(0f, yaw, 0f);

            aim.Visible = true;
            aim.Valid = tvCandidateValid;
            aim.Connected = false;
            aim.Fitted = false;
            aim.CanFit = false;
            aim.Name = PartCatalog.DisplayName(PartKind.Tv);
            aim.TargetName = target;
            aim.Diameter = 0f;
            aim.NodeDiameter = 0f;
            aim.Reason = reason;
            feedback.Hide();
        }

        /// <summary>
        /// The hull ring whose inner wall the reticle hits, nearest along the ray,
        /// with the raw aimed height and angle. A solid part in front blocks the
        /// mount; rings and thin radial furniture do not.
        /// </summary>
        private bool TryFindTvMount(out TvMount mount)
        {
            mount = default;
            Camera camera = Camera.main;
            if (camera == null || Zone == null)
            {
                return false;
            }

            Vector3 rayOrigin = Zone.RenderToSite(camera.transform.position);
            Vector3 rayDirection = Zone.transform.InverseTransformDirection(camera.transform.forward);

            int best = -1;
            float bestT = BuildMath.SnapReach;
            float bestAngle = 0f;
            float bestSurface = 0f;
            float bestInner = 0f;
            float bestHeight = 0f;
            Vector3 bestBase = default;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (!PartCatalog.IsHullRing(p.Kind))
                {
                    continue;
                }

                Vector3 baseCenter = p.Pivot + new Vector3(0f, p.Metrics.Bottom, 0f);
                float inner = Mathf.Max(0.05f,
                    p.Metrics.Radius - PartCatalog.HullRingWallThickness(p.Kind));
                if (!BuildMath.RayHollowCylinder(rayOrigin, rayDirection, baseCenter,
                        p.Metrics.Radius, inner, p.Metrics.Height, out float t)
                    || t <= 0f || t > bestT)
                {
                    continue;
                }

                // Only the bore wall is a mount: aiming from outside at the skin
                // or an end lip must not put a TV through the wall.
                Vector3 hit = rayOrigin + (rayDirection * t);
                float dx = hit.x - baseCenter.x;
                float dz = hit.z - baseCenter.z;
                float rho = Mathf.Sqrt((dx * dx) + (dz * dz));
                if (Mathf.Abs(rho - inner) > 0.035f)
                {
                    continue;
                }

                best = i;
                bestT = t;
                bestAngle = Mathf.Atan2(dz, dx);
                bestSurface = hit.y - baseCenter.y;
                bestInner = inner;
                bestHeight = p.Metrics.Height;
                bestBase = baseCenter;
            }

            if (best < 0)
            {
                return false;
            }

            // A solid part in front of the wall wins (aiming through a tank).
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (i == best || p.Radial || PartCatalog.IsHullRing(p.Kind)
                    || p.Kind == PartKind.Shelf || p.Kind == PartKind.Floor)
                {
                    continue;
                }

                Vector3 baseCenter = p.Pivot + new Vector3(0f, p.Metrics.Bottom, 0f);
                if (BuildMath.RayFrustum(rayOrigin, rayDirection, baseCenter,
                        p.Metrics.Radius, p.Metrics.TopRadius, p.Metrics.Height, out float t)
                    && t < bestT - 0.05f)
                {
                    return false;
                }
            }

            mount = new TvMount(bestBase, best, bestAngle, bestInner, bestHeight, bestSurface);
            return true;
        }

        /// <summary>Install the television the ghost shows (right click).</summary>
        private void PlaceTv()
        {
            if (!tvCandidateValid || tvCandidateHost < 0 || tvCandidateHost >= parts.Count)
            {
                return;
            }

            PlacedPart host = parts[tvCandidateHost];
            float centerRel = tvCandidatePivot.y - (host.Pivot.y + host.Metrics.Bottom);
            if (TvGlassOverlap(host, tvCandidateAngle, centerRel, tvCandidateInner, host.WindowShare)
                || !TvSpotFree(tvCandidateHost, tvCandidateAngle, centerRel, tvCandidateInner))
            {
                Debug.LogWarning("[Build] телевизор M-12: место занято или стекло, установка отменена");
                return;
            }

            PartMetrics metrics = PartCatalog.MeasureTv(tvCandidateInner);
            PlacedPart part = AddPart(
                PartKind.Tv, metrics, tvCandidatePivot, tvCandidateHost, false,
                null, Quaternion.Euler(0f, tvCandidateYaw, 0f),
                radial: true, group: 0, tvMode: TvScreenController.ModeData);
            if (part == null)
            {
                return;
            }

            FinishPlacementKeepShape();
            Debug.Log(string.Format(
                "[Build] поставлен телевизор M-12: обод {0:F2} м, дуга {1:F1}°, высота {2:F2} м",
                tvCandidateInner * 2f, tvCandidateAngle * Mathf.Rad2Deg, centerRel));
        }

        // ─── Glass / overlap tests ──────────────────────────────────────────

        /// <summary>
        /// True when any part of the panel's footprint lands on the glazing (or
        /// its frame) of an M-05W ring. The ring mesh and this test share the
        /// same HullRingMesh.IsGlassAt layout, so the visual and the rule agree.
        /// </summary>
        internal static bool TvGlassOverlap(PlacedPart ring, float angle, float centerRel,
            float innerRadius, float windowShare)
        {
            if (ring == null || ring.Kind != PartKind.HullRingWindow)
            {
                return false;
            }

            // Ring local angle = site angle + ring yaw (same convention as the
            // ring aim in FindAimedHullRingIndex).
            float local = angle + (ring.Rotation.eulerAngles.y * Mathf.Deg2Rad);
            float half = TvMesh.HalfAngle(innerRadius) + (0.015f / Mathf.Max(0.05f, innerRadius));
            float halfH = (TvMesh.Height * 0.5f) + 0.01f;
            for (int ix = 0; ix <= 6; ix++)
            {
                float fx = ((ix / 6f) * 2f) - 1f;
                float a = local + (fx * half);
                for (int iy = 0; iy <= 2; iy++)
                {
                    float fy = ((iy / 2f) * 2f) - 1f;
                    float y = centerRel + (fy * halfH);
                    if (HullRingMesh.IsGlassAt(ring.Metrics.Radius, ring.Metrics.Height,
                            windowShare, a, y))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>True when a mounted TV on this ring would cover glass at the given share.</summary>
        internal bool TvBlocksWindowShare(int ringIndex, float windowShare)
        {
            if (ringIndex < 0 || ringIndex >= parts.Count || parts[ringIndex].Kind != PartKind.HullRingWindow)
            {
                return false;
            }

            PlacedPart ring = parts[ringIndex];
            float baseY = ring.Pivot.y + ring.Metrics.Bottom;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (p.Kind != PartKind.Tv || p.ParentIndex != ringIndex)
                {
                    continue;
                }

                Vector3 dir = p.Rotation * Vector3.right;
                float angle = Mathf.Atan2(dir.z, dir.x);
                if (TvGlassOverlap(ring, angle, p.Pivot.y - baseY, p.Metrics.Radius, windowShare))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>A new panel must not cover an existing TV on the same ring.</summary>
        private bool TvSpotFree(int hostIndex, float angle, float centerRel, float innerRadius)
        {
            if (hostIndex < 0 || hostIndex >= parts.Count)
            {
                return true;
            }

            PlacedPart ring = parts[hostIndex];
            float baseY = ring.Pivot.y + ring.Metrics.Bottom;
            float half = TvMesh.HalfAngle(innerRadius);
            float gapAngle = 0.035f / Mathf.Max(0.05f, innerRadius);
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (p.Kind != PartKind.Tv || p.ParentIndex != hostIndex)
                {
                    continue;
                }

                Vector3 dir = p.Rotation * Vector3.right;
                float otherAngle = Mathf.Atan2(dir.z, dir.x);
                float delta = Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg, otherAngle * Mathf.Rad2Deg)) * Mathf.Deg2Rad;
                float otherHalf = TvMesh.HalfAngle(Mathf.Max(TvMesh.MinBoreRadius, p.Metrics.Radius));
                float otherRel = p.Pivot.y - baseY;
                bool angular = delta < (half + otherHalf + gapAngle);
                bool vertical = Mathf.Abs(centerRel - otherRel) < (TvMesh.Height + 0.03f);
                if (angular && vertical)
                {
                    return false;
                }
            }

            return true;
        }

        // ─── Build-mode RMB: switch data ↔ navigation ───────────────────────

        /// <summary>
        /// The placed television under the reticle centre, or -1. Uses the same
        /// analytic part raycast as the part picker, so the panel in front of
        /// the ring wall wins the hit.
        /// </summary>
        private int FindAimedTvIndex()
        {
            if (PhysicsOn || Zone == null || parts.Count == 0)
            {
                return -1;
            }

            Camera camera = Camera.main;
            if (camera == null)
            {
                return -1;
            }

            Vector3 rayOrigin = Zone.RenderToSite(camera.transform.position);
            Vector3 rayDirection = Zone.transform.InverseTransformDirection(camera.transform.forward);
            pickDirections[0] = rayDirection;
            if (aimVotes.Length < parts.Count)
            {
                aimVotes = new int[Mathf.Max(16, parts.Count)];
            }

            if (BuildMath.TryRaycastParts(parts, rayOrigin, pickDirections, aimVotes,
                    BuildMath.SnapReach, out int index, out _)
                && index >= 0 && index < parts.Count && parts[index].Kind == PartKind.Tv)
            {
                return index;
            }

            return -1;
        }

        /// <summary>
        /// Toggle the placed TV between the ship data screen and the navigation
        /// screen. Build mode only: in flight the screen belongs to the player.
        /// </summary>
        public bool ToggleTvMode(int index)
        {
            if (PhysicsOn || index < 0 || index >= parts.Count || parts[index].Kind != PartKind.Tv)
            {
                return false;
            }

            PlacedPart part = parts[index];
            int next = part.TvMode == TvScreenController.ModeNavigation
                ? TvScreenController.ModeData
                : TvScreenController.ModeNavigation;
            part.TvMode = next;

            TvScreenController controller = part.Visual != null && part.Visual.Root != null
                ? part.Visual.Root.GetComponent<TvScreenController>()
                : null;
            if (controller != null)
            {
                controller.SetMode(next);
            }

            Debug.Log("[Build] телевизор M-12: " + (next == TvScreenController.ModeNavigation
                ? "навигационный экран" : "экран данных корабля"));
            return true;
        }

        /// <summary>Small prompt while the empty hand is over an installed TV.</summary>
        private void DrawTvTogglePrompt()
        {
            if (tvAimTarget < 0 || tvAimTarget >= parts.Count || PhysicsOn)
            {
                return;
            }

            EnsureHullRingHudStyle();
            if (tvPromptStyle == null)
            {
                tvPromptStyle = new GUIStyle(GUI.skin.label)
                {
                    font = UiFonts.Regular,
                    fontStyle = FontStyle.Normal,
                    richText = true,
                    alignment = TextAnchor.MiddleLeft,
                    wordWrap = false
                };
            }

            float scale = Mathf.Max(0.5f, Screen.height / 1080f);
            tvPromptStyle.fontSize = UiFonts.FitSize(Mathf.RoundToInt(16f * scale));
            PlacedPart target = parts[tvAimTarget];
            bool navigation = target.TvMode == TvScreenController.ModeNavigation;
            string text = navigation
                ? "<b>НАВИГАЦИОННЫЙ ЭКРАН</b> · карта системы, план и маршрут\n<b>ПКМ</b> — переключить на экран данных корабля"
                : "<b>ЭКРАН ДАННЫХ КОРАБЛЯ</b> · телеметрия, ориентация, управление\n<b>ПКМ</b> — переключить на навигационный экран";
            float w = 550f * scale;
            float h = 56f * scale;
            var box = new Rect((Screen.width * 0.5f) + (70f * scale),
                (Screen.height * 0.5f) + (30f * scale), w, h);
            Color previous = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(box, Texture2D.whiteTexture);
            GUI.color = navigation
                ? new Color(1f, 0.82f, 0.50f, 1f)
                : new Color(0.55f, 0.90f, 1f, 1f);
            GUI.Label(new Rect(box.x + (12f * scale), box.y + (2f * scale),
                w - (24f * scale), h - (4f * scale)), text, tvPromptStyle);
            GUI.color = previous;
        }
    }
}
