using UnityEngine;
using UnityEngine.UIElements;

namespace Galilego.Tablet
{
    /// <summary>Small UI Toolkit helpers shared by the navigation tablet views.</summary>
    public static class NavUi
    {
        private const float ScrollerWidth = 7f;

        /// <summary>
        /// The runtime theme draws a ScrollView's scroller as a wide light strip with arrow buttons. The tablet
        /// uses a thin dark track with a quiet thumb. The scroller's track / thumb are theme internals, so they
        /// are restyled from code (inline styles) instead of through fragile USS selectors. Safe to call again.
        /// </summary>
        public static void StyleScroller(ScrollView view)
        {
            if (view == null) { return; }
            Scroller scroller = view.verticalScroller;
            if (scroller == null) { return; }

            Color track = NavTheme.PanelBg;
            Color thumb = NavTheme.LineHi;
            Color thumbHot = NavTheme.OrbitMid;

            Flat(scroller, track);
            scroller.style.width = ScrollerWidth;
            scroller.style.minWidth = ScrollerWidth;
            scroller.style.maxWidth = ScrollerWidth;
            scroller.style.marginLeft = 2f;

            VisualElement low = scroller.Q(null, "unity-scroller__low-button");
            VisualElement high = scroller.Q(null, "unity-scroller__high-button");
            if (low != null)
            {
                low.style.display = DisplayStyle.None;
                Flat(low, track);
                Fix(low, ScrollerWidth);
                low.style.color = Color.clear;
            }

            if (high != null)
            {
                high.style.display = DisplayStyle.None;
                Flat(high, track);
                Fix(high, ScrollerWidth);
                high.style.color = Color.clear;
            }

            Slider slider = scroller.Q<Slider>();
            if (slider == null) { return; }

            Flat(slider, track);
            Fix(slider, ScrollerWidth);
            slider.style.marginLeft = 0f;
            slider.style.marginRight = 0f;

            VisualElement input = slider.Q(null, "unity-base-slider__input");
            if (input != null)
            {
                Flat(input, track);
                Fix(input, ScrollerWidth);
                input.style.marginLeft = 0f;
                input.style.marginRight = 0f;
                input.style.paddingLeft = 0f;
                input.style.paddingRight = 0f;
            }

            VisualElement tracker = slider.Q(null, "unity-base-slider__tracker");
            if (tracker != null)
            {
                Flat(tracker, track);
                Fix(tracker, ScrollerWidth);
            }

            VisualElement dragContainer = slider.Q(null, "unity-base-slider__drag-container");
            if (dragContainer != null)
            {
                Flat(dragContainer, Color.clear);
                Fix(dragContainer, ScrollerWidth);
            }

            VisualElement dragger = slider.Q(null, "unity-base-slider__dragger");
            if (dragger != null)
            {
                Flat(dragger, thumb);
                Fix(dragger, ScrollerWidth);
                Round(dragger, 3.5f);
                if (dragger.userData == null)
                {
                    dragger.userData = "styled";
                    dragger.RegisterCallback<PointerEnterEvent>(_ => dragger.style.backgroundColor = thumbHot);
                    dragger.RegisterCallback<PointerLeaveEvent>(_ => dragger.style.backgroundColor = thumb);
                }
            }
        }

        /// <summary>
        /// The station feeds body names in ALL CAPS (the map's bitmap font only has capitals). The UI shows them
        /// as names: "TERRA" becomes "Terra", "KEPLER-22B" becomes "Kepler-22b". Mixed-case names are left alone.
        /// </summary>
        public static string BodyName(string name)
        {
            if (string.IsNullOrEmpty(name)) { return "—"; }
            bool hasLower = false;
            for (int i = 0; i < name.Length; i++)
            {
                if (char.IsLower(name[i])) { hasLower = true; break; }
            }

            if (hasLower) { return name; }
            var chars = name.ToLowerInvariant().ToCharArray();
            bool start = true;
            for (int i = 0; i < chars.Length; i++)
            {
                if (start && char.IsLetter(chars[i])) { chars[i] = char.ToUpperInvariant(chars[i]); start = false; }
                else if (chars[i] == ' ' || chars[i] == '-') { start = true; }
                else { start = false; }
            }

            return new string(chars);
        }

        /// <summary>Styles now, and again whenever the scroll view is (re)attached - the theme may restyle it then.</summary>
        public static void KeepStyled(ScrollView view)
        {
            if (view == null) { return; }
            view.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            StyleScroller(view);
            view.RegisterCallback<AttachToPanelEvent>(_ => StyleScroller(view));
            view.RegisterCallback<GeometryChangedEvent>(_ => StyleScroller(view));
        }

        private static void Flat(VisualElement e, Color color)
        {
            e.style.backgroundColor = color;
            e.style.backgroundImage = new StyleBackground(StyleKeyword.None);
            e.style.borderTopWidth = 0f;
            e.style.borderBottomWidth = 0f;
            e.style.borderLeftWidth = 0f;
            e.style.borderRightWidth = 0f;
        }

        private static void Fix(VisualElement e, float width)
        {
            e.style.width = width;
            e.style.minWidth = width;
            e.style.maxWidth = width;
        }

        private static void Round(VisualElement e, float radius)
        {
            e.style.borderTopLeftRadius = radius;
            e.style.borderTopRightRadius = radius;
            e.style.borderBottomLeftRadius = radius;
            e.style.borderBottomRightRadius = radius;
        }
    }
}
