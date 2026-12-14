# M-06 arc shelf — interior furniture on a hull ring

`PartKind.Shelf` is the M-06 arc shelf: a procedural annular sector mounted on the
**inner wall** of an installed hull ring (`PartKind.HullRing` / `HullRingWindow`).
The full-disc sibling with a keyhole hatch is the M-07 floor:
[Floor.md](Floor.md).

## Player flow

* Take the shelf from the inventory (hotbar slot 9 by default) and aim at the
  inner wall from inside the ring. A plain RMB click places the default **2 m arc,
  1 m deep** sector.
* Hold **LEFT** to size it live: **←/→** changes the arc length up to the complete
  ring; **↑/↓** changes the depth from the wall. The release **keeps the shape**
  (the shelf stays in hand and the aim keeps choosing the wall spot); the right
  click installs it. The view holds still for the whole drag (a
  `FirstPersonCamera` look hold, like the ring and glazing drags): the camera
  keeps the locked cursor, so the part is sized by the mouse without the aim
  swinging away.
* Depth is capped so the central service hole never becomes narrower than
  **Ø 1 m**. The HUD shows both the depth from the wall and the resulting hole.
* The host ring supplies the bore radius and the height comes from the aim point;
  the shelf is centred on the aimed wall angle.
* Removing the ring removes its shelves. Blueprint save/load and undo/redo keep
  the arc, depth and centre angle.

## Model

`ShelfMesh` builds a continuous anti-slip deck (no through-grooves: they read as
cut-through slits from above), a rounded trim bar around the free edge, a bolted
wall rail, longitudinal under-beams and radial brackets. Three submeshes: deck,
dark frame, bright bolts. The deck material uses a generated 0.5 m diamond-tread
tile so the tread keeps its physical size on a 2 m ledge and on a full 10 m deck
ring.

`PartMetrics.Radius` is the **bore radius** (the shelf's outer edge), not a body
of revolution. The body centre is carried by `PhysicsCenterLocal`
(`ShelfMeshCenterRadius`), and `PartDefinition.InertiaOnly` keeps the contact
zone from building a solid proxy prism over the whole bore. The player walks on
the chord boxes created by `BuildCatalog.BuildShelfColliders`; those colliders
stay visible in flight (`SetPartColliders` treats the shelf like the capsule and
the ring). The boxes' top is the deck (`y = 0`) and they reach the **bottom of
the rails** (`PartCatalog.DeckColliderDepth` reads the built mesh — 0.28 m on
the full ring), so the tray is solid from below too: with plate-thin boxes the
1.45 m capsule stopped with its eye (1.30 m) inside the rails and the deck could
be entered with the camera.

## Gotchas

* **The shelf is `Radial = true`.** That is what keeps it out of stack snapping
  and the generic overlap tests; it is not an RCS block. `AddPart` explicitly
  sets its `PhysicsCenterLocal` to the sector mid-radius — do not fall back to
  the RCS body offset.
* **Proxy bodies sit at the part centre, visuals at the pivot.** `VesselMirror`
  used to subtract only `Metrics.Center`, which shifted radial parts outward in
  the contact zone. It now subtracts `Metrics.Center` **and**
  `PhysicsCenterLocal` in the part frame. Keep that in step with
  `BuildMath.ToPartDefinitions`. The shelf's radial offset is the **centroid of
  the annular sector** (`ShelfMeshCenterRadius`), so a full deck ring has its
  mass on the axis, not at a mid-radius.
* **A radial sector cannot be a convex collider.** The visual uses chord boxes;
  the flight proxy is `InertiaOnly` (a tiny sphere) so it does not wall off the
  bore. A single `CapsuleCollider`/`MeshCollider` would fill the ring.
* **Short rings cannot host the shelf.** The rail/brackets reach ~0.28 m below
  the deck and the bottom flange is ~0.075 m tall; the mount rejects rings below
  0.44 m and keeps the deck at least 0.36 m above the ring base.
* **The full-ring shape is a different trim path.** `ShelfMesh` closes the trim
  as two circles for a 360° sector and as one U-shaped loop otherwise; end caps
  on the wall rail are suppressed for a full ring.
