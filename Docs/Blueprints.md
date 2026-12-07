# Blueprints — save / load rockets and the hangar window

The draft on the pad can be saved as a named blueprint, browsed as a grid of 3D
portraits and loaded back in one undoable step. The window is a sibling modal of
the parts inventory: `B` in build mode, the **ЧЕРТЕЖИ** button under the
inventory, or `Esc` / `B` to close.

## Where the files live

`Application.persistentDataPath/Blueprints/` — one pretty-printed JSON per
rocket, named by a GUID. The launch history lives beside it in
`Blueprints/Autosaves/`: one JSON per flown design, at most 100 (the oldest file is
removed when a new one lands). On Windows this is
`AppData/LocalLow/<company>/<product>/Blueprints`.

`BlueprintStore`:

* skips files with a foreign `Version`, unsafe ids, more than
  `SpacecraftBuilder.MaxBlueprintParts` (400) parts or zero parts;
* writes through a `.tmp` file (`File.Replace`, falling back to copy) so a crash
  cannot truncate the only copy;
* keeps the autosave separate from the playable list, newest manual save first.

`ShipBlueprint.Folder` is a menu-only grouping label: the file stays a flat
`<id>.json`, and an empty folder means the root section.

## What a blueprint contains

`ShipBlueprint` → `BlueprintPart[]`. A part stores exactly what the undo
snapshot restores, so a load is a reproduction, not a re-measure with today's
defaults:

* kind, tank form and the frozen sizes (`SizeA/B/Top`);
* the whole `PartMetrics` (radii, height, centre, bottom/top, mass, joint
  strength, break torque, dry/propellant mass, volume, propellant load **id**);
* pivot, rotation, physics centre, parent index, `ParentOnTop`, radial flag,
  group, sealed flag, window share, node occupancy;
* engine spec id;
* fairing petals / end / ring profile.

`SpacecraftBuilder.CaptureBlueprint(name, existing)` copies the draft;
`ApplyBlueprint(bp)` clears the pad and rebuilds through `AddPart` in one call.
Because the whole rebuild happens inside one frame, `HistoryTick` records a
single undo step — `Ctrl+Z` restores the previous assembly. Loading is refused
while physics is on (`PhysicsOn`), i.e. in flight. Pivot coordinates are
site-absolute (the game has one launch site), which is also what the builder's
own undo snapshots use.

## No draft autosave

The rolling draft autosave (`_autosave.json`, written 2 s after the draft went quiet)
is **gone**: the only automatic saves are the launch snapshots below. `BuilderUI`
no longer runs the ticker, and `BlueprintStore.LoadAll`'s autosave output is discarded,
so an `_autosave.json` left on disk by an older build is never shown in the window.

## Launch history (`АВТОСЕЙВЫ`)

`SpacecraftBuilder.EnterFlightAt` calls `SaveLaunchSnapshot()` at the instant physics
is switched on — after `FairingFinishForLaunch` and `WeldLoosePartsAtLaunch`, so an
untouched rocket hashes the same on the next launch and is **not** saved twice
(`BlueprintStore.HasSnapshot` reads only the newest file). A card is named by the
moment of the launch (`07.12.2026 17:38:47`), `ShipBlueprint.LaunchSnapshot` marks it
and `DraftHash` carries the signature.

The history is read-only in the window: cards can be loaded, but not renamed,
overwritten **or deleted** — `DrawBlueprintPills` returns early for `LaunchSnapshot`,
so neither `УДАЛИТЬ` nor `ОБНОВИТЬ` is offered, `StartBlueprintRename` and
`DeleteSelectedBlueprint` both refuse it. Only the 100-file cap removes cards.

**`АВТОСЕЙВЫ` is a mode, not a section.** The footer key switches the whole window to
the history: `blueprintHistoryOnly` makes `FillVisibleBlueprints` return only the
snapshots, so the root, the folders, the draft autosave card and the `Сохранить
текущую` tile all disappear; the search field still filters by date. The window grows
to 80 % of the screen in this mode and the grid is **flat**: no section strip, no
well — just square tiles laid out by `BuildBlueprintHistoryLayout`, whose column count
comes from the window width (`round(width / 180)`, 4…12), so a wide monitor simply
gets more columns. Each tile is the preview cropped square (`ScaleAndCrop`) with the
date in 12 px over its bottom edge; on hover it grows, but there are no pills. With no
launches the window says "ЗАПУСКОВ ПОКА НЕ БЫЛО" in the middle. The way back is the
`ЧЕРТЕЖИ` tab — in history mode no tab is raised, so the raised tab is itself the
signal that you are on the drawings. Opening the window always resets to the drawings.
`SaveSnapshot` prunes to `MaxSnapshots = 100` by file time, oldest first, and
`BlueprintStore.Delete` looks in both folders, so a snapshot deletes like a save.

