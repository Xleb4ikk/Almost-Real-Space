using Galilego.UI;
using Galilego.Universe;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// Universal rotation gesture: hold the MIDDLE mouse button and drag ←/→ to
    /// turn whatever part is in hand. It works for every kind:
    ///
    ///   * stack parts, hull rings, fairing: yaw about the build (vertical) axis,
    ///     15° steps; the ghost turns and the placed part keeps the rotation;
    ///   * M-07 floor: the keyhole hatch turns around the ring in its quarter-turn
    ///     grid (exact 90° steps, the aimed wall spot chooses the base quarter);
    ///   * shelf, chair, ladder, RCS ring: the whole part turns around its host
    ///     axis (shelf/chair positions are recomputed from the rotated angle, the
    ///     RCS ring and ladder turn around the aimed cylinder).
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
            public int StartFloorTurn;
            public int FloorBaseTurn;
            public Vector2 Drag;
            public int Steps;
            public bool Moved;
        }

        /// <summary>Yaw per horizontal step for the parts that rotate freely, degrees.</summary>
        public const float RotateStepDegrees = 15f;

        /// <summary>Mouse travel per rotation step, in Mouse X/Y axis units (cursor locked).</summary>
        private const float RotateStepAxis = 3f;

        private RotateDragState rotateDrag;
        private float rotatePendingDeg;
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

        /// <summary>Yaw the ghost and the placed part use, about the vertical axis.</summary>
        private Quaternion InHandRotation()
        {
            return Mathf.Abs(rotatePendingDeg) > 1e-4f
                ? Quaternion.Euler(0f, rotatePendingDeg, 0f)
                : Quaternion.identity;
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
                rotateDrag = null;
                return;
            }

            if (!HasSelection || SelectedPreset.Kind != st.Kind || ladderAim != null)
            {
                rotateDrag = null;
                return;
            }

            st.Drag += PlayerInput.MouseDelta();
            int steps = StepWithHysteresis(st.Drag.x / RotateAxisNow(), st.Steps);
            st.Steps = steps;
            if (Mathf.Abs(st.Drag.x) > 0.3f || steps != 0)
            {
                st.Moved = true;
            }

            if (st.Kind == PartKind.Floor)
            {
                // The hatch grid is the four quarters of the ring; the base quarter
                // was taken from the aimed wall spot at the press.
                floorTurn = TurnAfterDrag(st.StartFloorTurn, steps);
            }
            else
            {
                rotatePendingDeg = WrapYaw(st.StartDeg + (steps * RotateStepDegrees));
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
            else
            {
                DrawHullRingReadout(new Vector2(centerX, centerY - (76f * scale)),
                    "ПОВОРОТ", Mathf.RoundToInt(rotatePendingDeg) + "°", scale);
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
