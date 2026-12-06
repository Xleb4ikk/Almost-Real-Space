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
        private const float BlueprintCardGap = 14f;
        private const float BlueprintCardMin = 250f;
        private const float BlueprintPhotoInset = 8f;
        private const float BlueprintNameHeight = 26f;
        private const float BlueprintStatHeight = 16f;
        private const float BlueprintFooterHeight = 92f;
        private const float BlueprintTopAreaHeight = 76f;
        private const float BlueprintTopTabHeight = 60f;
        private const float BlueprintIdleTabHeight = 48f;
        private const float BlueprintSectionHeight = 50f;
        private const float BlueprintSectionGap = 18f;
        private const float BlueprintWellPad = 14f;
        private const float BlueprintScrollWidth = 20f;
        // Вкладка «МАСТЕРСКАЯ» пока только заглушка (как на референсе). false — убрать.
        private const bool BlueprintWorkshopTab = true;
        private const float BlueprintPhotoAspect = BlueprintPreview.Height / (float)BlueprintPreview.Width;
        private const int BlueprintThumbnailLimit = 28;

        private sealed class BlueprintCardView
        {
            public ShipBlueprint Blueprint;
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
        private ShipBlueprint blueprintAutoSave;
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

        private float blueprintAutoCheckAt;
        private int blueprintAutoHash;
        private int blueprintAutoSavedHash;
        private float blueprintAutoStableAt;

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
                blueprintSearch = string.Empty;
                blueprintName = NextBlueprintName();
                blueprintSaveTarget = null;
                blueprintAnim = 0f;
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
            var loaded = BlueprintStore.LoadAll(out blueprintAutoSave);
            blueprints.Clear();
            blueprints.AddRange(loaded);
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

        /// <summary>
        /// Rolling autosave of the draft. Written only after the editor has been
        /// quiet for two seconds, so a drag does not hammer the disk; the file is
        /// what the amber card in the window restores.
        /// </summary>
        private void TickBlueprintAutoSave()
        {
            if (Builder == null || Builder.PhysicsOn || Builder.Parts.Count == 0)
            {
                return;
            }

            float now = Time.unscaledTime;
            if (now < blueprintAutoCheckAt)
            {
                return;
            }

            blueprintAutoCheckAt = now + 0.5f;
            int hash = Builder.DraftHashForBlueprints();
            if (hash != blueprintAutoHash)
            {
                blueprintAutoHash = hash;
                blueprintAutoStableAt = now;
                return;
            }

            if (hash == blueprintAutoSavedHash || now - blueprintAutoStableAt < 2f)
            {
                return;
            }

            ShipBlueprint bp = Builder.CaptureBlueprint("Автосохранение", blueprintAutoSave);
            bp.Id = BlueprintStore.AutoSaveId;
            bp.Name = "Автосохранение";
            if (!BlueprintStore.Save(bp))
            {
                return;
            }

            blueprintAutoSavedHash = hash;
            string previousKey = blueprintAutoSave != null ? BlueprintKey(blueprintAutoSave) : null;
            blueprintAutoSave = bp;
            if (blueprintsOpen && blueprintHoverKey == previousKey)
            {
                blueprintHoverKey = null;
            }
        }

        // ─── Drawing ────────────────────────────────────────────────────────

        private void DrawBlueprintWindow()
        {
            float eased = 1f - ((1f - blueprintAnim) * (1f - blueprintAnim));
            // No full-screen dim: the sheet is glass over the live launch site.
            // The window edge and shadow do the separating instead.

            // Почти на весь экран — сетка крупная, как в большом меню чертежей.
            float winW = Mathf.Min(2000f, uiWidth - 48f);
            float winH = Mathf.Min(1100f, uiHeight - 48f);
            float slide = (1f - eased) * 16f;
            var win = new Rect((uiWidth - winW) * 0.5f, ((uiHeight - winH) * 0.5f) + slide, winW, winH);

            SetColor(BuilderSkin.Shadow);
            GUI.Box(Expand(win, 26f), GUIContent.none, BuilderSkin.Glow);
            SetColor(Color.white);
            GUI.Box(win, GUIContent.none, BuilderSkin.BlueprintWindow);

            // The top strip is clear glass (the sky shows through it); the body
            // below is smoked glass, so the launch site reads behind the cards.
            const float pad = 20f;
            float footerTop = win.yMax - pad - BlueprintFooterHeight;
            float bodyY = win.y + BlueprintTopAreaHeight;
            GUI.Box(new Rect(win.x, bodyY, win.width, win.height - BlueprintTopAreaHeight),
                GUIContent.none, BuilderSkin.BlueprintBody);

            var body = new Rect(win.x + pad, bodyY, win.width - (pad * 2f), footerTop - 10f - bodyY);

            DrawBlueprintTabs(win, pad);
            DrawBlueprintGrid(body);
            DrawBlueprintFooter(win, pad, footerTop);
        }

        /// <summary>Вкладки-пластины над телом окна, поиск справа.</summary>
        private void DrawBlueprintTabs(Rect win, float pad)
        {
            var tab = new Rect(win.x + pad, win.y + 10f, 230f, BlueprintTopTabHeight);
            SetColor(new Color(0f, 0f, 0f, 0.30f));
            GUI.Box(Expand(tab, 7f), GUIContent.none, BuilderSkin.Glow);
            SetColor(Color.white);
            GUI.Box(tab, GUIContent.none, BuilderSkin.BlueprintTab);
            DrawSolid(new Rect(tab.x + 12f, tab.y + 1f, tab.width - 24f, 1f),
                new Color(1f, 1f, 1f, 0.16f));
            GUI.Label(tab, "ЧЕРТЕЖИ", BuilderSkin.TabTextActive);

            if (BlueprintWorkshopTab)
            {
                var workshop = new Rect(tab.xMax + 8f, win.y + 16f, 230f, BlueprintIdleTabHeight);
                GUI.Box(workshop, GUIContent.none, BuilderSkin.BlueprintTabIdle);
                SetColor(new Color(1f, 1f, 1f, 0.74f));
                GUI.Label(workshop, "МАСТЕРСКАЯ", BuilderSkin.TabText);
                SetColor(Color.white);
            }

            DrawBlueprintSearch(new Rect(win.xMax - pad - 440f, win.y + 10f, 440f, 46f));
        }

        private void DrawBlueprintSearch(Rect rect)
        {
            if (blueprintReleaseSearchFocus)
            {
                GUI.FocusControl(null);
                blueprintReleaseSearchFocus = false;
            }

            Event e = Event.current;
            GUI.Box(rect, GUIContent.none, BuilderSkin.BlueprintSearch);
            if (e.type == EventType.MouseDown && !rect.Contains(e.mousePosition))
            {
                GUI.FocusControl(null);
            }

            GUI.SetNextControlName(BlueprintSearchControl);
            blueprintSearch = GUI.TextField(rect, blueprintSearch, 40, BuilderSkin.SearchField);
            blueprintSearchFocused = blueprintsOpen && GUI.GetNameOfFocusedControl() == BlueprintSearchControl;

            if (string.IsNullOrEmpty(blueprintSearch) && !blueprintSearchFocused)
            {
                GUI.Label(new Rect(rect.x + 14f, rect.y, rect.width - 60f, rect.height),
                    "Найти чертёж…", BuilderSkin.SearchPlaceholder);
            }

            SetColor(new Color(0.72f, 0.74f, 0.77f, 1f));
            GUI.DrawTexture(new Rect(rect.xMax - 36f, rect.center.y - 11f, 22f, 22f), BuilderSkin.Search);
            SetColor(Color.white);
        }

        private void DrawBlueprintGrid(Rect panel)
        {
            FillVisibleBlueprints();

            Event e = Event.current;
            Vector2 mouse = e.mousePosition;
            bool controls = blueprintsOpen && blueprintAnim > 0.35f && Time.frameCount > blueprintIgnoreFrame;
            var view = new Rect(panel.x, panel.y, panel.width - BlueprintScrollWidth, panel.height);

            if (blueprintCards.Count == 0)
            {
                blueprintLayout.Clear();
                DrawBlueprintEmpty(view);
                blueprintHoverId = null;
                blueprintHoverKey = null;
                blueprintHoverRect = new Rect();
                DrawBlueprintScrollbar(panel, view.height, 0f);
                return;
            }

            float cardW;
            float cardH;
            float content = BuildBlueprintLayout(view.width, out cardW, out cardH);
            float maxScroll = Mathf.Max(0f, content - view.height);
            blueprintScroll = Mathf.Clamp(blueprintScroll, 0f, maxScroll);

            if (controls && view.Contains(mouse) && e.type == EventType.ScrollWheel)
            {
                blueprintScroll = Mathf.Clamp(blueprintScroll + (e.delta.y * 48f), 0f, maxScroll);
                e.Use();
            }

            // Какая карточка под курсором: она рисуется последней и чуть вырастает.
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

            // Each folder is a rounded well behind its cards; the folder tab is
            // drawn later, so it sits on top and appears to stick out of the well.
            for (int i = 0; i < blueprintLayout.Count; i++)
            {
                BlueprintLayoutItem section = blueprintLayout[i];
                if (section.Card >= 0 || section.Well.height <= 0.5f)
                {
                    continue;
                }

                var well = new Rect(section.Well.x, section.Well.y - blueprintScroll,
                    section.Well.width, section.Well.height);
                if (well.yMax < 0f || well.y > view.height)
                {
                    continue;
                }

                GUI.Box(well, GUIContent.none, BuilderSkin.BlueprintWell);
            }

            for (int i = 0; i < blueprintLayout.Count; i++)
            {
                BlueprintLayoutItem item = blueprintLayout[i];
                var local = new Rect(item.Rect.x, item.Rect.y - blueprintScroll, item.Rect.width, item.Rect.height);
                if (local.yMax < 0f || local.y > view.height)
                {
                    continue;
                }

                var hit = ClipRect(new Rect(view.x + local.x, view.y + local.y, local.width, local.height), view);
                if (item.Card < 0)
                {
                    DrawBlueprintSection(local, item, hit, mouse, controls);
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
                Rect grown = ExpandCentered(BlueprintScreenRect(view, item), cardW * 0.04f * HoverAmount(card.Key));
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

            DrawBlueprintScrollbar(panel, view.height, content);
        }

        /// <summary>
        /// Раскладка: вкладка папки, под ней округлый лоток с переносимой сеткой.
        /// Возвращает полную высоту контента.
        /// </summary>
        private float BuildBlueprintLayout(float width, out float cardW, out float cardH)
        {
            float gridW = width - (BlueprintWellPad * 2f);
            int columns = Mathf.Clamp(
                Mathf.FloorToInt((gridW + BlueprintCardGap) / (BlueprintCardMin + BlueprintCardGap)), 2, 8);
            cardW = (gridW - (BlueprintCardGap * (columns - 1))) / columns;
            float photoW = cardW - (BlueprintPhotoInset * 2f);
            cardH = (BlueprintPhotoInset * 2f) + (photoW * BlueprintPhotoAspect)
                + BlueprintNameHeight + BlueprintStatHeight + 8f;

            blueprintLayout.Clear();
            float bottom = 0f;
            float cardTop = 0f;
            int col = 0;
            int row = 0;
            string prev = null;
            bool collapsed = false;

            for (int n = 0; n < blueprintCards.Count; n++)
            {
                string group = blueprintCards[n].Group ?? string.Empty;
                if (prev == null || group != prev)
                {
                    int count = 0;
                    for (int k = n; k < blueprintCards.Count && (blueprintCards[k].Group ?? string.Empty) == group; k++)
                    {
                        count++;
                    }

                    string title = string.IsNullOrEmpty(group) ? "КОРЕНЬ" : group.ToUpperInvariant();
                    float textW = BuilderSkin.NameText.CalcSize(new GUIContent(title)).x;
                    float tabW = Mathf.Ceil(Mathf.Max(240f, textW + 90f));
                    collapsed = blueprintCollapsed.Contains(group);
                    int rows = (count + columns - 1) / columns;
                    float wellH = collapsed
                        ? 0f
                        : (rows * cardH) + ((rows - 1) * BlueprintCardGap) + (BlueprintWellPad * 2f);
                    float y0 = prev == null ? 0f : bottom + BlueprintSectionGap;
                    var well = new Rect(0f, y0 + BlueprintSectionHeight, width, wellH);

                    blueprintLayout.Add(new BlueprintLayoutItem
                    {
                        Card = -1,
                        Group = group,
                        Count = count,
                        Rect = new Rect(0f, y0, tabW, BlueprintSectionHeight),
                        Well = well,
                    });

                    bottom = collapsed ? y0 + BlueprintSectionHeight : well.yMax;
                    cardTop = well.y + BlueprintWellPad;
                    col = 0;
                    row = 0;
                    prev = group;
                }

                if (collapsed)
                {
                    continue;
                }

                blueprintLayout.Add(new BlueprintLayoutItem
                {
                    Card = n,
                    Group = group,
                    Rect = new Rect(
                        BlueprintWellPad + (col * (cardW + BlueprintCardGap)),
                        cardTop + (row * (cardH + BlueprintCardGap)),
                        cardW, cardH),
                });

                col++;
                if (col >= columns)
                {
                    col = 0;
                    row++;
                }
            }

            return bottom + 2f;
        }

        private Rect BlueprintScreenRect(Rect view, BlueprintLayoutItem item)
        {
            return new Rect(view.x + item.Rect.x, view.y + item.Rect.y - blueprintScroll,
                item.Rect.width, item.Rect.height);
        }

        private static Rect ClipRect(Rect rect, Rect clip)
        {
            float x0 = Mathf.Max(rect.xMin, clip.xMin);
            float y0 = Mathf.Max(rect.yMin, clip.yMin);
            float x1 = Mathf.Min(rect.xMax, clip.xMax);
            float y1 = Mathf.Min(rect.yMax, clip.yMax);
            return new Rect(x0, y0, Mathf.Max(0f, x1 - x0), Mathf.Max(0f, y1 - y0));
        }

        /// <summary>Вкладка папки, выступающая над лотком: «КОРЕНЬ  17».</summary>
        private void DrawBlueprintSection(Rect local, BlueprintLayoutItem item, Rect hit, Vector2 mouse, bool controls)
        {
            bool root = string.IsNullOrEmpty(item.Group);
            bool collapsed = blueprintCollapsed.Contains(item.Group);
            Event e = Event.current;
            bool over = controls && hit.Contains(mouse);

            if (over)
            {
                SetColor(new Color(0f, 0f, 0f, 0.26f));
                GUI.Box(Expand(local, 6f), GUIContent.none, BuilderSkin.Glow);
                SetColor(Color.white);
            }

            GUI.Box(local, GUIContent.none, over ? BuilderSkin.BlueprintTabHover : BuilderSkin.BlueprintSectionTab);
            DrawSolid(new Rect(local.x + 10f, local.y + 1f, local.width - 20f, 1f),
                new Color(1f, 1f, 1f, 0.10f));

            string title = root ? "КОРЕНЬ" : item.Group.ToUpperInvariant();
            Color tone = root ? BuilderSkin.TabLine : BuilderSkin.Highlight;

            SetColor(tone);
            var icon = new Rect(local.x + 14f, local.center.y - 7f, 14f, 14f);
            Matrix4x4 saved = GUI.matrix;
            if (!collapsed)
            {
                GUIUtility.RotateAroundPivot(90f, icon.center);
            }

            GUI.DrawTexture(icon, BuilderSkin.ChevronRight);
            GUI.matrix = saved;
            GUI.Label(new Rect(local.x + 34f, local.y, local.width - 34f, local.height), title, BuilderSkin.NameText);
            SetColor(Color.white);

            GUI.Label(new Rect(local.xMax + 14f, local.y, 120f, local.height),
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

        private void DrawBlueprintCard(Rect card, BlueprintCardView view, bool hovered,
            Rect hitRect, Vector2 hitMouse)
        {
            ShipBlueprint bp = view.Blueprint;
            bool selected = blueprintSelectedId == bp.Id;
            bool auto = bp.Id == BlueprintStore.AutoSaveId;
            Event e = Event.current;
            bool controls = blueprintsOpen && blueprintAnim > 0.35f && Time.frameCount > blueprintIgnoreFrame;

            if (hovered)
            {
                SetColor(new Color(BuilderSkin.Accent.r, BuilderSkin.Accent.g, BuilderSkin.Accent.b, 0.14f));
                GUI.Box(Expand(card, 20f), GUIContent.none, BuilderSkin.Glow);
                SetColor(Color.white);
            }

            GUIStyle style = selected ? BuilderSkin.BlueprintCellSelected
                : hovered ? BuilderSkin.BlueprintCellHover : BuilderSkin.BlueprintCell;
            GUI.Box(card, GUIContent.none, style);

            float photoW = card.width - (BlueprintPhotoInset * 2f);
            float photoH = photoW * BlueprintPhotoAspect;
            var photo = new Rect(card.x + BlueprintPhotoInset, card.y + BlueprintPhotoInset, photoW, photoH);

            Texture picture = null;
            if (hovered && blueprintPreview != null && blueprintPreview.HasShip(view.Key))
            {
                picture = blueprintPreview.LiveTexture;
            }
            else
            {
                picture = Thumbnail(view.Key);
            }

            if (picture != null)
            {
                GUI.DrawTexture(photo, picture, ScaleMode.StretchToFill);
            }
            else
            {
                DrawSolid(photo, new Color(0.018f, 0.021f, 0.026f, 1f));
                GUI.Label(photo, "…", BuilderSkin.MutedCenter);
            }

            DrawOutline(photo, 1f, new Color(1f, 1f, 1f, hovered ? 0.13f : 0.07f));
            DrawSolid(new Rect(photo.x, photo.yMax - 1f, photo.width, 1f), new Color(0f, 0f, 0f, 0.55f));

            if (selected)
            {
                DrawOutline(card, 2f, auto ? BuilderSkin.Highlight : BuilderSkin.Accent);
                DrawSolid(new Rect(card.x + 1f, card.y + 1f, 22f, 3f),
                    auto ? BuilderSkin.Highlight : BuilderSkin.Accent);
            }

            // Название по центру жирным (автосохранение — приглушённо), под ним мелкая сводка.
            float textX = card.x + BlueprintPhotoInset + 2f;
            float textW = card.width - ((BlueprintPhotoInset + 2f) * 2f);
            float nameY = photo.yMax + 4f;
            GUIStyle nameStyle = auto ? BuilderSkin.MutedCenter : BuilderSkin.NameTextCenter;
            GUI.Label(new Rect(textX, nameY, textW, BlueprintNameHeight),
                FitText(nameStyle, bp.DisplayName, textW), nameStyle);

            string stats = bp.PartCount + " дет. · " + FormatMass(bp.MassKg) + " · "
                + bp.HeightM.ToString("F1") + " м";
            GUI.Label(new Rect(textX, nameY + BlueprintNameHeight - 2f, textW, BlueprintStatHeight),
                stats, BuilderSkin.TinyCenter);

            if (controls && e.type == EventType.MouseDown && e.button == 0 && hitRect.Contains(hitMouse))
            {
                GUI.FocusControl(null);
                blueprintNameFocused = false;
                blueprintSearchFocused = false;
                blueprintSelectedId = bp.Id;
                blueprintDeleteArmed = false;
                if (auto)
                {
                    blueprintSaveTarget = null;
                    blueprintName = NextBlueprintName();
                }
                else
                {
                    blueprintSaveTarget = bp;
                    blueprintName = BlueprintFullName(bp);
                }

                if (e.clickCount >= 2)
                {
                    LoadSelectedBlueprint();
                }

                e.Use();
            }
        }

        private void DrawBlueprintFooter(Rect win, float pad, float footerTop)
        {
            DrawSolid(new Rect(win.x + pad, footerTop - 10f, win.width - (pad * 2f), 1f),
                new Color(1f, 1f, 1f, 0.075f));

            bool controls = blueprintsOpen && blueprintAnim > 0.35f && Time.frameCount > blueprintIgnoreFrame;
            bool hasDraft = Builder != null && Builder.Parts.Count > 0;

            if (blueprintReleaseNameFocus)
            {
                GUI.FocusControl(null);
                blueprintReleaseNameFocus = false;
            }

            // Строка состояния — над кнопками.
            string status;
            Color color;
            if (!string.IsNullOrEmpty(blueprintToast) && Time.unscaledTime < blueprintToastUntil)
            {
                status = blueprintToast;
                color = blueprintToastBad ? BuilderSkin.DangerText : BuilderSkin.Good;
            }
            else
            {
                status = "Клик — выбрать · двойной клик — загрузить · «Папка/Название» — сохранить в папку · B / Esc — закрыть";
                color = BuilderSkin.TextMuted;
            }

            var statusRect = new Rect(win.x + pad, footerTop + 2f, win.width - (pad * 2f), 22f);
            DrawSolid(new Rect(statusRect.x, statusRect.y + 8f, 5f, 5f), color);
            GUI.Label(new Rect(statusRect.x + 11f, statusRect.y, statusRect.width - 11f, statusRect.height),
                status, BuilderSkin.Tiny);

            float by = footerTop + 36f;
            const float bh = 46f;

            // Одна строка на любой ширине: на узком окне фиксированные кнопки
            // съели бы поле названия, поэтому левая и правая группы ужимаются.
            float scale = Mathf.Clamp(win.width / 1600f, 0.72f, 1f);
            float restoreW = 190f * scale;
            float closeW = 150f * scale;
            float deleteW = 150f * scale;
            float loadW = 170f * scale;
            float saveW = 190f * scale;

            // Слева: ВОССТАНОВИТЬ — загружает автосохранение.
            var restoreRect = new Rect(win.x + pad, by, restoreW, bh);
            bool canRestore = blueprintAutoSave != null && blueprintAutoSave.PartCount > 0
                && Builder != null && Builder.CanApplyBlueprint;
            if (BlueprintButton(restoreRect, "ВОССТАНОВИТЬ", BuilderSkin.Tab, BuilderSkin.TabHover,
                    BuilderSkin.TabText, controls && canRestore))
            {
                blueprintSelectedId = BlueprintStore.AutoSaveId;
                LoadSelectedBlueprint();
            }

            // Справа: ЗАГРУЗИТЬ · УДАЛИТЬ · ЗАКРЫТЬ.
            var closeRect = new Rect(win.xMax - pad - closeW, by, closeW, bh);
            var deleteRect = new Rect(closeRect.x - 8f - deleteW, by, deleteW, bh);
            var loadRect = new Rect(deleteRect.x - 8f - loadW, by, loadW, bh);

            // По центру: название + СОХРАНИТЬ.
            float nameX = restoreRect.xMax + 16f;
            float nameW = Mathf.Clamp(loadRect.x - 16f - saveW - 8f - nameX, 140f, 380f);
            var nameRect = new Rect(nameX, by, nameW, bh);
            GUI.Box(nameRect, GUIContent.none, BuilderSkin.SearchBox);
            GUI.SetNextControlName(BlueprintNameControl);
            string typed = GUI.TextField(nameRect, blueprintName, 48, BuilderSkin.SearchField);
            bool nameFocused = GUI.GetNameOfFocusedControl() == BlueprintNameControl;
            blueprintNameFocused = blueprintsOpen && nameFocused;
            if (typed != blueprintName)
            {
                blueprintName = typed;
                blueprintSaveTarget = null;
                blueprintDeleteArmed = false;
            }

            if (string.IsNullOrEmpty(blueprintName) && !nameFocused)
            {
                GUI.Label(new Rect(nameRect.x + 14f, nameRect.y, nameRect.width - 20f, nameRect.height),
                    "Папка/Название чертежа", BuilderSkin.SearchPlaceholder);
            }

            var saveRect = new Rect(nameRect.xMax + 8f, by, saveW, bh);
            string saveLabel = blueprintSaveTarget != null
                ? "СОХРАНИТЬ"
                : (saveW < 170f ? "СОХРАНИТЬ\nКОПИЮ" : "СОХРАНИТЬ КОПИЮ");
            if (BlueprintButton(saveRect, saveLabel, BuilderSkin.Primary, BuilderSkin.PrimaryHover,
                    BuilderSkin.ButtonText, controls && hasDraft))
            {
                SaveCurrentBlueprint();
            }

            bool canLoad = SelectedBlueprint() != null && Builder != null && Builder.CanApplyBlueprint;
            if (BlueprintButton(loadRect, "ЗАГРУЗИТЬ", BuilderSkin.Primary, BuilderSkin.PrimaryHover,
                    BuilderSkin.ButtonText, controls && canLoad))
            {
                LoadSelectedBlueprint();
            }

            bool canDelete = SelectedBlueprint() != null && blueprintSelectedId != BlueprintStore.AutoSaveId;
            bool armed = blueprintDeleteArmed && Time.unscaledTime < blueprintDeleteArmedUntil;
            string deleteLabel = armed ? "ТОЧНО?" : "УДАЛИТЬ";
            if (BlueprintButton(deleteRect, deleteLabel,
                    armed ? BuilderSkin.DangerHover : (canDelete ? BuilderSkin.Tab : BuilderSkin.StepDisabled),
                    BuilderSkin.DangerHover,
                    armed || canDelete ? BuilderSkin.DangerButtonText : BuilderSkin.MutedCenter,
                    controls && canDelete))
            {
                if (!armed)
                {
                    blueprintDeleteArmed = true;
                    blueprintDeleteArmedUntil = Time.unscaledTime + 3f;
                }
                else
                {
                    DeleteSelectedBlueprint();
                }
            }

            if (BlueprintButton(closeRect, "ЗАКРЫТЬ", BuilderSkin.Tab, BuilderSkin.TabHover,
                    BuilderSkin.TabText, controls))
            {
                SetBlueprintsOpen(false);
            }
        }

        private void DrawBlueprintEmpty(Rect view)
        {
            bool nothingSaved = blueprints.Count == 0 && blueprintAutoSave == null;
            var box = new Rect(view.center.x - 210f, view.center.y - 74f, 420f, 148f);
            DrawOutline(box, 1f, new Color(1f, 1f, 1f, 0.07f));
            DrawCornerTicks(box, BuilderSkin.Accent, 14f);

            string title = nothingSaved ? "ПОКА ПУСТО" : "НИЧЕГО НЕ НАЙДЕНО";
            GUI.Label(new Rect(box.x, box.y + 34f, box.width, 24f), title, BuilderSkin.NameTextCenter);
            if (nothingSaved)
            {
                GUI.Label(new Rect(box.x + 30f, box.y + 64f, box.width - 60f, 22f),
                    "Постройте ракету и сохраните её —", BuilderSkin.MutedCenter);
                GUI.Label(new Rect(box.x + 30f, box.y + 86f, box.width - 60f, 22f),
                    "она появится здесь как чертёж.", BuilderSkin.MutedCenter);
            }
            else
            {
                GUI.Label(new Rect(box.x + 30f, box.y + 70f, box.width - 60f, 22f),
                    "Измените запрос или сохраните текущую сборку.", BuilderSkin.MutedCenter);
            }
        }

        private void DrawBlueprintScrollbar(Rect panel, float viewHeight, float content)
        {
            if (content <= viewHeight + 0.5f)
            {
                return;
            }

            var track = new Rect(panel.xMax - 14f, panel.y + 8f, 4f, panel.height - 16f);
            DrawSolid(track, new Color(1f, 1f, 1f, 0.06f));
            float maxScroll = Mathf.Max(0.001f, content - viewHeight);
            float thumbH = Mathf.Max(36f, track.height * (viewHeight / content));
            float t = Mathf.Clamp01(blueprintScroll / maxScroll);
            DrawSolid(new Rect(track.x, Mathf.Lerp(track.y, track.yMax - thumbH, t), track.width, thumbH),
                new Color(1f, 1f, 1f, 0.30f));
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
            if (bp == null || bp.Id == BlueprintStore.AutoSaveId)
            {
                return;
            }

            if (!BlueprintStore.Delete(bp.Id))
            {
                ShowBlueprintToast("Не удалось удалить файл", true);
                return;
            }

            blueprints.RemoveAll(x => x.Id == bp.Id);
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

        private bool BlueprintButton(Rect rect, string text, GUIStyle normal, GUIStyle hover,
            GUIStyle textStyle, bool enabled)
        {
            Event e = Event.current;
            bool inside = rect.Contains(e.mousePosition);
            bool active = enabled && blueprintsOpen && blueprintAnim > 0.35f && Time.frameCount > blueprintIgnoreFrame;
            if (!enabled)
            {
                GUI.Box(rect, GUIContent.none, BuilderSkin.StepDisabled);
                GUI.Label(rect, text, BuilderSkin.MutedCenter);
                return false;
            }

            GUI.Box(rect, GUIContent.none, active && inside ? hover : normal);
            GUI.Label(rect, text, textStyle);
            if (active && e.type == EventType.MouseDown && e.button == 0 && inside)
            {
                e.Use();
                return true;
            }

            return false;
        }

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

            // Корень: автосохранение первым, затем чертежи без папки.
            if (blueprintAutoSave != null && blueprintAutoSave.PartCount > 0 && MatchesBlueprint(blueprintAutoSave, query))
            {
                AddBlueprintCard(blueprintAutoSave, string.Empty);
            }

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

            // Очередь миниатюр пересобирается каждый кадр: удаление/переименование не оставит «мёртвых» задач.
            blueprintThumbQueue.Clear();
            for (int i = 0; i < blueprintCards.Count; i++)
            {
                BlueprintCardView card = blueprintCards[i];
                if (!blueprintThumbnails.ContainsKey(card.Key))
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
                || (!string.IsNullOrEmpty(bp.Folder) && bp.Folder.ToLowerInvariant().Contains(query));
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

            if (blueprintAutoSave != null && blueprintAutoSave.Id == id)
            {
                return blueprintAutoSave;
            }

            for (int i = 0; i < blueprints.Count; i++)
            {
                if (blueprints[i].Id == id)
                {
                    return blueprints[i];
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
            int count = blueprints.Count;
            if (blueprintAutoSave != null && blueprintAutoSave.PartCount > 0)
            {
                count++;
            }

            return count;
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
            if (blueprintAutoSave != null && string.Equals(blueprintAutoSave.DisplayName, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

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
