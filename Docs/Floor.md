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
* Hold RMB to size it live:
  * **←/→** turns the hatch around the ring in **exact 45° steps** (the plate is
    rotation symmetric; the whole part turns). The first position snaps to the
    nearest 45° grid line, so the HUD reads 0/45/90/135…°, never 172°;
  * **↑/↓** grows or shrinks the round head (the straight slot stays tangent, so
    the mouth width is always the head diameter).
  Release places it.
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
| 1 | `FloorFrameMaterial` | outer wall, bottom bevel, rim lip, rounded rim/hatch trim, radial seams, centre cover, T-ring girder, I-beams, hub collar, hatch under-flange, conduit and data plate |
| 2 | `FloorSafetyMaterial` | ochre paint on the hatch walls and a 55 mm painted stripe on the deck around the hatch |
| 3 | `FloorBoltMaterial` | bolt heads on the trim, rim lip, hatch under-flange, centre cover, hub cover and brackets |

* The deck is a **keyhole polygon**: outer arc, two straight slot sides and the
  round head. It is triangulated by ear clipping; the boundary has a straight
  mouth at the rim, which is the "wall side is straight" the player sees.
* The hatch radius is `h`; the head centre is `OuterRadius - 1.15 h` from the
  axis. The slot is tangent to the head, so its width is `2 h`. `h` is clamped to
  `0.15…0.34 × bore` (at most 1.15 m), leaving a usable crescent at the maximum.
* Local **+X is the hatch**. The part rotation points it at the chosen wall angle;
  the mesh is rebuilt only when the hatch radius changes.
* A 512² coin-grip albedo (`FloorDeckCoinGrip`) and a matching tangent normal map
  are generated in code. The tile is 0.55 m and the UVs are planar, so the grip
  keeps its physical size on a 3 m and on a 10 m deck and never stretches around
  the hatch. This is deliberately **not** the shelf's diamond tread.
* The top has five radial panel seams and a bolted centre access cover.

### Underside

The underside is the same satin sheet as the top (submesh 0), so the structure
reads as a lit tray rather than a black disc. The structure is dark anodised
steel:

* **T-section ring girder** under the wall: a 47 mm web and a 173 mm bottom
  flange. It is interrupted at the hatch mouth, `0.10 rad` wider than the slot,
  and its two open ends are closed by **T-section end plates** (a web cap and a
  bottom-flange cap, both bolted). The extra mouth gap keeps the wide flange end
  away from the opening instead of hugging it like a cut-off wing.
* **Seven radial I-beams** (web + bottom flange) from the hub collar to the ring
  girder; the eighth direction is the hatch.
* **Hatch-flank ribs** (two light I-beams) run between the head and the ring
  girder and die into the hatch under-flange through **I-section doubler shoes**
  (a web cap plus a bottom-flange cap, bolted). The shoe hides the rib's cut and
  bridges the 25–45 mm gap.
* **Wall gussets** under the girder taper to a formed foot; they touch the liner
  instead of hanging 55 mm inside the wall.
* **Hub**: an open collar with a recessed, bolted inspection cover and a small
  drain boss.
* **Rolled rim**: a bottom bevel from the side wall to the under face and a thin
  under-rim lip with its own bolt row.
* **Hatch under-flange**: a 62 mm return flange under the deck along the whole
  cut, with a bolt row; from below the hatch is a framed opening, not a cut hole.
* **One cable conduit** with three clamps, two end brackets and a light cover
  strip, plus a small data plate opposite, both between beams.

## Physics

