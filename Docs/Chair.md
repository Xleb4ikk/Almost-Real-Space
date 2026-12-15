# M-09 operator chair — imported interior furniture

`PartKind.Chair` is the M-09 operator chair: the imported `Operator_Chair.obj`
model standing on the deck inside an installed hull ring, with a **global**
(site-axis) orientation. It belongs to the same interior family as the M-06 arc
shelf ([Shelf.md](Shelf.md)) and the M-07 floor ([Floor.md](Floor.md)), but is
the first interior part that does **not** follow the wall circle: only the
wall-bound kinds listed in `PartCatalog.InteriorOrientation` (shelf, floor,
ladder, TV) turn with the aimed wall angle. Everything else — the chair and
future interior furniture — keeps the hand's global yaw and is turned in place
by MMB. Its footprint is fitted to the bore for that global orientation.

## Player flow

* Take the chair from the inventory (tab **ПРОЧЕЕ**) and aim at the **inner
  wall** of a hull ring from inside, or at a floor/shelf top. A ghost shows the
  chair on its deck; **RMB** places it.
* Aiming at the wall puts the chair near that wall spot; aiming at a deck puts
  it at the reticle point. In both cases the **global yaw** of the hand decides
  the facing (default +Z, site axes) — moving the aim around the ring never
  rotates it. MMB ←/→ turns the chair about its own vertical axis in 90° steps
  without moving the placement point.
* The whole rotated footprint (width × depth from the measured model bounds) is
  clamped inside the bore `ChairWallGap` (2 cm) off the liner: near the wall the
  pivot is pulled inward by the footprint's reach along the aimed direction, not
  by the old backrest-facing tangent.
* The deck is the **highest M-07 floor plate or M-06 shelf** of that ring at or
  below the aim. A shelf counts only when its sector fully carries the rotated
  footprint — corner angles inside the arc, corners between the inner edge and
  bore, and the closest footprint point clear of the central hole. Without a
  deck the chair stands on the ring's own bottom flange (the top of the part
  below).
* RMB again elsewhere on the same ring adds another chair (at least 0.92 m
  apart). Removing the ring removes its chairs. Blueprints, launch history and
  undo/redo keep the position and the global facing (the part rotation).

## Seating

A placed chair is sittable like the capsule's `CockpitSeat`: `ConfigureChairSeat`
(`SpacecraftBuilder.Chair.cs`) adds the component at runtime in `AddPart` (the
same placed-part path as the TV stack; ghosts, icons and previews never get it).
Its collider is the chair root's `BoxCollider`, so `PlayerController.UpdateFocus`
finds the `Interactable` on the same object; aiming at the chair shows the
existing white `InteractionHighlighter` outline and the `Сесть в кресло (E)`
prompt. E sits, E again (or looking away and pressing E) stands up.

