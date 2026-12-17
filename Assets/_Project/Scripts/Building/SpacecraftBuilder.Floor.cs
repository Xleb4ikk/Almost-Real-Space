using Galilego.Spacecraft;
using Galilego.UI;
using Galilego.Universe;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// M-07 FLOOR PLATE placement (a part of SpacecraftBuilder).
    ///
    /// The floor is interior furniture, not a stack node: it is installed inside
    /// an already placed hull ring, at the height the player aims at on the bore.
    /// The plate fills the bore and has one keyhole hatch at the wall.
    ///
    /// Controls:
    ///   * RMB installs the plate exactly as the ghost shows it; a plain click of
    ///     a fresh plate is the default Ø 0.72 m hatch;
    ///   * LEFT button held sizes the round head (↑/↓);
    ///   * MIDDLE button held turns the hatch around the ring in exact 90° steps
    ///     (←/→, see SpacecraftBuilder.Rotate.cs) — the universal rotation gesture;
    ///   * the releases KEEP the shape: the plate stays in hand and the aim keeps
    ///     choosing its height and ring until the right click installs it.
    ///
    /// The visual is built with the hatch at local +X; the part rotation carries
    /// the chosen angle, so turning the hatch does not rebuild the mesh.
    /// </summary>
    public sealed partial class SpacecraftBuilder
    {
        /// <summary>
        /// The left-button session: where the drag started and the accumulated
        /// mouse. The shape itself lives in floorTurn / floorPendingHole, so the
        /// ghost keeps it after the release.
        /// </summary>
        private sealed class FloorDragState
        {
            public int HostIndex = -1;
            public float InnerRadius;
            public int BaseTurn;      // quarter-turn of the aimed wall spot at press
            public float StartHole;
            public Vector2 Drag;
            public int SizeSteps;     // whole hatch-size steps taken during this drag
        }

        /// <summary>Hatch turn per rotation step — exactly 90°, both ways.</summary>
        private const float FloorTurnStep = Mathf.PI * 0.5f;

        /// <summary>
        /// Hatch radius per mouse step, m: half a cell, so the HUD's Ø — the
        /// number the player reads — moves in whole 0.1 m steps.
        /// </summary>
        private const float FloorHoleStep = BuildGrid.Step * 0.5f;

        /// <summary>Mouse travel per hatch-size step, in Mouse X/Y axis units (cursor locked).</summary>
        private const float FloorSizeStepAxis = 3f;

        /// <summary>
        /// Step hysteresis as a fraction of a step: a step fires at 0.5 + H and the
        /// reverse needs 2·H of travel back, so hand jitter around the midpoint
        /// cannot flip the hatch back and forth.
        /// </summary>
        private const float FloorStepHysteresis = 0.12f;

        private FloorDragState floorDrag;

        // The shape the left drag set on the plate in hand. 0 — the catalog
        // default; kept until the part is installed or the selection changes.
        private int floorTurn;            // quarter turns from the aimed wall spot
        private float floorPendingHole;   // hatch radius, m (0 — default)

        private ProceduralFloor floorPlacementGhost;
        private Material floorGhostPaint;
        private readonly Material[] floorGhostMaterials = new Material[ProceduralFloor.SubmeshCount];

        // The plate the ghost shows this frame, read by PlaceFloor.
        private int floorCandidateHost = -1;
        private Vector3 floorCandidatePivot;
        private float floorCandidateAngle;
        private int floorCandidateBaseTurn;
        private float floorCandidateInner;
        private float floorCandidateHole;

        // ─── Aim / ghost ────────────────────────────────────────────────────

        /// <summary>
        /// The floor in hand: find the inner wall under the reticle, show the
        /// plate with the shape the drag set. Invalid (but still visible) when the
        /// wall spot is not a hull ring — the build HUD tells the player why.
        /// </summary>
        private void UpdateFloorPlacement()
        {
            aim = default;
            ghostVisible = false;
            ghostValid = false;

            // Hide the generic ghost of a previously selected part, but leave the
            // floor ghost alone: toggling it off and on every frame would rerun
            // its OnEnable and rebuild the mesh.
            if (ghost != null && ghost.Root != null)
            {
                ghost.Root.SetActive(false);
            }

            HideFairingSectionGhost();
            feedback.Hide();

            if (!TryFindShelfMount(out ShelfMount mount))
            {
                HideFloorGhost();
                floorCandidateHost = -1;
                aim.Visible = true;
                aim.Valid = false;
                aim.Name = PartCatalog.DisplayName(PartKind.Floor);
                aim.Reason = "прицельтесь во внутреннюю стенку кольца M-05";
                return;
            }

            float inner = mount.InnerRadius;
            float hole = floorPendingHole > 0f
                ? PartCatalog.ClampFloorHole(inner, floorPendingHole)
                : PartCatalog.ClampFloorHole(inner, PartCatalog.FloorDefaultHole);

            // The hatch grid is the four absolute quarters of the ring; the aimed
            // wall spot only chooses the nearest quarter, and the middle-button
            // rotation adds whole quarter turns from there. While a drag runs the
            // base quarter is locked to the one it started from, so a tiny aim
            // jitter can never make the hatch jump an extra quarter mid-drag.
            int baseTurn = floorDrag != null
                ? floorDrag.BaseTurn
                : (rotateDrag != null && rotateDrag.Kind == PartKind.Floor
                    ? rotateDrag.FloorBaseTurn
                    : NearestFloorQuarter(mount.Angle));
            float angle = WrapAngle((baseTurn + floorTurn) * FloorTurnStep);
            bool free = FloorSpotFree(mount);

            EnsureFloorGhost(inner, hole);
            UpdateFloorGhostPose(mount.Pivot, angle, free ? ghostMaterial : invalidMaterial);

            floorCandidateHost = mount.RingIndex;
            floorCandidatePivot = mount.Pivot;
            floorCandidateAngle = angle;
            floorCandidateBaseTurn = baseTurn;
            floorCandidateInner = inner;
            floorCandidateHole = hole;

            ghostVisible = true;
            ghostValid = free;
            lastPivot = mount.Pivot;
            lastMetrics = PartCatalog.MeasureFloor(inner, hole);
            lastSnapFound = false;

            aim.Visible = true;
            aim.Valid = free;
            aim.Connected = false;
            aim.Fitted = false;
            aim.CanFit = false;
            aim.Name = PartCatalog.DisplayName(PartKind.Floor);
            aim.TargetName = parts[mount.RingIndex].Kind == PartKind.HullRingWindow
                ? "Кольцо M-05W" : "Кольцо M-05";
            aim.Diameter = 0f;
            aim.NodeDiameter = 0f;
            aim.FloorHole = 2f * hole;
            aim.FloorAngleDeg = Mathf.Repeat(angle * Mathf.Rad2Deg, 360f);
            aim.Reason = free ? null : "на этом уровне уже есть пол или полка";
            feedback.Hide();
        }

        // ─── Left-button shape drag ─────────────────────────────────────────

        private void BeginFloorDrag()
        {
            if (!ghostVisible || floorCandidateHost < 0 || floorCandidateHost >= parts.Count)
            {
                return;
            }

            if (!PartCatalog.IsHullRing(parts[floorCandidateHost].Kind))
            {
                return;
            }

            floorDrag = new FloorDragState
            {
                HostIndex = floorCandidateHost,
                InnerRadius = floorCandidateInner,
                BaseTurn = floorCandidateBaseTurn,
                StartHole = floorCandidateHole,
                Drag = Vector2.zero,
            };
        }

        /// <summary>Mouse travel per hatch-size step at the current resolution.</summary>
        private static float FloorSizeAxisNow()
        {
            return FloorSizeStepAxis * Mathf.Max(0.6f, Screen.height / 1080f);
        }

        private void UpdateFloorDrag()
        {
            FloorDragState st = floorDrag;
            if (st == null)
            {
                return;
            }

            // The release keeps the shape: the right click installs it.
            if (!PlayerInput.MouseLeftHeld())
            {
                floorDrag = null;
                return;
            }

            if (st.HostIndex < 0 || st.HostIndex >= parts.Count
                || !PartCatalog.IsHullRing(parts[st.HostIndex].Kind))
            {
                CancelFloorDrag();
                return;
            }

            // Left button = hatch SIZE only: up/down grows or shrinks the round
            // head (and the slot with it). Rotation moved to the middle mouse
            // button (SpacecraftBuilder.Rotate.cs) for every part in hand.
            // Hysteresis keeps the step from flickering on the threshold.
            st.Drag += PlayerInput.MouseDelta();
            int stepsY = StepWithHysteresis(st.Drag.y / FloorSizeAxisNow(), st.SizeSteps);
            st.SizeSteps = stepsY;

            float inner = Mathf.Max(0.05f, parts[st.HostIndex].Metrics.Radius
                - PartCatalog.HullRingWallThickness(parts[st.HostIndex].Kind));
            st.InnerRadius = inner;

            floorPendingHole = PartCatalog.ClampFloorHole(inner,
                BuildGrid.Snap(st.StartHole + (stepsY * FloorHoleStep), FloorHoleStep));
        }

        /// <summary>
        /// Quarter offset after a drag of <paramref name="mouseSteps"/> to the right.
        /// World angle grows counter-clockwise seen from above, so a right drag
        /// subtracts; the result stays in 0..3.
        /// </summary>
        private static int TurnAfterDrag(int startTurn, int mouseSteps)
        {
            return WrapFloorQuarter(startTurn - mouseSteps);
        }

        /// <summary>
        /// Whole steps from a continuous drag ratio. A step fires at 0.5 + H past
        /// the current step count and the reverse needs the same extra band back,
        /// so tiny mouse movements around the midpoint cannot flip the value.
        /// </summary>
        private static int StepWithHysteresis(float ratio, int currentSteps)
        {
            int steps = currentSteps;
            while (ratio >= steps + 0.5f + FloorStepHysteresis)
            {
                steps++;
            }

            while (ratio <= steps - 0.5f - FloorStepHysteresis)
            {
                steps--;
            }

            return steps;
        }

        private static int WrapFloorQuarter(int quarter)
        {
            return ((quarter % 4) + 4) % 4;
        }

        private void CancelFloorDrag()
        {
            floorDrag = null;
        }

        /// <summary>Back to the catalog plate: the default hatch, aimed wall spot.</summary>
        private void ResetFloorShape()
        {
            floorTurn = 0;
            floorPendingHole = 0f;
        }

        /// <summary>Install the plate the ghost shows (right click).</summary>
        private void PlaceFloor()
        {
            if (floorCandidateHost < 0 || floorCandidateHost >= parts.Count
                || !PartCatalog.IsHullRing(parts[floorCandidateHost].Kind))
            {
                return;
            }

            PartMetrics metrics = PartCatalog.MeasureFloor(floorCandidateInner, floorCandidateHole);
            if (!FloorSpotFree(new ShelfMount(floorCandidateHost, floorCandidatePivot,
                    floorCandidateAngle, floorCandidateInner,
                    parts[floorCandidateHost].Metrics.Height)))
            {
                Debug.LogWarning("[Build] пол M-07: место занято, установка отменена");
                return;
            }

            PlacedPart part = AddPart(
                PartKind.Floor, metrics, floorCandidatePivot, floorCandidateHost, false,
                null, default, radial: true, group: 0,
                hullRingSealed: false, hullRingWindowShare: PartCatalog.HullRingWindowShareDefault,
                shelfArc: 0f, shelfDepth: 0f, shelfAngle: 0f,
                floorHole: floorCandidateHole, floorAngle: floorCandidateAngle);
            if (part == null)
            {
                return;
            }

            Debug.Log(string.Format(
                "[Build] пол M-07: Ø {0:F2} м, лаз Ø {1:F2} м, угол {2:F0}°, {3:F0} кг",
                2f * floorCandidateInner, 2f * floorCandidateHole,
                Mathf.Repeat(floorCandidateAngle * Mathf.Rad2Deg, 360f), metrics.MassKg));

            CancelPartDrag();
            FinishPlacementKeepShape();
        }

        // ─── Validation ─────────────────────────────────────────────────────

        /// <summary>No other floor or shelf on the same ring occupies this level.</summary>
        private bool FloorSpotFree(ShelfMount mount)
        {
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (p.ParentIndex != mount.RingIndex)
                {
                    continue;
                }

                if (p.Kind != PartKind.Floor && p.Kind != PartKind.Shelf)
                {
                    continue;
                }

                if (Mathf.Abs(p.Pivot.y - mount.Pivot.y) < 0.30f)
                {
                    return false;
                }
            }

            return true;
        }

        // ─── Ghost ──────────────────────────────────────────────────────────

        private void EnsureFloorGhost(float innerRadius, float holeRadius)
        {
            if (floorPlacementGhost == null)
            {
                var root = new GameObject("Floor M-07 Aim Ghost");
                root.SetActive(false);
                root.transform.SetParent(Zone.transform, false);
                floorPlacementGhost = root.AddComponent<ProceduralFloor>();
                floorPlacementGhost.Segments = 0;
                floorPlacementGhost.Radius = innerRadius;
                floorPlacementGhost.HoleRadius = holeRadius;
                PartCatalog.ApplyFloorMaterials(floorPlacementGhost, ghostMaterial, ghostMaterial);
                floorGhostPaint = null;

                var renderer = floorPlacementGhost.GetComponent<MeshRenderer>();
                if (renderer != null)
                {
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }

                // Build once with the aimed size before activating: OnEnable then
                // sees the shape is current and skips the default-disc rebuild.
                floorPlacementGhost.Rebuild();
                root.SetActive(true);
                return;
            }

            if (!floorPlacementGhost.gameObject.activeSelf)
            {
                floorPlacementGhost.gameObject.SetActive(true);
            }

            bool changed = Mathf.Abs(floorPlacementGhost.Radius - innerRadius) > 1e-4f
                || Mathf.Abs(floorPlacementGhost.HoleRadius - holeRadius) > 1e-4f;
            if (!changed)
            {
                return;
            }

            floorPlacementGhost.Radius = innerRadius;
            floorPlacementGhost.HoleRadius = holeRadius;
            floorPlacementGhost.Rebuild();
            floorGhostPaint = null;
        }

        private void UpdateFloorGhostPose(Vector3 pivot, float angle, Material material)
        {
            if (floorPlacementGhost == null)
            {
                return;
            }

            Transform t = floorPlacementGhost.transform;
            t.localPosition = pivot;
            t.localRotation = Quaternion.Euler(0f, -angle * Mathf.Rad2Deg, 0f);
            if (!floorPlacementGhost.gameObject.activeSelf)
            {
                floorPlacementGhost.gameObject.SetActive(true);
            }

            ApplyFloorGhostPaint(material);
        }

        private void ApplyFloorGhostPaint(Material material)
        {
            if (floorPlacementGhost == null)
            {
                return;
            }

            if (floorGhostPaint == material)
            {
                return;
            }

            var renderer = floorPlacementGhost.GetComponent<MeshRenderer>();
            if (renderer == null)
            {
                return;
            }

            for (int i = 0; i < floorGhostMaterials.Length; i++)
            {
                floorGhostMaterials[i] = material;
            }

            renderer.sharedMaterials = floorGhostMaterials;
            floorGhostPaint = material;
        }

        private void HideFloorGhost()
        {
            if (floorPlacementGhost != null)
            {
                floorPlacementGhost.gameObject.SetActive(false);
            }

            floorGhostPaint = null;
        }

        private static float WrapAngle(float radians)
        {
            return Mathf.Repeat(radians + Mathf.PI, 2f * Mathf.PI) - Mathf.PI;
        }

        /// <summary>
        /// Nearest 90° hatch position. The plate's hatch grid is absolute, so the
        /// HUD reads 0/90/180/270°, never an arbitrary 172°; the middle-button
        /// rotation adds whole quarter turns to it.
        ///
        /// Rounding is half-up, never Mathf.Round: that one rounds .5 to the even
        /// neighbour, so an aim angle sitting on 45° made the four quarters walk
        /// 0° → 180° → 180° → 0° — a quarter turn that skipped every other step.
        /// </summary>
        private static int NearestFloorQuarter(float radians)
        {
            return Mathf.FloorToInt((radians / FloorTurnStep) + 0.5f);
        }

        private static float SnapFloorAngle(float radians)
        {
            return WrapAngle(NearestFloorQuarter(radians) * FloorTurnStep);
        }

        // ─── HUD ────────────────────────────────────────────────────────────

        /// <summary>Hatch diameter and angle while the left-button size drag runs.</summary>
        private void DrawFloorHud()
        {
            if (floorDrag == null || floorCandidateHost < 0 || !ghostVisible)
            {
                return;
            }

            EnsureHullRingHudStyle();
            float scale = Mathf.Max(0.5f, Screen.height / 1080f);
            float centerX = Screen.width * 0.5f;
            float centerY = Screen.height * 0.5f;
            float diameter = 2f * floorCandidateHole;
            float angle = Mathf.Repeat(floorCandidateAngle * Mathf.Rad2Deg, 360f);

            hullRingHudValid = ghostValid;
            DrawHullRingReadout(new Vector2(centerX, centerY - (76f * scale)),
                "ЛАЗ Ø", diameter.ToString("F2") + " м", scale);
            DrawHullRingReadout(new Vector2(centerX, centerY + (76f * scale)),
                "ПО КРУГУ", Mathf.RoundToInt(angle) + "°", scale);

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
                760f * scale, 24f * scale),
                "↑/↓ размер лаза   ·   СКМ + ←/→ — поворот 90°   ·   ПКМ — поставить",
                hullRingSealStyle);
            GUI.color = previous;
        }
    }
}
