# Navigation tablet — the instrument face

The tablet is the one screen the player reads while flying, so it is built like a
flight instrument: a graphite plate, hairline rules, raised keys, inset wells, a fixed
procedure spine, and colour that only ever carries state. It is deliberately not a
dashboard of rounded cards.

## Layout rule: a full-bleed map and floating windows

The stage (top bar / map / line-length bar) never changes, and the map keeps the full
width — there is no dock column eating into it. Tools are floating windows over the map
well, opened from the rail on the map's right edge:

```
top bar
┌──────────────────────────────────────────────────────────────┐
│ map HUD          [ window ]   [ window ]              rail   │
│        draggable, resizable plates over the live map         │
└──────────────────────────────────────────────────────────────┘
line-length bar
```

A rail key **toggles** its window: it does not swap one page for another. Every window can
be open at once; the one you touched comes to the front, and each remembers its last
position and size across closing and reopening. Windows can be moved anywhere over the
map well — but **never over the top bar or the line-length bar**: `.windows` (the host) is
inset to the map well in USS (`top: 40px; bottom: 46px`), so the clocks and the
forecast / history sliders stay readable and usable and no window leaves a stub of them
peeking out beside it. The inset stays in step with the chrome: `.topbar` is 34 px plus
the 6 px map margin, and `.trailbar` is 30 px plus 8 px margin and the 8 px stage padding.
Windows are resized from any edge or corner (the bottom-right grip marks the corner). The
rail stays on top of the windows, so the keys are always reachable.

**Compact density.** The panel reference is **1280×720** (matched by width) and the
NAV//CONSOLE sheet keeps the controls dense: top bar 34 px, trail bar 30 px, rail 36 px
wide with 30 px keys and 14 px glyphs, window title bar 30 px, keys 20–22 px, fields
18 px, planner rows 20 px, body type 10–10.5 px and captions 9 px. A 1250–1920 px window
now renders the layout at a sane desktop scale instead of magnifying the old 1024×576
reference by 1.2–1.9×.

**Maximize.** Every title bar has a maximize key on the right (a square; two squares while
maximized, `NavWinGlyph`), and a double click on the title bar does the same. A maximized
window fills the whole map well left of the rail with an 8 px gap and restores to its
remembered size and position. `NavTabletView.SetMaximized(tab, on)` is the same switch for
code and the preview rig. The resize band skips the key, so the corner never steals it.

The map keeps updating behind the windows. While the planner window is open its n-body
refinement gets priority and `NavTabletStation` throttles the map rebuild instead of
stopping it (`view.PlannerOpen` → interval ≥ 0.75 s, forced edits still rebuild at once).
The planner closes only when its own window is closed (or the rail key is pressed again):
opening the plan window next to it no longer hides it, and `PlannerView.Committed` simply
brings the plan window forward.

The default plates are compact except the planner: bodies 350×330, plan 390×380,
route 700×540 UI, with a 280×280 UI minimum (each window may declare a larger one:
the planner's is 560×360 and the route's is 430×400). The planner is the one window
the player works in, so it opens big — 940×500 UI, clamped to the map well on a short
screen (437 tall at 16:9) — and is meant to be maximized for a long session.

### The planner window

Three zones side by side, each scrolling on its own, with one command bar pinned below
them (a window narrower than ~760 UI stacks the zones into one column instead):

```
┌ settings 188 ──┬ map / routes (flex) ─────────────┬ result 232 ─────┐
│ mode           │                                  │ found windows   │
│ route (+order, │ ΔV map / route list              │ found routes    │
│  time limit)   │   colour = cost, bright = cheap  │ selected window │
│ departure      │   numbered windows, crosshair    │  hero ΔV, budget│
│ arrival        │   hover readout, legend          │  details, flags │
│                │                                  │ maneuver plan   │
├────────────────┴──────────────────────────────────┴─────────────────┤
│ status                          [ Find routes ] → [ Add to plan ]  [ Remove ] │
└──────────────────────────────────────────────────────────────────────┘
```

