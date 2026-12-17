using UnityEngine;
using UnityEngine.UIElements;

namespace Galilego.Tablet
{
    /// <summary>
    /// NAV//CONSOLE: терминальный «скин» навигационного планшета. Не меняет раскладку и логику —
    /// подключает NavConsole.uss поверх NavTablet.uss и ставит моноширинный шрифт.
    /// Без декоративных слоёв: ни CRT-сканов, ни уголков, ни строки подсказок поверх карты.
    ///
    /// Вызывается один раз из NavTabletView.TryBind после привязки окон: <c>NavConsoleSkin.Apply(root);</c>.
    /// Чтобы вернуть прежний вид — убрать эту строку (всё остальное остаётся совместимым).
    /// </summary>
    public static class NavConsoleSkin
    {
        public const string RootClass = "nav-console";

        // Порядок как в NavTabletView.Tabs: номер окна = номер «канала».
        private static readonly string[] WindowSlugs = { "frames", "plan", "route", "planner" };

        public static void Apply(VisualElement root)
        {
            if (root == null || root.ClassListContains(RootClass))
            {
                return;
            }

            VisualElement panelRoot = root.panel != null ? root.panel.visualTree : null;

            root.AddToClassList(RootClass);
            if (panelRoot != null && panelRoot != root)
            {
                // Выпадающие списки строятся в корне панели, вне нашего дерева: им тоже нужны класс, лист стилей и шрифт.
                panelRoot.AddToClassList(RootClass);
            }

            AttachStyle(root, panelRoot);
            AttachFont(root, panelRoot);
            DecorateWindows(root);
            DecorateChrome(root);
        }

        // ------------------------------------------------------------------ стиль и шрифт

        private static void AttachStyle(VisualElement root, VisualElement panelRoot)
        {
            StyleSheet sheet = Resources.Load<StyleSheet>("NavTablet/NavConsole");
            if (sheet == null)
            {
                Debug.LogWarning("[NavConsole] не найден Resources/NavTablet/NavConsole.uss — планшет останется в прежнем виде");
                return;
            }

            // Лист ставится на корень и на каждого ребёнка первого уровня: NavTablet.uss может висеть на
            // верхнем элементе UXML, а при равной специфичности побеждает тот, что глубже и добавлен позже.
            Add(root, sheet);
            for (int i = 0; i < root.childCount; i++)
            {
                Add(root[i], sheet);
            }

            if (panelRoot != null && panelRoot != root)
            {
                Add(panelRoot, sheet);
            }
        }

        private static void Add(VisualElement element, StyleSheet sheet)
        {
            if (element != null && !element.styleSheets.Contains(sheet))
            {
                element.styleSheets.Add(sheet);
            }
        }

        private static void AttachFont(VisualElement root, VisualElement panelRoot)
        {
            Font mono = Resources.Load<Font>("Fonts/JetBrainsMono-Regular");
            if (mono == null)
            {
                Debug.LogWarning("[NavConsole] нет Resources/Fonts/JetBrainsMono-Regular.ttf — останется прежний шрифт");
                return;
            }

            var definition = new StyleFontDefinition(FontDefinition.FromFont(mono));
            root.style.unityFontDefinition = definition;
            for (int i = 0; i < root.childCount; i++)
            {
                root[i].style.unityFontDefinition = definition;
            }

            if (panelRoot != null && panelRoot != root)
            {
                panelRoot.style.unityFontDefinition = definition;
            }
        }

        // ------------------------------------------------------------------ окна, рейка, чипы

        private static void DecorateWindows(VisualElement root)
        {
            for (int i = 0; i < WindowSlugs.Length; i++)
            {
                VisualElement window = root.Q("win-" + WindowSlugs[i]);
                if (window == null)
                {
                    continue;
                }

                window.AddToClassList("nc-win");
                window.Q(className: "win-bar")?.AddToClassList("nc-bar");

                // «02 ПЛАН ПОЛЁТА»: номер канала и ВЕРХНИЙ РЕГИСТР, как заголовки панелей в референсе.
                Label title = window.Q<Label>(className: "win-title");
                if (title != null && !string.IsNullOrEmpty(title.text))
                {
                    title.text = (i + 1).ToString("00") + " " + title.text.ToUpperInvariant();
                }
            }
        }

        private static void DecorateChrome(VisualElement root)
        {
            for (int i = 0; i < WindowSlugs.Length; i++)
            {
                root.Q("tab-" + WindowSlugs[i])?.AddToClassList("nc-tab");
            }

            root.Q("chip-center")?.AddToClassList("nc-chip");
            root.Q("chip-frame")?.AddToClassList("nc-chip");
            root.Q("side-toggle")?.AddToClassList("nc-chip");
        }
    }
}
