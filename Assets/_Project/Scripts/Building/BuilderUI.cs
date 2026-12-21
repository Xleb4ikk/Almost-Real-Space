using System.Collections.Generic;
using Galilego.Spacecraft;
using Galilego.Tablet;
using Galilego.Universe;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// BUILDING INTERFACE (IMGUI over BuilderSkin, light gray theme).
    ///
    /// Hotbar: 9 bottom-center slots filled by dragging from the inventory
    /// (a plain click only selects); right-click opens a slot mini-menu with
    /// quick size editors or engine stats. Sizes are stored per slot
    /// (PartPreset); edits go to the explicitly selected slot or to the card
    /// draft. The inventory window (I, build mode only) shows the 3D preview
    /// and stats column on the left and a scrolling card grid on the right.
    /// While the window is open the cursor is released and player input is
    /// blocked (PlayerController.InputBlocked), like in the cheat menu; the UI
    /// scales to DPI/4K via GUI.matrix by screen height.
    /// </summary>
    [DefaultExecutionOrder(-105)]
    public sealed partial class BuilderUI : MonoBehaviour
    {
        [Tooltip("Режим строительства сцены.")]
        public SpacecraftBuilder Builder;

        [Tooltip("Камера от первого лица (её захват курсора отдаётся окну).")]
        public FirstPersonCamera Camera;

        [Tooltip("Контроллер игрока (блокировка ввода, пока окно открыто).")]
        public PlayerController Controller;

        /// <summary>
        /// ΔV panel (plan/remaining in flight). External consumers of the same
        /// calculation (the tablet) read it: panel.Live ?? panel.Plan — a single
        /// source, nothing is recomputed.
        /// </summary>
        public DeltaVPanel DeltaV { get { return deltaVPanel; } }

        /// <summary>
        /// Catalog entry: part kind and (for an engine) its Id from EngineSpecs.
        /// Each engine gets its OWN card in the grid (engines go together, in
        /// registry order). A new engine in the registry adds its card itself.
        /// </summary>
        private readonly struct CatalogEntry
        {
            public readonly PartKind Kind;
            public readonly string EngineId;

            public CatalogEntry(PartKind kind, string engineId)
            {
                Kind = kind;
                EngineId = engineId;
            }
        }

        private static CatalogEntry[] BuildCatalog()
        {
            var entries = new System.Collections.Generic.List<CatalogEntry>();
            IReadOnlyList<EngineSpec> engines = EngineSpecs.All;
            for (int i = 0; i < engines.Count; i++)
            {
                entries.Add(new CatalogEntry(PartKind.Engine, engines[i].Id));
            }

            entries.Add(new CatalogEntry(PartKind.FuelTank, null));
            entries.Add(new CatalogEntry(PartKind.Separator, null));
            entries.Add(new CatalogEntry(PartKind.Fairing, null));
            entries.Add(new CatalogEntry(PartKind.HullRing, null));
            entries.Add(new CatalogEntry(PartKind.HullRingWindow, null));
            entries.Add(new CatalogEntry(PartKind.Shelf, null));
            entries.Add(new CatalogEntry(PartKind.Floor, null));
            entries.Add(new CatalogEntry(PartKind.HullCap, null));
            entries.Add(new CatalogEntry(PartKind.Porthole, null));
            entries.Add(new CatalogEntry(PartKind.Chair, null));
            entries.Add(new CatalogEntry(PartKind.Ladder, null));
            entries.Add(new CatalogEntry(PartKind.Tv, null));
            entries.Add(new CatalogEntry(PartKind.Joystick, null));
            entries.Add(new CatalogEntry(PartKind.Capsule, null));
            entries.Add(new CatalogEntry(PartKind.RcsBlock, null));
            return entries.ToArray();
        }

        private static readonly CatalogEntry[] Catalog = BuildCatalog();

        // Geometry (in "virtual" pixels at a screen height of 1080).
        private const float SlotSize = 64f;
        private const float SlotGap = 10f;

        /// <summary>Row under the hotbar slots: the key number (1..9) is drawn there.</summary>
        private const float SlotNumberRow = 26f;
        private const float DragThreshold = 5f;

        /// <summary>The inventory window: up to ~78% of the screen height.</summary>
        private const float WindowHeightFraction = 0.78f;

        /// <summary>Free space left of the window.</summary>
        private const float WindowLeftMargin = 24f;

        /// <summary>
        /// Free space right of the window: the ΔV panel rail (tabs) lives there
        /// and would cover the search/preview column otherwise.
        /// </summary>
        private const float WindowRightReserve = 146f;

        /// <summary>
        /// Top of the window's plate. The filter tabs stand ABOVE it (they are teeth of
        /// the plate), so the window starts low enough for them to clear the summary pill
        /// (18..52) — otherwise the last tab slides under it on a narrow screen.
        /// </summary>
        private const float WindowTop = 108f;

        /// <summary>
        /// Screen height kept free under the window: close row, ΔV header block
        /// (bottom right) and the hotbar with its name plate.
        /// </summary>
        private const float WindowBottomReserve = 192f;

        /// <summary>Minimum inventory window height (small game views).</summary>
        private const float WindowMinHeight = 420f;

        private const float TabHeight = 44f;
        private const float StatPillHeight = 34f;
        private const float StatPillGap = 6f;
        private const int GridColumns = 8;

        /// <summary>Wheel scroll step in the stats column, px per notch.</summary>
        private const float StatsScrollStep = 42f;

        // Arrow button steps, m.
        private const float StepBig = 1f;
        private const float StepSmall = 0.1f;

        /// <summary>
        /// Hotbar slot: its own part preset and an icon of THAT preset (shape/
        /// proportions). The icon is re-rendered when the sizes change.
        /// </summary>
        private sealed class HotSlot
        {
            public bool Occupied;
            public PartPreset Preset;
            public Texture2D Icon;
            public bool IconOwned;      // own render — destroyed on replace
            public bool IconDirty;      // sizes changed: re-render
        }

        private readonly HotSlot[] hotbar = CreateHotbar();

        /// <summary>Slot-name toast: shown on selection, holds, then fades out.</summary>
        private float slotNameShownAt = -100f;
        private bool buildModeShown;
        private const float SlotNameFadeIn = 0.12f;
        private const float SlotNameHold = 2f;
        private const float SlotNameFadeOut = 1.5f;

        /// <summary>
        /// Kind drafts ("preset for the next placement"): the window edits them
        /// when the selected slot is not of this kind. Editing a draft does not
        /// touch parts already placed in the hotbar.
        /// </summary>
        private readonly PartPreset[] drafts = new PartPreset[Catalog.Length];

        /// <summary>
        /// The slot the window edits (selected in the hotbar). null — a draft is
        /// edited: clicking a card in the inventory switches to the draft,
        /// clicking a slot to the slot.
        /// </summary>
        private HotSlot editSlot;

        private readonly BuilderPreview preview = new BuilderPreview();
        private readonly DeltaVPanel deltaVPanel = new DeltaVPanel();
        private int hotbarIndex = -1;
        private bool open;
        private float openAnim;
        private int statsIndex = -1;

        private PartPreset? dragPreset;
        private Texture2D dragIcon;
        private int dragFromHotbar = -1;
        private Vector2 dragOrigin;
        private bool dragMoved;

        // Middle mouse: a short click picks the aimed part, a held drag rotates the
        // part in hand (the builder owns the rotation state). Pick on release.
        private const float MiddlePickTravelLimit = 0.8f;
        private bool middlePickPending;
        private float middlePickTravel;

        private int holdId = -1;
        private float holdNextTime;

        // Stats column scroll (a cone tank does not fit the height).
        private float statsScroll;
        private bool statsScrollDrag;
        private float statsScrollDragOrigin;
        private float statsScrollDragStart;

        /// <summary>Cursor over the stats column (set by OnGUI): the wheel scrolls it, not the slots.</summary>
        private bool statsHovered;

        /// <summary>Cursor over the vessel scheme list: the wheel scrolls it, not the slots.</summary>
        private bool schematicHovered;

        // Part grid scroll: 8 columns, the rest is scrolled with the wheel.
        private const float GridScrollStep = 70f;
        private float gridScroll;
        private bool gridHovered;

        // Inventory tabs and search (reference-style window).
        private static readonly string[] TabNames = { "ВСЕ", "ДВИГАТЕЛИ", "ТОПЛИВО", "ПРОЧЕЕ", "СХЕМА" };
        private int tabIndex;
        private string search = string.Empty;
        private const string SearchControl = "BuilderSearch";

        // Vessel list ("СХЕМА"): current draft rows, top of the stack first.
        private static int SchematicTab => TabNames.Length - 1;
        private const float SchematicRowHeight = 54f;
        private const float SchematicRowGap = 6f;
        private readonly List<SchematicRow> schematicRows = new List<SchematicRow>();
        private float schematicScroll;

        // "Took the part under the reticle" feedback above the hotbar.
        private string pickToast;
        private float pickToastUntil;

        // On-screen build HUD styles (created lazily; BuilderSkin is rebuilt per frame).
        private GUIStyle hudTitle;
        private GUIStyle hudBody;
        private GUIStyle hudSub;

        /// <summary>The search field has keyboard focus: gameplay hotkeys (I, H, 1..9, X, Z) are muted.</summary>
        private bool searchFocused;
        private bool releaseSearchFocus;

        private readonly List<int> visibleCards = new List<int>();
        private readonly int[] placedCounts = new int[Catalog.Length];
        private string cellTooltip;

        // Slot mini-menu (RMB on a slot): quick sizes at the panel.
        private const float SlotMenuWidth = 320f;
        private const int SlotMenuIdBase = 100;      // does not overlap window ids (10..43)
        private int slotMenuIndex = -1;

        /// <summary>
        /// Whether the controls of the panel drawn right now are active: the
        /// inventory window is inert while the slot mini-menu is open (and vice versa).
        /// </summary>
        private bool controlsActive;

        private bool cursorClaimed;
        private float uiWidth = 1920f;
        private float uiHeight = 1080f;
        private float uiAlpha = 1f;

        /// <summary>Key hints panel is hidden (H or the cross on the panel).</summary>
        private static bool hintsHidden;

        /// <summary>When the card was last shown — the intro slide/fade start.</summary>
        private static float hintsShownAt = -100f;

        private static HotSlot[] CreateHotbar()
        {
            var slots = new HotSlot[9];
            for (int i = 0; i < slots.Length; i++)
            {
                slots[i] = new HotSlot();
            }

            return slots;
        }

        private void Start()
        {
            // Kind icons are angled 3D renders (same studio light as the preview).
            if (Builder != null)
            {
                preview.PrepareIcons(Builder.Engines, Builder.TankSideMaterial,
                    Builder.TankCapMaterial, Builder.SeparatorMaterial);

                for (int i = 0; i < Catalog.Length; i++)
                {
                    drafts[i] = DraftFor(Catalog[i]);
                }
            }

            // Starting hotbar palette: you can build right away, and dragging
            // from the inventory works as usual (slots can be swapped).
            if (Builder != null)
            {
                AssignPreset(0, DraftFor(Catalog[0]));
                AssignPreset(1, Builder.DefaultPreset(PartKind.FuelTank));
                AssignPreset(2, Builder.DefaultPreset(PartKind.Separator));
                AssignPreset(3, Builder.DefaultPreset(PartKind.Capsule));
                AssignPreset(4, Builder.DefaultPreset(PartKind.RcsBlock));
                AssignPreset(5, Builder.DefaultPreset(PartKind.Fairing));
                AssignPreset(6, Builder.DefaultPreset(PartKind.HullRing));
                AssignPreset(7, Builder.DefaultPreset(PartKind.HullRingWindow));
                AssignPreset(8, Builder.DefaultPreset(PartKind.Shelf));
            }

            hotbarIndex = 0;
            ApplySelection();
            editSlot = hotbar[0].Occupied ? hotbar[0] : null;
        }

        private void Update()
        {
            if (Builder == null)
            {
                return;
            }

            SimulationRunner runner = Builder.Runner;
            if (runner == null)
            {
                return;
            }

            bool buildActive = runner.BuildMode && !Builder.PhysicsOn;
            if (!buildActive)
            {
                if (open)
                {
                    SetOpen(false);
                }

                if (blueprintsOpen)
                {
                    SetBlueprintsOpen(false);
                }

                openAnim = 0f;
                buildModeShown = false;
                return;
            }

            // Entering the build view announces the slot that is already in
            // hand — the same line the player sees after picking any slot.
            if (!buildModeShown)
            {
                buildModeShown = true;
                ShowSlotName();
            }

            // Ctrl — "peek": the camera releases the cursor and placement/
            // deletion are muted while held (as with the window open). An
            // expanded tablet uses the same flag: clicks on its buttons must not
            // place/delete parts behind it.
            Builder.UiOpen = open || blueprintsOpen || PlayerInput.Held(GameAction.BuildPeek)
                || ShipTablet.AnyExpanded;

            // The station tablet took over the screen (sat in a chair) — close
            // the inventory: two fullscreen windows on top of each other are not needed.
            if (ShipTablet.AnyExpanded)
            {
                if (open)
                {
                    SetOpen(false);
                }

                if (blueprintsOpen)
                {
                    SetBlueprintsOpen(false);
                }
            }

            openAnim = Mathf.MoveTowards(openAnim, open ? 1f : 0f, Time.unscaledDeltaTime * 9f);
            TickPreview();
            TickBlueprints();

            // Middle mouse — HOLD + ←/→ rotates the part in hand (SpacecraftBuilder
            // UpdateRotateDrag). A short click without a drag still takes the part
            // under the reticle into a hotbar slot (the eyedropper); the pick is
            // therefore resolved on the release, not on the press.
            if (!open && !Builder.UiOpen)
            {
                if (PlayerInput.MouseMiddleDown())
                {
                    middlePickPending = true;
                    middlePickTravel = 0f;
                }

                if (middlePickPending)
                {
                    if (PlayerInput.MouseMiddleHeld())
                    {
                        middlePickTravel += PlayerInput.MouseDelta().magnitude;
                    }
                    else
                    {
                        if (middlePickTravel < MiddlePickTravelLimit && !Builder.RotateDragActive)
                        {
                            PickAimedPart();
                        }

                        middlePickPending = false;
                    }
                }
            }
            else if (middlePickPending && !PlayerInput.MouseMiddleHeld())
            {
                middlePickPending = false;
            }

            // B — the blueprint hangar. A sibling modal of the inventory: opening
            // one closes the other, and both own the cursor and block the player.
            if (PlayerInput.Down(GameAction.BuildBlueprints) && !ShipTablet.AnyExpanded
                && !searchFocused && !blueprintSearchFocused && !blueprintNameFocused)
            {
                if (open)
                {
                    SetOpen(false);
                }

                SetBlueprintsOpen(!blueprintsOpen);
            }

            if (blueprintsOpen)
            {
                if (PlayerInput.EscapeDown())
                {
                    if (blueprintSearchFocused)
                    {
                        blueprintReleaseSearchFocus = true;
                        blueprintSearchFocused = false;
                    }
                    else if (blueprintNameFocused)
                    {
                        blueprintReleaseNameFocus = true;
                        blueprintNameFocused = false;
                    }
                    else
                    {
                        SetBlueprintsOpen(false);
                    }
                }

                if (PlayerInput.Down(GameAction.BuildInventory) && !blueprintSearchFocused && !blueprintNameFocused)
                {
                    SetBlueprintsOpen(false);
                    SetOpen(true);
                }

                return;
            }

            // Inventory is on I (E is taken by world interactions: chairs, tablet).
            // An expanded tablet also blocks I: two fullscreen interfaces on top
            // of each other are a mess, and there is one cursor.
            if (PlayerInput.Down(GameAction.BuildInventory) && !ShipTablet.AnyExpanded && !searchFocused)
            {
                SetOpen(!open);
            }

            if (open && PlayerInput.EscapeDown())
            {
                // First Esc leaves the search field, the next one closes the window.
                if (searchFocused)
                {
                    releaseSearchFocus = true;
                    searchFocused = false;
                }
                else
                {
                    SetOpen(false);
                }
            }

            // Typing in the search field must not trigger hotkeys.
            if (searchFocused)
            {
                return;
            }

            // H — hide/restore key hints (panel at the bottom left).
            if (PlayerInput.Down(GameAction.BuildHints))
            {
                hintsHidden = !hintsHidden;
                if (!hintsHidden)
                {
                    hintsShownAt = Time.unscaledTime;
                }
            }

            // Wheel/digits work with the window open too (handy for tidying up).
            for (int i = 0; i < hotbar.Length; i++)
            {
                if (PlayerInput.Down((GameAction)((int)GameAction.Hotbar1 + i)))
                {
                    SetHotbarIndex(i);
                }
            }

            // RCS ring size: X adds a block to the ring, Z removes one
            // (1/2/3/4/6/8). Ctrl is peek/undo — leave those chords alone.
            if (!PlayerInput.Held(GameAction.BuildPeek)
                && (Builder.SelectedPreset.Kind == PartKind.RcsBlock || Builder.SelectedPreset.Kind == PartKind.Fairing))
            {
                if (PlayerInput.RawKeyDown(KeyCode.X))
                {
                    StepRcsCount(1);
                }

                if (PlayerInput.RawKeyDown(KeyCode.Z))
                {
                    StepRcsCount(-1);
                }
            }

            // The wheel over the stats column scrolls it (OnGUI), not the slots:
            // otherwise scrolling sizes would also switch the selected slot.
            // Same over the card grid — its scroll does not touch the slots.
            float scroll = PlayerInput.MouseScroll();
            if (Mathf.Abs(scroll) > 0.05f && !statsHovered && !gridHovered && !schematicHovered)
            {
                int step = scroll > 0f ? -1 : 1;
                SetHotbarIndex(((hotbarIndex + step) % hotbar.Length + hotbar.Length) % hotbar.Length);
            }
        }

        private void SetHotbarIndex(int index)
        {
            hotbarIndex = index;
            ApplySelection();
            // A slot was selected — the window edits IT; otherwise the kind draft.
            editSlot = index >= 0 && hotbar[index].Occupied ? hotbar[index] : null;
            ShowSlotName();
        }

        /// <summary>Restart the slot-name toast (selection, or entering the build view).</summary>
        private void ShowSlotName()
        {
            slotNameShownAt = Time.unscaledTime;
        }

        /// <summary>1 → the toast holds, 0 → it is gone; a slow tail, not a cut.</summary>
        private float SlotNameAlpha()
        {
            float t = Time.unscaledTime - slotNameShownAt;
            if (t < 0f)
            {
                return 0f;
            }

            if (t < SlotNameFadeIn)
            {
                return t / SlotNameFadeIn;
            }

            t -= SlotNameFadeIn;
            if (t < SlotNameHold)
            {
                return 1f;
            }

            t -= SlotNameHold;
            return Mathf.Clamp01(1f - (t / SlotNameFadeOut));
        }

        private void ApplySelection()
        {
            HotSlot slot = hotbarIndex >= 0 ? hotbar[hotbarIndex] : null;
            bool has = slot != null && slot.Occupied;
            Builder.HasSelection = has;
            if (has)
            {
                Builder.SelectedPreset = slot.Preset;
            }
        }

        /// <summary>Change the RCS ring size of the selected slot (X grows, Z shrinks).</summary>
        private void StepRcsCount(int direction)
        {
            HotSlot slot = hotbarIndex >= 0 ? hotbar[hotbarIndex] : null;
            if (slot == null || !slot.Occupied
                || (slot.Preset.Kind != PartKind.RcsBlock && slot.Preset.Kind != PartKind.Fairing))
            {
                return;
            }

            PartPreset preset = slot.Preset;
            bool petals = preset.Kind == PartKind.Fairing;
            int next = petals ? FairingShell.StepPetals(preset.Count, direction) : RcsBlockPlacement.Step(preset.Count, direction);
            if (next == (petals ? FairingShell.ClampPetals(preset.Count) : RcsBlockPlacement.ClampCount(preset.Count)))
            {
                return;
            }

            preset.Count = next;
            ApplyPresetEdit(slot, CardIndexFor(preset), preset);
            slot.IconDirty = true;
        }

        /// <summary>The inventory window is open (Esc closes it instead of opening the settings menu).</summary>
        public static bool AnyOpen { get; private set; }

        private void SetOpen(bool value)
        {
            if (value && blueprintsOpen)
            {
                SetBlueprintsOpen(false);
            }

            open = value;
            AnyOpen = value || blueprintsOpen;
            holdId = -1;
            if (!value)
            {
                // The window and the slot mini-menu live together: window closed
                // means the menu is closed (the window restores cursor and input).
                slotMenuIndex = -1;
            }

            if (Builder != null)
            {
                Builder.UiOpen = value;
            }

            if (Controller != null)
            {
                Controller.InputBlocked = value;
            }

            if (value)
            {
                // So the stats panel is not empty: show the selected part.
                if (statsIndex < 0)
                {
                    HotSlot current = hotbarIndex >= 0 ? hotbar[hotbarIndex] : null;
                    statsIndex = current != null && current.Occupied
                        ? Mathf.Max(0, CardIndexFor(current.Preset))
                        : 0;
                }

                // The window needs a free cursor: CLAIM it (the camera stops capturing
                // and stops reading the mouse), release on close — the camera
                // re-captures by itself. Counted claims cannot get stuck released.
                FirstPersonCamera.SetCursorClaim(ref cursorClaimed, true, "BuilderUI");
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                return;
            }

            ResetDrag();
            statsHovered = false;
            gridHovered = false;
            schematicHovered = false;
            statsScrollDrag = false;
            searchFocused = false;
            releaseSearchFocus = true;
            FirstPersonCamera.SetCursorClaim(ref cursorClaimed, false, "BuilderUI");
        }

        private void OnDisable()
        {
            CloseBlueprintsImmediate();
            preview.Release();
            if (open)
            {
                SetOpen(false);
            }
        }

        private void OnDestroy()
        {
            ReleaseBlueprintThumbnails();
            preview.Release();
            for (int i = 0; i < hotbar.Length; i++)
            {
                if (hotbar[i].IconOwned && hotbar[i].Icon != null)
                {
                    Destroy(hotbar[i].Icon);
                }
            }

            PartIcons.ReleaseAll();
        }

        // ─── 3D preview ─────────────────────────────────────────────────

        /// <summary>
        /// Once per frame: show the selected part with its current sizes in the
        /// preview and finish "late" slot icons. The visual is rebuilt when the
        /// part or size changes, the camera frames by dimensions, and the frame
        /// is rendered at most 30 Hz (inside Ensure).
        /// </summary>
        private void TickPreview()
        {
            if (Builder == null)
            {
                return;
            }

            // Card portraits (part on the grid) are baked one per frame after the rig
            // has lived a full frame — the probe/volume must be registered first.
            preview.TickIcons();

            // Slot icons with changed sizes: at most one render per frame (sizes
            // are edited by holding arrows, so renders don't pile up). Works with
            // the window CLOSED too: a slot can be filled by dragging and the
            // window closed right away — the icon must still become exact.
            if (preview.ReadyToCapture)
            {
                for (int i = 0; i < hotbar.Length; i++)
                {
                    HotSlot slot = hotbar[i];
                    if (slot.Occupied && slot.IconDirty && CaptureSlotIcon(slot))
                    {
                        break;
                    }
                }
            }

            if (openAnim <= 0.001f)
            {
                return;
            }

            PartPreset preset = StatsPreset();
            HotSlot owner = EditSlotFor(Catalog[StatsCardIndex()]);
            preview.Ensure(preset.Kind, StatsMetrics(preset, owner, out _), Builder.EngineFor(preset),
                Builder.TankSideMaterial, Builder.TankCapMaterial, Builder.SeparatorMaterial,
                false);
        }

        /// <summary>Re-render the slot icon for its current sizes.</summary>
        private bool CaptureSlotIcon(HotSlot slot)
        {
            Texture2D texture = preview.CaptureIcon(slot.Preset.Kind, Builder.MetricsFor(slot.Preset),
                Builder.EngineFor(slot.Preset), Builder.TankSideMaterial, Builder.TankCapMaterial,
                Builder.SeparatorMaterial, false, onGrid: false);
            if (texture != null)
            {
                SetIcon(slot, texture, owned: true);
            }

            // Render failed (no rig/geometry) — don't loop: the previous picture
            // stays (the default kind render).
            slot.IconDirty = false;
            return true;
        }

        /// <summary>
        /// The preset shown and edited by the window: the preset of the card's
        /// explicitly selected slot, otherwise the card's draft (preset for the
        /// next placement).
        /// </summary>
        private PartPreset StatsPreset()
        {
            int card = StatsCardIndex();
            HotSlot owner = EditSlotFor(Catalog[card]);
            return owner != null ? owner.Preset : drafts[card];
        }

        /// <summary>Stats card index (always valid).</summary>
        private int StatsCardIndex()
        {
            if (statsIndex >= 0 && statsIndex < Catalog.Length)
            {
                return statsIndex;
            }

            if (hotbarIndex >= 0 && hotbar[hotbarIndex].Occupied)
            {
                int found = CardIndexFor(hotbar[hotbarIndex].Preset);
                if (found >= 0)
                {
                    return found;
                }
            }

            return 0;
        }

        /// <summary>
        /// The slot the window edits: ONLY the explicitly selected slot of this
        /// card (same model for an engine). Otherwise null (a draft is edited):
        /// an edit must not touch neighbouring slots the player did not select.
        /// </summary>
        private HotSlot EditSlotFor(CatalogEntry entry)
        {
            return editSlot != null && editSlot.Occupied && MatchesEntry(entry, editSlot.Preset)
                ? editSlot
                : null;
        }

        /// <summary>Card matching the preset (kind + engine), or −1.</summary>
        private static int CardIndexFor(PartPreset preset)
        {
            for (int i = 0; i < Catalog.Length; i++)
            {
                if (MatchesEntry(Catalog[i], preset))
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>
        /// Whether the card matches the preset: the kind matches and, for an
        /// engine, the model too (an empty preset EngineId means the default engine).
        /// </summary>
        private static bool MatchesEntry(CatalogEntry entry, PartPreset preset)
        {
            if (entry.Kind != preset.Kind)
            {
                return false;
            }

            if (entry.Kind != PartKind.Engine)
            {
                return true;
            }

            string presetEngine = string.IsNullOrEmpty(preset.EngineId)
                ? EngineSpecs.Default.Id
                : preset.EngineId;
            return entry.EngineId == presetEngine;
        }

        /// <summary>Card draft: the starting preset of its kind and engine.</summary>
        private PartPreset DraftFor(CatalogEntry entry)
        {
            PartPreset preset = Builder.DefaultPreset(entry.Kind);
            if (entry.Kind == PartKind.Engine)
            {
                preset.EngineId = entry.EngineId;
            }

            return preset;
        }

        // ─── Slots ───────────────────────────────────────────────────────────

        /// <summary>A part drag is in progress (the mouse is busy).</summary>
        private bool Dragging => dragPreset.HasValue;

        /// <summary>Interface is active: the inventory window or the slot mini-menu is open.</summary>
        private bool Interactive => open || slotMenuIndex >= 0;

        /// <summary>
        /// Put a preset into a slot. The icon is the default kind render at
        /// first; the exact one (for the preset's sizes) is drawn in TickPreview.
        /// </summary>
        private void AssignPreset(int index, PartPreset preset)
        {
            HotSlot slot = hotbar[index];
            SetIcon(slot, PartIcons.Get(preset.Kind, preset.EngineId), owned: false);
            slot.Preset = preset;
            slot.Occupied = true;
            slot.IconDirty = true;
        }

        /// <summary>Clear the slot (RMB on the slot / dropped outside the panel).</summary>
        private void ClearSlot(int index)
        {
            HotSlot slot = hotbar[index];
            if (editSlot == slot)
            {
                editSlot = null;                      // window switches to the draft
            }

            SetIcon(slot, null, owned: false);
            slot.Preset = default;
            slot.Occupied = false;
            slot.IconDirty = false;
        }

        /// <summary>Swap two slots (moving = swapping).</summary>
        private void SwapSlots(int a, int b)
        {
            HotSlot first = hotbar[a];
            hotbar[a] = hotbar[b];
            hotbar[b] = first;
        }

        private static void SetIcon(HotSlot slot, Texture2D texture, bool owned)
        {
            if (slot.IconOwned && slot.Icon != null && slot.Icon != texture)
            {
                Destroy(slot.Icon);
            }

            slot.Icon = texture;
            slot.IconOwned = owned;
        }

        /// <summary>Write a preset edit: to the owning slot or to the kind draft.</summary>
        private void ApplyPresetEdit(HotSlot owner, int card, PartPreset preset)
        {
            if (owner != null)
            {
                owner.Preset = preset;
                owner.IconDirty = true;
                if (hotbarIndex >= 0 && hotbar[hotbarIndex] == owner)
                {
                    Builder.SelectedPreset = preset;   // ghost and placement update immediately
                }
            }
            else
            {
                drafts[card] = preset;
            }
        }

        /// <summary>
        /// Diameter the ring size editor starts from: while this slot is the one in
        /// hand, the ghost's actual diameter (a ring stacked on a ring inherits it
        /// and locks it there), so the first arrow press continues from the number
        /// on screen; otherwise the preset's own value.
        /// </summary>
        private float RingEditorDiameter(HotSlot owner, PartPreset preset)
        {
            if (owner != null && hotbarIndex >= 0 && hotbar[hotbarIndex] == owner && Builder != null)
            {
                float live = Builder.HullRingPlacementDiameter;
                if (live > 0f)
                {
                    return live;
                }
            }

            return preset.Radius * 2f;
        }

        /// <summary>
        /// True when this slot is in hand and the ring ghost is attached to another
        /// ring: the diameter is the host's and the size editor is read-only.
        /// </summary>
        private bool RingDiameterLocked(HotSlot owner)
        {
            return owner != null && hotbarIndex >= 0 && hotbar[hotbarIndex] == owner
                && Builder != null && Builder.HullRingPlacementDiameterLocked;
        }

        /// <summary>
        /// Metrics the stats column and the preview show for a preset. A ring on
        /// a ring takes the host's live diameter and locks it; otherwise the
        /// preset's own sizes (a manual diameter included) are shown.
        /// </summary>
        private PartMetrics StatsMetrics(PartPreset preset, HotSlot owner, out bool diameterLocked)
        {
            PartMetrics metrics = Builder.MetricsFor(preset);
            diameterLocked = PartCatalog.IsHullRing(preset.Kind) && RingDiameterLocked(owner);
            if (PartCatalog.IsHullRing(preset.Kind)
                && (diameterLocked || !preset.DiameterSet)
                && owner != null && hotbarIndex >= 0 && hotbar[hotbarIndex] == owner
                && Builder.HullRingPlacementDiameter > 0f)
            {
                metrics = PartCatalog.MeasureHullRingKind(
                    preset.Kind, Builder.HullRingPlacementDiameter * 0.5f, preset.Height, false);
            }

            return metrics;
        }

        private static bool SamePreset(PartPreset a, PartPreset b)
        {
            return a.Kind == b.Kind
                && a.Form == b.Form
                && a.Load == b.Load
                && a.EngineId == b.EngineId
                && a.Count == b.Count
                && a.DiameterSet == b.DiameterSet
                && Mathf.Abs(a.Radius - b.Radius) < 1e-4f
                && Mathf.Abs(a.TopRadius - b.TopRadius) < 1e-4f
                && Mathf.Abs(a.Height - b.Height) < 1e-4f;
        }

        // ─── Slot mini-menu (RMB) ───────────────────────────────────────────

        /// <summary>RMB on a slot: open the size mini-menu (or close it).</summary>
        private void ToggleSlotMenu(int index)
        {
            if (slotMenuIndex == index)
            {
                slotMenuIndex = -1;
                holdId = -1;
                return;
            }

            slotMenuIndex = hotbar[index].Occupied ? index : -1;
            holdId = -1;
        }

        /// <summary>
        /// Slot mini-menu: quick part sizes right at the panel (the same editors
        /// as in the inventory), or brief stats for an engine. It lives while
        /// the inventory window is open: cursor and input are shared, and window
        /// controls under the menu become inert (controlsActive), so clicks go
        /// to the menu.
        /// </summary>
        private void DrawSlotMenu()
        {
            if (slotMenuIndex < 0 || !open)
            {
                return;
            }

            HotSlot slot = hotbar[slotMenuIndex];
            if (!slot.Occupied)
            {
                slotMenuIndex = -1;
                return;
            }

            int card = CardIndexFor(slot.Preset);
            if (card < 0)
            {
                slotMenuIndex = -1;
                return;
            }

            PartKind kind = slot.Preset.Kind;
            bool tank = kind == PartKind.FuelTank;
            bool rcs = kind == PartKind.RcsBlock || kind == PartKind.Fairing;
            bool hullRing = PartCatalog.IsHullRing(kind);
            bool shelf = kind == PartKind.Shelf;
            bool floor = kind == PartKind.Floor;
            bool hullCap = kind == PartKind.HullCap || kind == PartKind.Porthole;
            bool chair = kind == PartKind.Chair;
            bool tv = kind == PartKind.Tv;
            bool joystick = kind == PartKind.Joystick;
            bool hasSize = kind != PartKind.Engine && kind != PartKind.Shelf
                && kind != PartKind.Floor && kind != PartKind.HullCap && kind != PartKind.Porthole
                && kind != PartKind.Chair && kind != PartKind.Ladder
                && kind != PartKind.Tv && kind != PartKind.Joystick && !rcs && !hullRing;
            int editors = tank ? (slot.Preset.Form == TankForm.Cone ? 3 : 2) : (hullRing ? 2 : 1);
            float bodyH = hasSize || rcs || hullRing
                ? (tank ? ShapeRowHeight + LoadRowHeight(PropellantLoads.All.Count) : 0f)
                    + (editors * EditorHeight)
                : 3f * 26f;
            float menuH = 46f + bodyH + 16f;

            Rect slotRect = HotbarSlotRect(slotMenuIndex);
            float x = Mathf.Clamp(slotRect.center.x - (SlotMenuWidth * 0.5f), 12f, uiWidth - SlotMenuWidth - 12f);
            float y = Mathf.Max(12f, PlateRect().y - menuH - 50f);
            var menu = new Rect(x, y, SlotMenuWidth, menuH);

            // An LMB click outside the menu closes it (menu buttons don't consume the event).
            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && !menu.Contains(e.mousePosition))
            {
                slotMenuIndex = -1;
                holdId = -1;
                return;
            }

            SetColor(BuilderSkin.Shadow);
            GUI.Box(Expand(menu, 16f), GUIContent.none, BuilderSkin.Glow);
            SetColor(Color.white);
            GUI.Box(menu, GUIContent.none, BuilderSkin.Window);

            controlsActive = true;                    // menu focused: window inert
            float px = menu.x + 16f;
            float pw = menu.width - 32f;
            float py = menu.y + 12f;

            GUI.Label(new Rect(px, py, pw, 22f),
                PartCatalog.DisplayName(kind, EngineSpecFor(slot.Preset)), BuilderSkin.NameText);
            py += 26f;
            DrawSolid(new Rect(px, py, pw, 1f), BuilderSkin.Line);
            py += 8f;

            PartPreset preset = slot.Preset;
            PartPreset before = preset;
            if (tank)
            {
                DrawShapeRow(px, ref py, pw, ref preset, slot, card);
                DrawLoadRow(px, ref py, pw, ref preset, slot, card);
                bool cone = preset.Form == TankForm.Cone;
                DrawEditor(px, ref py, pw, "Длина бака", ref preset.Height,
                    PartCatalog.TankMinHeight, PartCatalog.TankMaxHeight, SlotMenuIdBase, "F1");
                // Edits are in DIAMETER (clearer for the player and matches the
                // capsule's "Ø" label); the preset stores the radius.
                float diameter = preset.Radius * 2f;
                DrawEditor(px, ref py, pw, cone ? "Диаметр низа" : "Диаметр бака", ref diameter,
                    PartCatalog.TankMinRadius * 2f, PartCatalog.TankMaxRadius * 2f, SlotMenuIdBase + 10, "F1");
                preset.Radius = diameter * 0.5f;
                if (cone)
                {
                    float topDiameter = preset.TopRadius * 2f;
                    DrawEditor(px, ref py, pw, "Диаметр верха", ref topDiameter,
                        PartCatalog.TankMinRadius * 2f, PartCatalog.TankMaxRadius * 2f, SlotMenuIdBase + 20, "F1");
                    preset.TopRadius = topDiameter * 0.5f;
                }
            }
            else if (rcs)
            {
                bool petals = kind == PartKind.Fairing;
                int count = petals ? FairingShell.ClampPetals(preset.Count) : RcsBlockPlacement.ClampCount(preset.Count);
                DrawCountEditor(px, ref py, pw, petals ? "Долек обтекателя" : "Блоков по кольцу", ref count, SlotMenuIdBase + 40, petals);
                preset.Count = count;
            }
            else if (hullRing)
            {
                // Diameter and height are part parameters off-ring: the node only
                // gives the ring its position and axis. On another ring the
                // diameter is the host's and locked — a hull stack stays one
                // tube. Height is the default for a plain click; the LEFT drag
                // overrides it at placement. Empty-hand RMB on the placed ring
                // seals/unseals.
                bool diameterLocked = RingDiameterLocked(slot);
                float diameter = diameterLocked || !preset.DiameterSet
                    ? RingEditorDiameter(slot, preset)
                    : preset.Radius * 2f;
                if (diameterLocked)
                {
                    DrawEditor(px, ref py, pw, "Диаметр кольца", ref diameter,
                        PartCatalog.HullRingMinRadius * 2f, PartCatalog.HullRingMaxRadius * 2f,
                        SlotMenuIdBase + 20, "F1", true);
                }
                else
                {
                    float diameterBefore = diameter;
                    DrawEditor(px, ref py, pw, "Диаметр кольца", ref diameter,
                        PartCatalog.HullRingMinRadius * 2f, PartCatalog.HullRingMaxRadius * 2f,
                        SlotMenuIdBase + 20, "F1");
                    if (Mathf.Abs(diameter - diameterBefore) > 1e-4f)
                    {
                        preset.Radius = diameter * 0.5f;
                        preset.DiameterSet = true;      // manual size off-ring
                    }
                }

                DrawEditor(px, ref py, pw, "Высота кольца", ref preset.Height,
                    PartCatalog.HullRingMinHeight, PartCatalog.HullRingMaxHeight, SlotMenuIdBase + 10, "F2");
            }
            else if (shelf)
            {
                AddRow(px, ref py, pw, "Установка", "внутренняя стенка кольца");
                AddRow(px, ref py, pw, "Дуга", PartCatalog.ShelfDefaultArc.ToString("F1") + " м по умолчанию");
                AddRow(px, ref py, pw, "Глубина", PartCatalog.ShelfDefaultDepth.ToString("F1") + " м · ЛКМ в кольце");
            }
            else if (floor)
            {
                AddRow(px, ref py, pw, "Установка", "внутри кольца, любой уровень");
                AddRow(px, ref py, pw, "Лаз", "Ø " + (PartCatalog.FloorDefaultHole * 2f).ToString("F1")
                    + " м по умолчанию");
                AddRow(px, ref py, pw, "ЛКМ в кольце", "←/→ поворот 90° · ↑/↓ размер");
            }
            else if (kind == PartKind.Porthole)
            {
                AddRow(px, ref py, pw, "Установка", "на верхнюю деталь стопки");
                AddRow(px, ref py, pw, "Окно", "ЛКМ ←/→ — диаметр стекла");
                AddRow(px, ref py, pw, "Масса", FormatMass(Builder.MetricsFor(preset).MassKg));
            }
            else if (hullCap)
            {
                AddRow(px, ref py, pw, "Установка", "на верхнюю деталь стопки");
                AddRow(px, ref py, pw, "Диаметр", "по верхней детали");
                AddRow(px, ref py, pw, "Масса", FormatMass(Builder.MetricsFor(preset).MassKg));
            }
            else if (chair)
            {
                AddRow(px, ref py, pw, "Установка", "внутри кольца, у стены или на настиле");
                AddRow(px, ref py, pw, "Ориентация", "глобальная, СКМ — поворот 90°");
                AddRow(px, ref py, pw, "Масса", FormatMass(Builder.MetricsFor(preset).MassKg));
            }
            else if (tv)
            {
                AddRow(px, ref py, pw, "Установка", "стенка кольца, кроме стекла");
                AddRow(px, ref py, pw, "Экран", "данные · ПКМ пустой рукой — навигация");
                AddRow(px, ref py, pw, "Изгиб", "по обводу кольца");
            }
            else if (joystick)
            {
                AddRow(px, ref py, pw, "Установка", "внутри кольца, на настиле или у стены");
                AddRow(px, ref py, pw, "Ориентация", "глобальная, СКМ — поворот 90°");
                AddRow(px, ref py, pw, "Управление", "ПКМ — рычаг · Alt в кресле — 6 клавиш");
            }
            else if (hasSize)
            {
                float diameter = preset.Radius * 2f;
                DrawEditor(px, ref py, pw, "Диаметр отделителя", ref diameter,
                    PartCatalog.SeparatorMinRadius * 2f, PartCatalog.SeparatorMaxRadius * 2f, SlotMenuIdBase, "F1");
                preset.Radius = diameter * 0.5f;
            }
            else
            {
                PartMetrics m = Builder.MetricsFor(preset);
                EngineSpec spec = EngineSpecFor(preset);
                AddRow(px, ref py, pw, "Масса", FormatMass(m.MassKg));
                AddRow(px, ref py, pw, "Тяга (вак.)", FormatThrust(spec));
                AddRow(px, ref py, pw, "Удельный импульс", FormatIsp(spec));
            }

            if (!SamePreset(before, preset))
            {
                ApplyPresetEdit(slot, card, preset);
            }

            controlsActive = open;
        }

        // ─── Drawing ───────────────────────────────────────────────────────

        private void OnGUI()
        {
            if (NavOverlayState.Open)
            {
                return;
            }

            if (Builder == null)
            {
                return;
            }

            SimulationRunner runner = Builder.Runner;
            if (runner == null)
            {
                return;
            }

            bool buildActive = runner.BuildMode && !Builder.PhysicsOn;
            bool returning = !runner.BuildMode && Builder.PhysicsOn;
            if (!buildActive && !returning)
            {
                return;
            }

            // In flight the ΔV panel lives on the ship tablet only: keep its numbers
            // ticking for the tablet, but do not draw it on the screen.
            if (!buildActive)
            {
                deltaVPanel.Hide();
            }

            // A fullscreen expanded tablet draws on top and owns the screen: the
            // builder UI is not drawn. The ΔV calculation must stay alive though —
            // the tablet reads the same Live/Plan (panel.Tick without drawing).
            if (ShipTablet.AnyExpanded)
            {
                deltaVPanel.Tick(Builder);
                return;
            }

            float scale = Mathf.Clamp(Screen.height / 1080f, 1f, 2f);
            Matrix4x4 previous = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            uiWidth = Screen.width / scale;
            uiHeight = Screen.height / scale;
            uiAlpha = 1f;
            BuilderSkin.Build();

            if (Event.current.type == EventType.MouseUp)
            {
                holdId = -1;                         // arrow button released
            }

            EventType et = Event.current.type;
            if ((et == EventType.MouseDown || et == EventType.ScrollWheel)
                && deltaVPanel.Captures(Event.current.mousePosition))
            {
                Event.current.Use();
            }

            if (buildActive)
            {
                // The blueprint hangar is a glass modal: the world should read
                // through it, but the builder HUD would smear across the glass.
                if (blueprintAnim <= 0.001f)
                {
                    DrawSummary();
                    DrawBuildHud();
                }

                if (openAnim <= 0.001f && blueprintAnim <= 0.001f)
                {
                    DrawHints();                     // the inventory has its own hint line
                }

                // The blueprint hangar is a full modal: it doesn't need the hotbar
                // or the ΔV rail behind it, and drawing them would leave clickable
                // controls under the dim layer.
                if (blueprintAnim > 0.001f)
                {
                    deltaVPanel.Tick(Builder);
                    DrawBlueprintWindow();
                }
                else
                {
                    // The time panel (T) is a modal that sits in the same bottom-center spot:
                    // while it is open it owns that area (input is blocked anyway).
                    if (!TimeControlPanel.IsOpen)
                    {
                        DrawHotbar();
                        DrawPickToast();
                    }

                    DrawRHold("Включение физики…");
                    if (openAnim > 0.001f)
                    {
                        DrawWindow();
                    }

                    deltaVPanel.Draw(Builder, uiWidth, uiHeight, uiAlpha);
                    DrawSlotMenu();
                    DrawDragIcon();
                    HandleDragRelease();
                }
            }
            else
            {
                DrawRHold("Возврат к стройке…");
                DrawPhysicsBanner();
                deltaVPanel.Tick(Builder);
            }

            GUI.color = Color.white;
            GUI.matrix = previous;
        }

        // ─── Hotbar ──────────────────────────────────────────────────────────

        /// <summary>Bounds of the hotbar row (slots + key numbers under them). No plate is drawn.</summary>
        private Rect PlateRect()
        {
            float total = (SlotSize * hotbar.Length) + (SlotGap * (hotbar.Length - 1));
            float h = SlotSize + SlotNumberRow;
            return new Rect((uiWidth - total) * 0.5f, uiHeight - h - 14f, total, h);
        }

        private Rect HotbarSlotRect(int index)
        {
            Rect plate = PlateRect();
            return new Rect(plate.x + (index * (SlotSize + SlotGap)), plate.y, SlotSize, SlotSize);
        }

        private void DrawHotbar()
        {
            Rect plate = PlateRect();
            Event current = Event.current;
            Vector2 mouse = current.mousePosition;

            DrawNamePlate(plate);

            for (int i = 0; i < hotbar.Length; i++)
            {
                Rect rect = HotbarSlotRect(i);
                bool selected = i == hotbarIndex;
                bool dropTarget = open && dragMoved && rect.Contains(mouse);
                bool hover = open && !Dragging && rect.Contains(mouse);
                HotSlot slot = hotbar[i];

                GUIStyle style = selected ? BuilderSkin.SlotSelected
                    : (dropTarget || hover) ? BuilderSkin.SlotHover : BuilderSkin.Slot;
                GUI.Box(rect, GUIContent.none, style);

                if (dropTarget)
                {
                    DrawOutline(Expand(rect, 1f), 2f, BuilderSkin.Accent);
                }

                if (slot.Occupied)
                {
                    const float inset = 7f;
                    var icon = new Rect(rect.x + inset, rect.y + inset, rect.width - (inset * 2f), rect.height - (inset * 2f));
                    bool lifted = dragMoved && dragFromHotbar == i;
                    SetColor(new Color(1f, 1f, 1f, lifted ? 0.3f : 1f));
                    Texture2D picture = slot.Icon != null ? slot.Icon : PartIcons.Get(slot.Preset.Kind, slot.Preset.EngineId);
                    GUI.DrawTexture(icon, picture, ScaleMode.ScaleToFit);
                    SetColor(Color.white);
                }

                // Key number UNDER the slot (bold white with an outline, readable on any scene).
                DrawOutlinedLabel(new Rect(rect.x, rect.yMax + 3f, rect.width, SlotNumberRow - 3f),
                    (i + 1).ToString(), BuilderSkin.SlotNumber);

                if (open && current.type == EventType.MouseDown && rect.Contains(mouse) && !Dragging)
                {
                    if (current.button == 1)
                    {
                        // RMB on a slot — the size mini-menu (a second RMB closes it).
                        ToggleSlotMenu(i);
                    }
                    else if (current.button == 0)
                    {
                        SetHotbarIndex(i);
                        if (slot.Occupied)
                        {
                            statsIndex = Mathf.Max(0, CardIndexFor(slot.Preset));
                            dragPreset = slot.Preset;
                            dragIcon = slot.Icon;
                            dragFromHotbar = i;
                            dragOrigin = mouse;
                            dragMoved = false;
                        }
                    }

                    current.Use();
                }
            }
        }

        // Toast above the hotbar: name and sizes of the selected part. Plain
        // text over a soft shadow — no plate, no window.
        private void DrawNamePlate(Rect plate)
        {
            HotSlot slot = hotbarIndex >= 0 ? hotbar[hotbarIndex] : null;
            if (slot == null || !slot.Occupied)
            {
                return;
            }

            float alpha = SlotNameAlpha();
            if (alpha <= 0.001f)
            {
                return;
            }

            PartPreset preset = slot.Preset;
            PartMetrics m = Builder.MetricsFor(preset);
            string dims = string.Empty;
            if (preset.Kind == PartKind.FuelTank)
            {
                // Diameters (Ø) everywhere — the capsule label is Ø too.
                dims = "L " + m.Height.ToString("F1") + " м  ·  Ø " + (m.Radius * 2f).ToString("F1") + " м";
                if (IsCone(m))
                {
                    dims = "L " + m.Height.ToString("F1") + " м  ·  Øниз "
                        + (m.Radius * 2f).ToString("F1") + " м  ·  Øверх " + (m.TopRadius * 2f).ToString("F1") + " м";
                }
            }
            else if (preset.Kind == PartKind.Separator)
            {
                dims = "Ø " + (m.Radius * 2f).ToString("F1") + " м";
            }
            else if (preset.Kind == PartKind.Fairing)
            {
                dims = FairingShell.PetalsLabel(FairingShell.ClampPetals(preset.Count));
            }
            else if (PartCatalog.IsHullRing(preset.Kind))
            {
                dims = "Ø " + (m.Radius * 2f).ToString("F1") + " м  ·  H " + m.Height.ToString("F2")
                    + (preset.Kind == PartKind.HullRingWindow
                        ? " м  ·  стекло в окнах  ·  ПКМ (пусто) — запаять/распаять"
                        : " м  ·  ПКМ (пусто) — запаять/распаять");
            }
            else if (preset.Kind == PartKind.Capsule)
            {
                dims = "Ø " + (m.Radius * 2f).ToString("F1") + " м  ·  H "
                    + m.Height.ToString("F1") + " м";
            }
            else if (preset.Kind == PartKind.Shelf)
            {
                dims = "дуга " + PartCatalog.ShelfDefaultArc.ToString("F1") + " м  ·  глубина "
                    + PartCatalog.ShelfDefaultDepth.ToString("F1") + " м";
            }
            else if (preset.Kind == PartKind.Floor)
            {
                dims = "Ø " + (m.Radius * 2f).ToString("F1") + " м  ·  лаз "
                    + (PartCatalog.FloorDefaultHole * 2f).ToString("F2") + " м";
            }
            else if (preset.Kind == PartKind.HullCap)
            {
                dims = "Ø " + (m.Radius * 2f).ToString("F1") + " м  ·  по кольцу";
            }
            else if (preset.Kind == PartKind.Porthole)
            {
                dims = "Ø " + (m.Radius * 2f).ToString("F1") + " м  ·  окно Ø "
                    + (PartCatalog.PortholeDefaultGlass(m.Radius) * 2f).ToString("F2") + " м";
            }
            else if (preset.Kind == PartKind.Chair)
            {
                PartCatalog.ChairTemplate chair = PartCatalog.Chair;
                dims = (chair != null ? chair.Width.ToString("F2") : "0,72") + " × "
                    + (chair != null ? chair.Depth.ToString("F2") : "0,84") + " м  ·  H "
                    + m.Height.ToString("F2") + " м";
            }
            else if (preset.Kind == PartKind.Ladder)
            {
                dims = "ширина " + (2f * Galilego.Spacecraft.LadderMesh.HalfWidth).ToString("F1")
                    + " м  ·  длина по протяжке";
            }
            else if (preset.Kind == PartKind.Tv)
            {
                dims = "экран 1,04 × 0,60 м  ·  изгиб по кольцу  ·  ПКМ (пусто) — данные / навигация";
            }
            else if (preset.Kind == PartKind.Joystick)
            {
                PartCatalog.JoystickTemplate joystick = PartCatalog.Joystick;
                dims = (joystick != null ? joystick.Width.ToString("F2") : "0,30") + " × "
                    + (joystick != null ? joystick.Depth.ToString("F2") : "0,30") + " м  ·  H "
                    + m.Height.ToString("F2") + " м  ·  Alt в кресле — 6 клавиш";
            }

            string name = PartCatalog.DisplayName(preset.Kind, EngineSpecFor(preset));
            if (preset.Kind == PartKind.FuelTank && IsCone(m))
            {
                name += " · конус";
            }

            if (preset.Kind == PartKind.FuelTank)
            {
                name += " · " + (preset.Load ?? PropellantLoads.Default).Id;
            }

            var nameContent = new GUIContent(name);
            var dimsContent = new GUIContent(dims);
            float nameW = BuilderSkin.HotbarNameText.CalcSize(nameContent).x;
            float dimsW = dims.Length > 0 ? BuilderSkin.HotbarDetailText.CalcSize(dimsContent).x : 0f;
            const float gap = 14f;
            float totalW = nameW + (dimsW > 0f ? gap + dimsW : 0f);
            const float h = 28f;
            float x = plate.center.x - (totalW * 0.5f);
            float y = plate.y - h - 12f;

            // No plate: the glyph stroke and shadow are the only backing.
            DrawHotbarText(new Rect(x, y, nameW + 2f, h), name,
                BuilderSkin.HotbarNameText, alpha, true);
            if (dimsW > 0f)
            {
                // Same baseline as the name, not the same box centre.
                DrawHotbarText(new Rect(x + nameW + gap, y + 3f, dimsW + 2f, h), dims,
                    BuilderSkin.HotbarDetailText, alpha, false);
            }

            SetColor(Color.white);
        }

        /// <summary>
        /// One line of the slot toast. The name follows the reference CSS:
        /// black stroke ~1.2 px, shadow 1 px right / 2 px down / 1.5 px blur,
        /// pure white fill. The dimensions get a lighter version so they stay
        /// readable without competing with the name.
        /// </summary>
        private void DrawHotbarText(Rect rect, string text, GUIStyle style, float alpha, bool title)
        {
            float stroke = title ? 0.8f : 0.45f;
            float strokeAlpha = title ? 0.95f : 0.55f;
            for (int i = 0; i < 8; i++)
            {
                float angle = i * (Mathf.PI * 2f / 8f);
                SetColor(new Color(0f, 0f, 0f, strokeAlpha * alpha));
                GUI.Label(new Rect(rect.x + (Mathf.Cos(angle) * stroke),
                    rect.y + (Mathf.Sin(angle) * stroke), rect.width, rect.height), text, style);
            }

            float blur = title ? 1.5f : 1f;
            float tap = title ? 0.18f : 0.10f;
            for (int i = 0; i < 8; i++)
            {
                float angle = i * (Mathf.PI * 2f / 8f);
                SetColor(new Color(0f, 0f, 0f, tap * alpha));
                GUI.Label(new Rect(rect.x + 1f + (Mathf.Cos(angle) * blur),
                    rect.y + 2f + (Mathf.Sin(angle) * blur), rect.width, rect.height), text, style);
            }

            SetColor(new Color(0f, 0f, 0f, (title ? 0.80f : 0.50f) * alpha));
            GUI.Label(new Rect(rect.x + 1f, rect.y + 2f, rect.width, rect.height), text, style);

            SetColor(new Color(1f, 1f, 1f, alpha));
            GUI.Label(rect, text, style);
        }

        // ─── Build aim HUD ───────────────────────────────────────────────────

        /// <summary>
        /// Compact box beside the reticle: what is in hand, whether it is
        /// connected, the two contacting diameters, and the next action. This
        /// is the part that turns snapping from a hidden rule into something the
        /// player can see and trust.
        /// </summary>
        private void DrawBuildHud()
        {
            if (openAnim > 0.01f || Builder.UiOpen || TimeControlPanel.IsOpen)
            {
                return;
            }

            SpacecraftBuilder.BuildAimInfo aim = Builder.Aim;
            if (!aim.Visible || string.IsNullOrEmpty(aim.Name))
            {
                return;
            }

            PartKind kind = Builder.SelectedPreset.Kind;
            if (kind == PartKind.Fairing || PartCatalog.IsHullRing(kind))
            {
                return;                              // their own HUDs already own the spot
            }
            if (hudTitle == null)
            {
                hudTitle = new GUIStyle(BuilderSkin.NameText)
                {
                    fontSize = 17,
                    clipping = TextClipping.Clip
                };
                hudBody = new GUIStyle(BuilderSkin.Body)
                {
                    fontSize = 14,
                    clipping = TextClipping.Clip
                };
                hudSub = new GUIStyle(BuilderSkin.Tiny)
                {
                    fontSize = 11,
                    clipping = TextClipping.Clip
                };
            }

            const float h = 112f;
            float w = Mathf.Min(442f, Mathf.Max(320f, (uiWidth * 0.5f) - 224f));
            var rect = new Rect((uiWidth * 0.5f) + 74f, (uiHeight * 0.5f) + 18f, w, h);

            SetColor(BuilderSkin.Shadow);
            GUI.Box(Expand(rect, 10f), GUIContent.none, BuilderSkin.Glow);
            SetColor(Color.white);
            GUI.Box(rect, GUIContent.none, BuilderSkin.Plate);

            float x = rect.x + 14f;
            float textW = rect.width - 28f;

            SetColor(new Color(0.92f, 0.94f, 0.97f, 1f));
            GUI.Label(new Rect(x, rect.y + 8f, textW, 24f), aim.Name, hudTitle);

            string status;
            Color statusColor;
            if (kind == PartKind.Shelf || kind == PartKind.Floor || kind == PartKind.Chair
                || kind == PartKind.Ladder || kind == PartKind.Tv || kind == PartKind.Joystick)
            {
                string label = kind == PartKind.Floor ? "ПОЛ"
                    : kind == PartKind.Chair ? "КРЕСЛО"
                        : kind == PartKind.Ladder ? "ЛЕСТНИЦА"
                            : kind == PartKind.Tv ? "ТЕЛЕВИЗОР"
                                : kind == PartKind.Joystick ? "ДЖОЙСТИК" : "ПОЛКА";
                status = aim.Valid
                    ? "● " + label + " · " + (aim.TargetName ?? "стенка кольца")
                    : "● НЕЛЬЗЯ · " + aim.Reason;
                statusColor = aim.Valid
                    ? new Color(0.55f, 0.95f, 0.68f, 1f)
                    : new Color(1f, 0.52f, 0.45f, 1f);
            }
            else if (aim.Connected)
            {
                status = "● СТЫКОВКА · " + aim.TargetName;
                statusColor = aim.Valid
                    ? new Color(0.55f, 0.95f, 0.68f, 1f)
                    : new Color(1f, 0.55f, 0.45f, 1f);
            }
            else if (aim.Valid)
            {
                status = kind == PartKind.RcsBlock
                    ? "● КОЛЬЦО РСУ · " + RcsBlockPlacement.ClampCount(Builder.SelectedPreset.Count) + " бл."
                    : "● УСТАНОВКА НА ПЛОЩАДКУ";
                statusColor = new Color(0.62f, 0.82f, 1f, 1f);
            }
            else
            {
                status = "● НЕЛЬЗЯ · " + aim.Reason;
                statusColor = new Color(1f, 0.52f, 0.45f, 1f);
            }

            SetColor(statusColor);
            GUI.Label(new Rect(x, rect.y + 34f, textW, 22f), status, hudBody);

            if (kind == PartKind.Floor)
            {
                // The floor has no stack sizes: its two live numbers are the hatch
                // diameter and where the hatch sits on the quarter-turn ring.
                SetColor(new Color(0.62f, 0.65f, 0.70f, 1f));
                GUI.Label(new Rect(x, rect.y + 58f, textW, 20f),
                    "лаз Ø " + aim.FloorHole.ToString("F2") + " м  ·  по кругу "
                        + Mathf.RoundToInt(aim.FloorAngleDeg) + "°", hudSub);
            }

            if (aim.Connected)
            {
                float diff = Mathf.Abs(aim.Diameter - aim.NodeDiameter);
                string sizes = "Ø " + aim.Diameter.ToString("F2") + " м  →  узел Ø "
                    + aim.NodeDiameter.ToString("F2") + " м";
                if (aim.Fitted)
                {
                    sizes += "   ·   подогнано";
                    SetColor(new Color(0.55f, 0.95f, 0.68f, 1f));
                }
                else if (aim.CanFit && diff > 0.03f)
                {
                    sizes += "   ·   Shift — подогнать";
                    SetColor(new Color(1f, 0.80f, 0.40f, 1f));
                }
                else
                {
                    SetColor(new Color(0.62f, 0.65f, 0.70f, 1f));
                }

                GUI.Label(new Rect(x, rect.y + 58f, textW, 20f), sizes, hudSub);
            }

            bool leftShapes = SpacecraftBuilder.HasLeftSizeDrag(kind);
            SetColor(new Color(0.62f, 0.65f, 0.70f, 1f));
            GUI.Label(new Rect(x, rect.y + 84f, textW, 18f),
                "ПКМ — поставить   ·   "
                    + (leftShapes ? "ЛКМ — форма   ·   " : string.Empty)
                    + "СКМ — поворот 90°   ·   Alt+ПКМ — удалить", hudSub);
            SetColor(Color.white);
        }

        /// <summary>Short "took this part" plate above the hotbar after the middle-click picker.</summary>
        private void DrawPickToast()
        {
            if (string.IsNullOrEmpty(pickToast) || Time.unscaledTime >= pickToastUntil)
            {
                return;
            }

            float fade = Mathf.Clamp01((pickToastUntil - Time.unscaledTime) / 0.35f);
            Vector2 size = BuilderSkin.PillText.CalcSize(new GUIContent(pickToast));
            Rect plate = PlateRect();
            var rect = new Rect(plate.center.x - ((size.x + 34f) * 0.5f), plate.y - 82f,
                size.x + 34f, 30f);

            SetColor(new Color(1f, 1f, 1f, fade));
            GUI.Box(rect, GUIContent.none, BuilderSkin.Pill);
            GUI.Label(rect, pickToast, BuilderSkin.PillText);
            SetColor(Color.white);
        }

        // ─── Hints and summary ──────────────────────────────────────────────

        /// <summary>One line of the reference card: raised keys and outlined target tags.</summary>
        private sealed class HintRow
        {
            public readonly string Label;
            public readonly string[] Keys;
            public readonly string[] Tags;

            public HintRow(string label, string[] keys, params string[] tags)
            {
                Label = label;
                Keys = keys;
                Tags = tags;
            }
        }

        /// <summary>A titled block of the reference card.</summary>
        private sealed class HintGroup
        {
            public readonly string Title;
            public readonly HintRow[] Rows;

            public HintGroup(string title, params HintRow[] rows)
            {
                Title = title;
                Rows = rows;
            }
        }

        /// <summary>
        /// Grouped by what the player is doing (assembly / part / interface),
        /// not by device: "ПКМ" appears in three groups and is read where it is
        /// needed. Keyboard, mouse and mode keys sit together by task.
        /// </summary>
        private static readonly HintGroup[] HintGroups =
        {
            new HintGroup("СБОРКА",
                new HintRow("Поставить", new[] { "ПКМ" }),
                new HintRow("Форма детали в руке", new[] { "ЛКМ", "←/→", "↑/↓" }),
                new HintRow("Поворот детали в руке", new[] { "СКМ", "←/→", "↑/↓" }),
                new HintRow("Подогнать Ø к стыку", new[] { "Shift" }),
                new HintRow("Взять деталь (короткий СКМ)", new[] { "СКМ" }),
                new HintRow("Удалить по прицелу", new[] { "Alt", "ПКМ" }),
                new HintRow("Отменить / повторить", new[] { "Ctrl+Z/Y" }),
                new HintRow("Пустой рукой: лайнер", new[] { "ПКМ" }),
                new HintRow("Пустой рукой: ТВ данные / навигация", new[] { "ПКМ" }),
                new HintRow("Пустой рукой: ширина стекла", new[] { "ЛКМ", "←/→" })),
            new HintGroup("ДЕТАЛЬ",
                new HintRow("Размеры слота", new[] { "ПКМ" }, "слот"),
                new HintRow("Выбор слота", new[] { "Колесо" }),
                new HintRow("РСУ: блоков в кольце", new[] { "X", "Z" })),
            new HintGroup("ИНТЕРФЕЙС",
                new HintRow("Инвентарь и схема", new[] { "I" }),
                new HintRow("Чертежи (ангар)", new[] { "B" }),
                new HintRow("Физика (удерж. 1 с)", new[] { "R" }),
                new HintRow("Курсор (удерж.)", new[] { "Ctrl" }),
                new HintRow("Точка центра масс", new[] { "C" }),
                new HintRow("Скрыть подсказки", new[] { "H" }))
        };

        private const float HintRowHeight = 22f;
        private const float HintKeyHeight = 20f;
        private const float HintTagHeight = 17f;
        private const float HintSectionHeight = 16f;
        private const float HintHeadHeight = 36f;
        private const float HintPad = 16f;
        private const float HintKeyGap = 3f;

        private static float HintPanelHeight()
        {
            float h = HintHeadHeight + 7f + 10f;
            for (int i = 0; i < HintGroups.Length; i++)
            {
                h += HintSectionHeight + (HintGroups[i].Rows.Length * HintRowHeight);
                if (i < HintGroups.Length - 1)
                {
                    h += 7f;
                }
            }

            return h;
        }

        private static float HintKeyWidth(string text)
        {
            return Mathf.Max(24f, BuilderSkin.HintKeyText.CalcSize(new GUIContent(text)).x + 16f);
        }

        private static float HintTagWidth(string text)
        {
            return Mathf.Max(22f, BuilderSkin.HintTagText.CalcSize(new GUIContent(text)).x + 12f);
        }

        private static float HintKeysWidth(HintRow row)
        {
            float w = 0f;
            for (int i = 0; i < row.Keys.Length; i++)
            {
                w += HintKeyWidth(row.Keys[i]) + HintKeyGap;
            }

            for (int i = 0; i < row.Tags.Length; i++)
            {
                w += HintTagWidth(row.Tags[i]) + HintKeyGap;
            }

            return Mathf.Max(0f, w - HintKeyGap);
        }

        private void DrawHints()
        {
            if (hintsHidden)
            {
                DrawHintsRestore();
                return;
            }

            // The card is laid out by measured text, not by fixed numbers: the
            // technical face (Bahnschrift) has its own metrics, and the longest
            // line must never clip.
            float keyCol = 0f;
            float labelW = 0f;
            for (int g = 0; g < HintGroups.Length; g++)
            {
                HintRow[] rows = HintGroups[g].Rows;
                for (int r = 0; r < rows.Length; r++)
                {
                    keyCol = Mathf.Max(keyCol, HintKeysWidth(rows[r]));
                    labelW = Mathf.Max(labelW, BuilderSkin.HintLabel.CalcSize(new GUIContent(rows[r].Label)).x);
                }
            }

            float panelW = Mathf.Clamp((HintPad * 2f) + keyCol + 12f + labelW, 300f, 400f);
            float panelH = HintPanelHeight();

            // The card sits down like a panel lighting up: 7 px slide + fade in
            // 160 ms, the same "instrument settling" as the inventory window.
            float intro = Mathf.Clamp01((Time.unscaledTime - hintsShownAt) / 0.16f);
            if (hintsShownAt < -10f)
            {
                intro = 1f;
            }

            float eased = 1f - ((1f - intro) * (1f - intro) * (1f - intro));
            float prevAlpha = uiAlpha;
            uiAlpha *= eased;
            float slide = (1f - eased) * 7f;

            var panel = new Rect(16f, uiHeight - panelH - 16f + slide, panelW, panelH);
            SetColor(BuilderSkin.Shadow);
            GUI.Box(Expand(panel, 8f), GUIContent.none, BuilderSkin.HintShadow);
            SetColor(Color.white);
            GUI.Box(panel, GUIContent.none, BuilderSkin.HintPanel);

            // Margin rail: a 3 px procedure bar in the header continues as a
            // 1 px rule with an orange tick at every section — the one detail
            // that makes this a reference card and not another dark list.
            DrawSolid(new Rect(panel.x + 7f, panel.y + 12f, 3f, 12f), BuilderSkin.Highlight);
            DrawSolid(new Rect(panel.x + 8f, panel.y + HintHeadHeight, 1f, panelH - HintHeadHeight - 10f),
                new Color(1f, 1f, 1f, 0.055f));
            GUI.Label(new Rect(panel.x + HintPad, panel.y + 7f, panelW - 70f, 20f),
                "УПРАВЛЕНИЕ", BuilderSkin.HintTitle);
            DrawSolid(new Rect(panel.x + 7f, panel.y + HintHeadHeight - 2f, panelW - 23f, 1f),
                new Color(1f, 1f, 1f, 0.07f));

            var hide = new Rect(panel.xMax - 34f, panel.y + 7f, 22f, 22f);
            if (HintButton(hide, BuilderSkin.Cross, 10f))
            {
                hintsHidden = true;
            }

            float y = panel.y + HintHeadHeight + 7f;
            float labelX = panel.x + HintPad + keyCol + 12f;
            float labelWidth = panel.xMax - HintPad - labelX;
            for (int g = 0; g < HintGroups.Length; g++)
            {
                HintGroup group = HintGroups[g];

                // Section: orange tick on the rail, muted caps, hairline to the edge.
                DrawSolid(new Rect(panel.x + 7f, y + 3f, 3f, 10f),
                    new Color(BuilderSkin.Highlight.r, BuilderSkin.Highlight.g, BuilderSkin.Highlight.b, 0.95f));
                GUI.Label(new Rect(panel.x + HintPad, y, 200f, HintSectionHeight),
                    group.Title, BuilderSkin.HintSection);

                float titleW = BuilderSkin.HintSection.CalcSize(new GUIContent(group.Title)).x;
                float ruleX = panel.x + HintPad + titleW + 8f;
                float ruleW = panel.xMax - HintPad - ruleX;
                if (ruleW > 2f)
                {
                    DrawSolid(new Rect(ruleX, y + 8f, ruleW, 1f), new Color(1f, 1f, 1f, 0.075f));
                }

                y += HintSectionHeight;
                for (int r = 0; r < group.Rows.Length; r++)
                {
                    HintRow row = group.Rows[r];
                    float x = panel.x + HintPad;
                    for (int k = 0; k < row.Keys.Length; k++)
                    {
                        float w = HintKeyWidth(row.Keys[k]);
                        var cap = new Rect(x, y + ((HintRowHeight - HintKeyHeight) * 0.5f), w, HintKeyHeight);
                        GUI.Box(cap, GUIContent.none, BuilderSkin.HintKey);
                        GUI.Label(cap, row.Keys[k], BuilderSkin.HintKeyText);
                        x += w + HintKeyGap;
                    }

                    for (int k = 0; k < row.Tags.Length; k++)
                    {
                        float w = HintTagWidth(row.Tags[k]);
                        var tag = new Rect(x, y + ((HintRowHeight - HintTagHeight) * 0.5f), w, HintTagHeight);
                        GUI.Box(tag, GUIContent.none, BuilderSkin.HintTag);
                        GUI.Label(tag, row.Tags[k], BuilderSkin.HintTagText);
                        x += w + HintKeyGap;
                    }

                    GUI.Label(new Rect(labelX, y, labelWidth, HintRowHeight),
                        row.Label, BuilderSkin.HintLabel);
                    y += HintRowHeight;
                }

                if (g < HintGroups.Length - 1)
                {
                    y += 7f;
                }
            }

            SetColor(Color.white);
            uiAlpha = prevAlpha;
        }

        /// <summary>Collapsed "Hints" tab in place of the hidden card.</summary>
        private void DrawHintsRestore()
        {
            const string title = "Подсказки";
            float capW = HintKeyWidth("H");
            float textW = BuilderSkin.HintChipText.CalcSize(new GUIContent(title)).x;
            float w = 9f + 2f + 5f + capW + 8f + textW + 14f;
            var rect = new Rect(16f, uiHeight - 46f, w, 30f);

            bool interactive = Cursor.lockState != CursorLockMode.Locked;
            bool hover = interactive && rect.Contains(Event.current.mousePosition);

            SetColor(BuilderSkin.Shadow);
            GUI.Box(Expand(rect, 8f), GUIContent.none, BuilderSkin.HintShadow);
            SetColor(Color.white);
            GUI.Box(rect, GUIContent.none, hover ? BuilderSkin.HintPanelHover : BuilderSkin.HintPanel);
            DrawSolid(new Rect(rect.x + 9f, rect.y + 9f, 2f, 12f), BuilderSkin.Highlight);

            var mark = new Rect(rect.x + 16f, rect.y + 5f, capW, 20f);
            GUI.Box(mark, GUIContent.none, BuilderSkin.HintKey);
            GUI.Label(mark, "H", BuilderSkin.HintKeyText);
            GUI.Label(new Rect(mark.xMax + 8f, rect.y, textW + 2f, rect.height),
                title, BuilderSkin.HintChipText);

            Event e = Event.current;
            if (interactive && e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
            {
                hintsShownAt = Time.unscaledTime;
                hintsHidden = false;
                e.Use();
            }
        }

        /// <summary>Quiet close cross in the card corner: hover lights a square, nothing else.</summary>
        private bool HintButton(Rect rect, Texture2D icon, float iconSize)
        {
            Event e = Event.current;
            bool interactive = Cursor.lockState != CursorLockMode.Locked;
            bool hover = interactive && rect.Contains(e.mousePosition);

            if (hover)
            {
                SetColor(Color.white);
                GUI.Box(rect, GUIContent.none, BuilderSkin.HintClose);
            }

            SetColor(hover
                ? new Color(0.94f, 0.95f, 0.97f, 1f)
                : new Color(0.62f, 0.65f, 0.69f, 0.95f));
            GUI.DrawTexture(new Rect(rect.center.x - (iconSize * 0.5f), rect.center.y - (iconSize * 0.5f),
                iconSize, iconSize), icon);
            SetColor(Color.white);

            if (interactive && e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
            {
                e.Use();
                return true;
            }

            return false;
        }

        // Top plate: part count, mass and stack height.
        private void DrawSummary()
        {
            var parts = Builder.Parts;
            if (parts == null || parts.Count == 0)
            {
                return;
            }

            double mass = 0d;
            float low = float.MaxValue;
            float high = float.MinValue;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart part = parts[i];
                mass += part.Metrics.MassKg;
                low = Mathf.Min(low, BuildMath.PartMinY(part));
                high = Mathf.Max(high, BuildMath.PartMaxY(part));
            }

            string text = "<b>" + parts.Count + "</b> дет.   ·   <b>" + FormatMass(mass) + "</b>   ·   высота <b>"
                + Mathf.Max(0f, high - low).ToString("F1") + " м</b>";
            Vector2 size = BuilderSkin.PillText.CalcSize(new GUIContent(text));
            float w = size.x + 40f;
            var rect = new Rect((uiWidth - w) * 0.5f, 18f, w, 34f);
            SetColor(BuilderSkin.Shadow);
            GUI.Box(Expand(rect, 10f), GUIContent.none, BuilderSkin.Glow);
            SetColor(Color.white);
            GUI.Box(rect, GUIContent.none, BuilderSkin.Pill);
            GUI.Label(rect, text, BuilderSkin.PillText);

            DrawComChip(rect.xMax + 10f, rect.y, rect.height);
        }

        /// <summary>
        /// Кнопка-чип «ЦМ» у сводки: включает маркер центра масс (то же, что
        /// клавиша C). Только стройка: с запуском физики маркер гаснет сам.
        /// Жмётся при свободном курсоре — в инвентаре или с зажатым Ctrl.
        /// </summary>
        private void DrawComChip(float x, float y, float h)
        {
            bool on = CenterOfMassMarker.Visible;
            string text = on ? "ЦМ · ВКЛ" : "ЦМ · ВЫКЛ";
            Vector2 size = BuilderSkin.PillText.CalcSize(new GUIContent(text));
            var rect = new Rect(x, y, size.x + 34f, h);

            Event e = Event.current;
            bool interactive = Cursor.lockState != CursorLockMode.Locked;
            bool hover = interactive && rect.Contains(e.mousePosition);

            SetColor(BuilderSkin.Shadow);
            GUI.Box(Expand(rect, 10f), GUIContent.none, BuilderSkin.Glow);
            SetColor(Color.white);
            GUI.Box(rect, GUIContent.none,
                on ? BuilderSkin.StepActive : (hover ? BuilderSkin.SlotHover : BuilderSkin.Pill));
            GUI.Label(rect, text, BuilderSkin.PillText);

            if (interactive && e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
            {
                CenterOfMassMarker.Toggle();
                e.Use();
            }
        }

        private void DrawRHold(string caption)
        {
            float progress = Builder.RHoldProgress;
            if (progress <= 0.001f)
            {
                return;
            }

            Rect plate = PlateRect();
            var bar = new Rect(plate.center.x - 130f, plate.y - 96f, 260f, 14f);
            GUI.Label(new Rect(bar.x, bar.y - 24f, bar.width, 20f), caption, BuilderSkin.NameTextCenter);
            GUI.Box(bar, GUIContent.none, BuilderSkin.Track);

            // Fill: full plate clipped by a group to the required width.
            float fillW = Mathf.Max(14f, bar.width * Mathf.Clamp01(progress));
            GUI.BeginGroup(new Rect(bar.x, bar.y, fillW, bar.height));
            SetColor(BuilderSkin.Accent);
            GUI.Box(new Rect(0f, 0f, bar.width, bar.height), GUIContent.none, BuilderSkin.StepActive);
            SetColor(Color.white);
            GUI.EndGroup();
        }

        private void DrawPhysicsBanner()
        {
            const string text = "Физика включена   ·   удерживайте <b>R</b> (1 с), чтобы вернуться к стройке";
            Vector2 size = BuilderSkin.PillText.CalcSize(new GUIContent(text));
            float w = size.x + 64f;
            var rect = new Rect((uiWidth - w) * 0.5f, uiHeight - 62f, w, 38f);
            SetColor(BuilderSkin.Shadow);
            GUI.Box(Expand(rect, 12f), GUIContent.none, BuilderSkin.Glow);
            SetColor(Color.white);
            GUI.Box(rect, GUIContent.none, BuilderSkin.Pill);

            float pulse = 0.55f + (0.45f * Mathf.Sin(Time.unscaledTime * 4f));
            SetColor(new Color(BuilderSkin.Good.r, BuilderSkin.Good.g, BuilderSkin.Good.b, pulse));
            GUI.DrawTexture(new Rect(rect.x + 18f, rect.y + 14f, 10f, 10f), BuilderSkin.Dot);
            SetColor(Color.white);
            GUI.Label(new Rect(rect.x + 24f, rect.y, rect.width - 24f, rect.height), text, BuilderSkin.PillText);
        }

        // ─── Inventory window ──────────────────────────────────────────────────

        private void DrawWindow()
        {
            float eased = 1f - ((1f - openAnim) * (1f - openAnim));
            uiAlpha = eased;

            // While the slot mini-menu is open, the window controls are inert:
            // clicks under the menu must reach the menu, not the window cards/editors.
            controlsActive = open && slotMenuIndex < 0;

            // The window never leaves the screen (clamped to the viewport) and
            // never grows to fit the content: overflow scrolls in the right column.
            float winW = Mathf.Max(640f, uiWidth - WindowLeftMargin - WindowRightReserve);
            float winTop = Mathf.Max(WindowTop, uiHeight * 0.065f);
            float winH = Mathf.Max(WindowMinHeight,
                Mathf.Min(uiHeight * WindowHeightFraction, uiHeight - WindowBottomReserve - winTop));
            float slide = (1f - eased) * 18f;
            var win = new Rect(WindowLeftMargin, winTop + slide, winW, winH);

            SetColor(BuilderSkin.Shadow);
            GUI.Box(Expand(win, 26f), GUIContent.none, BuilderSkin.Glow);
            SetColor(Color.white);

            const float pad = 14f;
            float rightW = Mathf.Clamp(win.width * 0.26f, 380f, 520f);
            rightW = Mathf.Min(rightW, win.width - 360f);
            float rightX = win.xMax - pad - rightW;

            // The window is ONE plate with the filter tabs as its teeth — the saved-rocket
            // sheet's rule. Draw the plate first (the strip paints its rim, fill and tabs),
            // then everything that lives on it. The tabs stand ABOVE the plate's top edge,
            // so nothing is drawn behind them: the only horizontal line in that band is the
            // plate's own edge between them.
            DrawFilterStrip(win);

            // Search (or history controls for the vessel scheme) on the plate, top right.
            var searchRect = new Rect(rightX, win.y + pad, rightW, TabHeight);
            bool schematic = tabIndex == SchematicTab;
            if (schematic)
            {
                GUI.FocusControl(null);
                searchFocused = false;
                DrawHistoryButtons(searchRect);
            }
            else
            {
                DrawSearch(searchRect);
            }

            float bodyY = win.y + pad + TabHeight;
            float bodyH = win.yMax - pad - bodyY;
            var grid = new Rect(win.x + pad, bodyY, rightX - pad - (win.x + pad), bodyH);
            var stats = new Rect(rightX, bodyY, rightW, bodyH);
            var schematicPanel = new Rect(win.x + pad, bodyY, win.width - (pad * 2f), bodyH);

            if (schematic)
            {
                DrawSchematic(schematicPanel, false);
            }
            else
            {
                schematicHovered = false;
                DrawGrid(grid, false);
                DrawStats(stats);
            }

            DrawFooter(win);
            if (!schematic)
            {
                DrawCellTooltip();
            }

            uiAlpha = 1f;
            GUI.color = Color.white;
        }

        // ─── Tabs, search, footer ────────────────────────────────────────

        /// <summary>Which tab a part kind lives in (0 = ВСЕ is handled by the caller).</summary>
        private static bool InTab(int tab, PartKind kind)
        {
            switch (tab)
            {
                case 1: return kind == PartKind.Engine || kind == PartKind.RcsBlock;
                case 2: return kind == PartKind.FuelTank;
                case 3: return kind == PartKind.Separator || kind == PartKind.Capsule
                    || kind == PartKind.Fairing || PartCatalog.IsHullRing(kind)
                    || kind == PartKind.Shelf || kind == PartKind.Floor
                    || kind == PartKind.HullCap || kind == PartKind.Porthole || kind == PartKind.Chair
                    || kind == PartKind.Ladder || kind == PartKind.Tv
                    || kind == PartKind.Joystick;
                default: return true;
            }
        }

        private bool MatchesSearch(CatalogEntry entry)
        {
            if (string.IsNullOrWhiteSpace(search))
            {
                return true;
            }

            EngineSpec spec = EngineSpecFor(entry);
            string hay = (PartCatalog.DisplayName(entry.Kind, spec) + " " + KindLabel(entry.Kind, spec)).ToLowerInvariant();
            return hay.Contains(search.Trim().ToLowerInvariant());
        }

        // Filter strip: the window plate and its tabs are ONE silhouette — the same rule
        // as the saved-rocket sheet. The active tab rises 44 px, the idle ones 30 px, and
        // all of them stand ABOVE the plate: the rim runs around the union (plate first,
        // teeth over it), so a tab never carries a line at its foot and there is no frame
        // behind the buttons, only the plate's own edge between them.
        private const float FilterTabRise = 44f;
        private const float FilterTabDrop = 14f;
        private const float FilterToothDepth = 28f;
        private const float FilterTabGap = 8f;    // the tabs are teeth of one plate: a narrow seam
        private const float FilterTabInset = 18f;
        private const float FilterTabPadding = 40f; // 20 px either side of the caption
        private const float FilterTabMinWidth = 56f;

        private void DrawFilterStrip(Rect plate)
        {
            Event e = Event.current;
            int count = TabNames.Length;

            Color rim = new Color(0.42f, 0.45f, 0.49f, 0.75f);
            float riseActive = FilterTabRise;
            float riseIdle = riseActive - FilterTabDrop;

            var teeth = new Rect[count];
            var faces = new Rect[count];
            float x = plate.x + FilterTabInset;
            for (int i = 0; i < count; i++)
            {
                // The tab is as wide as its caption needs: the strip reads as a row of
                // labels, not as five identical buttons with a lot of air around them.
                float w = Mathf.Max(FilterTabMinWidth,
                    BuilderSkin.TabText.CalcSize(new GUIContent(TabNames[i])).x + FilterTabPadding);
                float rise = i == tabIndex ? riseActive : riseIdle;
                faces[i] = new Rect(x, plate.y - rise, w, rise);
                teeth[i] = new Rect(x, plate.y - rise, w, rise + FilterToothDepth);
                x += w + FilterTabGap;
            }

            // Rims of the union first: the plate's edge, then the teeth over it. The
            // plate's fill goes on top of the teeth rims (their vertical edges stop at
            // the plate edge), and the teeth fills go last — they cover the plate's edge
            // under each tab, leaving it visible only between them.
            DrawFlatWindow(Expand(plate, 1.5f), rim);
            for (int i = 0; i < count; i++)
            {
                DrawFlatTooth(Expand(teeth[i], 1.5f), rim);
            }

            DrawFlatWindow(plate, BpPanel);
            for (int i = 0; i < count; i++)
            {
                DrawFlatTooth(teeth[i], BpPanel);
            }

            for (int i = 0; i < count; i++)
            {
                bool over = controlsActive && !Dragging && faces[i].Contains(e.mousePosition);
                if (over)
                {
                    // Open-bottomed face: the hover highlight melts into the plate too.
                    DrawFlatTabFace(faces[i], new Color(1f, 1f, 1f, 0.05f));
                }

                GUI.Label(faces[i], TabNames[i], BuilderSkin.TabText);

                if (over && e.type == EventType.MouseDown && e.button == 0)
                {
                    tabIndex = i;
                    gridScroll = 0f;
                    schematicScroll = 0f;
                    e.Use();
                }
            }
        }

        private void DrawSearch(Rect rect)
        {
            if (releaseSearchFocus)
            {
                GUI.FocusControl(null);
                releaseSearchFocus = false;
            }

            Event e = Event.current;
            GUI.Box(rect, GUIContent.none, BuilderSkin.SearchBox);

            // A click anywhere outside the field takes the keyboard focus away.
            if (e.type == EventType.MouseDown && !rect.Contains(e.mousePosition))
            {
                GUI.FocusControl(null);
            }

            GUI.SetNextControlName(SearchControl);
            search = GUI.TextField(rect, search, 40, BuilderSkin.SearchField);
            searchFocused = open && GUI.GetNameOfFocusedControl() == SearchControl;

            if (string.IsNullOrEmpty(search) && !searchFocused)
            {
                GUI.Label(new Rect(rect.x + 14f, rect.y, rect.width - 60f, rect.height), "Поиск ...", BuilderSkin.SearchPlaceholder);
            }

            SetColor(new Color(0.72f, 0.74f, 0.77f, 1f));
            GUI.DrawTexture(new Rect(rect.xMax - 36f, rect.center.y - 11f, 22f, 22f), BuilderSkin.Search);
            SetColor(Color.white);
        }

        /// <summary>
        /// Under the window: hint and part counter on the left, "Clear" and
        /// "Close" on the right (the close tab hangs under the window corner).
        /// </summary>
        private void DrawFooter(Rect win)
        {
            var closeRect = new Rect(win.xMax - 160f, win.yMax + 4f, 160f, 40f);
            var clearRect = new Rect(closeRect.x - 12f - 190f, closeRect.y, 190f, 40f);

            string hint = tabIndex == SchematicTab
                ? "Клик — выделить деталь · × — удалить · Ctrl+Z / Ctrl+Y — отменить / повторить"
                : "Перетащите деталь в нижнюю панель · двойной клик — в свободный слот      Поставлено: "
                    + Builder.Parts.Count;
            DrawOutlinedLabel(new Rect(win.x + 6f, win.yMax + 6f, clearRect.x - win.x - 18f, 36f),
                hint, BuilderSkin.Muted);

            if (DrawTextButton(clearRect, "Очистить площадку", BuilderSkin.Danger, BuilderSkin.DangerHover, BuilderSkin.DangerButtonText))
            {
                Builder.ClearAll();
            }

            if (DrawTextButton(closeRect, "ЗАКРЫТЬ", BuilderSkin.Tab, BuilderSkin.TabHover, BuilderSkin.TabText))
            {
                SetOpen(false);
            }
        }

        // ─── Vessel scheme (management tab) ─────────────────────────────────

        private bool DrawActionButton(Rect rect, string text, bool enabled)
        {
            if (!enabled)
            {
                GUI.Box(rect, GUIContent.none, BuilderSkin.StepDisabled);
                GUI.Label(rect, text, BuilderSkin.MutedCenter);
                return false;
            }

            return DrawTextButton(rect, text, BuilderSkin.Tab, BuilderSkin.TabHover, BuilderSkin.ButtonText);
        }

        /// <summary>Undo/redo pair over the right column while the scheme tab is open.</summary>
        private void DrawHistoryButtons(Rect rect)
        {
            float w = (rect.width - 8f) * 0.5f;
            var undo = new Rect(rect.x, rect.y, w, rect.height);
            var redo = new Rect(rect.x + w + 8f, rect.y, w, rect.height);
            if (DrawActionButton(undo, "ОТМЕНИТЬ", Builder.CanUndo))
            {
                Builder.Undo();
            }

            if (DrawActionButton(redo, "ПОВТОРИТЬ", Builder.CanRedo))
            {
                Builder.Redo();
            }
        }

        private void DrawSchematic(Rect panel, bool withPlate = true)
        {
            if (withPlate)
            {
                GUI.Box(panel, GUIContent.none, BuilderSkin.PanelInner);
            }

            const float pad = 14f;

            System.Collections.Generic.IReadOnlyList<PlacedPart> parts = Builder.Parts;
            double mass = 0d;
            float low = float.MaxValue;
            float high = float.MinValue;
            for (int i = 0; i < parts.Count; i++)
            {
                PlacedPart p = parts[i];
                mass += p.Metrics.MassKg;
                low = Mathf.Min(low, BuildMath.PartMinY(p));
                high = Mathf.Max(high, BuildMath.PartMaxY(p));
            }

            // Header band under the tabs (their feet run into the plate), then the title row.
            const float header = 34f;
            GUI.Label(new Rect(panel.x + pad, panel.y + header, panel.width * 0.45f, 28f),
                "СХЕМА АППАРАТА", BuilderSkin.TitleText);
            string summary = parts.Count + " дет. · " + FormatMass(mass)
                + (parts.Count > 0 ? " · высота " + (high - low).ToString("F1") + " м" : string.Empty);
            GUI.Label(new Rect(panel.x + pad, panel.y + header, panel.width - (pad * 2f), 28f),
                summary, BuilderSkin.MutedRight);

            var list = new Rect(panel.x + pad, panel.y + header + 32f, panel.width - (pad * 2f),
                panel.height - header - 44f);
            schematicHovered = list.Contains(Event.current.mousePosition);

            if (parts.Count == 0)
            {
                GUI.Label(new Rect(list.x, list.y + 40f, list.width, 28f),
                    "Пока пусто — выберите деталь и поставьте её на площадку.", BuilderSkin.MutedCenter);
                return;
            }

            BuildSchematicRows();
            float stride = SchematicRowHeight + SchematicRowGap;
            float content = schematicRows.Count * stride;
            float maxScroll = Mathf.Max(0f, content - list.height);
            schematicScroll = Mathf.Clamp(schematicScroll, 0f, maxScroll);

            Event e = Event.current;
            if (controlsActive && e.type == EventType.ScrollWheel
                && schematicHovered && maxScroll > 0f)
            {
                schematicScroll = Mathf.Clamp(schematicScroll + (e.delta.y * 30f), 0f, maxScroll);
                e.Use();
            }

            GUI.BeginGroup(list);
            for (int i = 0; i < schematicRows.Count; i++)
            {
                float y = (i * stride) - schematicScroll;
                if (y > list.height || (y + SchematicRowHeight) < 0f)
                {
                    continue;
                }

                DrawSchematicRow(schematicRows[i], new Rect(0f, y, list.width, SchematicRowHeight), list, i + 1);
            }

            GUI.EndGroup();

            if (maxScroll > 0f)
            {
                var track = new Rect(list.xMax - 5f, list.y, 4f, list.height);
                GUI.Box(track, GUIContent.none, BuilderSkin.Track);
                float thumbHeight = Mathf.Max(34f, list.height * (list.height / content));
                float t = schematicScroll / maxScroll;
                var thumb = new Rect(track.x, list.y + ((list.height - thumbHeight) * t), track.width, thumbHeight);
                DrawSolid(thumb, BuilderSkin.TabLine);
            }
        }

        private void DrawSchematicRow(SchematicRow row, Rect local, Rect list, int number)
        {
            Event e = Event.current;
            var global = new Rect(list.x + local.x, list.y + local.y, local.width, local.height);
            bool hover = controlsActive && global.Contains(e.mousePosition);
            bool selected = Builder.SelectedIndex == row.Index
                || (row.Group != 0 && Builder.SelectedIndex >= 0
                    && Builder.SelectedIndex < Builder.Parts.Count
                    && Builder.Parts[Builder.SelectedIndex].Group == row.Group);

            GUI.Box(local, GUIContent.none,
                selected ? BuilderSkin.CardSelected : hover ? BuilderSkin.CardHover : BuilderSkin.Card);

            var badge = new Rect(local.x + 10f, local.y + 12f, 30f, 30f);
            GUI.Box(badge, GUIContent.none, BuilderSkin.Key);
            GUI.Label(badge, number.ToString("00"), BuilderSkin.KeyText);

            float textWidth = Mathf.Max(80f, local.width - 320f);
            GUI.Label(new Rect(local.x + 52f, local.y + 6f, textWidth, 24f), row.Name, BuilderSkin.NameText);
            GUI.Label(new Rect(local.x + 52f, local.y + 29f, textWidth, 18f), row.Info, BuilderSkin.Tiny);

            GUI.Label(new Rect(local.xMax - 246f, local.y + 6f, 120f, 24f), FormatMass(row.Mass), BuilderSkin.BodyRight);
            GUI.Label(new Rect(local.xMax - 246f, local.y + 29f, 120f, 18f),
                row.IsGroup ? row.Count + " шт." : string.Empty, BuilderSkin.TinyRight);

            var del = new Rect(local.xMax - 46f, local.y + 12f, 32f, 30f);
            bool delHover = hover && del.Contains(new Vector2(e.mousePosition.x - list.x, e.mousePosition.y - list.y));
            GUI.Box(del, GUIContent.none, delHover ? BuilderSkin.DangerHover : BuilderSkin.Danger);
            GUI.Label(del, "×", BuilderSkin.DangerButtonText);

            if (!controlsActive || Dragging || e.type != EventType.MouseDown || e.button != 0)
            {
                return;
            }

            var localMouse = new Vector2(e.mousePosition.x - list.x, e.mousePosition.y - list.y);
            if (del.Contains(localMouse))
            {
                if (row.Group != 0)
                {
                    Builder.RemoveGroup(row.Group);
                }
                else
                {
                    Builder.RemoveAt(row.Index);
                }

                e.Use();
                return;
            }

            if (global.Contains(e.mousePosition))
            {
                Builder.SelectPart(row.Index);
                e.Use();
            }
        }

        private void BuildSchematicRows()
        {
            schematicRows.Clear();
            System.Collections.Generic.IReadOnlyList<PlacedPart> parts = Builder.Parts;
            bool[] used = new bool[parts.Count];
            for (int i = 0; i < parts.Count; i++)
            {
                if (used[i])
                {
                    continue;
                }

                PlacedPart p = parts[i];
                var row = new SchematicRow
                {
                    Index = i,
                    Group = p.Group,
                    Count = 1,
                    Y = p.Pivot.y + p.Metrics.Center,
                    Name = SchematicName(p),
                    Info = SchematicInfo(p),
                    Mass = p.Metrics.MassKg,
                };

                if (p.Group != 0)
                {
                    for (int j = i + 1; j < parts.Count; j++)
                    {
                        if (parts[j].Group != p.Group)
                        {
                            continue;
                        }

                        used[j] = true;
                        row.Count++;
                        row.Mass += parts[j].Metrics.MassKg;
                    }

                    if (row.Count > 1)
                    {
                        row.Name += " ×" + row.Count;
                        row.Info = "боковая установка · " + row.Count + " шт.";
                    }
                }

                schematicRows.Add(row);
            }

            schematicRows.Sort((a, b) => b.Y.CompareTo(a.Y));
        }

        private static string SchematicName(PlacedPart p)
        {
            if (p.Kind == PartKind.RcsBlock)
            {
                return "Блок РСУ";
            }

            string name = PartCatalog.DisplayName(p.Kind, p.EngineSpec);
            if (p.Kind == PartKind.FuelTank && p.Form == TankForm.Cone)
            {
                name += " · конус";
            }

            return name;
        }

        private static string SchematicInfo(PlacedPart p)
        {
            switch (p.Kind)
            {
                case PartKind.FuelTank:
                {
                    string info = "L " + p.SizeB.ToString("F1") + " м · Ø "
                        + (p.SizeA * 2f).ToString("F2") + " м";
                    if (p.Form == TankForm.Cone)
                    {
                        info += " → " + (p.SizeTop * 2f).ToString("F2");
                    }

                    return info;
                }

                case PartKind.Separator:
                    return "Ø " + (p.SizeA * 2f).ToString("F2") + " м";

                case PartKind.Engine:
                    return "H " + p.Metrics.Height.ToString("F1") + " м · Ø "
                        + (p.Metrics.Radius * 2f).ToString("F1") + " м";

                case PartKind.Capsule:
                    return "Ø " + (p.Metrics.Radius * 2f).ToString("F1") + " м · H "
                        + p.Metrics.Height.ToString("F1") + " м";

                case PartKind.Fairing:
                    return p.Fairing != null
                        ? "обтекатель · " + FairingShell.PetalsLabel(p.Fairing.Petals)
                            + " · L " + p.Fairing.Height.ToString("F1") + " м"
                        : "плита обтекателя";

                case PartKind.HullRing:
                    return "Ø " + (p.SizeA * 2f).ToString("F2") + " м · H "
                        + p.SizeB.ToString("F2") + " м" + (p.Sealed ? " · запаян" : string.Empty);

                case PartKind.HullRingWindow:
                    return "Ø " + (p.SizeA * 2f).ToString("F2") + " м · H "
                        + p.SizeB.ToString("F2") + " м" + (p.Sealed ? " · запаян" : string.Empty)
                        + " · стекло";

                case PartKind.Shelf:
                    return "дуга " + p.ShelfArc.ToString("F2") + " м ("
                        + Mathf.RoundToInt(p.ShelfArc / Mathf.Max(0.05f, p.Metrics.Radius) * Mathf.Rad2Deg)
                        + "°) · от стены " + p.ShelfDepth.ToString("F2") + " м";

                case PartKind.Floor:
                    return "Ø " + (p.Metrics.Radius * 2f).ToString("F2") + " м · лаз Ø "
                        + (p.FloorHole * 2f).ToString("F2") + " м";

                case PartKind.HullCap:
                    return "Ø " + (p.Metrics.Radius * 2f).ToString("F2") + " м · крышка";

                case PartKind.Porthole:
                    return "Ø " + (p.Metrics.Radius * 2f).ToString("F2") + " м · окно Ø "
                        + (p.FloorHole * 2f).ToString("F2") + " м · конус "
                        + Mathf.RoundToInt(p.FloorAngle > 0f ? p.FloorAngle
                            : PartCatalog.PortholeBezelDefaultDegrees) + "°";

                case PartKind.Chair:
                {
                    PartCatalog.ChairTemplate chair = PartCatalog.Chair;
                    return (chair != null ? chair.Width.ToString("F2") : "0,72") + " × "
                        + (chair != null ? chair.Depth.ToString("F2") : "0,84") + " м · H "
                        + p.Metrics.Height.ToString("F2") + " м · кресло";
                }

                case PartKind.Ladder:
                    return "длина " + p.Metrics.Height.ToString("F2") + " м · ступеней "
                        + Galilego.Spacecraft.LadderMesh.RungCount(-p.Metrics.Bottom) + " · "
                        + (p.LadderMode == 1 ? "в кольце"
                            : (p.LadderMode == 2 ? "на кромке полки" : "снаружи"));

                case PartKind.Tv:
                    return "экран 1,04 × 0,60 м · "
                        + (p.TvMode == 1 ? "навигационный" : "данные корабля")
                        + " · изгиб по кольцу";

                case PartKind.Joystick:
                {
                    PartCatalog.JoystickTemplate joystick = PartCatalog.Joystick;
                    return (joystick != null ? joystick.Width.ToString("F2") : "0,30") + " × "
                        + (joystick != null ? joystick.Depth.ToString("F2") : "0,30") + " м · H "
                        + p.Metrics.Height.ToString("F2") + " м · 6 клавиш по Alt в кресле";
                }

                case PartKind.RcsBlock:
                    return "блок РСУ";

                default:
                    return string.Empty;
            }
        }

        /// <summary>Hover name of a grid cell (cells show only the picture).</summary>
        private void DrawCellTooltip()
        {
            if (string.IsNullOrEmpty(cellTooltip) || !controlsActive || Dragging)
            {
                return;
            }

            Vector2 mouse = Event.current.mousePosition;
            Vector2 size = BuilderSkin.PillText.CalcSize(new GUIContent(cellTooltip));
            float w = size.x + 28f;
            var rect = new Rect(Mathf.Min(mouse.x + 16f, uiWidth - w - 8f), mouse.y + 20f, w, 28f);
            SetColor(BuilderSkin.Shadow);
            GUI.Box(Expand(rect, 8f), GUIContent.none, BuilderSkin.Glow);
            SetColor(Color.white);
            GUI.Box(rect, GUIContent.none, BuilderSkin.Pill);
            GUI.Label(rect, cellTooltip, BuilderSkin.PillText);
        }

        /// <summary>
        /// Stats panel with SCROLLING: a cone tank has more rows and editors than
        /// fit the window, so the window does not grow — the content is scrolled
        /// with the wheel or the thumb at the right edge.
        /// </summary>
        /// <summary>One line of the vessel scheme: a stack part or a whole RCS ring.</summary>
        private struct SchematicRow
        {
            public int Index;
            public int Group;
            public int Count;
            public float Y;
            public string Name;
            public string Info;
            public double Mass;

            public bool IsGroup => Group != 0 && Count > 1;
        }

        private void DrawStats(Rect r)
        {
            statsHovered = r.Contains(Event.current.mousePosition);
            StatsLayout layout = ComputeStatsLayout(r.width, r.height);
            float maxScroll = Mathf.Max(0f, layout.ContentHeight - r.height);
            if (maxScroll <= 0f)
            {
                statsScroll = 0f;
            }

            statsScroll = Mathf.Clamp(statsScroll, 0f, maxScroll);
            HandleStatsScroll(r, maxScroll);

            GUI.BeginGroup(r);
            DrawStatsContent(r.width, layout, statsScroll);
            GUI.EndGroup();

            if (maxScroll > 0f)
            {
                DrawStatsScrollbar(r, layout.ContentHeight, maxScroll);
            }
        }

        /// <summary>Stats column layout: what we draw and how much space it takes.</summary>
        private struct StatsLayout
        {
            public int Card;
            public PartKind Kind;
            public HotSlot Owner;
            public PartPreset Preset;
            public PartMetrics Metrics;
            public bool Tank;
            public bool DiameterLocked;
            public int Rows;
            public int Editors;
            public float PreviewH;
            public string Description;
            public float DescHeight;
            public float ContentHeight;
        }

        private StatsLayout ComputeStatsLayout(float width, float viewHeight)
        {
            int card = StatsCardIndex();
            CatalogEntry entry = Catalog[card];
            PartKind kind = entry.Kind;
            HotSlot owner = EditSlotFor(entry);
            PartPreset preset = owner != null ? owner.Preset : drafts[card];
            PartMetrics m = StatsMetrics(preset, owner, out bool diameterLocked);

            bool tank = kind == PartKind.FuelTank;
            bool engine = kind == PartKind.Engine;
            bool capsule = kind == PartKind.Capsule;
            bool rcs = kind == PartKind.RcsBlock || kind == PartKind.Fairing;
            bool hullRing = PartCatalog.IsHullRing(kind);
            bool shelf = kind == PartKind.Shelf;
            bool floor = kind == PartKind.Floor;
            bool hullCap = kind == PartKind.HullCap || kind == PartKind.Porthole;
            bool chair = kind == PartKind.Chair;
            bool ladder = kind == PartKind.Ladder;
            bool tv = kind == PartKind.Tv;
            bool joystick = kind == PartKind.Joystick;

            // Stats rows: an engine has mass, propellant, thrust, Isp, flow,
            // expansion ratio, joint strength. A capsule has mass, diameter,
            // height and joint strength; it has no sizes.
            int rows;
            if (engine)
            {
                rows = 7;
            }
            else if (kind == PartKind.FuelTank)
            {
                rows = 7;
            }
            else if (capsule)
            {
                rows = 4;
            }
            else if (rcs)
            {
                rows = 4;
            }
            else if (hullRing)
            {
                rows = 6;
            }
            else if (shelf)
            {
                rows = 5;
            }
            else if (floor)
            {
                rows = 6;
            }
            else if (hullCap)
            {
                rows = 6;
            }
            else if (chair)
            {
                rows = 6;
            }
            else if (tv)
            {
                rows = 6;
            }
            else if (joystick)
            {
                rows = 5;
            }
            else
            {
                rows = ladder ? 5 : 3;
            }
            int editors = engine || capsule || shelf || floor || hullCap || chair || ladder || tv || joystick
                ? 0
                : (tank ? (IsCone(m) ? 3 : 2) : (hullRing ? 2 : 1));

            // Editors (shape, load, sizes): heading + label/button rows. A size
            // editor takes a label + a button row (EditorHeight). A tank adds
            // two rows: tank shape and load.
            float extras = editors > 0
                ? 26f + (tank ? ShapeRowHeight + LoadRowHeight(PropellantLoads.All.Count) : 0f)
                    + (editors * EditorHeight)
                : 0f;

            // The column is a stack of rounded blocks: preview (with the name
            // inside), stat pills, description, then the editors.
            float w = width - StatsGutter;
            float previewH = Mathf.Clamp(w, 240f, 360f);
            string description = KindDescription(kind, EngineSpecFor(preset));
            float descH = BuilderSkin.DescText.CalcHeight(new GUIContent(description), w - 28f) + 22f;
            float pills = rows * (StatPillHeight + StatPillGap);

            return new StatsLayout
            {
                Card = card,
                Kind = kind,
                Owner = owner,
                Preset = preset,
                Metrics = m,
                Tank = tank,
                DiameterLocked = diameterLocked,
                Rows = rows,
                Editors = editors,
                PreviewH = previewH,
                Description = description,
                DescHeight = descH,
                ContentHeight = previewH + 8f + pills + 4f + descH + 10f + extras + 16f,
            };
        }

        /// <summary>Right gutter of the stats column (the scrollbar lives there).</summary>
        private const float StatsGutter = 14f;

        // Content is drawn in the panel group's LOCAL coordinates; scroll is how
        // many content pixels have moved up.
        private void DrawStatsContent(float width, StatsLayout layout, float scroll)
        {
            float x = 0f;
            float w = width - StatsGutter;
            float y = -scroll;

            PartKind kind = layout.Kind;
            PartMetrics m = layout.Metrics;

            // Preview: the same photograph as a saved-rocket card — the part standing
            // on the coordinate grid, keyed onto the card colour. No plate around the
            // model and no vignette: the grid fades into the card by itself.
            var viewport = new Rect(x, y, w, layout.PreviewH);
            GUI.Box(viewport, GUIContent.none, BuilderSkin.PartCard);

            Texture frame = preview.Texture;
            if (frame != null)
            {
                var inner = new Rect(viewport.x + 4f, viewport.y + 4f, viewport.width - 8f, viewport.height - 8f);
                GUI.DrawTexture(inner, frame, ScaleMode.StretchToFill, true);
            }

            // Name over the grid, at the foot of the card (like a saved rocket).
            DrawOutlinedLabel(new Rect(viewport.x + 12f, viewport.yMax - 44f, viewport.width - 24f, 32f),
                PartCatalog.DisplayName(kind, EngineSpecFor(layout.Preset)), BuilderSkin.NameTextCenter);

            y = viewport.yMax + 8f;

            AddStat(x, ref y, w, "Масса", FormatMass(m.MassKg));
            switch (kind)
            {
                case PartKind.Engine:
                {
                    EngineSpec spec = EngineSpecFor(layout.Preset);
                    BipropellantMix mix = spec != null ? spec.Mix : PropellantPairs.Default.Mix;
                    AddStat(x, ref y, w, "Топливо", mix.Oxidizer.Id + " + " + mix.Fuel.Id);
                    AddStat(x, ref y, w, "Тяга (вак.)", FormatThrust(spec));
                    AddStat(x, ref y, w, "Удельный импульс", FormatIsp(spec));
                    AddStat(x, ref y, w, "Расход",
                        mix.MassFlowKgS.ToString("0.#") + " кг/с · O/F "
                        + mix.OxidizerToFuelMassRatio.ToString("0.##"));
                    AddStat(x, ref y, w, "Степень расширения",
                        spec != null ? spec.ExpansionRatio.ToString("0.#") + ":1" : "—");
                    break;
                }
                case PartKind.FuelTank:
                    AddStat(x, ref y, w, "Топливо", m.Load != null ? m.Load.DisplayName : "—");
                    AddStat(x, ref y, w, "Объём",
                        m.VolumeM3.ToString("F1") + " м³ (" + (m.VolumeM3 * 1000d).ToString("F0") + " л)");
                    double tankUsable = UsableVolumeM3(m);
                    AddStat(x, ref y, w, "Залито",
                        tankUsable.ToString("F1") + " м³ (" + (tankUsable * 1000d).ToString("F0") + " л)");
                    AddStat(x, ref y, w, "Топливо в баке", FormatMass(m.PropellantMassKg));
                    AddStat(x, ref y, w, "Сухая масса", FormatMass(m.DryMassKg));
                    break;
                case PartKind.Separator:
                    AddStat(x, ref y, w, "Толщина", "40 мм");
                    break;
                case PartKind.Capsule:
                    AddStat(x, ref y, w, "Диаметр", (m.Radius * 2f).ToString("F1") + " м");
                    AddStat(x, ref y, w, "Высота", m.Height.ToString("F1") + " м");
                    break;
                case PartKind.Fairing:
                    AddStat(x, ref y, w, "Долек", FairingShell.ClampPetals(layout.Preset.Count) + " шт.");
                    AddStat(x, ref y, w, "Масса оболочки", "≈ " + FairingShell.ArealDensityKgPerM2.ToString("0") + " кг/м²");
                    break;
                case PartKind.HullRing:
                    AddStat(x, ref y, w, "Диаметр", (m.Radius * 2f).ToString("F1") + " м"
                        + (layout.DiameterLocked ? " · от кольца"
                            : layout.Preset.DiameterSet ? " · вручную" : " · авто"));
                    AddStat(x, ref y, w, "Высота", m.Height.ToString("F2") + " м");
                    AddStat(x, ref y, w, "Стена", "128 мм = 16 / 96 / 16");
                    AddStat(x, ref y, w, "Лайнер", "ПКМ пустой рукой — запаять/распаять");
                    break;
                case PartKind.HullRingWindow:
                    AddStat(x, ref y, w, "Диаметр", (m.Radius * 2f).ToString("F1") + " м"
                        + (layout.DiameterLocked ? " · от кольца"
                            : layout.Preset.DiameterSet ? " · вручную" : " · авто"));
                    AddStat(x, ref y, w, "Высота", m.Height.ToString("F2") + " м");
                    AddStat(x, ref y, w, "Стена", "138 мм = 16 / 106 / 16");
                    AddStat(x, ref y, w, "Окна", "2 × 54° · стекло 10 мм");
                    break;
                case PartKind.Shelf:
                    AddStat(x, ref y, w, "Установка", "внутренняя стенка кольца");
                    AddStat(x, ref y, w, "Дуга", PartCatalog.ShelfDefaultArc.ToString("F1")
                        + " м по умолчанию · до полного круга");
                    AddStat(x, ref y, w, "Глубина", PartCatalog.ShelfDefaultDepth.ToString("F1")
                        + " м от стены · дыра до Ø 1,0 м");
                    break;
                case PartKind.Floor:
                    AddStat(x, ref y, w, "Установка", "внутри кольца, любой уровень");
                    AddStat(x, ref y, w, "Диск", "Ø " + (m.Radius * 2f).ToString("F1")
                        + " м по обводу кольца");
                    AddStat(x, ref y, w, "Лаз", "Ø " + (PartCatalog.FloorDefaultHole * 2f).ToString("F1")
                        + " м по умолчанию · выемка у стены");
                    AddStat(x, ref y, w, "Ориентация", "←/→ по кругу · ↑/↓ размер");
                    break;
                case PartKind.HullCap:
                {
                    HullCapDims capDims = HullCapMesh.Measure(PartCatalog.HullCapShapeFor(m.Radius));
                    AddStat(x, ref y, w, "Установка", "на верхнюю деталь стопки");
                    AddStat(x, ref y, w, "Диаметр", "Ø " + (m.Radius * 2f).ToString("F2")
                        + " м по верхней детали");
                    AddStat(x, ref y, w, "Толщина", (m.Height * 1000f).ToString("F0") + " мм");
                    AddStat(x, ref y, w, "Люк", "Ø " + (capDims.HatchRadius * 2f).ToString("F2")
                        + " м · сталь, ручка");
                    break;
                }
                case PartKind.Porthole:
                {
                    PartCatalog.PortholeGlassRange(m.Radius, out float glassMin, out float glassMax);
                    AddStat(x, ref y, w, "Установка", "на верхнюю деталь стопки");
                    AddStat(x, ref y, w, "Плита", "Ø " + (m.Radius * 2f).ToString("F2")
                        + " м по верхней детали");
                    AddStat(x, ref y, w, "Окно", "Ø " + (glassMin * 2f).ToString("F2") + "–"
                        + (glassMax * 2f).ToString("F2") + " м · ЛКМ ←/→");
                    AddStat(x, ref y, w, "Купол", "≈ 0,4 радиуса окна · высота сама, не настраивается");
                    AddStat(x, ref y, w, "Стекло", "выпуклый купол, триплекс 24 мм");
                    break;
                }
                case PartKind.RcsBlock:
                {
                    int ring = RcsBlockPlacement.ClampCount(layout.Preset.Count);
                    AddStat(x, ref y, w, "Блоков в кольце", ring + " шт.");
                    AddStat(x, ref y, w, "Сопел", (ring * 5) + " × 450 Н");
                    break;
                }
                case PartKind.Chair:
                {
                    PartCatalog.ChairTemplate chair = PartCatalog.Chair;
                    float chairWidth = chair != null ? chair.Width : 0.72f;
                    float chairDepth = chair != null ? chair.Depth : 0.84f;
                    AddStat(x, ref y, w, "Установка", "внутри кольца, у стены или на настиле");
                    AddStat(x, ref y, w, "Габариты", chairWidth.ToString("F2") + " × "
                        + chairDepth.ToString("F2") + " м · H " + m.Height.ToString("F2") + " м");
                    AddStat(x, ref y, w, "Ориентация", "глобальная, не от стенки кольца");
                    AddStat(x, ref y, w, "Настил", "пол M-07 или дно кольца");
                    break;
                }
                case PartKind.Ladder:
                    AddStat(x, ref y, w, "Установка", "кольцо · бак · отделитель");
                    AddStat(x, ref y, w, "Ступени", "через ~0,3 м, ровно");
                    AddStat(x, ref y, w, "Ширина", "0,5 м между рейками");
                    break;
                case PartKind.Tv:
                    AddStat(x, ref y, w, "Установка", "внутренняя стенка кольца M-05/M-05W");
                    AddStat(x, ref y, w, "Экран", "1,04 × 0,60 м · гнётся по ободу");
                    AddStat(x, ref y, w, "Стекло", "не вешается на остекление M-05W");
                    AddStat(x, ref y, w, "Режим", "данные корабля · ПКМ пустой рукой — навигация");
                    break;
                case PartKind.Joystick:
                {
                    PartCatalog.JoystickTemplate joystick = PartCatalog.Joystick;
                    AddStat(x, ref y, w, "Установка", "внутри кольца, на настиле или у стены");
                    AddStat(x, ref y, w, "Габариты", (joystick != null ? joystick.Width.ToString("F2") : "0,30")
                        + " × " + (joystick != null ? joystick.Depth.ToString("F2") : "0,30")
                        + " м · H " + m.Height.ToString("F2") + " м");
                    AddStat(x, ref y, w, "Управление", "ПКМ — рычаг и прицел · Alt в кресле — 6 клавиш");
                    AddStat(x, ref y, w, "Оси", "тангаж · рыскание · крен (6 направлений)");
                    break;
                }
            }

            AddStat(x, ref y, w, "Прочность стыка", (m.JointStrengthNewtons / 1e6).ToString("F1") + " МН");

            // Description block (text per part kind, see KindDescription).
            y += 4f;
            var descBox = new Rect(x, y, w, layout.DescHeight);
            GUI.Box(descBox, GUIContent.none, BuilderSkin.DescBox);
            GUI.Label(new Rect(descBox.x + 14f, descBox.y + 11f, descBox.width - 28f, descBox.height - 16f),
                layout.Description, BuilderSkin.DescText);
            y = descBox.yMax + 10f;

            if (kind == PartKind.Engine || kind == PartKind.Capsule
                || kind == PartKind.Shelf || kind == PartKind.Floor
                || kind == PartKind.HullCap || kind == PartKind.Porthole || kind == PartKind.Chair
                || kind == PartKind.Ladder || kind == PartKind.Tv
                || kind == PartKind.Joystick)
            {
                // An engine has no sizes: the model is chosen by the inventory
                // card (each engine has its own card). Capsule sizes are fixed
                // by the Orion model. The shelf and floor take the host ring's
                // bore and are sized live by the left-button shape drag. The
                // lid takes the host ring's diameter and has no size of its own.
                return;
            }

            DrawHeading(new Rect(x, y, w, 16f), "РАЗМЕРЫ");
            y += 26f;

            PartPreset preset = layout.Preset;
            if (kind == PartKind.FuelTank)
            {
                // Edits accumulate in the preset and are written to the owning
                // slot/draft in one go — otherwise every arrow step would dirty the icon.
                PartPreset before = preset;
                DrawShapeRow(x, ref y, w, ref preset, layout.Owner, layout.Card);
                DrawLoadRow(x, ref y, w, ref preset, layout.Owner, layout.Card);
                bool cone = preset.Form == TankForm.Cone;
                DrawEditor(x, ref y, w, "Длина бака", ref preset.Height,
                    PartCatalog.TankMinHeight, PartCatalog.TankMaxHeight, 10, "F1");
                // Edits are in DIAMETER (the preset stores the radius).
                float diameter = preset.Radius * 2f;
                DrawEditor(x, ref y, w, cone ? "Диаметр низа" : "Диаметр бака", ref diameter,
                    PartCatalog.TankMinRadius * 2f, PartCatalog.TankMaxRadius * 2f, 20, "F1");
                preset.Radius = diameter * 0.5f;
                if (cone)
                {
                    float topDiameter = preset.TopRadius * 2f;
                    DrawEditor(x, ref y, w, "Диаметр верха", ref topDiameter,
                        PartCatalog.TankMinRadius * 2f, PartCatalog.TankMaxRadius * 2f, 30, "F1");
                    preset.TopRadius = topDiameter * 0.5f;
                }

                if (!SamePreset(before, preset))
                {
                    ApplyPresetEdit(layout.Owner, layout.Card, preset);
                }
            }
            else if (kind == PartKind.RcsBlock || kind == PartKind.Fairing)
            {
                PartPreset before = preset;
                bool petals = kind == PartKind.Fairing;
                int count = petals ? FairingShell.ClampPetals(preset.Count) : RcsBlockPlacement.ClampCount(preset.Count);
                DrawCountEditor(x, ref y, w, petals ? "Долек обтекателя" : "Блоков по кольцу", ref count, 40, petals);
                preset.Count = count;
                if (!SamePreset(before, preset))
                {
                    ApplyPresetEdit(layout.Owner, layout.Card, preset);
                }
            }
            else if (PartCatalog.IsHullRing(kind))
            {
                PartPreset before = preset;
                bool diameterLocked = layout.DiameterLocked;
                float diameter = !diameterLocked && preset.DiameterSet
                    ? preset.Radius * 2f
                    : layout.Metrics.Radius * 2f;
                if (diameterLocked)
                {
                    // The host ring dictates the diameter: same row, dead arrows.
                    DrawEditor(x, ref y, w, "Диаметр кольца", ref diameter,
                        PartCatalog.HullRingMinRadius * 2f, PartCatalog.HullRingMaxRadius * 2f,
                        40, "F1", true);
                }
                else
                {
                    float diameterBefore = diameter;
                    DrawEditor(x, ref y, w, "Диаметр кольца", ref diameter,
                        PartCatalog.HullRingMinRadius * 2f, PartCatalog.HullRingMaxRadius * 2f, 40, "F1");
                    if (Mathf.Abs(diameter - diameterBefore) > 1e-4f)
                    {
                        preset.Radius = diameter * 0.5f;
                        preset.DiameterSet = true;      // manual size off-ring
                    }
                }

                DrawEditor(x, ref y, w, "Высота кольца", ref preset.Height,
                    PartCatalog.HullRingMinHeight, PartCatalog.HullRingMaxHeight, 50, "F2");
                if (!SamePreset(before, preset))
                {
                    ApplyPresetEdit(layout.Owner, layout.Card, preset);
                }
            }
            else
            {
                PartPreset before = preset;
                float diameter = preset.Radius * 2f;
                DrawEditor(x, ref y, w, "Диаметр отделителя", ref diameter,
                    PartCatalog.SeparatorMinRadius * 2f, PartCatalog.SeparatorMaxRadius * 2f, 40, "F1");
                preset.Radius = diameter * 0.5f;
                if (!SamePreset(before, preset))
                {
                    ApplyPresetEdit(layout.Owner, layout.Card, preset);
                }
            }
        }

        /// <summary>The wheel over the stats panel scrolls the column.</summary>
        private void HandleStatsScroll(Rect r, float maxScroll)
        {
            if (maxScroll <= 0f)
            {
                return;
            }

            Event e = Event.current;
            if (e.type == EventType.ScrollWheel && r.Contains(e.mousePosition))
            {
                // Sign: wheel away from the viewer (delta.y > 0) scrolls down,
                // towards the lower rows — as in Unity windows.
                statsScroll = Mathf.Clamp(statsScroll + (e.delta.y * StatsScrollStep), 0f, maxScroll);
                e.Use();
            }
        }

        /// <summary>The wheel over the card grid scrolls it (more parts than 6×3).</summary>
        private void HandleGridScroll(Rect r, float maxScroll)
        {
            if (maxScroll <= 0f)
            {
                return;
            }

            Event e = Event.current;
            if (e.type == EventType.ScrollWheel && r.Contains(e.mousePosition))
            {
                gridScroll = Mathf.Clamp(gridScroll + (e.delta.y * GridScrollStep), 0f, maxScroll);
                e.Use();
            }
        }

        // Thumb at the panel's right edge: a strip in the panel field plus dragging.
        private void DrawStatsScrollbar(Rect r, float contentHeight, float maxScroll)
        {
            var track = new Rect(r.xMax - 11f, r.y + 6f, 5f, r.height - 12f);
            DrawSolid(track, new Color(1f, 1f, 1f, 0.06f));

            float thumbH = Mathf.Max(30f, track.height * (r.height / contentHeight));
            float t = maxScroll > 0f ? statsScroll / maxScroll : 0f;
            var thumb = new Rect(track.x - 1f, Mathf.Lerp(track.y, track.yMax - thumbH, t), track.width + 2f, thumbH);

            Event e = Event.current;
            bool hover = controlsActive && thumb.Contains(e.mousePosition);
            if (controlsActive && e.type == EventType.MouseDown && e.button == 0 && hover && !Dragging)
            {
                statsScrollDrag = true;
                statsScrollDragOrigin = e.mousePosition.y;
                statsScrollDragStart = statsScroll;
                e.Use();
            }

            if (statsScrollDrag && e.type == EventType.MouseDrag)
            {
                float span = track.height - thumbH;
                if (span > 1f)
                {
                    float dy = e.mousePosition.y - statsScrollDragOrigin;
                    statsScroll = Mathf.Clamp(statsScrollDragStart + ((dy / span) * maxScroll), 0f, maxScroll);
                }

                e.Use();
            }

            if (e.type == EventType.MouseUp)
            {
                statsScrollDrag = false;
            }

            DrawSolid(thumb, hover || statsScrollDrag ? BuilderSkin.Accent : new Color(1f, 1f, 1f, 0.28f));
        }

        /// <summary>Height of the tank shape row (for the preview frame calculation).</summary>
        private const float ShapeRowHeight = 66f;

        /// <summary>
        /// Load row height: composition and mass labels (36) + one button per
        /// registry load (34) with a 4 gap between them.
        /// </summary>
        private static float LoadRowHeight(int loads)
        {
            return 46f + (loads * 34f) + ((loads - 1) * 4f);
        }

        /// <summary>Size editor height: label (22) + button row (62).</summary>
        private const float EditorHeight = 84f;

        // "Tank shape" row: two segment buttons — cylinder and cone adapter.
        // The choice immediately updates the ghost, the placed part and the preview.
        private void DrawShapeRow(float x, ref float y, float w, ref PartPreset preset, HotSlot owner, int card)
        {
            GUI.Label(new Rect(x, y, w * 0.6f, 18f), "Форма бака", BuilderSkin.Body);
            GUI.Label(new Rect(x + (w * 0.4f), y, w * 0.6f, 18f), "цилиндр / конус", BuilderSkin.TinyRight);
            y += 22f;

            const float gap = 4f;
            float buttonWidth = (w - gap) * 0.5f;
            var cylinder = new Rect(x, y, buttonWidth, 34f);
            var cone = new Rect(x + buttonWidth + gap, y, buttonWidth, 34f);

            if (ShapeButton(cylinder, "Цилиндр", preset.Form != TankForm.Cone))
            {
                SetTankForm(ref preset, owner, card, TankForm.Cylinder);
            }

            if (ShapeButton(cone, "Конус-переходник", preset.Form == TankForm.Cone))
            {
                SetTankForm(ref preset, owner, card, TankForm.Cone);
            }

            y += 44f;
        }

        /// <summary>
        /// "Load" row: buttons per the PropellantLoads registry (a new load
        /// appears in the UI automatically). The choice immediately updates the
        /// ghost, the placed part and the preview — tank mass is derived from the load.
        /// </summary>
        private void DrawLoadRow(float x, ref float y, float w, ref PartPreset preset, HotSlot owner, int card)
        {
            GUI.Label(new Rect(x, y, w * 0.4f, 18f), "Наполнение", BuilderSkin.Body);
            GUI.Label(new Rect(x + (w * 0.3f), y, w * 0.7f, 18f),
                LoadComposition(preset.Load ?? PropellantLoads.Default), BuilderSkin.TinyRight);

            // Full load: percentage (above, by volume) and the mass of each
            // component at the current tank sizes, in kg.
            PartMetrics m = Builder.MetricsFor(preset);
            GUI.Label(new Rect(x, y + 18f, w, 14f),
                LoadComponentMasses(m, preset.Load ?? PropellantLoads.Default), BuilderSkin.TinyRight);
            y += 36f;

            // One button per registry load, stacked full width: the long pair
            // names get clipped when put in a row.
            IReadOnlyList<PropellantLoad> all = PropellantLoads.All;
            PropellantLoad current = preset.Load ?? PropellantLoads.Default;
            for (int i = 0; i < all.Count; i++)
            {
                var rect = new Rect(x, y + (i * 38f), w, 34f);
                if (ShapeButton(rect, all[i].DisplayName, all[i] == current) && all[i] != current)
                {
                    preset.Load = all[i];
                    ApplyPresetEdit(owner, card, preset);
                }
            }

            y += (all.Count * 34f) + ((all.Count - 1) * 4f);
        }

        /// <summary>Load composition by volume fraction: "LOX 27% · LH2 73% by volume".</summary>
        private static string LoadComposition(PropellantLoad load)
        {
            string text = string.Empty;
            for (int i = 0; i < load.Count; i++)
            {
                if (i > 0)
                {
                    text += " · ";
                }

                text += load.Component(i).Id + " " + (load.VolumeFraction(i) * 100d).ToString("F0") + "%";
            }

            return text + " по объёму";
        }

        /// <summary>Component masses at full load: "LOX 30610 kg · LH2 5076 kg".</summary>
        private static string LoadComponentMasses(PartMetrics metrics, PropellantLoad load)
        {
            if (load == null || metrics.VolumeM3 <= 0d)
            {
                return string.Empty;
            }

            string text = string.Empty;
            for (int i = 0; i < load.Count; i++)
            {
                if (i > 0)
                {
                    text += " · ";
                }

                text += load.Component(i).Id + " "
                    + load.ComponentMassKg(i, metrics.VolumeM3, 1d).ToString("F0") + " кг";
            }

            return text;
        }

        /// <summary>Fillable volume (no ullage), m³ — litres match the fuelling.</summary>
        private static double UsableVolumeM3(PartMetrics metrics)
        {
            if (metrics.Load == null || metrics.VolumeM3 <= 0d)
            {
                return 0d;
            }

            double usable = 0d;
            for (int i = 0; i < metrics.Load.Count; i++)
            {
                usable += metrics.Load.UsableVolumeM3(i, metrics.VolumeM3);
            }

            return usable;
        }

        private bool ShapeButton(Rect rect, string text, bool selected)
        {
            Event e = Event.current;
            bool hover = controlsActive && !Dragging && rect.Contains(e.mousePosition);
            GUI.Box(rect, GUIContent.none, selected ? BuilderSkin.StepActive : hover ? BuilderSkin.StepHover : BuilderSkin.Step);
            GUI.Label(rect, text, BuilderSkin.ButtonText);

            if (controlsActive && e.type == EventType.MouseDown && e.button == 0 && !Dragging && rect.Contains(e.mousePosition))
            {
                e.Use();
                return true;
            }

            return false;
        }

        /// <summary>
        /// Switch the preset's shape. On the first switch to a cone, if the top
        /// radius still equals the bottom one (the tank would look like a
        /// cylinder), the step is set to half — an adapter preset the player then
        /// edits themselves; the step is rounded to 0.1 m so steps give "round" numbers.
        /// </summary>
        private void SetTankForm(ref PartPreset preset, HotSlot owner, int card, TankForm form)
        {
            if (preset.Form == form)
            {
                return;
            }

            preset.Form = form;
            if (form == TankForm.Cone
                && Mathf.Abs(preset.TopRadius - preset.Radius) < 0.001f)
            {
                float half = BuildGrid.Snap(preset.Radius * 0.5f);
                preset.TopRadius = Mathf.Clamp(half, PartCatalog.TankMinRadius, PartCatalog.TankMaxRadius);
            }

            ApplyPresetEdit(owner, card, preset);
        }

        private void DrawHeading(Rect rect, string text)
        {
            DrawSolid(new Rect(rect.x, rect.y + 2f, 3f, rect.height - 4f), BuilderSkin.Accent);
            GUI.Label(new Rect(rect.x + 10f, rect.y, rect.width - 10f, rect.height), text, BuilderSkin.Heading);
        }

        /// <summary>Stat as a rounded pill: "Масса: 25 кг" (reference-style).</summary>
        private static void AddStat(float x, ref float y, float w, string left, string right)
        {
            var rect = new Rect(x, y, w, StatPillHeight);
            GUI.Box(rect, GUIContent.none, BuilderSkin.Stat);
            GUI.Label(new Rect(rect.x + 14f, rect.y, rect.width - 22f, rect.height), left + ": " + right, BuilderSkin.StatText);
            y += StatPillHeight + StatPillGap;
        }

        /// <summary>
        /// Description under the stats (bold last line = the main gameplay note).
        /// Plain text per kind — edit the wording here.
        /// </summary>
        private static string KindDescription(PartKind kind, EngineSpec engine)
        {
            switch (kind)
            {
                case PartKind.Engine:
                    return "Жидкостный ракетный двигатель. Тяга и удельный импульс заданы моделью; у каждой модели своя карточка в каталоге."
                        + (engine != null && engine.VacuumOnly ? " Рассчитан на работу в вакууме." : string.Empty)
                        + "\n<b>Размеры двигателя не настраиваются. С зажатой СКМ: ←/→ — поворот вокруг вертикальной оси на 90°, ↑/↓ — наклон на бок на 90° (4 положения).</b>";
                case PartKind.FuelTank:
                    return "Топливный бак: цилиндр или конус-переходник между ступенями разного диаметра. Длина, диаметр и состав топлива настраиваются."
                        + "\n<b>С зажатой ЛКМ: ←/→ — диаметр, ↑/↓ — длина, шаг 0,1 м. Отпустите — размер остаётся, ПКМ — поставить.</b>"
                        + "\n<b>С зажатой СКМ: ←/→ — поворот вокруг вертикальной оси на 90°, ↑/↓ — наклон на бок на 90° (по 4 положения; короткий СКМ — взять деталь под прицелом).</b>"
                        + "\n<b>Масса бака зависит от наполнения.</b>";
                case PartKind.Separator:
                    return "Отделитель ступеней. Самое слабое место стыка: при разделении рвётся первым."
                        + "\n<b>Диаметр отделителя настраивается: с зажатой ЛКМ ←/→ — диаметр, шаг 0,1 м; отпустите и ПКМ — поставить.</b>"
                        + "\n<b>С зажатой СКМ: ←/→ — поворот вокруг вертикальной оси на 90°, ↑/↓ — наклон на бок на 90° (4 положения).</b>";
                case PartKind.Fairing:
                    return "Плита-основание процедурного обтекателя. После установки ПКМ строит оболочку сегментами: высота и радиус — по прицелу. Замыкается на нижнем крае детали выше или носовым конусом."
                        + "\n<b>Долек: X / Z. Завершить: F. Alt+ПКМ — убрать секцию. Сбросить в полёте: B.</b>"
                        + "\nГотовый обтекатель снова редактируется: прицельтесь в него и нажмите ПКМ (деталь в руке не нужна).";
                case PartKind.HullRing:
                    return "Кольцо корпуса M-05: двойная стенка 128 мм — 16 мм обшивка, 96 мм пустая полость под трубы и провода, 16 мм лайнер. На кольце диаметр берётся у кольца, к которому крепится, и заблокирован; высота — ваша. Вне кольца диаметр задаёте вы."
                        + "\n<b>ЛКМ с зажатием: ←/→ — диаметр (на кольце заблокирован), ↑/↓ — высота, шаг 0,1 м. Отпустите — размер остаётся, ПКМ — поставить.</b> Кольцо ставится открытым."
                        + "\n<b>Свой диаметр — только вне кольца: стрелками «Диаметр кольца» в размерах слота.</b>"
                        + "\n<b>Запаять/распаять: пустая рука (слот 8/9), прицельтесь в кольцо и нажмите ПКМ.</b>"
                        + "\n<b>С зажатой СКМ: ←/→ — поворот кольца вокруг вертикальной оси на 90°, ↑/↓ — наклон на бок на 90° (4 положения).</b>"
                        + "\n<b>Снаружи: зелёная полоса — полость открыта, янтарная — запаяно.</b>";
                case PartKind.HullRingWindow:
                    return "Остеклённое кольцо корпуса M-05W: тот же сегмент, что и M-05, но в наружной обшивке прорезаны два окна (по умолчанию 2 × 54°), закрытые 10-мм стеклом. На кольце диаметр берётся у кольца, к которому крепится, и заблокирован; высота — ваша. Вне кольца диаметр задаёте вы."
                        + "\n<b>ЛКМ с зажатием: ←/→ — диаметр (на кольце заблокирован), ↑/↓ — высота, шаг 0,1 м. Отпустите — размер остаётся, ПКМ — поставить.</b> Кольцо ставится распаянным."
                        + "\n<b>Свой диаметр — только вне кольца: стрелками «Диаметр кольца» в размерах слота.</b>"
                        + "\n<b>Ширина остекления: пустая рука, прицел в стекло, ЛКМ + ←/→ — от 10 до 90 % шагом 10 %.</b>"
                        + "\n<b>Запаять/распаять: пустая рука, прицельтесь в кольцо и нажмите ПКМ — лайнер ставится только на металлические секторы. Остекление при этом остаётся на месте.</b>"
                        + "\n<b>С зажатой СКМ: ←/→ — поворот кольца вокруг вертикальной оси на 90°, ↑/↓ — наклон на бок на 90° (4 положения): окна едут по кругу.</b>"
                        + "\n<b>Стекло всегда в окнах: запайка его не закрывает.</b>";
                case PartKind.Capsule:
                    return "Экипажный модуль Orion. Габариты и масса определяются моделью."
                        + "\n<b>Размеры фиксированные. С зажатой СКМ: ←/→ — поворот вокруг вертикальной оси на 90°, ↑/↓ — наклон на бок на 90° (4 положения).</b>";
                case PartKind.Shelf:
                    return "Полка M-06: процедурная дуга на внутренней стенке кольца корпуса. Ставится только внутрь уже установленного кольца M-05/M-05W — прицельтесь в стенку изнутри и нажмите ПКМ."
                        + "\n<b>Короткое нажатие — дуга 2 м, глубина 1 м. С зажатой ЛКМ: ←/→ — длина дуги (до полного круга), ↑/↓ — глубина от стены; отпустите — размер остаётся, ПКМ — поставить.</b>"
                        + "\n<b>С зажатой СКМ ←/→ — поворот полки по кругу кольца на 90°.</b>"
                        + "\n<b>Глубина ограничена так, чтобы в центре осталась дыра не меньше Ø 1 м. Кольцо снимается вместе с полками.</b>";
                case PartKind.Floor:
                    return "Пол M-07: круглый настил на весь обвод кольца корпуса, с одним лазом у стены. Лаз — «замочная скважина»: прямой паз от стены переходит в круглую голову, поэтому у стены край прямой."
                        + "\n<b>С зажатой ЛКМ: ↑/↓ — размер лаза. С зажатой СКМ: ←/→ — поворот лаза по кругу шагом 90°. Отпустите — форма остаётся, ПКМ — поставить. Без настройки — лаз Ø 0,72 м.</b>"
                        + "\n<b>Пол ставится на любой уровень внутри кольца и снимается вместе с ним. На одном уровне не могут стоять пол и полка.</b>";
                case PartKind.HullCap:
                    return "Крышка M-08: алюминиевая плита с болтами по кругу, утопленным полем и стальным люком с ручкой; снизу — потолочный лайнер с рёбрами. Универсальная: ставится на верхнюю деталь стопки — кольцо, бак, разделитель — и берёт её диаметр."
                        + "\n<b>Прицельтесь в верхнюю деталь — подсветится гнездо; ПКМ — поставить. На кольце крышка берёт диаметр кольца, на другой детали — диаметр её верха; своего размера у крышки нет.</b>"
                        + "\n<b>С зажатой СКМ: ←/→ — поворот крышки вокруг вертикальной оси на 90°, ↑/↓ — наклон на бок на 90° (4 положения).</b>"
                        + "\n<b>Без крышки M-08 торец кольца остаётся открытым и при запуске сам не закрывается — крышку нужно поставить вручную.</b>"
                        + "\n<b>Крышка — обычная деталь: масса входит в ΔV, чертёж и история её хранят. Снятие нижней детали снимает и крышку.</b>";
                case PartKind.Porthole:
                    return "Иллюминатор M-11: крышка верха стопки со стеклом. Вся площадь верха — наклонный конусный стальной обод на болтах (как наконечник ракеты с окном в вершине, плоской полки вокруг нет), в вершине — умеренно выпуклое стекло, поверх стекла — редкий армирующий каркас из крупных прутьев (ступица, меридианы, кольца, кромочный ободок). Ставится на верх кольца вместо крышки M-08, на другой детали берёт диаметр её верха."
                        + "\n<b>Прицельтесь в верхнюю деталь и нажмите ПКМ. С зажатой ЛКМ: ←/→ — диаметр окна (шаг 0,1 м, от малого до почти всего диаметра кольца), ↑/↓ — угол конуса вокруг окна (шаг 5°, 10°…60°; меньше угол — ниже склон, больше — круче наконечник). Выпуклость стекла не меняется: она следует за диаметром окна. Отпустите — размер и угол остаются, ПКМ — поставить.</b>"
                        + "\n<b>С зажатой СКМ: ←/→ — поворот вокруг вертикальной оси на 90°, ↑/↓ — наклон на бок.</b>"
                        + "\n<b>Иллюминатор — обычная деталь: масса входит в ΔV, чертёж и история хранят диаметр окна и угол конуса. Снятие нижней детали снимает и иллюминатор.</b>";
                case PartKind.Chair:
                    return "Кресло оператора M-09: интерьерная деталь кольца корпуса. Стоит на настиле — пол M-07 или дно кольца — и сохраняет глобальную ориентацию: где бы оно ни стояло внутри кольца, оно смотрит в одну сторону, а не разворачивается по окружности стенки. Настоящая деталь аппарата: масса и инерция идут в расчёт, чертёж и историю."
                        + "\n<b>Прицельтесь во внутреннюю стенку кольца M-05/M-05W или в настил и нажмите ПКМ. Кресло встаёт у стенки или в точке прицела на самом верхнем полу этого кольца не выше прицела; если пола нет — на дно кольца.</b>"
                        + "\n<b>С зажатой СКМ ←/→ — поворот кресла вокруг своей оси на 90° (глобальные направления); место установки при этом не меняется.</b>"
                        + "\n<b>Наведётесь на кресло — оно подсветится, E — сесть (E ещё раз — встать).</b>"
                        + "\n<b>Нужно кольцо Ø не меньше 2,0 м и выше кресла (1,40 м) — на коротком кольце места нет. Снятие кольца снимает и кресло.</b>";
                case PartKind.Ladder:
                    return "Лестница M-10: рейки и ступени из алюминиевой трубы, кронштейны на болтах. Ставится на обшивку кольца, бака или отделителя снаружи, на стенку кольца изнутри или вешается на кромку дыры полки M-06."
                        + "\n<b>ПКМ на стенке — верх лестницы (этаж, на который она выходит). Не отпуская ПКМ, ведите прицел вниз до пола; отпустите — поставить.</b>"
                        + "\n<b>У пола M-07 лестница сама поворачивается к лазу. Вниз её можно тянуть через несколько деталей одного радиуса (кольцо → отделитель → бак); двигатели, конусы, капсулу и обтекатель она не пересекает.</b>"
                        + "\n<b>С зажатой СКМ ←/→ — поворот лестницы по кругу вокруг оси детали на 90°.</b>";
                case PartKind.Tv:
                    return "Телевизор M-12: тонкая плоская панель, изогнутая по внутренней стенке кольца корпуса. Показывает экран данных корабля; пустой рукой в стройке ПКМ по установленному телевизору переключает его на навигационный экран (карта системы и план полёта) и обратно."
                        + "\n<b>Прицельтесь во внутреннюю стенку кольца M-05/M-05W и нажмите ПКМ. Панель сама гнётся по ободу кольца; на остекление M-05W не вешается — только на металлические секторы.</b>"
                        + "\n<b>С зажатой СКМ ←/→ — поворот по кругу кольца на 90°. Снятие кольца снимает и телевизор.</b>"
                        + "\n<b>В полёте — обычный интерактивный экран: навелись и E; у экрана данных кликайте кнопки мышью, навигационный открывает карту и планировщик.</b>";
                case PartKind.Joystick:
                    return "Джойстик управления M-13: импортированный рычаг на корпусе-подставке. Ставится на настил внутри кольца (пол M-07, полка M-06 или дно кольца) или у внутренней стенки; ориентация глобальная, СКМ поворачивает на 90°."
                        + "\n<b>В полёте наведите прицел на джойстик и зажмите ПКМ: рычаг следует за прицелом (тангаж и рыскание), колесо мыши скручивает рукоять (крен). Отпустите ПКМ — рычаг вернётся в центр.</b>"
                        + "\n<b>Сидя в кресле, нажмите Alt: вокруг рычага появятся 6 мест — тангаж ±, рыскание ±, крен ±. Наведите прицел на место, нажмите ЛКМ и затем нужную клавишу на клавиатуре. Повторный Alt выходит из настройки, после чего шесть назначенных клавиш управляют кораблём из кресла.</b>"
                        + "\n<b>Джойстик — настоящая деталь: 3,2 кг, входит в чертёж, историю и расчёт; снятие кольца снимает и его.</b>";
                default:
                    return "Блок системы ориентации (РСУ) с пятью соплами. Ставится радиально по кольцу вокруг бака."
                        + "\n<b>Блоков в кольце: клавиши X / Z.</b>";
            }
        }

        private static void AddRow(float x, ref float y, float w, string left, string right)
        {
            GUI.Label(new Rect(x, y, w * 0.55f, 24f), left, BuilderSkin.Muted);
            GUI.Label(new Rect(x + (w * 0.45f), y, w * 0.55f, 24f), right, BuilderSkin.BodyRight);
            y += 26f;
        }

        // Size editor: [««][‹]  value  [›][»»]. Big arrows — 1 m, small ones —
        // 0.1 m; holding repeats the step. readOnly: the value is dictated by the
        // host (a ring on a ring), so the row still shows the inherited number
        // but every arrow is dead.
        private void DrawEditor(float x, ref float y, float w, string label, ref float value,
            float min, float max, int idBase, string format, bool readOnly = false)
        {
            GUI.Label(new Rect(x, y, w * 0.6f, 18f), label, BuilderSkin.Body);
            GUI.Label(new Rect(x + (w * 0.4f), y, w * 0.6f, 18f),
                readOnly
                    ? "от кольца"
                    : min.ToString("0.##") + " – " + max.ToString("0.##") + " м",
                BuilderSkin.TinyRight);
            y += 22f;

            const float btn = 36f;
            const float gap = 4f;
            float cluster = (btn * 2f) + gap;
            float valueW = w - (cluster * 2f) - 16f;

            var bigDown = new Rect(x, y, btn, 34f);
            var smallDown = new Rect(x + btn + gap, y, btn, 34f);
            var box = new Rect(x + cluster + 8f, y, valueW, 34f);
            var smallUp = new Rect(box.xMax + 8f, y, btn, 34f);
            var bigUp = new Rect(smallUp.xMax + gap, y, btn, 34f);

            const float eps = 0.0001f;
            bool canDown = !readOnly && value > min + eps;
            bool canUp = !readOnly && value < max - eps;

            if (StepButton(bigDown, BuilderSkin.DoubleLeft, canDown, idBase, 0.14f))
            {
                value = Nudge(value, -StepBig, min, max);
            }

            if (StepButton(smallDown, BuilderSkin.ChevronLeft, canDown, idBase + 1, 0.05f))
            {
                value = Nudge(value, -StepSmall, min, max);
            }

            if (StepButton(smallUp, BuilderSkin.ChevronRight, canUp, idBase + 2, 0.05f))
            {
                value = Nudge(value, StepSmall, min, max);
            }

            if (StepButton(bigUp, BuilderSkin.DoubleRight, canUp, idBase + 3, 0.14f))
            {
                value = Nudge(value, StepBig, min, max);
            }

            // Value + position bar within the range.
            GUI.Box(box, GUIContent.none, BuilderSkin.ValueBox);
            GUI.Label(new Rect(box.x, box.y - 2f, box.width, box.height - 4f),
                value.ToString(format) + " м", BuilderSkin.ValueText);
            float t = Mathf.InverseLerp(min, max, value);
            var track = new Rect(box.x + 10f, box.yMax - 7f, box.width - 20f, 3f);
            DrawSolid(track, new Color(1f, 1f, 1f, 0.08f));
            DrawSolid(new Rect(track.x, track.y, Mathf.Max(3f, track.width * t), track.height), BuilderSkin.Accent);

            if (!readOnly)
            {
                // Step labels under the buttons.
                GUI.Label(new Rect(bigDown.x, y + 36f, btn, 14f), "1 м", BuilderSkin.TinyCenter);
                GUI.Label(new Rect(smallDown.x, y + 36f, btn, 14f), "0.1 м", BuilderSkin.TinyCenter);
                GUI.Label(new Rect(smallUp.x, y + 36f, btn, 14f), "0.1 м", BuilderSkin.TinyCenter);
                GUI.Label(new Rect(bigUp.x, y + 36f, btn, 14f), "1 м", BuilderSkin.TinyCenter);
            }

            y += 62f;
        }

        /// <summary>
        /// Ring count editor (RCS): [&lt;] N шт. [&gt;]. Values cycle through the
        /// symmetry presets 1/2/3/4/6/8; X/Z do the same in the world.
        /// </summary>
        private void DrawCountEditor(float x, ref float y, float w, string label, ref int count, int idBase, bool petals = false)
        {
            GUI.Label(new Rect(x, y, w * 0.6f, 18f), label, BuilderSkin.Body);
            GUI.Label(new Rect(x + (w * 0.4f), y, w * 0.6f, 18f), "X / Z", BuilderSkin.TinyRight);
            y += 22f;

            const float btn = 36f;
            float valueW = w - (btn * 2f) - 16f;
            var down = new Rect(x, y, btn, 34f);
            var box = new Rect(x + btn + 8f, y, valueW, 34f);
            var up = new Rect(box.xMax + 8f, y, btn, 34f);

            if (StepButton(down, BuilderSkin.ChevronLeft, true, idBase, 0.25f))
            {
                count = petals ? FairingShell.StepPetals(count, -1) : RcsBlockPlacement.Step(count, -1);
            }

            if (StepButton(up, BuilderSkin.ChevronRight, true, idBase + 1, 0.25f))
            {
                count = petals ? FairingShell.StepPetals(count, 1) : RcsBlockPlacement.Step(count, 1);
            }

            GUI.Box(box, GUIContent.none, BuilderSkin.ValueBox);
            GUI.Label(new Rect(box.x, box.y - 2f, box.width, box.height - 4f),
                petals ? FairingShell.PetalsLabel(count) : count + " шт.", BuilderSkin.ValueText);
            GUI.Label(new Rect(x, y + 36f, w, 14f), petals ? "2 / 3 / 4 / 6 / 8 долек" : "1 / 2 / 3 / 4 / 6 / 8 по окружности",
                BuilderSkin.TinyRight);

            y += 62f;
        }

        private static float Nudge(float value, float delta, float min, float max)
        {
            // 0.1 m build lattice: the value is always "round" (0.5, not 0.65), so
            // the size can be matched to a neighbouring tank. Rounding also
            // removes accumulated float error (0.1 + 0.1 + ...).
            return Mathf.Clamp(BuildGrid.Snap(value + delta), min, max);
        }

        // Arrow button: fires on press, repeats while held.
        private bool StepButton(Rect rect, Texture2D icon, bool enabled, int id, float repeat)
        {
            Event e = Event.current;
            bool inside = rect.Contains(e.mousePosition);
            bool pressed = enabled && holdId == id;
            bool hover = enabled && controlsActive && inside && !Dragging;

            GUIStyle style = !enabled ? BuilderSkin.StepDisabled
                : pressed ? BuilderSkin.StepActive
                : hover ? BuilderSkin.StepHover : BuilderSkin.Step;
            GUI.Box(rect, GUIContent.none, style);

            Color tint = !enabled ? new Color(0.55f, 0.56f, 0.58f, 0.30f)
                : pressed ? new Color(1f, 1f, 1f, 1f)
                : new Color(0.82f, 0.84f, 0.86f, 0.95f);
            SetColor(tint);
            GUI.DrawTexture(new Rect(rect.center.x - 13f, rect.center.y - 13f, 26f, 26f), icon);
            SetColor(Color.white);

            if (!enabled || !controlsActive)
            {
                return false;
            }

            if (e.type == EventType.MouseDown && e.button == 0 && inside && !Dragging)
            {
                holdId = id;
                holdNextTime = Time.unscaledTime + 0.45f;
                e.Use();
                return true;
            }

            if (holdId == id && e.type == EventType.Repaint && Time.unscaledTime >= holdNextTime)
            {
                holdNextTime = Time.unscaledTime + repeat;
                return true;
            }

            return false;
        }

        private bool DrawIconButton(Rect rect, Texture2D icon, float iconSize)
        {
            Event e = Event.current;
            bool inside = rect.Contains(e.mousePosition);
            GUI.Box(rect, GUIContent.none, (open && inside) ? BuilderSkin.StepHover : BuilderSkin.Step);
            SetColor(new Color(0.85f, 0.87f, 0.89f, 0.95f));
            GUI.DrawTexture(new Rect(rect.center.x - (iconSize * 0.5f), rect.center.y - (iconSize * 0.5f), iconSize, iconSize), icon);
            SetColor(Color.white);

            if (open && e.type == EventType.MouseDown && e.button == 0 && inside && !Dragging)
            {
                e.Use();
                return true;
            }

            return false;
        }

        // ─── Part grid ───────────────────────────────────────────────────

        /// <summary>How many parts of each catalog card are placed on the pad.</summary>
        private void RefreshPlacedCounts()
        {
            System.Array.Clear(placedCounts, 0, placedCounts.Length);
            IReadOnlyList<PlacedPart> parts = Builder.Parts;
            if (parts == null)
            {
                return;
            }

            for (int p = 0; p < parts.Count; p++)
            {
                PlacedPart part = parts[p];
                for (int c = 0; c < Catalog.Length; c++)
                {
                    if (part.Kind != Catalog[c].Kind)
                    {
                        continue;
                    }

                    if (part.Kind == PartKind.Engine
                        && (part.EngineSpec == null || part.EngineSpec.Id != Catalog[c].EngineId))
                    {
                        continue;
                    }

                    placedCounts[c]++;
                    break;
                }
            }
        }

        private void DrawGrid(Rect r, bool withPlate = true)
        {
            if (withPlate)
            {
                GUI.Box(r, GUIContent.none, BuilderSkin.PanelInner);
            }

            cellTooltip = null;
            RefreshPlacedCounts();

            // Cards of the current tab that match the search.
            visibleCards.Clear();
            for (int i = 0; i < Catalog.Length; i++)
            {
                if ((tabIndex == 0 || InTab(tabIndex, Catalog[i].Kind)) && MatchesSearch(Catalog[i]))
                {
                    visibleCards.Add(i);
                }
            }

            const float inset = 8f;
            const float gap = 4f;
            // Header band under the tabs: their feet run 28 px into the plate, and the cards
            // must start below them — otherwise the first row's top edge is the "line behind
            // the buttons".
            const float header = 34f;
            const int columns = GridColumns;
            var view = new Rect(r.x + inset, r.y + header, r.width - (inset * 2f) - 8f,
                r.height - header - inset);
            float cell = (view.width - (gap * (columns - 1))) / columns;

            // Empty cells fill the visible area, like the reference: the grid is never "short".
            int rowsFilled = Mathf.CeilToInt(visibleCards.Count / (float)columns);
            int rowsVisible = Mathf.CeilToInt((view.height + gap) / (cell + gap));
            int rows = Mathf.Max(1, Mathf.Max(rowsFilled, rowsVisible));
            float contentH = (rows * (cell + gap)) - gap;
            float maxScroll = Mathf.Max(0f, contentH - view.height);
            gridScroll = Mathf.Clamp(gridScroll, 0f, maxScroll);
            gridHovered = r.Contains(Event.current.mousePosition);
            HandleGridScroll(r, maxScroll);

            // The mouse is in global coordinates (before the group): cell hits
            // are tested in those, while drawing is local (the group translates).
            Vector2 mouseTop = Event.current.mousePosition;
            bool mouseInView = view.Contains(mouseTop);
            GUI.BeginGroup(view);
            Event e = Event.current;

            for (int n = 0; n < rows * columns; n++)
            {
                var card = new Rect(
                    (n % columns) * (cell + gap),
                    ((n / columns) * (cell + gap)) - gridScroll,
                    cell, cell);
                if (card.yMax < 0f || card.y > view.height)
                {
                    continue;                            // whole row off-screen
                }

                if (n >= visibleCards.Count)
                {
                    GUI.Box(card, GUIContent.none, BuilderSkin.PartCardEmpty);   // empty slot
                    continue;
                }

                int i = visibleCards[n];
                var cardTop = new Rect(view.x + card.x, view.y + card.y, cell, cell);
                CatalogEntry entry = Catalog[i];
                PartKind kind = entry.Kind;
                EngineSpec spec = EngineSpecFor(entry);
                bool selected = statsIndex == i;
                bool hover = controlsActive && !Dragging && mouseInView && cardTop.Contains(mouseTop);

                GUI.Box(card, GUIContent.none,
                    selected ? BuilderSkin.PartCardSelected : hover ? BuilderSkin.PartCardHover : BuilderSkin.PartCard);

                if (hover)
                {
                    cellTooltip = PartCatalog.DisplayName(kind, spec);
                }

                // The cell shows the kind's own portrait — the part in the studio, no
                // floor: the coordinate grid belongs to the big card on the right, at
                // 100 px it was only noise under the model.
                Texture2D picture = PartIcons.Get(kind, entry.EngineId);

                // Full-bleed portrait over the card colour (keyed alpha: the model keeps
                // its own colours, the rest is card).
                var photo = new Rect(card.x + 4f, card.y + 4f, card.width - 8f, card.height - 8f);
                if (photo.width > 4f && photo.height > 4f && picture != null)
                {
                    GUI.DrawTexture(photo, picture, ScaleMode.StretchToFill, true);
                }

                // Bottom-right: how many of this part are placed (where the reference shows stock).
                if (placedCounts[i] > 0)
                {
                    DrawOutlinedLabel(new Rect(card.x, card.y, card.width - 8f, card.height - 4f),
                        placedCounts[i].ToString(), BuilderSkin.CountText);
                }

                if (controlsActive && e.type == EventType.MouseDown && e.button == 0 && !Dragging
                    && mouseInView && cardTop.Contains(mouseTop))
                {
                    statsIndex = i;

                    // The card is a "next placement" draft: further size edits do
                    // not touch slots the player did not select. The draft starts
                    // as the selected slot looks.
                    if (editSlot != null && editSlot.Occupied && MatchesEntry(entry, editSlot.Preset))
                    {
                        drafts[i] = editSlot.Preset;
                    }

                    editSlot = null;

                    if (e.clickCount >= 2)
                    {
                        AssignToHotbar(entry);       // double click — into a free slot
                    }
                    else
                    {
                        dragPreset = StatsPreset();  // what the window shows is dragged
                        dragIcon = picture;
                        dragFromHotbar = -1;
                        dragOrigin = mouseTop;
                        dragMoved = false;
                    }

                    e.Use();
                }
            }

            GUI.EndGroup();

            // Thin scrollbar at the right edge (wheel scrolls; this one only shows the position).
            if (maxScroll > 0f)
            {
                var track = new Rect(r.xMax - 12f, r.y + inset, 4f, r.height - (inset * 2f));
                DrawSolid(track, new Color(1f, 1f, 1f, 0.06f));
                float thumbH = Mathf.Max(36f, track.height * (view.height / contentH));
                float t = gridScroll / maxScroll;
                DrawSolid(new Rect(track.x, Mathf.Lerp(track.y, track.yMax - thumbH, t), track.width, thumbH),
                    new Color(1f, 1f, 1f, 0.30f));
            }
        }

        private bool DrawTextButton(Rect rect, string text, GUIStyle normal, GUIStyle hover, GUIStyle textStyle)
        {
            Event e = Event.current;
            bool inside = rect.Contains(e.mousePosition);
            GUI.Box(rect, GUIContent.none, (controlsActive && inside) ? hover : normal);
            GUI.Label(rect, text, textStyle);

            if (controlsActive && e.type == EventType.MouseDown && e.button == 0 && inside && !Dragging)
            {
                e.Use();
                return true;
            }

            return false;
        }

        private int FindInHotbar(CatalogEntry entry)
        {
            for (int i = 0; i < hotbar.Length; i++)
            {
                if (hotbar[i].Occupied && MatchesEntry(entry, hotbar[i].Preset))
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>
        /// Double click on a card: a copy of the shown preset into a free slot.
        /// A copy, so one card can easily produce slots with different sizes (an
        /// engine has no sizes — a copy of the same model).
        /// </summary>
        private void AssignToHotbar(CatalogEntry entry)
        {
            int target = -1;
            for (int i = 0; i < hotbar.Length; i++)
            {
                if (!hotbar[i].Occupied)
                {
                    target = i;
                    break;
                }
            }

            if (target < 0)
            {
                int existing = FindInHotbar(entry);
                SetHotbarIndex(existing >= 0 ? existing : (hotbarIndex >= 0 ? hotbarIndex : 0));
                return;
            }

            AssignPreset(target, StatsPreset());
            SetHotbarIndex(target);
        }

        // ─── Eyedropper (middle mouse) ───────────────────────────────────────

        /// <summary>
        /// Middle mouse on a placed part: put an identical preset into a free
        /// hotbar slot (or into the current one when all are occupied) and select
        /// it. This is how a player matches an existing stage diameter without
        /// reading numbers off the stats column.
        /// </summary>
        private void PickAimedPart()
        {
            if (Builder == null || !Builder.TryGetAimedPart(out PlacedPart part, out string name))
            {
                return;
            }

            int ringSize = part.Group != 0 ? CountGroup(part.Group) : 1;
            PartPreset preset = PresetForPart(part, ringSize);

            int target = -1;
            for (int i = 0; i < hotbar.Length; i++)
            {
                if (!hotbar[i].Occupied)
                {
                    target = i;
                    break;
                }
            }

            if (target < 0)
            {
                target = hotbarIndex >= 0 ? hotbarIndex : 0;
            }

            AssignPreset(target, preset);
            SetHotbarIndex(target);
            pickToast = "ВЗЯТО: " + name;
            pickToastUntil = Time.unscaledTime + 2.4f;
        }

        private int CountGroup(int group)
        {
            int count = 0;
            System.Collections.Generic.IReadOnlyList<PlacedPart> parts = Builder.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                if (parts[i].Group == group)
                {
                    count++;
                }
            }

            return Mathf.Max(1, count);
        }

        /// <summary>Preset that recreates a placed part with its frozen sizes.</summary>
        private static PartPreset PresetForPart(PlacedPart part, int ringSize)
        {
            return new PartPreset
            {
                Kind = part.Kind,
                Form = part.Form,
                Radius = part.SizeA,
                TopRadius = part.SizeTop,
                Height = part.Kind == PartKind.Separator ? 0f : part.SizeB,
                Load = part.Metrics.Load,
                EngineId = part.EngineSpec != null ? part.EngineSpec.Id : null,
                Count = part.Kind == PartKind.Fairing && part.Fairing != null
                    ? part.Fairing.Petals
                    : part.Kind == PartKind.RcsBlock ? ringSize : 0,
                // A picked ring keeps the size it was picked with: that is the
                // part the player pointed at, not a default to be inherited.
                // (Attached to another ring it still takes that ring's diameter:
                // the stack is one tube.)
                DiameterSet = PartCatalog.IsHullRing(part.Kind),
            };
        }

        // ─── Drag and drop ──────────────────────────────────────────────────

        private void HandleDragRelease()
        {
            Event current = Event.current;
            if (Dragging && !dragMoved && (current.mousePosition - dragOrigin).sqrMagnitude > DragThreshold * DragThreshold)
            {
                dragMoved = true;                    // moved — this is already a drag, not a click
            }

            if (current.type != EventType.MouseUp || !Dragging)
            {
                return;
            }

            if (!open)
            {
                ResetDrag();
                return;
            }

            if (dragMoved)
            {
                PartPreset dragged = dragPreset.Value;
                bool dropped = false;
                for (int i = 0; i < hotbar.Length; i++)
                {
                    if (!HotbarSlotRect(i).Contains(current.mousePosition))
                    {
                        continue;
                    }

                    if (dragFromHotbar >= 0 && dragFromHotbar != i)
                    {
                        SwapSlots(dragFromHotbar, i);    // moving = swapping
                    }
                    else
                    {
                        AssignPreset(i, dragged);        // from the inventory — a copy of the preset
                    }

                    SetHotbarIndex(i);
                    dropped = true;
                    break;
                }

                if (!dropped && dragFromHotbar >= 0)
                {
                    ClearSlot(dragFromHotbar);           // dropped outside — remove from the panel
                    ApplySelection();
                }
            }

            ResetDrag();
            current.Use();
        }

        private void ResetDrag()
        {
            dragPreset = null;
            dragIcon = null;
            dragFromHotbar = -1;
            dragMoved = false;
        }

        private void DrawDragIcon()
        {
            if (!Dragging || !open || !dragMoved)
            {
                return;
            }

            Vector2 mouse = Event.current.mousePosition;
            var rect = new Rect(mouse.x - 30f, mouse.y - 30f, 60f, 60f);
            SetColor(new Color(0.30f, 0.55f, 0.85f, 0.50f));
            GUI.Box(Expand(rect, 20f), GUIContent.none, BuilderSkin.Glow);
            SetColor(new Color(1f, 1f, 1f, 0.95f));
            Texture2D picture = dragIcon != null ? dragIcon : PartIcons.Get(dragPreset.Value.Kind, dragPreset.Value.EngineId);
            GUI.DrawTexture(rect, picture, ScaleMode.ScaleToFit);
            SetColor(Color.white);
        }

        // ─── Misc ──────────────────────────────────────────────────────────

        /// <summary>
        /// Engine spec of the preset (by EngineId from the EngineSpecs registry;
        /// an empty Id is the default engine). The stats do not depend on whether
        /// the model is loaded.
        /// </summary>
        private static EngineSpec EngineSpecFor(PartPreset preset)
        {
            return EngineSpecs.Get(preset.EngineId);
        }

        /// <summary>Engine spec of the card (null for non-engines).</summary>
        private static EngineSpec EngineSpecFor(CatalogEntry entry)
        {
            return entry.Kind == PartKind.Engine ? EngineSpecs.Get(entry.EngineId) : null;
        }

        private static string FormatThrust(EngineSpec spec)
        {
            return spec == null ? "—" : (spec.ThrustVacuumNewtons / 1000d).ToString("0.#") + " кН";
        }

        private static string FormatIsp(EngineSpec spec)
        {
            return spec == null ? "—" : spec.IspVacuumSeconds.ToString("0.#") + " с";
        }

        private static string KindLabel(PartKind kind)
        {
            switch (kind)
            {
                case PartKind.Engine: return "Двигатель";
                case PartKind.FuelTank: return "Ёмкость · настраиваемая";
                case PartKind.Capsule: return "Модуль экипажа · фиксированный";
                case PartKind.RcsBlock: return "Блок РСУ · радиальный";
                case PartKind.Fairing: return "Обтекатель · процедурный";
                case PartKind.HullRing: return "Кольцо корпуса M-05 · двойная стенка";
                case PartKind.HullRingWindow: return "Кольцо корпуса M-05W · остекление";
                case PartKind.Shelf: return "Полка корпуса M-06 · дуговая";
                case PartKind.Floor: return "Пол корпуса M-07 · круглый лаз";
                case PartKind.HullCap: return "Крышка корпуса M-08 · на верхнюю деталь";
                case PartKind.Porthole: return "Иллюминатор M-11 · окно на верхнюю деталь";
                case PartKind.Chair: return "Кресло оператора M-09 · интерьер";
                case PartKind.Ladder: return "Лестница M-10 · на стенку или кромку полки";
                case PartKind.Tv: return "Телевизор M-12 · экран данных / навигация · гнётся по кольцу";
                case PartKind.Joystick: return "Джойстик M-13 · ориентация корабля · 6 клавиш по Alt в кресле";
                default: return "Разделение ступеней";
            }
        }

        /// <summary>
        /// Kind label with the engine spec: a vacuum-only upper stage engine gets
        /// an extra tag.
        /// </summary>
        private static string KindLabel(PartKind kind, EngineSpec engine)
        {
            string label = KindLabel(kind);
            return engine != null && engine.VacuumOnly ? label + " · вакуумный" : label;
        }

        /// <summary>Whether the tank is conical: top radius set and different from the bottom.</summary>
        private static bool IsCone(PartMetrics metrics)
        {
            return metrics.TopRadius > 0.01f
                && Mathf.Abs(metrics.TopRadius - metrics.Radius) > 1e-3f;
        }

        private static string FormatMass(double kg)
        {
            return kg >= 1000d ? (kg / 1000d).ToString("F1") + " т" : kg.ToString("F0") + " кг";
        }

        private static Rect Expand(Rect rect, float amount)
        {
            return new Rect(rect.x - amount, rect.y - amount, rect.width + (amount * 2f), rect.height + (amount * 2f));
        }

        // Single point for setting colour: accounts for the window animation transparency.
        private void SetColor(Color color)
        {
            GUI.color = new Color(color.r, color.g, color.b, color.a * uiAlpha);
        }

        private void DrawSolid(Rect rect, Color color)
        {
            SetColor(color);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            SetColor(Color.white);
        }

        /// <summary>Label with a dark outline: readable over the 3D scene without a plate.</summary>
        private void DrawOutlinedLabel(Rect rect, string text, GUIStyle style)
        {
            SetColor(new Color(0f, 0f, 0f, 0.85f));
            GUI.Label(new Rect(rect.x - 1.5f, rect.y, rect.width, rect.height), text, style);
            GUI.Label(new Rect(rect.x + 1.5f, rect.y, rect.width, rect.height), text, style);
            GUI.Label(new Rect(rect.x, rect.y - 1.5f, rect.width, rect.height), text, style);
            GUI.Label(new Rect(rect.x, rect.y + 1.5f, rect.width, rect.height), text, style);
            SetColor(Color.white);
            GUI.Label(rect, text, style);
        }

        private void DrawOutline(Rect rect, float thickness, Color color)
        {
            DrawSolid(new Rect(rect.x, rect.y, rect.width, thickness), color);
            DrawSolid(new Rect(rect.x, rect.yMax - thickness, rect.width, thickness), color);
            DrawSolid(new Rect(rect.x, rect.y, thickness, rect.height), color);
            DrawSolid(new Rect(rect.xMax - thickness, rect.y, thickness, rect.height), color);
        }
    }
}