**Two keys, «В план» always present.** The command bar holds «Найти маршруты» and
«В план» (plus «Убрать» only while the maneuver plan holds planner impulses):

* **«Найти маршруты»** («Найти окна» in transfer mode) runs the Lambert / grid search,
  selects the best candidate and fills the list / map. It carries the primary highlight
  until candidates exist.
* **«В план»** is in the bar from the start. While no candidate is selected (fresh
  window, after any setting change, after an empty search) it is grey and locked
  (`.planner-btn--locked`); hovering it shows the tablet-owned tip «Сначала нужно найти
  маршруты…» (or «…окна»). Selecting a row, a map marker or a map point unlocks it and
  gives it the primary highlight.
* Pressing **«В план»** commits a ready draft immediately; when the selected candidate
  has no n-body draft yet, the same click starts the draft and commits it automatically
  when the refinement finishes (the heavy step stays a deliberate click, never triggered
  by changing a row). While busy the key becomes **«Отменить поиск»** / **«Отменить
  расчёт»** (danger) so the run can be interrupted; the plan section shows the progress.
* **«Убрать»** is shown only while the maneuver plan actually holds planner impulses.

The list hint and the plan section both point at «В план»; a dim hint under the list says
the click will calculate the impulses and add them to the flight plan.

**Gravity-assist routes.** In «Грав. манёвр» the single «Через» dropdown is replaced by
the ordered route chain: read-only **«Старт: текущая позиция · <тело>»** (the ship's actual
state) at the top, then one row per flyby separated by **«↓»** arrows, a **«+»** key that
inserts another flyby dropdown, and the arrival planet **«Куда»** dropdown at the very
bottom. Every flyby is a dropdown of any body with the same parent except the target
(including the start body; repeats allowed; up to 4) with a **«−»** key next to it that
removes that stop; arrows always show the current order. The switch «Лучший порядок
обхода» (default on — the engine tries all unique orders of the selected bodies) sits
below the chain, and right under it the route card shows the switch **«Ограничить
время»** with its `сут` field (only in this mode): off (default) finds the cheapest ΔV
path ignoring flight time; on restricts the result to
`arrival − departure ≤ max days`. The command-bar search key reads «Найти маршруты», the
centre list is titled «Найденные маршруты» with columns `№ / Отлёт / Прилёт / Через /
ΔV, м/с`, the right column is «Выбранный маршрут» and lists every flyby (date, altitude,
turn needed/available, v∞ in/out, periapsis impulse, pass side) plus the flight time
(and the limit when enabled). The route window shows all intermediate bodies and each
flyby node with its own periapsis altitude (`NavRouteModel.ViaBodies`,
`PlanDraft.FlybyPeriapsisRadii`).

**Checkbox hover help.** Hovering the text or switch of any planner checkbox
(«Остаться у тела (мин. ΔV)», «Лучший порядок обхода», «Ограничить время») shows a
tablet-owned tip plate (`.planner-tip`) explaining what the option does when on and off.
It is a Label inside `PlannerView` positioned next to the hovered row (above it near the
bottom edge), not the runtime tooltip popup: the runtime tooltip is outside the tablet
tree, cannot be styled from the console sheet and is not attached to the ignored label.

