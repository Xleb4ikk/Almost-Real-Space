# Building — connection feedback, eyedropper, history, vessel scheme

The build mode (`SpacecraftBuilder`, `BuilderUI`) places parts on a launch pad by
snapping them to free nodes of the draft. This pass makes the rules visible and
removes the two most common manual steps: translating a node diameter into a
tank size, and undoing a mistake by deleting parts one at a time.

## Placement model (unchanged)

* The centre ray + the reticle cone find free **nodes**: a part's top and bottom
  (`BuildMath.TryFindSnap`). One part per node.
* A second pass (`TryFindProximitySnap`) snaps an already-floating ghost whose
  footprint is over a free node, so a tank placed with a gap still lands on the
  engine below.
* `CheckPlacement` is still the single validity gate: pad footprint, height
  limit, site structures, part intersections, fairing shell.

## Controls — RMB installs, LMB sizes, MMB rotates

The three mouse buttons do one job each (`SpacecraftBuilder.UpdatePartDrag` /
`UpdateRotateDrag`):

* **RMB — install.** Places the part exactly as the ghost shows it (Alt+RMB
  deletes the aimed part, an empty hand seals/unseals an installed ring, a
  fairing section is added per click). It never drags anything any more.
* **LMB hold — size** (the parts that have sizes). ←/→ and ↑/↓ drive the part's
  own parameters; the **release keeps the shape**: the part stays in hand, the
  aim keeps choosing the position, the next RMB installs what the ghost shows.
