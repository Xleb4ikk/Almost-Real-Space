# Hull cap — the M-08 lid on a hull ring

Two things share the geometry in `HullCapMesh`:

* **M-08 `PartKind.HullCap`** — a real catalog part: a bolted aluminium lid the
  player installs on the free top end of a ring. It has mass, goes into
  blueprints, launch history and ΔV, and is removed with its ring.
* **The launch-only lid** (`HullCapMode`) — a massless fitting the builder
  mounts itself when physics comes on, so a finished capsule is closed even if
  the player never installed an M-08. It is removed on return to the pad.

Both use `ProceduralHullCap` (`Assets/_Project/Scripts/Spacecraft/Parts/`), which
takes every size and material from the ring and builds the mesh and the convex
prism collider. `HullCapMesh` is the geometry generator; 4 submeshes: plate,
ceiling liner, steel (hatch, bolts, ribs), rubber gasket.

## M-08 as a catalog part

* The card is in the inventory (ПРОЧЕЕ). **Aim at the top of the stack** — the
  nearest free top in front of the reticle is highlighted, and the ghost takes
  the diameter of the part below. RMB installs it on that node. This works on a
  hull ring, a tank, a separator or the capsule: the lid is a universal cap.
* **Aim assist, not a node hunt.** `BuildMath.TryFindTopNodeAim` accepts either
  the ray crossing the part's top plane inside its top radius (looking down into
  a wide bore) or the axis node lying within that radius of the ray (aiming at
  the rim from the side). The strict `TryFindSnap` cone (a few centimetres at
  build range) is only a fallback. Without this a 3 m ring's centre — a point in
  empty air above the bore — had to be under the crosshair exactly.
* **There is no diameter of its own.** The part is a stack part whose parent is
  the part below; `UpdatePlacement` measures it from
  `host.Metrics.TopRadius`. The slot preset (Ø 3 m) is only the card/hotbar demo
  size and the size used when the lid is placed on the pad. On the glazed M-05W
  the wall is 10 mm thicker, so `AddPart` re-fits the cap's spigot and ceiling
  liner to `HullRingWallThickness(host)`.
* The pivot is the lid's **bottom** (the gasket face on the part's top node);
  `PartMetrics.Height` is the lid thickness (`0.022 + r · 0.012`, clamped
  30–80 mm). Mass is `HullCapMesh.EstimateMassKg` (~125 kg at Ø 3 m) and **is**
  summed by `BuildMath.TotalMass` / ΔV like any other part.
* The lid is a normal stack part: it takes the top node (`TopOccupied`), so the
  auto lid stands down and another stack part would snap on the lid. Removing
  the part below removes the lid (`RemoveAt` treats M-08 like shelves and
  floors). Blueprints and history store it as a usual part; the M-05W bore is
  re-derived from the parent on load.
* The visual is a standalone `ProceduralHullCap` with no `Host`; materials come
  from the shared M-05 set (`HullRingHull/Liner/Steel/WindowGasket`). The ghost
  is built with `withCollider: false`; the placed part owns a convex 32-gon
  prism from `y = 0` to `y = Thickness`.

## The launch-only lid (`SpacecraftBuilder.HullCap.cs`)

`SpacecraftBuilder.HullCaps` (`HullCapMode`):

* **OnLaunch** (default) — the lid is mounted when physics comes on
  (`HullCapsForLaunch`, in `EnterFlightAt` after the welds and before
  `SetPartColliders`/`SaveLaunchSnapshot`) and removed when the craft returns to
  the pad (`HullCapsAfterFlight`). In build mode the top stays open, so the
  player can drop in from above.
* **Always** — a lid is there in build mode too.
* **Off** — never.

`RefreshHullCaps` decides per ring whether the launch lid is needed: the ring's
top node must be free (`JoinTop == false`, `TopOccupied == false`, and nothing
standing on the top plane inside `Metrics.Radius · 0.5`; shelves/floors lie
inside the ring and do not count). It runs at the end of `RefreshHullRingJoins`,
so stacking a ring or tank removes the lid below by itself. An installed M-08
occupies the top node, so the launch lid is not added on that ring.

