# Navigation tablet — the instrument face

The tablet is the one screen the player reads while flying, so it is built like a
flight instrument: a graphite plate, hairline rules, raised keys, inset wells, a fixed
procedure spine, and colour that only ever carries state. It is deliberately not a
dashboard of rounded cards.

## Layout rule: docks, not drawers

Two columns, nothing stacked on anything; the dock carries its own tab rail on the
tablet's right edge:

```
top bar            │  page caption                        │
map + four HUD     │  one page (bodies / plan / planner)  │ tabs
corners            │                                      │ (icons)
line-length bar    │                                      │
```

Opening a tab swaps the dock page; the map stays visible and keeps updating (slower
while the planner's n-body refinement runs). The planner used to be a drawer over the
map; `NavTabletStation` now throttles the map rebuild instead of stopping it
(`view.PlannerOpen` → interval ≥ 0.75 s, forced edits still rebuild at once).

### The tab rail

The tabs are not a strip above the page: they are a **vertical rail on the right edge**
of the dock, where the thumb of a hand holding the tablet would reach them. The rail is
52 px wide (44 px keys, 4 px inset), dark like the map well. A key is a 44×44 raised
instrument button; its glyph is a 20 px line icon drawn in a 24-unit box with a
1.5-unit stroke. Solid ink is reserved for the one element that carries the meaning:
the burn node on the route, the best window in the plot.

The three glyphs say what the page is, not what the widget is:

| tab | glyph | why |
| --- | --- | --- |
| Тела | globe | the page is a list of bodies; the centre/frame buttons sit beside each body |
| План полёта | route with a filled node | a path and one burn node; the plan is a sequence of burns |
| Планировщик | 3×3 window field with the best cell lit | the page's own porkchop plot, not a calendar or a magnifier |

The active key takes the page's fill and the ice glyph, so the open page reads as pulled
out of the rail; the inactive keys stay in the darker plate. The plan count is a 13 px
counter badge on its key — it used to be `(2)` in the old text tab and would otherwise
disappear when the page is closed.

**An icon alone is ambiguous, so the page names itself.** A 48 px page caption above the
page carries the title, a one-line subject and `01 / 03`. The rail also shows the same
name in `.rail-tip` on hover/focus; it is a tablet-owned Label, not the runtime tooltip,
because the runtime tooltip is a theme popup outside the tablet tree and cannot be
styled from `NavTablet.uss`.

Adding a page is deliberately a small operation: add the `NavTab` member and a `TabDef`
to `NavTabletView.Tabs`, add `#tab-<slug>` and `#page-<slug>` to `NavTablet.uxml` (plus
the content), and the binding by name picks it up. There is no three-element array to
grow and no switch to edit; only a genuinely new glyph adds a case to `NavTabIcon`.

The icons are `NavTabIcon` (Painter2D), not imported assets: they inherit the key's USS
`color` and repaint on hover/press/active, so the state is one class on the parent key,
not a second icon set. The 44 px keys are also the minimum touch target; the dock still
works with a mouse and a gamepad focus ring.

`NavTab.Planner` exists only after `AttachPlanner`; the tab is disabled until then.
`PlannerView.Committed` switches the dock to the plan page so the player sees what
"В план" did.

## Materials and instruments

The plate has **one light from above**. That is the whole material rule:

* **Keys** are raised: a 1 px catch light on the top border, a dark bottom border, and
  `translate: 0 1px` while pressed (`.btn`, `.side-toggle`, `.hud-reset`).
* **Fields** are inset wells: dark top/left borders, a lighter bottom border, and a
  cyan border on focus (`.tf`, `.dd`).
* **The map is a recessed well**: dark top/left, catch light bottom/right, and four
  corner marks. Inside it, `NavPlotGrid` draws a **polar graticule** — four distance
  rings, eight spokes and 32 px edge ticks at 7/16 alpha — as screen-space UI, not
  bitmap, so the hairlines stay one device pixel. It is a plotting sheet, not a
  full-period orbit; it never rotates with the frame.
* **The turntable has an instrument**: `NavTiltGauge` draws the elevation as a
  semicircular 0–90° scale with a lit needle. The numeric "Наклон 68°" stays next to it
  and the gauge is hidden in surface view (`ShowTilt = false`). `TiltDegrees` is the
  property name: a property called `Angle` shadows `UnityEngine.UIElements.Angle` and
  breaks `Angle.Degrees` inside the class (paid for once).
* **The plan and planner pages have a procedures spine**: each section has a 1 px left
  border and a 22 px numbered node that cuts the spine, so a list of burns reads like a
  flight-procedure card, not a stack of boxes. Cards touch (`margin-bottom: 0`) and the
  spine is continuous; the numbered node is the only break.
* **The title is marked**: a 2 × 26 px ice bar on `.app-title`, the same accent as the
  active tab.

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
| panels, cards, map | 0–2 px | dense data and the plate stay precise; rounded panels read as web cards |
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
| dock / plates | `#0C1016` |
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
  need the semibold face (`app-title`, `chip-v`, `val`, `mc-title`, `stat-val`,
  `planner-*`, primary buttons, the active tab).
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

## Four traps that were paid for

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
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootPlannerBottom
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootDropdown
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootRailTip
& $u cmd editor_stop
```

The PNGs land in `AgentScripts/out/`. `Status()` prints the resolved font
(`unityFont=NotoSans-Regular`), the reference layout (1024×576, map 617.6×451.2, side
384) and the tab. The rig's map renderer is 772×564 to match that map view at 1.25×;
the station itself computes the texture size in `EnsureOverlayAspect`.

**It is a preview only.** One aspect must be checked on the real station: when the
side is hidden the map view widens, and `NavTabletStation.EnsureOverlayAspect` must
rebuild the overlay texture to the new aspect — the preview rig keeps a fixed texture,
so the globe looks stretched in that one screenshot. That is the rig, not the tablet.
