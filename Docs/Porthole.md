# Porthole — the M-11 armoured window on a hull ring

`PartKind.Porthole` (M-11, `Иллюминатор верхний M-11`) is a real catalog part:
a bolted plate with an armoured glass dome in the centre that installs on the
top of a stack instead of the flat M-08 lid. It has mass, goes into blueprints,
launch history and ΔV, and is removed with the part below it.

`ProceduralPorthole` (`Assets/_Project/Scripts/Spacecraft/Parts/`) takes every
size and material from the catalog part (or from a `Host` ring, kept for the
auto-fit path) and builds the mesh and the convex prism collider.
`PortholeMesh` is the geometry generator; 6 submeshes: plate, ceiling liner,
steel (flange, bolts, piers, ribs), gasket, glass, armour.

## M-11 as a catalog part

* The card lives in the inventory next to M-08 (the same `InTab` group).
  **Aim anywhere at the top of the stack** — `PartCatalog.IsCap(kind)` makes
  the generous `TryFindTopNodeAim` work exactly as for the M-08 lid. RMB
  installs the porthole on that node; its plate takes the host top radius.
* **Two settings in hand** (LMB held, `SpacecraftBuilder.StackShape.cs`,
  `HasLeftShapeDrag(PartKind.Porthole)`):
  * **←/→ — glass diameter**, 0.1 m per step. The pending glass radius lives in
    `stackPendingRadius` (shared with the tank/separator drag, reset on slot
    change, kept after installation like the other shapes); step math is
    `ComputePortholeGlass` (`SpacecraftBuilder.Porthole.cs`).
  * **↑/↓ — cone angle** (steepness of the steel surround), 5° per step,
    clamped to 10°…60°, default 30°. The pending angle lives in
    `stackPendingAngle` (degrees, reset with the shape); step math is
    `ComputePortholeBezel`.
  * The HUD shows both readouts (`ОКНО Ø` and `УГОЛ КОНУСА`) while dragging.
  * **The dome curvature never changes**: the glass rise is always
    `DomeRatio (0.4) × glass radius`, independent of the cone angle.
* **Height is not a setting.** Height and mass follow the glass and the cone
  angle: the whole top is a steel cone from the plate edge to the glass rim,
  so a smaller window or a steeper angle gives a taller, heavier "nose cone";
  a larger window or a shallower angle gives a lower, wider cap.
* `PartCatalog.PortholeGlassRange(radius, out min, out max, hostKind)` clamps
  the glass so it stays inside the ring's spigot channel and the bronze
  collar clears the mounting-bolt washers. At Ø 3 m (plain M-05), 30°: glass
  Ø 0.30 … Ø 2.69 m (default Ø 1.65 m), height 0.703 … 0.899 m (0.783 m at
  the default glass), mass 1034 … 1271 kg (default 1033 kg). Same window
  (Ø 1.65 m) at 10° / 30° / 45° / 60°: height 0.515 / 0.783 / 1.065 /
  1.553 m, mass 970 / 1033 / 1151 / 1420 kg. A Ø 1.2 m ring spans
  Ø 0.30 … Ø 0.89 m
  (Ø 0.87 m on a glazed M-05W: its wall is 10 mm thicker, so the spigot
  channel is narrower). On the smallest Ø 0.6 m ring the channel leaves a
  single size (Ø 0.29 m).
