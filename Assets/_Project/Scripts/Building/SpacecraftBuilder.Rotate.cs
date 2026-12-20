using Galilego.UI;
using Galilego.Universe;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// Universal rotation gesture: hold the MIDDLE mouse button and drag in one of
    /// four directions to turn whatever part is in hand by a FULL 90° step (four
    /// positions around each axis):
    ///
    ///   * stack parts, hull rings, fairing base: ←/→ yaws about the vertical axis
    ///     and ↑/↓ tilts about the horizontal (local X) axis, both 90° per step —
    ///     four quarters each; a tilted part lies on its side and is placed free
    ///     (it rests on the pad, nodes stay upright);
    ///   * M-07 floor: the keyhole hatch turns around the ring in its quarter-turn
    ///     grid (exact 90° steps, the aimed wall spot chooses the base quarter);
    ///   * shelf, chair, ladder, RCS ring: the whole part turns around its host
    ///     axis in 90° steps (shelf/chair positions are recomputed from the
    ///     rotated angle, the RCS ring and ladder turn around the aimed cylinder).
    ///
    /// The release KEEPS the angle; RMB installs what the ghost shows, a short
    /// MMB click (no drag) still picks the aimed part (BuilderUI). The view is
    /// held still while the button is down (SyncDragLook), so the same mouse
    /// delta turns the part instead of the camera.
    /// </summary>
    public sealed partial class SpacecraftBuilder
    {
        private sealed class RotateDragState
        {
            public PartKind Kind;
            public float StartDeg;
            public float StartPitchDeg;
            public int StartFloorTurn;
            public int FloorBaseTurn;
            public Vector2 Drag;
            public float AnchorX;
            public float AnchorY;
            public int Steps;
            public int PitchSteps;
            public bool Moved;
        }

        /// <summary>Yaw per horizontal step — a full quarter turn, degrees.</summary>
        public const float RotateStepDegrees = 90f;

        /// <summary>
        /// Mouse travel per 90° commit, in Mouse X/Y axis units (cursor locked).
        /// 4 units = 40 px at 1080p: one comfortable swipe commits a quarter turn.
        /// </summary>
        private const float RotateStepAxis = 4f;

        /// <summary>Maximum visual lean (degrees) of the uncommitted preview.</summary>
        private const float RotatePreviewMaxDeg = 8f;

        /// <summary>Fraction of a step ignored before the preview starts to lean.</summary>
        private const float RotatePreviewDeadZone = 0.08f;

        /// <summary>Exponential settle rate of the visual rotation, 1/s.</summary>
        private const float RotateVisualSpeed = 18f;

        private RotateDragState rotateDrag;
        private float rotatePendingDeg;
        private float rotatePendingPitchDeg;
        private float rotatePreviewYawDeg;
        private float rotatePreviewPitchDeg;
        private float rotateVisualYawDeg;
        private float rotateVisualPitchDeg;
        private Quaternion lastRotation = Quaternion.identity;

        /// <summary>Turns about the vertical axis of the part in hand (all parts).</summary>
        public bool RotateDragActive => rotateDrag != null;

        /// <summary>Parts whose shape the left button edits (rotation has its own MMB gesture).</summary>
        public static bool HasLeftSizeDrag(PartKind kind)
        {
            return HasLeftShapeDrag(kind)
                || PartCatalog.IsHullRing(kind)
                || kind == PartKind.Shelf
                || kind == PartKind.Floor;
        }

        /// <summary>
        /// Free stack parts tilt about the horizontal axis (↑/↓): tank, separator,
        /// engine, capsule, hull ring and cap, fairing base. Host-mounted furniture
        /// and RCS blocks only have the host-axis quarter turn.
        /// </summary>
        public static bool SupportsTiltRotation(PartKind kind)
        {
            return kind == PartKind.Engine
                || kind == PartKind.FuelTank
                || kind == PartKind.Separator
                || kind == PartKind.Capsule
                || kind == PartKind.Fairing
                || kind == PartKind.HullCap
                || kind == PartKind.Porthole
                || PartCatalog.IsHullRing(kind);
        }

        /// <summary>
        /// Strict frame used by the placement and stored in PlacedPart.Rotation:
        /// yaw about the vertical axis, then pitch about the part's own horizontal
        /// axis (both exact multiples of 90°). Preview/animation never leaks here.
        /// </summary>
        private Quaternion InHandRotation()
        {
            float yaw = Mathf.Abs(rotatePendingDeg) > 1e-4f ? rotatePendingDeg : 0f;
            float pitch = Mathf.Abs(rotatePendingPitchDeg) > 1e-4f ? rotatePendingPitchDeg : 0f;
            if (yaw == 0f && pitch == 0f)
            {
                return Quaternion.identity;
            }

            return Quaternion.Euler(pitch, yaw, 0f);
        }

        /// <summary>Animated frame the ghost shows while it leans into / settles onto the strict pose.</summary>
        private Quaternion VisualHandRotation()
        {
            if (Mathf.Abs(rotateVisualYawDeg) < 1e-4f && Mathf.Abs(rotateVisualPitchDeg) < 1e-4f)
            {
                return Quaternion.identity;
            }

            return Quaternion.Euler(rotateVisualPitchDeg, rotateVisualYawDeg, 0f);
        }

        /// <summary>Local visual centre of a body of revolution (the rotation pivot).</summary>
        private static Vector3 RotationCenterLocal(PartMetrics metrics)
        {
            return new Vector3(0f, metrics.Center, 0f);
        }

        /// <summary>
        /// Ghost root position so the part rotates about its visual centre: the
        /// centre stays at the anchor (crosshair / node) for every preview angle.
        /// </summary>
        private Vector3 VisualGhostPosition(
            Vector3 strictPivot, PartMetrics metrics, Quaternion strictRotation, Quaternion visualRotation)
        {
            Vector3 centerLocal = RotationCenterLocal(metrics);
            Vector3 anchor = strictPivot + (strictRotation * centerLocal);
            return anchor - (visualRotation * centerLocal);
        }

        /// <summary>
        /// Rotation the ghost visual shows: the hand's animated pose, re-aimed to
        /// the partner axis while a node snap is engaged (SnapHit.Rotation is the
        /// same alignment applied to the strict pose). Free placement shows the
        /// hand pose unchanged.
        /// </summary>
        private Quaternion GhostVisualRotation(bool hasSnap, BuildMath.SnapHit snap)
        {
            Quaternion hand = VisualHandRotation();
            if (!hasSnap || snap.PartIndex < 0 || snap.PartIndex >= parts.Count)
            {
                return hand;
            }

            return BuildMath.SnapRotationAligned(hand, parts[snap.PartIndex].Rotation);
        }

        /// <summary>
        /// Pivot of a freely placed part whose visual centre sits over
        /// (centerX, centerZ) — the cell under the reticle — and whose lowest
        /// rotated point rests on <paramref name="lowestY"/>.
        /// </summary>
        private static Vector3 FreePlacementPivot(
            PartMetrics metrics, Quaternion rotation, float centerX, float centerZ, float lowestY)
        {
            Vector3 center = rotation * RotationCenterLocal(metrics);
            float minLocal = BuildMath.RotatedLocalMinY(metrics, rotation);
            return new Vector3(centerX - center.x, lowestY - minLocal, centerZ - center.z);
        }

        private void SnapRotationVisualToStrict()
        {
            rotatePreviewYawDeg = 0f;
            rotatePreviewPitchDeg = 0f;
            rotateVisualYawDeg = WrapYaw(rotatePendingDeg);
            rotateVisualPitchDeg = WrapYaw(rotatePendingPitchDeg);
        }

        /// <summary>Drop an in-flight rotation gesture without touching the strict angle.</summary>
        private void CancelRotateDrag()
        {
            rotateDrag = null;
            rotatePreviewYawDeg = 0f;
            rotatePreviewPitchDeg = 0f;
        }

        /// <summary>Advance the smooth visual yaw/pitch toward the strict pose plus preview lean.</summary>
        private void AdvanceRotationVisual()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            if (dt <= 0f)
            {
                return;
            }

            float targetYaw = rotatePendingDeg + rotatePreviewYawDeg;
            float targetPitch = rotatePendingPitchDeg + rotatePreviewPitchDeg;
            float k = 1f - Mathf.Exp(-RotateVisualSpeed * dt);
            rotateVisualYawDeg = Mathf.LerpAngle(rotateVisualYawDeg, targetYaw, k);
            rotateVisualPitchDeg = Mathf.LerpAngle(rotateVisualPitchDeg, targetPitch, k);
            if (Mathf.Abs(Mathf.DeltaAngle(rotateVisualYawDeg, targetYaw)) < 0.02f)
            {
                rotateVisualYawDeg = WrapYaw(targetYaw);
            }

            if (Mathf.Abs(Mathf.DeltaAngle(rotateVisualPitchDeg, targetPitch)) < 0.02f)
            {
                rotateVisualPitchDeg = WrapYaw(targetPitch);
            }
        }

        private bool RotationVisualSettled()
        {
            float targetYaw = rotatePendingDeg + rotatePreviewYawDeg;
            float targetPitch = rotatePendingPitchDeg + rotatePreviewPitchDeg;
            return Mathf.Abs(Mathf.DeltaAngle(rotateVisualYawDeg, targetYaw)) < 0.05f
                && Mathf.Abs(Mathf.DeltaAngle(rotateVisualPitchDeg, targetPitch)) < 0.05f;
        }

        /// <summary>Whole 90° steps crossed since the last anchor (advances the anchor).</summary>
        private static int CommitRotationSteps(ref float anchor, float drag, float stepAxis)
        {
            int steps = 0;
            while (drag - anchor >= stepAxis)
            {
                anchor += stepAxis;
                steps++;
            }

            while (drag - anchor <= -stepAxis)
            {
                anchor -= stepAxis;
                steps--;
            }

            return steps;
        }

        /// <summary>
        /// Visual lean of the uncommitted part of a drag: zero in the dead zone,
        /// then a fast-rising 0..8° that shows the direction of the next quarter.
        /// </summary>
        private static float RotationPreviewAngle(float residual, float stepAxis)
        {
            float fraction = Mathf.Clamp(residual / stepAxis, -1f, 1f);
            float magnitude = Mathf.Abs(fraction);
            if (magnitude <= RotatePreviewDeadZone)
            {
                return 0f;
            }

            float t = (magnitude - RotatePreviewDeadZone) / (1f - RotatePreviewDeadZone);
            t = Mathf.Sin(t * Mathf.PI * 0.5f);
            return Mathf.Sign(fraction) * t * RotatePreviewMaxDeg;
        }

        private static float RotateAxisNow()
        {
            return RotateStepAxis * Mathf.Max(0.6f, Screen.height / 1080f);
        }

        private static float WrapYaw(float degrees)
        {
            return Mathf.Repeat(degrees + 180f, 360f) - 180f;
        }

        private void BeginRotateDrag()
        {
            if (!ghostVisible || ladderAim != null)
            {
                return;
            }

            PartPreset preset = SelectedPreset;
            if (preset.Kind == PartKind.Fairing && fairingContinueTarget >= 0)
            {
                return;
            }

            rotateDrag = new RotateDragState
            {
                Kind = preset.Kind,
                StartDeg = rotatePendingDeg,
                StartPitchDeg = rotatePendingPitchDeg,
                StartFloorTurn = floorTurn,
                FloorBaseTurn = floorCandidateBaseTurn,
                Drag = Vector2.zero,
            };
        }

        private void UpdateRotateDrag()
        {
            if (PlayerInput.MouseMiddleDown() && HasSelection)
            {
                BeginRotateDrag();
            }

            RotateDragState st = rotateDrag;
            if (st == null)
            {
                return;
            }

            if (!PlayerInput.MouseMiddleHeld())
            {
                CancelRotateDrag();
                return;
            }

            if (!HasSelection || SelectedPreset.Kind != st.Kind || ladderAim != null)
            {
                CancelRotateDrag();
                return;
            }

            st.Drag += PlayerInput.MouseDelta();
            float stepAxis = RotateAxisNow();
            int steps = CommitRotationSteps(ref st.AnchorX, st.Drag.x, stepAxis);
            st.Steps += steps;
            bool tilted = SupportsTiltRotation(st.Kind);
            int pitchSteps = 0;
            if (tilted)
            {
                pitchSteps = CommitRotationSteps(ref st.AnchorY, st.Drag.y, stepAxis);
                st.PitchSteps += pitchSteps;
            }

            if (Mathf.Abs(st.Drag.x) > 0.25f || Mathf.Abs(st.Drag.y) > 0.25f
                || st.Steps != 0 || st.PitchSteps != 0)
            {
                st.Moved = true;
            }

            if (st.Kind == PartKind.Floor)
            {
                // The hatch grid is the four quarters of the ring; the base quarter
                // was taken from the aimed wall spot at the press.
                floorTurn = TurnAfterDrag(st.StartFloorTurn, st.Steps);
                rotatePreviewYawDeg = 0f;
                rotatePreviewPitchDeg = 0f;
            }
            else
            {
                rotatePendingDeg = WrapYaw(st.StartDeg + (st.Steps * RotateStepDegrees));
                rotatePreviewYawDeg = RotationPreviewAngle(st.Drag.x - st.AnchorX, stepAxis);
                if (tilted)
                {
                    rotatePendingPitchDeg = WrapYaw(st.StartPitchDeg + (st.PitchSteps * RotateStepDegrees));
                    rotatePreviewPitchDeg = RotationPreviewAngle(st.Drag.y - st.AnchorY, stepAxis);
                }
                else
                {
                    rotatePreviewPitchDeg = 0f;
                }
            }
        }

        // ─── HUD ────────────────────────────────────────────────────────────

        /// <summary>Live angle readout while the middle-button rotation drag runs.</summary>
        private void DrawRotateHud()
        {
            RotateDragState st = rotateDrag;
            if (st == null || !ghostVisible)
            {
                return;
            }

            EnsureHullRingHudStyle();
            float scale = Mathf.Max(0.5f, Screen.height / 1080f);
            float centerX = Screen.width * 0.5f;
            float centerY = Screen.height * 0.5f;
            hullRingHudValid = ghostValid;

            string hint;
            if (st.Kind == PartKind.Floor)
            {
                float angle = Mathf.Repeat(floorCandidateAngle * Mathf.Rad2Deg, 360f);
                DrawHullRingReadout(new Vector2(centerX, centerY - (76f * scale)),
                    "ПО КРУГУ", Mathf.RoundToInt(angle) + "°", scale);
                hint = "←/→ поворот 90°   ·   ПКМ — поставить";
            }
            else if (SupportsTiltRotation(st.Kind))
            {
                int yawDeg = Mathf.RoundToInt(Mathf.Repeat(rotatePendingDeg, 360f));
                int pitchDeg = Mathf.RoundToInt(Mathf.Repeat(rotatePendingPitchDeg, 360f));
                DrawHullRingReadout(new Vector2(centerX, centerY - (76f * scale)),
                    "ПОВОРОТ", yawDeg + "° / " + pitchDeg + "°", scale);
                hint = "←/→ гориз. 90°   ·   ↑/↓ вертик. 90°   ·   ПКМ — поставить";
            }
            else
            {
                int yawDeg = Mathf.RoundToInt(Mathf.Repeat(rotatePendingDeg, 360f));
                DrawHullRingReadout(new Vector2(centerX, centerY - (76f * scale)),
                    "ПОВОРОТ", yawDeg + "°", scale);
                hint = "←/→ поворот " + RotateStepDegrees.ToString("F0") + "°   ·   ПКМ — поставить";
            }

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
            GUI.color = ghostValid ? new Color(0.78f, 0.90f, 1f, 0.95f) : new Color(1f, 0.62f, 0.58f, 1f);
            GUI.Label(new Rect(centerX - (380f * scale), centerY + (104f * scale),
                760f * scale, 24f * scale), hint, hullRingSealStyle);
            GUI.color = previous;
        }
    }
}
