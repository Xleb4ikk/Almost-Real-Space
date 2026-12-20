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
* **The player changes only the glass diameter** — LMB held ←/→ in hand
  (`SpacecraftBuilder.StackShape.cs`, `HasLeftShapeDrag(PartKind.Porthole)`),
  0.1 m per step on the **diameter**. The pending glass radius lives in
  `stackPendingRadius` (shared with the tank/separator drag, reset on slot
  change, kept after installation like the other shapes) and the step math is
  `SpacecraftBuilder.Porthole.cs` (`ComputePortholeGlass`).
* **Height is not a setting.** The dome rise is `DomeRatio (0.4) × glass
  radius`; the flange, pier ribs, hub and total `Metrics.Height` all follow
  the glass. A larger window is a taller dome and a heavier part.
* `PartCatalog.PortholeGlassRange(radius, out min, out max, hostKind)` clamps
  the glass so the flange never reaches the plate bolts and the glass edge
  stays inside the ring's spigot channel. At Ø 3 m (plain M-05): glass
  Ø 0.30 … Ø 2.62 m (default Ø 1.65 m), height 0.140 … 0.619 m, mass
  141 … 1212 kg (default 500 kg). A Ø 1.2 m ring spans Ø 0.30 … Ø 0.89 m
  (Ø 0.87 m on a glazed M-05W: its wall is 10 mm thicker, so the spigot
  channel is narrower). On the smallest Ø 0.6 m ring the channel leaves a
  single size (Ø 0.29 m).
* **The glass radius is stored in `PlacedPart.FloorHole`** — the existing
  "floor hatch radius" field (blueprints and history already save it).
  `AddPart` re-clamps it for the actual host (`ClampPortholeGlass`), re-measures
  `Metrics` (height and mass) and stores it in `SizeA/SizeB` like any part.
  `IsPlausiblePart` accepts the new kind through `PartKind.Porthole`
  (the enum's last value).
* The pivot is the gasket face (bottom) on the host's top node; the part is a
  normal stack part: it occupies `TopOccupied`, so an `Always` auto lid stands
  down on that ring, removing the ring removes the porthole, and MMB rotation
  works (`SupportsTiltRotation` includes it). FloorHole is carried through
  `CaptureBlueprint` / `ApplyBlueprint`.

## Geometry (`PortholeMesh`)

* **Plate** — the M-08 sandwich: rubber gasket ring on the ring's channel, a
  spigot entering the channel, chamfered aluminium plate with bolts on the
  ring's bolt circle, plus a raised stiffening bead when there is room.
* **Flange** — a steel ring raised 16 mm above the plate around the opening,
  chamfered, with a dense ring of flange bolts (`~0.12 × flame width` heads).
* **Glass** — a moderately domed spherical shell (`DomeRatio = 0.4`, 24 mm
  laminated) with an inner and an outer surface, edge face and a rubber lip
  under the flange. Transparent `HullRingWindowGlass` (no shadow caster).
* **Armour** — a bronze `PortholeArmor` cage embedded in the outer glass
  surface: a central hub with a chamfered top, an even number (6–16) of
  meridians, 1–3 parallel rings, and a thicker collar (`CollarRib = 1.4 ×
  RibRadius`) that **rests on the steel flange** around the opening. Its
  centre sits `0.95 × CollarRib` outside the glass edge and `0.20 ×
  CollarRib` above the flange top, so the lower half is embedded in the
  flange (no gap above the plate). Every meridian runs past the glass edge by
  one rib radius (`theta + rib / rt`) into that collar and the flange, so the
  open tube ends are buried in metal — no rod tips end in the air.
* **Underside (cabin)** — ceiling liner around the opening, a steel reveal
  tube down to the glass edge, and radial steel ribs under the plate when the
  ring between glass and spigot has room.
* **Collider** — `HullCapMesh.FillCollider` convex 32-gon prism of the plate
  (glass is not walk-through). `ProceduralPorthole.RefreshCollider` nulls the
  mesh before `convex = true` (the M-08 gotcha: otherwise PhysX cooks the
  display mesh and logs the 256-polygon warning).

## Materials

Created on demand by `PartCatalog.EnsurePortholeMaterials()` from the shared
M-05 set: `HullRingHull` (plate), `HullRingLiner` (ceiling),
`HullRingWindowFrame` (steel flange/bolts/ribs), `HullRingWindowGasket`
(gasket), `HullRingWindowGlass` (glass) and `PortholeArmor` (bronze, metallic
1, smoothness 0.52).

## Verification

* `AgentScripts/PortholeProbe.cs` (edit mode, `run_script`):
  * `Metrics` — range/default/height/mass for Ø 0.6…10 m rings and the M-05W
    channel. Expected `RESULT=PASS`.
  * `Mesh` — vertex/normal/UV/index integrity, bounds = plate diameter and
    `Height`, collider prism, mesh reuse, ring extremes. Expected `RESULT=PASS`.
  * `Part` — `AddPart` on a ring: parent link, `FloorHole` = glass, metrics,
    6 submeshes/materials, convex collider, clamping out-of-range glass,
    no auto lid under `Always`, blueprint DTO, left-drag step math and ring
    removal. Expected `RESULT=PASS`.
* `AgentScripts/PortholePlayProbe.cs` (Play mode, `run_script`): the real
  builder: aim at ring top → ghost is `ProceduralPorthole` with default glass →
  pending glass changes ghost and height → oversized drag clamps to max →
  `PlaceGhostedPart` → blueprint round-trip keeps the glass diameter → ring
  removal takes the porthole. Expected `PASS failures=0`.
* `AgentScripts/PortholeShot.cs` (edit mode): offscreen studio renders
  (`Screenshots/porthole_row.png`, `porthole_close.png`, `porthole_rim.png`,
  `porthole_inside.png`) with min/default/max glass and the glazed host;
  `porthole_rim.png` is the low close-up of the max-glass rim where the
  collar sits on the flange and the meridians run into it.
