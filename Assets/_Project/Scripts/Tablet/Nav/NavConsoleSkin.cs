using UnityEngine;
using UnityEngine.UIElements;

namespace Galilego.Tablet
{
    /// <summary>
    /// NAV//CONSOLE: терминальный «скин» навигационного планшета. Не меняет раскладку и логику —
    /// подключает NavConsole.uss поверх NavTablet.uss, ставит моноширинный шрифт и добавляет
    /// несколько декоративных слоёв (уголки активного окна, скан-линии, строка подсказок).
    ///
    /// Вызывается один раз из NavTabletView.TryBind после привязки окон: <c>NavConsoleSkin.Apply(root);</c>.
    /// Чтобы вернуть прежний вид — убрать эту строку (всё остальное остаётся совместимым).
    /// </summary>
    public static class NavConsoleSkin
    {
        public const string RootClass = "nav-console";

        /// <summary>Едва заметные горизонтальные линии поверх карты (эффект ЭЛТ, в референсе — клавиша X CRT).</summary>
        public static bool Scanlines = true;

        /// <summary>Строка подсказок управления внизу карты.</summary>
        public static bool Hints = true;

        // Порядок как в NavTabletView.Tabs: номер окна = номер «канала».
        private static readonly string[] WindowSlugs = { "frames", "plan", "route", "planner" };
        private static readonly string[] Corners = { "tl", "tr", "bl", "br" };

        private static Texture2D scanTexture;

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
            AddMapLayers(root);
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

                // Яркие уголки активного окна. Рисуются рамками USS, picking выключен — на ресайз и drag не влияют.
                for (int c = 0; c < Corners.Length; c++)
                {
                    var corner = new VisualElement { pickingMode = PickingMode.Ignore };
                    corner.AddToClassList("nc-corner");
                    corner.AddToClassList("nc-corner--" + Corners[c]);
                    window.Add(corner);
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

        // ------------------------------------------------------------------ слои поверх карты

        private static void AddMapLayers(VisualElement root)
        {
            VisualElement mapView = root.Q("map-view");
            if (mapView == null)
            {
                return;
            }

            if (Scanlines)
            {
                var scan = new VisualElement { pickingMode = PickingMode.Ignore, name = "nc-scan" };
                scan.AddToClassList("nc-scan");
                scan.style.backgroundImage = new StyleBackground(ScanTexture());
                scan.style.backgroundRepeat = new StyleBackgroundRepeat(new BackgroundRepeat(Repeat.Repeat, Repeat.Repeat));
                mapView.Add(scan);
            }

            if (Hints)
            {
                // Только то, что реально есть в управлении картой: вращение, масштаб, сброс вида, выход.
                var hints = new Label(HintText()) { pickingMode = PickingMode.Ignore, name = "nc-hints" };
                hints.enableRichText = true;
                hints.AddToClassList("nc-hints");
                mapView.Add(hints);
            }
        }

        private static string HintText()
        {
            string key = ColorUtility.ToHtmlStringRGB(NavTheme.Main);
            return "<color=#" + key + ">ЛКМ/ПКМ</color> вращать  │  "
                 + "<color=#" + key + ">КОЛЕСО</color> масштаб  │  "
                 + "<color=#" + key + ">2×КЛИК</color> сброс вида  │  "
                 + "<color=#" + key + ">E/ESC</color> выход";
        }

        /// <summary>Плитка 1×3: две прозрачные строки и одна тёмная — повторяется по всей карте.</summary>
        private static Texture2D ScanTexture()
        {
            if (scanTexture != null)
            {
                return scanTexture;
            }

            scanTexture = new Texture2D(1, 3, TextureFormat.RGBA32, false)
            {
                name = "NavConsoleScan",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
                hideFlags = HideFlags.HideAndDontSave,
            };
            scanTexture.SetPixels32(new[]
            {
                new Color32(0, 0, 0, 0),
                new Color32(0, 0, 0, 0),
                new Color32(0, 0, 0, 46),
            });
            scanTexture.Apply(false, true);
            return scanTexture;
        }
    }
}
