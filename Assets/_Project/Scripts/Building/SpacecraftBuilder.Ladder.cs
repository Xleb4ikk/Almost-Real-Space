using Galilego.Spacecraft;
using Galilego.UI;
using Galilego.Universe;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// M-10 LADDER placement (a part of SpacecraftBuilder).
    ///
    /// The ladder is interior/exterior furniture, not a stack node. It stands on
    /// a cylinder: the skin of a ring, separator or cylindrical tank, the bore of
    /// a hull ring, or the rim of the hole of an M-06 deck. It may run from one
    /// part to the next while they share the axis and the radius; engines, cones,
    /// the capsule and fairings end the chain (see <see cref="LadderRules"/>).
    ///
    /// Placing is ONE gesture, with the camera free:
    ///   1. aim at the wall where the landing should be and press RMB — that
    ///      point is the top of the ladder (the floor the climber steps onto);
    ///   2. keep RMB held and look DOWN at the floor (or at the wall below):
    ///      the foot follows the aim, rungs are spaced evenly over the length,
    ///      the foot snaps onto a floor that really holds it;
    ///   3. release RMB — the ladder is placed (nothing is placed if the ghost is red).
    ///
    /// Against an M-07 floor the ladder turns onto the hatch by itself, so the
    /// rails go through the keyhole dead centre; against an M-06 deck it hangs
    /// from the edge of the hole.
    /// </summary>
    public sealed partial class SpacecraftBuilder
    {
        private sealed class LadderAimState
        {
            /// <summary>The wall spot from the press: host, radius, angle and the press height.</summary>
            public LadderMountInfo Mount;

            /// <summary>This frame's resolved mount: the landing may have moved up.</summary>
            public LadderMountInfo Frame;

            /// <summary>Height under the reticle when RMB went down.</summary>
            public float StartY;

            /// <summary>Last aimed height (the other end of the ladder).</summary>
            public float AimY;

            public float LandingY;
            public float FootY;
            public bool Valid;
            public string Reason;
        }

        private LadderAimState ladderAim;
        private ProceduralLadder ladderPlacementGhost;
        private Material ladderGhostPaint;
        private readonly Material[] ladderGhostMaterials = new Material[ProceduralLadder.SubmeshCount];
        private readonly Vector3[] ladderRay = new Vector3[1];

        // Candidate from UpdateLadderPlacement, read by BeginLadderAim.
        private bool ladderCandidateValid;
        private LadderMountInfo ladderCandidate;

        // ─── Aim / ghost ────────────────────────────────────────────────────

        /// <summary>
        /// The ladder in hand: find the wall under the reticle and show the
        /// default ladder as a ghost at the snapped landing. Invalid surfaces get
        /// no ghost and a reason in the build HUD.
        /// </summary>
        private void UpdateLadderPlacement()
        {
            aim = default;
            ghostVisible = false;
            ghostValid = false;

            // Hide the generic ghost of a previously selected part, but leave the
            // ladder ghost alone: toggling it every frame would rerun OnEnable.
            if (ghost != null && ghost.Root != null)
            {
                ghost.Root.SetActive(false);
            }

            HideFairingSectionGhost();
            feedback.Hide();

            if (!TryFindLadderMount(out LadderMountInfo mount, out string reason))
            {
                HideLadderGhost();
                ladderCandidateValid = false;
                aim.Visible = true;
                aim.Valid = false;
                aim.Connected = false;
                aim.CanFit = false;
                aim.Name = PartCatalog.DisplayName(PartKind.Ladder);
                aim.Reason = reason ?? "прицельтесь в стенку кольца, бака или кромку полки";
                return;
            }

            float below = Mathf.Clamp(PartCatalog.LadderDefaultBelow, LadderMesh.MinBelow,
                Mathf.Max(LadderMesh.MinBelow, mount.TopY - mount.BottomLimit));
            float foot = LadderRules.SnapFoot(parts, mount, mount.TopY - below);
            below = Mathf.Max(LadderMesh.MinBelow, mount.TopY - foot);
            bool free = LadderRules.CheckPath(parts, mount, foot, LadderMesh.GrabHeight, out string pathReason);

            var shape = new LadderShape(below + LadderMesh.GrabHeight, LadderMesh.GrabHeight,
                mount.Radius, mount.Mode);
            EnsureLadderGhost(shape);
            UpdateLadderGhostPose(mount, free ? ghostMaterial : invalidMaterial);

            ladderCandidate = mount;
            ladderCandidateValid = true;

            // The drag may still fix a red default, so the click is always allowed
            // once a wall is found; the commit validates the final length.
            ghostVisible = true;
            ghostValid = true;
            lastPivot = mount.Pivot;
            lastMetrics = PartCatalog.MeasureLadder(below, LadderMesh.GrabHeight, mount.Radius, mount.Mode);
            lastSnapFound = false;

            aim.Visible = true;
            aim.Valid = free;
            aim.Connected = false;
            aim.Fitted = false;
            aim.CanFit = false;
            aim.Name = PartCatalog.DisplayName(PartKind.Ladder);
            aim.TargetName = LadderTargetName(mount);
            aim.Diameter = 0f;
            aim.NodeDiameter = 0f;
            aim.Reason = free ? null : pathReason;
            feedback.Hide();
        }

        private string LadderTargetName(LadderMountInfo mount)
        {
            switch (mount.Mode)
            {
                case LadderMount.DeckEdge:
                    return "кромка полки M-06";
                case LadderMount.Interior:
                    return "стенка кольца изнутри";
                default:
                    return mount.HostIndex >= 0 && mount.HostIndex < parts.Count
                        ? PartCatalog.DisplayName(parts[mount.HostIndex].Kind) + " · снаружи"
                        : "обшивка";
            }
        }

        /// <summary>
        /// The surface under the reticle, nearest along the ray: part shapes come
        /// from BuildMath, plus the free edge of the M-06 decks (6 cm tall — only
        /// hittable through a generous band). A fairing shell in front blocks the mount.
        /// </summary>
        private bool TryFindLadderMount(out LadderMountInfo mount, out string reason)
        {
            mount = default;
            reason = null;
            Camera camera = Camera.main;
            if (camera == null || Zone == null || parts.Count == 0)
            {
                return false;
            }

            Vector3 rayOrigin = Zone.RenderToSite(camera.transform.position);
            Vector3 rayDirection = Zone.transform.InverseTransformDirection(camera.transform.forward);

            if (aimVotes.Length < parts.Count)
            {
                aimVotes = new int[Mathf.Max(16, parts.Count)];
            }

            ladderRay[0] = rayDirection;
            if (!BuildMath.TryRaycastParts(parts, rayOrigin, ladderRay, aimVotes,
                    BuildMath.SnapReach, out int index, out float distance))
            {
                index = -1;
                distance = BuildMath.SnapReach;
            }

            for (int i = 0; i < parts.Count; i++)
            {
                if (parts[i].Kind == PartKind.Shelf
                    && LadderRules.RayShelfRim(parts[i], rayOrigin, rayDirection, out float rimT)
                    && rimT < distance - 0.02f)
                {
                    index = i;
                    distance = rimT;
                }
            }

            if (index < 0)
            {
                return false;
            }

            if (TryRaycastFairingShells(rayOrigin, rayDirection, out _, out float shellDistance)
                && shellDistance < distance - 0.01f)
            {
                reason = "перед стенкой обтекатель";
                return false;
            }

            Vector3 hit = rayOrigin + (rayDirection * distance);

            // Middle-button rotation turns the ladder around the aimed part's axis:
            // rotate the hit point around that axis by the pending angle (clockwise
            // for a right drag) before the wall classification reads its angle.
            if (Mathf.Abs(rotatePendingDeg) > 1e-4f && index >= 0 && index < parts.Count)
            {
                float rad = rotatePendingDeg * Mathf.Deg2Rad;
                float sn = Mathf.Sin(rad);
                float cs = Mathf.Cos(rad);
                Vector3 axis = parts[index].Pivot;
                float rx = hit.x - axis.x;
                float rz = hit.z - axis.z;
                hit.x = axis.x + (rx * cs) + (rz * sn);
                hit.z = axis.z + (rz * cs) - (rx * sn);
            }

            return LadderRules.TryClassify(parts, index, hit, out mount, out reason);
        }

        private void BeginLadderAim()
        {
            if (!ghostVisible || !ladderCandidateValid)
            {
                return;
            }

            LadderMountInfo mount = ladderCandidate;
            if (mount.HostIndex < 0 || mount.HostIndex >= parts.Count)
            {
                return;
            }

            ladderAim = new LadderAimState
            {
                Mount = mount,
                Frame = mount,
                StartY = mount.TopY,
                AimY = mount.TopY - PartCatalog.LadderDefaultBelow,
                LandingY = mount.TopY,
                Valid = true,
            };
            RecomputeLadderAim();

            HideGhost();
            ladderPlacementGhost.gameObject.SetActive(true);
            ghostVisible = false;
            ghostValid = false;
            UpdateLadderAimGhost(ladderAim);
        }

        /// <summary>
        /// Resolve the ladder for the two aimed heights: the higher one is the
        /// landing, the lower one the foot. So the ladder grows BOTH ways — press
        /// at the bottom and pull up, or press at the top and pull down — and its
        /// length is exactly the distance the player drags, snapped to the decks.
        /// </summary>
        private bool RecomputeLadderAim()
        {
            LadderAimState st = ladderAim;
            if (st == null)
            {
                return false;
            }

            float landing = Mathf.Max(st.StartY, st.AimY);
            if (!LadderRules.Refit(parts, st.Mount, landing, out LadderMountInfo frame, out string refitReason))
            {
                st.Frame = st.Mount;
                st.LandingY = st.Mount.TopY;
                st.FootY = st.Mount.TopY - LadderMesh.MinBelow;
                st.Valid = false;
                st.Reason = refitReason;
                return false;
            }

            st.Frame = frame;
            st.LandingY = frame.TopY;

            float footAim = frame.Mode == LadderMount.DeckEdge
                ? st.AimY                       // hung from a rim: the foot follows the aim
                : Mathf.Min(st.StartY, st.AimY);
            st.FootY = LadderRules.SnapFoot(parts, frame, footAim);
            st.Valid = LadderRules.CheckPath(parts, frame, st.FootY, LadderMesh.GrabHeight, out string reason);
            st.Reason = reason;
            return st.Valid;
        }

        /// <summary>
        /// Height the aim points at: a deck top, a wall point, or — when looking
        /// down at nothing — the ground under the rocket. False: keep the last one.
        /// </summary>
        private bool TryLadderAimHeight(out float y)
        {
            y = 0f;
            Camera camera = Camera.main;
            if (camera == null || Zone == null)
            {
                return false;
            }

            Vector3 rayOrigin = Zone.RenderToSite(camera.transform.position);
            Vector3 rayDirection = Zone.transform.InverseTransformDirection(camera.transform.forward);
            if (aimVotes.Length < parts.Count)
            {
                aimVotes = new int[Mathf.Max(16, parts.Count)];
            }

            ladderRay[0] = rayDirection;
            if (BuildMath.TryRaycastParts(parts, rayOrigin, ladderRay, aimVotes,
                    BuildMath.SnapReach, out int index, out float distance))
            {
                PlacedPart p = parts[index];
                Vector3 hit = rayOrigin + (rayDirection * distance);
                if (p.Kind == PartKind.Ladder)
                {
                    // A rung is not a floor: aiming down past a placed ladder means
                    // the ground, and the foot must not jump onto the rung.
                    if (rayDirection.y < -0.05f)
                    {
                        y = LadderRules.GroundY(parts);
                        return true;
                    }

                    return false;
                }

                if (p.Kind == PartKind.Floor || p.Kind == PartKind.Shelf)
                {
                    // A deck seen from above: its top is the floor. From below (the
                    // player looks up through a hatch) it says nothing about the foot.
                    if (hit.y >= p.Pivot.y - 0.04f)
                    {
                        y = p.Pivot.y;
                        return true;
                    }

                    return false;
                }

                y = hit.y;
                return true;
            }

            if (rayDirection.y < -0.05f)
            {
                y = LadderRules.GroundY(parts);
                return true;
            }

            return false;
        }

        private void UpdateLadderAim()
        {
            LadderAimState st = ladderAim;
            if (st == null)
            {
                return;
            }

            if (PlayerInput.Up(GameAction.BuildPlace))
            {
                CommitLadderAim();
                return;
            }

            if (!PlayerInput.Held(GameAction.BuildPlace))
            {
                // The button was lost (menu, focus, settings): drop the gesture
                // instead of installing a ladder where the eye happens to be.
                CancelLadderAim();
                return;
            }

            if (st.Mount.HostIndex < 0 || st.Mount.HostIndex >= parts.Count)
            {
                CancelLadderAim();
                return;
            }

            if (TryLadderAimHeight(out float y))
            {
                st.AimY = y;
            }

            RecomputeLadderAim();
            UpdateLadderAimGhost(st);
        }

        private void CommitLadderAim()
        {
            LadderAimState st = ladderAim;
            if (st == null)
            {
                return;
            }

            if (!RecomputeLadderAim()
                || st.Frame.HostIndex < 0 || st.Frame.HostIndex >= parts.Count)
            {
                Debug.LogWarning("[Build] лестница M-10: "
                    + (st.Reason ?? "нельзя поставить") + ", установка отменена");
                CancelLadderAim();
                return;
            }

            LadderMountInfo mount = st.Frame;
            float below = st.LandingY - st.FootY;
            PartMetrics metrics = PartCatalog.MeasureLadder(below, LadderMesh.GrabHeight, mount.Radius, mount.Mode);
            PlacedPart part = AddPart(
                PartKind.Ladder, metrics, mount.Pivot, mount.HostIndex, false,
                null, mount.Rotation, radial: true, group: 0,
                hullRingSealed: false, hullRingWindowShare: PartCatalog.HullRingWindowShareDefault,
                ladderMode: (int)mount.Mode);
            if (part == null)
            {
                CancelLadderAim();
                return;
            }

            Debug.Log(string.Format(
                "[Build] лестница M-10 ({0}): {1:F2} м, ступеней {2}, {3:F0} кг",
                mount.Mode, metrics.Height, LadderMesh.RungCount(below), metrics.MassKg));
            FinishPlacementKeepShape();
        }

        private void CancelLadderAim()
        {
            ladderAim = null;
            HideLadderGhost();
            ghostVisible = false;
            ghostValid = false;
        }

        // ─── Ghost ──────────────────────────────────────────────────────────

        private void EnsureLadderGhost(LadderShape shape)
        {
            if (ladderPlacementGhost == null)
            {
                var root = new GameObject("Ladder M-10 Aim Ghost");
                root.transform.SetParent(Zone.transform, false);
                ladderPlacementGhost = root.AddComponent<ProceduralLadder>();
                PartCatalog.ApplyLadderMaterials(ladderPlacementGhost, ghostMaterial, ghostMaterial);
                ladderGhostPaint = null;

                var renderer = ladderPlacementGhost.GetComponent<MeshRenderer>();
                if (renderer != null)
                {
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }

            if (!ladderPlacementGhost.gameObject.activeSelf)
            {
                ladderPlacementGhost.gameObject.SetActive(true);
            }

            bool changed = Mathf.Abs(ladderPlacementGhost.Length - shape.Length) > 1e-4f
                || Mathf.Abs(ladderPlacementGhost.Above - shape.Above) > 1e-4f
                || Mathf.Abs(ladderPlacementGhost.WallRadius - shape.WallRadius) > 1e-4f
                || ladderPlacementGhost.Mount != shape.Mount;
            if (!changed)
            {
                return;
            }

            ladderPlacementGhost.Length = shape.Length;
            ladderPlacementGhost.Above = shape.Above;
            ladderPlacementGhost.WallRadius = shape.WallRadius;
            ladderPlacementGhost.Mount = shape.Mount;
            ladderPlacementGhost.Rebuild();
            ladderGhostPaint = null;
        }

        private void UpdateLadderGhostPose(LadderMountInfo mount, Material material)
        {
            if (ladderPlacementGhost == null)
            {
                return;
            }

            Transform t = ladderPlacementGhost.transform;
            t.localPosition = mount.Pivot;
            t.localRotation = mount.Rotation;
            if (!ladderPlacementGhost.gameObject.activeSelf)
            {
                ladderPlacementGhost.gameObject.SetActive(true);
            }

            ApplyLadderGhostPaint(material);
        }

        private void UpdateLadderAimGhost(LadderAimState st)
        {
            float below = Mathf.Max(0.1f, st.LandingY - st.FootY);
            var shape = new LadderShape(below + LadderMesh.GrabHeight, LadderMesh.GrabHeight,
                st.Frame.Radius, st.Frame.Mode);
            EnsureLadderGhost(shape);
            UpdateLadderGhostPose(st.Frame, st.Valid ? ghostMaterial : invalidMaterial);

            aim.Visible = true;
            aim.Valid = st.Valid;
            aim.Name = PartCatalog.DisplayName(PartKind.Ladder);
            aim.TargetName = LadderTargetName(st.Frame);
            aim.Reason = st.Valid ? null : st.Reason;
            hullRingHudValid = st.Valid;
        }

        private void ApplyLadderGhostPaint(Material material)
        {
            if (ladderPlacementGhost == null || ladderGhostPaint == material)
            {
                return;
            }

            var renderer = ladderPlacementGhost.GetComponent<MeshRenderer>();
            if (renderer == null)
            {
                return;
            }

            for (int i = 0; i < ladderGhostMaterials.Length; i++)
            {
                ladderGhostMaterials[i] = material;
            }

            renderer.sharedMaterials = ladderGhostMaterials;
            ladderGhostPaint = material;
        }

        private void HideLadderGhost()
        {
            if (ladderPlacementGhost != null)
            {
                ladderPlacementGhost.gameObject.SetActive(false);
            }

            ladderGhostPaint = null;
        }

        // ─── HUD ────────────────────────────────────────────────────────────

        /// <summary>Length and rung count while the RMB drag runs.</summary>
        private void DrawLadderHud()
        {
            LadderAimState st = ladderAim;
            if (st == null)
            {
                return;
            }

            EnsureHullRingHudStyle();
            float scale = Mathf.Max(0.5f, Screen.height / 1080f);
            float centerX = Screen.width * 0.5f;
            float centerY = Screen.height * 0.5f;
            float below = st.LandingY - st.FootY;
            float length = below + LadderMesh.GrabHeight;

            hullRingHudValid = st.Valid;
            DrawHullRingReadout(new Vector2(centerX, centerY - (76f * scale)),
                "ДЛИНА", length.ToString("F2") + " м", scale);
            DrawHullRingReadout(new Vector2(centerX, centerY + (76f * scale)),
                "СТУПЕНЕЙ", LadderMesh.RungCount(Mathf.Max(0.1f, below)).ToString(), scale);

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
            string hint = st.Valid
                ? "ведите прицел вниз до пола   ·   отпустите ПКМ — поставить"
                : st.Reason ?? "здесь не поставить";
            GUI.Label(new Rect(centerX - (380f * scale), centerY + (104f * scale),
                760f * scale, 24f * scale), hint, hullRingSealStyle);
            GUI.color = previous;
        }
    }
}
