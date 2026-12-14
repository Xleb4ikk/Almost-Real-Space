# M-07 floor plate — a circular deck with a keyhole hatch

`PartKind.Floor` is the M-07 floor: a circular plate that fills the bore of an
installed hull ring (M-05 / M-05W). It is the full-disc sibling of the M-06 arc
shelf. It has one **keyhole hatch** at the wall: a straight slot from the rim
into a round head. The wall side of the opening is the straight mouth; the head
is the rounded well.

## Player flow

* Pick **Пол корпуса M-07** from the inventory and aim at the **inner wall** of a
  placed hull ring. A plain RMB click installs the default plate with a
  **Ø 0.72 m** hatch.
* Hold **LEFT** to resize the hatch: **↑/↓** grows or shrinks the round head
  (the straight slot stays tangent, so the mouth width is always the head
  diameter). The release **keeps the size** — the plate stays in hand while the
  aim picks the height and the ring — and the right click installs it.
* Hold the **MIDDLE mouse button** and drag **←/→** to turn the hatch around the
  ring in **exact 90° steps** (the plate is rotation symmetric; the whole part
  turns). The aimed wall spot chooses the nearest **quarter** (0/90/180/270°)
  with deterministic half-up rounding, so the HUD never shows an arbitrary 172°
  and a 45° aim never skips a quarter; the drag adds whole quarter turns relative
  to that base. Dragging **right** turns the hatch to the player's right
  (clockwise seen from above). The base quarter is locked for the whole drag, so
  aim jitter cannot jump it; the step threshold has hysteresis so the hatch
  cannot flutter around the midpoint. A short middle click (no drag) still picks
  the aimed part. Shaping/rotation starts even when the aimed level is blocked
  (red ghost): the hatch can be turned before stepping to a free level. The
  build plate beside the reticle shows the live hatch Ø and its position on the
  ring.
* The plate is placed at the height the aim hits on the wall (0.36 m above the
  ring base upward), just like the shelf. It can also be put near the bottom or
  top of a tall ring.
* One floor per level: a floor and a shelf at the same height are refused. The
  host ring carries its floors: removing the ring removes them too. Blueprint
  save/load and undo/redo carry the hatch radius and angle; the eyedropper takes
  the part kind (the next placement starts from the default hatch).

## Geometry

`FloorMesh` builds one welded aluminium tray:

| Submesh | Material | Contents |
| --- | --- | --- |
| 0 | `FloorDeckMaterial` | continuous walking deck **and the same satin underside** |
| 1 | `FloorFrameMaterial` | outer wall, one-piece rounded trim, panel joints, hub cover frame, T-ring girder with end plates, web stiffeners, hub drum, radial I-beams, L-section hatch coaming, two cross-ties, cable run |
| 2 | `FloorSafetyMaterial` | ochre paint on the hatch walls and a 55 mm painted stripe on the deck around the hatch |
| 3 | `FloorBoltMaterial` | countersunk trim screws, coaming bolts, girder flange and end-plate bolts, hub cover bolts and drain plug |

* The deck is a **keyhole polygon**: outer arc, two straight slot sides and the
  round head. It is triangulated by ear clipping; the boundary has a straight
  mouth at the rim, which is the "wall side is straight" the player sees.
* The hatch radius is `h`; the head centre is `OuterRadius - 1.15 h` from the
  axis. The slot is tangent to the head, so its width is `2 h`. `h` is clamped to
  `MinHoleRadius`…`MaxHoleRadius` — 0.25 × bore (at most 0.20 m) up to
  0.34 × bore (at most 1.15 m), leaving a usable crescent at the maximum.
* Local **+X is the hatch**. The part rotation points it at the chosen wall angle;
  the mesh is rebuilt only when the hatch radius changes.
* Arc detail is 0.05 m per segment (`64…320` segments by bore), so a 4.74 m plate
  is ~88 k vertices; the deck and the trim share that pitch.
* A 1024² **diamond-tread** albedo and a matching tangent normal map are
  generated in code from **one shared height field**. The tile is 0.55 m with 12
  lugs per axis (46 mm pitch), neighbouring lugs at ±45° — the classic «ромб».
  The UVs are planar, so the tread keeps its physical size on a 3 m and on a 10 m
  deck and never stretches around the hatch. Base color 0.86, metallic 0.30,
  smoothness 0.38; the tread normal scale is 0.85.
* The top has one **panel joint per radial beam**, each running from the hub
  cover's frame to the rim trim and carrying a row of round screws, plus a
  bolted hub access cover (a dark frame ring and a satin cover plate). There is
  no separate data plate.

### Trim

* **One continuous rounded bar** swept along the whole deck outline — rim, both
  slot sides and the hatch head — as a **closed loop**, so no trim starts or
  ends in mid-air. The two sharp corners at the mouth are mitred.