What the design is based on (master–detail, as in mission-planning tools and the KSP
community's porkchop-plot tools):

* The **map is the interface**, not a decoration: hovering shows the exact ΔV, departure
  date and flight time under the pointer in the head of the zone; a click selects the nearest
  window. The selected window gets a crosshair on the plot (`NavHeatOverlay`, Painter2D),
  numbered markers match the numbers in the table, and the axes are labelled in dates
  and days, not left to a legend.
* **Colour carries cost only**: bright = cheap, dark = expensive; cells above the ship's ΔV
  budget are muted rather than hatched (a hatch is noise at this size) and the legend says so.
* The result column leads with the answer: a large ΔV figure, a budget bar, and a plain
  sentence ("Запас … останется …" / "Не хватает …"), then the key–value details, then the
  impulses of the built plan. Secondary text is `--tx3` (6:1 contrast on the plate).
* Text is 10–11 px (UI units) for data and 9–9.5 px for captions; table rows are 20 px;
  every control has a text label — no icon-only buttons. These compact sizes pair with
  the 1280×720 panel reference (before 2026-12-17 the reference was 1024×576 and the
  same values were 12–13 px with 26 px rows).

### The route window

The route window is the mission diagram, not another table: a top-down system sheet, the
flight path split into flown and ahead, numbered burn points and a whole-flight time
scrubber. Click a burn point (or a scrubber tick) to see its date, ΔV, frame, burn
duration and the speed before/after the impulse; the scrubber moves the craft and every
body to the selected day. It works for a direct transfer and for a gravity assist (the
flyby point is one of the numbered nodes). The plot zooms with the wheel, pans with a
drag and resets on a double click, like the live map.

The path is sampled from the planner's draft with the planner's own n-body propagator, so a
gravity assist is the actual curved departure from the flyby body; a two-body arc around the
common parent is only the fallback when no propagator is supplied. The model is rebuilt only
while the window is visible and only when the planner's solution changes (about 250 ms for a
900-day route, once), never per frame. The full data flow, the slider semantics and the
preview recipe are in **[`Docs/NavRoute.md`](NavRoute.md)**.

### The tab rail

The tabs are a **vertical rail on the map's right edge**, floating over the map where the
thumb of a hand holding the tablet would reach them. The compact console rail is 36 px
wide (30 px keys, 3 px inset), dark like the map well. A key is a 30×30 raised terminal
key; its glyph is a 14 px line icon drawn in a 24-unit box with a 1.75-unit stroke. Solid
ink is reserved for the one element that carries the meaning: the burn node on the route,
the best window in the plot.

The four glyphs say what the window is, not what the widget is:

| tab | glyph | why |
| --- | --- | --- |
| Тела | globe | the window is a list of bodies; the centre/frame buttons sit beside each body |
| План полёта | route with a filled node | a path and one burn node; the plan is a sequence of burns |
| Маршрут | orbit ring with a body and a transfer node | a path through the system, not a list of burns |
| Планировщик | 3×3 window field with the best cell lit | the window's own porkchop plot, not a calendar or a magnifier |

**Every open window's key takes the ice glyph**, so the rail reads as a list of open
windows rather than a radio group. The plan count is a 13×12 px counter badge (8.5 px
type) on its key — it stays visible when the plan window is closed.

**An icon alone is ambiguous, so the window names itself.** The title bar carries the title
and a one-line subject. There is no cross: a rail key is the open/close control. The rail
also shows the same name in `.rail-tip` on hover/focus; it is a tablet-owned Label, not the
runtime tooltip, because the runtime tooltip is a theme popup outside the tablet tree and
cannot be styled from `NavTablet.uss`.

Adding a window is deliberately a small operation: add the `NavTab` member and a `TabDef`
to `NavTabletView.Tabs` (with its width and height), add `#tab-<slug>` and
`#win-<slug>` to `NavTablet.uxml` (title bar, `#page-<slug>` content, `NavResizeGrip`), and
the binding by name picks it up. There is no three-element array to grow and no switch to
edit; only a genuinely new glyph adds a case to `NavTabIcon`.

The icons are `NavTabIcon` (Painter2D), not imported assets: they inherit the key's USS
`color` and repaint on hover/press/active, so the state is one class on the parent key,
not a second icon set. The 30 px compact keys are a mouse/gamepad target; the rail still
works with a gamepad focus ring.

