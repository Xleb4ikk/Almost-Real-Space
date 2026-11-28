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

The feedback state is readable from code as `SpacecraftBuilder.Aim`
(`Visible/Connected/Valid/Fitted/CanFit/Name/TargetName/Diameter/NodeDiameter/
Reason`), which is also the easiest way to assert the interaction in a
play-mode probe.