## The window

`BuilderUI.Blueprints.cs` (IMGUI, `BuilderSkin`):

* a centered window at 70 % of the screen (`BlueprintWindowScale`). Its **plate is one
  silhouette**: the outline bulges up under each tab and down under each key, so every
  caption has its own protruding pad cut into the plate's edge — the controls grow out
  of the plate instead of floating beside it. The rim is drawn over the union of the
  plate and its pads (`FlatTooth`) and the fill goes on top, which is what keeps the
  steps seamless. 22 px corners, a soft shadow over a 45 % scrim. The builder HUD,
  hotbar and ΔV rail are not drawn while it is open;
* the tabs are the plate's two top pads: `ЧЕРТЕЖИ` 44 px tall, `МАСТЕРСКАЯ` 30 px, so
  the selected one stands higher by 14 px. Both captions are the same white — the
  selection is read by height, not by colour. The search field stays on the plate, top
  right;
* each folder is a full-width strip (`КОРЕНЬ` in cyan, folders in orange) carrying
  the card count; clicking it collapses that section. Cards sit in a rounded well
  under the strip — 300 px minimum width, two to eight columns, 14 px gap, wheel
  scroll 48 px per notch, a 6 px scrollbar on the right;
* every card is a still 3D portrait (384×402, keyed to a transparent background) with
  its name centered over the photo bottom, outlined so it reads on any hull; long
  names are ellipsized by measurement. The autosave card has the muted name style;
  the first tile of the root is `Сохранить текущую` (a plus sign), which saves the
  draft as a new blueprint and opens its rename field immediately;
* **hover**: the card grows by 3 % on a per-card `MoveTowards(..., 13/s)`, the plate
  lightens, `parts · mass · height` appears above the name, the pills `ОБНОВИТЬ` ·
  `УДАЛИТЬ` sit in the top-right corner (overwrite only when the pad has a draft) and
  the photo switches to the live frame — the rocket turns at 52°/s;
* **the name is the rename button**: the card under the cursor darkens a small plate
  behind its name and a left click there opens the inline field (a `/` in the name
  moves the file to that folder; Enter or a click outside commits). Right click on the
  card does the same. Anywhere else a left click loads the blueprint — the window
  closes and the pad is replaced in one undo step. Delete and overwrite are two-step
  `… → ТОЧНО?` within 3 s;
* the footer is two keys on the plate's bottom pads: a lighter `BpTile` face with
  rounded lower corners, brighter on hover, dimmed and 45 % text when disabled —
  **АВТОСЕЙВЫ** (switches the window to the launch history) and **ЗАКРЫТЬ**. The
  toast lives on the plate's bottom band between them.

The window is modal: `Builder.UiOpen`, `Controller.InputBlocked` and the shared
cursor claim (`FirstPersonCamera.SetCursorClaim(..., "BuilderUI")`) are set
exactly like the inventory, and `BuilderUI.AnyOpen` includes it so `Esc` cannot
open Settings over it. Opening one window closes the other. The hotbar and the
ΔV rail are not drawn behind it.

## Preview rig

