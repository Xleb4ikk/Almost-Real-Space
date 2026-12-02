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
    ///      node. Its diameter is taken from that node (the outer skin is flush with
    ///      the host); the pad fallback uses the preset diameter.
    ///   2. RMB starts the height drag. Moving the aim up or down changes the ring
    ///      height (release — place). A plain click keeps the preset height.
    ///   3. A ring that touches another ring of the same radius has no flange on that
    ///      end: the two read as one monolithic tube (RefreshHullRingJoins). They stay
    ///      separate parts: own collider, own Alt highlight, own seal state.
    ///   4. The seal is a separate action on an INSTALLED ring: empty hand, aim at it,
    ///      press RMB. The liner is welded in flush with the wall (the weld glows for
    ///      a moment and cools) or cut out again. The visual is rebuilt and the mass
    ///      changes. The cavity is the service channel for wires and pipes: lay them
    ///      while it is open, seal it and they are gone from sight.
    ///
    /// The aim math is the fairing's vertical plane through the axis (FairingAim),
    /// but only the height is read: the radius is locked to the host node.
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
            public float StartHeight;
            public float AnchorAimY;
            public bool Valid;
        }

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

        // HUD
        private string hullRingHudTitle;
        private string hullRingHudValues;
        private bool hullRingHudValid = true;
        private GUIStyle hullRingHudStyle;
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
                part.Kind, part.Metrics.Radius, part.Metrics.Height, sealedNow);
            RefreshHullRingPart(part, true);
            bool glazed = part.Kind == PartKind.HullRingWindow;
            Debug.Log(string.Format(
                "[Build] {0} {1}: Ø {2:F1} м, высота {3:F2} м, масса {4:F0} кг",
                glazed ? "окно кольца" : "кольцо корпуса",
                sealedNow ? "запаяно" : "распаяно",
                part.Metrics.Radius * 2f, part.Metrics.Height, part.Metrics.MassKg));
            return true;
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
                ring.SetSealed(part.Sealed, animate);
            }

            part.Visual.Renderers = part.Visual.Root.GetComponentsInChildren<Renderer>(true);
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
        }

        // ─── Ghost placement (before the height drag) ────────────────────────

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

            // A free TOP node of a stack part: the ring takes its radius.
            if (BuildMath.TryFindSnap(parts, fallback, rayOrigin, rayDirection, coneTangent,
                    out BuildMath.SnapHit hit)
                && hit.OnTop && parts[hit.PartIndex].Kind != PartKind.Capsule)
            {
                PartMetrics partner = parts[hit.PartIndex].Metrics;
                float radius = Mathf.Clamp(
                    partner.TopRadius, PartCatalog.HullRingMinRadius, PartCatalog.HullRingMaxRadius);
                metrics = PartCatalog.MeasureHullRingKind(kind, radius, fallback.Height, false);
                pivot = hit.Pivot;
                host = hit.PartIndex;
                hasSnap = true;
                snap = hit;
                valid = CheckPlacement(pivot, metrics, host, kind);
            }
            else if (TryRayToSurface(camera, out Vector3 hitPoint, out bool onPad))
            {
                pivot = new Vector3(hitPoint.x, hitPoint.y - metrics.Bottom, hitPoint.z);
                valid = onPad && CheckPlacement(pivot, metrics, -1, kind);

                if (onPad && BuildMath.TryFindProximitySnap(parts, metrics, pivot, out BuildMath.SnapHit near)
                    && near.OnTop && parts[near.PartIndex].Kind != PartKind.Capsule)
                {
                    PartMetrics partner = parts[near.PartIndex].Metrics;
                    float radius = Mathf.Clamp(
                        partner.TopRadius, PartCatalog.HullRingMinRadius, PartCatalog.HullRingMaxRadius);
                    metrics = PartCatalog.MeasureHullRingKind(kind, radius, fallback.Height, false);
                    pivot = near.Pivot;
                    host = near.PartIndex;
                    hasSnap = true;
                    snap = near;
                    valid = CheckPlacement(pivot, metrics, host, kind);
                }
            }
            else
            {
                Vector3 air = rayOrigin + (rayDirection * BuildMath.AirFallbackDistance);
                pivot = new Vector3(air.x, air.y - metrics.Bottom, air.z);
                float padTop = Zone.PadTopYAt(new Vector2(pivot.x, pivot.z));
                bool above = (pivot.y + metrics.Bottom) >= (padTop - 0.05f);
                bool notTooHigh = (pivot.y + metrics.Bottom) - padTop <= MaxBuildHeight;
                valid = above && notTooHigh && CheckPlacement(pivot, metrics, -1, kind);

                if (valid && BuildMath.TryFindProximitySnap(parts, metrics, pivot, out BuildMath.SnapHit near)
                    && near.OnTop && parts[near.PartIndex].Kind != PartKind.Capsule)
                {
                    PartMetrics partner = parts[near.PartIndex].Metrics;
                    float radius = Mathf.Clamp(
                        partner.TopRadius, PartCatalog.HullRingMinRadius, PartCatalog.HullRingMaxRadius);
                    metrics = PartCatalog.MeasureHullRingKind(kind, radius, fallback.Height, false);
                    pivot = near.Pivot;
                    host = near.PartIndex;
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

        // ─── Height drag (RMB held) ──────────────────────────────────────────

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
                StartHeight = height,
                Valid = true,
            };

            st.AnchorAimY = AimHeightAt(st.Pivot, st.Pivot.y);
            hullRingAim = st;

            HideGhost();
            EnsureHullRingAimGhost(st.Kind);
            UpdateHullRingAimGhost(st);
            SetHullRingHud(st);
            ghostVisible = false;
            ghostValid = false;
        }

        /// <summary>Height the aim ray picks on the vertical plane through the ring axis.</summary>
        private bool TryAimHeight(Vector3 pivot, out float aimY)
        {
            aimY = pivot.y;
            Camera camera = Camera.main;
            if (camera == null)
            {
                return false;
            }

            Vector3 rayOrigin = Zone.RenderToSite(camera.transform.position);
            Vector3 rayDirection = Zone.transform.InverseTransformDirection(camera.transform.forward);
            return FairingAim.TryAimRing(rayOrigin, rayDirection, new Vector2(pivot.x, pivot.z),
                BuildMath.SnapReach + 10f, out _, out aimY, out _);
        }

        private float AimHeightAt(Vector3 pivot, float fallback)
        {
            return TryAimHeight(pivot, out float aimY) ? aimY : fallback;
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

            if (TryAimHeight(st.Pivot, out float aimY))
            {
                // Relative drag: a plain click keeps the preset height; pulling the
                // crosshair up makes the ring taller, down makes it shorter.
                st.Height = Mathf.Clamp(
                    st.StartHeight + (aimY - st.AnchorAimY),
                    PartCatalog.HullRingMinHeight,
                    PartCatalog.HullRingMaxHeight);
            }

            PartMetrics metrics = PartCatalog.MeasureHullRingKind(st.Kind, st.Radius, st.Height, false);
            st.Valid = st.HostIndex < parts.Count
                && CheckPlacement(st.Pivot, metrics, st.HostIndex, st.Kind);

            UpdateHullRingAimGhost(st);
            SetHullRingHud(st);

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
                st.Kind, metrics, st.Pivot, parent, parent >= 0);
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

            height = lo;
            return true;
        }

        private void CancelHullRingAim()
        {
            if (hullRingAim == null && hullRingAimGhost == null)
            {
                hullRingHudTitle = null;
                hullRingHudValues = null;
                return;
            }

            hullRingAim = null;
            hullRingHudTitle = null;
            hullRingHudValues = null;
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

        private void SetHullRingHud(HullRingAimState st)
        {
            PartMetrics metrics = PartCatalog.MeasureHullRingKind(st.Kind, st.Radius, st.Height, false);
            bool glazed = st.Kind == PartKind.HullRingWindow;
            hullRingHudValid = st.Valid;
            hullRingHudTitle = glazed
                ? "КОЛЬЦО КОРПУСА M-05W · 2 ОКНА 54° · ПОЛОСТЬ ОТКРЫТА"
                : "КОЛЬЦО КОРПУСА M-05 · ПОЛОСТЬ ОТКРЫТА";
            string mass = metrics.MassKg >= 1000d
                ? (metrics.MassKg / 1000d).ToString("F1") + " т"
                : metrics.MassKg.ToString("F0") + " кг";
            hullRingHudValues = "Ø " + (st.Radius * 2f).ToString("F1") + " м  ·  высота "
                + st.Height.ToString("F2") + " м\n"
                + "Масса " + mass + (glazed
                    ? (HullRingMesh.WindowsFit(st.Radius, st.Height)
                        ? "  ·  стена 138 мм · стекло в окнах"
                        : "  ·  мало высоты для окон (от 0.30 м)")
                    : "  ·  стена 128 мм (16 / 96 / 16)")
                + "\nПКМ вверх/вниз — высота · отпустите — поставить";
        }

        private void DrawHullRingHud()
        {
            if (hullRingAim == null || string.IsNullOrEmpty(hullRingHudTitle))
            {
                return;
            }

            EnsureHullRingHudStyle();
            float scale = Mathf.Max(0.5f, Screen.height / 1080f);
            hullRingHudStyle.fontSize = UiFonts.FitSize(Mathf.RoundToInt(17f * scale));
            float w = 500f * scale;
            float h = 116f * scale;
            var box = new Rect((Screen.width * 0.5f) + (70f * scale),
                (Screen.height * 0.5f) + (30f * scale), w, h);
            Color previous = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(box, Texture2D.whiteTexture);
            GUI.color = hullRingHudValid
                ? new Color(0.55f, 1f, 0.65f, 1f)
                : new Color(1f, 0.55f, 0.5f, 1f);
            GUI.Label(new Rect(box.x + (12f * scale), box.y + (8f * scale),
                w - (24f * scale), 26f * scale), "<b>" + hullRingHudTitle + "</b>", hullRingHudStyle);
            GUI.color = Color.white;
            GUI.Label(new Rect(box.x + (12f * scale), box.y + (34f * scale),
                w - (24f * scale), 74f * scale), hullRingHudValues, hullRingHudStyle);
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
            string text = glazed
                ? (sealedRing
                    ? "<b>ЛАЙНЕР ЗАПАЯН</b> · стена гладкая · стекло на месте\n<b>ПКМ</b> — распаять"
                    : "<b>ПОЛОСТЬ ОТКРЫТА</b> · 106 мм · под провода · стекло на месте\n<b>ПКМ</b> — запаять лайнером")
                : (sealedRing
                    ? "<b>ЛАЙНЕР ЗАПАЯН</b> · стена гладкая\n<b>ПКМ</b> — распаять"
                    : "<b>ПОЛОСТЬ ОТКРЫТА</b> · 96 мм · под провода\n<b>ПКМ</b> — запаять лайнером");
            float w = 440f * scale;
            float h = 56f * scale;
            var box = new Rect((Screen.width * 0.5f) + (70f * scale),
                (Screen.height * 0.5f) + (30f * scale), w, h);
            Color previous = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(box, Texture2D.whiteTexture);
            GUI.color = sealedRing
                ? new Color(1f, 0.80f, 0.50f, 1f)
                : new Color(0.55f, 1f, 0.65f, 1f);
            GUI.Label(new Rect(box.x + (12f * scale), box.y + (2f * scale),
                w - (24f * scale), h - (4f * scale)), text, hullRingSealStyle);
            GUI.color = previous;
        }

        private void EnsureHullRingHudStyle()
        {
            if (hullRingHudStyle == null)
            {
                hullRingHudStyle = new GUIStyle(GUI.skin.label)
                {
                    font = UiFonts.Regular,
                    fontStyle = FontStyle.Normal,
                    richText = true,
                    alignment = TextAnchor.UpperLeft,
                    wordWrap = false
                };
            }
        }
    }
}
