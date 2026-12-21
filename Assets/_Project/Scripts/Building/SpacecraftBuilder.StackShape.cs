using Galilego.Spacecraft;
using Galilego.UI;
using Galilego.Universe;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// LEFT-button size drag for the stack parts that have sizes (the generic
    /// "ЛКМ — форма детали в руке" gesture):
    ///
    ///   * fuel tank: ←/→ diameter (0.1 m steps, bottom and top together on a
    ///     cone), ↑/↓ length (0.1 m steps);
    ///   * separator: ←/→ diameter (0.1 m steps).
    ///
    /// Rotation is a separate gesture on the held middle mouse button (see
    /// SpacecraftBuilder.Rotate.cs) and works for every part in hand.
    ///
    /// The release KEEPS the shape; RMB installs exactly what the ghost shows.
    /// The pending values live in stackPendingRadius / stackPendingTopRadius /
    /// stackPendingHeight, so the HUD and the placement read the same numbers as
    /// the ghost; a selection change or installation resets them back to the
    /// slot preset.
    /// </summary>
    public sealed partial class SpacecraftBuilder
    {
        private sealed class StackShapeDragState
        {
            public PartKind Kind;
            public TankForm Form;
            public float StartRadius;
            public float StartTopRadius;
            public float StartHeight;
            public float StartBezel;
            public Vector2 Drag;
            public int StepsX;
            public int StepsY;
        }

        /// <summary>Mouse travel per shape step, in Mouse X/Y axis units (cursor locked).</summary>
        private const float StackShapeStepAxis = 3f;

        private StackShapeDragState stackShapeDrag;

        // The shape the left drag set on the part in hand. 0 — the slot preset
        // (no override). Kept until install or selection change.
        private float stackPendingRadius;
        private float stackPendingTopRadius;
        private float stackPendingHeight;
        private float stackPendingAngle;

        /// <summary>Parts whose size the left drag edits (rotation is on MMB for all).</summary>
        public static bool HasLeftShapeDrag(PartKind kind)
        {
            // The porthole (M-11): left drag ←/→ changes only the glass diameter.
            return kind == PartKind.FuelTank || kind == PartKind.Separator || kind == PartKind.Porthole;
        }

        /// <summary>Metrics of the part in hand with the pending left-drag shape applied.</summary>
        private PartMetrics MetricsForInHand()
        {
            PartPreset preset = SelectedPreset;
            if (preset.Kind == PartKind.FuelTank)
            {
                float radius = stackPendingRadius > 0f ? stackPendingRadius : preset.Radius;
                float top = preset.Form == TankForm.Cone
                    ? (stackPendingTopRadius > 0f ? stackPendingTopRadius : preset.TopRadius)
                    : radius;
                float height = stackPendingHeight > 0f ? stackPendingHeight : preset.Height;
                return PartCatalog.Measure(PartKind.FuelTank, preset.Form, radius, top, height,
                    preset.Load, EngineFor(preset));
            }

            if (preset.Kind == PartKind.Separator)
            {
                float radius = stackPendingRadius > 0f ? stackPendingRadius : preset.Radius;
                return PartCatalog.Measure(PartKind.Separator, radius, 0f, DefaultEngine);
            }

            return MetricsFor(preset);
        }

        private void BeginStackShapeDrag()
        {
            if (!ghostVisible)
            {
                return;
            }

            PartPreset preset = SelectedPreset;
            PartMetrics current = MetricsForInHand();
            stackShapeDrag = new StackShapeDragState
            {
                Kind = preset.Kind,
                Form = preset.Form,
                StartRadius = preset.Kind == PartKind.Porthole ? CurrentPortholeGlass() : current.Radius,
                StartTopRadius = current.TopRadius,
                StartHeight = current.Height,
                StartBezel = preset.Kind == PartKind.Porthole ? CurrentPortholeBezel() : 0f,
                Drag = Vector2.zero,
            };
        }

        private static float StackShapeAxisNow()
        {
            return StackShapeStepAxis * Mathf.Max(0.6f, Screen.height / 1080f);
        }

        private void UpdateStackShapeDrag()
        {
            StackShapeDragState st = stackShapeDrag;
            if (st == null)
            {
                return;
            }

            // The release keeps the shape: the right click installs it.
            if (!PlayerInput.MouseLeftHeld())
            {
                stackShapeDrag = null;
                return;
            }

            if (SelectedPreset.Kind != st.Kind || !HasLeftShapeDrag(st.Kind))
            {
                stackShapeDrag = null;
                return;
            }

            st.Drag += PlayerInput.MouseDelta();
            float step = StackShapeAxisNow();
            int stepsX = StepWithHysteresis(st.Drag.x / step, st.StepsX);
            int stepsY = StepWithHysteresis(st.Drag.y / step, st.StepsY);
            st.StepsX = stepsX;
            st.StepsY = stepsY;

            if (st.Kind == PartKind.Porthole)
            {
                // Pending radius = the glass radius (←/→), pending angle = the cone angle in
                // degrees (↑/↓); the dome curvature is fixed.
                stackPendingRadius = ComputePortholeGlass(st.StartRadius, stepsX);
                stackPendingAngle = ComputePortholeBezel(st.StartBezel, stepsY);
                return;
            }

            ComputeStackShape(st.Kind, st.Form, st.StartRadius, st.StartTopRadius, st.StartHeight,
                stepsX, stepsY, out float radius, out float top, out float height);
            stackPendingRadius = radius;
            if (st.Kind == PartKind.FuelTank)
            {
                stackPendingTopRadius = st.Form == TankForm.Cone ? top : 0f;
                stackPendingHeight = height;
            }
        }

        /// <summary>
        /// Pure shape math of one drag step: 0.1 m diameter/length steps from the
        /// starting size, clamped to the catalog limits; a cone keeps its top end
        /// moving with the bottom one (same radius delta). The probe checks it.
        /// </summary>
        private static void ComputeStackShape(PartKind kind, TankForm form, float startRadius,
            float startTopRadius, float startHeight, int stepsX, int stepsY,
            out float radius, out float top, out float height)
        {
            radius = startRadius;
            top = startTopRadius;
            height = startHeight;

            if (kind == PartKind.FuelTank)
            {
                float diameter = Mathf.Clamp(
                    BuildGrid.Snap((startRadius * 2f) + (stepsX * BuildGrid.Step)),
                    PartCatalog.TankMinRadius * 2f, PartCatalog.TankMaxRadius * 2f);
                radius = diameter * 0.5f;
                if (form == TankForm.Cone)
                {
                    // Both ends step by the same radius delta (0.05 m per diameter
                    // step), so the taper is preserved and everything stays on the
                    // half-cell lattice of radii.
                    top = Mathf.Clamp(
                        BuildGrid.Snap(startTopRadius + (radius - startRadius), BuildGrid.Step * 0.5f),
                        PartCatalog.TankMinRadius, PartCatalog.TankMaxRadius);
                }
                else
                {
                    top = radius;
                }

                height = Mathf.Clamp(
                    BuildGrid.Snap(startHeight + (stepsY * BuildGrid.Step)),
                    PartCatalog.TankMinHeight, PartCatalog.TankMaxHeight);
            }
            else if (kind == PartKind.Separator)
            {
                float diameter = Mathf.Clamp(
                    BuildGrid.Snap((startRadius * 2f) + (stepsX * BuildGrid.Step)),
                    PartCatalog.SeparatorMinRadius * 2f, PartCatalog.SeparatorMaxRadius * 2f);
                radius = diameter * 0.5f;
                top = radius;
            }
        }

        // ─── HUD ────────────────────────────────────────────────────────────

        /// <summary>Live dimension readout while the tank/separator size drag runs.</summary>
        private void DrawStackShapeHud()
        {
            StackShapeDragState st = stackShapeDrag;
            if (st == null || !ghostVisible || !HasLeftShapeDrag(SelectedPreset.Kind))
            {
                return;
            }

            EnsureHullRingHudStyle();
            float scale = Mathf.Max(0.5f, Screen.height / 1080f);
            float centerX = Screen.width * 0.5f;
            float centerY = Screen.height * 0.5f;
            hullRingHudValid = ghostValid;
            string hint;

            if (st.Kind == PartKind.FuelTank)
            {
                PartMetrics m = MetricsForInHand();
                DrawHullRingReadout(new Vector2(centerX, centerY - (76f * scale)),
                    "ДЛИНА", m.Height.ToString("F2") + " м", scale);
                DrawHullRingReadout(new Vector2(centerX, centerY + (76f * scale)),
                    "Ø", (m.Radius * 2f).ToString("F2") + " м", scale);
                hint = "←/→ диаметр   ·   ↑/↓ длина   ·   ПКМ — поставить";
            }
            else if (st.Kind == PartKind.Porthole)
            {
                float glass = lastPortholeGlass > 0f ? lastPortholeGlass : CurrentPortholeGlass();
                float bezel = lastPortholeBezel > 0f ? lastPortholeBezel : CurrentPortholeBezel();
                DrawHullRingReadout(new Vector2(centerX, centerY - (76f * scale)),
                    "ОКНО Ø", (glass * 2f).ToString("F2") + " м", scale);
                DrawHullRingReadout(new Vector2(centerX, centerY + (76f * scale)),
                    "УГОЛ КОНУСА", Mathf.RoundToInt(bezel) + "°", scale);
                hint = "←/→ диаметр окна   ·   ↑/↓ угол конуса   ·   ПКМ — поставить";
            }
            else
            {
                PartMetrics m = MetricsForInHand();
                DrawHullRingReadout(new Vector2(centerX, centerY - (76f * scale)),
                    "Ø", (m.Radius * 2f).ToString("F2") + " м", scale);
                hint = "←/→ диаметр   ·   ПКМ — поставить";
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
