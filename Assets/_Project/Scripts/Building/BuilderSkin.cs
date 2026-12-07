using Galilego.UI;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// Building UI skin — light gray theme. Textures are drawn in code (rounded
    /// rectangles via SDF, soft shadows, chevrons, cross, vignette); the
    /// typeface is the game-wide Noto Sans from <see cref="UiFonts"/>.
    /// Independent of CheatGuiSkin, so the cheat menu and building are styled
    /// separately.
    ///
    /// Textures are kept in static fields (otherwise the GC would eat the native
    /// objects and GUIStyle would hold a dangling pointer), and Build() rebuilds
    /// everything if Unity destroyed a texture (disabled domain reload).
    /// </summary>
    internal static class BuilderSkin
    {
        // ─── Palette (dark charcoal, like the reference inventory) ─
        public static readonly Color Accent = new Color(0.30f, 0.55f, 0.85f, 1f);
        public static readonly Color AccentDim = new Color(0.30f, 0.55f, 0.85f, 0.30f);
        public static readonly Color TextMain = new Color(0.86f, 0.87f, 0.88f, 1f);
        public static readonly Color TextMuted = new Color(0.60f, 0.61f, 0.63f, 1f);
        public static readonly Color Line = new Color(1f, 1f, 1f, 0.10f);
        public static readonly Color Good = new Color(0.35f, 0.78f, 0.50f, 1f);
        public static readonly Color DangerText = new Color(0.92f, 0.62f, 0.62f, 1f);

        /// <summary>Active tab text (orange, like the reference inventory).</summary>
        public static readonly Color Highlight = new Color(1.00f, 0.56f, 0.12f, 1f);

        /// <summary>Thin line under every tab.</summary>
        public static readonly Color TabLine = new Color(0.27f, 0.62f, 0.80f, 1f);

        /// <summary>Shadow around windows and panels (tints Glow).</summary>
        public static readonly Color Shadow = new Color(0f, 0f, 0f, 0.45f);

        // ─── Frame styles (GUI.Box) ───────────────────────────────────────────
        public static GUIStyle Window { get; private set; }
        public static GUIStyle PanelInner { get; private set; }
        public static GUIStyle Plate { get; private set; }
        public static GUIStyle Viewport { get; private set; }
        public static GUIStyle Slot { get; private set; }
        public static GUIStyle SlotHover { get; private set; }
        public static GUIStyle SlotSelected { get; private set; }
        public static GUIStyle Card { get; private set; }
        public static GUIStyle CardHover { get; private set; }
        public static GUIStyle CardSelected { get; private set; }
        public static GUIStyle Step { get; private set; }
        public static GUIStyle StepHover { get; private set; }
        public static GUIStyle StepActive { get; private set; }
        public static GUIStyle StepDisabled { get; private set; }
        public static GUIStyle ValueBox { get; private set; }
        public static GUIStyle Key { get; private set; }
        public static GUIStyle Pill { get; private set; }
        public static GUIStyle Danger { get; private set; }
        public static GUIStyle DangerHover { get; private set; }
        public static GUIStyle Track { get; private set; }
        public static GUIStyle Glow { get; private set; }

        // ─── Key reference card (the hints panel) ────────────────────────────
        // A separate material from the inventory: an instrument plate with a
        // top bevel, fine grain and a tight contact shadow. Keycaps are raised
        // caps (light top edge, dark bottom lip), targets are outlined tags.
        public static GUIStyle HintPanel { get; private set; }
        public static GUIStyle HintPanelHover { get; private set; }
        public static GUIStyle HintKey { get; private set; }
        public static GUIStyle HintTag { get; private set; }
        public static GUIStyle HintClose { get; private set; }
        public static GUIStyle HintShadow { get; private set; }

        // Reference-style inventory: flat grid cells, tabs, search, stat pills.
        public static GUIStyle Cell { get; private set; }
        public static GUIStyle CellHover { get; private set; }
        public static GUIStyle CellSelected { get; private set; }
        public static GUIStyle Tab { get; private set; }
        public static GUIStyle TabHover { get; private set; }
        public static GUIStyle SearchBox { get; private set; }
        public static GUIStyle SearchField { get; private set; }
        public static GUIStyle Stat { get; private set; }
        public static GUIStyle DescBox { get; private set; }

        // Blueprint window: primary (accent) action and the two text roles of a
        // saved-rocket card. The card photo is a render, so the type stays quiet.
        public static GUIStyle Primary { get; private set; }
        public static GUIStyle PrimaryHover { get; private set; }
        public static GUIStyle BlueprintName { get; private set; }
        public static GUIStyle BlueprintMeta { get; private set; }

        // Blueprint sheet: a clear glass header with raised tabs, a smoked-glass
        // body and soft rounded cards. The game world stays visible through it.
        public static GUIStyle BlueprintWindow { get; private set; }
        public static GUIStyle BlueprintBody { get; private set; }
        public static GUIStyle BlueprintTab { get; private set; }
        public static GUIStyle BlueprintTabIdle { get; private set; }
        public static GUIStyle BlueprintTabHover { get; private set; }
        public static GUIStyle BlueprintSectionTab { get; private set; }
        public static GUIStyle BlueprintWell { get; private set; }
        public static GUIStyle BlueprintSearch { get; private set; }
        public static GUIStyle BlueprintCell { get; private set; }
        public static GUIStyle BlueprintCellHover { get; private set; }
        public static GUIStyle BlueprintCellSelected { get; private set; }
        /// <summary>White rounded fill: tint it with GUI.color for flat panels, cards and buttons.</summary>
        public static GUIStyle FlatRound { get; private set; }
        /// <summary>Same, with large corners: blueprint cards and section wells.</summary>
        public static GUIStyle FlatCard { get; private set; }
        /// <summary>White 22 px rounded plate: the hangar window body and its rim.</summary>
        public static GUIStyle FlatWindow { get; private set; }
        /// <summary>White 12 px rounded plate: a window's protruding pad (a "tooth").</summary>
        public static GUIStyle FlatTooth { get; private set; }
        /// <summary>White fill with rounded top corners and an open bottom: a tab face.</summary>
        public static GUIStyle FlatTab { get; private set; }
        /// <summary>White fill with rounded bottom corners and an open top: a key face.</summary>
        public static GUIStyle FlatFoot { get; private set; }

        // ─── Text styles ─────────────────────────────────────────────────
        public static GUIStyle TitleText { get; private set; }
        public static GUIStyle NameText { get; private set; }
        public static GUIStyle NameTextCenter { get; private set; }
        public static GUIStyle Heading { get; private set; }
        public static GUIStyle Body { get; private set; }
        public static GUIStyle BodyRight { get; private set; }
        public static GUIStyle Muted { get; private set; }
        public static GUIStyle MutedRight { get; private set; }
        public static GUIStyle MutedCenter { get; private set; }
        public static GUIStyle Tiny { get; private set; }
        public static GUIStyle TinyRight { get; private set; }
        public static GUIStyle TinyCenter { get; private set; }
        public static GUIStyle CardName { get; private set; }
        public static GUIStyle CardKind { get; private set; }
        public static GUIStyle ValueText { get; private set; }
        public static GUIStyle KeyText { get; private set; }
        public static GUIStyle PillText { get; private set; }
        public static GUIStyle ButtonText { get; private set; }
        public static GUIStyle DangerButtonText { get; private set; }
        public static GUIStyle TabText { get; private set; }
        public static GUIStyle TabTextActive { get; private set; }
        public static GUIStyle StatText { get; private set; }
        public static GUIStyle DescText { get; private set; }
        public static GUIStyle PreviewName { get; private set; }
        public static GUIStyle SlotNumber { get; private set; }
        public static GUIStyle CountText { get; private set; }
        public static GUIStyle SearchPlaceholder { get; private set; }

        // Hint card text — technical OS face (Bahnschrift, like the pause menu).
        public static GUIStyle HintTitle { get; private set; }
        public static GUIStyle HintSection { get; private set; }
        public static GUIStyle HintLabel { get; private set; }
        public static GUIStyle HintKeyText { get; private set; }
        public static GUIStyle HintTagText { get; private set; }
        public static GUIStyle HintChipText { get; private set; }

        // Slot-name toast above the hotbar — plain HUD text, no plate.
        public static GUIStyle HotbarNameText { get; private set; }
        public static GUIStyle HotbarDetailText { get; private set; }

        // ─── Icons ──────────────────────────────────────────────────────────
        public static Texture2D ChevronLeft { get; private set; }
        public static Texture2D ChevronRight { get; private set; }
        public static Texture2D DoubleLeft { get; private set; }
        public static Texture2D DoubleRight { get; private set; }
        public static Texture2D Cross { get; private set; }
        public static Texture2D Dot { get; private set; }
        public static Texture2D Vignette { get; private set; }
        public static Texture2D Search { get; private set; }

        private static bool built;
        private static Texture2D guard;     // it tells us the textures were destroyed

        // Keep references to all textures so the GC doesn't collect them.
        private static readonly System.Collections.Generic.List<Texture2D> Keep =
            new System.Collections.Generic.List<Texture2D>();

        public static void Build()
        {
            if (built && guard != null)
            {
                return;
            }

            built = false;
            Keep.Clear();

            // Windows and panels: dark charcoal, flat, like the reference inventory.
            Window = Box(Rounded(48, 16f, C(0.105f, 0.112f, 0.120f, 0.95f), C(0.060f, 0.064f, 0.070f, 1f), 1.2f), 20);
            PanelInner = Box(Rounded(32, 10f, C(0.125f, 0.132f, 0.140f, 1f), C(0.090f, 0.096f, 0.102f, 1f), 1.0f), 12);
            Plate = Box(Rounded(40, 14f, C(0.120f, 0.128f, 0.136f, 0.95f), C(0.070f, 0.075f, 0.080f, 1f), 1.2f), 16);
            // Pill border = the corner radius (14): pills are drawn 28–34 px tall,
            // and a 16 px border needs 32 px, so the shortest ones squeezed their
            // top/bottom slices into a seam across the middle.
            Pill = Box(Rounded(40, 14f, C(0.150f, 0.158f, 0.168f, 0.96f), C(0.085f, 0.090f, 0.096f, 1f), 1.2f), 14);
            Viewport = Box(Rounded(48, 14f, C(0.168f, 0.176f, 0.186f, 1f), C(0.110f, 0.116f, 0.122f, 1f), 1.2f), 16);

            // Hotbar slots: separate dark squares; the selected one gets a white outline.
            Slot = Box(Rounded(32, 9f, C(0.165f, 0.172f, 0.180f, 0.94f), C(0.100f, 0.105f, 0.110f, 1f), 1.2f), 11);
            SlotHover = Box(Rounded(32, 9f, C(0.215f, 0.222f, 0.232f, 0.96f), C(0.470f, 0.470f, 0.490f, 1f), 1.6f), 11);
            SlotSelected = Box(Rounded(32, 9f, C(0.195f, 0.202f, 0.212f, 0.96f), C(0.96f, 0.96f, 0.96f, 1f), 2.6f), 11);
            Card = Box(Rounded(32, 10f, C(0.165f, 0.172f, 0.180f, 1f), C(0.105f, 0.110f, 0.115f, 1f), 1.2f), 12);
            CardHover = Box(Rounded(32, 10f, C(0.205f, 0.212f, 0.222f, 1f), C(0.470f, 0.470f, 0.490f, 1f), 1.6f), 12);
            CardSelected = Box(Rounded(32, 10f, C(0.330f, 0.340f, 0.355f, 1f), C(0.640f, 0.650f, 0.670f, 1f), 2.2f), 12);

            // Inventory grid cells (flat, slightly rounded) and tabs.
            Cell = Box(Rounded(24, 5f, C(0.168f, 0.176f, 0.186f, 1f), C(0.168f, 0.176f, 0.186f, 1f), 0.5f), 8);
            CellHover = Box(Rounded(24, 5f, C(0.215f, 0.224f, 0.236f, 1f), C(0.330f, 0.340f, 0.355f, 1f), 1.2f), 8);
            CellSelected = Box(Rounded(24, 5f, C(0.335f, 0.345f, 0.360f, 1f), C(0.640f, 0.650f, 0.670f, 1f), 2.2f), 8);
            Tab = Box(Rounded(24, 5f, C(0.140f, 0.150f, 0.160f, 1f), C(0.140f, 0.150f, 0.160f, 1f), 0.5f), 8);
            TabHover = Box(Rounded(24, 5f, C(0.190f, 0.200f, 0.212f, 1f), C(0.190f, 0.200f, 0.212f, 1f), 0.5f), 8);
            SearchBox = Box(Rounded(32, 11f, C(0.085f, 0.090f, 0.096f, 1f), C(0.175f, 0.184f, 0.195f, 1f), 1.2f), 12);
            Stat = Box(Rounded(32, 11f, C(0.175f, 0.183f, 0.194f, 1f), C(0.175f, 0.183f, 0.194f, 1f), 0.5f), 12);
            DescBox = Box(Rounded(32, 12f, C(0.150f, 0.158f, 0.168f, 1f), C(0.150f, 0.158f, 0.168f, 1f), 0.5f), 14);

            // Blueprint window: one accent action, and a card body that lets the
            // render speak. Primary is the only filled blue control in the builder.
            Primary = Box(Rounded(32, 9f, C(0.190f, 0.380f, 0.620f, 1f), C(0.380f, 0.640f, 0.940f, 1f), 1.6f), 11);
            PrimaryHover = Box(Rounded(32, 9f, C(0.250f, 0.470f, 0.740f, 1f), C(0.540f, 0.780f, 1.000f, 1f), 1.8f), 11);

            // Blueprint sheet: clear glass above the body line, smoked glass
            // below it. Alphas are the point — the launch site must read through
            // the window, not just around it.
            BlueprintWindow = Box(Rounded(64, 22f, C(0.030f, 0.036f, 0.042f, 0.00f), C(0.340f, 0.360f, 0.390f, 0.75f), 1.2f), 26);
            BlueprintBody = Box(RoundedBottom(64, 22f, C(0.050f, 0.056f, 0.063f, 0.82f), C(0.300f, 0.320f, 0.350f, 0.45f), 1.2f), 26);
            BlueprintTab = Box(Rounded(36, 10f, C(0.080f, 0.090f, 0.100f, 0.78f), C(0.500f, 0.530f, 0.570f, 0.80f), 1.4f), 13);
            BlueprintTabIdle = Box(Rounded(36, 10f, C(0.120f, 0.132f, 0.145f, 0.65f), C(0.300f, 0.320f, 0.350f, 0.55f), 1.0f), 13);
            BlueprintTabHover = Box(Rounded(36, 10f, C(0.170f, 0.184f, 0.198f, 0.82f), C(0.600f, 0.640f, 0.680f, 0.90f), 1.4f), 13);
            BlueprintSectionTab = Box(RoundedTop(56, 12f, C(0.070f, 0.078f, 0.086f, 0.76f), C(0.360f, 0.390f, 0.420f, 0.60f), 1.2f), 16);
            BlueprintWell = Box(Rounded(40, 10f, C(0.120f, 0.128f, 0.138f, 0.56f), C(0.260f, 0.280f, 0.300f, 0.40f), 1.0f), 16);
            BlueprintSearch = Box(Rounded(32, 11f, C(0.050f, 0.056f, 0.063f, 0.70f), C(0.330f, 0.350f, 0.380f, 0.55f), 1.2f), 12);
            BlueprintCell = Box(Rounded(48, 14f, C(0.170f, 0.178f, 0.189f, 0.80f), C(0.150f, 0.157f, 0.166f, 0.80f), 1.0f), 20);
            BlueprintCellHover = Box(Rounded(48, 14f, C(0.210f, 0.220f, 0.232f, 0.85f), C(0.400f, 0.410f, 0.430f, 0.85f), 1.4f), 20);
            BlueprintCellSelected = Box(Rounded(48, 14f, C(0.330f, 0.340f, 0.355f, 0.90f), C(0.700f, 0.720f, 0.750f, 0.90f), 2.2f), 20);
            FlatRound = Box(Rounded(40, 10f, Color.white, Color.white, 0.5f), 12);
            FlatCard = Box(Rounded(56, 18f, Color.white, Color.white, 0.5f), 20);
            FlatWindow = Box(Rounded(64, 22f, Color.white, Color.white, 0.5f), 26);
            FlatTooth = Box(Rounded(48, 12f, Color.white, Color.white, 0.5f), 14);
            FlatTab = Box(RoundedTopOpen(48, 12f, Color.white, Color.white, 0.5f), 14);
            FlatFoot = Box(RoundedBottom(48, 12f, Color.white, Color.white, 0.5f), 14);

            // Arrow buttons.
            Step = Box(Rounded(32, 9f, C(0.215f, 0.224f, 0.236f, 1f), C(0.135f, 0.142f, 0.150f, 1f), 1.2f), 11);
            StepHover = Box(Rounded(32, 9f, C(0.280f, 0.290f, 0.305f, 1f), C(0.480f, 0.480f, 0.500f, 1f), 1.6f), 11);
            StepActive = Box(Rounded(32, 9f, C(0.240f, 0.400f, 0.600f, 1f), C(0.40f, 0.65f, 0.92f, 1f), 1.6f), 11);
            StepDisabled = Box(Rounded(32, 9f, C(0.160f, 0.167f, 0.175f, 1f), C(0.130f, 0.136f, 0.143f, 1f), 1.2f), 11);
            ValueBox = Box(Rounded(32, 9f, C(0.085f, 0.090f, 0.096f, 1f), C(0.060f, 0.064f, 0.068f, 1f), 1.2f), 11);
            Key = Box(Rounded(24, 6f, C(0.195f, 0.203f, 0.214f, 1f), C(0.120f, 0.126f, 0.133f, 1f), 1.2f), 8);
            Danger = Box(Rounded(32, 9f, C(0.380f, 0.200f, 0.200f, 1f), C(0.540f, 0.290f, 0.290f, 1f), 1.2f), 11);
            DangerHover = Box(Rounded(32, 9f, C(0.500f, 0.265f, 0.265f, 1f), C(0.740f, 0.360f, 0.360f, 1f), 1.5f), 11);
            Track = Box(Rounded(16, 5f, C(0.100f, 0.105f, 0.110f, 1f), C(0.070f, 0.074f, 0.078f, 1f), 1f), 6);
            // Border = the fade width (20), not the whole 30 px of the solid box:
            // pills are 34 px tall and their glow rect is only ~54 px, so a 30 px
            // border made the top/bottom slices overlap and squeeze their solid
            // part into a hard 1 px line (a grey line above/below every label).
            Glow = Box(MakeGlow(64, 20f, 12f), 20);

            // Hints card: a top-lit instrument plate with fine grain, raised
            // keycaps and a tight contact shadow (not the soft window glow).
            HintPanel = Box(HintPlate(64, 9f,
                C(0.145f, 0.160f, 0.180f, 0.97f), C(0.086f, 0.095f, 0.108f, 0.98f),
                C(0.40f, 0.43f, 0.47f, 0.50f), C(0.020f, 0.024f, 0.030f, 0.90f), true), 12);
            HintPanelHover = Box(HintPlate(64, 9f,
                C(0.180f, 0.196f, 0.218f, 0.98f), C(0.105f, 0.115f, 0.130f, 0.98f),
                C(0.48f, 0.51f, 0.55f, 0.60f), C(0.020f, 0.024f, 0.030f, 0.90f), true), 12);
            HintKey = Box(HintPlate(32, 4.5f,
                C(0.290f, 0.310f, 0.340f, 1f), C(0.168f, 0.182f, 0.202f, 1f),
                C(0.56f, 0.58f, 0.61f, 0.90f), C(0.055f, 0.062f, 0.072f, 0.95f), false), 6);
            HintTag = Box(HintRing(24, 5f, C(0.62f, 0.66f, 0.72f, 0.42f)), 6);
            HintClose = Box(Rounded(24, 6f, C(1f, 1f, 1f, 0.11f), C(1f, 1f, 1f, 0.11f), 0.5f), 6);
            HintShadow = Box(MakeGlow(64, 8f, 9f), 18);

            // Text.
            TitleText = Text(20, TextMain, TextAnchor.MiddleLeft, FontStyle.Bold);
            NameText = Text(17, TextMain, TextAnchor.MiddleLeft, FontStyle.Bold);
            NameTextCenter = Text(17, TextMain, TextAnchor.MiddleCenter, FontStyle.Bold);
            Heading = Text(12, Accent, TextAnchor.MiddleLeft, FontStyle.Bold);
            Body = Text(14, TextMain, TextAnchor.MiddleLeft, FontStyle.Normal);
            BodyRight = Text(14, TextMain, TextAnchor.MiddleRight, FontStyle.Bold);
            Muted = Text(14, TextMuted, TextAnchor.MiddleLeft, FontStyle.Normal);
            MutedRight = Text(14, TextMuted, TextAnchor.MiddleRight, FontStyle.Normal);
            MutedCenter = Text(14, TextMuted, TextAnchor.MiddleCenter, FontStyle.Normal);
            Tiny = Text(11, TextMuted, TextAnchor.MiddleLeft, FontStyle.Normal);
            TinyRight = Text(11, TextMuted, TextAnchor.MiddleRight, FontStyle.Normal);
            TinyCenter = Text(11, TextMuted, TextAnchor.MiddleCenter, FontStyle.Normal);
            CardName = Text(15, TextMain, TextAnchor.MiddleCenter, FontStyle.Bold);
            // Subtitle under the name — WHITE and word-wrapped ("Engine · vacuum"
            // does not fit a narrow card on one line).
            CardKind = Text(12, TextMain, TextAnchor.MiddleCenter, FontStyle.Normal);
            CardKind.wordWrap = true;
            ValueText = Text(18, TextMain, TextAnchor.MiddleCenter, FontStyle.Bold);
            KeyText = Text(12, new Color(0.82f, 0.84f, 0.86f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            PillText = Text(14, TextMain, TextAnchor.MiddleCenter, FontStyle.Normal);
            PillText.richText = true;
            ButtonText = Text(14, TextMain, TextAnchor.MiddleCenter, FontStyle.Bold);
            DangerButtonText = Text(14, DangerText, TextAnchor.MiddleCenter, FontStyle.Bold);
            TabText = Text(17, Color.white, TextAnchor.MiddleCenter, FontStyle.Normal);
            TabTextActive = Text(17, Highlight, TextAnchor.MiddleCenter, FontStyle.Normal);
            StatText = Text(16, Color.white, TextAnchor.MiddleLeft, FontStyle.Bold);
            StatText.clipping = TextClipping.Clip;
            StatText.richText = true;
            DescText = Text(15, new Color(0.90f, 0.91f, 0.92f, 1f), TextAnchor.UpperLeft, FontStyle.Normal);
            DescText.wordWrap = true;
            DescText.richText = true;
            PreviewName = Text(18, Color.white, TextAnchor.MiddleCenter, FontStyle.Normal);
            SlotNumber = Text(19, Color.white, TextAnchor.UpperCenter, FontStyle.Bold);
            CountText = Text(24, Color.white, TextAnchor.LowerRight, FontStyle.Bold);
            SearchPlaceholder = Text(17, TextMuted, TextAnchor.MiddleLeft, FontStyle.Bold);

            // Blueprint card: a 15 px semibold name and a quiet 11 px stat line.
            // The name is one line: long ones are ellipsized by the caller, never
            // wrapped over the stats.
            BlueprintName = Text(16, TextMain, TextAnchor.MiddleLeft, FontStyle.Bold);
            BlueprintName.clipping = TextClipping.Clip;
            BlueprintMeta = Text(12, TextMuted, TextAnchor.MiddleLeft, FontStyle.Normal);
            BlueprintMeta.clipping = TextClipping.Clip;

            // Hint card: hierarchy is title (accent) → sections (muted caps) →
            // labels (bright) → key legends (bold). The face is technical, so
            // keys read like legends stamped on caps.
            HintTitle = Tech(12, new Color(1f, 0.66f, 0.30f, 1f), TextAnchor.MiddleLeft, FontStyle.Bold);
            HintSection = Tech(11, new Color(0.60f, 0.64f, 0.69f, 1f), TextAnchor.MiddleLeft, FontStyle.Normal);
            HintLabel = Tech(15, new Color(0.91f, 0.93f, 0.95f, 1f), TextAnchor.MiddleLeft, FontStyle.Normal);
            HintKeyText = Tech(12, new Color(0.93f, 0.94f, 0.96f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            HintTagText = Tech(11, new Color(0.70f, 0.74f, 0.79f, 1f), TextAnchor.MiddleCenter, FontStyle.Normal);
            HintChipText = Tech(12, new Color(0.91f, 0.93f, 0.95f, 1f), TextAnchor.MiddleLeft, FontStyle.Normal);

            // Slot-name toast: Noto Sans Black 900, a little smaller than the
            // first pass (23 px) so the line sits under the hotbar instead of
            // over it. The dimensions are Noto Sans SemiBold: a bit thicker,
            // still small and quiet. These sizes are already tuned — no Fit().
            HotbarNameText = Text(20, Color.white, TextAnchor.MiddleLeft, FontStyle.Normal, false);
            HotbarNameText.font = UiFonts.Black;
            HotbarDetailText = Text(15, new Color(0.73f, 0.76f, 0.80f, 1f), TextAnchor.MiddleLeft, FontStyle.Normal, false);
            HotbarDetailText.font = UiFonts.SemiBold;

            // Text field: transparent background, the SearchBox frame is drawn under it.
            SearchField = new GUIStyle(GUI.skin.textField)
            {
                font = UiFonts.Regular,
                fontSize = UiFonts.FitSize(17),
                fontStyle = FontStyle.Normal,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(14, 40, 0, 0),
                margin = new RectOffset(0, 0, 0, 0),
                clipping = TextClipping.Clip
            };
            SearchField.normal.background = null;
            SearchField.hover.background = null;
            SearchField.active.background = null;
            SearchField.focused.background = null;
            SearchField.normal.textColor = Color.white;
            SearchField.hover.textColor = Color.white;
            SearchField.active.textColor = Color.white;
            SearchField.focused.textColor = Color.white;

            // Icons.
            ChevronLeft = Chevron(false, false);
            ChevronRight = Chevron(true, false);
            DoubleLeft = Chevron(false, true);
            DoubleRight = Chevron(true, true);
            Cross = MakeCross();
            Dot = MakeDot();
            Vignette = MakeVignette();
            Search = MakeSearch();

            guard = Dot;
            built = true;
        }

        // ─── Style factories ──────────────────────────────────────────────────

        private static Color C(float r, float g, float b, float a)
        {
            return new Color(r, g, b, a);
        }

        private static GUIStyle Box(Texture2D texture, int border)
        {
            var style = new GUIStyle
            {
                border = new RectOffset(border, border, border, border),
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0)
            };
            style.normal.background = texture;
            style.hover.background = texture;
            style.active.background = texture;
            style.onNormal.background = texture;
            style.onHover.background = texture;
            style.onActive.background = texture;
            return style;
        }

        private static GUIStyle Text(int size, Color color, TextAnchor anchor, FontStyle fontStyle)
        {
            return Text(size, color, anchor, fontStyle, true);
        }

        private static GUIStyle Text(int size, Color color, TextAnchor anchor, FontStyle fontStyle, bool fit)
        {
            var style = new GUIStyle(GUI.skin.label)
            {
                // The weight is the font asset itself (Noto Bold/SemiBold/...),
                // not a synthetic style, so text stays crisp.
                font = UiFonts.For(fontStyle),
                fontSize = fit ? UiFonts.FitSize(size) : size,
                fontStyle = FontStyle.Normal,
                alignment = anchor,
                wordWrap = false,
                richText = false,
                clipping = TextClipping.Overflow,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0)
            };
            style.normal.textColor = color;
            style.hover.textColor = color;
            style.active.textColor = color;
            return style;
        }

        /// <summary>Hints card: Noto at its tuned sizes — the card measures its own width.</summary>
        private static GUIStyle Tech(int size, Color color, TextAnchor anchor, FontStyle fontStyle)
        {
            return Text(size, color, anchor, fontStyle, false);
        }

        // ─── Textures ────────────────────────────────────────────────────────

        private static Texture2D Make(int size, Color[] pixels)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            texture.SetPixels(pixels);
            texture.Apply();
            Keep.Add(texture);
            return texture;
        }

        /// <summary>Rounded rectangle with an edge, ready for 9-slice.</summary>
        private static Texture2D Rounded(int size, float radius, Color fill, Color edge, float edgeWidth)
        {
            float half = size * 0.5f;
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float dy = y + 0.5f - half;
                    float d = RoundedBox(dx, dy, half, half, radius);
                    float coverage = Mathf.Clamp01(0.5f - d);
                    float inner = Mathf.Clamp01(0.5f - (d + edgeWidth));
                    Color color = Color.Lerp(edge, fill, inner);
                    color.a *= coverage;
                    pixels[(y * size) + x] = color;
                }
            }

            return Make(size, pixels);
        }

        /// <summary>
        /// Rounded top corners, open bottom: a tab that stands on a plate. The foot is
        /// left solid so the tab melts into the surface it rests on.
        /// </summary>
        private static Texture2D RoundedTopOpen(int size, float radius, Color fill, Color edge, float edgeWidth)
        {
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float sx = x + 0.5f;
                    float sy = size - (y + 0.5f); // distance from the top edge
                    float d;
                    if (sy < radius)
                    {
                        if (sx < radius)
                        {
                            float dx = radius - sx;
                            float dy = radius - sy;
                            d = Mathf.Sqrt((dx * dx) + (dy * dy)) - radius;
                        }
                        else if (sx > size - radius)
                        {
                            float dx = sx - (size - radius);
                            float dy = radius - sy;
                            d = Mathf.Sqrt((dx * dx) + (dy * dy)) - radius;
                        }
                        else
                        {
                            d = -sy;
                        }
                    }
                    else
                    {
                        // No bottom edge at all: the tab's foot stays solid.
                        d = Mathf.Max(-sx, sx - size, -sy);
                    }

                    float coverage = Mathf.Clamp01(0.5f - d);
                    float inner = Mathf.Clamp01(0.5f - (d + edgeWidth));
                    Color color = Color.Lerp(edge, fill, inner);
                    color.a *= coverage;
                    pixels[(y * size) + x] = color;
                }
            }

            return Make(size, pixels);
        }

        /// <summary>
        /// Rounded top corners, square bottom: a folder tab or a title band.
        /// Row 0 is the bottom of a Texture2D, so the arcs live near y = size.
        /// </summary>
        private static Texture2D RoundedTop(int size, float radius, Color fill, Color edge, float edgeWidth)
        {
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float sx = x + 0.5f;
                    float sy = size - (y + 0.5f); // distance from the top edge
                    float d;
                    if (sy < radius)
                    {
                        if (sx < radius)
                        {
                            float dx = radius - sx;
                            float dy = radius - sy;
                            d = Mathf.Sqrt((dx * dx) + (dy * dy)) - radius;
                        }
                        else if (sx > size - radius)
                        {
                            float dx = sx - (size - radius);
                            float dy = radius - sy;
                            d = Mathf.Sqrt((dx * dx) + (dy * dy)) - radius;
                        }
                        else
                        {
                            d = -sy;
                        }
                    }
                    else
                    {
                        d = Mathf.Max(-sx, sx - size, -sy, sy - size);
                    }

                    float coverage = Mathf.Clamp01(0.5f - d);
                    float inner = Mathf.Clamp01(0.5f - (d + edgeWidth));
                    Color color = Color.Lerp(edge, fill, inner);
                    color.a *= coverage;
                    pixels[(y * size) + x] = color;
                }
            }

            return Make(size, pixels);
        }

        /// <summary>Rounded bottom corners, square top: the smoked-glass body.</summary>
        private static Texture2D RoundedBottom(int size, float radius, Color fill, Color edge, float edgeWidth)
        {
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float sx = x + 0.5f;
                    float by = y + 0.5f; // distance from the bottom edge
                    float d;
                    if (by < radius)
                    {
                        if (sx < radius)
                        {
                            float dx = radius - sx;
                            float dy = radius - by;
                            d = Mathf.Sqrt((dx * dx) + (dy * dy)) - radius;
                        }
                        else if (sx > size - radius)
                        {
                            float dx = sx - (size - radius);
                            float dy = radius - by;
                            d = Mathf.Sqrt((dx * dx) + (dy * dy)) - radius;
                        }
                        else
                        {
                            d = -by;
                        }
                    }
                    else
                    {
                        d = Mathf.Max(-sx, sx - size, -by, by - size);
                    }

                    float coverage = Mathf.Clamp01(0.5f - d);
                    float inner = Mathf.Clamp01(0.5f - (d + edgeWidth));
                    Color color = Color.Lerp(edge, fill, inner);
                    color.a *= coverage;
                    pixels[(y * size) + x] = color;
                }
            }

            return Make(size, pixels);
        }

        /// <summary>
        /// Soft shadow/glow: alpha 1 inside the "box", fading exponentially to
        /// zero. Drawn on a rect inflated by inset, tinted via GUI.color.
        ///
        /// The alpha must be exactly 0 on the last texel: a 9-slice draws the
        /// border rows as a hard edge, so a texture that ends at 6 % leaves a
        /// grey rectangle around the element (over a bright surface — the
        /// "grey lines" above and below the builder's summary pill).
        /// </summary>
        private static Texture2D MakeGlow(int size, float inset, float falloff)
        {
            float half = size * 0.5f;
            float boxHalf = half - inset;
            float aEdge = Mathf.Exp(-((inset - 1f) / falloff) * 1.6f);
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float dy = y + 0.5f - half;
                    float d = RoundedBox(dx, dy, boxHalf, boxHalf, 12f);
                    float a = d <= 0f ? 1f : Mathf.Exp(-d / falloff * 1.6f);
                    a = Mathf.Clamp01((a - aEdge) / (1f - aEdge));
                    pixels[(y * size) + x] = new Color(1f, 1f, 1f, a);
                }
            }

            return Make(size, pixels);
        }

        /// <summary>
        /// Hints plate: vertical light from above (lighter top edge, dark bottom
        /// lip), fine grain so the surface is not a flat fill. The grain is
        /// stretched with the 9-slice centre, which is why it stays at ~1 %.
        /// </summary>
        private static Texture2D HintPlate(int size, float radius, Color top, Color bottom,
            Color edgeTop, Color edgeBottom, bool grain)
        {
            float half = size * 0.5f;
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                Color fill = Color.Lerp(bottom, top, v);
                Color edge = Color.Lerp(edgeBottom, edgeTop, v);
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float dy = y + 0.5f - half;
                    float d = RoundedBox(dx, dy, half, half, radius);
                    float coverage = Mathf.Clamp01(0.5f - d);
                    float inner = Mathf.Clamp01(0.5f - (d + 1.1f));
                    Color color = Color.Lerp(edge, fill, inner);
                    if (grain)
                    {
                        float n = (Grain(x, y) - 0.5f) * 0.022f;
                        color.r = Mathf.Clamp01(color.r + n);
                        color.g = Mathf.Clamp01(color.g + n);
                        color.b = Mathf.Clamp01(color.b + n);
                    }

                    color.a *= coverage;
                    pixels[(y * size) + x] = color;
                }
            }

            return Make(size, pixels);
        }

        /// <summary>Outlined rounded tag: 1 px edge, transparent middle (9-slice).</summary>
        private static Texture2D HintRing(int size, float radius, Color edge)
        {
            float half = size * 0.5f;
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float dy = y + 0.5f - half;
                    float d = RoundedBox(dx, dy, half, half, radius);
                    float coverage = Mathf.Clamp01(0.5f - d);
                    float inner = Mathf.Clamp01(0.5f - (d + 1f));
                    Color color = edge;
                    color.a *= Mathf.Clamp01(coverage - inner);
                    pixels[(y * size) + x] = color;
                }
            }

            return Make(size, pixels);
        }

        /// <summary>Deterministic per-texel noise in [0,1] for the plate grain.</summary>
        private static float Grain(int x, int y)
        {
            unchecked
            {
                uint h = (uint)((x * 374761393) + (y * 668265263));
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xFFFFu) / 65535f;
            }
        }

        /// <summary>Vignette for the preview window: soft darkening towards the edges.</summary>
        private static Texture2D MakeVignette()
        {
            const int size = 128;
            float half = size * 0.5f;
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f - half) / half;
                    float dy = (y + 0.5f - half) / half;
                    float d = Mathf.Sqrt((dx * dx) + (dy * dy));
                    float a = Mathf.Clamp01((d - 0.62f) / 0.38f);
                    a = a * a * 0.22f;
                    pixels[(y * size) + x] = new Color(0.06f, 0.06f, 0.07f, a);
                }
            }

            return Make(size, pixels);
        }

        private static float RoundedBox(float px, float py, float halfW, float halfH, float radius)
        {
            float qx = Mathf.Abs(px) - (halfW - radius);
            float qy = Mathf.Abs(py) - (halfH - radius);
            float ax = Mathf.Max(qx, 0f);
            float ay = Mathf.Max(qy, 0f);
            return Mathf.Sqrt((ax * ax) + (ay * ay)) + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
        }

        private static float SegmentDistance(float px, float py, float ax, float ay, float bx, float by)
        {
            float abx = bx - ax;
            float aby = by - ay;
            float t = Mathf.Clamp01((((px - ax) * abx) + ((py - ay) * aby)) / ((abx * abx) + (aby * aby)));
            float cx = ax + (abx * t);
            float cy = ay + (aby * t);
            float dx = px - cx;
            float dy = py - cy;
            return Mathf.Sqrt((dx * dx) + (dy * dy));
        }

        /// <summary>Single or double chevron arrow (white, gets tinted).</summary>
        private static Texture2D Chevron(bool right, bool dbl)
        {
            const int size = 32;
            float thick = 3.4f;
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float px = x + 0.5f;
                    float py = y + 0.5f;
                    float best = 99f;
                    if (dbl)
                    {
                        best = Mathf.Min(best, ChevronDistance(px, py, 7f, right));
                        best = Mathf.Min(best, ChevronDistance(px, py, 16f, right));
                    }
                    else
                    {
                        best = ChevronDistance(px, py, 11f, right);
                    }

                    float a = Mathf.Clamp01((thick * 0.5f) - best + 0.5f);
                    pixels[(y * size) + x] = new Color(1f, 1f, 1f, a);
                }
            }

            return Make(size, pixels);
        }

        // Chevron with its apex right/left; tail — x of the "tail" (mirrored: measured from the edge).
        private static float ChevronDistance(float px, float py, float tail, bool right)
        {
            float span = 9.5f;
            float x0 = right ? tail : 32f - tail;
            float x1 = right ? tail + span : 32f - tail - span;
            float d1 = SegmentDistance(px, py, x0, 16f - 8.5f, x1, 16f);
            float d2 = SegmentDistance(px, py, x0, 16f + 8.5f, x1, 16f);
            return Mathf.Min(d1, d2);
        }

        private static Texture2D MakeCross()
        {
            const int size = 32;
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float px = x + 0.5f;
                    float py = y + 0.5f;
                    float d1 = SegmentDistance(px, py, 9f, 9f, 23f, 23f);
                    float d2 = SegmentDistance(px, py, 9f, 23f, 23f, 9f);
                    float a = Mathf.Clamp01((3.2f * 0.5f) - Mathf.Min(d1, d2) + 0.5f);
                    pixels[(y * size) + x] = new Color(1f, 1f, 1f, a);
                }
            }

            return Make(size, pixels);
        }

        /// <summary>Magnifier icon (white, gets tinted).</summary>
        private static Texture2D MakeSearch()
        {
            const int size = 32;
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float px = x + 0.5f;
                    float py = y + 0.5f;
                    float dx = px - 13f;
                    float dy = py - 19f;
                    float ring = Mathf.Abs(Mathf.Sqrt((dx * dx) + (dy * dy)) - 8f);
                    float handle = SegmentDistance(px, py, 19.5f, 12.5f, 26f, 6f);
                    float d = Mathf.Min(ring, handle);
                    float a = Mathf.Clamp01((3.0f * 0.5f) - d + 0.5f);
                    pixels[(y * size) + x] = new Color(1f, 1f, 1f, a);
                }
            }

            return Make(size, pixels);
        }

        private static Texture2D MakeDot()
        {
            const int size = 16;
            float half = size * 0.5f;
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float dy = y + 0.5f - half;
                    float d = Mathf.Sqrt((dx * dx) + (dy * dy)) - (half - 1f);
                    pixels[(y * size) + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(0.5f - d));
                }
            }

            return Make(size, pixels);
        }
    }
}
