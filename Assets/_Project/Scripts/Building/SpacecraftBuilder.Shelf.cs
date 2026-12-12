using Galilego.Spacecraft;
using Galilego.UI;
using Galilego.Universe;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// M-06 ARC SHELF placement (a part of SpacecraftBuilder).
    ///
    /// The shelf is interior furniture, not a stack node: it is installed on the
    /// INNER WALL of an already placed hull ring. The player takes the part into
    /// the hotbar, aims at the wall from inside the ring and presses RMB:
    ///   * a plain click places the default arc — 2 m long, 1 m deep;
    ///   * holding RMB starts a live drag: ←/→ changes the arc length (up to the
    ///     full circumference), ↑/↓ changes the depth from the wall (the central
    ///     service hole shrinks to Ø 1 m), release places it.
    ///
    /// The deck is built in the ring's centre at the aimed height, with local +X
    /// through the aimed wall spot. Mass/inertia are a real part of the vessel;
    /// the visual carries chord colliders so the crew can walk on the ledge.
    /// </summary>
    public sealed partial class SpacecraftBuilder
    {
        private sealed class ShelfAimState
        {
            public int HostIndex = -1;
            public Vector3 Pivot;           // ring centre at the deck height
            public float Angle;             // centre angle, radians in the site frame
            public float InnerRadius;       // host bore radius
            public float RingHeight;
            public float StartArc;
            public float StartDepth;
            public float Arc;
            public float Depth;
            public Vector2 Drag;
            public bool Valid;
        }

        private readonly struct ShelfMount
        {
            public readonly int RingIndex;
            public readonly Vector3 Pivot;
            public readonly float Angle;
            public readonly float InnerRadius;
            public readonly float RingHeight;

            public ShelfMount(int ringIndex, Vector3 pivot, float angle, float innerRadius, float ringHeight)
            {
                RingIndex = ringIndex;
                Pivot = pivot;
                Angle = angle;
                InnerRadius = innerRadius;
                RingHeight = ringHeight;
            }
        }

        /// <summary>Arc length per mouse step, m.</summary>
        private const float ShelfArcStepMeters = BuildGrid.Step;

        /// <summary>Depth per mouse step, m.</summary>
        private const float ShelfDepthStepMeters = BuildGrid.Step;

        /// <summary>Mouse travel per step, in Mouse X/Y axis units (cursor locked).</summary>
        private const float ShelfStepAxis = 3f;

        private ShelfAimState shelfAim;
        private ProceduralShelf shelfPlacementGhost;
        private Material shelfGhostPaint;
        private readonly Material[] shelfGhostMaterials = new Material[ProceduralShelf.SubmeshCount];

        // Candidate from UpdateShelfPlacement, read by BeginShelfAim.
        private int shelfCandidateHost = -1;
        private Vector3 shelfCandidatePivot;
        private float shelfCandidateAngle;
        private float shelfCandidateArc;
        private float shelfCandidateDepth;

        // ─── Aim / ghost ────────────────────────────────────────────────────

        /// <summary>
        /// The shelf in hand: find the inner wall under the reticle, show the
        /// default sector as a ghost. Invalid (but still visible) when the wall
        /// spot is not a hull ring — the build HUD tells the player why.
        /// </summary>
        private void UpdateShelfPlacement()
        {
            aim = default;
            ghostVisible = false;
            ghostValid = false;

            // Hide the generic ghost of a previously selected part, but leave the
            // shelf ghost alone: toggling it off and on every frame would rerun
            // its OnEnable and rebuild the mesh.
            if (ghost != null && ghost.Root != null)
            {
                ghost.Root.SetActive(false);
            }

            HideFairingSectionGhost();
            feedback.Hide();

            if (!TryFindShelfMount(out ShelfMount mount))
            {
                HideShelfGhost();
                shelfCandidateHost = -1;
                aim.Visible = true;
                aim.Valid = false;
                aim.Connected = false;
                aim.CanFit = false;
                aim.Name = PartCatalog.DisplayName(PartKind.Shelf);
                aim.Reason = "прицельтесь во внутреннюю стенку кольца M-05";
                return;
            }

            float inner = mount.InnerRadius;
            float maxDepth = PartCatalog.ShelfMaxDepth(inner);
            float minDepth = PartCatalog.ShelfMinDepth(inner);
            float maxArc = PartCatalog.ShelfMaxArc(inner);
            float arc = Mathf.Clamp(PartCatalog.ShelfDefaultArc, PartCatalog.ShelfMinArc, maxArc);
            float depth = Mathf.Clamp(PartCatalog.ShelfDefaultDepth, minDepth, maxDepth);
            bool free = ShelfSpotFree(mount, arc, depth);

            EnsureShelfGhost(inner, arc, depth);
            UpdateShelfGhostPose(mount.Pivot, mount.Angle, free ? ghostMaterial : invalidMaterial);

            shelfCandidateHost = mount.RingIndex;
            shelfCandidatePivot = mount.Pivot;
            shelfCandidateAngle = mount.Angle;
            shelfCandidateArc = arc;
            shelfCandidateDepth = depth;

            ghostVisible = true;
            ghostValid = free;
            lastPivot = mount.Pivot;
            lastMetrics = PartCatalog.MeasureShelf(inner, arc, depth);
            lastSnapFound = false;

            aim.Visible = true;
            aim.Valid = free;
            aim.Connected = false;
            aim.Fitted = false;
            aim.CanFit = false;
            aim.Name = PartCatalog.DisplayName(PartKind.Shelf);
            aim.TargetName = parts[mount.RingIndex].Kind == PartKind.HullRingWindow
                ? "Кольцо M-05W" : "Кольцо M-05";
            aim.Diameter = 0f;
            aim.NodeDiameter = 0f;
            aim.Reason = free ? null : "на этом месте уже стоит полка";
            feedback.Hide();
        }

        /// <summary>
        /// The hull ring whose INNER wall the reticle hits, nearest along the ray.
        /// The hit point supplies both the height and the centre angle. Solid
        /// parts in front block the mount; hull rings and shelves do not (a ring
        /// stack is open, a shelf is thin furniture).
        /// </summary>
        private bool TryFindShelfMount(out ShelfMount mount)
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

                // Only the bore wall is a mount. The nearest hit on a ring seen
                // from outside is the outer skin or an end lip, which is rejected
                // by the radius test: the player must aim into the open bore.
                Vector3 hit = rayOrigin + (rayDirection * t);
                float dx = hit.x - baseCenter.x;
                float dz = hit.z - baseCenter.z;
                float rho = Mathf.Sqrt((dx * dx) + (dz * dz));
                if (Mathf.Abs(rho - inner) > 0.035f)
                {
                    continue;
                }

                // The understructure needs room above the bottom flange: the
                // rail and brackets reach ~0.28 m below the deck, and the flange
                // itself is ~0.075 m tall. A shorter ring cannot host the shelf
                // without the frame poking through the flange.
                if (p.Metrics.Height < 0.44f)
                {
                    continue;
                }

                best = i;
                bestT = t;
                bestAngle = Mathf.Atan2(dz, dx);
                bestSurface = hit.y - baseCenter.y;
                bestInner = inner;
                bestHeight = p.Metrics.Height;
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

            PlacedPart ring = parts[best];
            float minSurface = 0.36f;
            float maxSurface = bestHeight - 0.06f;
            // The deck is a whole 0.1 m above the ring's bottom: a floor plate and
            // a shelf of the same build meet at the same level instead of 3 cm apart.
            float surface = BuildGrid.ClampToGrid(bestSurface, minSurface, maxSurface);
            Vector3 pivot = new Vector3(
                ring.Pivot.x,
                ring.Pivot.y + ring.Metrics.Bottom + surface,
                ring.Pivot.z);
            mount = new ShelfMount(best, pivot, bestAngle, bestInner, bestHeight);
            return true;
        }

        private void BeginShelfAim()
        {
            if (!ghostVisible || shelfCandidateHost < 0 || shelfCandidateHost >= parts.Count)
            {
                return;
            }

            if (!PartCatalog.IsHullRing(parts[shelfCandidateHost].Kind))
            {
                return;
            }

            float inner = shelfCandidateHost < parts.Count
                ? Mathf.Max(0.05f, parts[shelfCandidateHost].Metrics.Radius
                    - PartCatalog.HullRingWallThickness(parts[shelfCandidateHost].Kind))
                : shelfCandidateArc;
            shelfAim = new ShelfAimState
            {
                HostIndex = shelfCandidateHost,
                Pivot = shelfCandidatePivot,
                Angle = shelfCandidateAngle,
                InnerRadius = inner,
                RingHeight = parts[shelfCandidateHost].Metrics.Height,
                StartArc = shelfCandidateArc,
                StartDepth = shelfCandidateDepth,
                Arc = shelfCandidateArc,
                Depth = shelfCandidateDepth,
                Drag = Vector2.zero,
                Valid = true,
            };

            HideGhost();
            ghostVisible = false;
            ghostValid = false;
            EnsureShelfGhost(inner, shelfAim.Arc, shelfAim.Depth);
            UpdateShelfAimGhost(shelfAim);
        }

        /// <summary>Mouse travel per step at the current resolution.</summary>
        private static float ShelfStepAxisNow()
        {
            return ShelfStepAxis * Mathf.Max(0.6f, Screen.height / 1080f);
        }

        private void UpdateShelfAim()
        {
            ShelfAimState st = shelfAim;
            if (st == null)
            {
                return;
            }

            if (PlayerInput.Up(GameAction.BuildPlace) || !PlayerInput.Held(GameAction.BuildPlace))
            {
                CommitShelfAim();
                return;
            }

            if (st.HostIndex < 0 || st.HostIndex >= parts.Count
                || !PartCatalog.IsHullRing(parts[st.HostIndex].Kind))
            {
                CancelShelfAim();
                return;
            }

            // Accumulate the locked-cursor delta and quantise it: left/right is
            // the arc length, up/down is the depth from the wall (up = deeper,
            // the central hole shrinks).
            st.Drag += PlayerInput.MouseDelta();
            float step = ShelfStepAxisNow();
            float stepsX = Mathf.Round(st.Drag.x / step);
            float stepsY = Mathf.Round(st.Drag.y / step);

            float inner = Mathf.Max(0.05f, parts[st.HostIndex].Metrics.Radius
                - PartCatalog.HullRingWallThickness(parts[st.HostIndex].Kind));
            float maxArc = PartCatalog.ShelfMaxArc(inner);
            float maxDepth = PartCatalog.ShelfMaxDepth(inner);
            float minDepth = PartCatalog.ShelfMinDepth(inner);
            st.Arc = BuildGrid.ClampToGrid(
                st.StartArc + (stepsX * ShelfArcStepMeters),
                PartCatalog.ShelfMinArc, maxArc);
            st.Depth = BuildGrid.ClampToGrid(
                st.StartDepth + (stepsY * ShelfDepthStepMeters),
                minDepth, maxDepth);
            st.InnerRadius = inner;

            UpdateShelfAimGhost(st);
        }

        private void CommitShelfAim()
        {
            ShelfAimState st = shelfAim;
            if (st == null)
            {
                return;
            }

            if (st.HostIndex < 0 || st.HostIndex >= parts.Count
                || !PartCatalog.IsHullRing(parts[st.HostIndex].Kind))
            {
                CancelShelfAim();
                return;
            }

            PartMetrics metrics = PartCatalog.MeasureShelf(st.InnerRadius, st.Arc, st.Depth);
            if (!ShelfSpotFree(new ShelfMount(st.HostIndex, st.Pivot, st.Angle, st.InnerRadius,
                    parts[st.HostIndex].Metrics.Height), st.Arc, st.Depth))
            {
                Debug.LogWarning("[Build] полка M-06: место занято, установка отменена");
                CancelShelfAim();
                return;
            }

            PlacedPart part = AddPart(
                PartKind.Shelf, metrics, st.Pivot, st.HostIndex, false,
                null, default, radial: true, group: 0,
                hullRingSealed: false, hullRingWindowShare: PartCatalog.HullRingWindowShareDefault,
                shelfArc: st.Arc, shelfDepth: st.Depth, shelfAngle: st.Angle);
            if (part == null)
            {
                CancelShelfAim();
                return;
            }

            Debug.Log(string.Format(
                "[Build] полка M-06: дуга {0:F2} м ({1:F0}°), глубина {2:F2} м, дыра Ø {3:F2} м, {4:F0} кг",
                st.Arc, st.Arc / Mathf.Max(0.05f, st.InnerRadius) * Mathf.Rad2Deg,
                st.Depth, 2f * Mathf.Max(0f, st.InnerRadius - st.Depth), metrics.MassKg));
            CancelShelfAim();
        }

        private void CancelShelfAim()
        {
            shelfAim = null;
            HideShelfGhost();
            ghostVisible = false;
            ghostValid = false;
        }

        // ─── Validation ─────────────────────────────────────────────────────

        /// <summary>
        /// No other shelf on the same ring overlaps this sector at this height,
        /// and no floor plate already seals this level.
        /// </summary>
        private bool ShelfSpotFree(ShelfMount mount, float arc, float depth)
        {
            float half = Mathf.Clamp(arc / (2f * Mathf.Max(0.05f, mount.InnerRadius)), 0f, Mathf.PI);
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (p.ParentIndex != mount.RingIndex)
                {
                    continue;
                }

                if (p.Kind == PartKind.Floor
                    && Mathf.Abs(p.Pivot.y - mount.Pivot.y) < 0.30f)
                {
                    return false;
                }

                if (p.Kind != PartKind.Shelf)
                {
                    continue;
                }

                if (Mathf.Abs(p.Pivot.y - mount.Pivot.y) > p.Metrics.Height + 0.28f)
                {
                    continue;
                }

                float hostRadius = Mathf.Max(0.05f, p.Metrics.Radius);
                float otherHalf = Mathf.Clamp(p.ShelfArc / (2f * hostRadius), 0f, Mathf.PI);
                float delta = Mathf.Abs(Mathf.DeltaAngle(
                    p.ShelfAngle * Mathf.Rad2Deg, mount.Angle * Mathf.Rad2Deg)) * Mathf.Deg2Rad;
                if (delta < half + otherHalf + 0.02f)
                {
                    return false;
                }
            }

            return true;
        }

        // ─── Ghost ──────────────────────────────────────────────────────────

        private void EnsureShelfGhost(float innerRadius, float arc, float depth)
        {
            if (shelfPlacementGhost == null)
            {
                var root = new GameObject("Shelf M-06 Aim Ghost");
                root.transform.SetParent(Zone.transform, false);
                shelfPlacementGhost = root.AddComponent<ProceduralShelf>();
                shelfPlacementGhost.Segments = 0;
                PartCatalog.ApplyShelfMaterials(shelfPlacementGhost, ghostMaterial, ghostMaterial);
                shelfGhostPaint = null;

                var renderer = shelfPlacementGhost.GetComponent<MeshRenderer>();
                if (renderer != null)
                {
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }

            if (!shelfPlacementGhost.gameObject.activeSelf)
            {
                shelfPlacementGhost.gameObject.SetActive(true);
            }

            bool changed = Mathf.Abs(shelfPlacementGhost.Radius - innerRadius) > 1e-4f
                || Mathf.Abs(shelfPlacementGhost.ArcLength - arc) > 1e-4f
                || Mathf.Abs(shelfPlacementGhost.Depth - depth) > 1e-4f;
            if (!changed)
            {
                return;
            }

            shelfPlacementGhost.Radius = innerRadius;
            shelfPlacementGhost.ArcLength = arc;
            shelfPlacementGhost.Depth = depth;
            shelfPlacementGhost.Rebuild();
            shelfGhostPaint = null;
        }

        private void UpdateShelfGhostPose(Vector3 pivot, float angle, Material material)
        {
            if (shelfPlacementGhost == null)
            {
                return;
            }

            Transform t = shelfPlacementGhost.transform;
            t.localPosition = pivot;
            t.localRotation = Quaternion.Euler(0f, -angle * Mathf.Rad2Deg, 0f);
            if (!shelfPlacementGhost.gameObject.activeSelf)
            {
                shelfPlacementGhost.gameObject.SetActive(true);
            }

            ApplyShelfGhostPaint(material);
        }

        private void UpdateShelfAimGhost(ShelfAimState st)
        {
            EnsureShelfGhost(st.InnerRadius, st.Arc, st.Depth);
            st.Valid = ShelfSpotFree(new ShelfMount(st.HostIndex, st.Pivot, st.Angle,
                st.InnerRadius, st.RingHeight), st.Arc, st.Depth);
            UpdateShelfGhostPose(st.Pivot, st.Angle, st.Valid ? ghostMaterial : invalidMaterial);
            hullRingHudValid = st.Valid;
        }

        private void ApplyShelfGhostPaint(Material material)
        {
            if (shelfPlacementGhost == null)
            {
                return;
            }

            if (shelfGhostPaint == material)
            {
                return;
            }

            var renderer = shelfPlacementGhost.GetComponent<MeshRenderer>();
            if (renderer == null)
            {
                return;
            }

            for (int i = 0; i < shelfGhostMaterials.Length; i++)
            {
                shelfGhostMaterials[i] = material;
            }

            renderer.sharedMaterials = shelfGhostMaterials;
            shelfGhostPaint = material;
        }

        private void HideShelfGhost()
        {
            if (shelfPlacementGhost != null)
            {
                shelfPlacementGhost.gameObject.SetActive(false);
            }

            shelfGhostPaint = null;
        }

        // ─── HUD ────────────────────────────────────────────────────────────

        /// <summary>Arc and central hole while the RMB drag runs.</summary>
        private void DrawShelfHud()
        {
            ShelfAimState st = shelfAim;
            if (st == null)
            {
                return;
            }

            EnsureHullRingHudStyle();
            float scale = Mathf.Max(0.5f, Screen.height / 1080f);
            float centerX = Screen.width * 0.5f;
            float centerY = Screen.height * 0.5f;
            float angleDeg = st.Arc / Mathf.Max(0.05f, st.InnerRadius) * Mathf.Rad2Deg;
            bool full = angleDeg >= 359.5f;

            float hole = 2f * Mathf.Max(0f, st.InnerRadius - st.Depth);
            hullRingHudValid = st.Valid;
            DrawHullRingReadout(new Vector2(centerX, centerY - (76f * scale)),
                "ДУГА", st.Arc.ToString("F2") + " м · "
                    + Mathf.RoundToInt(angleDeg) + "°" + (full ? " · круг" : string.Empty), scale);
            DrawHullRingReadout(new Vector2(centerX, centerY + (76f * scale)),
                "ДЫРА Ø", hole.ToString("F2") + " м", scale);

            if (hullRingSealStyle == null)
            {
                hullRingSealStyle = new GUIStyle(GUI.skin.label)
                {
                    font = UiFonts.Regular,
                    fontStyle = FontStyle.Normal,
                    richText = false,
                    alignment = TextAnchor.MiddleCenter,
                    wordWrap = false,
                };
            }

            hullRingSealStyle.fontSize = UiFonts.FitSize(Mathf.RoundToInt(15f * scale));
            Color previous = GUI.color;
            GUI.color = st.Valid ? new Color(0.78f, 0.90f, 1f, 0.95f) : new Color(1f, 0.62f, 0.58f, 1f);
            GUI.Label(new Rect(centerX - (360f * scale), centerY + (104f * scale),
                720f * scale, 24f * scale),
                "от стены " + st.Depth.ToString("F2") + " м   ·   ←/→ дуга   ·   ↑/↓ глубина"
                    + "   ·   отпустите ПКМ — поставить", hullRingSealStyle);
            GUI.color = previous;
        }
    }
}
