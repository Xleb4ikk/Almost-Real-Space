using Galilego.Simulation.ContactZone;
using Galilego.Spacecraft;
using Galilego.Tablet;
using Galilego.Universe;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// VESSEL BUILD MODE (the "building system" branch).
    ///
    /// Two states:
    ///   Build (default): the vessel is static — it stands where it was assembled,
    ///     the ship physics is not stepped (SimulationRunner.BuildMode), and the
    ///     position is pinned to the launch pad axes every frame (the planet
    ///     rotates — the vessel rides together with the slab).
    ///   Flight: holding R (1 s) turns the draft into PartDefinition[],
    ///     mass/position/velocity are handed to the simulation, and the contact
    ///     zone turns on (exact PhysX physics near the ground). Holding R again
    ///     restores the world snapshot taken at launch — world time, the player and
    ///     the vessel return exactly to the moment physics was switched on — and
    ///     zone bodies and debris are cleaned up.
    ///
    /// Placement: the part ghost follows the camera ray and snaps to free nodes
    /// of placed parts (one part per node); checks require the footprint to be
    /// fully on the pad, without intersections with other parts; placement
    /// outside the pad is forbidden. The ghost is always blue (semi-transparent),
    /// invalid — red; the natural paint appears on the placed part.
    /// </summary>
    [DefaultExecutionOrder(-110)]
    public sealed partial class SpacecraftBuilder : MonoBehaviour
    {
        /// <summary>
        /// State of the placement ghost for the HUD: what is in hand, whether it
        /// is snapped to a node, the contacting diameters and, if blocked, why.
        /// Filled only in the stack placement path; fairings and hull rings have
        /// their own dedicated prompts.
        /// </summary>
        public struct BuildAimInfo
        {
            public bool Visible;
            public bool Valid;
            public bool Connected;
            public bool Fitted;
            public bool CanFit;
            public string Name;
            public string TargetName;
            public float Diameter;
            public float NodeDiameter;
            public string Reason;

            /// <summary>M-07 floor ghost: hatch diameter (m) and position around the ring (deg).</summary>
            public float FloorHole;
            public float FloorAngleDeg;
        }

        [Header("Ссылки сцены")]
        [Tooltip("SimulationRunner сцены.")]
        public SimulationRunner Runner;

        [Tooltip("GO корабля (с ShipView) — под ним живут визуалы деталей.")]
        public Transform ShipTransform;

        [Tooltip("Зона стартовой площадки (объект «Площадка стартовая»).")]
        public LaunchPadZone Zone;

        [Tooltip("Зона контакта (точная физика у земли). Пусто — полёт пойдёт аналитической физикой.")]
        public ContactZoneHost ZoneHost;

        [Header("Детали")]
        [Tooltip("Модели двигателей — заполняется из реестра EngineSpecs (автосинхронизация или Galilego → Building → Setup Scene). Порядок = порядок записей реестра.")]
        public GameObject[] EnginePrefabs;

        [Tooltip("Префаб капсулы Orion (Models/Parts/Capsules/Orion/Orion_CrewModule.prefab) — экипажный модуль как деталь. Габариты и масса мерятся по нему.")]
        public GameObject CapsulePrefab;

        [Tooltip("Модель блока РСУ (Models/Parts/RCS/RCS_Block_5N.fbx) — четыре блока по кольцу вокруг каждого бака. Пусто — без блоков.")]
        public GameObject RcsBlockPrefab;

        [Tooltip("Модель кресла оператора M-09 (Models/Parts/Chair/Operator_Chair.prefab) — интерьерная деталь кольца корпуса.")]
        public GameObject ChairPrefab;

        [Tooltip("Модель джойстика управления M-13 (Models/Parts/Joystick/Joystick_Lever.prefab) — интерьерная деталь кольца корпуса.")]
        public GameObject JoystickPrefab;

        [Tooltip("Авторская модель остеклённого кольца M-05W (Models/Parts/HullRingWindow/HullRingWindow.fbx). Пусто — M-05W рисуется процедурным M-05.")]
        public GameObject HullRingWindowPrefab;   // legacy: the M-05W is procedural now, this field is only kept for the scene

        [Tooltip("Материал боковины бака.")]
        public Material TankSideMaterial;

        [Tooltip("Материал крышек бака.")]
        public Material TankCapMaterial;

        [Tooltip("Материал отделителя.")]
        public Material SeparatorMaterial;

        [Header("Отладка")]
        [Tooltip("Собрать на старте отладочный стек двигатель+бак+отделитель (спайк).")]
        public bool DebugSpikeStack;

        [Tooltip("Отладка ступенчатой тяги: зажигать ступени автоматически, без Space (проверка расхода/выработки этапа 1).")]
        public bool DebugAutoIgniteStages;

        /// <summary>How long R must be held to toggle the physics, s.</summary>
        public const float PhysicsHoldSeconds = 1f;

        /// <summary>Maximum placement height above the slab (in-air placement), m.</summary>
        public const float MaxBuildHeight = 30f;

        /// <summary>
        /// How far from the BUILD SITE the placement ghost is still drawn, m.
        /// Measured to the vessel first (the pad's transform is not the surface the
        /// player stands on: at spawn its origin is already ~200 m away, so a tight
        /// radius silently killed the ghost and the Alt-delete). Placement is
        /// pad-limited anyway; far away (noclip above the planet) the ghost's air
        /// fallback would sit 6 m in front of the eye and cover the whole view.
        /// </summary>
        private const float MaxGhostPadDistanceMeters = 500f;

        // ─── Draft ────────────────────────────────────────────────────────

        private readonly System.Collections.Generic.List<PlacedPart> parts
            = new System.Collections.Generic.List<PlacedPart>();

        /// <summary>Draft parts (for UI and debugging).</summary>
        public System.Collections.Generic.IReadOnlyList<PlacedPart> Parts => parts;

        /// <summary>Placement aim for the on-screen build HUD.</summary>
        public BuildAimInfo Aim => aim;

        /// <summary>Row selected in the inventory's vessel list (−1 — none).</summary>
        public int SelectedIndex => selectedIndex;

        /// <summary>Physics on (flight) — R toggled the mode.</summary>
        public bool PhysicsOn { get; private set; }

        /// <summary>R hold progress (0..1) — for the indicator.</summary>
        public float RHoldProgress { get; private set; }

        /// <summary>Inventory window open: placement and R are disabled (set by BuildUI).</summary>
        public bool UiOpen { get; set; }

        /// <summary>A part is selected for placement (hotbar slot, set by BuildUI).</summary>
        public bool HasSelection
        {
            get { return hasSelection; }
            set
            {
                hasSelection = value;
                if (!value)
                {
                    // Empty hand: drop the shape and every placement ghost at once.
                    // Switching to an empty slot does not go through SelectedPreset,
                    // so without this the previous slot's ghost (floor / ladder) stayed.
                    ResetPartShape();
                    HideGhost();
                }
            }
        }

        private bool hasSelection;

        /// <summary>
        /// Preset of the selected panel slot (set by BuildUI): part kind and its
        /// sizes. Each slot has its own sizes — see PartPreset. The shape the
        /// left-button drag set on the previous part in hand belongs to THAT part:
        /// a new selection drops it and the ghost starts from the slot preset.
        /// </summary>
        public PartPreset SelectedPreset
        {
            get { return selectedPreset; }
            set
            {
                selectedPreset = value;
                ResetPartShape();
            }
        }

        private PartPreset selectedPreset;

        // Initial part sizes: the build panel creates slot presets (PartPreset)
        // from them; the player then edits sizes per slot.
        // Tank: bottom radius, top radius and length; form — cylinder or cone.
        public float TankRadius = PartCatalog.TankDefaultRadius;
        public float TankTopRadius = PartCatalog.TankDefaultRadius;
        public float TankHeight = PartCatalog.TankDefaultHeight;

        /// <summary>Initial tank form for new slots: cylinder (0) or cone.</summary>
        public TankForm TankForm;

        public float SeparatorRadius = PartCatalog.SeparatorDefaultRadius;

        /// <summary>Initial tank load for new slots (Id from PropellantLoads).</summary>
        public PropellantLoad TankLoad = PropellantLoads.Default;

        private readonly System.Collections.Generic.List<PartCatalog.EngineTemplate> engines
            = new System.Collections.Generic.List<PartCatalog.EngineTemplate>();

        private Material ghostMaterial;
        private Material invalidMaterial;
        private Material deleteMaterial;
        private PartCatalog.PartVisual ghost;
        private PartKind ghostKind;
        private float ghostRadius;
        private float ghostTopRadius;
        private float ghostHeight;
        private float ghostGlass;
        private float ghostBezel;
        private float lastPortholeGlass;
        private float lastPortholeBezel;
        private bool ghostHullRingSealed;
        private string ghostEngineId;
        private int deleteTarget = -1;
        private PartCatalog.PartVisual deleteHighlighted;

        // Selection from the inventory's vessel list: the part stays tinted so
        // the player can tell which row is which after closing the window.
        private int selectedIndex = -1;
        private PartCatalog.PartVisual selectedVisual;
        private Material selectMaterial;

        // Socket / footprint feedback around the ghost.
        private readonly BuilderFeedback feedback = new BuilderFeedback();

        // HUD state of the current placement aim.
        private BuildAimInfo aim;

        /// <summary>
        /// The first-person look is held while a procedural drag is running: the very
        /// mouse delta that sizes the part (ring diameter/height, glazing width, shelf
        /// arc/depth) would otherwise turn the camera and swing the aim away. One
        /// claim for all drags — they are mutually exclusive (see Update's chain).
        /// </summary>
        private bool lookHeld;

        // Moving ghost pose (smoothed; placement still uses the exact pivot).
        private Vector3 ghostDisplayPosition;
        private bool ghostDisplayInit;

        // Metrics of the ghost in hand: Shift-fit changes them, and placement
        // must use exactly what the player sees.
        private PartMetrics lastMetrics;

        // Picking the part under the reticle (middle mouse): one centre ray.
        private readonly Vector3[] pickDirections = new Vector3[1];

        // RCS ring ghost: one block visual per ring slot, rebuilt when the count changes.
        private int ghostRcsCount;
        private Transform[] rcsGhostBlocks = System.Array.Empty<Transform>();

        // Last valid RCS ring aim: host tank and where the ring sits on its barrel.
        private bool rcsAimValid;
        private int rcsAimTank = -1;
        private float rcsAimHeight;
        private float rcsAimAngle;

        // Suppress the ghost right after placing a ring: it would otherwise sit on
        // top of the new blocks. The ghost returns when the aim moves away.
        private bool rcsPlacedAim;
        private int rcsPlacedTank = -1;
        private int rcsPlacedCount;
        private float rcsPlacedHeight;
        private float rcsPlacedAngle;

        /// <summary>Next group id for "placed together" parts (an RCS ring).</summary>
        private int nextPartGroup = 1;

        /// <summary>Aim cone samples (AimCone) — buffer to avoid per-frame allocations.</summary>
        private readonly Vector3[] aimDirections = new Vector3[AimCone.Samples];

        /// <summary>Per-part sample votes (ring coverage area) — allocation-free buffer.</summary>
        private int[] aimVotes = System.Array.Empty<int>();

        private bool spawned;
        private bool spikeDone;
        private float rHold;
        private bool rLatched;
        private bool ghostVisible;
        private bool ghostValid;
        private BuildMath.SnapHit lastSnap;
        private bool lastSnapFound;
        private Vector3 lastPivot;
        private bool pendingPhysics;
        private System.Action<double> frameHook;

        /// <summary>World state at the moment physics was switched on — the exact rollback target.</summary>
        private SimulationRunner.WorldSnapshot launchSnapshot;

        /// <summary>
        /// true — вход в полёт вызван перемоткой на точку 0: шкалу перемотки не чистим
        /// (иначе перемотка уничтожила бы саму себя).
        /// </summary>
        private bool reenteringFromRewind;

        /// <summary>Можно ли вернуться на точку 0 через билдер: полёт шёл, снимок старта жив.</summary>
        public bool CanRewindToLaunch
        {
            get { return PhysicsOn && launchSnapshot != null; }
        }

        /// <summary>
        /// Перемотка на точку 0 по пути «вернуться в билдер → включить физику»: PhysX-зона
        /// и прокси создаются заново из чертежа, состояние аппарата детерминировано.
        /// Возвращает false, если возвращаться некуда.
        /// </summary>
        public bool RewindToLaunch()
        {
            if (!CanRewindToLaunch)
            {
                return false;
            }

            ReturnToBuild();
            reenteringFromRewind = true;

            // Входим в полёт В ТОМ ЖЕ кадре и в восстановленном времени: за кадр между
            // ReturnToBuild и EnterFlightAt мировое время ушло бы на realDt, и точка 0
            // перестала бы быть точкой 0.
            EnterFlightAt(Runner.TimeSeconds);
            return true;
        }

        // ─── Mirror filter (solver jitter) ──────────────────────────────────

        /// <summary>Smoothed pose of the mirrored parts, in the zone root axes.</summary>
        private Vector3[] mirrorPos;

        private Quaternion[] mirrorRot;

        /// <summary>Whether the smoothed pose of a part is initialised.</summary>
        private bool[] mirrorInit;

        /// <summary>Mirrored frames since the flight start (the self-check runs once).</summary>
        private int mirrorFrames;

        /// <summary>Filter time constant, s: the solver's millimetre jitter is damped with it.</summary>
        public const float MirrorJitterSeconds = 0.04f;

        /// <summary>Deadband, m: below it the pose is damped, above it the visual snaps to the body (no lag).</summary>
        public const float MirrorJitterMeters = 0.05f;

        /// <summary>Deadband, degrees: the same for the rotation.</summary>
        public const float MirrorJitterDegrees = 0.25f;

        /// <summary>Engine catalog is built (no repeated builds).</summary>
        private bool catalogSynced;

        /// <summary>Engines/capsule already warned about — logged once, not every frame.</summary>
        private bool enginesWarned;
        private bool capsuleWarned;
        private bool chairWarned;
        private bool joystickWarned;

        /// <summary>Earliest time to retry building the catalog (seconds).</summary>
        private float catalogRetryAt;

        private void Awake()
        {
            if (Runner == null)
            {
                Runner = FindAnyObjectByType<SimulationRunner>();
            }

            if (ShipTransform == null)
            {
                ShipView view = FindAnyObjectByType<ShipView>();
                if (view != null)
                {
                    ShipTransform = view.transform;
                }
            }

            if (Runner != null && ShipTransform != null)
            {
                // The runner puts the ship root at Ship.Position before the player step in free flight.
                Runner.VesselRoot = ShipTransform;
            }

            if (Zone == null)
            {
                Zone = FindAnyObjectByType<LaunchPadZone>();
            }

            if (ZoneHost == null)
            {
                ZoneHost = FindAnyObjectByType<ContactZoneHost>();
            }

            SyncCatalog();
            RegisterFairingMaterials();
            RegisterHullRingMaterials();

            EnsureOverlayMaterials();

            if (Zone != null && Runner != null)
            {
                // Build is the default state: the ship physics step is not run
                // until the player starts flight (R). Without a zone in the scene the mode stays off.
                Runner.BuildMode = true;
                if (ZoneHost != null)
                {
                    ZoneHost.Enabled = false;
                }

                // Pinning and flight start live in the runner frame: only there is
                // the frame time advanced and consistent with player/anchor time.
                frameHook = OnBuildModeFrame;
                Runner.BuildModeFrameHook = frameHook;
            }
        }

        /// <summary>
        /// Lazily (re)create the runtime ghost/invalid/delete/select paint. A
        /// script reload during Play drops these non-serialized materials while a
        /// ghost or a selected part may still exist; without this the hologram
        /// falls back to natural metal instead of staying blue until installed.
        /// </summary>
        private void EnsureOverlayMaterials()
        {
            if (ghostMaterial == null)
            {
                ghostMaterial = CreateOverlayMaterial(new Color(0.25f, 0.55f, 1f, 0.38f), "GhostBlue");
            }

            if (invalidMaterial == null)
            {
                invalidMaterial = CreateOverlayMaterial(new Color(1f, 0.25f, 0.2f, 0.38f), "GhostRed");
            }

            if (deleteMaterial == null)
            {
                deleteMaterial = CreateOverlayMaterial(new Color(1f, 0.15f, 0.12f, 1f), "DeleteRed");
            }

            if (selectMaterial == null)
            {
                selectMaterial = CreateOverlayMaterial(new Color(1f, 0.62f, 0.15f, 1f), "SelectAmber");
            }
        }

        /// <summary>
        /// Build the engine catalog from EnginePrefabs and register the capsule.
        /// Update calls it lazily while the catalog is empty (scene objects can
        /// survive Play sessions when Scene/Domain Reload is disabled), with a
        /// retry pause between attempts.
        /// </summary>
        private void SyncCatalog()
        {
            if (catalogSynced || Time.unscaledTime < catalogRetryAt)
            {
                return;
            }

            catalogRetryAt = Time.unscaledTime + 2f;
            if (EnginePrefabs != null && EnginePrefabs.Length > 0)
            {
                for (int i = 0; i < EnginePrefabs.Length; i++)
                {
                    PartCatalog.EngineTemplate template = PartCatalog.EngineTemplate.Measure(EnginePrefabs[i]);
                    if (template != null)
                    {
                        engines.Add(template);
                    }
                }
            }

            if (CapsulePrefab != null)
            {
                PartCatalog.RegisterCapsule(CapsulePrefab);
            }

            PartCatalog.RegisterRcsBlock(RcsBlockPrefab);
            PartCatalog.RegisterHullRingWindowModel(HullRingWindowPrefab);
            PartCatalog.RegisterChair(ChairPrefab);
            PartCatalog.RegisterJoystick(JoystickPrefab);

            if (!chairWarned && ChairPrefab == null)
            {
                chairWarned = true;
                Debug.LogError("[Build] не задан ChairPrefab (кресло M-09) — карточки кресла в интерфейсе не будет. "
                    + "Запусти Galilego → Building → Chair M-09 → Install.");
            }

            if (!joystickWarned && JoystickPrefab == null)
            {
                joystickWarned = true;
                Debug.LogError("[Build] не задан JoystickPrefab (джойстик M-13) — карточки джойстика в интерфейсе не будет. "
                    + "Запусти Galilego → Building → Joystick M-13 → Install.");
            }

            catalogSynced = engines.Count > 0;
            if (!enginesWarned && engines.Count == 0)
            {
                enginesWarned = true;
                Debug.LogError("[Build] ни одной модели двигателя: задай EnginePrefabs (Galilego → Building → Setup Scene).");
            }

            if (!capsuleWarned && CapsulePrefab == null)
            {
                capsuleWarned = true;
                Debug.LogError("[Build] не задан CapsulePrefab (капсула Orion) — карточки капсулы в интерфейсе не будет.");
            }
        }

        private void OnDisable()
        {
            // Never leave the view frozen behind: the drag state outlives a disabled
            // builder but the camera would stay locked for the rest of the session.
            FirstPersonCamera.SetLookHold(ref lookHeld, false, "SpacecraftBuilder");
            CancelLadderAim();

            if (Runner != null && ReferenceEquals(Runner.BuildModeFrameHook, frameHook))
            {
                Runner.BuildModeFrameHook = null;
            }
        }

        private void OnDestroy()
        {
            feedback.Release();
        }

        /// <summary>
        /// Hold the view while the LEFT button shapes the part in hand: the same
        /// mouse delta then drives the size/turn instead of the look. Idempotent and
        /// called every frame, so any cancel path (physics toggle, inventory opened,
        /// Alt, part removed) releases the hold on its own — no per-branch bookkeeping
        /// to forget.
        /// </summary>
        private void SyncDragLook()
        {
            bool sizing = PlayerInput.MouseLeftHeld()
                && (hullRingDrag != null || hullRingGlassDrag != null
                    || shelfDrag != null || floorDrag != null || stackShapeDrag != null);
            bool rotating = PlayerInput.MouseMiddleHeld() && rotateDrag != null;
            FirstPersonCamera.SetLookHold(ref lookHeld, sizing || rotating, "SpacecraftBuilder");
        }

        // ─── Left-button shape (turn / size) ────────────────────────────────

        /// <summary>
        /// The left button shapes the part in hand: ←/→ turns it in 90° steps where
        /// a turn means something (the M-07 hatch around the ring), ↑/↓ is a size;
        /// for a tube (the M-05 hull ring) and the M-06 shelf ←/→ stays a size, so
        /// their full size editing survives. A press starts the drag on the aimed
        /// ghost and the release KEEPS the result — the right click then installs
        /// exactly what the ghost shows. The view is held by SyncDragLook.
        /// </summary>
        private void UpdatePartDrag()
        {
            if (PlayerInput.MouseLeftDown())
            {
                TryBeginPartDrag();
            }

            if (hullRingDrag != null)
            {
                UpdateHullRingDrag();
            }

            if (hullRingGlassDrag != null)
            {
                UpdateHullRingGlassDrag();
            }

            if (shelfDrag != null)
            {
                UpdateShelfDrag();
            }

            if (floorDrag != null)
            {
                UpdateFloorDrag();
            }

            if (stackShapeDrag != null)
            {
                UpdateStackShapeDrag();
            }
        }

        private void TryBeginPartDrag()
        {
            if (!HasSelection)
            {
                // Empty hand on the pane of an installed glazed ring: its width.
                if (hullRingSealTarget >= 0 && hullRingSealTarget < parts.Count
                    && hullRingAimOnGlass
                    && parts[hullRingSealTarget].Kind == PartKind.HullRingWindow)
                {
                    BeginHullRingGlassDrag(hullRingSealTarget);
                }

                return;
            }

            // Shelf and floor are shaped as soon as their host wall is aimed, even
            // when the current spot is blocked (a red ghost): the player may want
            // to turn the hatch or size the deck before picking a free level.
            // The placement itself still refuses a blocked spot.
            if (SelectedPreset.Kind == PartKind.Floor)
            {
                if (ghostVisible)
                {
                    BeginFloorDrag();
                }

                return;
            }

            if (SelectedPreset.Kind == PartKind.Shelf)
            {
                if (ghostVisible)
                {
                    BeginShelfDrag();
                }

                return;
            }

            // Stack parts with a left-drag shape (tank, separator) or turn axis
            // (engine, capsule, hull cap): the ghost is shaped as soon as it is
            // on screen, even when the spot is blocked (red ghost), so the size
            // or angle can be set before moving to a free node.
            if (HasLeftShapeDrag(SelectedPreset.Kind))
            {
                if (ghostVisible)
                {
                    BeginStackShapeDrag();
                }

                return;
            }

            if (!ghostVisible || !ghostValid)
            {
                return;
            }

            if (PartCatalog.IsHullRing(SelectedPreset.Kind))
            {
                BeginHullRingDrag();
            }
        }

        /// <summary>End every shape drag without placing. The shape itself stays.</summary>
        private void CancelPartDrag()
        {
            hullRingDrag = null;
            shelfDrag = null;
            floorDrag = null;
            stackShapeDrag = null;
            CancelRotateDrag();
            CancelHullRingGlassDrag();
        }

        /// <summary>
        /// After a successful installation: stop every in-flight gesture and settle
        /// the ghost on the strict pose, but KEEP the pending size / rotation so the
        /// next part in hand is placed with the same dimensions and quarter turns.
        /// Changing the selected slot still calls ResetPartShape and drops them.
        /// </summary>
        private void FinishPlacementKeepShape()
        {
            CancelPartDrag();
            CancelLadderAim();
            SnapRotationVisualToStrict();
        }

        /// <summary>
        /// Drop the shape the left drag set on the part in hand: the ghost goes back
        /// to the slot preset / catalog default. Called when the selection changes.
        /// Installation keeps the shape and rotation for the next part
        /// (FinishPlacementKeepShape).
        /// </summary>
        private void ResetPartShape()
        {
            CancelPartDrag();
            CancelLadderAim();
            hullRingPendingDiameter = 0f;
            hullRingPendingHeight = 0f;
            shelfPendingArc = 0f;
            shelfPendingDepth = 0f;
            floorTurn = 0;
            floorPendingHole = 0f;
            stackPendingRadius = 0f;
            stackPendingTopRadius = 0f;
            stackPendingHeight = 0f;
            stackPendingAngle = 0f;
            rotatePendingDeg = 0f;
            rotatePendingPitchDeg = 0f;
            SnapRotationVisualToStrict();
            ghostDisplayInit = false;
            lastRotation = Quaternion.identity;
        }

        private void Update()
        {
            SyncCatalog();
            EnsureOverlayMaterials();
            AdvanceRotationVisual();

            // The shape drags are exclusive and their state is set below, so the
            // hold is re-checked at the end of the frame as well — pressing the left
            // button must freeze the view in the SAME frame the drag starts, before
            // the camera's LateUpdate.
            SyncDragLook();

            if (Runner == null || Zone == null)
            {
                return;
            }

            if (!Zone.Ready)
            {
                return;
            }

            if (!spawned && SpawnOnPad())
            {
                spawned = true;
            }

            if (DebugSpikeStack && spawned && !spikeDone)
            {
                spikeDone = true;
                BuildSpikeStack();
            }

            UpdateRHold();
            hullRingSealTarget = -1;
            tvAimTarget = -1;
            aim = default;
            feedback.Hide();
            HistoryTick();

            if (PhysicsOn)
            {
                CancelPartDrag();
                CancelLadderAim();
                UpdateStaging();
                UpdateFairingJettison();
                return;
            }

            if (UiOpen)
            {
                CancelPartDrag();
                CancelLadderAim();
                HideShelfGhost();
                HideFloorGhost();
                feedback.Hide();
            }

            // Alt: delete mode — the aim target turns red, RMB deletes it.
            // Deleting needs only the aim ray, so it must NOT depend on the distance
            // to the pad: from the spawn the player is a couple of hundred metres from
            // the vessel and still has to delete its parts by aim. While a fairing shell
            // is being built, Alt+RMB drops the last section instead of the whole part.
            if (!UiOpen && PlayerInput.Held(GameAction.BuildDelete))
            {
                CancelPartDrag();
                CancelLadderAim();
                if (fairingBuild != null)
                {
                    // Editing a shell: Alt is "remove the last section", the red part
                    // highlight (delete the whole part) would promise the wrong action.
                    ClearDeleteHighlight();
                    UpdateFairingSection();
                }
                else
                {
                    HideGhost();
                    UpdateDeleteAim();
                }
            }
            else
            {
                ClearDeleteHighlight();

                // Empty hand: the installed ring under the crosshair answers the
                // right click (seal / unseal) and a left drag on its glazing (the
                // window width). The target also drives the prompt.
                bool ladderDragging = ladderAim != null;
                if (ladderDragging)
                {
                    // The look stays FREE during the ladder drag (not in SyncDragLook):
                    // the foot follows where the player looks.
                    SetHullRingGlassHighlight(-1);
                    UpdateLadderAim();
                }
                else if (!UiOpen && !HasSelection && fairingBuild == null)
                {
                    hullRingSealTarget = FindAimedHullRingIndex(out hullRingAimOnGlass);
                    // A TV mounted on the ring wall is in front of the wall: it
                    // takes the empty-hand RMB (data ↔ navigation), not the ring.
                    int tv = FindAimedTvIndex();
                    if (tv >= 0)
                    {
                        tvAimTarget = tv;
                        hullRingSealTarget = -1;
                    }
                }

                // The ghost only makes sense near the build site: snapping and
                // placement are pad-limited. Far away (noclip above the planet) the
                // air fallback would park a multi-metre part ghost 6 m from the eye,
                // where it covers the whole view as a dark polygon and hides the sky,
                // the stars and the atmosphere behind it.
                if (!ladderDragging)
                {
                    if (hullRingSealTarget >= 0)
                    {
                        // Empty hand and a ring under the aim: the same RMB handler
                        // that continues fairings toggles the liner (seal/unseal).
                        SetHullRingGlassHighlight(hullRingAimOnGlass ? hullRingSealTarget : -1);
                        UpdateEmptyHand();
                    }
                    else if (IsNearBuildSite(MaxGhostPadDistanceMeters))
                    {
                        SetHullRingGlassHighlight(-1);
                        if (fairingBuild != null)
                        {
                            UpdateFairingSection();
                        }
                        else
                        {
                            UpdatePlacement();
                        }
                    }
                    else
                    {
                        SetHullRingGlassHighlight(-1);
                        HideGhost();
                    }
                }

                // Left mouse sizes the supported parts; the held middle mouse
                // button rotates the part in hand (every kind). Both run after
                // the placement so a press starts from the ghost drawn this frame.
                if (!UiOpen)
                {
                    UpdatePartDrag();
                    UpdateRotateDrag();
                }
            }

            if (!UiOpen)
            {
                if (PlayerInput.Held(GameAction.BuildDelete))
                {
                    if (PlayerInput.Down(GameAction.BuildPlace))
                    {
                        if (fairingBuild != null)
                        {
                            // Editing: Alt+RMB always means "remove the last section",
                            // even when the aim happens to be on the payload inside.
                            RemoveFairingSection(fairingBuild.PartIndex);
                        }
                        else if (deleteTarget >= 0 && parts[deleteTarget].Kind == PartKind.Fairing)
                        {
                            // Alt+RMB on an installed fairing removes one section; the plate goes last.
                            RemoveFairingSection(deleteTarget);
                        }
                        else if (deleteTarget >= 0)
                        {
                            RemoveAt(deleteTarget);
                        }
                    }
                }
                else if (ghostVisible && ghostValid && PlayerInput.Down(GameAction.BuildPlace))
                {
                    PlaceGhostedPart();
                }

                if (PlayerInput.Held(GameAction.BuildPeek) && PlayerInput.Down(GameAction.BuildUndo))
                {
                    Undo();
                }

                if (PlayerInput.Held(GameAction.BuildPeek) && PlayerInput.RawKeyDown(KeyCode.Y))
                {
                    Redo();
                }
            }

            // A shape drag may have started earlier in THIS frame (UpdatePartDrag
            // runs above) — the camera's LateUpdate comes after Update, so the view
            // is already frozen on the click frame itself.
            SyncDragLook();
        }

        // ─── Aimed deletion (Alt) ───────────────────────────────────────

        /// <summary>
        /// Highlight the part under the aim in red (Alt held). The center ray has
        /// priority; the ring is used as a fallback selection area only when the
        /// center ray misses.
        /// </summary>
        private void UpdateDeleteAim()
        {
            Camera camera = Camera.main;
            if (camera == null)
            {
                ClearDeleteHighlight();
                return;
            }

            Vector3 rayOrigin = Zone.RenderToSite(camera.transform.position);
            Vector3 rayDirection = Zone.transform.InverseTransformDirection(camera.transform.forward);
            AimCone.FillDirections(rayDirection, AimCone.Tangent(camera), aimDirections);
            if (aimVotes.Length < parts.Count)
            {
                aimVotes = new int[Mathf.Max(16, parts.Count)];
            }

            int found = -1;
            float foundDistance = float.MaxValue;
            if (BuildMath.TryRaycastParts(parts, rayOrigin, aimDirections, aimVotes, BuildMath.SnapReach, out int index, out float partDistance))
            {
                found = index;
                foundDistance = partDistance;
            }

            // A fairing is a thin plate plus a shell around other parts: aim at the shell too.
            if (TryRaycastFairingShells(rayOrigin, aimDirections[0], out int shellIndex, out float shellDistance)
                && (found < 0 || shellDistance <= foundDistance + 0.01f))
            {
                found = shellIndex;
            }

            if (found == deleteTarget)
            {
                return;
            }

            ClearDeleteHighlight();
            if (found >= 0 && parts[found].Visual != null)
            {
                deleteTarget = found;
                deleteHighlighted = parts[found].Visual;
                deleteHighlighted.SetMaterial(deleteMaterial);
            }
        }

        /// <summary>Clear the red highlight of the delete target.</summary>
        private void ClearDeleteHighlight()
        {
            if (deleteHighlighted != null)
            {
                if (deleteHighlighted == selectedVisual)
                {
                    // The part is still selected in the vessel list: put the
                    // amber tint back instead of the natural materials.
                    deleteHighlighted.SetMaterial(selectMaterial);
                }
                else
                {
                    deleteHighlighted.RestoreNatural();
                }
            }

            deleteHighlighted = null;
            deleteTarget = -1;
        }

        /// <summary>
        /// Per-frame visual update, dispatched by VesselMirror. In the contact zone the
        /// proxy bodies are the pose; in free flight the root carries Ship.Attitude
        /// (ShipView) and every part must be reset to its BUILD local pose — the zone
        /// mirror leaves per-part world poses that would otherwise be rotated twice.
        /// </summary>
        public void UpdateVisuals()
        {
            if (Runner == null || !PhysicsOn)
            {
                return;
            }

            if (ContactZoneHost.Active)
            {
                MirrorVisualsToBodies();
                return;
            }

            if (Runner.Ship == null || !Runner.Ship.PositionIsCom || Runner.Flight == null)
            {
                return;
            }

            RefreshVisualLocals();
        }

        /// <summary>
        /// Mirror the visuals onto the contact zone bodies: in the zone part poses
        /// come straight from the PhysX proxy bodies (position+rotation — falling
        /// and tipping are visible). Called by VesselMirror (order −48), after the
        /// zone has moved the frame root and before the camera.
        ///
        /// The body pose is filtered: the solver's millimetre jitter would otherwise
        /// reach the seat anchor and shake the camera (the seated player rides the
        /// anchor, not the smoothed player point). The filter works in the ZONE
        /// axes — the zone root moves with the floating origin, but the pose inside
        /// it is smooth. A deadband keeps it lag-free: the jitter is damped, a real
        /// motion (the ship's speed relative to the pad) snaps the visual to the body.
        /// </summary>
        public void MirrorVisualsToBodies()
        {
            if (Runner == null || !PhysicsOn || ZoneHost == null || !ContactZoneHost.Active)
            {
                return;
            }

            ContactZoneProxy proxy = ZoneHost.Proxy;
            if (proxy == null)
            {
                return;
            }

            if (mirrorPos == null || mirrorPos.Length != parts.Count)
            {
                mirrorPos = new Vector3[parts.Count];
                mirrorRot = new Quaternion[parts.Count];
                mirrorInit = new bool[parts.Count];
            }

            Transform zone = proxy.transform;
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            float k = 1f - Mathf.Exp(-dt / MirrorJitterSeconds);
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart part = parts[i];
                if (part.Visual == null || part.Visual.Root == null)
                {
                    continue;
                }

                Rigidbody body = proxy.BodyAt(i);
                if (body == null)
                {
                    continue;
                }

                proxy.BindVisual(i, part.Visual.Root.transform);
                Vector3 targetPos = zone.InverseTransformPoint(body.transform.position);
                Quaternion targetRot = Quaternion.Inverse(zone.rotation) * body.transform.rotation;
                if (!mirrorInit[i])
                {
                    mirrorPos[i] = targetPos;
                    mirrorRot[i] = targetRot;
                    mirrorInit[i] = true;
                }
                else
                {
                    Vector3 delta = targetPos - mirrorPos[i];
                    if (delta.sqrMagnitude <= MirrorJitterMeters * MirrorJitterMeters)
                    {
                        mirrorPos[i] = Vector3.Lerp(mirrorPos[i], targetPos, k);
                    }
                    else
                    {
                        mirrorPos[i] = targetPos;
                    }

                    if (Quaternion.Angle(mirrorRot[i], targetRot) <= MirrorJitterDegrees)
                    {
                        mirrorRot[i] = Quaternion.Slerp(mirrorRot[i], targetRot, k);
                    }
                    else
                    {
                        mirrorRot[i] = targetRot;
                    }
                }

                // The proxy body sits at the CENTER of the part shape, while the
                // visual is built from the part PIVOT (tank/engine bottom,
                // separator center, shelf ring centre). Subtract BOTH the shape
                // centre and the radial body offset (RCS blocks, M-06 shelf):
                // without PhysicsCenterLocal a radial part jumped outward by its
                // body offset when the contact zone took over.
                Quaternion rot = zone.rotation * mirrorRot[i];
                Vector3 localCenter = new Vector3(0f, part.Metrics.Center, 0f)
                    + part.PhysicsCenterLocal;
                Vector3 pivot = zone.TransformPoint(mirrorPos[i]) - (rot * localCenter);
                part.Visual.Root.transform.SetPositionAndRotation(pivot, rot);
            }

            // PoseSync covers the visual poses after LateUpdate. The capsule self-check
            // runs its own raycast every 15 frames and syncs there.
            if (++mirrorFrames == 15)
            {
                CheckCapsuleQueries();
            }

            diagnosticTimer += Time.deltaTime;
            if (diagnosticTimer >= 1f)
            {
                diagnosticTimer = 0f;
                LogFlightDiagnostics();
            }
        }

        /// <summary>Flight diagnostics every second (see LogFlightDiagnostics).</summary>
        private float diagnosticTimer;

        [Tooltip("Диагностика полёта: раз в секунду писать, где камера, якорь кресла и корабль.")]
        public bool FlightDiagnostics = false;

        /// <summary>
        /// Flight diagnostics: where the camera, the seat anchor and the ship are in
        /// render space, and how much the flat floating-origin bridge and the site
        /// frame disagree at the seat. The zone and the build mode draw the vessel in
        /// the SITE axes (the ship's rotation is the site's), while the flat bridge
        /// maps a render offset as a global vector — at the seat (tens of metres above
        /// the rocket's bottom) the two interpretations differ, and the seated player's
        /// astro position (the floating origin) is converted with the flat one.
        /// A large gap is reported as a warning on its own.
        /// </summary>
        private void LogFlightDiagnostics()
        {
            Transform capsule = null;
            CockpitSeat seat = null;
            for (int i = 0; i < parts.Count; i++)
            {
                if (parts[i].Kind != PartKind.Capsule || parts[i].Visual == null || parts[i].Visual.Root == null)
                {
                    continue;
                }

                capsule = parts[i].Visual.Root.transform;
                seat = capsule.GetComponentInChildren<CockpitSeat>(true);
                break;
            }

            if (seat == null || seat.Anchor == null || Runner == null)
            {
                return;
            }

            Vector3 anchor = seat.Anchor.position;
            Camera cam = Camera.main;
            Vector3 camPos = cam != null ? cam.transform.position : Vector3.zero;
            FirstPersonCamera fp = cam != null ? cam.GetComponent<FirstPersonCamera>() : null;
            Vector3 playerGo = fp != null && fp.Target != null ? fp.Target.position : Vector3.zero;
            Vector3 shipGo = ShipTransform != null ? ShipTransform.position : Vector3.zero;
            Vector3 zoneRoot = ZoneHost != null && ZoneHost.Proxy != null ? ZoneHost.Proxy.transform.position : Vector3.zero;
            Vector3 body = Vector3.zero;
            float bodySpeed = 0f;
            Vector3 bodyLocal = Vector3.zero;
            if (ZoneHost != null && ZoneHost.Proxy != null)
            {
                for (int i = 0; i < parts.Count; i++)
                {
                    if (parts[i].Kind != PartKind.Capsule)
                    {
                        continue;
                    }

                    Rigidbody rb = ZoneHost.Proxy.BodyAt(i);
                    if (rb != null)
                    {
                        body = rb.transform.position;
                        bodySpeed = rb.linearVelocity.magnitude;
                        bodyLocal = ZoneHost.Proxy.transform.InverseTransformPoint(body);
                    }

                    break;
                }
            }

            // The key number: the same point (the seat anchor) converted by the flat
            // bridge and by the site frame.
            double flatDiff = -1d;
            double latitude = 0d;
            SiteFrame zoneFrame = ZoneHost != null ? ZoneHost.ZoneFrameAt(Runner.TimeSeconds) : null;
            if (zoneFrame != null)
            {
                latitude = zoneFrame.LatitudeDegrees;
                Galilego.Core.Vector3d flatAstro = FloatingOrigin.Anchor + AstroFrame.ToAstro(anchor);

                // The site axes in render space (the same bridge the player support uses:
                // the direction of a site axis is the render offset of the world point).
                Vector3 originRender = FloatingOrigin.ToRender(zoneFrame.Origin);
                Vector3 eastRender = (FloatingOrigin.ToRender(zoneFrame.Origin + zoneFrame.East) - originRender).normalized;
                Vector3 northRender = (FloatingOrigin.ToRender(zoneFrame.Origin + zoneFrame.North) - originRender).normalized;
                Vector3 upRender = (FloatingOrigin.ToRender(zoneFrame.Origin + zoneFrame.Up) - originRender).normalized;

                Vector3 rel = anchor - zoneRoot;
                var local = new Galilego.Core.Vector3d(
                    Vector3.Dot(rel, eastRender), Vector3.Dot(rel, northRender), Vector3.Dot(rel, upRender));
                zoneFrame.ToWorld(local, Galilego.Core.Vector3d.Zero, out Galilego.Core.Vector3d frameAstro, out _);
                flatDiff = (flatAstro - frameAstro).Magnitude;
            }

            double camToAnchor = Vector3.Distance(camPos, anchor);
            double camToPlayer = Vector3.Distance(camPos, playerGo);
            double camToShip = Vector3.Distance(camPos, shipGo);
            double astroGap = (Runner.PlayerPosition - Runner.Ship.Position).Magnitude;
            string line = string.Format(
                "[Flight] anchor={0} cam={1} playerGo={2} shipGo={3} zoneRoot={4} body={5} bodyLocal={6} | cam-anchor={7:F2} cam-playerGo={8:F2} cam-shipGo={9:F2} cam-zoneRoot={10:F2} | astro player-ship={11:F2} flat-vs-frame@anchor={12:F2} lat={13:F2} bodySpeed={14:F2}",
                anchor, camPos, playerGo, shipGo, zoneRoot, body, bodyLocal,
                camToAnchor, camToPlayer, camToShip, Vector3.Distance(camPos, zoneRoot),
                astroGap, flatDiff, latitude, bodySpeed);

            if (camToAnchor > 2d
                || System.Math.Abs(camToShip - astroGap) > 3d
                || flatDiff > 5d
                || bodySpeed > 50f)
            {
                Debug.LogWarning("[Flight] РАСХОЖДЕНИЕ: " + line);
            }
            else if (FlightDiagnostics)
            {
                Debug.Log(line);
            }
        }

        /// <summary>
        /// Self-check (once per flight): the exact capsule colliders must stay
        /// visible to the player's queries (the floor rays, the E rays). excludeLayers
        /// is a CONTACT filter — if it filtered queries as well, the player would
        /// fall through the capsule floor. The ray comes from ABOVE the capsule: a
        /// ray from the seat would start inside the seat's own interaction box and
        /// always hit it, so the check would pass even with a broken filter.
        /// </summary>
        private void CheckCapsuleQueries()
        {
            // Runs inside LateUpdate before PoseSync: make the just-mirrored capsule
            // colliders visible to this raycast.
            Physics.SyncTransforms();
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart part = parts[i];
                if (part.Kind != PartKind.Capsule || part.Visual == null || part.Visual.Root == null)
                {
                    continue;
                }

                Collider[] colliders = part.Visual.Root.GetComponentsInChildren<Collider>(true);
                if (colliders.Length == 0)
                {
                    return;
                }

                Bounds bounds = colliders[0].bounds;
                for (int c = 1; c < colliders.Length; c++)
                {
                    bounds.Encapsulate(colliders[c].bounds);
                }

                Transform zone = ZoneHost != null && ZoneHost.Proxy != null ? ZoneHost.Proxy.transform : null;
                Vector3 up = zone != null ? zone.up : Vector3.up;
                float span = bounds.extents.magnitude;
                Vector3 from = bounds.center + (up * (span + 2f));
                RaycastHit[] hits = Physics.RaycastAll(from, -up, (span * 2f) + 4f, ~0,
                    QueryTriggerInteraction.Ignore);
                for (int h = 0; h < hits.Length; h++)
                {
                    if (hits[h].collider.transform.IsChildOf(part.Visual.Root.transform))
                    {
                        return;
                    }
                }

                Debug.LogWarning("[Capsule] excludeLayers фильтрует и запросы: луч сверху не видит коллайдеры капсулы. "
                    + "Игрок провалится внутрь. Перейди на Physics.IgnoreCollision по парам "
                    + "(коллайдеры Orion x коллайдеры прокси).");
                return;
            }
        }

        // ─── Spawn and pinning ─────────────────────────────────────────────────

        /// <summary>
        /// Move the ship and the player to the launch pad (once).
        /// Before the move, sanity check: pad local coordinates must not be
        /// kilometres away from its origin.
        /// </summary>
        private bool SpawnOnPad()
        {
            Vector3 vesselLocal = Zone.VesselSpawnLocal;
            Vector3 playerLocal = Zone.PlayerSpawnLocal;
            bool sane = Mathf.Abs(vesselLocal.x) < 1000f && Mathf.Abs(vesselLocal.y) < 1000f && Mathf.Abs(vesselLocal.z) < 1000f
                && Mathf.Abs(playerLocal.x) < 1000f && Mathf.Abs(playerLocal.y) < 1000f && Mathf.Abs(playerLocal.z) < 1000f;
            if (!sane)
            {
                Debug.LogError("[Build] точка спавна площадки подозрительна, спавн не переношу: " + vesselLocal);
                return false;
            }

            Zone.SiteToAstro(vesselLocal, out Galilego.Core.Vector3d shipPos, out Galilego.Core.Vector3d shipVel);
            Zone.SiteToAstro(playerLocal, out Galilego.Core.Vector3d playerPos, out Galilego.Core.Vector3d playerVel);
            Runner.SetShipState(shipPos, shipVel, Galilego.Events.VesselRegime.Landed);
            Runner.SetPlayerOnSurface(playerPos, playerVel);
            Debug.Log(string.Format(
                "[Build] спавн на площадке: аппарат ({0:F1}, {1:F1}, {2:F1}), игрок ({3:F1}, {4:F1}, {5:F1})",
                vesselLocal.x, vesselLocal.y, vesselLocal.z,
                playerLocal.x, playerLocal.y, playerLocal.z));
            return true;
        }

        /// <summary>
        /// Runner frame in build mode: pins the vessel (or starts the requested
        /// flight) at the CURRENT frame time. The runner sets the render anchor
        /// later — everything is consistent within the same frame, without lag.
        /// </summary>
        private void OnBuildModeFrame(double t)
        {
            if (pendingPhysics)
            {
                pendingPhysics = false;
                EnterFlightAt(t);
                return;
            }

            PinShipAt(t);
        }

        /// <summary>Keep the ship point at the bottom of the assembly (or at the spawn point of an empty draft).</summary>
        private void PinShipAt(double t)
        {
            DebugUpdateCount++;
            Vector3 bottom = parts.Count > 0 ? BuildMath.VesselBottom(parts) : Zone.VesselSpawnLocal;
            DebugLastPinLocal = bottom;
            Zone.SiteToAstroAt(bottom, t, out Galilego.Core.Vector3d pos, out Galilego.Core.Vector3d vel);
            DebugLastPinAstro = pos;
            Runner.SetShipState(pos, vel, Galilego.Events.VesselRegime.Landed);
            if (ShipTransform != null)
            {
                // Time-aware: the site transform is refreshed in LateUpdate and during
                // this Update still carries the previous frame's pose. A build-mode
                // warp can move the clock by hours in one frame, so the stale rotation
                // would leave the vessel visibly askew against the pad.
                ShipTransform.rotation = Zone.SiteRenderRotationAt(t);
            }
        }

        // TEMPORARY drift debugging (remove after investigation).
        public long DebugUpdateCount;
        public Vector3 DebugLastPinLocal;
        public Galilego.Core.Vector3d DebugLastPinAstro;

        // ─── R: physics/build ───────────────────────────────────────────────

        private void UpdateRHold()
        {
            bool held = !UiOpen && PlayerInput.Held(GameAction.BuildPhysics);
            if (held)
            {
                if (!rLatched)
                {
                    rHold += Time.deltaTime;
                    if (rHold >= PhysicsHoldSeconds)
                    {
                        rLatched = true;
                        rHold = 0f;
                        SetPhysics(!PhysicsOn);
                    }
                }
            }
            else
            {
                rHold = 0f;
                rLatched = false;
            }

            RHoldProgress = held && !rLatched ? Mathf.Clamp01(rHold / PhysicsHoldSeconds) : 0f;
        }

        /// <summary>
        /// Toggle the mode: true — physics (flight), false — build.
        /// Turning physics on is deferred to the runner frame (EnterFlightAt):
        /// only there is the frame time advanced and the position lands exactly on the slab.
        /// </summary>
        public void SetPhysics(bool on)
        {
            if (on)
            {
                if (parts.Count == 0)
                {
                    Debug.Log("[Build] аппарат пуст — физику включать нечего.");
                    return;
                }

                pendingPhysics = true;
            }
            else
            {
                ReturnToBuild();
            }
        }

        /// <summary>LAS/RCS parameters (placeholders until models appear) — edited in the inspector.</summary>
        public Galilego.Flight.FlightSystemsConfig FlightSystems = new Galilego.Flight.FlightSystemsConfig();

        private void EnterFlightAt(double t)
        {
            if (parts.Count == 0)
            {
                return;
            }

            FairingFinishForLaunch();

            // Before handing over to physics — "weld" free-standing parts:
            // a part hanging within 2 m above someone's node and centered
            // is pulled flush and rigidly attached.
            WeldLoosePartsAtLaunch();

            // The launch history: one card per flown design, named by this moment.
            // Taken after the welds so an unchanged rocket hashes the same next time.
            SaveLaunchSnapshot();

            PartDefinition[] defs = BuildMath.ToPartDefinitions(parts);

            // Staged propulsion: cores from the draft (same "separator ends the
            // stage" grouping as the ΔV panel) + mass of parts outside the main
            // assembly — present in Ship.Mass, absent from cores, so the invariant holds.
            var cores = DeltaV.BuildStageAssembly(parts);

            // 6-DOF flight model: real engines/nozzles, RCS. The hardware (RCS blocks)
            // is added to the mass — it is "outside the cores" and lands in DetachedMassKg.
            Galilego.Flight.VesselFlightModel flight = Galilego.Flight.FlightModelFactory.Build(
                parts, defs, cores, FlightSystems);
            Runner.SetVesselParts(flight.Defs);
            double hardwareKg = flight.HardwareMassKg();
            Runner.Ship.Mass = BuildMath.TotalMass(parts) + hardwareKg;
            Runner.SetDryMass(BuildMath.EffectiveDryMass(parts, PropellantPairs.Default.Mix));

            Runner.SetVesselPropulsion(new StagePropulsion(
                cores, DetachedMassKg(parts, cores) + hardwareKg, DebugAutoIgniteStages));
            Runner.SetVesselFlight(flight);
            Runner.Ship.Attitude = Galilego.Core.QuaternionD.Identity;
            Runner.Ship.AngularVelocity = Galilego.Core.Vector3d.Zero;
            Runner.Ship.PositionIsCom = false;
            Galilego.Flight.FlightRuntime.Begin(Runner, ZoneHost, flight);
            Galilego.Effects.PlumeRig.Attach(parts, flight, Runner);

            // In flight the visual colliders are excluded from PhysX CONTACTS (otherwise the
            // proxy bodies would collide with their own visuals) but stay enabled and remain
            // the player's ONLY support, both inside and outside the contact zone: the visuals
            // move in the player's frame, the PhysX proxy bodies are ship physics only (no
            // VesselPartCollider marker) — they run a frame ahead of the visuals in Update.
            SetPartColliders(false);

            // The mirror filter starts fresh with the flight: the smoothed pose must
            // not be inherited from the build-mode poses.
            mirrorPos = null;
            mirrorFrames = 0;

            Vector3 bottom = BuildMath.VesselBottom(parts);
            Zone.SiteToAstroAt(bottom, t, out Galilego.Core.Vector3d pos, out Galilego.Core.Vector3d vel);
            Runner.SetShipState(pos, vel, Galilego.Events.VesselRegime.Flying);

            PhysicsOn = true;
            Runner.BuildMode = false;
            if (ZoneHost != null)
            {
                ZoneHost.Enabled = true;
            }

            // Rollback anchor: the world EXACTLY as it is at the instant physics is
            // switched on. Turning physics off returns time, the craft and the player
            // to this point (see ReturnToBuild), not to a re-pinned state at the
            // current (later) time.
            Runner.Warp.SetWarpFactor(Galilego.Events.WarpController.MinWarpFactor);
            launchSnapshot = Runner.CaptureWorldSnapshot();

            // Точка 0 перемотки — ровно этот кадр и это время. При повторном входе после
            // отката шкалу НЕ чистим: откат на точку 0 вернул её же.
            if (reenteringFromRewind)
            {
                reenteringFromRewind = false;
                if (Runner.TimeControl != null)
                {
                    Runner.TimeControl.MarkReenteringFromRewind();
                }
            }
            else
            {
                Runner.ResetFlightTimeline();
            }

            HideGhost();
            ClearSelection();
            ClearHistory();
            Debug.Log(string.Format(
                "[Build] физика включена: деталей {0}, масса {1:F0} кг", defs.Length, Runner.Ship.Mass));
        }

        /// <summary>
        /// Mass of parts outside the main assembly (not part of any stage core):
        /// present in Ship.Mass, absent from the stage model, so the invariant
        /// "cores + detached == Ship.Mass" holds even with orphans.
        /// </summary>
        private static double DetachedMassKg(
            System.Collections.Generic.List<PlacedPart> parts,
            System.Collections.Generic.List<StageCore> cores)
        {
            double sum = 0d;
            for (int i = 0; i < parts.Count; i++)
            {
                bool inCore = false;
                for (int c = 0; c < cores.Count && !inCore; c++)
                {
                    System.Collections.Generic.List<int> indices = cores[c].PartIndices;
                    for (int k = 0; k < indices.Count; k++)
                    {
                        if (indices[k] == i)
                        {
                            inCore = true;
                            break;
                        }
                    }
                }

                if (!inCore)
                {
                    sum += parts[i].Metrics.MassKg;
                }
            }

            return sum;
        }

        /// <summary>
        /// Welding before launch: free parts (ParentIndex −1) hanging within
        /// 2 m above a free top of another part with an almost matching center
        /// are pulled flush and linked, so a rocket built with gaps becomes
        /// a single body.
        /// </summary>
        private void WeldLoosePartsAtLaunch()
        {
            bool welded = false;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (p.ParentIndex >= 0 || !BuildMath.IsUprightRotation(p.Rotation))
                {
                    // The launch weld only pulls vertical stacks flush; a tilted
                    // free part keeps the pose the player placed it in.
                    continue;
                }

                int best = -1;
                float bestGap = float.MaxValue;
                bool bestOnTop = true;
                for (int j = 0; j < parts.Count; j++)
                {
                    if (j == i)
                    {
                        continue;
                    }

                    PlacedPart q = parts[j];
                    if (!BuildMath.IsUprightRotation(q.Rotation))
                    {
                        continue;
                    }

                    float dx = p.Pivot.x - q.Pivot.x;
                    float dz = p.Pivot.z - q.Pivot.z;
                    float reach = Mathf.Max(0.1f, Mathf.Min(p.Metrics.Radius, q.Metrics.Radius));
                    if ((dx * dx) + (dz * dz) > reach * reach)
                    {
                        continue;
                    }

                    if (!q.TopOccupied)
                    {
                        float gap = (p.Pivot.y + p.Metrics.Bottom) - (q.Pivot.y + q.Metrics.Top);
                        if (gap >= -0.25f && gap <= 2f && gap < bestGap)
                        {
                            bestGap = gap;
                            best = j;
                            bestOnTop = true;
                        }
                    }

                    if (!q.BottomOccupied)
                    {
                        float gap = (q.Pivot.y + q.Metrics.Bottom) - (p.Pivot.y + p.Metrics.Top);
                        if (gap >= -0.25f && gap <= 2f && gap < bestGap)
                        {
                            bestGap = gap;
                            best = j;
                            bestOnTop = false;
                        }
                    }
                }

                if (best < 0)
                {
                    continue;
                }

                PlacedPart parent = parts[best];
                Vector3 weldedPivot = bestOnTop
                    ? new Vector3(parent.Pivot.x, parent.Pivot.y + parent.Metrics.Top - p.Metrics.Bottom, parent.Pivot.z)
                    : new Vector3(parent.Pivot.x, parent.Pivot.y + parent.Metrics.Bottom - p.Metrics.Top, parent.Pivot.z);

                // Do not pull a loose part into a built fairing shell: the weld would push it
                // through the wall (the placement check is bypassed here).
                if (FairingShellBlocks(weldedPivot, p.Metrics, p.Kind == PartKind.Capsule))
                {
                    continue;
                }

                p.Pivot = weldedPivot;
                p.ParentIndex = best;
                p.ParentOnTop = bestOnTop;
                if (bestOnTop)
                {
                    p.BottomOccupied = true;
                    parent.TopOccupied = true;
                }
                else
                {
                    p.TopOccupied = true;
                    parent.BottomOccupied = true;
                }

                parts[i] = p;
                parts[best] = parent;
                welded = true;
            }

            if (welded)
            {
                RefreshVisualLocals();
                Debug.Log("[Build] детали с зазорами притянуты и связаны перед полётом");
            }
        }

        private void ReturnToBuild()
        {
            PhysicsOn = false;
            Runner.BuildMode = true;
            if (ZoneHost != null)
            {
                ZoneHost.ForceExit();
                ZoneHost.Enabled = false;
            }

            // Remove debris if any appeared (hard landing of the analytic physics):
            // the rollback must return the world exactly to the moment flight started.
            if (Runner.Debris != null)
            {
                Runner.Debris.Clear();
            }

            // Staged propulsion is removed: build mode uses the legacy path.
            Galilego.Effects.PlumeRig.Detach();
            Galilego.Flight.FlightRuntime.End();
            Runner.ClearVesselPropulsion();

            SimulationRunner.WorldSnapshot snapshot = launchSnapshot;
            launchSnapshot = null;
            if (snapshot != null)
            {
                // STRICT rollback: time, the vessel and the player return to the
                // instant physics was switched on. The craft is then pinned to the
                // pad AT THAT SAME INSTANT: the pad rides the planet, so a pin at the
                // current time would leave the rocket metres away from the launch point.
                Runner.RestoreWorldSnapshot(snapshot);

                // The site moves itself in LateUpdate; refresh it NOW so the pad pose
                // (and therefore the craft's rotation) belongs to the restored time
                // already on this frame instead of the flight-time pose.
                SurfaceSite site = Zone.GetComponentInParent<SurfaceSite>();
                if (site != null)
                {
                    site.Refresh();
                }

                PinShipAt(snapshot.TimeSeconds);
            }
            else
            {
                Runner.Ship.Attitude = Galilego.Core.QuaternionD.Identity;
                Runner.Ship.AngularVelocity = Galilego.Core.Vector3d.Zero;
                Runner.Ship.PositionIsCom = false;
            }

            SetPartColliders(true);
            FairingRestoreAfterFlight();
            RefreshVisualLocals();

            // Put the visuals/colliders on the pad right now, not in LateUpdate: the
            // first player step of this same frame must already see the restored craft
            // (otherwise someone standing inside it would fall for one frame).
            if (ShipTransform != null && Runner.Ship != null)
            {
                ShipTransform.position = FloatingOrigin.ToRender(Runner.Ship.Position);
                Physics.SyncTransforms();
            }

            Debug.Log("[Build] возврат к стройке: мир, время и игрок возвращены к моменту включения физики");
        }

        // ─── Stages in flight ────────────────────────────────────────────────

        /// <summary>
        /// Space in the ship (KSP-style): ignite the stage, then jettison the
        /// lower attached stage and ignite the next one. Only when the player is
        /// in the ship — on foot, Space is jump and jetpack.
        /// </summary>
        private void UpdateStaging()
        {
            if (Runner == null || Runner.Paused
                || (Runner.PlayerMode != PlayerMode.InShip && !Runner.PlayerSeated)
                || ShipTablet.AnyExpanded
                || !PlayerInput.Down(GameAction.Stage))
            {
                return;
            }

            StageJettison();
        }

        /// <summary>
        /// One "stage" command: ignite or jettison+ignite. Returns true if
        /// anything happened. The jettisoned stage mass is captured BEFORE
        /// Stage() (afterwards it can no longer be subtracted correctly);
        /// StageSeparation itself changes Ship.Mass and impulse.
        /// </summary>
        public bool StageJettison()
        {
            StagePropulsion propulsion = Runner != null ? Runner.Propulsion : null;
            if (propulsion == null)
            {
                return false;
            }

            bool inZone = ContactZoneHost.Active;
            int first = propulsion.FirstAttached;
            if (propulsion.ActiveStageIndex < 0)
            {
                if (propulsion.Stage() == StagingResult.Ignited)
                {
                    Debug.Log(string.Format("[Stage] зажигание ступени {0}", first + 1));
                    return true;
                }

                return false;
            }

            // The last stage cannot be jettisoned (no separator above it).
            if (first + 1 >= propulsion.StageCount)
            {
                return false;
            }

            double stageMass = propulsion.StageTotalKg(first);
            if (propulsion.Stage() != StagingResult.JettisonedAndIgnited)
            {
                return false;
            }

            if (inZone)
            {
                // Contact zone: joints are cut in PhysX (the jettisoned stage bodies become debris),
                // the flight model then tracks mass and inertia from the remaining parts.
                Galilego.Flight.FlightRuntime.Instance.OnStaged();
                Debug.Log(string.Format(
                    "[Stage] ступень {0} отделена на земле: {1:F0} кг; зажжена ступень {2}",
                    first + 1, stageMass, propulsion.ActiveStageIndex + 1));
                return true;
            }

            // Separation impulse — 2 m/s backward along the motion (the stage
            // decelerates relative to the ship). StageSeparation splits the pair
            // impulse and subtracts the stage mass from Ship.Mass.
            Galilego.Core.Vector3d prograde = Runner.Ship.Velocity.SqrMagnitude > 1e-6d
                ? Runner.Ship.Velocity.Normalized
                : new Galilego.Core.Vector3d(0d, 0d, 1d);
            Galilego.Events.ManeuverEvaluator.StageSeparation(
                Runner.Ship, stageMass, prograde * 2d, Runner.Debris,
                Runner.TimeSeconds, propulsion.Cores[first + 1].DryMassKg,
                Runner.DebrisLifetimeSeconds);

            // PartDefinition of the remainder — for landing (damage normalization)
            // and the contact zone: dropped stage parts by the cores' PartIndices.
            if (Galilego.Flight.FlightRuntime.Instance != null && Runner.Flight != null)
            {
                Galilego.Flight.FlightRuntime.Instance.OnStaged(); // RemainingDefs from the model (with LAS/RCS and current masses)
            }
            else
            {
                Runner.SetVesselParts(RemainingDefs(parts, propulsion));
            }

            Debug.Log(string.Format(
                "[Stage] ступень {0} отделена: {1:F0} кг; зажжена ступень {2}",
                first + 1, stageMass, propulsion.ActiveStageIndex + 1));
            return true;
        }

        /// <summary>
        /// PartDefinition[] without the jettisoned stages: which parts leave comes
        /// from the cores' PartIndices (draft indices), ParentIndex is remapped to
        /// the new numbering; a parent from a dropped stage becomes a root.
        /// </summary>
        private static PartDefinition[] RemainingDefs(
            System.Collections.Generic.List<PlacedPart> parts, StagePropulsion propulsion)
        {
            var dropped = new System.Collections.Generic.HashSet<int>();
            for (int k = 0; k < propulsion.StageCount; k++)
            {
                if (!propulsion.IsJettisoned(k))
                {
                    continue;
                }

                System.Collections.Generic.List<int> indices = propulsion.Cores[k].PartIndices;
                for (int i = 0; i < indices.Count; i++)
                {
                    dropped.Add(indices[i]);
                }
            }

            var map = new int[parts.Count];
            var remaining = new System.Collections.Generic.List<PlacedPart>(parts.Count);
            for (int i = 0; i < parts.Count; i++)
            {
                if (dropped.Contains(i))
                {
                    map[i] = -1;
                    continue;
                }

                map[i] = remaining.Count;
                remaining.Add(parts[i]);
            }

            PartDefinition[] defs = BuildMath.ToPartDefinitions(remaining);
            if (defs == null)
            {
                return null;
            }

            for (int i = 0; i < defs.Length; i++)
            {
                int parent = defs[i].ParentIndex;
                defs[i].ParentIndex = parent >= 0 && parent < map.Length ? map[parent] : -1;
            }

            return defs;
        }

        // ─── Parts ──────────────────────────────────────────────────────────

        /// <summary>Engine templates (prefabs, bounds, specs) in EnginePrefabs order.</summary>
        public System.Collections.Generic.IReadOnlyList<PartCatalog.EngineTemplate> Engines => engines;

        /// <summary>Default engine (the first model; for new slots).</summary>
        public PartCatalog.EngineTemplate DefaultEngine => engines.Count > 0 ? engines[0] : null;

        /// <summary>Engine template of a preset (by EngineId; unknown — default engine).</summary>
        public PartCatalog.EngineTemplate EngineFor(PartPreset preset)
        {
            return EngineFor(preset.EngineId);
        }

        /// <summary>Engine template by Id from EngineSpecs (null — default).</summary>
        public PartCatalog.EngineTemplate EngineFor(string engineId)
        {
            if (engines.Count == 0)
            {
                return null;
            }

            if (!string.IsNullOrEmpty(engineId))
            {
                for (int i = 0; i < engines.Count; i++)
                {
                    if (engines[i].Spec != null && engines[i].Spec.Id == engineId)
                    {
                        return engines[i];
                    }
                }
            }

            return engines[0];
        }

        /// <summary>
        /// Initial preset for a part kind (the panel builds slot presets from it;
        /// the debug stack builds from it directly).
        /// </summary>
        public PartPreset DefaultPreset(PartKind kind)
        {
            switch (kind)
            {
                case PartKind.FuelTank:
                    return new PartPreset
                    {
                        Kind = kind,
                        Form = TankForm,
                        Radius = TankRadius,
                        TopRadius = TankTopRadius,
                        Height = TankHeight,
                        Load = TankLoad,
                    };
                case PartKind.Separator:
                    return new PartPreset { Kind = kind, Radius = SeparatorRadius };
                case PartKind.Fairing:
                    // Radius is the fallback (a plate on a node takes the node radius); Count — petals.
                    return new PartPreset { Kind = kind, Radius = SeparatorRadius, Count = FairingShell.DefaultPetals };
                case PartKind.Capsule:
                    // Capsule sizes are fixed by the model — the preset needs nothing.
                    return new PartPreset { Kind = kind };
                case PartKind.RcsBlock:
                    // Fixed model; the ring size is the only preset choice.
                    return new PartPreset { Kind = kind, Count = RcsBlockPlacement.DefaultCount };
                case PartKind.HullRing:
                    // Diameter and height are the slot's own preset; on another
                    // ring the diameter follows that ring and is locked. The aim
                    // sets the position. Always placed open; an empty-hand RMB on
                    // the installed ring seals it, the next one unseals it again.
                    return new PartPreset
                    {
                        Kind = kind,
                        Radius = PartCatalog.HullRingDefaultRadius,
                        Height = PartCatalog.HullRingDefaultHeight,
                        Count = 0,
                    };
                case PartKind.HullRingWindow:
                    // Same segment as the M-05, glazed: diameter and height are
                    // the slot's preset off-ring (on a ring the diameter is the
                    // host's and locked), the aim sets the position. Placed
                    // glazed; the empty-hand RMB blanks/unblanks the two windows.
                    return new PartPreset
                    {
                        Kind = kind,
                        Radius = PartCatalog.HullRingDefaultRadius,
                        Height = PartCatalog.HullRingDefaultHeight,
                        Count = 0,
                    };
                case PartKind.Shelf:
                    // The host ring supplies the wall radius; the aim supplies the
                    // angle and height. Arc and depth start at 2 m / 1 m and are
                    // adjusted with the left drag at installation. The preset has
                    // no sizes of its own.
                    return new PartPreset
                    {
                        Kind = kind,
                        Radius = PartCatalog.ShelfDefaultRadius,
                        Height = PartCatalog.ShelfThickness,
                    };
                case PartKind.Floor:
                    // The host ring supplies the bore radius; the aim supplies the
                    // hatch angle and height. The hatch radius is adjusted live.
                    return new PartPreset
                    {
                        Kind = kind,
                        Radius = PartCatalog.FloorDefaultRadius,
                        Height = PartCatalog.FloorThickness,
                    };
                case PartKind.HullCap:
                    // The host ring supplies the diameter: the lid is always the
                    // ring's size, so the preset carries only a demo radius for
                    // the card and the hotbar icon.
                    return new PartPreset
                    {
                        Kind = kind,
                        Radius = PartCatalog.HullCapDefaultRadius,
                        Height = PartCatalog.MeasureHullCap(PartCatalog.HullCapDefaultRadius).Height,
                    };
                case PartKind.Porthole:
                    // The host supplies the plate radius, the left drag the glass diameter.
                    // The preset carries only a demo radius for the card and the hotbar icon.
                    return new PartPreset
                    {
                        Kind = kind,
                        Radius = PartCatalog.PortholeDefaultRadius,
                        Height = PartCatalog.MeasurePorthole(PartCatalog.PortholeDefaultRadius).Height,
                    };
                case PartKind.Chair:
                    // Fixed model: the chair has no sizes of its own. The host
                    // ring supplies the deck; the chair keeps its global yaw.
                    return new PartPreset
                    {
                        Kind = kind,
                        Radius = PartCatalog.MeasureChair().Radius,
                        Height = PartCatalog.MeasureChair().Height,
                    };
                case PartKind.Joystick:
                    // Fixed model: small control stand, global yaw, no sizes.
                    return new PartPreset
                    {
                        Kind = kind,
                        Radius = PartCatalog.MeasureJoystick().Radius,
                        Height = PartCatalog.MeasureJoystick().Height,
                    };
                case PartKind.Ladder:
                    // The surface supplies the wall radius and the landing; the held
                    // drag supplies the length. The preset has no sizes of its own.
                    return new PartPreset
                    {
                        Kind = kind,
                        Radius = 1.5f,
                        Height = PartCatalog.LadderDefaultBelow + LadderMesh.GrabHeight,
                    };
                case PartKind.Tv:
                    // The host ring supplies the bend radius; the panel size is fixed.
                    return new PartPreset
                    {
                        Kind = kind,
                        Radius = PartCatalog.TvDefaultRadius,
                        Height = TvMesh.Height,
                    };
                default:
                    PartCatalog.EngineTemplate engine = DefaultEngine;
                    return new PartPreset
                    {
                        Kind = kind,
                        EngineId = engine != null && engine.Spec != null ? engine.Spec.Id : null,
                    };
            }
        }

        /// <summary>Slot preset metrics: the form and sizes of this very slot.</summary>
        public PartMetrics MetricsFor(PartPreset preset)
        {
            if (preset.Kind == PartKind.FuelTank)
            {
                return PartCatalog.Measure(
                    preset.Kind, preset.Form, preset.Radius, preset.TopRadius, preset.Height,
                    preset.Load, EngineFor(preset));
            }

            if (preset.Kind == PartKind.Engine || preset.Kind == PartKind.Capsule
                || preset.Kind == PartKind.RcsBlock)
            {
                // Sizes come from the model template; preset fields are irrelevant.
                return PartCatalog.Measure(preset.Kind, 0f, 0f, EngineFor(preset));
            }

            if (PartCatalog.IsHullRing(preset.Kind))
            {
                // Diameter and height are the preset's; the aim only positions the
                // ring. The state depends on the empty-hand RMB.
                return PartCatalog.MeasureHullRingKind(
                    preset.Kind, preset.Radius, preset.Height, false);
            }

            if (preset.Kind == PartKind.Shelf)
            {
                // The shelf takes its radius from the aimed ring. Until it is
                // aimed, the card/preview shows the default demo sector.
                return PartCatalog.MeasureShelf(
                    PartCatalog.ShelfDefaultRadius, PartCatalog.ShelfDefaultArc,
                    PartCatalog.ShelfDefaultDepth);
            }

            if (preset.Kind == PartKind.Floor)
            {
                // The floor takes its radius from the aimed ring. Until it is
                // aimed, the card/preview shows the default full disc.
                return PartCatalog.MeasureFloor(
                    PartCatalog.FloorDefaultRadius, PartCatalog.FloorDefaultHole);
            }

            if (preset.Kind == PartKind.HullCap)
            {
                // The lid takes its radius from the aimed ring; until then the
                // card/preview shows the default Ø 3 m lid.
                return PartCatalog.MeasureHullCap(PartCatalog.HullCapDefaultRadius);
            }

            if (preset.Kind == PartKind.Porthole)
            {
                // Plate and glass come from the aimed ring; until then the card shows the default.
                return PartCatalog.MeasurePorthole(PartCatalog.PortholeDefaultRadius);
            }

            if (preset.Kind == PartKind.Chair)
            {
                return PartCatalog.MeasureChair();
            }

            if (preset.Kind == PartKind.Joystick)
            {
                return PartCatalog.MeasureJoystick();
            }

            if (preset.Kind == PartKind.Ladder)
            {
                // The wall supplies the radius and the drag the length; a picked
                // ladder keeps the length it had in the draft.
                float length = preset.Height > LadderMesh.GrabHeight + (LadderMesh.MinBelow * 0.5f)
                    ? preset.Height
                    : PartCatalog.LadderDefaultBelow + LadderMesh.GrabHeight;
                return PartCatalog.MeasureLadder(
                    Mathf.Max(LadderMesh.MinBelow, length - LadderMesh.GrabHeight),
                    LadderMesh.GrabHeight,
                    Mathf.Max(LadderMesh.MinWallRadius, preset.Radius), LadderMount.Exterior);
            }

            if (preset.Kind == PartKind.Tv)
            {
                return PartCatalog.MeasureTv(preset.Radius > 0.2f
                    ? preset.Radius : PartCatalog.TvDefaultRadius);
            }

            return PartCatalog.Measure(preset.Kind, preset.Radius, 0f, DefaultEngine);
        }

        /// <summary>Metrics of a part kind with initial sizes (debug stack).</summary>
        public PartMetrics MetricsFor(PartKind kind)
        {
            return MetricsFor(DefaultPreset(kind));
        }

        /// <summary>
        /// Place a part into the draft (visual + record). parentIndex −1 — root.
        /// engineTemplate — the part's engine model (for PartKind.Engine; null — default).
        /// rotation — part frame in the ship frame (radial parts); radial — mounted on
        /// a host's side (no stack node); group — parts placed together (RCS ring).
        /// </summary>
        public PlacedPart AddPart(
            PartKind kind, PartMetrics metrics, Vector3 pivot, int parentIndex, bool parentOnTop,
            PartCatalog.EngineTemplate engineTemplate = null,
            Quaternion rotation = default, bool radial = false, int group = 0,
            bool hullRingSealed = false,
            float hullRingWindowShare = PartCatalog.HullRingWindowShareDefault,
            float shelfArc = 0f, float shelfDepth = 0f, float shelfAngle = 0f,
            float floorHole = 0f, float floorAngle = 0f, int ladderMode = 0,
            int tvMode = 0)
        {
            PartCatalog.EngineTemplate visualEngine = kind == PartKind.Engine
                ? (engineTemplate != null ? engineTemplate : DefaultEngine)
                : null;

            if (rotation.w == 0f && rotation.x == 0f && rotation.y == 0f && rotation.z == 0f)
            {
                rotation = Quaternion.identity;
            }

            if (kind == PartKind.Shelf)
            {
                // The shelf's local +X is the centre of the arc: the whole sector
                // is baked around it, and this rotation aims that centre at the
                // player's chosen wall spot.
                rotation = Quaternion.Euler(0f,
                    PartCatalog.InteriorYawDegrees(kind, shelfAngle, 0f), 0f);
                shelfArc = Mathf.Clamp(shelfArc, PartCatalog.ShelfMinArc,
                    PartCatalog.ShelfMaxArc(metrics.Radius));
                shelfDepth = Mathf.Clamp(shelfDepth, PartCatalog.ShelfMinDepth(metrics.Radius),
                    PartCatalog.ShelfMaxDepth(metrics.Radius));
            }
            else if (kind == PartKind.Floor)
            {
                // The floor's local +X is the keyhole: the disc itself is rotation
                // symmetric, so the left drag turns the whole part. The mesh
                // is rebuilt only when the hatch radius changes.
                if (floorHole <= 0f)
                {
                    floorHole = PartCatalog.FloorDefaultHole;
                }

                floorHole = PartCatalog.ClampFloorHole(metrics.Radius, floorHole);
                rotation = Quaternion.Euler(0f,
                    PartCatalog.InteriorYawDegrees(kind, floorAngle, 0f), 0f);
            }
            else if (kind == PartKind.Porthole)
            {
                // floorHole is the glass radius, floorAngle is the cone angle (degrees). Clamp
                // both for the actual host and re-measure: mass and height follow them.
                PartKind hostKind = parentIndex >= 0 && parentIndex < parts.Count
                    ? parts[parentIndex].Kind
                    : PartKind.HullRing;
                floorHole = PartCatalog.ClampPortholeGlass(metrics.Radius, floorHole, hostKind);
                floorAngle = PartCatalog.ClampPortholeBezel(floorAngle);
                metrics = PartCatalog.MeasurePorthole(metrics.Radius, floorHole, hostKind, floorAngle);
            }

            var part = new PlacedPart
            {
                Kind = kind,
                Form = kind == PartKind.FuelTank ? TankForm : TankForm.Cylinder,
                SizeA = metrics.Radius,
                SizeB = metrics.Height,
                SizeTop = metrics.TopRadius,
                Metrics = metrics,
                Pivot = pivot,
                ParentIndex = parentIndex,
                ParentOnTop = parentOnTop,
                Rotation = rotation,
                Radial = radial,
                Group = group,
                PhysicsCenterLocal = kind == PartKind.Floor
                    ? new Vector3(
                        PartCatalog.FloorMeshCenterRadius(metrics.Radius, floorHole), 0f, 0f)
                    : kind == PartKind.Shelf
                        ? new Vector3(
                            PartCatalog.ShelfMeshCenterRadius(metrics.Radius, shelfDepth, shelfArc), 0f, 0f)
                        : kind == PartKind.Chair
                            ? Vector3.zero          // pedestal on the pivot, not a hull saddle
                            : kind == PartKind.Joystick
                                ? Vector3.zero      // base centre on the pivot, not a hull saddle
                            : kind == PartKind.Ladder
                                // The frame's mass centre sits between the wall line and the rails.
                                ? new Vector3(0f, 0f, LadderMesh.Standoff * 0.5f)
                                : kind == PartKind.Tv
                                    // The panel hugs the ring wall: mass at the housing mid-thickness.
                                    ? new Vector3(
                                        PartCatalog.TvMeshCenterRadius(metrics.Radius), 0f, 0f)
                                    : radial
                                        ? new Vector3(0f, 0f, RcsBlockPlacement.BodyCenterOutward)
                                        : Vector3.zero,
                EngineSpec = visualEngine != null ? visualEngine.Spec : null,
                Sealed = PartCatalog.IsHullRing(kind) && hullRingSealed,
                WindowShare = kind == PartKind.HullRingWindow ? hullRingWindowShare : 0f,
                ShelfArc = kind == PartKind.Shelf ? shelfArc : 0f,
                ShelfDepth = kind == PartKind.Shelf ? shelfDepth : 0f,
                ShelfAngle = kind == PartKind.Shelf ? shelfAngle : 0f,
                FloorHole = kind == PartKind.Floor || kind == PartKind.Porthole ? floorHole : 0f,
                FloorAngle = kind == PartKind.Floor || kind == PartKind.Porthole ? floorAngle : 0f,
                LadderMode = kind == PartKind.Ladder ? Mathf.Clamp(ladderMode, 0, 2) : 0,
                TvMode = kind == PartKind.Tv ? Mathf.Clamp(tvMode, 0, 1) : 0,
            };

            part.Visual = PartCatalog.CreateVisual(
                kind, metrics, visualEngine, TankSideMaterial, TankCapMaterial, SeparatorMaterial,
                ShipTransform, hullRingSealed: part.Sealed, hullRingWindowShare: part.WindowShare,
                shelfArc: part.ShelfArc, shelfDepth: part.ShelfDepth, floorHole: part.FloorHole,
                ladderMode: part.LadderMode, portholeBezelDegrees: part.FloorAngle);

            // A placed television gets its runtime screen stack: the ship data
            // tablet + navigation station + the shared InteractiveScreen.
            // Ghosts, icons and previews have withCollider=false and never
            // reach this code path (AddPart is the placed-part entry point).
            if (kind == PartKind.Tv && part.Visual != null && part.Visual.Root != null
                && Application.isPlaying)
            {
                ProceduralTv tv = part.Visual.Root.GetComponent<ProceduralTv>();
                TvScreenController controller = part.Visual.Root.AddComponent<TvScreenController>();
                controller.Initialize(tv, part.TvMode);
            }

            // A placed operator chair is sittable furniture: its CockpitSeat
            // (eye anchor + a clear stand-up spot on the deck) is assembled at
            // runtime like the TV stack. Ghosts, icons and previews stay plain
            // models (AddPart is the placed-part entry point).
            if (kind == PartKind.Chair && part.Visual != null && part.Visual.Root != null
                && Application.isPlaying)
            {
                ConfigureChairSeat(part, parentIndex);
            }

            // A placed joystick is a live control: JoystickLever drives its lever
            // animation, physical RMB drag, the seated Alt key-binding UI and the
            // attitude commands. Ghosts, icons and previews stay plain models.
            if (kind == PartKind.Joystick && part.Visual != null && part.Visual.Root != null
                && Application.isPlaying)
            {
                ConfigureJoystick(part);
            }

            // The lid was built for the plain M-05 wall; on a glazed M-05W the
            // spigot and the ceiling liner follow the 10 mm thicker wall.
            if (PartCatalog.IsCap(kind) && parentIndex >= 0 && parentIndex < parts.Count
                && part.Visual != null && part.Visual.Root != null
                && PartCatalog.IsHullRing(parts[parentIndex].Kind))
            {
                ProceduralHullCap cap = part.Visual.Root.GetComponent<ProceduralHullCap>();
                if (cap != null)
                {
                    cap.BoreRadius = Mathf.Max(0.05f, metrics.Radius
                        - PartCatalog.HullRingWallThickness(parts[parentIndex].Kind));
                    cap.Rebuild();
                }

                ProceduralPorthole porthole = part.Visual.Root.GetComponent<ProceduralPorthole>();
                if (porthole != null)
                {
                    porthole.BoreRadius = Mathf.Max(0.05f, metrics.Radius
                        - PartCatalog.HullRingWallThickness(parts[parentIndex].Kind));
                    porthole.Rebuild();
                }

                // An auto fitting (HullCaps = Always) on that ring is now redundant
                // and would z-fight with the part: remove it and re-capture the ring's
                // renderer list.
                PlacedPart host = parts[parentIndex];
                if (host.Visual != null && host.Visual.Root != null)
                {
                    ProceduralHullRing hostRing = host.Visual.Root.GetComponent<ProceduralHullRing>();
                    if (hostRing != null && ProceduralHullCap.Unmount(hostRing))
                    {
                        RecaptureHullRingRenderers(host);
                    }
                }
            }

            parts.Add(part);

            if (parentIndex >= 0 && parentIndex < parts.Count - 1)
            {
                PlacedPart parent = parts[parentIndex];
                if (radial)
                {
                    // A side-mounted part is no stack node: nothing snaps to it and
                    // it does not take the host's top/bottom node.
                    part.TopOccupied = true;
                    part.BottomOccupied = true;
                }
                else if (parentOnTop)
                {
                    parent.TopOccupied = true;
                    part.BottomOccupied = true;
                }
                else
                {
                    parent.BottomOccupied = true;
                    part.TopOccupied = true;
                }
            }

            RefreshVisualLocals();
            RefreshHullRingJoins();
            return part;
        }

        /// <summary>Remove the last placed part (Ctrl+Z); an RCS ring goes as a whole.</summary>
        public void RemoveLast()
        {
            if (hullRingDrag != null || shelfDrag != null || floorDrag != null
                || hullRingGlassDrag != null || stackShapeDrag != null || rotateDrag != null)
            {
                // Ctrl+Z during a shape drag cancels the drag, not a part.
                CancelPartDrag();
                return;
            }

            if (ladderAim != null)
            {
                // Ctrl+Z during the ladder drag cancels the drag, not the ladder.
                CancelLadderAim();
                return;
            }

            if (parts.Count == 0)
            {
                return;
            }

            // While a fairing shell is being built, undo removes its last section first.
            if (FairingUndo())
            {
                return;
            }

            int group = parts[parts.Count - 1].Group;
            if (group != 0)
            {
                while (parts.Count > 0 && parts[parts.Count - 1].Group == group)
                {
                    RemoveAt(parts.Count - 1);
                }

                return;
            }

            RemoveAt(parts.Count - 1);
        }

        /// <summary>
        /// Remove a part by index (Alt+RMB on the aim). Children of the removed
        /// part stay in place and become roots (the snap to the removed parent is
        /// lost — in build mode it is simply a free-standing part); parent indices
        /// are shifted.
        /// </summary>
        public void RemoveAt(int index)
        {
            if (index < 0 || index >= parts.Count)
            {
                return;
            }

            PlacedPart part = parts[index];

            // A ladder hangs on its host (ring, tank, deck): it goes with it.
            for (int i = parts.Count - 1; i >= 0; i--)
            {
                if (i != index && parts[i].Kind == PartKind.Ladder && parts[i].ParentIndex == index)
                {
                    RemoveAt(i);
                    if (i < index)
                    {
                        index--;
                    }
                }
            }

            index = parts.IndexOf(part);
            if (index < 0)
            {
                return;
            }

            // Interior shelves, floors and the top lid belong to their ring:
            // removing the ring removes them too. Removing the ring alone would
            // leave a floating ledge, a sealed deck or a lid in the air.
            if (PartCatalog.IsHullRing(part.Kind))
            {
                for (int i = parts.Count - 1; i >= 0; i--)
                {
                    if (i != index && parts[i].ParentIndex == index
                        && (parts[i].Kind == PartKind.Shelf || parts[i].Kind == PartKind.Floor
                            || parts[i].Kind == PartKind.HullCap || parts[i].Kind == PartKind.Porthole
                            || parts[i].Kind == PartKind.Chair
                            || parts[i].Kind == PartKind.Tv || parts[i].Kind == PartKind.Joystick))
                    {
                        RemoveAt(i);
                        if (i < index)
                        {
                            index--;
                        }
                    }
                }

                if (index < 0 || index >= parts.Count || parts[index] != part)
                {
                    index = parts.IndexOf(part);
                    if (index < 0)
                    {
                        return;
                    }
                }
            }

            if ((shelfDrag != null && shelfDrag.HostIndex == index)
                || (floorDrag != null && floorDrag.HostIndex == index)
                || (hullRingDrag != null && hullRingDrag.HostIndex == index)
                || (hullRingGlassDrag != null && hullRingGlassDrag.Index == index))
            {
                CancelPartDrag();
            }

            for (int i = 0; i < parts.Count; i++)
            {
                if (i == index || parts[i].ParentIndex != index)
                {
                    continue;
                }

                // Child of the removed part: unbind its node from the parent.
                PlacedPart child = parts[i];
                if (child.ParentOnTop)
                {
                    child.BottomOccupied = false;
                }
                else
                {
                    child.TopOccupied = false;
                }

                child.ParentIndex = -1;
                child.ParentOnTop = false;
                parts[i] = child;
            }

            // A radial part (shelf, floor, RCS block) is not a stack node: it marked
            // its own nodes occupied, but it never took the host's top/bottom node.
            // Clearing the host here would free a node that another stack part owns.
            if (!part.Radial && part.ParentIndex >= 0 && part.ParentIndex < parts.Count)
            {
                PlacedPart parent = parts[part.ParentIndex];
                if (part.BottomOccupied)
                {
                    parent.TopOccupied = false;
                }

                if (part.TopOccupied)
                {
                    parent.BottomOccupied = false;
                }
            }

            // A player seated in this part (a chair) must stand up BEFORE its
            // visual — and the seat anchor — is destroyed.
            StandUpIfSeatedIn(part);
            if (part.Visual != null)
            {
                Destroy(part.Visual.Root);
            }

            parts.RemoveAt(index);
            for (int i = 0; i < parts.Count; i++)
            {
                if (parts[i].ParentIndex > index)
                {
                    parts[i].ParentIndex--;
                }
            }

            FairingOnPartRemoved(index);
            ClearDeleteHighlight();
            ClearSelection();
            RefreshVisualLocals();
            RefreshHullRingJoins();
        }

        /// <summary>Remove every part of a "placed together" group (an RCS ring).</summary>
        public void RemoveGroup(int group)
        {
            if (group == 0)
            {
                return;
            }

            for (int i = parts.Count - 1; i >= 0; i--)
            {
                if (parts[i].Group == group)
                {
                    RemoveAt(i);
                }
            }
        }

        /// <summary>
        /// Highlight one draft part (the inventory's vessel list). Clicking the
        /// same part again clears it.
        /// </summary>
        public void SelectPart(int index)
        {
            if (index < 0 || index >= parts.Count)
            {
                ClearSelection();
                return;
            }

            if (index == selectedIndex)
            {
                ClearSelection();
                return;
            }

            ClearSelection();
            selectedIndex = index;
            selectedVisual = parts[index].Visual;
            if (selectedVisual != null && selectedVisual != deleteHighlighted)
            {
                selectedVisual.SetMaterial(selectMaterial);
            }
        }

        public void ClearSelection()
        {
            if (selectedVisual != null && selectedVisual != deleteHighlighted)
            {
                selectedVisual.RestoreNatural();
            }

            selectedVisual = null;
            selectedIndex = -1;
        }

        /// <summary>
        /// The part under the reticle centre (middle mouse: take its preset into
        /// the hand). Shells of installed fairings count as their fairing part.
        /// </summary>
        public bool TryGetAimedPart(out PlacedPart part, out string displayName)
        {
            part = null;
            displayName = null;
            if (UiOpen || PhysicsOn || Zone == null || !Zone.Ready)
            {
                return false;
            }

            Camera camera = Camera.main;
            if (camera == null)
            {
                return false;
            }

            Vector3 rayOrigin = Zone.RenderToSite(camera.transform.position);
            Vector3 rayDirection = Zone.transform.InverseTransformDirection(camera.transform.forward);
            pickDirections[0] = rayDirection;
            if (aimVotes.Length < parts.Count)
            {
                aimVotes = new int[Mathf.Max(16, parts.Count)];
            }

            int index = -1;
            if (BuildMath.TryRaycastParts(
                    parts, rayOrigin, pickDirections, aimVotes,
                    BuildMath.SnapReach, out int hitIndex, out _))
            {
                index = hitIndex;
            }
            else if (TryRaycastFairingShells(rayOrigin, rayDirection, out int shellIndex, out _))
            {
                index = shellIndex;
            }

            if (index < 0 || index >= parts.Count)
            {
                return false;
            }

            part = parts[index];
            displayName = PartCatalog.DisplayName(part.Kind, part.EngineSpec);
            return true;
        }

        /// <summary>Remove all draft parts (developer button in the inventory).</summary>
        public void ClearAll()
        {
            ClearDeleteHighlight();
            ClearSelection();
            feedback.Hide();
            for (int i = 0; i < parts.Count; i++)
            {
                StandUpIfSeatedIn(parts[i]);
                if (parts[i].Visual != null)
                {
                    Destroy(parts[i].Visual.Root);
                }
            }

            parts.Clear();
            fairingBuild = null;
            HideFairingSectionGhost();
            rcsPlacedAim = false;
            rcsAimValid = false;
            CancelPartDrag();
            CancelLadderAim();
        }

        /// <summary>
        /// Raise/lower the whole draft along the site zenith (m) — a debug lift
        /// for testing physics fall. The player does this by placing parts in the air.
        /// </summary>
        public void ShiftVessel(float upMeters)
        {
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                p.Pivot = p.Pivot + new Vector3(0f, upMeters, 0f);
            }

            RefreshVisualLocals();
        }

        /// <summary>
        /// Build mode (enabled = true): visual colliders take part in everything. Flight
        /// (enabled = false): they are excluded from PhysX CONTACTS only (excludeLayers is a
        /// contact filter, see CheckCapsuleQueries) so they do not fight the proxy bodies, but
        /// they stay enabled and are the ONLY player support (VesselSupport) both inside and
        /// outside the contact zone: the visual mirror moves in the player's frame, while the
        /// PhysX proxy bodies advance a frame ahead of it in Update. The Collider.enabled flag
        /// is not touched: the model manages its own (the open Orion door is disabled on
        /// purpose and must stay so).
        /// </summary>
        private void SetPartColliders(bool enabled)
        {
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart part = parts[i];
                if (part.Visual == null || part.Visual.Root == null)
                {
                    continue;
                }

                // All part colliders, including the MODEL's own ones (the Orion capsule
                // has dozens: shell, cabin floor, open door) — excluded from contacts
                // in flight, never switched off.
                Collider[] colliders = part.Visual.Root.GetComponentsInChildren<Collider>(true);
                for (int c = 0; c < colliders.Length; c++)
                {
                    colliders[c].excludeLayers = enabled ? 0 : ~0;
                }

                // Fairing petals: no colliders in build mode (the player walks through), solid in physics.
                ProceduralFairing fairing = part.Visual.Root.GetComponent<ProceduralFairing>();
                if (fairing != null)
                {
                    fairing.SetSolid(!enabled);
                }
            }
        }

        /// <summary>Local visual poses: pivot minus the assembly bottom (site axes).</summary>
        private void RefreshVisualLocals()
        {
            if (ShipTransform == null)
            {
                return;
            }

            Vector3 bottom = parts.Count > 0 ? BuildMath.VesselBottom(parts) : Zone.VesselSpawnLocal;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart part = parts[i];
                if (part.Visual != null)
                {
                    part.Visual.Root.transform.localPosition = part.Pivot - bottom;
                    part.Visual.Root.transform.localRotation = part.Rotation;
                }
            }
        }

        // ─── Ghost and placement ────────────────────────────────────────────

        /// <summary>
        /// The player is close enough to the build site for a meaningful ghost.
        /// Measured to the VESSEL first: the pad object's transform is not the pad's
        /// top surface (at spawn its origin is already ~200 m from the eye, which made
        /// a tighter radius hide the ghost and the delete aim at the pad itself).
        /// </summary>
        private bool IsNearBuildSite(float meters)
        {
            Camera camera = Camera.main;
            if (camera == null)
            {
                return false;
            }

            Vector3 eye = camera.transform.position;
            if (ShipTransform != null && Vector3.Distance(ShipTransform.position, eye) <= meters)
            {
                return true;
            }

            return Zone != null && Vector3.Distance(Zone.transform.position, eye) <= meters;
        }

        private void UpdatePlacement()
        {
            if (UiOpen)
            {
                HideGhost();
                return;
            }

            if (SelectedPreset.Kind != PartKind.Shelf)
            {
                HideShelfGhost();
            }

            if (SelectedPreset.Kind != PartKind.Floor)
            {
                HideFloorGhost();
            }

            if (SelectedPreset.Kind != PartKind.Ladder)
            {
                HideLadderGhost();
            }

            if (!HasSelection)
            {
                // Empty hand: RMB on a fairing still continues it.
                UpdateEmptyHand();
                return;
            }

            if (SelectedPreset.Kind == PartKind.RcsBlock)
            {
                UpdateRcsPlacement();
                return;
            }

            if (SelectedPreset.Kind == PartKind.Fairing)
            {
                UpdateFairingPlacement();
                return;
            }

            if (SelectedPreset.Kind == PartKind.Shelf)
            {
                UpdateShelfPlacement();
                return;
            }

            if (SelectedPreset.Kind == PartKind.Floor)
            {
                UpdateFloorPlacement();
                return;
            }

            if (SelectedPreset.Kind == PartKind.Chair)
            {
                UpdateChairPlacement();
                return;
            }

            if (SelectedPreset.Kind == PartKind.Joystick)
            {
                UpdateJoystickPlacement();
                return;
            }

            if (SelectedPreset.Kind == PartKind.Ladder)
            {
                UpdateLadderPlacement();
                return;
            }

            if (SelectedPreset.Kind == PartKind.Tv)
            {
                UpdateTvPlacement();
                return;
            }

            if (PartCatalog.IsHullRing(SelectedPreset.Kind))
            {
                UpdateHullRingPlacement();
                return;
            }

            PartMetrics metrics = MetricsForInHand();
            Quaternion partRotation = InHandRotation();
            Quaternion placeRotation = partRotation;
            PartCatalog.EngineTemplate selectedEngine = SelectedPreset.Kind == PartKind.Engine
                ? EngineFor(SelectedPreset)
                : null;

            Camera camera = Camera.main;
            if (camera == null)
            {
                HideGhost();
                return;
            }

            // Camera ray: in site axes — for node snapping, in render space — for
            // physics rays (colliders live in render space). The aim cone uses the
            // same camera FOV that draws the ring: nodes are caught exactly under
            // the ring, not "somewhere near the ray".
            Vector3 rayOrigin = Zone.RenderToSite(camera.transform.position);
            Vector3 rayDirection = Zone.transform.InverseTransformDirection(camera.transform.forward);
            float coneTangent = AimCone.Tangent(camera);

            bool hasSnap = false;
            BuildMath.SnapHit snap = default;
            float inHandGlass = 0f;
            float inHandBezel = 0f;
            if (PartCatalog.IsCap(SelectedPreset.Kind))
            {
                // A lid is a universal cap: aim anywhere at the top of the stack.
                // The generous top aim catches a wide ring's opening (the strict
                // node cone needs the crosshair on the axis point in empty air);
                // the ring/tank below then dictates the lid's diameter and its
                // axis dictates the lid's pose.
                hasSnap = BuildMath.TryFindTopNodeAim(
                        parts, rayOrigin, rayDirection, HullCapAimScale, partRotation, out snap)
                    || (BuildMath.TryFindSnap(parts, metrics, partRotation, rayOrigin, rayDirection,
                            coneTangent, out snap)
                        && snap.OnTop);
                if (hasSnap)
                {
                    float topRadius = Mathf.Max(0.05f, parts[snap.PartIndex].Metrics.TopRadius);
                    if (SelectedPreset.Kind == PartKind.Porthole)
                    {
                        // Left drag sets the glass (stackPendingRadius, ←/→) and the cone angle
                        // (stackPendingAngle, ↑/↓); the glass is clamped to what this top can carry.
                        PartKind hostKind = parts[snap.PartIndex].Kind;
                        inHandGlass = PartCatalog.ClampPortholeGlass(
                            topRadius, stackPendingRadius, hostKind);
                        inHandBezel = PartCatalog.ClampPortholeBezel(stackPendingAngle);
                        metrics = PartCatalog.MeasurePorthole(topRadius, inHandGlass, hostKind, inHandBezel);
                    }
                    else
                    {
                        metrics = PartCatalog.MeasureHullCap(topRadius);
                    }
                }
            }
            else
            {
                hasSnap = BuildMath.TryFindSnap(
                    parts, metrics, partRotation, rayOrigin, rayDirection, coneTangent, out snap);
            }

            if (hasSnap)
            {
                placeRotation = snap.Rotation;
            }

            // Shift — fit the contacting diameter to the node. This is the
            // difference between "a tank of roughly the right size hovering over
            // a stage" and a real joint: the player does not have to translate
            // meters into a diameter by hand.
            bool fitted = false;
            if (hasSnap && CanFitToNode(SelectedPreset.Kind) && PlayerInput.ShiftHeld())
            {
                metrics = FitMetricsToNode(SelectedPreset, metrics, snap);
                fitted = true;
            }

            Vector3 pivot;
            bool valid;
            string reason = null;

            float localMinY = BuildMath.RotatedLocalMinY(metrics, partRotation);
            float localMaxY = BuildMath.RotatedLocalMaxY(metrics, partRotation);

            if (hasSnap)
            {
                pivot = snap.Pivot;
                valid = CheckPlacement(pivot, metrics, snap.PartIndex, SelectedPreset.Kind, placeRotation, out reason);
            }
            else if (TryRayToSurface(camera, out Vector3 hitPoint, out bool onPad))
            {
                // Free placement is on the 0.1 m lattice: X/Z jump between cells,
                // Y stays exactly on the surface the ray hit (a tilted part rests
                // on its side: its lowest rotated point touches the slab). The
                // part's visual centre sits over the aimed cell so rotation stays
                // under the crosshair and never swings sideways.
                Vector3 cell = BuildGrid.SnapXZ(hitPoint);
                pivot = FreePlacementPivot(metrics, partRotation, cell.x, cell.z, hitPoint.y);
                valid = onPad && CheckPlacement(pivot, metrics, -1, SelectedPreset.Kind, partRotation, out reason);
                if (!onPad)
                {
                    reason = "нужна верхняя площадка";
                }

                // Second pass: the point is in free space but maybe a couple of
                // centimetres above a part node — snap face to face in any rotation.
                if (onPad
                    && BuildMath.TryFindProximitySnap(parts, metrics, partRotation, pivot, out BuildMath.SnapHit near))
                {
                    snap = near;
                    hasSnap = true;
                    placeRotation = near.Rotation;
                    if (CanFitToNode(SelectedPreset.Kind) && PlayerInput.ShiftHeld())
                    {
                        metrics = FitMetricsToNode(SelectedPreset, metrics, near);
                        fitted = true;
                    }

                    pivot = near.Pivot;
                    valid = CheckPlacement(pivot, metrics, near.PartIndex, SelectedPreset.Kind, placeRotation, out reason);
                }
            }
            else
            {
                // The ray hit nothing: fallback point in the air in front of the player.
                // X/Z snap to the site lattice, Y to whole 0.1 m cells above the pad,
                // so a free build moves in the same steps as everything else.
                Vector3 air = BuildGrid.SnapXZ(rayOrigin + (rayDirection * BuildMath.AirFallbackDistance));
                float padTop = Zone.PadTopYAt(new Vector2(air.x, air.z));
                air.y = BuildGrid.SnapFrom(padTop, air.y);
                pivot = FreePlacementPivot(metrics, partRotation, air.x, air.z, air.y);
                bool above = (pivot.y + localMinY) >= (padTop - 0.05f);
                bool notTooHigh = (pivot.y + localMaxY) - padTop <= MaxBuildHeight;
                valid = above && notTooHigh && CheckPlacement(pivot, metrics, -1, SelectedPreset.Kind, partRotation, out reason);
                if (!above)
                {
                    reason = "ниже площадки";
                }
                else if (!notTooHigh)
                {
                    reason = "выше предела стройки";
                }

                if (valid
                    && BuildMath.TryFindProximitySnap(parts, metrics, partRotation, pivot, out BuildMath.SnapHit near))
                {
                    snap = near;
                    hasSnap = true;
                    placeRotation = near.Rotation;
                    if (CanFitToNode(SelectedPreset.Kind) && PlayerInput.ShiftHeld())
                    {
                        metrics = FitMetricsToNode(SelectedPreset, metrics, near);
                        fitted = true;
                    }

                    pivot = near.Pivot;
                    valid = CheckPlacement(pivot, metrics, near.PartIndex, SelectedPreset.Kind, placeRotation, out reason);
                }
            }

            lastPortholeGlass = inHandGlass;
            lastPortholeBezel = inHandBezel;
            EnsureGhost(SelectedPreset.Kind, metrics, selectedEngine, false, inHandGlass, inHandBezel);
            if (ghost == null)
            {
                HideGhost();
                return;
            }

            // A NEW connection jumps straight to the socket: sliding to a node
            // while the player is already clicking would show the part somewhere
            // it would not land. Free-aim movement still glides.
            bool snapChanged = hasSnap
                && (!lastSnapFound || lastSnap.PartIndex != snap.PartIndex || lastSnap.OnTop != snap.OnTop);

            lastPivot = pivot;
            lastSnap = snap;
            lastSnapFound = hasSnap;
            lastMetrics = metrics;
            lastRotation = placeRotation;
            ghostVisible = true;
            ghostValid = valid;

            // The ghost rotates about its visual centre: ghostDisplayPosition is
            // that centre's anchor (crosshair cell / node), not the bottom pivot.
            // During rotation the horizontal anchor is locked exactly under the
            // reticle; only the height glides when a pitch commit changes the
            // resting pose. Ordinary aim movement keeps its short glide.
            Vector3 centerLocal = RotationCenterLocal(metrics);
            Vector3 anchor = pivot + (placeRotation * centerLocal);
            bool rotationMoving = rotateDrag != null || !RotationVisualSettled();
            if (!ghostDisplayInit || snapChanged || (anchor - ghostDisplayPosition).sqrMagnitude > 25f)
            {
                ghostDisplayPosition = anchor;
                ghostDisplayInit = true;
            }
            else
            {
                float blend = 1f - Mathf.Exp(-26f * Time.unscaledDeltaTime);
                if (rotationMoving)
                {
                    ghostDisplayPosition.x = anchor.x;
                    ghostDisplayPosition.z = anchor.z;
                    ghostDisplayPosition.y = Mathf.Lerp(ghostDisplayPosition.y, anchor.y, blend);
                }
                else
                {
                    ghostDisplayPosition = Vector3.Lerp(ghostDisplayPosition, anchor, blend);
                }
            }

            Quaternion visualRotation = GhostVisualRotation(hasSnap, snap);
            ghost.Root.SetActive(true);
            ghost.Root.transform.localPosition = ghostDisplayPosition - (visualRotation * centerLocal);
            ghost.Root.transform.localRotation = visualRotation;
            ghost.SetMaterial(valid ? ghostMaterial : invalidMaterial);

            UpdateAim(metrics, selectedEngine, hasSnap, snap, fitted, valid, reason);
            UpdatePlacementFeedback(metrics, pivot, placeRotation, hasSnap, snap, valid);
        }

        /// <summary>Kinds whose contacting diameter can be fitted to the node (Shift).</summary>
        private static bool CanFitToNode(PartKind kind)
        {
            return kind == PartKind.FuelTank || kind == PartKind.Separator;
        }

        /// <summary>
        /// Metrics with the contacting end resized to the partner's node radius.
        /// A cylinder grows/shrinks as a whole; a cone keeps its free end and
        /// only the end that touches the node follows it.
        /// </summary>
        private PartMetrics FitMetricsToNode(PartPreset preset, PartMetrics metrics, BuildMath.SnapHit snap)
        {
            float nodeRadius = NodeRadius(snap);
            if (nodeRadius <= 0.01f)
            {
                return metrics;
            }

            if (preset.Kind == PartKind.Separator)
            {
                // The separator is a disc: both faces are the joint.
                return PartCatalog.Measure(
                    PartKind.Separator, TankForm.Cylinder, nodeRadius, nodeRadius, 0f, null);
            }

            if (preset.Kind != PartKind.FuelTank)
            {
                return metrics;
            }

            float bottom = metrics.Radius;
            float top = metrics.TopRadius;
            if (snap.OnTop)
            {
                bottom = nodeRadius;
            }
            else if (preset.Form == TankForm.Cone)
            {
                top = nodeRadius;
            }
            else
            {
                bottom = nodeRadius;
                top = nodeRadius;
            }

            return PartCatalog.Measure(
                PartKind.FuelTank, preset.Form, bottom, top, metrics.Height,
                preset.Load, EngineFor(preset));
        }

        /// <summary>Radius of the node the snap takes (the partner's contacting face).</summary>
        private float NodeRadius(BuildMath.SnapHit snap)
        {
            if (snap.PartIndex < 0 || snap.PartIndex >= parts.Count)
            {
                return 0f;
            }

            PartMetrics partner = parts[snap.PartIndex].Metrics;
            return snap.OnTop ? partner.TopRadius : partner.Radius;
        }

        private void UpdateAim(
            PartMetrics metrics, PartCatalog.EngineTemplate engine,
            bool hasSnap, BuildMath.SnapHit snap, bool fitted, bool valid, string reason)
        {
            aim.Visible = true;
            aim.Valid = valid;
            aim.Connected = hasSnap;
            aim.Fitted = fitted;
            aim.CanFit = CanFitToNode(SelectedPreset.Kind);
            aim.Name = PartCatalog.DisplayName(
                SelectedPreset.Kind, engine != null ? engine.Spec : null);

            if (hasSnap)
            {
                PlacedPart partner = parts[snap.PartIndex];
                aim.TargetName = PartCatalog.DisplayName(partner.Kind, partner.EngineSpec);
                aim.NodeDiameter = NodeRadius(snap) * 2f;
                aim.Diameter = (snap.OnTop ? metrics.Radius : metrics.TopRadius) * 2f;
            }
            else
            {
                aim.TargetName = null;
                aim.NodeDiameter = 0f;
                aim.Diameter = metrics.Radius * 2f;
            }

            aim.Reason = valid ? null : (reason ?? "здесь нельзя поставить");
        }

        /// <summary>Socket collar on the target node, or a footprint ring on the slab.</summary>
        private void UpdatePlacementFeedback(
            PartMetrics metrics, Vector3 pivot, Quaternion rotation,
            bool hasSnap, BuildMath.SnapHit snap, bool valid)
        {
            if (Zone == null)
            {
                return;
            }

            feedback.Ensure(Zone.transform);
            float now = Time.unscaledTime;

            if (hasSnap && snap.PartIndex >= 0 && snap.PartIndex < parts.Count)
            {
                float radius = Mathf.Max(0.05f, NodeRadius(snap));
                Vector3 node = BuildMath.NodePoint(parts[snap.PartIndex], snap.OnTop);
                Vector3 axis = snap.Rotation * Vector3.up;
                feedback.ShowSocket(node, axis, radius, valid, now);
                return;
            }

            // The footprint ring sits under the part's visual centre — which is the
            // reticle cell for a freely placed (possibly tilted) part.
            Vector3 center = pivot + (rotation * RotationCenterLocal(metrics));
            Vector2 xz = new Vector2(center.x, center.z);
            if (!BuildMath.FootprintInside(Zone.Polygon, xz, Mathf.Max(metrics.Radius, 0.15f)))
            {
                feedback.Hide();
                return;
            }

            float padTop = Zone.PadTopYAt(xz);
            feedback.ShowGround(
                new Vector3(center.x, padTop, center.z),
                Mathf.Max(metrics.Radius, 0.15f), valid, now);
        }


        /// <summary>
        /// RCS placement: the reticle aims at a fuel tank hull; the ghost is a full
        /// ring of SelectedPreset.Count blocks around the aimed height. The blocks
        /// follow the hull normal (cone included) and sink their round base in.
        /// </summary>
        private void UpdateRcsPlacement()
        {
            int count = RcsBlockPlacement.ClampCount(SelectedPreset.Count);
            EnsureRcsGhost(count);

            Camera camera = Camera.main;
            if (camera == null || ghost == null)
            {
                HideGhost();
                return;
            }

            Vector3 rayOrigin = Zone.RenderToSite(camera.transform.position);
            Vector3 rayDirection = Zone.transform.InverseTransformDirection(camera.transform.forward);

            // Nearest tank along the reticle centre ray (analytic hull, no colliders).
            int tankIndex = -1;
            float bestT = float.MaxValue;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                if (p.Kind != PartKind.FuelTank)
                {
                    continue;
                }

                Vector3 baseCenter = p.Pivot + new Vector3(0f, p.Metrics.Bottom, 0f);
                if (BuildMath.RayFrustum(rayOrigin, rayDirection, baseCenter,
                        p.Metrics.Radius, p.Metrics.TopRadius, p.Metrics.Height, out float t)
                    && t >= 0f && t <= BuildMath.SnapReach && t < bestT)
                {
                    bestT = t;
                    tankIndex = i;
                }
            }

            if (tankIndex < 0)
            {
                rcsAimValid = false;
                HideGhost();
                return;
            }

            PlacedPart host = parts[tankIndex];
            Vector3 hit = rayOrigin + (rayDirection * bestT);
            float height = RcsBlockPlacement.ClampHeight(host.Metrics, hit.y - host.Pivot.y);

            // Ring start angle: from the aimed point; aiming at a flat cap, face the player.
            Vector3 offset = new Vector3(hit.x - host.Pivot.x, 0f, hit.z - host.Pivot.z);
            float rawAimAngle = offset.sqrMagnitude > 1e-4f
                ? Mathf.Atan2(offset.z, offset.x)
                : Mathf.Atan2(-rayDirection.z, -rayDirection.x);

            // Middle-button rotation turns the whole ring around the tank axis
            // (a right drag moves the blocks clockwise: the site angle drops).
            float angle = rawAimAngle - (rotatePendingDeg * Mathf.Deg2Rad);

            // Right after placing, keep the ghost hidden while the aim stays put.
            if (rcsPlacedAim && tankIndex == rcsPlacedTank && count == rcsPlacedCount
                && Mathf.Abs(height - rcsPlacedHeight) < 0.12f
                && Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg, rcsPlacedAngle * Mathf.Rad2Deg)) < 4f)
            {
                rcsAimValid = false;
                HideGhost();
                return;
            }

            rcsPlacedAim = false;

            // A new block must not sit on an already mounted one (rings cannot stack).
            bool blocked = false;
            float step = (Mathf.PI * 2f) / count;
            for (int i = 0; i < count && !blocked; i++)
            {
                RcsBlockPlacement.Pose(host.Metrics, host.Pivot, height, angle + (step * i),
                    out Vector3 blockPivot, out _);
                for (int j = 0; j < parts.Count; j++)
                {
                    PlacedPart other = parts[j];
                    if (other.Kind != PartKind.RcsBlock)
                    {
                        continue;
                    }

                    if ((other.Pivot - blockPivot).sqrMagnitude < 0.9f * 0.9f)
                    {
                        blocked = true;
                        break;
                    }
                }
            }

            rcsAimValid = !blocked;
            rcsAimTank = tankIndex;
            rcsAimHeight = height;
            rcsAimAngle = angle;

            ghostVisible = true;
            ghostValid = !blocked;
            ghost.Root.SetActive(true);
            ghost.Root.transform.localPosition = host.Pivot;
            ghost.Root.transform.localRotation = Quaternion.identity;
            float visualAngle = rawAimAngle - (rotateVisualYawDeg * Mathf.Deg2Rad);
            UpdateRcsGhostBlocks(host, count, visualAngle);
            ghost.SetMaterial(blocked ? invalidMaterial : ghostMaterial);

            aim.Visible = true;
            aim.Valid = !blocked;
            aim.Connected = false;
            aim.Fitted = false;
            aim.CanFit = false;
            aim.Name = "Блоки РСУ";
            aim.TargetName = null;
            aim.Diameter = 0f;
            aim.NodeDiameter = 0f;
            aim.Reason = blocked ? "место на баке уже занято" : null;
        }

        /// <summary>Rebuild the RCS ghost when the ring size changes (one block visual per slot).</summary>
        private void EnsureRcsGhost(int count)
        {
            if (ghost != null && ghostKind == PartKind.RcsBlock && ghostRcsCount == count)
            {
                return;
            }

            if (ghost != null)
            {
                Destroy(ghost.Root);
            }

            var ring = new GameObject("RCS Ring Ghost");
            ring.transform.SetParent(Zone.transform, false);

            PartMetrics metrics = MetricsFor(DefaultPreset(PartKind.RcsBlock));
            var blocks = new Transform[count];
            for (int i = 0; i < count; i++)
            {
                PartCatalog.PartVisual block = PartCatalog.CreateVisual(
                    PartKind.RcsBlock, metrics, null,
                    TankSideMaterial, TankCapMaterial, SeparatorMaterial, ring.transform,
                    withCollider: false);
                blocks[i] = block.Root.transform;
            }

            ghost = new PartCatalog.PartVisual
            {
                Root = ring,
                Renderers = ring.GetComponentsInChildren<Renderer>(true),
            };
            ghostKind = PartKind.RcsBlock;
            ghostEngineId = null;
            ghostRadius = metrics.Radius;
            ghostTopRadius = metrics.TopRadius;
            ghostHeight = metrics.Height;
            ghostRcsCount = count;
            rcsGhostBlocks = blocks;

            for (int i = 0; i < ghost.Renderers.Length; i++)
            {
                if (ghost.Renderers[i] != null)
                {
                    ghost.Renderers[i].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }
        }

        /// <summary>Pose the ghost blocks around the host (site axes, ghost root at the host pivot).</summary>
        private void UpdateRcsGhostBlocks(PlacedPart host, int count, float angle)
        {
            if (rcsGhostBlocks == null || rcsGhostBlocks.Length != count)
            {
                return;
            }

            float step = (Mathf.PI * 2f) / count;
            for (int i = 0; i < count; i++)
            {
                RcsBlockPlacement.Pose(
                    host.Metrics, host.Pivot, rcsAimHeight, angle + (step * i),
                    out Vector3 pivot, out Quaternion rotation);
                Transform block = rcsGhostBlocks[i];
                if (block == null)
                {
                    continue;
                }

                block.localPosition = pivot - host.Pivot;
                block.localRotation = rotation;
            }
        }

        /// <summary>Place the aimed RCS ring as one group of radial parts.</summary>
        private void PlaceRcsRing()
        {
            if (!rcsAimValid || rcsAimTank < 0 || rcsAimTank >= parts.Count)
            {
                return;
            }

            int count = RcsBlockPlacement.ClampCount(SelectedPreset.Count);
            PlacedPart host = parts[rcsAimTank];
            PartMetrics metrics = MetricsFor(DefaultPreset(PartKind.RcsBlock));
            int group = nextPartGroup++;
            float step = (Mathf.PI * 2f) / count;

            for (int i = 0; i < count; i++)
            {
                RcsBlockPlacement.Pose(
                    host.Metrics, host.Pivot, rcsAimHeight, rcsAimAngle + (step * i),
                    out Vector3 pivot, out Quaternion rotation);
                AddPart(PartKind.RcsBlock, metrics, pivot, rcsAimTank, false, null,
                    rotation, radial: true, group: group);
            }

            // Remember where the ring went: the ghost stays hidden until the aim moves.
            // The pending rotation is KEPT after placement (the next ring inherits
            // it), so store the placed angle with that offset already applied.
            rcsPlacedAim = true;
            rcsPlacedTank = rcsAimTank;
            rcsPlacedCount = count;
            rcsPlacedHeight = rcsAimHeight;
            rcsPlacedAngle = rcsAimAngle;

            CancelPartDrag();
            FinishPlacementKeepShape();

            Debug.Log("[Build] РСУ: " + count + " блок(ов) на баке " + host.Kind + ", всего " + parts.Count);
        }

        /// <summary>
        /// Placement validity: the footprint fully on the pad, no intersections,
        /// within reach (pivot not above the ceiling over the slab).
        /// </summary>
        private bool CheckPlacement(Vector3 pivot, PartMetrics metrics, int ignoreIndex, PartKind kind)
        {
            return CheckPlacement(pivot, metrics, ignoreIndex, kind, Quaternion.identity, out _);
        }

        private bool CheckPlacement(
            Vector3 pivot, PartMetrics metrics, int ignoreIndex, PartKind kind, out string reason)
        {
            return CheckPlacement(pivot, metrics, ignoreIndex, kind, Quaternion.identity, out reason);
        }

        private bool CheckPlacement(
            Vector3 pivot, PartMetrics metrics, int ignoreIndex, PartKind kind, Quaternion rotation)
        {
            return CheckPlacement(pivot, metrics, ignoreIndex, kind, rotation, out _);
        }

        /// <summary>
        /// Same check, but tells the HUD why a spot is blocked. The reason is
        /// only meaningful when false; it is null on success. A tilted rotation
        /// checks the rotated footprint and vertical bounds (a part lying on its
        /// side reaches sideways along its length).
        /// </summary>
        private bool CheckPlacement(
            Vector3 pivot, PartMetrics metrics, int ignoreIndex, PartKind kind,
            Quaternion rotation, out string reason)
        {
            reason = null;
            bool upright = BuildMath.IsUprightRotation(rotation);

            bool footprintOk = upright
                ? BuildMath.FootprintInside(Zone.Polygon, new Vector2(pivot.x, pivot.z), metrics.Radius)
                : BuildMath.RotatedFootprintInside(Zone.Polygon, pivot, metrics, rotation);
            if (!footprintOk)
            {
                reason = "деталь выходит за площадку";
                return false;
            }

            float padTop = Zone.PadTopYAt(new Vector2(pivot.x, pivot.z));
            float localMin = upright ? metrics.Bottom : BuildMath.RotatedLocalMinY(metrics, rotation);
            float localMax = upright ? metrics.Top : BuildMath.RotatedLocalMaxY(metrics, rotation);
            float bottom = pivot.y + localMin;
            float top = pivot.y + localMax;
            if (bottom < padTop - 0.05f)
            {
                reason = "ниже площадки";
                return false;
            }

            if (top - padTop > MaxBuildHeight)
            {
                reason = "выше предела стройки";
                return false;
            }

            if (OverlapsSiteStructure(pivot, metrics, rotation))
            {
                reason = "мешает конструкция площадки";
                return false;
            }

            if (BuildMath.OverlapsAny(parts, pivot, metrics, rotation, ignoreIndex))
            {
                reason = "пересекается с другой деталью";
                return false;
            }

            // A lid on a ring whose chair or joystick stands above the rim would
            // cut through it: the furniture may only protrude through an OPEN ring
            // (an auto lid is left off such a ring, IsHullRingTopFree).
            if (PartCatalog.IsCap(kind) && ignoreIndex >= 0 && ignoreIndex < parts.Count)
            {
                for (int i = 0; i < parts.Count; i++)
                {
                    PlacedPart chair = parts[i];
                    if ((chair.Kind == PartKind.Chair || chair.Kind == PartKind.Joystick)
                        && chair.ParentIndex == ignoreIndex
                        && chair.Pivot.y + chair.Metrics.Top > pivot.y + 0.01f)
                    {
                        reason = chair.Kind == PartKind.Chair
                            ? "кресло выше торца кольца"
                            : "джойстик выше торца кольца";
                        return false;
                    }
                }
            }

            // A built fairing shell is a wall too: a payload cannot be pushed through it.
            if (FairingShellBlocks(pivot, metrics, kind == PartKind.Capsule))
            {
                reason = "мешает обтекатель";
                return false;
            }

            return true;
        }


        /// <summary>
        /// Whether the trial part intersects SITE STRUCTURES (desk, trusses,
        /// parapets). The test sphere is slightly narrower than the part, pinched
        /// away from its ends and capped at half its height (so wide flat parts
        /// cannot reach below their own bottom).
        /// </summary>
        private bool OverlapsSiteStructure(Vector3 pivot, PartMetrics metrics, Quaternion rotation)
        {
            if (metrics.Height < 0.5f || metrics.Radius <= 0.01f)
            {
                return false; // thin parts (separator) are not checked
            }

            float radius = (metrics.Radius * 0.92f) - 0.05f;
            radius = Mathf.Min(radius, (metrics.Height * 0.5f) - 0.10f);
            if (radius <= 0.02f)
            {
                return false;
            }

            Vector3 up = BuildMath.IsUprightRotation(rotation) ? Vector3.up : rotation * Vector3.up;
            Vector3 centerLocal = pivot + (rotation * new Vector3(0f, metrics.Center, 0f));
            float inner = Mathf.Max(0f, (metrics.Height * 0.5f) - radius);
            Vector3 lower = Zone.SiteToRender(centerLocal - (up * (inner - 0.06f)));
            Vector3 upper = Zone.SiteToRender(centerLocal + (up * (inner - 0.06f)));

            Collider[] hits = Physics.OverlapCapsule(
                lower, upper, radius, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits.Length; i++)
            {
                if (LaunchPadZone.IsSiteCollider(hits[i]))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Camera ray against colliders: the closest hit. onPad — whether it hit
        /// the TOP face of a SITE collider (slab or launch desk — only those allow
        /// placement).
        /// </summary>
        private bool TryRayToSurface(Camera camera, out Vector3 hitPoint, out bool onPad)
        {
            hitPoint = default;
            onPad = false;

            RaycastHit[] hits = Physics.RaycastAll(
                new Ray(camera.transform.position, camera.transform.forward),
                BuildMath.SnapReach + 10f,
                ~0, QueryTriggerInteraction.Ignore);
            if (hits.Length == 0)
            {
                return false;
            }

            int best = -1;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < hits.Length; i++)
            {
                // Vessel part colliders do not block the placement ray: node snapping
                // is analytic anyway, and the ray targets the site slab/desk.
                if (hits[i].collider.GetComponentInParent<VesselPartCollider>() != null)
                {
                    continue;
                }

                if (hits[i].distance < bestDistance)
                {
                    bestDistance = hits[i].distance;
                    best = i;
                }
            }

            if (best < 0)
            {
                // All hits are vessel part colliders: no site surface.
                return false;
            }

            RaycastHit hit = hits[best];
            hitPoint = Zone.RenderToSite(hit.point);

            // Only the top face of a site surface: sides/bottom do not accept placement.
            Vector3 normalLocal = Zone.transform.InverseTransformDirection(hit.normal);
            onPad = LaunchPadZone.IsSiteCollider(hit.collider) && normalLocal.y > 0.7f;
            return true;
        }

        private void PlaceGhostedPart()
        {
            // Installed parts always take the strict quarter pose, never a preview
            // lean or an in-flight animation frame.
            SnapRotationVisualToStrict();
            if (fairingBuild != null)
            {
                PlaceFairingSection();
                return;
            }

            if (SelectedPreset.Kind == PartKind.Shelf)
            {
                PlaceShelf();
                return;
            }

            if (SelectedPreset.Kind == PartKind.Floor)
            {
                PlaceFloor();
                return;
            }

            if (SelectedPreset.Kind == PartKind.Chair)
            {
                PlaceChair();
                return;
            }

            if (SelectedPreset.Kind == PartKind.Joystick)
            {
                PlaceJoystick();
                return;
            }

            if (SelectedPreset.Kind == PartKind.Ladder)
            {
                BeginLadderAim();
                return;
            }

            if (SelectedPreset.Kind == PartKind.Tv)
            {
                PlaceTv();
                return;
            }

            if (SelectedPreset.Kind == PartKind.Fairing)
            {
                PlaceFairingBase();
                return;
            }

            if (SelectedPreset.Kind == PartKind.RcsBlock)
            {
                PlaceRcsRing();
                return;
            }

            if (PartCatalog.IsHullRing(SelectedPreset.Kind))
            {
                PlaceHullRing();
                return;
            }

            PartCatalog.EngineTemplate selectedEngine = SelectedPreset.Kind == PartKind.Engine
                ? EngineFor(SelectedPreset)
                : null;
            PartMetrics metrics = lastMetrics.Height > 0f || lastMetrics.Radius > 0f
                ? lastMetrics
                : MetricsFor(SelectedPreset);
            PlacedPart part = AddPart(
                SelectedPreset.Kind,
                metrics,
                lastPivot,
                lastSnapFound ? lastSnap.PartIndex : -1,
                lastSnapFound && lastSnap.OnTop,
                selectedEngine,
                lastRotation,
                floorHole: lastPortholeGlass,
                floorAngle: lastPortholeBezel);
            if (part != null)
            {
                Debug.Log("[Build] поставлена деталь " + part.Kind + ", всего " + parts.Count);
                CancelPartDrag();
                FinishPlacementKeepShape();
            }
        }

        private void EnsureGhost(
            PartKind kind, PartMetrics metrics, PartCatalog.EngineTemplate engineTemplate,
            bool hullRingSealed = false, float glass = 0f, float bezel = 0f)
        {
            string engineId = engineTemplate != null && engineTemplate.Spec != null
                ? engineTemplate.Spec.Id
                : null;
            bool same = ghost != null
                && ghostKind == kind
                && ghostEngineId == engineId
                && ghostHullRingSealed == hullRingSealed
                && Mathf.Abs(ghostRadius - metrics.Radius) < 1e-4f
                && Mathf.Abs(ghostTopRadius - metrics.TopRadius) < 1e-4f
                && Mathf.Abs(ghostHeight - metrics.Height) < 1e-4f
                && Mathf.Abs(ghostGlass - glass) < 1e-4f
                && Mathf.Abs(ghostBezel - bezel) < 1e-4f;
            if (same)
            {
                return;
            }

            if (ghost != null)
            {
                Destroy(ghost.Root);
            }

            ghost = PartCatalog.CreateVisual(
                kind, metrics, engineTemplate,
                TankSideMaterial, TankCapMaterial, SeparatorMaterial, Zone.transform,
                withCollider: false, hullRingSealed: hullRingSealed, floorHole: glass,
                portholeBezelDegrees: bezel);
            ghostGlass = glass;
            ghostBezel = bezel;
            ghostKind = kind;
            ghostEngineId = engineId;
            ghostHullRingSealed = hullRingSealed;
            ghostRadius = metrics.Radius;
            ghostTopRadius = metrics.TopRadius;
            ghostHeight = metrics.Height;
            for (int i = 0; i < ghost.Renderers.Length; i++)
            {
                if (ghost.Renderers[i] != null)
                {
                    ghost.Renderers[i].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }
        }

        private void HideGhost()
        {
            ghostVisible = false;
            ghostValid = false;
            aim.Visible = false;
            ghostDisplayInit = false;
            feedback.Hide();
            HideFairingSectionGhost();
            if (ghost != null && ghost.Root != null)
            {
                ghost.Root.SetActive(false);
            }

            // Every procedural furniture ghost has its own root rather than the
            // shared `ghost` visual: hide all of them, or switching to an empty
            // slot leaves the previous shelf / floor / ladder hologram on screen.
            HideShelfGhost();
            HideFloorGhost();
            HideLadderGhost();
        }

        // ─── Debug stack ─────────────────────────────────────────────────

        /// <summary>Spike: three hard-coded parts on the pad (contact zone test).</summary>
        private void BuildSpikeStack()
        {
            PartPreset enginePreset = DefaultPreset(PartKind.Engine);
            PartMetrics engineMetrics = MetricsFor(enginePreset);
            Vector3 basePoint = Zone.VesselSpawnLocal;
            AddPart(PartKind.Engine, engineMetrics, basePoint, -1, false, EngineFor(enginePreset));

            PartMetrics tankMetrics = MetricsFor(PartKind.FuelTank);
            Vector3 tankPivot = new Vector3(basePoint.x, basePoint.y + engineMetrics.Top, basePoint.z);
            AddPart(PartKind.FuelTank, tankMetrics, tankPivot, 0, true);

            PartMetrics separatorMetrics = MetricsFor(PartKind.Separator);
            Vector3 separatorPivot = new Vector3(
                basePoint.x, tankPivot.y + tankMetrics.Height - separatorMetrics.Bottom, basePoint.z);
            AddPart(PartKind.Separator, separatorMetrics, separatorPivot, 1, true);

            Debug.Log("[Build] отладочный стек: двигатель + бак + отделитель");
        }

        // ─── Materials ───────────────────────────────────────────────────────

        /// <summary>
        /// Ghost material: OPAQUE, very dark base with a strong emissive colour.
        /// Runtime semi-transparent HDRP materials do not render their colour in
        /// this project, so the ghost is a solid "projection": the dark base keeps
        /// the shape readable, the emissive rim reads as a hologram under bloom.
        /// </summary>
        private static Material CreateOverlayMaterial(Color color, string name)
        {
            Shader shader = Shader.Find("HDRP/Lit");
            if (shader == null)
            {
                shader = Shader.Find("HDRP/Unlit");
            }

            if (shader == null)
            {
                Debug.LogError("[Build] HDRP-шейдер для призрака не найден.");
                return null;
            }

            var material = new Material(shader) { name = name };
            var baseColor = new Color(color.r * 0.35f, color.g * 0.35f, color.b * 0.35f, 1f);
            var emission = new Color(color.r * 0.80f, color.g * 0.80f, color.b * 0.80f, 1f);
            if (material.HasProperty("_BaseColor"))
            {
                material.SetColor("_BaseColor", baseColor);
            }

            if (material.HasProperty("_EmissiveColor"))
            {
                material.SetColor("_EmissiveColor", emission);
            }

            if (material.HasProperty("_Smoothness"))
            {
                material.SetFloat("_Smoothness", 0.45f);
            }

            return material;
        }

    }
}