* `PartMetrics.Radius` is the **bore radius** (the plate's outer edge), not a body
  of revolution. The pivot is the ring centre at deck height; the deck top is
  local `y = 0` and the plate hangs down by one deck thickness.
* `PhysicsCenterLocal.x` is the **opposite** of the hatch centroid
  (`FloorMesh.CenterRadius`), so the mass centre is slightly away from the hatch.
  A full disc without a hatch would be 0.
* The flight definition is a **cylinder of the bore radius** for inertia only:
  `InertiaOnly = true`, `PlayerPassthrough = true`. A solid contact-zone proxy
  would seal the hatch and the bore.
* Player collision is two layers of flat `BoxCollider` cells at `y = 0`:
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
their real colour and the coin grip is visible in the inventory portrait. The
procedural `PartIcons.DrawFloor` is the fallback top-down icon.

## Gotchas

* Use the **bore radius**, not `HullRingMinRadius` (0.30 m is the ring's outer
  radius; a 0.6 m ring has a much smaller bore).
* **Angle is rotation, radius is mesh.** Changing the hatch angle must not
  rebuild the mesh; changing the radius must.
* `FloorHole` / `FloorAngle` are saved in blueprints and history; do not drop
  them when adding another radial part.
* The floor's collision is a decomposition into flat boxes, not one solid body.
  Do not replace it with a single convex/MeshCollider: it would close the hatch
  and the bore, the same trap as the shelf's `InertiaOnly` proxy.
* **The cut path's normals point INTO the opening.** `BuildCutPath` returns
  `inward`; the painted stripe is on the deck, so it must be offset by
  `-inward`. The first cut offset the stripe by `+inward`, which put the whole
  band 5–10.5 cm out over the void — the ochre ribbon hanging in the hatch
  (reported twice). The stripe now starts exactly at the trim edge
  (`SafetyInner = TrimWidth`), is only 0.8 mm proud and stops
  `SafetyEndMargin = 0.10 m` short of the wall at the mouth.
* **Never size a polar collision cell by its mid radius.** The chord at `rMid`
  is shorter than the required chord at `r1`, so adjacent cells diverge and open
  radial cracks; the first grid left 11 % of the deck unsupported and felt
  "crooked". Use `r1 × sin(step/2)` (with a small overlap). The hatch lip is
  a separate row of boxes whose inner face sits under the 50 mm trim.
* **The rim bevel, rim lip and ring girder are interrupted at the mouth.** A
  full 360° band bridges the keyhole mouth at the bottom of the plate and turns
  the walk-through hatch into a 38 mm toe-catcher. They stop at
  `MouthHalfAngle + 0.10`; the bolt loops skip the same arc. (The outer wall and
  top trim stop at the cut itself — they are above the understructure and do
  not bridge the opening.)
* **Lip boxes need ~17 mm of end overlap.** Neighbouring chord boxes meet at an
  angle; without the overlap their outer corners leave a ~2 cm radial sliver at
  every seam, 17 cm from the cut. The 34 mm extension closes it.
* **Never end an understructure member in a bare cross-section in view.** The
  first underside pass left the two hatch-flank ribs sawn off 10 cm from the
  hole and the T-ring girder open at the mouth — "эти детали тупо обрезаются".
  Every exposed end is now closed: T-section girder end plates (web + flange
  caps), rib shoes matching the rib's I-section (welded to the hatch
  under-flange), tapered gusset feet, conduit end brackets. A member that dies
  inside another member (radials into the girder, beams into the hub collar)
  needs no cap; check the ends that are in open air from below.
* **A capped girder end that hugs the hatch still reads as a cut.** The mouth
  gap is `MouthHalfAngle + 0.10 rad`, not `+ 0.03`: the extra ~0.24 m moves the
  wide bottom flange away from the opening. The bolts on the rim lip and the
  girder use the same gap, or they float in the opening.
* **The underside must not flicker.** Understructure tops (ring girder, hub,
  I-beams) sit 1.5 mm *below* the deck underside, and `AddQuadAuto` flips
  box/bolt quads against their explicit normal. A beam top coplanar with the deck
  bottom, or a box top winding left unflipped, makes the beam face front-facing
  from below and z-fights the deck — the "everything under the floor flickers"
  report. The underside skin is submesh 0 (same satin sheet as the top); the
  structure is submesh 1, so there is no fifth material to wire through
  `ProceduralFloor`, the ghost paint or the preview.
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
* `AgentScripts/FloorSceneProbe.cs` — a temporary lit ring + floor above the pad
  for a Play-mode `capture_game_view` shot; `Build`/`Cleanup`.
* In game: place a ring, take the floor from the catalog, aim at the inner wall,
  click for the default plate, then hold RMB and drag left/right and up/down.