* **The glass radius is stored in `PlacedPart.FloorHole` and the cone angle
  (degrees) in `PlacedPart.FloorAngle`** — the existing floor hatch fields
  (blueprints and history already save both). `AddPart` re-clamps both
  (`ClampPortholeGlass`, `ClampPortholeBezel`), re-measures `Metrics` (height
  and mass) and stores it in `SizeA/SizeB` like any part. `IsPlausiblePart`
  accepts the new kind through `PartKind.Porthole` (the enum's last value).
* The pivot is the gasket face (bottom) on the host's top node; the part is a
  normal stack part: it occupies `TopOccupied`, so an `Always` auto lid stands
  down on that ring, removing the ring removes the porthole, and MMB rotation
  works (`SupportsTiltRotation` includes it). FloorHole and FloorAngle are
  carried through `CaptureBlueprint` / `ApplyBlueprint` and undo snapshots.

## Geometry (`PortholeMesh`)

* **Plate** — the M-08 sandwich: rubber gasket ring on the ring's channel, a
  spigot entering the channel, chamfered aluminium outer rim. There is **no
  flat top face**: the aluminium top chamfer ends right where the steel cone
  starts (`FlangeOuter = Outer − TopChamfer`).
* **Conical top** — the entire area around the window is one sloped steel
  frustum, like a rocket nose cone with the window at its tip: a 4 mm base
  skirt (`FlangeSkirt`), then a slope of `BezelDegrees` (`BezelSlopeFor =
  tan(angle)`; player-set 10°…60°, default 30°) from the plate edge up to the
  6 mm top lip at `glass + BezelLip`. The cone height is
  `(FlangeOuter − glass − BezelLip) × tan(BezelDegrees)`, so the smaller the
  window or the steeper the angle, the taller the cone;
  `EdgeY = Top + FlangeRise − 0.010`. The 32 mounting bolts sit on the lower
  slope (`BezelY`) and a dense ring of small bezel bolts on the upper slope
  around the collar only when it fits between the collar and the mounting-bolt
  washers; every bolt is built with `PrismAlong`, perpendicular to the slope
  (axis = slope normal), so washers sit flush at any angle.
* **Glass** — a moderately domed spherical shell (`DomeRatio = 0.4`, 24 mm
  laminated) with an inner and an outer surface, edge face and a rubber lip
  under the bezel lip. Transparent `HullRingWindowGlass` (no shadow caster).
* **Armour** — a bronze `PortholeArmor` cage embedded in the outer glass
  surface: a central hub (a closed boss with chamfered top and bottom; its
  underside face, normal down, is what the cabin sees through the glass — a
  round pad where all meridians enter; without it the single-sided hub
  cylinder reads as a hole at the meridian junction), an even number (6–16) of
  meridians, 1–3 parallel rings, and a thicker collar (`CollarRib = 1.4 ×
  RibRadius`) that **crowns the conical bezel** at the glass rim. Its centre
  sits `0.70 × CollarRib` outside the glass edge and `0.35 × CollarRib`
  above the cone surface at that radius (computed from `BezelY`, so the
  embedding does not depend on the cone angle), so its lower half is embedded
  in the cone slope and glass (no gap above the plate at any angle). Every meridian runs past the glass edge by
  one rib radius (`theta + rib / rt`) into that collar and the cone, so the
  open tube ends are buried in metal — no rod tips end in the air.
* **Inner wall (cabin)** — there is **no flat ceiling and no vertical reveal
  tube**: the cabin-facing face is a sloped funnel (the underside of the cone)
  from the spigot lip at `SpigotInner`, `y = 0`, straight up to the glass edge
  at `glass`, `EdgeY`. Its first 15 % of radial span next to the glass
  (`FunnelSteelShare`) is the steel reveal (`HullRingWindowFrame`), the rest
  is the cabin liner (`HullRingLiner`, the ring interior paint); normals face
  inward and down into the funnel, so the cone cavity is open and the crew can
  enter it from the cabin up to the glass and the dome. The old radial ribs
  under a flat plate are gone.
* **Collider** — the real body as a set of **convex** hulls
  (`PortholeMesh.FillColliders(shape, List<Mesh>)`, owned by
  `ProceduralPorthole` on a `PortholeCollision` child, one `MeshCollider` per
  hull):
  * **ring** — angular sectors of the plate + cone profile: from the funnel
    base at `SpigotInner`, `y = 0`, to the plate edge, outer wall, plate top,
    straight slope to the glass lip, then the **funnel wall** back down to
    `SpigotInner` (no flat bottom under the funnel: the cavity inside it is
    empty);
  * **dome** — sectors × meridian bands of the spherical shell between the
    inner glass sphere (`SphereRadius − GlassThickness`) and the outer armour
    radius (`SphereRadius + 1.55·RibRadius`), exact knuckle at the crown;
  * **hub** — 12-gon prism from the outer crown to the full `Height`.
  Everything comes from `Measure(shape)`: the opening radius is the glass
  radius, the cone slope follows the bezel angle up to `EdgeY`, and the dome
  depth follows the glass radius, so the collider grows and shrinks with the
  player's two settings. The funnel interior and the dome cavity are **free
  space from the cabin** (the crew can enter the funnel up to the glass and is
  stopped by the funnel wall and the dome's inner surface), while the shell
  stays closed from outside. Sector count is chosen
  so the plate chord is ≤ 1–3 cm (`ColliderSectors`, 12–40, multiple of 4);
  dome bands keep the meridian chord near 1 cm, capped at 96 dome hulls
  (`MaxDomePieces`). At Ø 3 m / default glass / 30°: 24 sectors, 3 bands →
  24 ring + 72 dome + 1 hub = 97 hulls, ≤ ~1.4 cm chord error. All hulls are
  convex because `Physics.ComputePenetration` (walking and EVA) ignores
  non-convex `MeshCollider`s; neighbours share exact faces (no gaps).
  `ProceduralPorthole.RefreshCollider` reuses the meshes and components, skips
  a re-cook when the shape signature is unchanged, and nulls `sharedMesh`
  before `convex = true` then assigns the hull (the M-08 gotcha: otherwise
  PhysX cooks a stale or display mesh and logs the 256-polygon warning).

## Materials

Created on demand by `PartCatalog.EnsurePortholeMaterials()` from the shared
M-05 set: `HullRingHull` (plate), `HullRingLiner` (inner funnel / cabin
liner), `HullRingWindowFrame` (steel cone, bolts, steel reveal band around the
glass), `HullRingWindowGasket`
(gasket), `HullRingWindowGlass` (glass) and `PortholeArmor` (bronze, metallic
1, smoothness 0.52).

## Verification

* `AgentScripts/PortholeProbe.cs` (edit mode, `run_script`):
  * `Metrics` — range/default/height/mass for Ø 0.6…10 m rings and the M-05W
    channel. Expected `RESULT=PASS`.
  * `Mesh` — vertex/normal/UV/index integrity, bounds = plate diameter and
    `Height`, hub underside present (axis vertex at the hub bottom with a
    downward normal), `FillColliders` hulls (≥ 20 pieces, vertices outside the
    funnel and the inner dome sphere, bounds top = `Height`, funnel base/top
    and inner-dome vertices present, no flat floor under the funnel, mesh
    reuse), **inner funnel in the display mesh** (ceiling-liner and steel
    vertices on the funnel line with inward/down normals; no flat ceiling
    vertices at `y = 0` and no vertical reveal at the glass radius), mesh
    reuse, ring extremes. Expected `RESULT=PASS`.
  * `Part` — `AddPart` on a ring: parent link, `FloorHole` = glass,
    `FloorAngle` = cone angle, metrics, 6 submeshes/materials, convex collider
    set on the `PortholeCollision` child (all convex/enabled, root has no
    `MeshCollider`), collider top = `Height` and changes with glass+angle,
    clamping out-of-range glass and angle, no auto lid under `Always`,
    blueprint DTO, left-drag glass (`0.1 m`) and angle (`5°`) math and ring
    removal. Expected `RESULT=PASS`.
* `AgentScripts/PortholePlayProbe.cs` (Play mode, `run_script`): the real
  builder: aim at ring top → ghost is `ProceduralPorthole` with default glass
  and 30° and no colliders → pending angle 45° changes ghost and height →
  pending glass changes ghost and height → oversized drags clamp (glass to
  host max, angle to 60°) → `PlaceGhostedPart` → placed hull set → physics
  queries: a 0.22 m capsule stands in the funnel and the dome cavity is free,
  the plate ring and the glass shell are solid, the funnel wall is solid and
  the space inside it is open → blueprint round-trip keeps
  the glass diameter and cone angle → ring removal takes the porthole.
  Expected `PASS failures=0`.
* `AgentScripts/PortholeShot.cs` (edit mode): offscreen studio renders
  (`Screenshots/porthole_row.png`, `porthole_close.png`, `porthole_rim.png`,
  `porthole_inside.png`, `porthole_angles.png`) with min/default/max glass and
  the glazed host, plus the default glass at 10° / 30° / 45° / 60°;
  `porthole_inside.png` is the view from the cabin: the sloped inner funnel
  (liner + steel band) rising from the ring bore to the window, no flat ceiling;
  `porthole_rim.png` is the low close-up of the max-glass rim where the
  collar sits on the cone and the meridians run into it.
