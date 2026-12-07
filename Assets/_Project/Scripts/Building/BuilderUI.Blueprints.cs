using System;
using System.Collections.Generic;
using Galilego.Universe;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// BLUEPRINTS WINDOW (B in build mode): a separate minimalist hangar sheet
    /// with a grid of saved rockets. Every card is a 3D portrait rendered by
    /// BlueprintPreview; on hover the card grows, gets an accent outline and the
    /// rocket starts to turn. Save / load / delete live in the footer, the
    /// autosave card is always the first one.
    ///
    /// The window is a sibling modal of the inventory: one of them is open at a
    /// time, both share the cursor claim and Builder.UiOpen, so placement never
    /// fires behind either.
    /// </summary>
    public sealed partial class BuilderUI
    {
        private const string BlueprintSearchControl = "BlueprintSearchField";
        private const string BlueprintNameControl = "BlueprintNameField";
        private const string BlueprintRenameControl = "BlueprintRenameField";
        private const float BlueprintCardGap = 14f;
        private const float BlueprintCardMin = 300f;
        private const float BlueprintWindowScale = 0.70f;
        /// <summary>Раздел истории запусков: карточки с датой и временем.</summary>
        private const string BlueprintSnapshotGroup = "АВТОСЕЙВЫ";
        private const float BlueprintSectionHeight = 46f;
        private const float BlueprintSectionGap = 20f;
        private const float BlueprintWellPad = 14f;
        // Вкладка «МАСТЕРСКАЯ» пока только заглушка (как на референсе). false — убрать.
        private const bool BlueprintWorkshopTab = true;
        private const float BlueprintPhotoAspect = BlueprintPreview.Height / (float)BlueprintPreview.Width;
        private const int BlueprintThumbnailLimit = 28;

        private sealed class BlueprintCardView
        {
            public ShipBlueprint Blueprint; // null — раздел существует, но пуст
            public string Key;
            public string Group; // null/"" = корень, иначе имя папки
        }

        private struct BlueprintLayoutItem
        {
            public int Card;      // -1 = заголовок секции
            public string Group;
            public int Count;     // только для заголовка
            public Rect Rect;     // карточка или вкладка папки (без скролла)
            public Rect Well;     // округлый лоток секции (только для заголовка)
        }

        private readonly List<ShipBlueprint> blueprints = new List<ShipBlueprint>();
        private readonly List<ShipBlueprint> blueprintSnapshots = new List<ShipBlueprint>();
        private readonly List<BlueprintCardView> blueprintCards = new List<BlueprintCardView>();
        private readonly List<BlueprintCardView> blueprintThumbQueue = new List<BlueprintCardView>();
        private readonly Dictionary<string, Texture2D> blueprintThumbnails =
            new Dictionary<string, Texture2D>();
        private readonly Dictionary<string, int> blueprintThumbnailUsed =
            new Dictionary<string, int>();
        private readonly Dictionary<string, float> blueprintHoverAmounts =
            new Dictionary<string, float>();

        private readonly List<BlueprintLayoutItem> blueprintLayout = new List<BlueprintLayoutItem>();
        private readonly HashSet<string> blueprintCollapsed = new HashSet<string>();

        private BlueprintPreview blueprintPreview;
        private string blueprintRenameId;
        private string blueprintRenameText;
        private bool blueprintRenameFocus;
        private bool blueprintRenameHadFocus;
        private string blueprintArmedId;
        private int blueprintArmedKind; // 1 = удалить, 2 = перезаписать
        private float blueprintArmedUntil;
        private string blueprintSelectedId;
        private string blueprintHoverId;
        private string blueprintHoverKey;
        private string blueprintSearch = string.Empty;
        private string blueprintName = "Ракета";
        private string blueprintToast;
        private bool blueprintToastBad;
        private float blueprintToastUntil;
        private ShipBlueprint blueprintSaveTarget;
        private bool blueprintsOpen;
        private bool blueprintSearchFocused;
        private bool blueprintNameFocused;
        private bool blueprintReleaseSearchFocus;
        private bool blueprintReleaseNameFocus;
        private bool blueprintDeleteArmed;
        private float blueprintDeleteArmedUntil;
        private float blueprintAnim;
        private float blueprintScroll;
        private int blueprintIgnoreFrame;
        private Rect blueprintHoverRect;
        /// <summary>Окно показывает только историю запусков: основные чертежи скрыты.</summary>
        private bool blueprintHistoryOnly;

        // ─── Lifecycle ──────────────────────────────────────────────────────

        /// <summary>Open/close the blueprint window; closes the inventory first.</summary>
        private void SetBlueprintsOpen(bool value)
        {
            if (blueprintsOpen == value)
            {
                return;
            }

            blueprintsOpen = value;
            AnyOpen = open || value;
            if (value)
            {
                if (open)
                {
                    SetOpen(false);
                }

                ReloadBlueprints();
                blueprintIgnoreFrame = Time.frameCount + 1;
                blueprintSearchFocused = false;
                blueprintNameFocused = false;
                blueprintReleaseSearchFocus = true;
                blueprintReleaseNameFocus = false;
                blueprintDeleteArmed = false;
                blueprintSelectedId = null;
                blueprintHoverId = null;
                blueprintHoverKey = null;
                blueprintScroll = 0f;
                blueprintRenameId = null;
                blueprintArmedId = null;
                blueprintSearch = string.Empty;
                blueprintName = NextBlueprintName();
                blueprintSaveTarget = null;
                blueprintAnim = 0f;
                blueprintHistoryOnly = false;
                if (Builder != null)
                {
                    Builder.UiOpen = true;
                }

                if (Controller != null)
                {
                    Controller.InputBlocked = true;
                }

                FirstPersonCamera.SetCursorClaim(ref cursorClaimed, true, "BuilderUI");
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else
            {
                blueprintSearchFocused = false;
                blueprintNameFocused = false;
                blueprintReleaseSearchFocus = true;
                blueprintHoverId = null;
                blueprintHoverKey = null;
                blueprintDeleteArmed = false;
                blueprintRenameId = null;
                blueprintArmedId = null;
                blueprintPreview?.Release();
                if (Builder != null)
                {
                    Builder.UiOpen = open;
                }

                if (Controller != null)
                {
                    Controller.InputBlocked = open;
                }

                FirstPersonCamera.SetCursorClaim(ref cursorClaimed, false, "BuilderUI");
            }
        }

        /// <summary>Close immediately and release the cursor (used by OnDisable).</summary>
        private void CloseBlueprintsImmediate()
        {
            if (!blueprintsOpen)
            {
                return;
            }

            blueprintsOpen = false;
            blueprintSearchFocused = false;
            blueprintHoverKey = null;
            blueprintHoverId = null;
            blueprintPreview?.Release();
            AnyOpen = open;
            if (Builder != null)
            {
                Builder.UiOpen = open;
            }

            if (Controller != null)
            {
                Controller.InputBlocked = open;
            }

            FirstPersonCamera.SetCursorClaim(ref cursorClaimed, false, "BuilderUI");
        }

        private void ReloadBlueprints()
        {
            var loaded = BlueprintStore.LoadAll(out _);
            blueprints.Clear();
            blueprints.AddRange(loaded);
            blueprintSnapshots.Clear();
            blueprintSnapshots.AddRange(BlueprintStore.LoadSnapshots());
            if (!string.IsNullOrEmpty(blueprintSelectedId) && FindBlueprint(blueprintSelectedId) == null)
            {
                blueprintSelectedId = null;
                blueprintSaveTarget = null;
            }
        }

        // ─── Per-frame ──────────────────────────────────────────────────────

        /// <summary>Called from BuilderUI.Update every build frame.</summary>
        private void TickBlueprints()
        {
            if (!blueprintsOpen && blueprintAnim <= 0.001f)
            {
                blueprintPreview?.Release();
                blueprintHoverAmounts.Clear();
                return;
            }

            float target = blueprintsOpen ? 1f : 0f;
            blueprintAnim = Mathf.MoveTowards(blueprintAnim, target, Time.unscaledDeltaTime * 9f);

            // Hover grow/shrink is per card: moving to a neighbour makes the old
            // one settle while the new one rises, instead of a hard swap.
            List<string> keys = new List<string>(blueprintHoverAmounts.Keys);
            for (int i = 0; i < keys.Count; i++)
            {
                string key = keys[i];
                float to = key == blueprintHoverKey ? 1f : 0f;
                float value = Mathf.MoveTowards(blueprintHoverAmounts[key], to, Time.unscaledDeltaTime * 13f);
                if (value <= 0.001f && to <= 0f)
                {
                    blueprintHoverAmounts.Remove(key);
                }
                else
                {
                    blueprintHoverAmounts[key] = value;
                }
            }

            if (!blueprintsOpen)
            {
                if (blueprintAnim <= 0.001f)
                {
                    blueprintPreview?.Release();
                }

                return;
            }

            if (blueprintPreview == null)
            {
                blueprintPreview = new BlueprintPreview();
            }

            // Fill the grid first: a still for every card is more important than
            // the spin of one, and the rig holds a single ship at a time. Once the
            // queue is empty the hovered card gets the live rig.
            bool baked = TickBlueprintThumbnails();

            if (!baked && !string.IsNullOrEmpty(blueprintHoverKey))
            {
                BlueprintCardView card = FindCard(blueprintHoverKey);
                if (card != null)
                {
                    blueprintPreview.Tick(card.Key, card.Blueprint, Builder, true, Time.unscaledDeltaTime);
                }
            }
        }

        /// <summary>
        /// Bake one still card image per frame. Returns true when a capture took
        /// the rig (the live preview then waits one frame and rebuilds itself).
        /// </summary>
        private bool TickBlueprintThumbnails()
        {
            if (blueprintPreview == null || blueprintThumbQueue.Count == 0)
            {
                return false;
            }

            BlueprintCardView card = blueprintThumbQueue[0];
            blueprintThumbQueue.RemoveAt(0);
            if (card == null || card.Blueprint == null || blueprintThumbnails.ContainsKey(card.Key))
            {
                return false;
            }

            Texture2D texture = blueprintPreview.Capture(card.Key, card.Blueprint, Builder);
            if (texture != null)
            {
                StoreBlueprintThumbnail(card.Key, texture);
                return true;
            }

            return false;
        }

        // ─── Drawing ────────────────────────────────────────────────────────

        // Плоская тёмная палитра листа — как на референсе.
        private static readonly Color BpPanel = new Color(0.137f, 0.149f, 0.157f, 0.985f);
        private static readonly Color BpStrip = new Color(0.118f, 0.127f, 0.135f, 1f);
        private static readonly Color BpLabel = new Color(0.190f, 0.202f, 0.212f, 1f);
        private static readonly Color BpLabelHover = new Color(0.240f, 0.253f, 0.264f, 1f);
        private static readonly Color BpWell = new Color(0.170f, 0.182f, 0.192f, 1f);
        private static readonly Color BpCard = new Color(0.236f, 0.247f, 0.255f, 1f);
        private static readonly Color BpCardHover = new Color(0.292f, 0.304f, 0.314f, 1f);
        private static readonly Color BpTile = new Color(0.205f, 0.216f, 0.225f, 1f);

        private static GUIStyle bpLeft;
        private static GUIStyle bpAutoName;
        private static GUIStyle bpPill;

        private static GUIStyle BpLeft
        {
            get
            {
                if (bpLeft == null)
                {
                    bpLeft = new GUIStyle(BuilderSkin.TabText) { alignment = TextAnchor.MiddleLeft };
                }

                return bpLeft;
            }
        }

        private static GUIStyle BpAutoName
        {
            get
            {
                if (bpAutoName == null)
                {
                    bpAutoName = new GUIStyle(BuilderSkin.NameTextCenter);
                    bpAutoName.normal.textColor = new Color(0.66f, 0.68f, 0.70f, 1f);
                }

                return bpAutoName;
            }
        }

        private static GUIStyle bpCompactName;

        /// <summary>Подпись плотной плитки истории: 12 px, чтобы дата влезала в узкую карточку.</summary>
        private static GUIStyle BpCompactName
        {
            get
            {
                if (bpCompactName == null)
                {
                    bpCompactName = new GUIStyle(BuilderSkin.TinyCenter) { fontSize = 12 };
                    bpCompactName.normal.textColor = Color.white;
                }

                return bpCompactName;
            }
        }

        private static GUIStyle BpPill
        {
            get
            {
                if (bpPill == null)
                {
                    bpPill = new GUIStyle(BuilderSkin.TinyCenter) { fontSize = 12, fontStyle = FontStyle.Bold };
                    bpPill.normal.textColor = Color.white;
                }

                return bpPill;
            }
        }

        private bool BlueprintHasDraft
        {
            get { return Builder != null && Builder.Parts.Count > 0; }
        }

        private void DrawFlat(Rect rect, Color color)
        {
            SetColor(color);
            GUI.Box(rect, GUIContent.none, BuilderSkin.FlatRound);
            SetColor(Color.white);
        }

        private void DrawFlatCard(Rect rect, Color color)
        {
            SetColor(color);
            GUI.Box(rect, GUIContent.none, BuilderSkin.FlatCard);
            SetColor(Color.white);
        }

        private void DrawFlatWindow(Rect rect, Color color)
        {
            SetColor(color);
            GUI.Box(rect, GUIContent.none, BuilderSkin.FlatWindow);
            SetColor(Color.white);
        }

        private void DrawFlatTooth(Rect rect, Color color)
        {
            SetColor(color);
            GUI.Box(rect, GUIContent.none, BuilderSkin.FlatTooth);
            SetColor(Color.white);
        }

        private void DrawFlatTabFace(Rect rect, Color color)
        {
            SetColor(color);
            GUI.Box(rect, GUIContent.none, BuilderSkin.FlatTab);
            SetColor(Color.white);
        }

        private void DrawFlatFoot(Rect rect, Color color)
        {
            SetColor(color);
            GUI.Box(rect, GUIContent.none, BuilderSkin.FlatFoot);
            SetColor(Color.white);
        }

        private void DrawBlueprintWindow()
        {
            float eased = 1f - ((1f - blueprintAnim) * (1f - blueprintAnim));
            float savedAlpha = uiAlpha;
            uiAlpha = savedAlpha * eased;
            SetColor(Color.white);

            const float tabRise = 44f;     // выбранная вкладка поднимается над плитой
            const float tabRiseIdle = 30f; // соседняя — на 14 px ниже
            const float keyRise = 34f;     // клавиши опускаются под плиту
            const float toothDepth = 28f;  // насколько площадка входит в плиту
            float slide = (1f - eased) * 16f;

            // Окно на 70 % экрана. Плита — один силуэт: её кромка выпирает ровно под
            // каждой подписью, и на этом выступе лежит своя площадка — вкладка сверху,
            // клавиша снизу. Поэтому кнопки не висят под окном, а растут из плиты.
            // История запусков открывается шире: плотной сетке из мелких плиток нужно
            // больше места, чем карточкам чертежей.
            float windowScale = blueprintHistoryOnly ? 0.80f : BlueprintWindowScale;
            float winW = Mathf.Round(uiWidth * windowScale);
            float winH = Mathf.Round(uiHeight * windowScale);
            var win = new Rect(
                Mathf.Round((uiWidth - winW) * 0.5f),
                Mathf.Round((uiHeight - winH) * 0.5f) + slide,
                winW, winH);
            var plate = new Rect(win.x, win.y + tabRise, win.width, win.height - tabRise - keyRise);

            float tabW = Mathf.Clamp(plate.width * 0.17f, 170f, 210f) + 24f;
            // В режиме истории ни одна вкладка не выбрана: обе на нижней высоте.
            float checkRise = blueprintHistoryOnly ? tabRiseIdle : tabRise;
            var checkTab = new Rect(plate.x + 18f, plate.y - checkRise, tabW, checkRise);
            var shopTab = new Rect(checkTab.xMax + 10f, plate.y - tabRiseIdle, tabW, tabRiseIdle);
            var restoreKey = new Rect(plate.x + 18f, plate.yMax, 210f + 24f, keyRise);
            var closeKey = new Rect(plate.xMax - 18f - (150f + 24f), plate.yMax, 150f + 24f, keyRise);

            var checkTooth = new Rect(checkTab.x, checkTab.y, checkTab.width, checkTab.height + toothDepth);
            var shopTooth = new Rect(shopTab.x, shopTab.y, shopTab.width, shopTab.height + toothDepth);
            var restoreTooth = new Rect(restoreKey.x, restoreKey.y - toothDepth,
                restoreKey.width, restoreKey.height + toothDepth);
            var closeTooth = new Rect(closeKey.x, closeKey.y - toothDepth,
                closeKey.width, closeKey.height + toothDepth);

            DrawSolid(new Rect(0f, 0f, uiWidth, uiHeight), new Color(0f, 0f, 0f, 0.45f));
            SetColor(new Color(0f, 0f, 0f, 0.40f));
            GUI.Box(Expand(plate, 22f), GUIContent.none, BuilderSkin.Glow);
            SetColor(Color.white);

            // Кайма — по объединению плиты и площадок, заливка — поверх неё: силуэт
            // получается ступенчатым, без швов на стыках.
            Color rim = new Color(0.42f, 0.45f, 0.49f, 0.75f);
            DrawFlatWindow(Expand(plate, 1.5f), rim);
            DrawFlatTooth(Expand(checkTooth, 1.5f), rim);
            DrawFlatTooth(Expand(shopTooth, 1.5f), rim);
            DrawFlatTooth(Expand(restoreTooth, 1.5f), rim);
            DrawFlatTooth(Expand(closeTooth, 1.5f), rim);

            DrawFlatWindow(plate, BpPanel);
            DrawFlatTooth(checkTooth, BpPanel);
            DrawFlatTooth(shopTooth, BpPanel);
            DrawFlatTooth(restoreTooth, BpPanel);
            DrawFlatTooth(closeTooth, BpPanel);

            var body = new Rect(plate.x, plate.y + 56f, plate.width, plate.height - 56f - 52f);
            float searchW = Mathf.Clamp(plate.width * 0.30f, 220f, 380f);
            DrawBlueprintSearch(new Rect(plate.xMax - 14f - searchW, plate.y + 10f, searchW, 38f));

            // ЧЕРТЕЖИ всегда возвращают из истории к основному списку.
            if (DrawBlueprintTabFace(checkTab, "ЧЕРТЕЖИ") && blueprintHistoryOnly)
            {
                CloseBlueprintHistory();
            }

            if (BlueprintWorkshopTab && DrawBlueprintTabFace(shopTab, "МАСТЕРСКАЯ"))
            {
                ShowBlueprintToast("Мастерская пока недоступна", false);
            }

            DrawBlueprintGrid(body);

            if (DrawBlueprintKeyFace(restoreKey, "АВТОСЕЙВЫ", true))
            {
                OpenBlueprintHistory();
            }

            if (DrawBlueprintKeyFace(closeKey, "ЗАКРЫТЬ", true))
            {
                SetBlueprintsOpen(false);
            }

            DrawBlueprintToast(plate);

            uiAlpha = savedAlpha;
            SetColor(Color.white);
        }

        /// <summary>Подпись вкладки на её выступающей площадке. Обе подписи белые.</summary>
        private bool DrawBlueprintTabFace(Rect face, string label)
        {
            Event e = Event.current;
            bool controls = blueprintsOpen && blueprintAnim > 0.35f && Time.frameCount > blueprintIgnoreFrame;
            bool over = controls && face.Contains(e.mousePosition);

            if (over)
            {
                DrawFlatTabFace(face, new Color(1f, 1f, 1f, 0.05f));
            }

            GUI.Label(face, label, BuilderSkin.TabText);
            return over && e.type == EventType.MouseDown && e.button == 0;
        }

        /// <summary>Клавиша на выступе плиты: светлая площадка, по наведению — ярче.</summary>
        private bool DrawBlueprintKeyFace(Rect face, string label, bool enabled)
        {
            Event e = Event.current;
            bool controls = blueprintsOpen && blueprintAnim > 0.35f && Time.frameCount > blueprintIgnoreFrame;
            bool over = controls && face.Contains(e.mousePosition);

            Color fill = !enabled
                ? new Color(0.112f, 0.122f, 0.131f, 1f)
                : over ? BpCardHover : BpTile;
            DrawFlatFoot(face, fill);

            if (enabled)
            {
                GUI.Label(face, label, BuilderSkin.TabText);
            }
            else
            {
                SetColor(new Color(1f, 1f, 1f, 0.45f));
                GUI.Label(face, label, BuilderSkin.TabText);
                SetColor(Color.white);
            }

            return enabled && over && e.type == EventType.MouseDown && e.button == 0;
        }

        private void DrawBlueprintSearch(Rect rect)
        {
            if (blueprintReleaseSearchFocus)
            {
                GUI.FocusControl(null);
                blueprintReleaseSearchFocus = false;
            }

            Event e = Event.current;
            DrawFlat(rect, new Color(0.140f, 0.151f, 0.159f, 1f));
            if (e.type == EventType.MouseDown && !rect.Contains(e.mousePosition))
            {
                GUI.FocusControl(null);
            }

            GUI.SetNextControlName(BlueprintSearchControl);
            blueprintSearch = GUI.TextField(rect, blueprintSearch, 40, BuilderSkin.SearchField);
            blueprintSearchFocused = blueprintsOpen && GUI.GetNameOfFocusedControl() == BlueprintSearchControl;

            if (string.IsNullOrEmpty(blueprintSearch) && !blueprintSearchFocused)
            {
                GUI.Label(new Rect(rect.x + 16f, rect.y, rect.width - 60f, rect.height),
                    "Найти чертёж ...", BuilderSkin.SearchPlaceholder);
            }

            SetColor(new Color(0.72f, 0.74f, 0.77f, 1f));
            GUI.DrawTexture(new Rect(rect.xMax - 38f, rect.center.y - 11f, 22f, 22f), BuilderSkin.Search);
            SetColor(Color.white);
        }

        private void DrawBlueprintGrid(Rect panel)
        {
            FillVisibleBlueprints();
            blueprintNameFocused = false; // снова поднимается открытым полем переименования

            if (blueprintReleaseNameFocus)
            {
                GUI.FocusControl(null);
                blueprintReleaseNameFocus = false;
                blueprintRenameId = null;
            }

            Event e = Event.current;
            Vector2 mouse = e.mousePosition;
            bool controls = blueprintsOpen && blueprintAnim > 0.35f && Time.frameCount > blueprintIgnoreFrame;
            // Нижний отступ меньше верхнего: одна строка карточек должна влезать без
            // лишней полосы прокрутки на три пикселя.
            var view = new Rect(panel.x + 18f, panel.y + 16f, panel.width - 18f - 34f, panel.height - 24f);
            bool addNew = !blueprintHistoryOnly && BlueprintHasDraft
                && string.IsNullOrWhiteSpace(blueprintSearch);

            if (blueprintCards.Count == 0 && !addNew)
            {
                blueprintLayout.Clear();
                DrawBlueprintEmpty(view);
                blueprintHoverId = null;
                blueprintHoverKey = null;
                blueprintHoverRect = new Rect();
                return;
            }

            float cardW;
            float cardH;
            float content = blueprintHistoryOnly
                ? BuildBlueprintHistoryLayout(view.width, out cardW, out cardH)
                : BuildBlueprintLayout(view.width, addNew, out cardW, out cardH);
            float maxScroll = Mathf.Max(0f, content - view.height);
            blueprintScroll = Mathf.Clamp(blueprintScroll, 0f, maxScroll);

            if (controls && view.Contains(mouse) && e.type == EventType.ScrollWheel)
            {
                blueprintScroll = Mathf.Clamp(blueprintScroll + (e.delta.y * 48f), 0f, maxScroll);
                e.Use();
            }

            // Карточка под курсором рисуется последней и чуть вырастает.
            int hovered = -1;
            if (controls && view.Contains(mouse))
            {
                for (int i = 0; i < blueprintLayout.Count; i++)
                {
                    if (blueprintLayout[i].Card >= 0 && BlueprintScreenRect(view, blueprintLayout[i]).Contains(mouse))
                    {
                        hovered = i;
                        break;
                    }
                }
            }

            if (hovered < 0 && controls && !string.IsNullOrEmpty(blueprintHoverId)
                && blueprintHoverRect.Contains(mouse))
            {
                for (int i = 0; i < blueprintLayout.Count; i++)
                {
                    int card = blueprintLayout[i].Card;
                    if (card >= 0 && blueprintCards[card].Blueprint.Id == blueprintHoverId)
                    {
                        hovered = i;
                        break;
                    }
                }
            }

            GUI.BeginGroup(view);
            for (int i = 0; i < blueprintLayout.Count; i++)
            {
                BlueprintLayoutItem item = blueprintLayout[i];
                var local = new Rect(item.Rect.x, item.Rect.y - blueprintScroll, item.Rect.width, item.Rect.height);
                if (local.yMax < 0f || local.y > view.height)
                {
                    continue;
                }

                var hit = ClipRect(new Rect(view.x + local.x, view.y + local.y, local.width, local.height), view);
                if (item.Card == -3)
                {
                    DrawFlatCard(local, BpWell);
                    if (item.Group == BlueprintSnapshotGroup && blueprintSnapshots.Count == 0)
                    {
                        GUI.Label(local, "Запусков пока не было", BuilderSkin.MutedCenter);
                    }
                }
                else if (item.Card == -1)
                {
                    DrawBlueprintSection(local, item, hit, mouse, controls);
                }
                else if (item.Card == -2)
                {
                    DrawBlueprintNewTile(local, hit, mouse, controls);
                }
                else if (i != hovered)
                {
                    DrawBlueprintCard(local, blueprintCards[item.Card], false, hit, mouse);
                }
            }

            GUI.EndGroup();

            if (hovered >= 0)
            {
                BlueprintLayoutItem item = blueprintLayout[hovered];
                BlueprintCardView card = blueprintCards[item.Card];
                Rect grown = ExpandCentered(BlueprintScreenRect(view, item), cardW * 0.03f * HoverAmount(card.Key));
                blueprintHoverRect = grown;
                DrawBlueprintCard(grown, card, true, ClipRect(grown, Expand(view, 6f)), mouse);
                blueprintHoverId = card.Blueprint.Id;
                blueprintHoverKey = card.Key;
            }
            else
            {
                blueprintHoverId = null;
                blueprintHoverKey = null;
                blueprintHoverRect = new Rect();
            }

            DrawBlueprintScrollbar(new Rect(panel.xMax - 16f, panel.y + 16f, 6f, panel.height - 32f),
                view.height, content);
        }

        /// <summary>
        /// Раскладка: заголовок папки → «колодец» с переносимой сеткой карточек.
        /// Card: -1 заголовок, -2 плитка «сохранить», -3 колодец, ≥0 карточка.
        /// </summary>
        private float BuildBlueprintLayout(float width, bool addNew, out float cardW, out float cardH)
        {
            float pad = BlueprintWellPad;
            float inner = width - (pad * 2f);
            int columns = Mathf.Clamp(
                Mathf.FloorToInt((inner + BlueprintCardGap) / (BlueprintCardMin + BlueprintCardGap)), 2, 8);
            cardW = (inner - (BlueprintCardGap * (columns - 1))) / columns;
            cardH = ((cardW - 8f) * BlueprintPhotoAspect) + 8f;

            blueprintLayout.Clear();
            int offset = addNew ? 1 : 0;
            int total = blueprintCards.Count + offset;
            float bottom = 0f;
            float rowY = 0f;
            int col = 0;
            string prev = null;
            bool collapsed = false;
            int wellIndex = -1;

            for (int i = 0; i < total; i++)
            {
                int n = i - offset;
                string group = n < 0 ? string.Empty : (blueprintCards[n].Group ?? string.Empty);
                if (prev == null || group != prev)
                {
                    FinishBlueprintWell(ref wellIndex, ref bottom, pad);

                    int count = 0;
                    for (int k = Mathf.Max(n, 0); k < blueprintCards.Count
                        && (blueprintCards[k].Group ?? string.Empty) == group; k++)
                    {
                        // Пустая полка раздела не считается карточкой.
                        if (blueprintCards[k].Blueprint != null)
                        {
                            count++;
                        }
                    }

                    float y0 = prev == null ? 0f : bottom + BlueprintSectionGap;
                    blueprintLayout.Add(new BlueprintLayoutItem
                    {
                        Card = -1,
                        Group = group,
                        Count = count,
                        Rect = new Rect(0f, y0, width, BlueprintSectionHeight),
                    });
                    bottom = y0 + BlueprintSectionHeight;
                    collapsed = blueprintCollapsed.Contains(group);
                    col = 0;
                    prev = group;
                    if (collapsed)
                    {
                        rowY = bottom;
                    }
                    else
                    {
                        blueprintLayout.Add(new BlueprintLayoutItem
                        {
                            Card = -3,
                            Group = group,
                            Rect = new Rect(0f, bottom, width, 0f),
                        });
                        wellIndex = blueprintLayout.Count - 1;
                        rowY = bottom + pad;
                    }
                }

                if (collapsed)
                {
                    continue;
                }

                // Пустая полка: заголовок и лоток есть, карточки нет.
                if (n >= 0 && blueprintCards[n].Blueprint == null)
                {
                    continue;
                }

                blueprintLayout.Add(new BlueprintLayoutItem
                {
                    Card = n < 0 ? -2 : n,
                    Group = group,
                    Rect = new Rect(pad + (col * (cardW + BlueprintCardGap)), rowY, cardW, cardH),
                });
                bottom = rowY + cardH;
                col++;
                if (col >= columns)
                {
                    col = 0;
                    rowY += cardH + BlueprintCardGap;
                }
            }

            FinishBlueprintWell(ref wellIndex, ref bottom, pad);
            return bottom + 8f;
        }

        private void FinishBlueprintWell(ref int wellIndex, ref float bottom, float pad)
        {
            if (wellIndex < 0)
            {
                return;
            }

            bottom += pad;
            BlueprintLayoutItem well = blueprintLayout[wellIndex];
            // Пустой лоток всё равно должен читаться как полка, а не как щель.
            float height = Mathf.Max(bottom - well.Rect.y, 46f);
            well.Rect.height = height;
            blueprintLayout[wellIndex] = well;
            bottom = well.Rect.y + height;
            wellIndex = -1;
        }

        private Rect BlueprintScreenRect(Rect view, BlueprintLayoutItem item)
        {
            return new Rect(view.x + item.Rect.x, view.y + item.Rect.y - blueprintScroll,
                item.Rect.width, item.Rect.height);
        }

        /// <summary>
        /// Плотная сетка истории: без заголовка раздела и лотка, только квадратные
        /// плитки. Число столбцов считается от ширины окна, поэтому сетка подстраивается
        /// под монитор игрока (на широком экране столбцов больше).
        /// </summary>
        private float BuildBlueprintHistoryLayout(float width, out float cardW, out float cardH)
        {
            const float gap = 8f;
            int columns = Mathf.Clamp(Mathf.RoundToInt(width / 180f), 4, 12);
            cardW = (width - (gap * (columns - 1))) / columns;
            cardH = cardW;

            blueprintLayout.Clear();
            int col = 0;
            float rowY = 0f;
            for (int i = 0; i < blueprintCards.Count; i++)
            {
                blueprintLayout.Add(new BlueprintLayoutItem
                {
                    Card = i,
                    Group = BlueprintSnapshotGroup,
                    Rect = new Rect(col * (cardW + gap), rowY, cardW, cardH),
                });

                col++;
                if (col >= columns)
                {
                    col = 0;
                    rowY += cardH + gap;
                }
            }

            int rows = Mathf.CeilToInt(blueprintCards.Count / (float)columns);
            return rows <= 0 ? 0f : (rows * cardH) + ((rows - 1) * gap) + 8f;
        }

        private static Rect ClipRect(Rect rect, Rect clip)
        {
            float x0 = Mathf.Max(rect.xMin, clip.xMin);
            float y0 = Mathf.Max(rect.yMin, clip.yMin);
            float x1 = Mathf.Min(rect.xMax, clip.xMax);
            float y1 = Mathf.Min(rect.yMax, clip.yMax);
            return new Rect(x0, y0, Mathf.Max(0f, x1 - x0), Mathf.Max(0f, y1 - y0));
        }

        /// <summary>Полоса папки: подпись-вкладка слева («КОРЕНЬ»), число чертежей рядом. Клик сворачивает.</summary>
        private void DrawBlueprintSection(Rect local, BlueprintLayoutItem item, Rect hit, Vector2 mouse, bool controls)
        {
            bool root = string.IsNullOrEmpty(item.Group);
            Event e = Event.current;
            bool over = controls && hit.Contains(mouse);

            DrawFlat(local, BpStrip);
            string title = root ? "КОРЕНЬ" : item.Group.ToUpperInvariant();
            float textW = BuilderSkin.TabText.CalcSize(new GUIContent(title)).x;
            var label = new Rect(local.x, local.y, Mathf.Max(280f, textW + 60f), local.height);
            DrawFlat(label, over ? BpLabelHover : BpLabel);

            SetColor(root ? BuilderSkin.TabLine : BuilderSkin.Highlight);
            GUI.Label(new Rect(label.x + 20f, label.y, label.width - 20f, label.height), title, BpLeft);
            SetColor(Color.white);

            GUI.Label(new Rect(label.xMax + 16f, local.y, 120f, local.height),
                item.Count.ToString(), BuilderSkin.Muted);

            if (over && e.type == EventType.MouseDown && e.button == 0)
            {
                if (!blueprintCollapsed.Remove(item.Group))
                {
                    blueprintCollapsed.Add(item.Group);
                }

                e.Use();
            }
        }

        /// <summary>Первая плитка корня: сохранить текущую сборку новым чертежом.</summary>
        private void DrawBlueprintNewTile(Rect local, Rect hit, Vector2 mouse, bool controls)
        {
            Event e = Event.current;
            bool over = controls && hit.Contains(mouse);
            DrawFlatCard(local, over ? BpCardHover : BpTile);

            Color tone = over ? Color.white : new Color(0.74f, 0.77f, 0.80f, 0.85f);
            Vector2 c = new Vector2(local.center.x, local.center.y - 14f);
            DrawSolid(new Rect(c.x - 26f, c.y - 2f, 52f, 4f), tone);
            DrawSolid(new Rect(c.x - 2f, c.y - 26f, 4f, 52f), tone);

            SetColor(tone);
            GUI.Label(new Rect(local.x, local.yMax - 70f, local.width, 30f),
                "Сохранить текущую", BuilderSkin.NameTextCenter);
            SetColor(Color.white);

            if (over && e.type == EventType.MouseDown && e.button == 0)
            {
                e.Use();
                SaveNewBlueprint();
            }
        }

        private void DrawBlueprintCard(Rect card, BlueprintCardView view, bool hovered,
            Rect hitRect, Vector2 hitMouse)
        {
            ShipBlueprint bp = view.Blueprint;
            bool auto = bp.Id == BlueprintStore.AutoSaveId;
            bool snapshot = bp.LaunchSnapshot;
            bool compact = blueprintHistoryOnly;
            bool renaming = blueprintRenameId == bp.Id;
            Event e = Event.current;
            bool controls = blueprintsOpen && blueprintAnim > 0.35f && Time.frameCount > blueprintIgnoreFrame;

            if (hovered)
            {
                SetColor(new Color(0f, 0f, 0f, 0.38f));
                GUI.Box(Expand(card, compact ? 8f : 16f), GUIContent.none, BuilderSkin.Glow);
                SetColor(Color.white);
            }

            DrawFlatCard(card, hovered ? BpCardHover : BpCard);

            // Фото занимает всю карточку; фон превью прозрачный — цвет карточки просвечивает.
            var photo = compact
                ? new Rect(card.x + 3f, card.y + 3f, card.width - 6f, card.height - 6f)
                : new Rect(card.x + 4f, card.y + 4f, card.width - 8f,
                    (card.width - 8f) * BlueprintPhotoAspect);
            Texture picture = null;
            if (hovered && blueprintPreview != null && blueprintPreview.HasShip(view.Key))
            {
                picture = blueprintPreview.LiveTexture;
            }

            if (picture == null)
            {
                picture = Thumbnail(view.Key);
            }

            if (picture != null)
            {
                GUI.DrawTexture(photo, picture,
                    compact ? ScaleMode.ScaleAndCrop : ScaleMode.StretchToFill, true);
            }
            else
            {
                GUI.Label(photo, "…", BuilderSkin.MutedCenter);
            }

            // Название по центру внизу, поверх картинки.
            var nameRect = compact
                ? new Rect(card.x + 4f, card.yMax - 22f, card.width - 8f, 18f)
                : new Rect(card.x + 12f, card.yMax - 44f, card.width - 24f, 32f);
            if (renaming)
            {
                DrawFlat(new Rect(nameRect.x - 4f, nameRect.y, nameRect.width + 8f, nameRect.height),
                    new Color(0.06f, 0.065f, 0.07f, 0.95f));
                GUI.SetNextControlName(BlueprintRenameControl);
                blueprintRenameText = GUI.TextField(nameRect, blueprintRenameText, 48, BuilderSkin.SearchField);
                if (blueprintRenameFocus)
                {
                    GUI.FocusControl(BlueprintRenameControl);
                    if (e.type == EventType.Repaint)
                    {
                        blueprintRenameFocus = false;
                    }
                }

                bool focused = GUI.GetNameOfFocusedControl() == BlueprintRenameControl;
                blueprintNameFocused = blueprintsOpen && focused;
                if (focused)
                {
                    blueprintRenameHadFocus = true;
                }

                if (e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter))
                {
                    e.Use();
                    CommitBlueprintRename();
                }
                else if (e.type == EventType.MouseDown && !nameRect.Contains(e.mousePosition))
                {
                    CommitBlueprintRename();
                }
                else if (e.type == EventType.Repaint && !focused && blueprintRenameHadFocus && !blueprintRenameFocus)
                {
                    CommitBlueprintRename();
                }

                return;
            }

            GUIStyle nameStyle = compact ? BpCompactName : auto ? BpAutoName : BuilderSkin.NameTextCenter;
            bool overName = controls && hovered && !auto && !snapshot && nameRect.Contains(hitMouse);
            if (overName)
            {
                // Название само и есть кнопка переименования: под ним мягкая тёмная плашка.
                DrawFlat(new Rect(nameRect.x - 6f, nameRect.y + 3f, nameRect.width + 12f, nameRect.height - 6f),
                    new Color(0f, 0f, 0f, 0.42f));
            }

            DrawOutlinedLabel(nameRect, FitText(nameStyle, bp.DisplayName, nameRect.width), nameStyle);

            if (hovered && !compact)
            {
                string stats = bp.PartCount + " дет. · " + FormatMass(bp.MassKg) + " · "
                    + bp.HeightM.ToString("F1") + " м";
                DrawOutlinedLabel(new Rect(nameRect.x, nameRect.y - 20f, nameRect.width, 18f),
                    stats, BuilderSkin.TinyCenter);

                if (!auto)
                {
                    DrawBlueprintPills(card, bp, controls);
                    if (blueprintRenameId == bp.Id || e.type == EventType.Used)
                    {
                        return;
                    }
                }
            }

            // Клик по названию — переименование, остальная карточка — загрузка.
            if (overName && e.type == EventType.MouseDown && e.button == 0)
            {
                e.Use();
                StartBlueprintRename(bp);
                return;
            }

            if (controls && e.type == EventType.MouseDown && hitRect.Contains(hitMouse))
            {
                if (e.button == 0)
                {
                    if (!string.IsNullOrEmpty(blueprintRenameId))
                    {
                        CommitBlueprintRename();
                    }

                    GUI.FocusControl(null);
                    blueprintSearchFocused = false;
                    blueprintSelectedId = bp.Id;
                    e.Use();
                    LoadSelectedBlueprint();
                }
                else if (e.button == 1 && !auto && !snapshot)
                {
                    e.Use();
                    StartBlueprintRename(bp);
                }
            }
        }

        /// <summary>Мелкие кнопки на карточке под курсором: ОБНОВИТЬ · УДАЛИТЬ.</summary>
        private void DrawBlueprintPills(Rect card, ShipBlueprint bp, bool controls)
        {
            // История запусков — архив: её карточки не переименовать, не перезаписать и
            // не удалить вручную, чистит только счётчик в 100 записей.
            if (bp.LaunchSnapshot)
            {
                return;
            }

            float right = card.xMax - 10f;
            float y = card.y + 10f;
            bool armedDelete = blueprintArmedId == bp.Id && blueprintArmedKind == 1
                && Time.unscaledTime < blueprintArmedUntil;
            bool armedOver = blueprintArmedId == bp.Id && blueprintArmedKind == 2
                && Time.unscaledTime < blueprintArmedUntil;

            if (BlueprintPill(ref right, y, armedDelete ? "ТОЧНО?" : "УДАЛИТЬ", armedDelete, controls))
            {
                if (armedDelete)
                {
                    blueprintSelectedId = bp.Id;
                    DeleteSelectedBlueprint();
                }
                else
                {
                    ArmBlueprint(bp.Id, 1);
                }

                return;
            }

            if (BlueprintHasDraft
                && BlueprintPill(ref right, y, armedOver ? "ТОЧНО?" : "ОБНОВИТЬ", armedOver, controls))
            {
                if (armedOver)
                {
                    OverwriteBlueprint(bp);
                }
                else
                {
                    ArmBlueprint(bp.Id, 2);
                }

                return;
            }
        }

        private bool BlueprintPill(ref float right, float y, string text, bool danger, bool controls)
        {
            float w = BpPill.CalcSize(new GUIContent(text)).x + 24f;
            var rect = new Rect(right - w, y, w, 28f);
            right = rect.x - 6f;

            Event e = Event.current;
            bool inside = controls && rect.Contains(e.mousePosition);
            Color fill = danger
                ? (inside ? new Color(0.62f, 0.27f, 0.27f, 1f) : new Color(0.48f, 0.21f, 0.21f, 0.96f))
                : (inside ? new Color(0.34f, 0.37f, 0.40f, 0.98f) : new Color(0.06f, 0.065f, 0.07f, 0.88f));
            DrawFlat(rect, fill);
            GUI.Label(rect, text, BpPill);

            if (inside && e.type == EventType.MouseDown && e.button == 0)
            {
                e.Use();
                return true;
            }

            return false;
        }

        private void ArmBlueprint(string id, int kind)
        {
            blueprintArmedId = id;
            blueprintArmedKind = kind;
            blueprintArmedUntil = Time.unscaledTime + 3f;
        }

        /// <summary>
        /// Кнопка АВТОСЕЙВЫ переводит окно в режим истории: остаются только запуски,
        /// основные чертежи и черновик скрыты. Назад — вкладка ЧЕРТЕЖИ.
        /// </summary>
        private void OpenBlueprintHistory()
        {
            blueprintHistoryOnly = true;
            blueprintSearch = string.Empty;
            blueprintScroll = 0f;
        }

        private void CloseBlueprintHistory()
        {
            blueprintHistoryOnly = false;
            blueprintSearch = string.Empty;
            blueprintScroll = 0f;
        }

        /// <summary>Короткое сообщение на нижней полосе плиты, между выступами клавиш.</summary>
        private void DrawBlueprintToast(Rect plate)
        {
            if (string.IsNullOrEmpty(blueprintToast) || Time.unscaledTime >= blueprintToastUntil)
            {
                return;
            }

            Color tone = blueprintToastBad ? BuilderSkin.DangerText : BuilderSkin.Good;
            float w = BuilderSkin.TabText.CalcSize(new GUIContent(blueprintToast)).x + 48f;
            var pill = new Rect(plate.center.x - (w * 0.5f), plate.yMax - 44f, w, 30f);
            DrawFlat(pill, new Color(0f, 0f, 0f, 0.32f));
            SetColor(tone);
            GUI.Label(pill, blueprintToast, BuilderSkin.TabText);
            SetColor(Color.white);
        }

        private void DrawBlueprintEmpty(Rect view)
        {
            string title;
            string hint;
            if (blueprintHistoryOnly)
            {
                title = "ЗАПУСКОВ ПОКА НЕ БЫЛО";
                hint = "Соберите ракету и включите физику — запуск попадёт сюда.";
            }
            else if (blueprints.Count == 0)
            {
                title = "ПОКА ПУСТО";
                hint = "Постройте ракету — и сохраните её здесь.";
            }
            else
            {
                title = "НИЧЕГО НЕ НАЙДЕНО";
                hint = "Измените запрос.";
            }

            var box = new Rect(view.center.x - 260f, view.center.y - 50f, 520f, 100f);
            GUI.Label(new Rect(box.x, box.y, box.width, 34f), title, BuilderSkin.NameTextCenter);
            GUI.Label(new Rect(box.x, box.y + 40f, box.width, 24f), hint, BuilderSkin.MutedCenter);
        }

        private void DrawBlueprintScrollbar(Rect track, float viewHeight, float content)
        {
            if (content <= viewHeight + 0.5f)
            {
                return;
            }

            DrawSolid(track, new Color(1f, 1f, 1f, 0.05f));
            float maxScroll = Mathf.Max(0.001f, content - viewHeight);
            float thumbH = Mathf.Max(48f, track.height * (viewHeight / content));
            float t = Mathf.Clamp01(blueprintScroll / maxScroll);
            DrawSolid(new Rect(track.x, Mathf.Lerp(track.y, track.yMax - thumbH, t), track.width, thumbH),
                new Color(0.62f, 0.65f, 0.68f, 0.55f));
        }

        // ─── Actions ────────────────────────────────────────────────────────

        private void SaveCurrentBlueprint()
        {
            if (Builder == null || Builder.Parts.Count == 0)
            {
                ShowBlueprintToast("На площадке пусто — сохранять нечего", true);
                return;
            }

            ShipBlueprint target = blueprintSaveTarget != null && blueprintSaveTarget.Id != BlueprintStore.AutoSaveId
                ? blueprintSaveTarget
                : null;
            string folder;
            string plainName;
            SplitBlueprintName(blueprintName, out folder, out plainName);
            ShipBlueprint bp = Builder.CaptureBlueprint(plainName, target);
            bp.Folder = folder;
            if (!BlueprintStore.Save(bp))
            {
                ShowBlueprintToast("Не удалось записать файл чертежа", true);
                return;
            }

            if (target != null)
            {
                blueprints.RemoveAll(x => x.Id == bp.Id);
            }

            blueprints.Insert(0, bp);
            blueprintSelectedId = bp.Id;
            blueprintSaveTarget = bp;
            blueprintName = BlueprintFullName(bp);
            blueprintDeleteArmed = false;
            ShowBlueprintToast("Сохранено: " + bp.DisplayName, false);
        }

        /// <summary>Сохранить текущую сборку новым чертежом и сразу дать ввести имя.</summary>
        private void SaveNewBlueprint()
        {
            if (!BlueprintHasDraft)
            {
                ShowBlueprintToast("На площадке пусто — сохранять нечего", true);
                return;
            }

            string folder;
            string plain;
            SplitBlueprintName(NextBlueprintName(), out folder, out plain);
            ShipBlueprint bp = Builder.CaptureBlueprint(plain, null);
            bp.Folder = null;
            if (!BlueprintStore.Save(bp))
            {
                ShowBlueprintToast("Не удалось записать файл чертежа", true);
                return;
            }

            blueprints.Insert(0, bp);
            blueprintSelectedId = bp.Id;
            blueprintScroll = 0f;
            StartBlueprintRename(bp);
            ShowBlueprintToast("Сохранено — введите название", false);
        }

        /// <summary>Заменить чертёж текущей сборкой (имя и папка остаются).</summary>
        private void OverwriteBlueprint(ShipBlueprint bp)
        {
            blueprintArmedId = null;
            if (!BlueprintHasDraft)
            {
                ShowBlueprintToast("На площадке пусто — сохранять нечего", true);
                return;
            }

            string oldKey = BlueprintKey(bp);
            ShipBlueprint updated = Builder.CaptureBlueprint(bp.DisplayName, bp);
            updated.Folder = bp.Folder;
            if (!BlueprintStore.Save(updated))
            {
                ShowBlueprintToast("Не удалось записать файл чертежа", true);
                return;
            }

            DropBlueprintThumbnail(oldKey);
            DropBlueprintThumbnail(BlueprintKey(updated));
            blueprints.RemoveAll(x => x.Id == updated.Id);
            blueprints.Insert(0, updated);
            ShowBlueprintToast("Обновлено: " + updated.DisplayName, false);
        }

        private void DropBlueprintThumbnail(string key)
        {
            if (blueprintThumbnails.TryGetValue(key, out Texture2D texture))
            {
                if (texture != null)
                {
                    Destroy(texture);
                }

                blueprintThumbnails.Remove(key);
                blueprintThumbnailUsed.Remove(key);
            }
        }

        private void StartBlueprintRename(ShipBlueprint bp)
        {
            if (bp == null || bp.Id == BlueprintStore.AutoSaveId || bp.LaunchSnapshot)
            {
                return;
            }

            blueprintRenameId = bp.Id;
            blueprintRenameText = BlueprintFullName(bp);
            blueprintRenameFocus = true;
            blueprintRenameHadFocus = false;
            blueprintArmedId = null;
        }

        /// <summary>Применить введённое имя; «Папка/Название» кладёт чертёж в папку.</summary>
        private void CommitBlueprintRename()
        {
            ShipBlueprint bp = FindBlueprint(blueprintRenameId);
            string text = blueprintRenameText;
            blueprintRenameId = null;
            blueprintRenameHadFocus = false;
            blueprintRenameFocus = false;
            GUI.FocusControl(null);
            if (bp == null || bp.Id == BlueprintStore.AutoSaveId)
            {
                return;
            }

            string folder;
            string plain;
            SplitBlueprintName(text, out folder, out plain);
            if (plain.Length == 0)
            {
                return;
            }

            string oldFolder = string.IsNullOrEmpty(bp.Folder) ? null : bp.Folder;
            if (plain == bp.DisplayName && folder == oldFolder)
            {
                return;
            }

            string oldName = bp.Name;
            bp.Name = plain;
            bp.Folder = folder;
            if (!BlueprintStore.Save(bp))
            {
                bp.Name = oldName;
                bp.Folder = oldFolder;
                ShowBlueprintToast("Не удалось переименовать", true);
                return;
            }

            ShowBlueprintToast("Сохранено: " + bp.DisplayName, false);
        }

        private void LoadSelectedBlueprint()
        {
            ShipBlueprint bp = SelectedBlueprint();
            if (bp == null)
            {
                return;
            }

            if (Builder == null || !Builder.CanApplyBlueprint)
            {
                ShowBlueprintToast("Сейчас загружать нельзя", true);
                return;
            }

            if (!Builder.ApplyBlueprint(bp))
            {
                ShowBlueprintToast("В чертеже нет деталей", true);
                return;
            }

            SetBlueprintsOpen(false);
            Debug.Log("[Blueprints] загружен чертёж «" + bp.DisplayName + "» ("
                + bp.PartCount + " дет.) — Ctrl+Z вернёт прежнюю сборку");
        }

        private void DeleteSelectedBlueprint()
        {
            ShipBlueprint bp = SelectedBlueprint();
            if (bp == null || bp.Id == BlueprintStore.AutoSaveId || bp.LaunchSnapshot)
            {
                return;
            }

            if (!BlueprintStore.Delete(bp.Id))
            {
                ShowBlueprintToast("Не удалось удалить файл", true);
                return;
            }

            blueprints.RemoveAll(x => x.Id == bp.Id);
            blueprintSnapshots.RemoveAll(x => x.Id == bp.Id);
            blueprintThumbnails.TryGetValue(BlueprintKey(bp), out Texture2D texture);
            if (texture != null)
            {
                Destroy(texture);
            }

            blueprintThumbnails.Remove(BlueprintKey(bp));
            blueprintThumbnailUsed.Remove(BlueprintKey(bp));
            blueprintSelectedId = null;
            blueprintSaveTarget = null;
            blueprintDeleteArmed = false;
            blueprintName = NextBlueprintName();
            ShowBlueprintToast("Удалено: " + bp.DisplayName, false);
        }

        private void ShowBlueprintToast(string text, bool bad)
        {
            blueprintToast = text;
            blueprintToastBad = bad;
            blueprintToastUntil = Time.unscaledTime + 3.2f;
        }

        // ─── Small helpers ──────────────────────────────────────────────────

        private Rect BlueprintCardRect(Rect view, int index, int columns, float cardW, float cardH)
        {
            int row = index / columns;
            int column = index - (row * columns);
            return new Rect(
                view.x + (column * (cardW + BlueprintCardGap)),
                view.y + (row * (cardH + BlueprintCardGap)) - blueprintScroll,
                cardW, cardH);
        }

        private static Rect BlueprintCardRectLocal(int index, int columns, float cardW, float cardH)
        {
            int row = index / columns;
            int column = index - (row * columns);
            return new Rect(
                column * (cardW + BlueprintCardGap),
                row * (cardH + BlueprintCardGap),
                cardW, cardH);
        }

        private static Rect BlueprintCardRectLocal(int index, int columns, float cardW, float cardH, float scroll)
        {
            Rect rect = BlueprintCardRectLocal(index, columns, cardW, cardH);
            rect.y -= scroll;
            return rect;
        }

        private void FillVisibleBlueprints()
        {
            blueprintCards.Clear();
            string query = blueprintSearch != null ? blueprintSearch.Trim().ToLowerInvariant() : string.Empty;

            // История запусков — отдельный режим окна: основных чертежей, черновика и
            // плитки «Сохранить» в нём нет, только автосохранения.
            if (blueprintHistoryOnly)
            {
                for (int i = 0; i < blueprintSnapshots.Count; i++)
                {
                    ShipBlueprint snap = blueprintSnapshots[i];
                    if (snap != null && MatchesBlueprint(snap, query))
                    {
                        AddBlueprintCard(snap, BlueprintSnapshotGroup);
                    }
                }

                FillBlueprintThumbQueue();
                return;
            }

            // Корень: чертежи без папки. Черновик больше не показывается: автосохранения
            // живут в отдельном режиме окна.
            var folders = new List<string>();
            for (int i = 0; i < blueprints.Count; i++)
            {
                ShipBlueprint bp = blueprints[i];
                if (bp == null || !MatchesBlueprint(bp, query))
                {
                    continue;
                }

                if (string.IsNullOrEmpty(bp.Folder))
                {
                    AddBlueprintCard(bp, string.Empty);
                }
                else if (!folders.Contains(bp.Folder))
                {
                    folders.Add(bp.Folder);
                }
            }

            folders.Sort(StringComparer.CurrentCultureIgnoreCase);
            for (int f = 0; f < folders.Count; f++)
            {
                for (int i = 0; i < blueprints.Count; i++)
                {
                    ShipBlueprint bp = blueprints[i];
                    if (bp != null && bp.Folder == folders[f] && MatchesBlueprint(bp, query))
                    {
                        AddBlueprintCard(bp, folders[f]);
                    }
                }
            }

            FillBlueprintThumbQueue();
        }

        /// <summary>Очередь миниатюр пересобирается каждый кадр: удаление/переименование не оставит «мёртвых» задач.</summary>
        private void FillBlueprintThumbQueue()
        {
            blueprintThumbQueue.Clear();
            for (int i = 0; i < blueprintCards.Count; i++)
            {
                BlueprintCardView card = blueprintCards[i];
                if (card.Blueprint != null && !blueprintThumbnails.ContainsKey(card.Key))
                {
                    blueprintThumbQueue.Add(card);
                }
            }
        }

        private void AddBlueprintCard(ShipBlueprint bp, string group)
        {
            blueprintCards.Add(new BlueprintCardView { Blueprint = bp, Key = BlueprintKey(bp), Group = group });
        }

        private static string BlueprintFullName(ShipBlueprint bp)
        {
            return string.IsNullOrEmpty(bp.Folder) ? bp.DisplayName : bp.Folder + "/" + bp.DisplayName;
        }

        /// <summary>«Папка/Название» → (папка, название). Без слэша папки нет.</summary>
        private static void SplitBlueprintName(string raw, out string folder, out string name)
        {
            folder = null;
            name = raw == null ? string.Empty : raw.Trim();
            int slash = name.IndexOf('/');
            if (slash > 0 && slash < name.Length - 1)
            {
                string f = name.Substring(0, slash).Trim();
                string n = name.Substring(slash + 1).Replace("/", " ").Trim();
                if (f.Length > 0 && n.Length > 0)
                {
                    folder = f;
                    name = n;
                    return;
                }
            }

            name = name.Replace("/", " ").Trim();
        }

        private bool MatchesBlueprint(ShipBlueprint bp, string query)
        {
            return string.IsNullOrEmpty(query)
                || (bp.DisplayName != null && bp.DisplayName.ToLowerInvariant().Contains(query))
                || (!string.IsNullOrEmpty(bp.Folder) && bp.Folder.ToLowerInvariant().Contains(query))
                || (bp.LaunchSnapshot && BlueprintSnapshotGroup.ToLowerInvariant().Contains(query));
        }

        private Texture2D Thumbnail(string key)
        {
            if (blueprintThumbnails.TryGetValue(key, out Texture2D texture) && texture != null)
            {
                blueprintThumbnailUsed[key] = Time.frameCount;
                return texture;
            }

            return null;
        }

        private void StoreBlueprintThumbnail(string key, Texture2D texture)
        {
            if (blueprintThumbnails.TryGetValue(key, out Texture2D old) && old != null)
            {
                Destroy(old);
            }

            blueprintThumbnails[key] = texture;
            blueprintThumbnailUsed[key] = Time.frameCount;

            while (blueprintThumbnails.Count > BlueprintThumbnailLimit)
            {
                string oldest = null;
                int oldestFrame = int.MaxValue;
                foreach (KeyValuePair<string, Texture2D> pair in blueprintThumbnails)
                {
                    if (pair.Key == key)
                    {
                        continue;
                    }

                    int used = blueprintThumbnailUsed.TryGetValue(pair.Key, out int frame) ? frame : 0;
                    if (used < oldestFrame)
                    {
                        oldest = pair.Key;
                        oldestFrame = used;
                    }
                }

                if (oldest == null || !blueprintThumbnails.TryGetValue(oldest, out Texture2D dead))
                {
                    break;
                }

                blueprintThumbnails.Remove(oldest);
                blueprintThumbnailUsed.Remove(oldest);
                if (dead != null)
                {
                    Destroy(dead);
                }
            }
        }

        private void ReleaseBlueprintThumbnails()
        {
            foreach (KeyValuePair<string, Texture2D> pair in blueprintThumbnails)
            {
                if (pair.Value != null)
                {
                    Destroy(pair.Value);
                }
            }

            blueprintThumbnails.Clear();
            blueprintThumbnailUsed.Clear();
            blueprintPreview?.Release();
            blueprintPreview = null;
        }

        private ShipBlueprint SelectedBlueprint()
        {
            return string.IsNullOrEmpty(blueprintSelectedId) ? null : FindBlueprint(blueprintSelectedId);
        }

        private ShipBlueprint FindBlueprint(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }

            for (int i = 0; i < blueprints.Count; i++)
            {
                if (blueprints[i].Id == id)
                {
                    return blueprints[i];
                }
            }

            for (int i = 0; i < blueprintSnapshots.Count; i++)
            {
                if (blueprintSnapshots[i].Id == id)
                {
                    return blueprintSnapshots[i];
                }
            }

            return null;
        }

        private BlueprintCardView FindCard(string key)
        {
            for (int i = 0; i < blueprintCards.Count; i++)
            {
                if (blueprintCards[i].Key == key)
                {
                    return blueprintCards[i];
                }
            }

            return null;
        }

        private int VisibleBlueprintCount()
        {
            return blueprints.Count;
        }

        private float HoverAmount(string key)
        {
            return blueprintHoverAmounts.TryGetValue(key, out float value) ? value : 0f;
        }

        private static string BlueprintKey(ShipBlueprint bp)
        {
            return bp.Id + "@" + bp.SavedUtcTicks.ToString();
        }

        private string NextBlueprintName()
        {
            int index = 1;
            while (NameTaken("Ракета " + index))
            {
                index++;
            }

            return "Ракета " + index;
        }

        private bool NameTaken(string name)
        {
            for (int i = 0; i < blueprints.Count; i++)
            {
                if (string.Equals(blueprints[i].DisplayName, name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static string FitText(GUIStyle style, string text, float width)
        {
            if (string.IsNullOrEmpty(text) || style.CalcSize(new GUIContent(text)).x <= width)
            {
                return text;
            }

            const string dots = "…";
            int low = 0;
            int high = text.Length;
            while (low < high)
            {
                int mid = (low + high + 1) / 2;
                string candidate = text.Substring(0, mid) + dots;
                if (style.CalcSize(new GUIContent(candidate)).x <= width)
                {
                    low = mid;
                }
                else
                {
                    high = mid - 1;
                }
            }

            return low > 0 ? text.Substring(0, low) + dots : dots;
        }

        private static string Plural(int count, string one, string few, string many)
        {
            int mod10 = Mathf.Abs(count) % 10;
            int mod100 = Mathf.Abs(count) % 100;
            if (mod10 == 1 && mod100 != 11)
            {
                return one;
            }

            if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14))
            {
                return few;
            }

            return many;
        }

        private void DrawCornerTicks(Rect rect, Color color, float length)
        {
            DrawSolid(new Rect(rect.x, rect.y, length, 1f), color);
            DrawSolid(new Rect(rect.x, rect.y, 1f, length), color);
            DrawSolid(new Rect(rect.xMax - length, rect.y, length, 1f), color);
            DrawSolid(new Rect(rect.xMax - 1f, rect.y, 1f, length), color);
            DrawSolid(new Rect(rect.x, rect.yMax - 1f, length, 1f), color);
            DrawSolid(new Rect(rect.x, rect.yMax - length, 1f, length), color);
            DrawSolid(new Rect(rect.xMax - length, rect.yMax - 1f, length, 1f), color);
            DrawSolid(new Rect(rect.xMax - 1f, rect.yMax - length, 1f, length), color);
        }

        private static Rect ExpandCentered(Rect rect, float amount)
        {
            return new Rect(rect.x - amount, rect.y - amount, rect.width + (amount * 2f), rect.height + (amount * 2f));
        }
    }
}
