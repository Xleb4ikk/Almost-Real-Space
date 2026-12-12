using Galilego.Spacecraft;
using Galilego.UI;
using Galilego.Universe;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// M-05 HULL RING and M-05W GLAZED HULL RING (a part of SpacecraftBuilder).
    ///
    /// Both variants are ONE code path and ONE visual (ProceduralHullRing): the M-05W
    /// is the same stack segment with two window units in the wall. Everything below
    /// is written against PartCatalog.IsHullRing(kind).
    ///
    /// Flow in build mode:
    ///   1. The "Кольцо корпуса M-05 / M-05W" hotbar slot shows the ring on a free stack
    ///      node. The node gives the axis and the position. On another ring the
    ///      diameter follows that ring and is locked — a hull stack stays one
    ///      tube; on anything else the diameter is the slot preset's (RMB menu),
    ///      the height too.
    ///   2. RMB starts the size drag in 0.1 m steps: left/right the diameter,
    ///      up/down the height (release — place). On another ring the diameter
    ///      does not respond — only the height changes; a plain click keeps the
    ///      preset sizes; the drag starts from what the ghost shows.
    ///   3. A ring that touches another ring of the same radius has no flange on that
    ///      end: the two read as one monolithic tube (RefreshHullRingJoins). They stay
    ///      separate parts: own collider, own Alt highlight, own seal state.
    ///   4. The seal is a separate action on an INSTALLED ring: empty hand, aim at it,
    ///      press RMB. The liner is welded in flush with the wall (the weld glows for
    ///      a moment and cools) or cut out again. The visual is rebuilt and the mass
    ///      changes. The cavity is the service channel for wires and pipes: lay them
    ///      while it is open, seal it and they are gone from sight.
    ///
    /// The drag accumulates the mouse delta (the cursor is locked) and quantises
    /// it to 0.1 m steps, not the fairing's aim plane: that plane tilts with the
    /// camera, so a sideways pull on it moved the height as well. The fairing
    /// still uses it (FairingAim).
    /// </summary>
    public sealed partial class SpacecraftBuilder
    {
        private sealed class HullRingAimState
        {
            public PartKind Kind;
            public int HostIndex = -1;
            public Vector3 Pivot;
            public float Radius;
            public float Height;
            public float StartRadius;
            public float StartHeight;
            public Vector2 Drag;
            public bool OnTop = true;
            public bool DiameterLocked;
            public bool Valid;
        }

        /// <summary>Step of the ring's height and diameter while the aim is dragged, m.</summary>
        private const float HullRingStepMeters = BuildGrid.Step;

        /// <summary>
        /// Mouse travel per step, in Mouse X/Y axis units (≈0.1 per pixel), at
        /// 1080p. The cursor is LOCKED in build mode, so a drag has to accumulate
        /// the per-frame delta — the cursor position never changes.
        /// </summary>
        private const float HullRingStepAxis = 3f;

        private HullRingAimState hullRingAim;

        private ProceduralHullRing hullRingAimGhost;
        private PartKind hullRingGhostKind;
        private Material hullRingGhostPaint;
        private readonly Material[] hullRingGhostMaterials = new Material[ProceduralHullRing.SubmeshCount];

        // Candidate from UpdateHullRingPlacement, read by BeginHullRingAim.
        private PartKind hullRingCandidateKind = PartKind.HullRing;
        private int hullRingCandidateHost = -1;
        private float hullRingCandidateRadius;
        private float hullRingCandidateHeight;

        // Ring under the crosshair while the hand is empty (-1 — none): RMB
        // toggles its state (seal / unseal, blank / unblank) instead of placing.
        private int hullRingSealTarget = -1;

        // Aim landed on the glazing of that ring (glazed ring only): RMB starts
        // the glass-width drag instead of the seal toggle, and the pane lights up.
        private bool hullRingAimOnGlass;
        private int hullRingGlassHighlightIndex = -1;
        private HullRingGlassAimState hullRingGlassAim;

        private sealed class HullRingGlassAimState
        {
            public int Index;
            public float StartShare;
            public float Share;
            public float Drag;
        }

        // Readout on the reticle while the size drag runs.
        private bool hullRingHudValid = true;
        private GUIStyle hullRingReadoutStyle;
        private GUIStyle hullRingSealStyle;

        // ─── Materials ───────────────────────────────────────────────────────

        private void RegisterHullRingMaterials()
        {
            // The catalog owns the M-05/M-05W materials: icons/editor tests can run
            // before the builder's Awake and still get painted geometry.
            PartCatalog.EnsureHullRingMaterials();
        }

        // ─── State toggle of an installed ring (empty-hand RMB) ──────────────

        /// <summary>
        /// The hull ring under the centre ray, or -1. A nearer solid part blocks
        /// the ring (same rule as the fairing editor). Closed rings are included:
        /// an empty-hand RMB toggles them back open.
        /// The ring is a hollow tube: its surface is the outer skin, the inner
        /// wall or an end lip. A solid-body test would pick the ring at the
        /// camera's own height when the eye is inside a ring stack, not the ring
        /// the crosshair is on.
        /// </summary>
        private int FindAimedHullRingIndex()
        {
            return FindAimedHullRingIndex(out _);
        }

        /// <summary>
        /// The ring under the aim, and whether the ray landed on its GLAZING (the
        /// window outline: pane or frame). The glass point is the analytic hit
        /// itself — angle around the axis and height above the ring bottom — tested
        /// against the same window layout the mesh was built from, so the aim and
        /// the visual can never disagree.
        /// </summary>
        private int FindAimedHullRingIndex(out bool onGlass)
        {
            onGlass = false;
            Camera camera = Camera.main;
            if (camera == null)
            {
                return -1;
            }

            Vector3 rayOrigin = Zone.RenderToSite(camera.transform.position);
            Vector3 rayDirection = Zone.transform.InverseTransformDirection(camera.transform.forward);
            int best = -1;
            float bestT = BuildMath.SnapReach;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (!PartCatalog.IsHullRing(p.Kind))
                {
                    continue;
                }

                Vector3 baseCenter = p.Pivot + new Vector3(0f, p.Metrics.Bottom, 0f);
                float wall = PartCatalog.HullRingWallThickness(p.Kind);
                float inner = Mathf.Max(0.05f, p.Metrics.Radius - wall);
                if (BuildMath.RayHollowCylinder(rayOrigin, rayDirection, baseCenter,
                        p.Metrics.Radius, inner, p.Metrics.Height, out float t)
                    && t < bestT)
                {
                    bestT = t;
                    best = i;
                }
            }

            if (best < 0)
            {
                return -1;
            }

            // Something solid in front of the ring wins (the ring behind a tank).
            // The ring's own host is not an obstacle: its top cap is below the ring.
            int host = parts[best].ParentIndex;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (i == best || i == host || p.Radial || PartCatalog.IsHullRing(p.Kind))
                {
                    continue;
                }

                Vector3 baseCenter = p.Pivot + new Vector3(0f, p.Metrics.Bottom, 0f);
                if (BuildMath.RayFrustum(rayOrigin, rayDirection, baseCenter,
                        p.Metrics.Radius, p.Metrics.TopRadius, p.Metrics.Height, out float t)
                    && t < bestT - 0.05f)
                {
                    return -1;
                }
            }

            PlacedPart ring = parts[best];
            if (ring.Kind == PartKind.HullRingWindow)
            {
                Vector3 baseCenter = ring.Pivot + new Vector3(0f, ring.Metrics.Bottom, 0f);
                Vector3 hit = rayOrigin + (rayDirection * bestT);
                float angle = Mathf.Atan2(hit.z - baseCenter.z, hit.x - baseCenter.x);
                onGlass = HullRingMesh.IsGlassAt(ring.Metrics.Radius, ring.Metrics.Height,
                    ring.WindowShare, angle, hit.y - baseCenter.y);
            }

            return best;
        }

        /// <summary>Toggle an installed ring in place: seal / unseal, blank / unblank.</summary>
        private bool ToggleHullRingSeal(int index)
        {
            if (index < 0 || index >= parts.Count)
            {
                return false;
            }

            PlacedPart part = parts[index];
            if (!PartCatalog.IsHullRing(part.Kind))
            {
                return false;
            }

            bool sealedNow = !part.Sealed;
            part.Sealed = sealedNow;
            part.Metrics = PartCatalog.MeasureHullRingKind(
                part.Kind, part.Metrics.Radius, part.Metrics.Height, sealedNow, part.WindowShare);
            RefreshHullRingPart(part, true);
            bool glazed = part.Kind == PartKind.HullRingWindow;
            Debug.Log(string.Format(
                "[Build] {0} {1}: Ø {2:F1} м, высота {3:F2} м, масса {4:F0} кг",
                glazed ? "окно кольца" : "кольцо корпуса",
                sealedNow ? "запаяно" : "распаяно",
                part.Metrics.Radius * 2f, part.Metrics.Height, part.Metrics.MassKg));
            return true;
        }

        // ─── Glazing width (glazed ring, empty-hand RMB drag) ────────────────

        /// <summary>The placed ring's procedural component, or null.</summary>
        private ProceduralHullRing RingVisual(int index)
        {
            if (index < 0 || index >= parts.Count)
            {
                return null;
            }

            PartCatalog.PartVisual visual = parts[index].Visual;
            return visual != null && visual.Root != null
                ? visual.Root.GetComponent<ProceduralHullRing>()
                : null;
        }

        /// <summary>
        /// Light up the glass of the aimed ring (glazed rings only), clear the
        /// previous one. Called every frame with the current target; the swap is
        /// skipped when the target has not changed.
        /// </summary>
        private void SetHullRingGlassHighlight(int index)
        {
            if (hullRingGlassHighlightIndex == index)
            {
                return;
            }

            ProceduralHullRing previous = RingVisual(hullRingGlassHighlightIndex);
            if (previous != null)
            {
                previous.SetGlassHighlight(false);
            }

            hullRingGlassHighlightIndex = index;
            ProceduralHullRing next = RingVisual(index);
            if (next != null)
            {
                next.SetGlassHighlight(true);
            }
        }

        /// <summary>RMB straight into the glazing: drag left/right to widen or narrow it.</summary>
        private void BeginHullRingGlassAim(int index)
        {
            if (index < 0 || index >= parts.Count || parts[index].Kind != PartKind.HullRingWindow)
            {
                return;
            }

            PlacedPart part = parts[index];
            float share = Mathf.Clamp(part.WindowShare,
                PartCatalog.HullRingWindowShareMin, PartCatalog.HullRingWindowShareMax);
            hullRingGlassAim = new HullRingGlassAimState
            {
                Index = index,
                StartShare = share,
                Share = share,
            };
            SetHullRingGlassHighlight(index);
        }

        private void UpdateHullRingGlassAim()
        {
            HullRingGlassAimState st = hullRingGlassAim;
            if (st == null)
            {
                return;
            }

            if (PlayerInput.Up(GameAction.BuildPlace) || !PlayerInput.Held(GameAction.BuildPlace))
            {
                CommitHullRingGlassAim();
                return;
            }

            // Left/right in whole 10 % steps — the pane itself is the slider
            // handle, no menu. Same mouse accumulation as the ring size drag.
            st.Drag += PlayerInput.MouseDelta().x;
            float step = HullRingStepAxisNow();
            float steps = Mathf.Round(st.Drag / step);
            float share = Mathf.Clamp(
                st.StartShare + (steps * PartCatalog.HullRingWindowShareStep),
                PartCatalog.HullRingWindowShareMin,
                PartCatalog.HullRingWindowShareMax);
            if (Mathf.Abs(share - st.Share) > 1e-4f)
            {
                st.Share = share;
                ApplyHullRingWindowShare(st.Index, share);
            }
        }

        private void CommitHullRingGlassAim()
        {
            HullRingGlassAimState st = hullRingGlassAim;
            if (st == null)
            {
                return;
            }

            ApplyHullRingWindowShare(st.Index, st.Share);
            if (st.Index >= 0 && st.Index < parts.Count)
            {
                PlacedPart part = parts[st.Index];
                Debug.Log(string.Format(
                    "[Build] остекление кольца: {0:F0} % окружности, {1:F0} кг",
                    part.WindowShare * 100f, part.Metrics.MassKg));
            }

            hullRingGlassAim = null;
            SetHullRingGlassHighlight(-1);
        }

        private void CancelHullRingGlassAim()
        {
            hullRingGlassAim = null;
            SetHullRingGlassHighlight(-1);
        }

        /// <summary>Rebuild the pane and the metrics of an installed glazed ring.</summary>
        private void ApplyHullRingWindowShare(int index, float share)
        {
            if (index < 0 || index >= parts.Count)
            {
                return;
            }

            PlacedPart part = parts[index];
            if (part.Kind != PartKind.HullRingWindow)
            {
                return;
            }

            share = Mathf.Clamp(share,
                PartCatalog.HullRingWindowShareMin, PartCatalog.HullRingWindowShareMax);
            if (Mathf.Abs(part.WindowShare - share) < 1e-4f)
            {
                return;
            }

            part.WindowShare = share;
            part.Metrics = PartCatalog.MeasureHullRingKind(
                part.Kind, part.Metrics.Radius, part.Metrics.Height, part.Sealed, share);
            RefreshHullRingPart(part);
        }

        /// <summary>
        /// Rebuild the visual of a placed ring after its state changed. animate: the weld
        /// glows (the player's own toggle); undo/redo and loading pass false.
        /// </summary>
        private static void RefreshHullRingPart(PlacedPart part, bool animate = false)
        {
            if (part == null || part.Visual == null || part.Visual.Root == null)
            {
                return;
            }

            ProceduralHullRing ring = part.Visual.Root.GetComponent<ProceduralHullRing>();
            if (ring != null)
            {
                ring.WindowShare = part.WindowShare;
                ring.SetSealed(part.Sealed, animate);
            }

            // The aim outline is not part of the paintable set: selecting or
            // ghosting the ring must not tint it.
            Renderer[] all = part.Visual.Root.GetComponentsInChildren<Renderer>(true);
            var paintable = new System.Collections.Generic.List<Renderer>(all.Length);
            for (int i = 0; i < all.Length; i++)
            {
                if (!all[i].gameObject.name.StartsWith("GlassOutline"))
                {
                    paintable.Add(all[i]);
                }
            }

            part.Visual.Renderers = paintable.ToArray();
            part.Visual.CaptureNatural();
        }

        // ─── Seamless stack ──────────────────────────────────────────────────

        /// <summary>
        /// Join rings that touch. Ring B sits on ring A when the radii match (±3 mm), the
        /// axes coincide (±2 cm) and A's top plane is B's bottom plane (±2 cm). A joined
        /// end loses its flange: skin, cavity and liner run through, so the pair reads
        /// as one tube. Geometry decides, not the parent links, so it holds after undo,
        /// deletion in the middle of a stack and the launch weld. Cheap and idempotent:
        /// a ring is rebuilt only when its joins change.
        /// </summary>
        private void RefreshHullRingJoins()
        {
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart a = parts[i];
                if (!PartCatalog.IsHullRing(a.Kind) || a.Visual == null || a.Visual.Root == null)
                {
                    continue;
                }

                float aBottom = a.Pivot.y + a.Metrics.Bottom;
                float aTop = a.Pivot.y + a.Metrics.Top;
                bool joinBottom = false;
                bool joinTop = false;
                for (int j = 0; j < parts.Count; j++)
                {
                    PlacedPart b = parts[j];
                    if (j == i || !PartCatalog.IsHullRing(b.Kind))
                    {
                        continue;
                    }

                    if (Mathf.Abs(a.Metrics.Radius - b.Metrics.Radius) > 0.003f)
                    {
                        continue;
                    }

                    float dx = a.Pivot.x - b.Pivot.x;
                    float dz = a.Pivot.z - b.Pivot.z;
                    if ((dx * dx) + (dz * dz) > 0.02f * 0.02f)
                    {
                        continue;
                    }

                    float bBottom = b.Pivot.y + b.Metrics.Bottom;
                    float bTop = b.Pivot.y + b.Metrics.Top;
                    joinTop |= Mathf.Abs(bBottom - aTop) < 0.02f;
                    joinBottom |= Mathf.Abs(bTop - aBottom) < 0.02f;
                }

                ProceduralHullRing ring = a.Visual.Root.GetComponent<ProceduralHullRing>();
                if (ring != null && ring.SetJoins(joinBottom, joinTop))
                {
                    // The rebuild reset the sheet's materials: keep the selection tint.
                    a.Visual.CaptureNatural();
                    if (a.Visual == selectedVisual)
                    {
                        a.Visual.SetMaterial(selectMaterial);
                    }
                }
            }

            // The joins decide which end is free; the lids follow them.
            RefreshHullCaps();
        }

        // ─── Ghost placement (before the size drag) ──────────────────────────

        private void UpdateHullRingPlacement()
        {
            Camera camera = Camera.main;
            if (camera == null)
            {
                HideGhost();
                return;
            }

            PartPreset preset = SelectedPreset;
            PartKind kind = preset.Kind;
            // Always open/glazed at placement; the state is the separate
            // empty-hand RMB action on an installed ring.
            PartMetrics fallback = PartCatalog.MeasureHullRingKind(kind, preset.Radius, preset.Height, false);

            Vector3 rayOrigin = Zone.RenderToSite(camera.transform.position);
            Vector3 rayDirection = Zone.transform.InverseTransformDirection(camera.transform.forward);
            float coneTangent = AimCone.Tangent(camera);

            PartMetrics metrics = fallback;
            Vector3 pivot;
            bool valid;
            bool hasSnap = false;
            BuildMath.SnapHit snap = default;
            int host = -1;

            // A free node of a stack part under the reticle: the ring sits on it
            // (or hangs under it), concentric with its axis. On another ring the
            // diameter follows it and is locked — a hull stack must stay one
            // tube; any other host uses the preset's.
            if (BuildMath.TryFindSnap(parts, fallback, rayOrigin, rayDirection, coneTangent,
                    out BuildMath.SnapHit hit)
                && parts[hit.PartIndex].Kind != PartKind.Capsule)
            {
                pivot = hit.Pivot;
                host = hit.PartIndex;
                metrics = HullRingMetricsOn(kind, host, hit.OnTop, fallback);
                hasSnap = true;
                snap = hit;
                valid = CheckPlacement(pivot, metrics, host, kind);
            }
            else if (TryRayToSurface(camera, out Vector3 hitPoint, out bool onPad))
            {
                // Free placement on the 0.1 m lattice; Y rests exactly on the surface.
                Vector3 cell = BuildGrid.SnapXZ(hitPoint);
                pivot = new Vector3(cell.x, hitPoint.y - metrics.Bottom, cell.z);
                valid = onPad && CheckPlacement(pivot, metrics, -1, kind);

                if (onPad && BuildMath.TryFindProximitySnap(parts, metrics, pivot, out BuildMath.SnapHit near)
                    && near.OnTop && parts[near.PartIndex].Kind != PartKind.Capsule)
                {
                    pivot = near.Pivot;
                    host = near.PartIndex;
                    metrics = HullRingMetricsOn(kind, host, near.OnTop, fallback);
                    hasSnap = true;
                    snap = near;
                    valid = CheckPlacement(pivot, metrics, host, kind);
                }
            }
            else
            {
                Vector3 air = BuildGrid.SnapXZ(rayOrigin + (rayDirection * BuildMath.AirFallbackDistance));
                float padTop = Zone.PadTopYAt(new Vector2(air.x, air.z));
                air.y = BuildGrid.SnapFrom(padTop, air.y);
                pivot = new Vector3(air.x, air.y - metrics.Bottom, air.z);
                bool above = (pivot.y + metrics.Bottom) >= (padTop - 0.05f);
                bool notTooHigh = (pivot.y + metrics.Bottom) - padTop <= MaxBuildHeight;
                valid = above && notTooHigh && CheckPlacement(pivot, metrics, -1, kind);

                if (valid && BuildMath.TryFindProximitySnap(parts, metrics, pivot, out BuildMath.SnapHit near)
                    && near.OnTop && parts[near.PartIndex].Kind != PartKind.Capsule)
                {
                    pivot = near.Pivot;
                    host = near.PartIndex;
                    metrics = HullRingMetricsOn(kind, host, near.OnTop, fallback);
                    hasSnap = true;
                    snap = near;
                    valid = CheckPlacement(pivot, metrics, host, kind);
                }
            }

            EnsureGhost(kind, metrics, null);
            lastPivot = pivot;
            lastSnap = snap;
            lastSnapFound = hasSnap;
            hullRingCandidateKind = kind;
            hullRingCandidateHost = host;
            hullRingCandidateRadius = metrics.Radius;
            hullRingCandidateHeight = metrics.Height;
            ghostVisible = true;
            ghostValid = valid;

            if (ghost != null)
            {
                ghost.Root.SetActive(true);
                ghost.Root.transform.localPosition = pivot;
                ghost.Root.transform.localRotation = Quaternion.identity;
                ghost.SetMaterial(valid ? ghostMaterial : invalidMaterial);
            }
        }

        /// <summary>
        /// Sizes of the ring ghost on a node. Standing on another ring it takes
        /// that ring's diameter, and the diameter is locked there: a hull stack
        /// must stay one tube and the seams drop their flanges
        /// (RefreshHullRingJoins needs equal radii). The slot's manual preset
        /// never overrides a ring below. Any other host (tank, separator) and the
        /// pad use the preset's diameter, which stays editable there.
        /// </summary>
        private PartMetrics HullRingMetricsOn(
            PartKind kind, int hostIndex, bool onTop, PartMetrics fallback)
        {
            if (!IsHullRingHost(hostIndex))
            {
                return fallback;
            }

            PartMetrics host = parts[hostIndex].Metrics;
            float radius = Mathf.Clamp(
                onTop ? host.TopRadius : host.Radius,
                PartCatalog.HullRingMinRadius, PartCatalog.HullRingMaxRadius);
            return PartCatalog.MeasureHullRingKind(kind, radius, fallback.Height, false);
        }

        /// <summary>
        /// The host that dictates the diameter: an actual hull ring, not a tank,
        /// a separator or the pad (the inheritance must not spread past rings).
        /// </summary>
        private bool IsHullRingHost(int index)
        {
            return index >= 0 && index < parts.Count
                && PartCatalog.IsHullRing(parts[index].Kind);
        }

        /// <summary>
        /// Diameter the ring in hand would be placed with right now: the one
        /// inherited from the ring under the aim (locked there), or the slot
        /// preset. The size editor starts from this number, so the first arrow
        /// press continues from what the ghost shows instead of jumping back to a
        /// stale preset value.
        /// </summary>
        public float HullRingPlacementDiameter
        {
            get
            {
                if (hullRingAim != null)
                {
                    return hullRingAim.Radius * 2f;
                }

                return ghostVisible && PartCatalog.IsHullRing(ghostKind)
                    ? hullRingCandidateRadius * 2f
                    : 0f;
            }
        }

        /// <summary>
        /// True while the ring in hand is attached to another hull ring: the
        /// diameter is that ring's and the size editors must not change it.
        /// Only ring-on-ring is locked — on a tank, a separator or the pad the
        /// diameter stays the player's.
        /// </summary>
        public bool HullRingPlacementDiameterLocked
        {
            get
            {
                if (hullRingAim != null)
                {
                    return hullRingAim.DiameterLocked;
                }

                return ghostVisible && PartCatalog.IsHullRing(ghostKind)
                    && IsHullRingHost(hullRingCandidateHost);
            }
        }

        // ─── Size drag (RMB held) ────────────────────────────────────────────

        /// <summary>RMB on a valid ring ghost starts the drag instead of placing at once.</summary>
        private void BeginHullRingAim()
        {
            if (!ghostValid || hullRingCandidateRadius <= 0f)
            {
                return;
            }

            if (hullRingCandidateHost >= parts.Count)
            {
                return;
            }

            float height = Mathf.Clamp(
                hullRingCandidateHeight, PartCatalog.HullRingMinHeight, PartCatalog.HullRingMaxHeight);

            var st = new HullRingAimState
            {
                Kind = hullRingCandidateKind,
                HostIndex = hullRingCandidateHost,
                Pivot = lastPivot,
                Radius = hullRingCandidateRadius,
                Height = height,
                StartRadius = hullRingCandidateRadius,
                StartHeight = height,
                Drag = Vector2.zero,
                // Bottom-node aim: the ring hangs under the host, and the parent
                // link plus the node occupancy must be recorded that way round.
                OnTop = !lastSnapFound || lastSnap.OnTop,
                DiameterLocked = IsHullRingHost(hullRingCandidateHost),
                Valid = true,
            };

            hullRingAim = st;

            HideGhost();
            EnsureHullRingAimGhost(st.Kind);
            UpdateHullRingAimGhost(st);
            hullRingHudValid = st.Valid;
            ghostVisible = false;
            ghostValid = false;
        }

        /// <summary>
        /// Mouse travel per 0.1 m step at the current resolution: the same share of
        /// the screen, so the drag feels identical at 720p and 4K.
        /// </summary>
        private static float HullRingStepAxisNow()
        {
            return HullRingStepAxis * Mathf.Max(0.6f, Screen.height / 1080f);
        }

        private void UpdateHullRingAim()
        {
            HullRingAimState st = hullRingAim;
            if (st == null)
            {
                return;
            }

            if (PlayerInput.Up(GameAction.BuildPlace) || !PlayerInput.Held(GameAction.BuildPlace))
            {
                CommitHullRingAim();
                return;
            }

            // Drag in whole 0.1 m steps: left/right widens or narrows the ring,
            // up/down makes it taller or shorter. On another ring left/right is
            // dead: the diameter is the host's and stays the host's, so only the
            // height responds. The mouse is accumulated per frame (the cursor is
            // locked), not read as a cursor position. The result is snapped, so a
            // size carried over from a fit or a blueprint lands on the lattice on
            // the first step instead of staying off it forever.
            st.Drag += PlayerInput.MouseDelta();
            float step = HullRingStepAxisNow();
            float stepsY = Mathf.Round(st.Drag.y / step);

            st.Height = Mathf.Clamp(
                BuildGrid.Snap(st.StartHeight + (stepsY * HullRingStepMeters)),
                PartCatalog.HullRingMinHeight,
                PartCatalog.HullRingMaxHeight);

            float diameter = st.StartRadius * 2f;
            if (!st.DiameterLocked)
            {
                float stepsX = Mathf.Round(st.Drag.x / step);
                diameter = Mathf.Clamp(
                    BuildGrid.Snap((st.StartRadius * 2f) + (stepsX * HullRingStepMeters)),
                    PartCatalog.HullRingMinRadius * 2f,
                    PartCatalog.HullRingMaxRadius * 2f);
            }

            st.Radius = diameter * 0.5f;

            PartMetrics metrics = PartCatalog.MeasureHullRingKind(st.Kind, st.Radius, st.Height, false);
            st.Valid = st.HostIndex < parts.Count
                && CheckPlacement(st.Pivot, metrics, st.HostIndex, st.Kind);

            UpdateHullRingAimGhost(st);
            hullRingHudValid = st.Valid;

            ghostVisible = false;
            ghostValid = false;
        }

        private void CommitHullRingAim()
        {
            HullRingAimState st = hullRingAim;
            if (st == null)
            {
                return;
            }

            PartMetrics metrics = PartCatalog.MeasureHullRingKind(st.Kind, st.Radius, st.Height, false);
            bool valid = st.HostIndex < parts.Count
                && CheckPlacement(st.Pivot, metrics, st.HostIndex, st.Kind);

            if (!valid && TryFitHullRingHeight(st, out float fitted))
            {
                st.Height = fitted;
                metrics = PartCatalog.MeasureHullRingKind(st.Kind, st.Radius, st.Height, false);
                valid = true;
            }

            if (!valid)
            {
                Debug.LogWarning("[Build] кольцо корпуса: место занято, установка отменена");
                CancelHullRingAim();
                return;
            }

            int parent = st.HostIndex >= 0 && st.HostIndex < parts.Count ? st.HostIndex : -1;
            PlacedPart part = AddPart(
                st.Kind, metrics, st.Pivot, parent, parent >= 0 && st.OnTop);
            if (part == null)
            {
                CancelHullRingAim();
                return;
            }

            Debug.Log(string.Format(
                "[Build] {0}: Ø {1:F1} м, высота {2:F2} м, {3}, {4:F0} кг",
                st.Kind == PartKind.HullRingWindow ? "окно кольца корпуса" : "кольцо корпуса",
                metrics.Radius * 2f, metrics.Height,
                st.Kind == PartKind.HullRingWindow ? "остекление" : "полость открыта",
                metrics.MassKg));
            CancelHullRingAim();
        }

        /// <summary>Shrink the ring until it fits under the parts above (if the minimum fits at all).</summary>
        private bool TryFitHullRingHeight(HullRingAimState st, out float height)
        {
            height = PartCatalog.HullRingMinHeight;
            PartMetrics minimum = PartCatalog.MeasureHullRingKind(
                st.Kind, st.Radius, PartCatalog.HullRingMinHeight, false);
            if (!CheckPlacement(st.Pivot, minimum, st.HostIndex, st.Kind))
            {
                return false;
            }

            float lo = PartCatalog.HullRingMinHeight;
            float hi = st.Height;
            for (int i = 0; i < 10; i++)
            {
                float mid = (lo + hi) * 0.5f;
                PartMetrics probe = PartCatalog.MeasureHullRingKind(st.Kind, st.Radius, mid, false);
                if (CheckPlacement(st.Pivot, probe, st.HostIndex, st.Kind))
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }

            // The fit is a real gap: keep the lattice, round DOWN to the last
            // whole 0.1 m that still clears the parts above. A ring that fits
            // only between cells keeps the exact fit (never larger than the gap).
            float grid = BuildGrid.FloorToGrid(lo);
            height = grid >= PartCatalog.HullRingMinHeight ? grid : lo;
            return true;
        }

        private void CancelHullRingAim()
        {
            CancelHullRingGlassAim();
            if (hullRingAim == null && hullRingAimGhost == null)
            {
                return;
            }

            hullRingAim = null;
            if (hullRingAimGhost != null)
            {
                hullRingAimGhost.gameObject.SetActive(false);
            }

        }

        // ─── Aim ghost + HUD ─────────────────────────────────────────────────

        private void EnsureHullRingAimGhost(PartKind kind)
        {
            if (hullRingGhostKind == kind && hullRingAimGhost != null)
            {
                return;
            }

            if (hullRingAimGhost != null)
            {
                Destroy(hullRingAimGhost.gameObject);
                hullRingAimGhost = null;
            }

            bool glazed = kind == PartKind.HullRingWindow;
            var root = new GameObject(glazed ? "HullRingWindow Aim Ghost" : "HullRing Aim Ghost");
            root.transform.SetParent(Zone.transform, false);
            hullRingGhostKind = kind;

            hullRingAimGhost = root.AddComponent<ProceduralHullRing>();
            hullRingAimGhost.Segments = 120;
            hullRingAimGhost.BoltCount = 32;
            hullRingAimGhost.TextureMetersPerTile = 0.5f;
            hullRingAimGhost.Windows = glazed ? 2 : 0;
            hullRingAimGhost.Cavity = glazed ? HullRingMesh.WindowCavity : HullRingMesh.StandardCavity;
            hullRingAimGhost.Sealed = false;
            hullRingGhostPaint = null;
        }

        /// <summary>Does the ring being aimed sit flush on a ring of its own radius?</summary>
        private bool HullRingAimJoinsBelow(HullRingAimState st)
        {
            if (st.HostIndex < 0 || st.HostIndex >= parts.Count)
            {
                return false;
            }

            PlacedPart host = parts[st.HostIndex];
            return PartCatalog.IsHullRing(host.Kind)
                && Mathf.Abs(host.Metrics.TopRadius - st.Radius) <= 0.003f;
        }

        private void UpdateHullRingAimGhost(HullRingAimState st)
        {
            EnsureHullRingAimGhost(st.Kind);
            Material material = st.Valid ? ghostMaterial : invalidMaterial;
            if (hullRingAimGhost == null)
            {
                return;
            }

            Transform t = hullRingAimGhost.transform;
            t.localPosition = st.Pivot;
            t.localRotation = Quaternion.identity;
            if (!hullRingAimGhost.gameObject.activeSelf)
            {
                hullRingAimGhost.gameObject.SetActive(true);
            }

            // The ghost shows the real joint: no flange where it will sit on a ring.
            bool joinBelow = HullRingAimJoinsBelow(st);
            bool changed = Mathf.Abs(hullRingAimGhost.Radius - st.Radius) > 1e-3f
                || Mathf.Abs(hullRingAimGhost.Height - st.Height) > 0.002f
                || hullRingAimGhost.JoinBottom != joinBelow;
            if (changed)
            {
                hullRingAimGhost.Radius = st.Radius;
                hullRingAimGhost.Height = st.Height;
                hullRingAimGhost.JoinBottom = joinBelow;
                hullRingAimGhost.Rebuild();
                hullRingGhostPaint = null;
            }

            var meshRenderer = hullRingAimGhost.GetComponent<MeshRenderer>();
            if (meshRenderer != null && hullRingGhostPaint != material)
            {
                for (int i = 0; i < hullRingGhostMaterials.Length; i++)
                {
                    hullRingGhostMaterials[i] = material;
                }

                meshRenderer.sharedMaterials = hullRingGhostMaterials;
                meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                hullRingGhostPaint = material;
            }
        }

        /// <summary>
        /// Two numbers on the reticle while a drag runs: height above it, diameter
        /// below (or the glazing width while the pane is being stretched). No
        /// plate — the game's other world labels are stroked text, so this one is too.
        /// </summary>
        private void DrawHullRingHud()
        {
            if (hullRingAim == null && hullRingGlassAim == null)
            {
                return;
            }

            EnsureHullRingHudStyle();
            float scale = Mathf.Max(0.5f, Screen.height / 1080f);
            float centerX = Screen.width * 0.5f;
            float centerY = Screen.height * 0.5f;

            if (hullRingGlassAim != null)
            {
                PlacedPart target = hullRingGlassAim.Index >= 0 && hullRingGlassAim.Index < parts.Count
                    ? parts[hullRingGlassAim.Index]
                    : null;
                float share = target != null ? target.WindowShare : hullRingGlassAim.Share;
                DrawHullRingReadout(new Vector2(centerX, centerY - (76f * scale)),
                    "СТЕКЛО", Mathf.RoundToInt(share * 100f) + " %", scale);
                DrawHullRingReadout(new Vector2(centerX, centerY + (76f * scale)),
                    "ДУГА", Mathf.RoundToInt(share * 360f) + "°", scale);
                return;
            }

            DrawHullRingReadout(new Vector2(centerX, centerY - (76f * scale)),
                "H", hullRingAim.Height.ToString("F2") + " м", scale);
            DrawHullRingReadout(new Vector2(centerX, centerY + (76f * scale)),
                "Ø", (hullRingAim.Radius * 2f).ToString("F2") + " м"
                    + (hullRingAim.DiameterLocked ? " · от кольца" : string.Empty), scale);
        }

        /// <summary>One big stroked label centred on the reticle: "H 1,00 м".</summary>
        private void DrawHullRingReadout(Vector2 center, string label, string value, float scale)
        {
            hullRingReadoutStyle.fontSize = UiFonts.FitSize(Mathf.RoundToInt(24f * scale));
            string text = label + " " + value;

            var rect = new Rect(center.x - (300f * scale), center.y - (18f * scale),
                600f * scale, 36f * scale);

            // Eight-way outline: the only backing the text gets over the ground
            // and the sky (same recipe as BuilderUI.DrawHotbarText).
            Color previous = GUI.color;
            float stroke = Mathf.Max(0.8f, scale);
            GUI.color = new Color(0f, 0f, 0f, 0.85f);
            for (int i = 0; i < 8; i++)
            {
                float angle = i * (Mathf.PI * 2f / 8f);
                GUI.Label(new Rect(rect.x + (Mathf.Cos(angle) * stroke),
                    rect.y + (Mathf.Sin(angle) * stroke), rect.width, rect.height), text, hullRingReadoutStyle);
            }

            GUI.color = hullRingHudValid ? Color.white : new Color(1f, 0.62f, 0.58f, 1f);
            GUI.Label(rect, text, hullRingReadoutStyle);
            GUI.color = previous;
        }

        /// <summary>Small prompt while the empty hand is over an installed ring.</summary>
        private void DrawHullRingSealPrompt()
        {
            if (hullRingSealTarget < 0 || hullRingSealTarget >= parts.Count)
            {
                return;
            }

            EnsureHullRingHudStyle();
            if (hullRingSealStyle == null)
            {
                hullRingSealStyle = new GUIStyle(GUI.skin.label)
                {
                    font = UiFonts.Regular,
                    fontStyle = FontStyle.Normal,
                    richText = true,
                    alignment = TextAnchor.MiddleLeft,
                    wordWrap = false
                };
            }

            float scale = Mathf.Max(0.5f, Screen.height / 1080f);
            hullRingSealStyle.fontSize = UiFonts.FitSize(Mathf.RoundToInt(16f * scale));
            PlacedPart target = parts[hullRingSealTarget];
            bool sealedRing = target.Sealed;
            bool glazed = target.Kind == PartKind.HullRingWindow;
            bool onGlass = glazed && hullRingAimOnGlass;
            string text = onGlass
                ? "<b>СТЕКЛО</b> · " + Mathf.RoundToInt(target.WindowShare * 100f)
                    + " % окружности · дуга " + Mathf.RoundToInt(target.WindowShare * 360f) + "°\n"
                    + "<b>ПКМ + ←/→</b> — ширина остекления, шаг 10 % · по стене — запаять"
                : glazed
                    ? (sealedRing
                        ? "<b>ЛАЙНЕР ЗАПАЯН</b> · стена гладкая · стекло на месте\n<b>ПКМ</b> — распаять"
                        : "<b>ПОЛОСТЬ ОТКРЫТА</b> · 106 мм · под провода · стекло на месте\n<b>ПКМ</b> — запаять лайнером")
                    : (sealedRing
                        ? "<b>ЛАЙНЕР ЗАПАЯН</b> · стена гладкая\n<b>ПКМ</b> — распаять"
                        : "<b>ПОЛОСТЬ ОТКРЫТА</b> · 96 мм · под провода\n<b>ПКМ</b> — запаять лайнером");
            float w = 520f * scale;
            float h = 56f * scale;
            var box = new Rect((Screen.width * 0.5f) + (70f * scale),
                (Screen.height * 0.5f) + (30f * scale), w, h);
            Color previous = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(box, Texture2D.whiteTexture);
            GUI.color = onGlass
                ? new Color(0.55f, 0.86f, 1f, 1f)
                : sealedRing ? new Color(1f, 0.80f, 0.50f, 1f) : new Color(0.55f, 1f, 0.65f, 1f);
            GUI.Label(new Rect(box.x + (12f * scale), box.y + (2f * scale),
                w - (24f * scale), h - (4f * scale)), text, hullRingSealStyle);
            GUI.color = previous;
        }

        private void EnsureHullRingHudStyle()
        {
            if (hullRingReadoutStyle == null)
            {
                hullRingReadoutStyle = new GUIStyle(GUI.skin.label)
                {
                    // The inventory's typeface, one weight up from its body text.
                    font = UiFonts.Bold,
                    fontStyle = FontStyle.Normal,
                    fontSize = UiFonts.FitSize(24),
                    richText = false,
                    alignment = TextAnchor.MiddleCenter,
                    wordWrap = false,
                    clipping = TextClipping.Overflow
                };
                hullRingReadoutStyle.normal.textColor = Color.white;
                hullRingReadoutStyle.hover.textColor = Color.white;
                hullRingReadoutStyle.active.textColor = Color.white;
            }
        }
    }
}