A **chair** whose top stands above the ring's rim also blocks the launch lid
(`IsHullRingTopFree`): the ring is left open instead of putting the plate
through the backrest. An M-08 installed later is refused on such a ring
(`CheckPlacement`: `кресло выше торца кольца`), since the fixed lid cannot
clear the seated operator.

The fitting is a child of the ring named `HullCap`, with `HideFlags.DontSave`;
it is not serialized into a scene or a blueprint. `ProceduralHullCap.Mount` is
idempotent (fit + rebuild instead of a second lid), and `Unmount` detaches it
immediately so the same-frame `GetComponentsInChildren` does not see it.

## Model

`HullCapMesh` builds an aluminium plate with a chamfered edge, a bolt band on the
ring's own bolt circle, a recessed field with a raised bead, and a round steel
hatch with a boss handle in a black rubber seal. Under the plate, cabin side: a
gasket ring (the dark seam), a spigot entering the ring's channel, and a ceiling
liner with a hub, an annular beam at 55 % radius and eight radial ribs. UVs are
metric (`TextureMetersPerTile`, handed down from the ring).

Everything follows `HullCapShape`: radius, flange overhang, bore radius, segment
count, bolt count. A 0.6 m ring and a 10 m ring use the same code; `Measure`
derives `HullCapDims` once, so mesh, collider and mass cannot drift.

## Gotchas

* **Order matters in `RefreshCollider`.** A `MeshCollider` added to the lid's
  GameObject inherits the `MeshFilter` display mesh (≈ 11 k vertices). Setting
  `convex = true` on it makes PhysX log *"Couldn't create a Convex Mesh … maximum
  polygons limit (256). The partial hull will be used"* and cook a throw-away
  hull. The code nulls `sharedMesh` first, then enables `convex`, then assigns the
  32-gon prism.
* **`RecaptureHullRingRenderers` is part of mounting the launch lid.** The ring's
  `PartVisual.Renderers` list was captured at creation; the lid is a child added
  later, so the list and the natural materials are re-captured after mount and
  after unmount. Selection/delete highlight then paints the lid with the ring.
* **The launch lid is transient.** It is never serialized; a scene reload or a
  blueprint load starts with no lids until the next launch (or `Always` refresh).
* **The M-08 is a part, the launch lid is not.** They look the same, but only the
  M-08 has mass, a parent link, and blueprint/history data. Do not give the
  fitting a `PartKind`; do not make the part massless.

## Verification

`AgentScripts/HullCapPreviewProbe.cs` (ephemeral `run_script`, no domain reload):

* `Logic` — an uninitialized builder with one ring visual, drives the launch-lid
  rules: mount at launch, removal under a tank on the top node, restore when the
  tank goes, removal on return to build, `Always`, `Off`. Expected:
  `mountedAtLaunch=True removedUnderTank=True restored=True removedInBuild=True mountedAlways=True removedOff=True`.
* `Part` — the M-08 as a catalog part through `AddPart`: parent link, no launch
  lid on an occupied top, radius/bore from the ring, 4-submesh renderer, convex
  collider, mass, the top-node pose, and ring removal taking the lid. Expected:
  `parented=True noAutoLid=True geometry=True renderer=True collider=True mass=True(...) onTop=True ringTakesLid=True`.
* `AimTest` — the generous top aim in isolation: looking down into a 3 m ring's
  bore and aiming at the rim from the side both snap to the ring's top, while a
  ray that misses the ring and an occupied top do not. Expected:
  `top=True side=True miss=True occupied=True`.
* `ShowAt x y z` — builds two ring stacks (plain M-05 pair and a glazed M-05W
  ring) with lids in a throw-away additive scene and frames the Scene view;
  `Aim` re-frames, `Close` discards the scene.
