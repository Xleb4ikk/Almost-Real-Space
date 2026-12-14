# M-10 ladder — a service ladder on the hull, in the bore, hung from a deck

`PartKind.Ladder` is a real catalog part, not decoration: it has mass and inertia,
it goes into blueprints, launch history and ΔV, and it is removed together with
the part it is bolted to. Three files:

* `Assets/_Project/Scripts/Spacecraft/Parts/LadderMesh.cs` — geometry, mass,
  rung/bracket layout (`LadderMesh`, `LadderShape`, `LadderLayout`, `LadderMount`).
* `.../Spacecraft/Parts/ProceduralLadder.cs` — the visual component (reused mesh,
  five material slots).
* `Assets/_Project/Scripts/Building/LadderRules.cs` — placement rules, pure math
  (`LadderRules`, `LadderMountInfo`), plus
  `SpacecraftBuilder.Ladder.cs` (the gesture) and `PartCatalog.Ladder.cs`
  (metrics, materials, colliders).

## What it stands on

A ladder is bolted to a **cylinder** and may run along several parts while they
share the axis and the radius:

| Surface | Mode | Notes |
| --- | --- | --- |
| outer skin of an M-05/M-05W ring, a cylindrical tank, a separator | `Exterior` | plates follow the convex wall |
| bore of an M-05/M-05W ring | `Interior` | plates follow the concave liner |
| rim of the central hole of an M-06 deck | `DeckEdge` | bolted to the rim only, hangs into the hole |

`LadderRules.Chain` walks from the aimed level up and down through contiguous
same-radius parts (`ring → separator → tank`), so one ladder can cross a joint.
Engines, conical tanks, the capsule, fairings, RCS blocks and the floor plate’s
top are refused with a reason in the build HUD; a ladder standing on the same
angle is refused too.

## The gesture

The ladder length is **a position, not a size**: its foot lands on the floor, so
the aim has to travel while the button is held. This is the one part that keeps
the old "hold and drag" gesture on the RIGHT button (every other part is RMB
click to install, LMB drag to shape — see `Docs/Building.md`):

1. aim at the wall where one end of the ladder should be and **press RMB** — that
   point becomes the start of the ladder;
2. **keep RMB held and drag/look**: the other end follows the aim. The two aimed
   heights are sorted at every step — **the higher one is the landing, the lower
   one the foot** — so the ladder grows both ways: press low and pull up to the
   deck above, or press high and pull down to the floor. Rungs are spaced evenly
   over whatever length the drag gives, and the ghost turns red where the path is
   blocked;
3. release RMB — the ladder is installed. A lost button (menu, focus) drops the
   gesture instead of installing it.

The view is deliberately **not** held during this drag (`SyncDragLook` ignores
`ladderAim`): the ends follow the look.

## Rules that make it look right

* The **landing snaps to a deck top** (`Floor`/`Shelf`) of the same axis within
  0.30 m, otherwise to the 0.1 m build lattice anchored to the wall chain’s
  bottom. The **foot snaps onto a deck** that is solid under both foot plates
  (`DeckHoldsFoot`), and it can never go **below** the first such deck under the
  landing: aiming lower stops the ladder on that floor instead of burying the
  rails in it. A foot over a floor hatch is not carried by the deck, so the ladder
  keeps falling to the deck below.
* Against an **M-07 floor** at the landing the ladder turns itself onto the
  keyhole hatch (`SnapAngleToHatch`, ±0.45 rad), so the rails pass through the
  hole dead centre. A floor above the foot that is **not** crossed through its
  hatch blocks the ladder (`CheckPath`).
* A **deck edge** ladder takes its pivot radius from the hole rim
  (`bore − depth`) and its part-chain radius from the ring bore, so the chain
  still ends at the ring’s bottom. It is refused when the hole is smaller than
  Ø 1 m or when the ladder is wider than a short arc’s rim.
* Rungs are laid out by `LadderMesh.Layout`: a fixed ~0.30 m pitch **distributed
  evenly** over the available length, so a 2 m and a 6 m ladder both have even
  rung spacing instead of a stretched end. The top rung sits 0.28 m under the
  landing, the bottom one 0.30 m above the foot plates.
* Two ladders collide only when their **plan footprints** intersect
  (`LadderFramesOverlap`: rails 0.58 m wide, standoff 0.22 m, separating-axis
  test) and their vertical spans overlap. A plain 0.75 m distance between the wall
  points used to block a perfectly free spot 30° round a 1.5 m ring.
* **The ladder never moves the assembly bottom.** `BuildMath.VesselBottom` skips
  it: a ladder hangs under its landing and its foot is not the vessel’s lowest
  point.

## Model

`LadderMesh` builds five submeshes: anodised aluminium rails, aluminium rungs,
steel brackets/feet, bolt heads, safety-orange bands. The rails are lathed tubes
with a domed tip (dome and tube share normals, no seam); each rung has a weld
fillet at both ends; each bracket is a wall plate with four hex bolts, an arm and
a clamp collar around the rail; each foot is a plate with four bolts and a welded
collar.

The pivot is the wall contact line at **landing level**, local **+Z points at the
climber**, +X to the climber’s right. The part rotation carries the facing, so
turning the ladder never rebuilds the mesh; the wall plates’ `z` follows the wall
curvature (`LadderMesh.WallZ`: negative on a convex skin, positive in a bore),
which is what keeps a ladder on a 0.5 m ring from looking crooked. Width between
rails 0.54 m, standoff 0.20 m, grab rails 0.80 m over the landing, minimum 0.90 m
under it.

## Integration gotchas

* **Aim ray.** A body of revolution of the ladder’s metrics would be a 1.5 m
  cylinder that blocks everything inside the ring, so `BuildMath.RayPart` uses a
  fat AABB in the part frame (`RayLadder`) instead. Without it the 29 mm rungs
  would also be impossible to aim at for deletion.
* **Not a stack node.** The part is `Radial`: `OverlapsAny`, `TryFindSnap` and
  `TryFindTopNodeAim` skip it, and it never takes the host’s node. It is a child
  of the part it is bolted to: `RemoveAt` removes ladders parented to the removed
  part (a ring, a tank, a shelf) before the part itself goes.
* **Physics.** The ladder is `InertiaOnly`: the contact zone gives it inertia
  (a box of its bounds) but builds no collider. The placed visual carries two
  thin rail boxes (`BuildLadderColliders`) and `SetPartColliders` keeps them out
  of `VisualCovered`, so the player collides with the real rails in flight too.
* **Saves.** `PlacedPart.LadderMode` (0 skin, 1 bore, 2 deck rim) is stored in
  `BlueprintPart.LadderMode` and in the undo snapshot and its hash. Length,
  wall radius and grab height are in the metrics; the facing is the part
  rotation. Old files read 0 (exterior), which is what they had.

## Verification

* `AgentScripts/LadderProbe.cs` — `Rules()` (pure math, no scene) asserts the
  three mounts, the deck snap, the hatch turn, the foot-on-solid-deck rule, the
  blocked-floor rule and the refusals; `Show()` builds the three cases next to
  each other in a studio rig (`Shot(n)` re-frames, `Close` removes it) and prints
  the mesh numbers: rung pitch spread, width, wall-plate `z`, bounds centre.
* `AgentScripts/LadderPlayProbe.cs` — in Play mode through the real builder:
  exterior aim → ghost → "RMB press" → commit (kind, parent, mode, pivot on the
  wall, default length, no stack nodes, vessel bottom unchanged), removing the
  ring removes the ladder, interior aim on the bore, the engine refusal, the
  lost-button cancel, and a blueprint round-trip that keeps the mount mode and
  the facing.