* 52 mm profile, 22 mm crown, foot sunk 6 mm into the deck. The outer face sits
  **2 mm inside** the deck edge (see Gotchas — flush with the wall is a
  coplanar surface).
* Trim screws every ~0.30 m around the loop, **countersunk 0.4 mm proud**,
  kept clear of the two mitred corners (see Gotchas).

### Underside

The underside is the same satin sheet as the top (submesh 0), so the structure
reads as a lit tray rather than a black disc. The structure is dark anodised
steel:

* **T-section ring girder** under the wall: a 47 mm web (108 mm deep) and a
  173 mm bottom flange (18 mm). Both ends are **straight chords** at
  `|y| = h + CoamingWidth − 30 mm` — planes parallel to the coaming's face,
  buried 30 mm inside its 75 mm width — so the girder runs into the hatch arch
  and disappears under it instead of stopping beside it. Section sizes scale with
  the bore (`outer / 0.9`, clamped 0.45…1). Compact plates (`outer < 0.9 m`),
  where that chord does not fit, keep a radial end closed by web and flange
  **end plates**.
* **Radial I-beams** (46 × 80 web, 92 × 16 flange) from the hub drum to the
  girder web: `4 × ceil(bore / 0.7)` slots — 8, 12, 16 or 20 — and any slot whose
  centre line would cross the hatch clearance is dropped. The web runs 25 mm
  into the hub wall and 5 mm into the girder web; the bottom flange butts flush
  against the girder web.
* **Web stiffeners** in the girder: a 70 × 12 mm plate between the flanges every
  ~0.42 m, skipping beams and the cable bay.
* **Hub**: a cast drum (outer radius from the beam pitch, its bore 57 % of that),
  the beams die into its wall; a recessed cover plate with eight bolts and a drain
  plug.
* **L-section hatch coaming** under the cut: 75 mm wide, 12 mm plate, 85 mm lip,
  top 1 mm above the deck underside and flush with the rim. It frames the
  opening from below instead of the old return flange.
* **Two cross-ties** (40 × 66 web, 80 × 14 flange) from the coaming lip to the
  nearest radial beam on each side, radially away from the head — square
  T-joints at both ends.
* **One cable run**: a Ø 36 mm conduit from the hub drum to the girder web, in a
  bay near 157.5°, with a gland ring at each end and hanger straps to the deck.
* Small floors (`outer < 0.9 m`) are **compact**: no stiffeners, no ties, no
  cable run, a smaller hub.

## Physics