`NavTab.Planner` exists only after `AttachPlanner`; the tab is disabled until then.
`PlannerView.Committed` opens the plan window so the player sees what "В план" did.

## Pointer feedback

The tablet owns the OS cursor while it is open. USS cursor keywords are Editor-only, so
`NavCursor` generates 32×32 white silhouettes with a black outline and sets them with
`UnityEngine.Cursor.SetCursor(..., CursorMode.ForceSoftware)`:

| under the pointer | cursor |
| --- | --- |
| buttons, rail keys, chips, switches, dropdowns, planner heat plot | hand |
| text fields | I-beam |
| faders | horizontal resize |
| scrollbars | vertical resize |
| window title bar | four-way move |
| window edge / corner | horizontal, vertical or diagonal resize |

The resize band is 6 px; the visible corner grip is 12 px (a 13 px corner target). Dragging and resizing
re-apply the cursor on every pointer move, and `NavTabletStation` restores the game cursor
when the overlay closes. The map/planet deliberately keeps the **normal arrow**: rotating
it is direct manipulation, not a control that needs its own cursor.

## Materials and instruments

The plate has **one light from above**. That is the whole material rule:

* **Keys** are raised: a 1 px catch light on the top border, a dark bottom border, and
  `translate: 0 1px` while pressed (`.btn`, `.side-toggle`, `.hud-reset`).
* **Fields** are inset wells: dark top/left borders, a lighter bottom border, and a
  cyan border on focus (`.tf`, `.dd`).
* **The map is a clean recessed well**: dark top/left, catch light bottom/right, and
  a procedural **star field** behind the orbital view (dense faint dust stars, sparser
  mid stars with a small bloom, and a few bright ones with a short four-point glint —
  drawn into the map bitmap). The stars live on a unit sky sphere in the reference
  frame and are projected through the current turntable camera on every draw, so the
  sky pans, tilts and rolls with azimuth/elevation instead of sticking to the screen.
  Nothing else is painted over the map — no polar graticule, no centre reticle, no edge
  ticks, no corner marks, no CRT scanlines and no persistent control hints. The old
  `NavPlotGrid`, `NavTiltGauge` dial and `NavConsoleSkin` scan/hint layers are gone from
  the scene: the top-right HUD keeps only the text "Вверх / Наклон N°" (`ShowTilt = false`
  hides the tilt line on the surface) and the reset key. `TiltDegrees` stays the class's
  property name because a property called `Angle` shadows `UnityEngine.UIElements.Angle`
  and breaks `Angle.Degrees` inside the class (paid for once).
* **The plan and planner windows have a procedures spine**: each section has a 1 px left
  border and a 22 px numbered node that cuts the spine, so a list of burns reads like a
  flight-procedure card, not a stack of boxes. Cards touch (`margin-bottom: 0`) and the
  spine is continuous; the numbered node is the only break.
* **The title is marked**: a 2 × 26 px ice bar on `.app-title`, and a 2 × 16 px version in
  every window title bar (`.win-mark`), the same accent as the open window's rail key.
* **A window is a plate, not a card**: 2 px corners, a 1 px `--line-hi` border, a 30 px
  title bar with a six-dot drag grip (`NavWindowGrip`, Painter2D) and a resize grip in the
  bottom-right corner (`NavResizeGrip`). The console skin hides the grip and squares the
  title-bar key. The focused window takes the ice border and mark; background windows stay
  graphite. Dragging is title-bar only and resizing is the outer ~6 px of every
  edge/corner, so scrollbars, fields and buttons inside the body keep their normal gestures.
  Windows are clamped to the map well; the rail stays above them.

Corners are square on the plate and rounded on the controls: panels 0–2 px, fields and
small keys 4 px, standard keys 5 px, the primary key 7 px, the popup 8 px. The fader is
a 9×14 px capsule on a 3 px rail; the scrollbar is a 7 px capsule. No full pills and no
floating cards: the controls are soft, the instrument stays precise. See the shape scale
below for why.