* **MMB hold — rotate, for every part in hand.** One drag step is a FULL 90°,
  four positions around each axis: ←/→ yaws about the vertical axis, ↑/↓ tilts
  about the part's horizontal (local X) axis — the part really lies on its side.
  The commit distance is 4 axis units (40 px at 1080p) per quarter, scaled with
  screen height, so one comfortable swipe turns the part. A small movement
  before the commit does NOT change the strict pose: the ghost leans visually
  toward the next quarter (dead zone 8 %, then 0..8° ease-out) so the player
  sees the direction; releasing earlier settles the ghost back to the old
  strict pose. Crossing the threshold commits the quarter and the ghost animates
  smoothly to it (exponential settle, ~0.15 s). The ghost rotates about its
  visual centre, which stays anchored over the reticle cell / node; a pitched
  commit changes only the resting height, never the horizontal centre. The
  ghost stays the blue hologram until installation. A tilted stack part placed
  in free space is placed off the node grid (its rotated footprint and lowest
  side rest on the slab/air); aiming at a free node snaps it in ANY rotation
  (its axis aligns with the node's part, see below). M-07 hatch, wall-bound
  interior furniture (shelf, TV, ladder) and RCS use the 90° step around their
  host axis; the chair turns in place about its own vertical axis because its
  orientation is global (see **Interior furniture orientation** below). Vertical
  tilt applies to free stack parts: tank, separator, engine, capsule, hull
  ring, hull cap, fairing base. A **short MMB click** (no drag) still picks the
  aimed part into a hotbar slot — the pick is resolved on release so the same
  button can do both.

| Part in hand | LMB ←/→ | LMB ↑/↓ | MMB ←/→ (yaw) | MMB ↑/↓ (tilt) |
| --- | --- | --- | --- | --- |
| M-05 / M-05W hull ring | diameter (locked on a ring) | height | 90° about the axis (windows turn too) | 90° to the side (4 positions) |
| M-06 shelf | arc length | depth from the wall | 90° around the ring axis | — |
| M-07 floor | — | hatch size | hatch around the ring, 90° quarter steps | — |
| M-11 fuel tank | diameter (0.1 m) | length (0.1 m) | 90° about the axis | 90° to the side (4 positions) |
| separator | diameter (0.1 m) | — | 90° about the axis | 90° to the side (4 positions) |
| engine / Orion capsule / M-08 hull cap | — | — | 90° about the axis | 90° to the side (4 positions) |
| fairing plate | — | — | 90° about the axis | 90° to the side (4 positions) |
| RCS ring | — | — | 90° around the tank | — |
| chair | — | — | 90° in place (global yaw — never around the ring) | — |
| M-12 wall TV | — | — | 90° around the ring | — |
| M-10 ladder | — | — | 90° around the aimed part's axis | — |
| M-13 flight joystick | — | — | 90° in place (global yaw) | — |
| M-05W glazing (empty hand, aimed at the pane) | window share, 10 % | — | — | — |

**Interior furniture orientation — wall-bound vs global.** Inside a hull ring
only the kinds listed in `PartCatalog.InteriorOrientation` as `Wall` follow the
wall circumference: the M-06 shelf (arc centre), M-07 floor (hatch quarter), M-10
ladder (wall normal) and M-12 TV (bent panel) are built around the bore, so
their frame is driven by the aimed wall angle. Everything else defaults to
`Global`: the aimed wall spot chooses only the position, never the rotation;
the part keeps the hand's global (site-axis) yaw and MMB turns it in place.
`PartCatalog.InteriorYawDegrees(kind, wallAngle, globalYawDeg)` is the single
entry point (shelf/TV/chair and `AddPart` use it) — a new interior `PartKind`
gets `Global` for free and must be added to the `Wall` arm only when its mesh
really follows the bore. The M-09 chair is the first `Global` part
([Chair.md](Chair.md)): its rotated footprint is clamped inside the bore and
tested against shelves instead of the old wall-facing tangent radius.

The stack sizes use `SpacecraftBuilder.StackShape.cs`: pending tank/separator
sizes go through `MetricsForInHand()` so the ghost, the placement test and the
installed part see the dragged numbers. The rotation lives in
`SpacecraftBuilder.Rotate.cs`: `rotatePendingDeg` is the strict yaw quarter and
`rotatePendingPitchDeg` the strict horizontal tilt quarter; preview offsets and
the animated visual angles (`rotateVisualYawDeg`/`rotateVisualPitchDeg`) are
separate, so previews never leak into placement. `InHandRotation()` builds the
strict `Quaternion.Euler(pitch, yaw, 0)` for stack parts, hull rings and the
fairing base (stored in `PlacedPart.Rotation`, blueprints and history);
`VisualHandRotation()` drives ghosts. Free placement pivots the part so its
visual centre sits over the aimed grid cell (`FreePlacementPivot`), the ghost
root is positioned as `anchor − visualRotation·center` (`VisualGhostPosition`)
and the ground ring is centred on the same anchor. Installation snaps to the
strict pose and stores the exact pivot/metrics the ghost was validated with;
`FinishPlacementKeepShape` keeps the pending size, rotation and hatch/shelf
shape for the NEXT part in hand, while changing the selected slot still calls
`ResetPartShape` and returns to the slot preset. `EnsureOverlayMaterials`
recreates the runtime ghost paint if a script reload during Play dropped it, and
`PartVisual.SetMaterial` verifies the renderer still carries the paint before
skipping a repaint (a procedural ghost rebuilds itself in `OnEnable` and
rewrites natural materials when reactivated after a slot switch), so the ghost
stays blue until installed. shelf/TV/RCS shift their host angle by
the yaw offset (their ghost pose follows the animated visual yaw, their stored
angle/pose stays strict); the chair keeps its placement angle and turns only
its global yaw. **Snapping works in any rotation**: every part's free
top/bottom nodes follow its own rotation (`BuildMath.NodePoint`), and
`TryFindSnap` / `TryFindProximitySnap` take the ghost pose and return the
aligned pose (`BuildMath.SnapHit.Rotation` from `SnapRotationAligned`): the
ghost's axis is laid along the partner's axis so the two ends meet face to face
with the ghost's yaw kept as far as possible. A ring tipped on its side stacks
onto another tipped ring, a sideways ghost aimed at an upright node turns
upright onto it, an upright ghost aimed at a tilted node turns with the tilted
host, and the hull ring inherits the tilted host's diameter. The socket collar
follows the node axis (`BuilderFeedback.ShowSocket`), and coaxial tilted rings
join seamlessly into one horizontal tube (`RefreshHullRingJoins`). A tilted
rotation still uses the rotated bounds (`RotatedLocalMinY/MaxY`,
`RotatedFootprintInside`), overlap tests with a tilted part use OBB SAT
(`BuildMath.OverlapsAny`), the vessel bottom and HUD height use the rotated
bounds, a tilted hull ring does not take an auto lid, and the launch weld only
pulls upright stacks. The base quarter of the M-07 hatch is
locked for the rotation drag and snapped half-up (never `Mathf.Round`: banker's
rounding at 45° skipped every other quarter); the step threshold has hysteresis.
Both drags start as soon as the ghost is on screen — a red (blocked) node does
not stop resizing or turning — and installation keeps the pending shape and
angle for the next part in hand (only a selection change resets them to the
slot preset; `FinishPlacementKeepShape`). HUD readouts appear while a drag runs
(`ДЛИНА`/`Ø`/`ПОВОРОТ`, the stack readout shows `yaw / pitch`), and the build
plate only promises `ЛКМ — форма` for the kinds that actually have a left-drag
size. `AgentScripts/RotateProbe.cs` checks the 40 px quarter threshold, the
visual preview/animation, the tilted tank lying centred and blue on the pad,
size/pose preserved by installation and the next-part handover, and the
mounted-part quarter turns in Play mode. `AgentScripts/SnapRotationProbe.cs`
checks node/proximity snapping in any rotation: a tilted ring snapping onto a
tilted ring (and joining seamlessly), a tilted ghost aligning upright onto an
upright node, an upright ghost aligning sideways onto a tilted node, the bottom
node under a tilted part, proximity along a tilted axis and a generic stack
part installing linked to a tilted host.

**The M-10 ladder is the one exception to "RMB never drags".** Its length is not
a size but a position — the ends stand on the floor and the deck — so the aim
has to travel while the button is held: RMB on the wall starts it, the held drag
moves the other end (the higher of the two aimed heights is the landing, the
lower the foot), the release installs. Everything else (the wall/tank/deck
classification, the chain across parts, the hatch turn, the refusals) is in
[`Ladder.md`](Ladder.md).

The M-07 hatch turn is a rotation like any other, on the **held middle mouse
button**: the hatch has its own 90° quarter grid (the aimed wall spot chooses
the nearest quarter with deterministic half-up rounding, the base quarter is
locked for the drag; dragging right turns the hatch clockwise) and every other
part turns in 90° steps too (free stack parts also tilt by 90° on ↑/↓). LMB on
the floor only sizes the hatch. The shelf and floor
start their shape drag as soon as the host wall is aimed, even on a blocked (red)
level. Shapes and angles are dropped when the selection changes
(`SelectedPreset` setter → `ResetPartShape`) and after the part is installed.

## Build lattice — everything in 0.1 m cells (`BuildGrid`)

The player cannot place or size a part off the **0.1 m grid**. `BuildGrid.Step`
is the only step constant; everything below reads it.

* **Free placement.** A part dropped on the pad/site surface snaps X/Z to the
  site lattice and keeps Y on the surface it hit, so it rests exactly on the
  slab instead of hovering half a cell. A part placed in the air snaps X/Z and
  snaps Y to whole cells **above the pad under it** (`SnapFrom(padTop, …)`): 0 is
  the pad, 1 is 0.1 m up. Both stack paths (the generic one and the hull ring)
  and the fairing plate do this.
* **Anchored, not absolute, vertically.** The pad mesh is not obliged to sit on
  a round Y; anchoring the vertical lattice to the pad top means the first part
  still has exact contact and every 0.1 m part above it lands on a cell.
* **Sizes.** The size editors step 0.1 m (and 1 m on the coarse arrows), and
  now every left drag does too: hull ring height/diameter 0.1 m
  (`HullRingStepMeters`), shelf arc and depth 0.1 m, tank/separator diameter and
  tank length 0.1 m. M-07 hatch turn is 90° (middle-button rotation) and the
  fairing shell ring radius/height are 0.1 m. `BuilderUI.Nudge` keeps the
  typed/arrowed value on the same
  lattice. A size carried over from a fit or a blueprint is snapped on the
  first step, so a "1.37 m" ring becomes 1.4 m once the player touches it.
* **Furniture.** Shelf/floor deck height is a whole 0.1 m above the host ring's
  bottom (`TryFindShelfMount`); the chair sits at a whole 0.1 m from the ring
  axis; the hatch radius steps 0.05 m so the shown Ø moves in 0.1 m steps; the
  RCS ring height is a cell above the tank base
  (`RcsBlockPlacement.ClampHeight`, which keeps the physical half-height limit).
* **Never snapped:** a node pivot (a joint must stay exact), the Shift-fit
  diameter (it copies the partner's node radius), the fairing plate radius
  (the node's), the ring-on-ring inherited diameter, and blueprint/undo pivots
  (they restore what was saved). `TryFitHullRingHeight` rounds **down** to the
  lattice so a shrunk ring still fits.

The ghost snaps too: it follows the committed `pivot`, so what the player sees
is where the part lands.

`AgentScripts/BuildGridProbe.cs` asserts it in Play: it aims a tank at a clear
pad spot away from the draft (X/Z on the lattice, base exactly on the slab) and
straight up (Y a whole cell above the pad), then restores the camera. It places
nothing.

## What was added

### Socket collar and footprint ring (`BuilderFeedback.cs`)

* A snapped ghost shows a **pulsing four-arc collar** at the node it will take,
  at the node's own radius. Valid = mint green, blocked = red.
* A free (not snapped) ghost shows a **footprint ring** on the slab under it.
  Valid = blue, blocked = red.
* The collar is a thin torus, not a translucent disc: runtime transparent HDRP
  materials do not render their colour in this project, so the feedback is
  opaque HDRP/Unlit geometry (no shadows, no probes). This is the same reason
  the placement ghost itself is an opaque emissive "projection".

### Build HUD (`BuilderUI.DrawBuildHud`)

Beside the reticle, while a part is in hand:

* the part name;
* `● СТЫКОВКА · <target>` (green) or `● УСТАНОВКА НА ПЛОЩАДКУ` (blue) or
  `● НЕЛЬЗЯ · <reason>` (red);
* when connected, the two contacting diameters, e.g. `Ø 1.50 м → узел Ø 3.00 м`;
* if they differ and the part is a tank/separator:
  `Shift — подогнать`, or `подогнано` while Shift is held;
* the next actions.

The reason string comes from the `CheckPlacement(..., out reason)` overload; it
is only evaluated for the blocked case, so the extra string work is paid when
the player is actually looking at a red ghost.

### Shift-fit (`SpacecraftBuilder.FitMetricsToNode`)

Holding Shift while a tank/separator is snapped resizes the **contacting end**
to the partner's node radius:

* a cylinder changes diameter as a whole;
* a cone keeps its free end and follows the node with the touching end;
* the separator is a disc, so both faces follow.

The fitted metrics are what the ghost shows, what `CheckPlacement` tests and
what `AddPart` stores — there is no second "logical" size behind the visual.
Fairings already fitted their plate to the node and are left alone.

### Hull ring diameter: the preset off-ring, the host's on a ring

The M-05 / M-05W segment used to take its diameter from the host node and the
slot menu only offered the height. The diameter is now a preset value like the
tank's (slot RMB menu and the stats column: `Диаметр кольца`, 0.6–10 m; the
host is chosen on a 0.1 m grid, `HullRingMinRadius…MaxRadius`), **except** when
the ring is attached to another hull ring. The aim matches the ring's **axis
and position** to the node.

A ring stacked on another ring **inherits its diameter and locks it**
(`HullRingMetricsOn`): a hull stack must stay one tube, and a mismatched segment
would drop every seam. The lock is ring-on-ring only — on the pad and on a
non-ring host the preset's diameter is used and stays editable, so the field is
still the way to size the first ring of a new hull. `preset.DiameterSet` never
overrides a ring below; it only matters off-ring.

On a ring, the left-button size drag responds only to ↑/↓ (height): ←/→ is dead and the
reticle readout says `Ø 2,50 м · от кольца`. The size editors (`Диаметр кольца`
in the slot menu and the stats column) draw the inherited number with every
arrow disabled and `от кольца` in the range slot; the stats pill says
`· от кольца` instead of `· авто` / `· вручную`, and the 3D preview and mass
follow the live diameter (`BuilderUI.StatsMetrics`,
`SpacecraftBuilder.HullRingPlacementDiameterLocked`). Off-ring the same rows
behave as before: an arrow press sets `PartPreset.DiameterSet` and the pill
marks `авто` / `вручную`; re-picking the part from the catalog gives a fresh
default preset and automatic mode again.

A ring takes any free node under the reticle, top **or bottom**, so a stack can
also grow downwards; the curved seam logic is unchanged.

### Glazing width (M-05W, an installed ring)

The two windows take a **share of the circumference**:
`PlacedPart.WindowShare`, 0.10–0.90 in 0.10 steps (`PartCatalog
.HullRingWindowShare*`); the default 0.30 is the old 2 × 54°. Mass follows it
(`ProceduralHullRing.EstimateWindowMassKg`).

* **Aim.** Empty hand, crosshair straight into a pane: a green trim frames each
  window (`HullRingMesh.BuildWindowOutlineBand` — a flat band lying on the outer
  pane, inset 6 mm, 20 mm wide, unlit HDR green, double-sided). It is built from
  the same rounded-rect loop the mesh cut, so the corners are the frame's own and
  nothing floats. The pane is **not** repainted: the first version swapped the
  glass material and read as "the glass disappeared"; the second used a
  LineRenderer ribbon, whose miter and parallax broke the corners. The band
  follows the share live and hides as soon as the aim leaves. Aim and visual
  cannot disagree: `FindAimedHullRingIndex(out onGlass)` asks
  `HullRingMesh.IsGlassAt` with the same window layout the mesh was built from.
* **Drag.** LEFT held + ←/→ stretches or narrows the panes live in 10 % steps
  (same `MouseDelta` accumulation as the ring size drag); the reticle readout
  shows `СТЕКЛО 30 %` / `ДУГА 108°`. The release keeps the value.
* **The wall still seals.** Aiming at the metal and pressing RMB toggles the
  liner exactly as before — the glass is the only part that became a handle.

The window layout is share-aware: `WindowLayout.Create(radius, height, count,
share)` keeps a ≥ 12° metal bridge between the panes, so 90 % never merges them.

* Equal to the host's (`±3 mm`) — `RefreshHullRingJoins` drops both flanges and
  the pair reads as one tube.
* Different — the ring stands as a step: a wider collar or a narrower neck.
  `CylindersOverlap` treats the shared node plane as contact, not intersection,
  so the mismatch never blocks placement.

While the aim is dragged (LEFT held) both sizes are set in whole 0.1 m steps:
←/→ the diameter, ↑/↓ the height (`HullRingStepMeters`), starting from what the
ghost shows. On a ring ←/→ does nothing: the diameter is the host's and stays
the host's, so only the height changes. The drag accumulates
`PlayerInput.MouseDelta()` — the cursor is **locked** in build mode, so a cursor
position would never move — and shows `H 1,00 м` above the reticle and
`Ø 3,00 м` below it (`· от кольца` added while the diameter is locked). The
release keeps the size in `hullRingPendingDiameter` / `hullRingPendingHeight`;
the right click installs it and the next ring starts from the slot preset again.

**The view holds still while any of these drags runs.** The same delta that
sizes the part would otherwise turn the camera, and the aimed spot would swing
away from under the ghost mid-drag. `SpacecraftBuilder.SyncDragLook` takes a
`FirstPersonCamera` look hold while the LEFT button is held and `hullRingDrag`,
`hullRingGlassDrag`, `shelfDrag` or `floorDrag` is alive; the hold skips only
`ApplyMouse`, the cursor stays locked and `PlayerInput.MouseDelta()` keeps
feeding the part. It is one ref-counted claim (`SetLookHold`, sibling of the
cursor claims) and it is re-evaluated every frame, so any cancel path — physics
on, inventory opened, Alt, part removed, builder disabled — releases it on its
own, and the view resumes the moment the button comes up.

Do not extend the inheritance past rings: on a tank, a separator or the pad the
menu's number is the only way to size the first ring of a hull, and a silent
override would discard what the player just set.

### Eyedropper (middle mouse)

`SpacecraftBuilder.TryGetAimedPart` raycasts the draft analytically (centre ray,
fairing shells included) and `BuilderUI.PickAimedPart` puts a preset with the
part's frozen sizes into a free hotbar slot (or the current slot when all are
occupied). Picking a placed RCS block also restores its ring size; picking a
cone keeps both radii and the propellant load.

### Undo / redo (`SpacecraftBuilder.History.cs`)

`Ctrl+Z` / `Ctrl+Y` in build mode, plus two buttons on the scheme tab.

History is **snapshot based**. `HistoryTick` hashes every field that can change
in build mode (kind, pivot, metrics, parent link, node occupancy, group,
seal, fairing rings) once per frame; when the hash changes, the previous
snapshot is pushed. A whole RCS ring, a fairing section and "clear the pad" are
therefore one step. `RestoreSnapshot` rebuilds the part visuals from the
snapshot — parts are few, this runs only on an explicit undo, and it restores
parent links and node occupancy exactly instead of trying to invert every
deletion.

History is cleared when the draft becomes a flying vessel (the draft then
belongs to the flight rollback, not to the editor). Undoing a hull-ring drag
cancels the drag only; undoing a fairing section keeps the shell editor open on
the same part.

### Vessel scheme tab (`СХЕМА`)

The inventory's last tab lists the draft top-down instead of catalog cards:

* row = one stack part, or one RCS ring aggregated as `Блок РСУ ×N`;
* name, dimensions, mass, ring count;
* click a row to tint that part amber in the world (click again to clear);
* `×` removes the part (for a ring, the whole ring);
* `ОТМЕНИТЬ` / `ПОВТОРИТЬ` in the header;
* the footer `Очистить площадку` is a normal undoable change.

Rows are sorted by `Pivot.y` so the list reads like the rocket, independent of
the order the parts were placed.

## Verification recipe

1. Enter Play at the launch site, look at the stack.
2. Aim a smaller tank at the top node: the HUD must say `СТЫКОВКА` and
   `Ø … → узел Ø …`; the collar is green at the node radius.
3. Hold Shift: the ghost must grow to the node diameter and the HUD must say
   `подогнано`. Place it — the placed tank's diameter equals the node.
4. Middle-click the tank: a new hotbar slot gets the same preset and the
   `ВЗЯТО: …` plate appears above the hotbar.
5. Place a part, `Ctrl+Z` — the part is gone; `Ctrl+Y` — it is back.
6. Open `I → СХЕМА`: rows top-down, click tints a part, `×` deletes it.
7. RMB a hull-ring slot: `Диаметр кольца` (0.6–10 m) and `Высота кольца`. Set
   Ø5 m and aim at a Ø3 m tank top — the ghost is a collar; set Ø3 m — the ghost
   is flush and the placed pair loses its flanges.
8. Hold LEFT on a valid ring ghost and drag: ←/→ changes the diameter, ↑/↓ the
   height, each by 0.1 m from the number the ghost shows; `H` above the reticle
   and `Ø` below must tick with it. Release — the ghost keeps the size; a plain
   RMB now places the ring with exactly those numbers.
9. Set the slot to Ø5 m, place a ring on the pad, set the slot to Ø2 m and aim
   at the top of the placed ring: the ghost must be Ø5 m (inherited), while a
   ring placed on the pad still comes out Ø2 m.
10. With that ghost still on the ring, press «/» once: the row must read the
    inherited Ø5.0 m *before* the press, become Ø4.9 m, and the ghost must follow
    (`авто` → `вручную`). Aim at the pad — the same Ø4.9 m.
11. Aim at the *bottom* edge of the stack: the ghost hangs under it and the
    placement is valid, so a hull can grow downwards.
12. Aim a tank at empty pad: the ghost jumps in 0.1 m steps and its base stays
    on the slab; hold LEFT on a ring ghost and drag — `H` / `Ø` move by exactly
    0.1 m from the first step on, and a right click installs that size.

The feedback state is readable from code as `SpacecraftBuilder.Aim`
(`Visible/Connected/Valid/Fitted/CanFit/Name/TargetName/Diameter/NodeDiameter/
Reason`), which is also the easiest way to assert the interaction in a
play-mode probe.

## Blueprints (`B`)

The draft can be saved as a named blueprint, browsed in a separate hangar window
(a grid of 3D portraits; hover grows the card and starts the spin) and loaded back
in one undo step. Files live in `persistentDataPath/Blueprints`, plus a rolling
autosave. See **[Blueprints.md](Blueprints.md)** for the schema, the modal rules and
the preview rig.

## Center-of-mass marker (`CenterOfMassMarker`)

`ЦМ` chip beside the build summary, or the rebindable key `C`, toggle
`Galilego.Universe.CenterOfMassMarker`: a crisp sight at the point (dot + thin
ring + four ticks, drawn procedurally with screen-derivative anti-aliasing) plus
a 3D ring in the plane perpendicular to the rocket and three axes through the
point. Everything is additive with `ZTest Always`
(`Resources/ComMarker.shader`), so the hull never hides it; the dot is
deliberately dimmer than the ring so it reads as a marker, not a flash.

It is a **build-mode tool and nothing else**: while the draft stands on the pad
with physics off. Launching physics (`SpacecraftBuilder.PhysicsOn`) turns it
off — `Update`/`LateUpdate` clear the flag themselves, so neither the flight
tablet nor the `C` key can bring it back in flight. There is deliberately no
`ЦМ` button on the ship tablet: the flight `УПРАВЛЕНИЕ` panel's last row is the
hatch alone.

The point is the **real** centre of mass of the draft, not the model centre:
mass-weighted part centres (`Pivot + Rotation · (Center + PhysicsCenterLocal)`,
mass from `PartMetrics`), i.e. the same number the flight model starts from.

The reticle is built once in unit radius and only scaled
(`R = hull radius at the COM's height + 0.12 m`, clamped 0.35…6 m): the ring
hugs the section it marks instead of the widest part of the whole craft, so a
wide capsule or a bell nozzle does not inflate it. Adding parts never rebuilds a
mesh. Verified numerically: in the zone the marker equals the proxy COM to the
millimetre, in free flight it equals `FloatingOrigin.ToRender(Ship.Position)`
exactly.

