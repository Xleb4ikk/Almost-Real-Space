# M-12 wall television — curved flat panel on a hull ring

`PartKind.Tv` is the M-12 wall television: a thin flat panel (58 mm housing,
1.15 × 0.70 m footprint, 1.04 × 0.60 m active screen) bent to the inner wall of
an installed hull ring. Its bend radius is always the host ring's bore radius,
so the same part hangs flush inside a Ø 3 m ring and a Ø 8 m one. It belongs to
the interior family of the M-06 shelf ([Shelf.md](Shelf.md)), M-07 floor,
M-09 chair ([Chair.md](Chair.md)) and M-10 ladder ([Ladder.md](Ladder.md)).

## Player flow

* Take the TV from the inventory (tab **ПРОЧЕЕ**) and aim at the **inner wall**
  of a hull ring from inside; **RMB** installs it at the aimed height (0.1 m
  lattice anchored to the ring bottom, clamped to the rims) and angle, bent to
  that ring's bore. **MMB ←/→** turns it 90° around the ring in hand.
* **M-05W glazing is not a mount.** The full panel footprint (with a 1.5 cm
  margin) is tested against the same `HullRingMesh.IsGlassAt` window layout the
  ring mesh is cut from. Only the metal sectors between the windows accept the
  TV. If a TV is mounted, the empty-hand glazing width drag stops at the share
  where the glass would grow over the panel (`TvBlocksWindowShare`).
* Narrow rings (`bore < 0.75 m`, i.e. outer Ø < ~1.76 m), low rings
  (`height < 0.78 m`) and a spot already occupied by another TV on the same
  ring at overlapping angle **and** height are refused with a HUD reason.
  Removing the ring removes its televisions.
* The panel defaults to the **ship data screen** (`TabletScreen` +
  `GameTabletLink`, the same telemetry/control screen as the capsule tablet).
  With an **empty hand** in build mode, aim at a placed TV and press **RMB**:
  it switches to the **navigation screen** (live `NavMapRenderer` preview of
  the system map on the panel; E opens the full UI Toolkit navigation interface
  with mouse input). RMB again switches back. The prompt beside the reticle
  shows the current mode and the next action.
* After physics is launched (R), the TV is an ordinary `InteractiveScreen`:
  aim and press **E** (standing on foot inside the ring works too; the
  screen claims the cursor and flies the camera in), E/Esc backs away. Data
  mode buttons are clicked with the mouse/world pointer exactly like the
  capsule tablet; navigation mode opens the navigation overlay. In build mode
  E is hidden on the TV and RMB toggles the mode instead.
* Blueprints, launch history and undo/redo store `TvMode` (`0` data, `1`
  navigation); the draft hash includes it so a mode toggle is one undo step.

## Model

`TvMesh` builds the curved housing directly in the ring frame (pivot on the
ring axis at the screen's vertical centre; local +X points to the middle of the
wall spot, +Y up):

* submesh 0 — dark graphite anodised housing (back + perimeter walls);
* submesh 1 — glossy black bezel face and recessed screen lip;
* submesh 2 — satin aluminium chamfer around the outer edge;
* submesh 3 — ice-cyan emissive accent bar and power dot on the bottom bezel.

The active screen is a separate child mesh/renderer `TvScreen` (`TvMesh.FillScreen`,
UV 0..1, u = 0 at the viewer's left) so the controllers can bind their own
material and texture. `ProceduralTv` owns the meshes (reused on rebuild — HDRP's
GPU Resident Drawer does not like destroyed meshes) and the material slots
(`PartCatalog.Tv*Material`); the unlit screen template carries a generated
standby picture used by icons, ghosts and blueprint previews.

`TvScreenController` (attached in `SpacecraftBuilder.AddPart` for placed parts
only) runs both modes on the same `InteractiveScreen` and `NavTabletStation`:
data mode renders the 512×320 `TabletScreen` into its own texture, rebinding
the material after builder highlight/restore paints; navigation mode enables
the standalone station (`NavTabletStation.InitializeStandalone`) and closes
cleanly when switched back. The world pointer is analytic: `TvMesh.TryRayScreen`
intersects the camera ray with the screen cylinder, so no mesh collider with UVs
is needed.

## Gotchas

* **Pivot is the ring axis, not the panel centre.** Like the shelf/floor, the
  mesh vertices sit at radius ≈ R (≈ 1.3 m from the pivot). `PhysicsCenterLocal`
  carries the mass centre at the housing mid-thickness; `VesselMirror` and
  `ToPartDefinitions` subtract it. `BuilderPreview` centers the turntable and
  icon portraits *after* applying the spin rotation, or the off-pivot bounds
  swing out of the icon frame.
* **Radial, not a stack node.** `Radial = true` keeps the TV out of stack
  snapping/overlap tests; `AddPart` uses `PhysicsCenterLocal` instead of the
  RCS saddle offset. The contact zone gets no solid proxy (`InertiaOnly` +
  `PlayerPassthrough`); the chord boxes built by `BuildTvColliders` are the
  player's obstacle (thin, `PlayerObstacleOnly`), and `SetPartColliders` keeps
  `VisualCovered` false for the TV like the other flat interior furniture.
* **The screen must stay the thinnest bounds axis.** `InteractiveScreen` picks
  the focus frame from the renderer's local bounds (thinnest = normal). The
  screen cap's sagitta (≈ 0.10 m) is far smaller than its 0.60 m height and
  1.01 m chord, so X stays the normal axis.
* **Glazing is checked in ring-local angles.** The window layout lives in the
  ring's local frame; `TvGlassOverlap` adds the ring yaw (same convention as
  `FindAimedHullRingIndex`) and tests the footprint over angle × height. Do not
  replace it with a single aim-point test: the panel is wider than the metal
  bridge at large window shares.
* **Screen interactions on foot.** `PlayerController.EnterScreenFocus` allows
  a non-seated screen when `RequireSeated == false`, and the standing branch
  freezes intent / handles E and Esc while `screenFocusActive`. Capsule screens
  keep `RequireSeated = true`.
* **Probe.** `AgentScripts/TvPlayProbe.cs` (placement, bend geometry, glass and
  overlap refusals, toggle, history/blueprint, controller/station wiring) and
  `AgentScripts/TvFlightProbe.cs` (launch in data and navigation modes, focus
  on foot, overlay open/close, return to build).