## Shape scale (research-backed)

The radius is not a single global value because the roles are not the same. The chosen
scale is deliberately small — friendly enough to read as touchable, but not pill-shaped:

| element | radius | why |
| --- | --- | --- |
| panels, floating windows, cards, map | 0–2 px | dense data and the plate stay precise; rounded panels read as web cards |
| switch | 3 px | a rounded square still reads as a switch, not a radio button |
| fields, small icon keys | 4 px | the desktop control convention; fields read semibold, 11 px |
| standard keys, table buttons | 5 px | friendly, still stackable; full pills look like tags in a table |
| primary key ("Добавить манёвр", "Найти окна") | 7 px | the CTA may be softer; it is alone in its row |
| numbered step / maneuver node | 5 px | a raised 22 px key on the procedures spine; number 01–05 in 12 px SemiBold, centred |
| dropdown popup | 8 px | a flyout, per Windows 11's 8 px transient layer |
| fader grip | capsule 9×14 on a 13×18 collar | a mac-like lozenge is easier to grab than a rectangle; the dark collar separates it from the rail |
| scrollbar | 7 px capsule | bar-shaped controls round at the ends, not the corners |

What the research says:

* **Rounded reads friendly, sharp reads precise.** Rounded CTA buttons measured 17–55 %
  higher click-through in Biswas, Abell & Chacko; sharp corners keep dense tables and
  grids tiling cleanly. That is why the keys are rounded and the panels are not.
* **Microsoft Windows 11 geometry:** 4 px for in-page controls (buttons, text boxes,
  combo boxes, sliders, progress bars), 8 px for flyouts/dialogs, and 0 px where edges
  meet. Our 4/5/7/8 follows the same three-level logic at the tablet's scale.
* **Material 3 shape scale:** 4 / 8 / 12 / 16 / 20 dp tokens; full-round is the default
  for mobile buttons, while the square variant uses 12–16 dp. A cockpit is a dense
  desktop surface, so the square family is the right reference.
* **Apple HIG:** capsule or circular buttons are preferred for standalone actions; the
  macOS slider thumb is a narrow lozenge, not a circle. Our fader follows that
  proportion, and the numeric field beside it gives the precision a slider cannot.
* **NN/g sliders:** a slider is an imprecise control; pair it with a text field, keep the
  value visible, and give the thumb a generous target. The whole 20 px track is the hit
  area; the grip is 13×18 including its collar.
* **Why not full pills:** they look like tags/filter chips and collapse the distinction
  between a key and a readout. They also break down when stacked in the frames table.
  At the tablet's 1.25× preview scale, 5 px is ~6 px on screen; at 1080p it is ~9 px,
  inside the desktop 4–8 px family once the panel's larger type is accounted for.

USS can only draw circular corner arcs (no superellipse/squircle), but at 4–8 px the
difference is not visible. The fader's capsule is drawn with Painter2D in
`RateSliderElement`; the scrollbar capsule is set in `NavUi.StyleScroller`.

Numbers: Noto Sans digits are already tabular (every digit advance is 572 units), so
the readouts align without a second font. The node numbers are `01`–`05` at 12 px
SemiBold in white; a single `1` at 10 px in the old node looked like a stray glyph in
an empty box. The numerical fields are 11 px SemiBold for the same reason — regular
weight at 11 px read like placeholder text.

**Rounded controls use a uniform 1 px border.** UI Toolkit's per-side border colors
(`border-top-color`/`border-bottom-color`) do not follow `border-radius`: the dark
bottom border is painted as a straight slice across the rounded bottom, which is the
"снизу срезало" picture on the inactive table keys. The active keys already used a
uniform cyan border and looked correct. Depth now comes from the fill and the pressed
translation, not from a dark bottom edge.

Sources used for the scale:

