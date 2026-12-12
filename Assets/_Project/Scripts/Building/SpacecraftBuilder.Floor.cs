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
    /// The plate fills the bore and has one keyhole hatch at the wall:
    ///   * a plain click places the default plate with a Ø 0.72 m hatch;
    ///   * holding RMB starts a live drag: ←/→ turns the hatch around the ring,
    ///     ↑/↓ changes the hatch radius (the straight slot and the round head grow
    ///     together), release places it.
    ///
    /// The visual is built with the hatch at local +X; the part rotation carries
    /// the chosen angle, so turning the hatch does not rebuild the mesh.
    /// </summary>
    public sealed partial class SpacecraftBuilder
    {
        private sealed class FloorAimState
        {
            public int HostIndex = -1;
            public Vector3 Pivot;           // ring centre at deck height
            public float Angle;             // hatch centre, radians in the site frame
            public float InnerRadius;       // host bore radius
            public float RingHeight;
            public float StartAngle;
            public float StartHole;
            public float Hole;
            public Vector2 Drag;
            public bool Valid;
        }

        /// <summary>Hatch angle per mouse step — exactly 45°.</summary>
        private const float FloorAngleStep = Mathf.PI / 4f;

        /// <summary>
        /// Hatch radius per mouse step, m: half a cell, so the HUD's Ø — the
        /// number the player reads — moves in whole 0.1 m steps.
        /// </summary>
        private const float FloorHoleStep = BuildGrid.Step * 0.5f;

        /// <summary>Mouse travel per step, in Mouse X/Y axis units (cursor locked).</summary>
        private const float FloorStepAxis = 3f;

        private FloorAimState floorAim;
        private ProceduralFloor floorPlacementGhost;
        private Material floorGhostPaint;
        private readonly Material[] floorGhostMaterials = new Material[ProceduralFloor.SubmeshCount];

        // Candidate from UpdateFloorPlacement, read by BeginFloorAim.
        private int floorCandidateHost = -1;
        private Vector3 floorCandidatePivot;
        private float floorCandidateAngle;
        private float floorCandidateHole;

        // ─── Aim / ghost ────────────────────────────────────────────────────

        /// <summary>
        /// The floor in hand: find the inner wall under the reticle, show the
        /// default full disc as a ghost. Invalid (but still visible) when the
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
            float hole = PartCatalog.ClampFloorHole(inner, PartCatalog.FloorDefaultHole);
            float angle = SnapFloorAngle(mount.Angle);
            bool free = FloorSpotFree(mount);

            EnsureFloorGhost(inner, hole);
            UpdateFloorGhostPose(mount.Pivot, angle, free ? ghostMaterial : invalidMaterial);

            floorCandidateHost = mount.RingIndex;
            floorCandidatePivot = mount.Pivot;
            floorCandidateAngle = angle;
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
            aim.Reason = free ? null : "на этом уровне уже есть пол или полка";
            feedback.Hide();
        }

        private void BeginFloorAim()
        {
            if (!ghostVisible || floorCandidateHost < 0 || floorCandidateHost >= parts.Count)
            {
                return;
            }

            if (!PartCatalog.IsHullRing(parts[floorCandidateHost].Kind))
            {
                return;
            }

            float inner = Mathf.Max(0.05f, parts[floorCandidateHost].Metrics.Radius
                - PartCatalog.HullRingWallThickness(parts[floorCandidateHost].Kind));
            floorAim = new FloorAimState
            {
                HostIndex = floorCandidateHost,
                Pivot = floorCandidatePivot,
                Angle = floorCandidateAngle,
                StartAngle = floorCandidateAngle,
                InnerRadius = inner,
                RingHeight = parts[floorCandidateHost].Metrics.Height,
                StartHole = floorCandidateHole,
                Hole = floorCandidateHole,
                Drag = Vector2.zero,
                Valid = true,
            };

            HideGhost();
            ghostVisible = false;
            ghostValid = false;
            EnsureFloorGhost(inner, floorAim.Hole);
            UpdateFloorAimGhost(floorAim);
        }

        /// <summary>Mouse travel per step at the current resolution.</summary>
        private static float FloorStepAxisNow()
        {
            return FloorStepAxis * Mathf.Max(0.6f, Screen.height / 1080f);
        }

        private void UpdateFloorAim()
        {
            FloorAimState st = floorAim;
            if (st == null)
            {
                return;
            }

            if (PlayerInput.Up(GameAction.BuildPlace) || !PlayerInput.Held(GameAction.BuildPlace))
            {
                CommitFloorAim();
                return;
            }

            if (st.HostIndex < 0 || st.HostIndex >= parts.Count
                || !PartCatalog.IsHullRing(parts[st.HostIndex].Kind))
            {
                CancelFloorAim();
                return;
            }

            // Accumulate the locked-cursor delta and quantise it: left/right turns
            // the hatch, up/down grows or shrinks its round head (and the slot with it).
            st.Drag += PlayerInput.MouseDelta();
            float step = FloorStepAxisNow();
            float stepsX = Mathf.Round(st.Drag.x / step);
            float stepsY = Mathf.Round(st.Drag.y / step);

            float inner = Mathf.Max(0.05f, parts[st.HostIndex].Metrics.Radius
                - PartCatalog.HullRingWallThickness(parts[st.HostIndex].Kind));
            st.InnerRadius = inner;
            st.Angle = SnapFloorAngle(st.StartAngle + (stepsX * FloorAngleStep));
            st.Hole = PartCatalog.ClampFloorHole(inner,
                BuildGrid.Snap(st.StartHole + (stepsY * FloorHoleStep), FloorHoleStep));

            UpdateFloorAimGhost(st);
        }

        private void CommitFloorAim()
        {
            FloorAimState st = floorAim;
            if (st == null)
            {
                return;
            }

            if (st.HostIndex < 0 || st.HostIndex >= parts.Count
                || !PartCatalog.IsHullRing(parts[st.HostIndex].Kind))
            {
                CancelFloorAim();
                return;
            }

            PartMetrics metrics = PartCatalog.MeasureFloor(st.InnerRadius, st.Hole);
            if (!FloorSpotFree(new ShelfMount(st.HostIndex, st.Pivot, st.Angle, st.InnerRadius,
                    parts[st.HostIndex].Metrics.Height)))
            {
                Debug.LogWarning("[Build] пол M-07: место занято, установка отменена");
                CancelFloorAim();
                return;
            }

            PlacedPart part = AddPart(
                PartKind.Floor, metrics, st.Pivot, st.HostIndex, false,
                null, default, radial: true, group: 0,
                hullRingSealed: false, hullRingWindowShare: PartCatalog.HullRingWindowShareDefault,
                shelfArc: 0f, shelfDepth: 0f, shelfAngle: 0f,
                floorHole: st.Hole, floorAngle: st.Angle);
            if (part == null)
            {
                CancelFloorAim();
                return;
            }

            Debug.Log(string.Format(
                "[Build] пол M-07: Ø {0:F2} м, лаз Ø {1:F2} м, угол {2:F0}°, {3:F0} кг",
                2f * st.InnerRadius, 2f * st.Hole,
                Mathf.Repeat(st.Angle * Mathf.Rad2Deg, 360f), metrics.MassKg));
            CancelFloorAim();
        }

        private void CancelFloorAim()
        {
            floorAim = null;
            HideFloorGhost();
            ghostVisible = false;
            ghostValid = false;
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
                root.transform.SetParent(Zone.transform, false);
                floorPlacementGhost = root.AddComponent<ProceduralFloor>();
                floorPlacementGhost.Segments = 0;
                PartCatalog.ApplyFloorMaterials(floorPlacementGhost, ghostMaterial, ghostMaterial);
                floorGhostPaint = null;

                var renderer = floorPlacementGhost.GetComponent<MeshRenderer>();
                if (renderer != null)
                {
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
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

        private void UpdateFloorAimGhost(FloorAimState st)
        {
            EnsureFloorGhost(st.InnerRadius, st.Hole);
            st.Valid = FloorSpotFree(new ShelfMount(st.HostIndex, st.Pivot, st.Angle,
                st.InnerRadius, st.RingHeight));
            UpdateFloorGhostPose(st.Pivot, st.Angle, st.Valid ? ghostMaterial : invalidMaterial);
            hullRingHudValid = st.Valid;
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
        /// Nearest 45° hatch position. The plate's hatch grid is absolute, so the
        /// HUD reads 0/45/90/135…°, never an arbitrary 172°.
        /// </summary>
        private static float SnapFloorAngle(float radians)
        {
            return WrapAngle(Mathf.Round(radians / FloorAngleStep) * FloorAngleStep);
        }

        // ─── HUD ────────────────────────────────────────────────────────────

        /// <summary>Hatch diameter and angle while the RMB drag runs.</summary>
        private void DrawFloorHud()
        {
            FloorAimState st = floorAim;
            if (st == null)
            {
                return;
            }

            EnsureHullRingHudStyle();
            float scale = Mathf.Max(0.5f, Screen.height / 1080f);
            float centerX = Screen.width * 0.5f;
            float centerY = Screen.height * 0.5f;
            float diameter = 2f * st.Hole;
            float angle = Mathf.Repeat(st.Angle * Mathf.Rad2Deg, 360f);

            hullRingHudValid = st.Valid;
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
            GUI.color = st.Valid ? new Color(0.78f, 0.90f, 1f, 0.95f) : new Color(1f, 0.62f, 0.58f, 1f);
            GUI.Label(new Rect(centerX - (380f * scale), centerY + (104f * scale),
                760f * scale, 24f * scale),
                "←/→ где лаз (45°)   ·   ↑/↓ размер   ·   отпустите ПКМ — поставить",
                hullRingSealStyle);
            GUI.color = previous;
        }
    }
}