* `PartMetrics.Radius` is the **bore radius** (the plate's outer edge), not a body
  of revolution. The pivot is the ring centre at deck height; the deck top is
  local `y = 0` and the plate hangs down by one deck thickness.
* `PhysicsCenterLocal.x` is the **opposite** of the hatch centroid
  (`FloorMesh.CenterRadius`), so the mass centre is slightly away from the hatch.
  A full disc without a hatch would be 0.
* `EstimateMassKg` uses the **same `Layout`** as the mesh: deck area, trim and
  hatch perch, the actual number of radial beams and their length. A 4.74 m
  plate at the default hatch is ~2.4 t; the beam count, not a fixed seven, is
  what drives the mass.
* The flight definition is a **cylinder of the bore radius** for inertia only:
  `InertiaOnly = true`, `PlayerPassthrough = true`. A solid contact-zone proxy
  would seal the hatch and the bore.
* Player collision is two layers of `BoxCollider` cells whose **top** is at
  `y = 0` and which reach the **bottom of the understructure** — the girder, the
  I-beams and the coaming lip hang to -0.202 m on the 4.74 m plate, so the cells
  are that deep (`PartCatalog.DeckColliderDepth` reads the built mesh). A
  plate-only collider (85 mm) stopped the 1.45 m capsule with its eye (1.30 m)
  still inside the ribs, and the underside could be entered with the camera —
  the "texture you can put your head through". Between the ribs the collider is
  a little deeper than the visible sheet; no 0.5 m capsule fits there anyway.
  * a gap-free polar grid. Each cell's tangential size is taken at its ring's
    **outer** radius, so neighbours overlap near the inner edge instead of
    opening radial cracks (the old mid-radius chords left ~11 % of the deck
    unsupported, with 7–10 cm slits at the rim);
  * a lip along the keyhole, one box per ~0.10 m of the cut, whose inner face
    sits 49 mm outside the cut — under the 50 mm raised trim. Cells that would
    intrude into the cut are subdivided in their own radial/tangential frame
    until they are clear of the trim or wholly under the lip.
  At the catalog default (Ø 2.74 m, Ø 0.72 m hatch) this is ~90 boxes; the
  4.74 m plate in the test scene with a Ø 1.61 m hatch is 190. Both read
  **0 % of the deck outside the trim band unsupported and 0 % of the hatch
  covered** (`AgentScripts/FloorAudit.cs`).
* The hatch stays walk-through; the raised trim covers the last 50 mm of the
  collider edge, so the cell step is never a visible invisible ledge.

## Preview and icon

The floor is a large, flat, light surface. The old preview keying derived
coverage from a white-background pass, which under-read a bright subject and
then the unpremultiply turned the whole deck into a flat white blob. The builder
preview now renders a **true silhouette pass** (all renderers swapped to an
unlit white mask, floor hidden) and keys with that mask; bright flat decks keep
their real colour and the tread is visible in the inventory portrait. The
procedural `PartIcons.DrawFloor` is the fallback top-down icon.

## Gotchas

* Use the **bore radius**, not `HullRingMinRadius` (0.30 m is the ring's outer
  radius; a 0.6 m ring has a much smaller bore).
* **Angle is rotation, radius is mesh.** Changing the hatch angle must not
  rebuild the mesh; changing the radius must.
* **Quarter snapping must not use `Mathf.Round`.** It rounds .5 to the even
  neighbour, so an aim angle sitting on 45° walked the quarters
  0° → 180° → 180° → 0° — a quarter turn that skipped every other step. Use
  half-up (`FloorToInt(x + 0.5)`) and add whole quarter offsets to the locked
  base turn; never re-snap the total angle while dragging.
* `FloorHole` / `FloorAngle` are saved in blueprints and history; do not drop
  them when adding another radial part.
* The floor's collision is a decomposition into flat boxes, not one solid body.
  Do not replace it with a single convex/MeshCollider: it would close the hatch
  and the bore, the same trap as the shelf's `InertiaOnly` proxy.
* **The cut path's normals point INTO the opening.** `BuildCutPath` returns
  `inward`; the painted stripe is on the deck, so it must be offset by
  `-inward`. Laid on the opening side it hung over the void — the ochre ribbon
  in the hatch (reported twice). The stripe now starts exactly at the trim edge
  (`SafetyInner = TrimWidth`), is 1.2 mm proud, and both ends are clamped to the
  rim trim's inner edge; `SafetyEndMargin` is 0 and kept only for compatibility.
  Any screw row on the trim must step to the **`left` of travel** (the deck
  side), never `+inward`.
* **Never size a polar collision cell by its mid radius.** The chord at `rMid`
  is shorter than the required chord at `r1`, so adjacent cells diverge and open
  radial cracks; the first grid left 11 % of the deck unsupported and felt
  "crooked". Use `r1 × sin(step/2)` (with a small overlap). The hatch lip is
  a separate row of boxes whose inner face sits under the 50 mm trim.
* **Lip boxes need ~17 mm of end overlap.** Neighbouring chord boxes meet at an
  angle; without the overlap their outer corners leave a ~2 cm radial sliver at
  every seam, 17 cm from the cut. The 34 mm extension closes it.
* **Every member ends inside another member.** The radial webs run 5 mm into the
  girder web and start 25 mm inside the hub wall; stiffeners butt into the web;
  the cable conduit runs into the hub and the girder. A member that stops in
  open air reads as a sawn-off part from below ("эти детали тупо обрезаются").
  Check the ends that are in open air from below.
* **The trim's outer face must not be coplanar with the cut wall.** The trim
  loop is the deck outline inset by `TrimInset` (4 mm), so a profile point at
  `-0.004` cancels the inset exactly: the face lands ON the cut wall and the
  outer wall over 6 mm of height. The wall is an arc and the trim's face is a
  polygon of chords, so the two surfaces cross and the wall's segments alternate
  with the trim's — a dashed, toothed line that shimmers along the whole edge.
  The profile starts at `-0.002`: a 2 mm setback, several times the depth
  resolution at the plate's size. A coplanar-pair scan keyed by triangle normals
  misses this (neighbouring wall segments differ by ~1°); probe pixels with
  `AgentScripts/FloorRayProbe.cs` instead.
* **A raised screw head on a 50 mm crown reads as a dashed line.** At eye level a
  3.3 mm-proud head hides ~37 mm of the crown behind it, so the trim looks
  dotted and the dots shimmer as the camera moves (the "мерцание по краю"
  report). The trim screws are countersunk, 0.4 mm proud; the row is still
  visible from above.
* **The girder's end must be a CHORD, not a radial cut.** A radial end face is a
  line through the ring axis; the coaming's face is a straight line along the
  slot, so the two can only meet at a single point — the end always left a wedge
  of open air, 12 mm at the flange's inner edge and 76 mm at the rim on a 2.87 m
  plate, with the bolted end plate silhouetted inside it ("центральная балка до
  арки не доходит"). `Builder.BandSolid` closes the annular band on the plane
  `|y| = cut`, so the end face is parallel to the coaming and sits
  `GirderEndBury = 30 mm` inside its width: the whole end lands inside the
  coaming's footprint and reads as welded into the arch. Keep the radial end
  (with end plates) only for `Compact` plates, where a chord would not fit above
  `rIn − 40 mm`. A chord end needs **no** end plates — they would be buried in
  the coaming and their bolts would poke out of its underside; the end-plate bolt
  row is skipped for exactly that reason and the flange bolt row starts from the
  angle where the chord crosses the bolt circle.
* **The underside must not flicker.** Understructure tops (ring girder, hub,
  I-beams, coaming) sit 1.5 mm *below* the deck underside, and `AddQuadAuto`
  flips box/bolt quads against their explicit normal. A beam top coplanar with
  the deck bottom, or a box top winding left unflipped, makes the beam face
  front-facing from below and z-fights the deck — the "everything under the
  floor flickers" report. The underside skin is submesh 0 (same satin sheet as
  the top); the structure is submesh 1, so there is no fifth material to wire
  through `ProceduralFloor`, the ghost paint or the preview.
* The preview mask material is created and destroyed with the preview rig; it is
  not an asset.

## Verification

* `AgentScripts/FloorMeshProbe.cs` — headless mesh check for default/min/max/small
  hatches, a top-view PNG, mass/COM, collider count and physics definition. It
  also checks that the head centre has no collider box and a deck point has two.
* `AgentScripts/FloorAudit.cs` — the collision contract on a placed floor: it
  samples a 2 cm grid, compares the visual keyhole with every `BoxCollider`, and
  prints the unsupported deck samples, the covered hatch samples and the worst
  gap. The default plate must read `missing=0`, `gaps=0` and `hatchCoverage
  covered=0`; run it after changing the collision or the trim width.
* `AgentScripts/FloorUnderProbe.cs` — the underside contract at the default and
  maximum hatch: every bolt must read `floating=0` (its centre within 4.5 mm of
  a non-bolt surface) and every I-beam/rib `openEnds=0`; it also writes
  top/under/side PNGs to `AgentScripts/out`. Run it after touching the
  understructure, the trim or the bolt rows.
* `AgentScripts/FloorTrimCheck.cs` — the trim-screw contract: the heads must sit
  `0.40 mm` proud of the crown at every plate size (a button head is 3.3 mm and
  shimmers along the rim).
* `AgentScripts/GirderGapProbe.cs` — where the ring girder's end sits relative to
  the coaming, in angles and metres, for every placed floor.
* `AgentScripts/GirderGapShot.cs` — temp under-floor cameras (`Plan`, `Hero`,
  `End`) to look at the girder/coaming joint; `capture_game_view --camera
  GirderGapCam`, then `Cleanup`.
* `AgentScripts/FlickerProbe.cs` — coplanar and near-coplanar triangle pairs in
  the placed mesh, grouped by submesh, with a same/opposite-facing split.
* `AgentScripts/FloorScreenProbe.cs` — projects the mesh with the game camera and
  writes a false-colour submesh map, so a flickering pixel can be attributed to
  deck, frame, paint or bolts.
* `AgentScripts/FloorRayProbe.cs` — casts rays through a screen box and prints
  the winning submesh and triangle; this is what found the trim/wall coplanarity.
* `AgentScripts/TrimRender.cs` — builds a temporary plate + camera at the
  player's local pose and renders it through the real floor materials
  (`capture_game_view --camera TrimRenderCam`), then `Cleanup`. Useful for a
  still of the edge without entering Play.
* `AgentScripts/FloorSceneProbe.cs` — a temporary lit ring + floor above the pad
  for a Play-mode `capture_game_view` shot; `Build`/`Cleanup`.
* `AgentScripts/FloorTurnProbe.cs` — the hatch-turn contract in Play mode: every
  aim angle (including the 45° boundary) snaps to a quarter and turns exactly
  +90° per step, the HUD angle matches the ghost, the step quantiser hysteresis
  holds, a right drag turns the hatch clockwise, and the shape drag still starts
  on a blocked level. `AgentScripts/RotateProbe.cs` covers the middle-button
  wiring across the part kinds. `unity command run_script --file
  AgentScripts/FloorTurnProbe.cs --entry FloorTurnProbe.Run --mode ephemeral`.
* In game: place a ring, take the floor from the catalog, aim at the inner wall,
  click for the default plate, hold the LEFT button ↑/↓ to size the hatch, hold
  the MIDDLE button ←/→ to turn it; the right click installs the shaped plate.