* [Windows 11 geometry](https://learn.microsoft.com/en-us/windows/apps/design/signature-experiences/geometry) — 4 px in-page controls, 8 px flyouts.
* [Material 3 shape scale](https://m3.material.io/styles/shape/corner-radius-scale) and [slider specs](https://m3.material.io/components/sliders/specs).
* [Apple HIG buttons](https://developer.apple.com/design/human-interface-guidelines/buttons) and [sliders](https://developer.apple.com/design/human-interface-guidelines/sliders) — capsule CTAs, macOS lozenge thumb.
* [NN/g slider rules](https://www.nngroup.com/articles/gui-slider-controls/) — sliders are imprecise; pair with a text field and a generous target.
* [Rounded CTA research](https://cieden.com/book/sub-atomic/shapes/rounded-buttons-and-usability) (Biswas, Abell & Chacko) and [rounded vs sharp corners](https://uxpickle.com/how-do-rounded-corners-affect-usability/).

## Colour

Neutral graphite chrome, bone-white type, one ice-cyan interactive accent:

| role | value |
| --- | --- |
| map canvas | `#05070A` |
| window / plates | `#0C1016` |
| raised key / field | `#141A22` / `#070A0E` |
| hairlines | `#1E252F` / `#323C49` |
| primary text | `#ECEFF3` |
| interactive accent | `#67C7DC` |
| history | `#7C93A6` |
| planned path | `#D987B0` |
| thrust | `#DD8A45` |
| caution | `#E3B45E` |
| error | `#DE6B60` |

The same values are in `Scripts/Tablet/Nav/NavTheme.cs` for the bitmap map and in
`NavTablet.uss` (`--ink-*`, `--ac`, `--line`, …). Labels are sentence case; only real
acronyms (`ИСК`, `ΔV`) stay upper case.

## Type: Noto Sans

The tablet uses the game face, Noto Sans, for **all UI Toolkit text**:

* `NavTablet.uss` sets `-unity-font` on `.dev` (labels inherit) and on the classes that
  need the semibold face (`app-title`, `chip-v`, `val`, `win-title`, `mc-title`, `stat-val`,
  `planner-*`, primary buttons, the open tab).
* `UnityDefaultRuntimeTheme.tss` sets `.unity-text-element` to Noto and styles the
  dropdown popup, which is created on the panel root **outside** the tablet tree — the
  tablet stylesheet cannot reach it. Its first line must be
  `@import url("unity-theme://default");`.
* Fonts are referenced as `project://database/Assets/_Project/Resources/Fonts/…ttf`.
  The stylesheet importer turns those into asset references, so a player build keeps
  the face. The fonts also live in `Resources/Fonts`, so they are always shipped.
* **Do not** add a broad `.dev .unity-text-element { -unity-font: … }` rule: its
  specificity (two classes) beats `.btn-primary` / `.tab--on` (one class) and silently
  turns every semibold control back to regular. The theme already covers the default
  face; class rules only switch the weight.

The map bitmap keeps its own pixel font: it is rasterized at map resolution by
`PixelCanvas` and is intentionally not vector text. The HUD is vector Noto.

## HUD is vector, not bitmap

`NavMapRenderer` no longer paints the overlay legend/status into the texture. It fills
`NavMapRenderer.Hud` (a `NavHud`) and `NavTabletStation` passes it to
`NavTabletView.SetHud`; the view lays it out in four reserved map corners. So the HUD is
crisp at any panel scale and can never be painted under another panel. The **preview**
monitor (the physical screen in the capsule) still uses `DrawPreviewChrome/Footer` on
the bitmap — that path is separate and unaffected.

## Eight traps that were paid for

* **USS cursor keywords are Editor-only.** `cursor: resize-horizontal` works in the UI
  Builder but does nothing in a player build (Unity documents this restriction). The
  runtime tablet generates textures in `NavCursor` and calls
  `UnityEngine.Cursor.SetCursor(..., CursorMode.ForceSoftware)`. Keep the software mode:
  hardware cursors from runtime-created textures are not guaranteed on every platform.
* **Do not clip the window plate with `overflow: hidden`.** In Unity 6000.6.0f1 the clip
  made each window paint as an opaque white quad — children included — while
  `resolvedStyle.backgroundColor` still reported the dark plate. The page's ScrollViews
  already clip their own content, so the plate itself needs no clip.
* **A floating window needs four separate guards.** The workspace host is
  `picking-mode="Ignore"` (its children still pick), so an empty pixel over the map or the
  top bar still reaches the stage. Dragging is title-bar only and uses pointer capture;
  positions and sizes are clamped to the map well and re-clamped on
  `GeometryChangedEvent`, otherwise a remembered spot on another aspect is off the tablet.
  The rail is the last sibling of the workspace, so it stays above every window.
* **Resize belongs to the window root, not to a handle.** The bottom-right
  `NavResizeGrip` is decorative (`picking-mode="Ignore"`): if it were the hit target, only
  that corner would resize and a handle over a scrollbar would eat the scrollbar. The real
  hit band is the outer ~7 px of every edge/corner, intercepted on the window root at
  `TrickleDown` before the child sees the pointer. The preferred size is committed on
  pointer up, so `FitWindowToHost` can shrink it on a short screen and restore it later.
* **The scroller's arrow buttons are not `Button`s.** In Unity 6 they are
  `RepeatButton`s with the classes `unity-scroller__low-button` /
  `unity-scroller__high-button`. A `Q<Button>` finds nothing and the white theme arrows
  stay on screen. Query them as `VisualElement` by class, then set `display: none`,
  flat background and a transparent colour; the `Scroller` can restore `display` on a
  later layout, so the colour/background must also be neutral.
* **A Label whose height equals the font line height clips the lower half of the
  glyphs.** This is what cut the map hint in half (the em dashes vanished because they
  sit on the cut line). Give small one-line hints an explicit height and a little
  bottom padding.
* **A property named `Angle` shadows the `Angle` struct.** `NavTiltGauge` exposes
  `TiltDegrees`; inside the class `Angle.Degrees(...)` must resolve to the UI Toolkit
  type, not the property.
* **Per-side borders and `border-radius` don't mix.** A dark
  `border-bottom-color` on a rounded key is drawn as a straight line across the
  rounded bottom — the bottom looks sliced off. Use a uniform `border-color` on every
  rounded control; carry depth with the fill and the 1 px pressed translation.

## How to check the screen

`AgentScripts/NavPreviewRig.cs` (outside `Assets`, so it never triggers a domain
reload) builds a `UIDocument` from the real `Resources/NavTablet` assets in play mode,
renders it into a 1280×720 `RenderTexture` and saves PNGs. The RT is the point: the
game's IMGUI HUD (build hints, inventory, debug counts) draws **over** a screen capture
and makes the tablet look broken.

```powershell
$u = "C:\Users\xleb4ikk\AppData\Local\Unity\bin\unity.exe"
& $u cmd editor_play
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.Build
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootPlan
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootFrames
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootPlanner
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootPlannerFlybyEmpty
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootPlannerFound
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootPlannerMax
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootPlannerPlan
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootPlannerFlyby
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootPlannerFlybyNormal
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootPlannerFlybyLimit
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootPlannerFlybyTwo
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootPlannerBottom
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.PrepareOrbit
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootRouteEmpty
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootRoute
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootRouteFlyby
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootWindows
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootSideHidden
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootDropdown
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootRailTip
& $u cmd editor_stop
```

The PNGs land in `AgentScripts/out/`. `Status()` prints the resolved font
(`unityFont=NotoSans-SemiBold`), the reference layout (1280×720, map 1262×632 at the
preview target, windows host = the map well, 1280×634, rail 36) and the last focused window.
`ShootPlannerFound/Max/Plan` run a real search to the first "Mars" (or the first other body),
select the best window and, for `Plan`, wait for the n-body refinement (≤ 20 s); the file
name and the planner status are returned. The rig's map renderer is
1253×564 to match the full-width map view at 1.25×; the station itself computes the
texture size in `EnsureOverlayAspect`. The OS cursor is not part of the RenderTexture, so
check the hand / resize / move cursors in the Game View by hand.

**It is a preview only.** The rig keeps a fixed map texture; the station computes its own
in `EnsureOverlayAspect`. The side toggle now only hides the windows and the rail, so hiding
it no longer changes the map aspect; a real panel/aspect change still rebuilds the overlay
at the new size.

## Map redraw cost — why rotating the planet lagged

`NavMapRenderer.Draw` is a full CPU raster into a `Texture2D`, and the station calls it on
every interactive frame while the player drags the map. Measured in the editor at
1790×900, a full redraw of the Terra view took **~60–65 ms** before 2026-12-18 — yet
`LastRasterMs` reported only ~5–10 ms, so the gesture throttle asked for a 30 fps redraw
cadence and the main thread stalled on every redraw ("very few FPS when rotating the
planet", in builds too). Four hotspots, all in `NavMapRenderer`:

* **Atmosphere scanned its whole bounding square.** `DrawAtmosphere` looped the entire
  `outer` box (~640k pixels, sqrt per pixel) and threw ~94% away with the radius test
  (~20 ms). It now walks only the annulus spans per row.
* **Curves were subdivided and clipped even when entirely off-map.** In a planet frame
  another body's multi-day trail is millions of pixels away, but `RasterizeCurve`
  subdivided every source chord into up to 128 Hermite steps and called `Clip` on each
  mini-segment (3 trails → ~40 ms). A conservative Bezier bbox (the cubic's control points
  are `p1, p1+m1/3, p2−m2/3, p2`) now rejects a curve piece that cannot touch the map
  before subdividing.
* **Off-map globes still painted.** In a planet-centred view the star (radius > 5 px after
  the scalar scale) ran a 600×600 `DrawStarDisk` scan per redraw for pixels all rejected by
  the bounds check. The globe loop now skips a body whose screen disk does not intersect
  the map. `DrawStarDisk` writes the canvas array directly.
* **Per-pixel double math.** `RasterisePlanetDisk` called `Mathf.Asin`/`Mathf.Atan2`
  (double rounded back to float) and `SampleBilinear` worked in `double`. It now uses
  `MathF`/float, and skips copying the disk out to the cache while `Interactive` (the next
  gesture frame has a different camera anyway). `DrawLoadingGlobe` (before the terrain
  texture lands) is float + parallel too.

After the fix the same 1790×900 Terra redraw is **~4.6 ms steady, ~10.7 ms rotating**
(2048×1080: ~5.8 / ~13.1 ms; one 6 ms globe raster included). The station changes:

* `NavMapRenderer.LastDrawMs` measures the **whole** `Draw`; `InteractiveRedrawInterval()`
  paces gesture redraws by it (`max(0.033 s, 2 × draw)`), not by `LastRasterMs`.
* `RebuildMapIfNeeded` does not start a model rebuild + full draw while a gesture is live
  (`Time.unscaledTime < interactiveUntil`); forced edits still rebuild at once. Dragging
  therefore never pays a second full map draw from the periodic 0.28 s tick.
* A background terrain map finishing (`NavBodyTextureCache.Version`) only marks
  `mapDirty` instead of forcing `RebuildMap(true)` mid-drag.
* `RebuildMap` clears `mapDirty` after drawing so the interactive tick does not draw the
  same frame twice.

`AgentScripts/NavPerfProbe.cs` reproduces the numbers (`Micro` = per-stage, `Micro2` =
full/steady/rotated at three overlay sizes, `Capture` = PNGs into `AgentScripts/out/`).