`BlueprintPreview` builds the saved ship under a rig parked at
`(25000, -12000, 0)` — 25 km from the world, 12 km below it — on layer 31, the
same layer `BuilderPreview` uses (the two cameras are too far apart to see each
other, and the main camera's mask is cleared of layer 31).

* One camera, one `384×402` `RenderTexture`; `camera.enabled = false`, frames
  are rendered manually.
* Fixed exposure `0 EV`, `TonemappingMode.None`, bloom off, in a local Volume;
  otherwise the scene's filmic curve lifts the black background and the card
  photo stops matching the card.
* The sun is the key: the camera sits on its azimuth at a fixed 34° elevation, so the
  grid always reads as a floor and the ship is never a silhouette. Three local point
  lights (warm fill from the camera side, cool rim behind, a top light) keep a
  turned-away hull readable. No shadows on the ship.
* A 1024² floor texture on an unlit plane, scaled with the ship height: 32 cells with
  every fourth bolder, a warm X axis and an ice Z axis through the origin, two range
  rings, and a soft pool of light under the ship. Everything fades to black well before
  the plane edge, so the plane has no visible border; trilinear + 8× aniso.
* **The photo is keyed, not pasted.** `RenderKeyed` renders ship + floor over black,
  then the ship alone over white (the floor is hidden for that pass), and writes
  `alpha = max(luminance, coverage)`, where `coverage` is how much the pixel dimmed the
  white pass relative to the empty corner (`whiteRef`, read from the frame so exposure
  and tonemap are factored out). Unpremultiplying by that alpha keeps black paint
  opaque and its own colour, lets the grid — absent from the white pass — lie as light
  over the card, and empties the rest to alpha 0. That is why the card colour shows
  through the photo and the rounded card edges stay clean. A single black-background
  render cannot do this: HDRP writes alpha 0 for opaque geometry.
* Framing uses the DTO's frozen `HeightM` and radii, `1.32` margin, so the
  capsule/engine bell never touch the photo edge.
* Thumbnails: **one still per frame**, until every card in the grid has one;
  the live preview waits that frame. This is why a hovered card does not leave
  the rest of the grid as `…` placeholders. The still cache is LRU-capped at 28
  textures and survives closing the window (reopening is instant).
* The ship is built from `BlueprintPart`s with `PartCatalog.CreateVisual`
  (`withCollider: false`), colliders disabled (not destroyed — capsule/engine
  scripts still find their own), renders' shadows off. Fairings get their saved
  `FairingShell` and `Rebuild()`.
* Only one ship is alive in the rig. `Release()` destroys the rig, RT, floor
  material/texture and profile on close; the thumbnail textures are kept.

## Part cards — the same studio

The big card at the right of the inventory is the same photograph as a saved-rocket
card: **the part stands on the same coordinate grid, on the same plate**. Both rigs
therefore share `PreviewStudio` — one floor texture and one keying rule — so a part
card and a saved-rocket card cannot drift apart. The small cards in the grid and the
hotbar use the same studio with the floor hidden: at 100 px the grid was only noise
under the model.

`BuilderPreview` changed to match the blueprint rig, and four HDRP details had to be
paid for again:

* **Standing, not floating.** The part is placed by its renderer bounds: the bottom
  sits on the grid and the footprint is centred over the origin (`StandOnGrid`), so a
  radial RCS block no longer hangs over the card edge. Framing uses those bounds, and
  flat parts (separator, hull ring) still get the raised camera.
* **The plate is the card.** `RenderKeyed` now always renders the coverage pass, so the
  part is opaque and only the grid is laid over the card colour. A missing coverage
  pass made dark parts semi-transparent and washed out in the hotbar.
* **The studio is a cubemap, and the probe must be told where it lives.** A tank is
  `Metallic 1, Smoothness 0.88`: it shows whatever it reflects, and with no probe it
  mirrored the scene sky — blown white by day, black at night. `FillStudioCubemap`
  bakes a dark floor, light walls, a ceiling bank and a warm/cool pair at 128², and the
  custom probe is given an explicit `InfluenceVolume` (box, 200 m): a probe created
  from code gets a 1 m box, so the part stood outside its own studio and the reflection
  silently fell back to the sky. HDRP also convolves the new cubemap a few frames after
  the rig exists, hence `ReadyToCapture` (1.5 s) and the warm-up renders.
* **The local Volume must win.** The game's exposure volume sits at priority 1000, so
  the rig's volume is 1500 — at 1000 the portraits were exposed by the scene's night
  adaptation and came out white. It also carries `TonemappingMode.Neutral`: with no
  curve at all a white-painted block (the RCS) clipped into a flat blob.

Portraits are 384², baked **one per frame** (never in `Start`, where the probe is not
registered yet). The grid cards and the hotbar use the clean portrait without the floor
(`onGrid: false`); only the big live card stands the part on the grid. The vignette and
the dark preview plate are gone; the name sits over the grid at the foot of the stats
card, like a saved rocket.

**The inventory window follows the same rule** (`BuilderUI.DrawFilterStrip`). Its body
is one plate and the filter tabs `ВСЕ … СХЕМА` are its teeth: the active tab rises 44 px
above the plate's top edge, the idle ones 30 px, and the rim is drawn around the union
(plate first, teeth over it) so nothing separates a tab from the plate it grows out of.
Each tab is only as wide as its caption needs (20 px either side) with an 8 px seam, so
`ВСЕ` is a short pad and `ДВИГАТЕЛИ` is wider — five equal buttons read as a toolbar,
not as folder tabs.
The tabs stand *above* the window, not in a header band inside it — the "grey line behind
the buttons" was the old window frame at the tab tops, and any frame behind the teeth
reintroduces it. The window top moved from 64 to 108 px so the teeth clear the summary
pill (18..52), and their feet run 28 px into the plate while the grid keeps a 34 px
header, so the first card row can never be read as a line across the feet. The search
field stays on the plate, 14 px below its top edge. Re-checked 2026-12-08 in the Game
view (Play, a 3-part pad): no line above or behind the tabs; the plate's edge shows only
in the gaps, to the left of `ВСЕ` and to the right of `СХЕМА`, and `СХЕМА` swaps heights
the same way `ЧЕРТЕЖИ` does.

## Verification

What was checked in the running Editor (Unity 6000.6.0f1, HDRP):

1. Save the 3-part pad stack → a manual JSON appears (no `_autosave.json` is written
   any more); the cards render the rocket and the floor grid.
2. Build four different stacks (narrow tank + Orion capsule, wide tank + cone
   adapter, hull-ring module with glazed ring, micro stack), save each; every
   card shows its own silhouette, no cross-talk.
3. Load "Разведчик" through the window: it closes, the pad has 4 parts, first
   part is the engine, `Ctrl+Z` returns the previous stack.
4. Delete "Микро": the file disappears from disk and from the grid; the
   two-step confirmation arms and expires.
5. `Сохранить текущую` on a draft: a new file appears at the head of the root
   section and its rename field opens, so the name can be typed immediately; the
   `ОБНОВИТЬ` pill on a card replaces that file in place (name and folder kept).
6. Hover a card: it grows, the plate lightens, `parts · mass · height` and the
   `ОБНОВИТЬ / УДАЛИТЬ` pills appear and the rocket spins; all other cards
   keep their stills. Clicking the name opens its field, clicking the photo loads.
7. The window follows the reference sheet: a centered plate under a dimmed world whose
   outline steps up over the two tabs (the selected `ЧЕРТЕЖИ` higher, the same white
   caption as `МАСТЕРСКАЯ`) and steps down under the two keys, every folder as a
   full-width strip over its own rounded well, and cards as photos over the plate with
   the name centered on the photo. Collapsing a folder closes its well.
8. No draft autosave: after the draft has been quiet for a while the root shows no
   extra card, and an `_autosave.json` left by an older build is not displayed.
9. Re-checked 2026-12-07 after the move to a centered 70 % window with the raised
   tabs and the hanging footer keys (6000.6.0f1, 1808×1010 Game view, a cold project
   open): the plate, both tabs, the search field, the save tile, the autosave card and
   a saved card render with the keyed portrait over the card colour and the grid lying
   over it; no exceptions from the window.
10. Launch history: switching physics on writes exactly one file into
   `Blueprints/Autosaves`, `АВТОСЕЙВЫ` shows one card named `07.12.2026 17:38:47`;
   going back to build and switching physics on again without touching the rocket
   leaves the folder at one file unchanged.
11. `АВТОСЕЙВЫ` switches the window to the history: the root, the folders, the draft
   autosave and the `Сохранить текущую` tile are gone, both tabs sit at the same idle
   height, the window grows to 80 % and the grid turns into square tiles (8 columns at
   1808 px wide, dates in 12 px); with no launches the window reads "ЗАПУСКОВ ПОКА НЕ
   БЫЛО"; `ЧЕРТЕЖИ` brings the drawings back.

Known limits: one launch site (pivots are site-absolute), folders are labels
rather than directories, and frozen metrics mean a blueprint reproduces the
design as built, not as the current part registry would resize it. Renaming
writes the same file (the id and `<id>.json` name are stable). Bump
`ShipBlueprint.CurrentVersion` if the schema changes; old files are then skipped
instead of half-loaded.
