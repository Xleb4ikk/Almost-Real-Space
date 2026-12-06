# Blueprints — save / load rockets and the hangar window

The draft on the pad can be saved as a named blueprint, browsed as a grid of 3D
portraits and loaded back in one undoable step. The window is a sibling modal of
the parts inventory: `B` in build mode, the **ЧЕРТЕЖИ** button under the
inventory, or `Esc` / `B` to close.

## Where the files live

`Application.persistentDataPath/Blueprints/` — one pretty-printed JSON per
rocket, named by a GUID, plus the rolling `_autosave.json`. On Windows this is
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

## Autosave

`BuilderUI.Update` hashes the draft (`DraftHashForBlueprints`, the same signature
undo uses) every 0.5 s. When the hash has been stable for 2 s and the pad is not
empty it writes `_autosave.json`. It never overwrites a good autosave with an
empty draft, so "clear the pad" does not destroy the last build. The autosave
card is the muted one, first in the root section; loading it is a normal load,
and the footer has a dedicated **ВОССТАНОВИТЬ** shortcut for it.

## The window

`BuilderUI.Blueprints.cs` (IMGUI, `BuilderSkin`):

* a near-fullscreen glass sheet with 22 px rounded corners: the top strip is
  clear (the launch site shows through it), the body is smoked glass and the
  builder HUD/debug readouts are hidden while it is open. Raised `ЧЕРТЕЖИ` /
  `МАСТЕРСКАЯ` plates sit on top (the second is a disabled placeholder; the
  active one is taller and reaches lower), search on the right;
* below it each folder is a dark tab over its own rounded well of cards — 250 px
  minimum card width, two to eight columns (six at 1080p); the tab carries the
  chevron, the cyan/orange title and the card count, and clicking it collapses
  that folder. Cards are soft 14 px rounded plates;
* every card is a still 3D portrait from `BlueprintPreview` (384×402), with a
  centered bold name and `parts · mass · height` under the photo. Long names are
  ellipsized by measurement, never wrapped over the stats;
* **hover**: the card grows by 4 %, gets a 2 px outline, a soft blue glow and
  switches to the live preview — the rocket turns at 52°/s. The growth and
  shrink are per-card `MoveTowards(..., 13/s)` so moving between cards makes the
  old one settle while the new one rises;
* **click** selects, **double click** loads. The selected card gets the
  `BlueprintCellSelected` fill, the accent outline and a 22×3 px accent tick. The name
  field is pre-filled with `Папка/Название`; editing it turns "СОХРАНИТЬ"
  (overwrite the selected id) into "СОХРАНИТЬ КОПИЮ" (new id), and a slash in
  the field puts the save in that folder;
* the footer is one row: **ВОССТАНОВИТЬ** · name + **СОХРАНИТЬ** ·
  **ЗАГРУЗИТЬ** · **УДАЛИТЬ** · **ЗАКРЫТЬ**. The groups scale down with the
  window so the name field never runs under the buttons;
* **delete** is a two-step `УДАЛИТЬ → ТОЧНО?` within 3 s;
* a status line above the buttons shows a dot + text: saved / loaded / deleted /
  error, and the key legend when idle.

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
* The sun is the key (the camera is placed on its azimuth, elevation fixed);
  three local point lights (warm fill from the camera side, cool rim behind, a
  top light) keep a turned-away hull readable. No shadows on the ship.
* A 512² floor texture (20-cell grid, soft contact shadow, vignette to exact
  black) on an unlit plane; the plane is scaled with the ship height.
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

## Verification

What was checked in the running Editor (Unity 6000.6.0f1, HDRP):

1. Save the 3-part pad stack → `_autosave.json` + a manual JSON appear; the
   cards render the rocket and the floor grid.
2. Build four different stacks (narrow tank + Orion capsule, wide tank + cone
   adapter, hull-ring module with glazed ring, micro stack), save each; every
   card shows its own silhouette, no cross-talk.
3. Load "Разведчик" through the window: it closes, the pad has 4 parts, first
   part is the engine, `Ctrl+Z` returns the previous stack.
4. Delete "Микро": the file disappears from disk and from the grid; the
   two-step confirmation arms and expires.
5. Save a copy under a new name: a second file appears and the new card is
   selected; the button label switches to overwrite mode.
6. Hover a card: it grows, gets the accent outline/glow and the rocket spins;
   all other cards keep their stills.
7. The window follows the reference sheet: rounded outer corners, the clear top
   strip showing the launch site, the active `ЧЕРТЕЖИ` plate standing proud of
   `МАСТЕРСКАЯ`, and every folder as a dark tab over its own rounded well;
   collapsing a folder closes its well. The full-screen dim was removed; the
   window edge and shadow separate the sheet from the world.
8. Autosave: after the 2 s quiet window the auto card updates; clearing the pad
   does not overwrite it.

Known limits: one launch site (pivots are site-absolute), no in-place rename of
a saved file (editing the field and saving makes a copy), folders are labels
rather than directories, and frozen metrics mean a blueprint reproduces the
design as built, not as the current part registry would resize it. Bump
`ShipBlueprint.CurrentVersion` if the schema changes; old files are then skipped
instead of half-loaded.
