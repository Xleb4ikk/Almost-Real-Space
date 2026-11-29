using UnityEngine;

namespace Galilego.UI
{
    /// <summary>
    /// THE game typeface: Noto Sans (SIL OFL, Resources/Fonts). Every IMGUI
    /// surface — builder, inventory, hotbar toast, pause/settings, time panel,
    /// cheat menu, interaction prompt, build hints and debug readouts — takes
    /// its font from here. The tablets are UI Toolkit and load the same face
    /// through NavTablet.uss and UnityDefaultRuntimeTheme.tss (Docs/NavTablet.md),
    /// so the game has one typeface.
    ///
    /// Noto is a little wider and taller than the old Arial/Bahnschrift, so the
    /// general surfaces also take Fit(): a 5 % size trim keeps the old layouts
    /// and their fixed rects intact. Display sizes that were already tuned
    /// (the slot-name toast) opt out with FitSize=false.
    /// </summary>
    internal static class UiFonts
    {
        /// <summary>Size trim for text that used to be Arial/Bahnschrift.</summary>
        public const float Fit = 0.95f;

        private static Font regular;
        private static Font semiBold;
        private static Font bold;
        private static Font black;
        private static readonly System.Collections.Generic.Dictionary<int, GUIStyle> Labels =
            new System.Collections.Generic.Dictionary<int, GUIStyle>();

        public static Font Regular { get { return Load(ref regular, "Fonts/NotoSans-Regular"); } }
        public static Font SemiBold { get { return Load(ref semiBold, "Fonts/NotoSans-SemiBold"); } }
        public static Font Bold { get { return Load(ref bold, "Fonts/NotoSans-Bold"); } }
        public static Font Black { get { return Load(ref black, "Fonts/NotoSans-Black"); } }

        /// <summary>The font face that carries a GUIStyle weight (the style itself stays Normal).</summary>
        public static Font For(FontStyle style)
        {
            switch (style)
            {
                case FontStyle.Bold:
                    return Bold;
                case FontStyle.Italic:
                case FontStyle.BoldAndItalic:
                    // The game UI is upright: no italic role needs a separate face.
                    return Regular;
                default:
                    return Regular;
            }
        }

        /// <summary>Round a legacy size down for the slightly wider Noto metrics.</summary>
        public static int FitSize(int size)
        {
            return Mathf.Max(8, Mathf.RoundToInt(size * Fit));
        }

        /// <summary>White Noto label for the few overlays that used the default GUI skin.</summary>
        public static GUIStyle Label(int size)
        {
            GUIStyle style;
            if (!Labels.TryGetValue(size, out style))
            {
                style = new GUIStyle
                {
                    font = Regular,
                    fontSize = size,
                    fontStyle = FontStyle.Normal,
                    alignment = TextAnchor.UpperLeft,
                    wordWrap = false,
                    richText = false,
                    clipping = TextClipping.Overflow,
                    padding = new RectOffset(0, 0, 0, 0),
                    margin = new RectOffset(0, 0, 0, 0)
                };
                style.normal.textColor = Color.white;
                style.hover.textColor = Color.white;
                style.active.textColor = Color.white;
                Labels[size] = style;
            }

            return style;
        }

        private static Font Load(ref Font cache, string path)
        {
            if (cache == null)
            {
                cache = Resources.Load<Font>(path);
                if (cache == null)
                {
                    // A safety net only: the shipped Noto assets are the look.
                    cache = Font.CreateDynamicFontFromOSFont(new[] { "Noto Sans", "Arial" }, 16);
                }
            }

            return cache;
        }
    }
}