* The `SeatAnchor` child sits at 1.15 m above the deck (the model cushion tops
  out at 0.54 m plus a 0.61 m torso — the camera's `SeatedEyeMeters`), with
  local +Z = the chair's up and `EyeHeightMeters = 1.15`, so the feet land on
  the deck. `LocalLookDirection` is the chair's +Z: after sitting the player
  faces where the chair faces and can look around freely.
* `StandOffsetMeters` is computed per chair, not hard-coded: four candidates
  around the chair box (front, both sides, back), each a player capsule plus
  8 cm clear of the measured Width/Depth, must stay inside the host ring's bore
  and on the same deck (an M-07 floor outside its hatch hole, an M-06 shelf
  inside its sector, or the ring's bottom flange). If the wall crowds all four,
  it steps toward the ring axis. Blueprints/undo recreate the seat
  deterministically from the part and its host ring.
* Removing the chair, undoing its placement or clearing the draft stands the
  player up first (`StandUpIfSeatedIn`), so the controller never keeps a
  destroyed anchor.

## Model

`Assets/_Project/Models/Parts/Chair/Operator_Chair.obj` (10 432 vertices,
2 388 faces) with seven material slots: charcoal frame (`Chair_Dark`), dark
pads (`Chair_Panel`), light shell (`Chair_Light`), metal (`Chair_Metal`), cyan
glow (`Chair_Glow`), red status strip (`Chair_Red`) and amber accents
(`Chair_Accent`). The archive comments are the axes contract: **1 unit = 1 m,
Y up, front +Z, pivot = floor centre**. The model is saved as
`Operator_Chair.prefab`; `PartCatalog.RegisterChair` measures it once at startup.

Mass is a placeholder like the capsule's: **34 kg**. The joint to the deck is
`4 · 10⁷ N`.

## Gotchas

* **The pivot is the pedestal floor centre, not the bounding-box centre.**
  `RegisterChair` recentres nothing in X/Z — a chair rotates about its own
  pedestal. `Metrics.Radius` is the widest horizontal reach (the backrest
  leans out to 0.475 m), not a body of revolution; the placement uses
  `BaseRadius` and `RearReach` separately.
* **The chair is `Radial = true`.** That keeps it out of stack snapping and the
  generic overlap tests. `AddPart` gives it `PhysicsCenterLocal = 0` — it is
  not an RCS block and must not take the saddle offset.
* **Orientation is a per-kind policy, not a placement default.** The local
  `Chair.cs` code calls `PartCatalog.InteriorYawDegrees(PartKind.Chair, …)`,
  which returns the hand yaw unchanged because `Chair` is `Global` in
  `PartCatalog.InteriorOrientation`. Future interior furniture added as a new
  `PartKind` gets `Global` automatically; only kinds explicitly put into the
  `Wall` switch (Shelf, Floor, Ladder, Tv) turn with the aimed wall angle.
  Footprint fit/shelf checks use the measured `Width`/`RearReach`/`FrontReach`
  rotated by that global yaw (`ChairWallPivotRadius`,
  `ChairFootprintOnShelf`, `ChairFootprintOverlapsShelf`).
* **The contact zone gets a real box.** `ToPartDefinitions` emits
  `PartShape.Box` of the measured width/depth/height with the bounds centre
  (slightly behind the pivot) as the body offset. Unlike the shelf it is not
  `InertiaOnly`: it is a small obstacle, not a deck across the bore.
* **The visual collider is one `BoxCollider`**, not a capsule: a capsule of the
  full height bulges into the bore and a 10k-vertex convex mesh is overkill. It
  carries `PlayerObstacleOnly` — furniture is a wall, not a step, so the player
  does not stand on the seat.
* **The ring's OPEN rim is not a ceiling.** The model is 1.40 m tall, but the
  chair may stand on a high M-07 floor and rise above the rim: the clearance is
  checked against the nearest **real** cover above the deck — an M-08 hull cap,
  a floor plate above, or an auto lid when `HullCaps = Always` (`ChairCeilingY`). With no cover
  the headroom is +∞ and the chair places; on a capped ring the HUD shows the
  measured headroom and asks to remove the lid or lower the floor. A Ø 3 m ring
  is the natural home, and a Ø < 2 m one is rejected because the chair cannot
  swing in.
* **A chair above the rim keeps an auto lid off its ring.**
  `IsHullRingTopFree` treats such a chair as blocking an auto lid
  (`HullCaps = Always`), so the lid is not mounted through the backrest — the ring stays open. Installing an
  M-08 on that ring is refused with `кресло выше торца кольца`; remove/re-place
  the chair lower (or the lid) to close the ring.
* **The deck follows the player, not the reticle.** When the camera is inside
  the ring, the chair stands on the surface under the player's feet (a floor
  plate or a shelf that carries its rotated footprint). Looking down through a
  floor hatch at a lower wall must not drop the chair to the ring bottom where
  another chair may already stand — that used to read as "место занято".
  Outside the ring the aim height chooses the deck.
* **The OBJ importer is part of the setup.** `ChairSetupTool`
  (`Galilego → Building → Chair M-09 → Install`) sets standard material import,
  1 unit = 1 m, no cameras/lights, creates the seven HDRP/Lit materials under
  `Assets/_Project/Materials/Parts/Chair`, remaps the slots, saves the prefab
  and assigns it to `SpacecraftBuilder.ChairPrefab` in `OutdoorsScene`. Re-run
  it after touching the OBJ or the palette; `Setup Scene` also rebinds the
  prefab.
* **One OBJ polygon is self-intersecting** (the model has 2 388 faces): the
  importer discards it and logs a warning. The silhouette and the material
  split are unaffected — it is an internal face, not a hole. Do not "fix" it by
  welding the mesh; the model is used as authored.
