# Almost Real Space — project notes for agents

Unity **6000.6.0f1**, HDRP, real-scale solar system. Absolute positions are
`Galilego.Core.Vector3d`; everything that is rendered goes through
`Galilego.Universe.FloatingOrigin.ToRender(...)` so Unity only ever sees small
coordinates. Do not put absolute astro positions into `Transform`s.

Full-space-scale rendering has its own class of bugs; the two that already bit us
are documented here:

## Sky domes (atmosphere / clouds / stars) — the "circular hole" at altitude

The atmosphere, clouds and stars are **camera-centred screen-space proxy spheres**.
Their radius must **never** be derived from `camera.farClipPlane` — at altitude
`far` grows to 1e6…1e7 m while `near` stays at 0.03–0.1 m, the depth buffer stops
resolving surfaces at `0.5·far`, and the transparent pass loses fragments inside a
circle around the view axis (atmosphere, clouds and stars disappear there; the
circle grows with altitude).

Always use:

```csharp
float radius = SkyDomeLayout.Radius(camera);   // ~1 km fixed, guarded
```

Full write-up, the checklist for new planets/bodies and the diagnosis recipe that
found it: **[`Docs/SkyDomes.md`](Docs/SkyDomes.md)**.

## Clouds from above — hard shape threshold becomes holes

Looking down at the deck, the finest shape octaves (1.2 km base / 0.62 km second
octave) and the 2.5 km `evolve` wave are 1–2 px at 477 km (salt-and-pepper
grain) and 8–30 px at 60 km ("swiss cheese" holes). `CldEarthShapeBlur(lod,
aboveLayer)` (unclamped view-pixel footprint LOD) now fades the thresholded
density into continuous filled coverage: above the deck from ~25–30 km up
(`smoothstep(-3.8, -3.0)`), textured by the resolved shape value close above
and by `CldEarthMacroNoise` from ~120 km; below/inside the deck only distant
horizon rays blend (`smoothstep(-2.6, -1.3)`), so ground cumulus puffs + gaps
are unchanged. Ground cloud shadows and the underwater sky window pass `0`.
Never tie the macro cell size to view distance (radial streaks at 250–300 km),
never let macro density into the light march (embossed dark creases), and keep
the shape-texture fill for 20–100 km — pure macro close up looks out-of-focus.
Full write-up and numbers: **[`Docs/Clouds.md`](Docs/Clouds.md)**.

## Sun shadows — the rocket's shadow is a blob

HDRP directional shadows are PCSS on the "High Fidelity" asset, so the penumbra is
sized in **shadow-map texels** and in **the sun's angular diameter**. Two rules:

* `angularDiameter` is physics, not art: `SkyEnvironment` derives it from the star's
  apparent size every frame (`0.53°` = Sol at 1 AU). Never hand-tune it in the light
  inspector — a 2.5° sun smears a 10 m object into an unreadable halo.
* The per-light `m_ShadowResolution` **tier** decides the cascade resolution
  (`Low` = 512 texels/cascade, whatever the asset says). Keep the sun on `High`.

Full write-up, the symptom/root-cause split and the A/B recipe:
**[`Docs/Shadows.md`](Docs/Shadows.md)**.

## Moonlight — real phase and position on Terra

`MoonlightSystem` turns a moon into reflected star light: geometric albedo,
`(R/d)²`, Allen's lunar phase law (quarter = 1/11 of full) and the parent planet's
shadow; the Moon's own atmospheric transmittance and horizon are applied. The moon is
**physical** (`NightAdaptationGainEv = 0`, `_MoonLightColor` = the real 2.9·10⁻⁶ at
full); the night is lifted by the *pupil*, not by the light: `SkyEnvironment` opens
fully at night (`share = 1`) up to `NightAdaptationMaxEv = 14 EV`, which is the
authored night level. Two adaptations at once (a baked gain **and** the pupil) is what
made the asphalt read as daylight — do not re-add `NightAdaptationGainEv` without
turning the night branch off. The camera exposure is fixed at the daylight value
(`Exposure.limitMin = −1`): HDRP's auto exposure moves HDRP/Lit props only, and at −8
it lifted the pad from ~10 to 118/255. HDRP has **one** cascade atlas: the sun
owns it by day, the Moon by night (`_MoonShadowActive` selects the bias direction).
Full write-up: **[`Docs/Moonlight.md`](Docs/Moonlight.md)**.

**One pupil per light.** The custom shaders add the moon as
`_MoonLightColor * moonNdl * … * _TerrainRadianceScale` — *without* `_TerrainSun`.
`_TerrainSun` is the star's pupil and it is **not 1 at night**: `SkyEnvironment.SunEv`
opens to its 8 EV cap on the thin twilight glow of the upper atmosphere (Terra is
small — R = 1143 km, atmosphere 100 km — so the air stays lit down to ~−23° and the
pupil sits at its cap for most of the night), `_TerrainSun` = 265. Multiplying the moon
by it as well made the moonlit ground read **4.8 × noon** — the "the Moon floods the
whole world for a couple of moments at night, ~45° up" report of 2026-11-28. Reproduce
with `AgentScripts/MoonFlashProbe.cs` (Play, warp ×1000); verify by eye with
`AgentScripts/MoonNightShot.cs`.

## Windows — a dielectric pane, not a sheen texture

The M-05W glazing is physical: no albedo sheen at all, opacity 0.05, smoothness
0.98, F0 = 4 % with Fresnel, no clear coat (the two mesh panes are the real double
reflection). The image on the pane is a realtime cube probe at the ring centre
(`HullRingCabinReflection`), 256², HDRP `OnDemand`, time-sliced one face per
frame, refreshed at 1 Hz only while the camera is within 12 m (0.1–0.2 ms/frame
average; a full update is 7–10 ms). Do not put a reflection band back into the
texture.

Three rules:

* **The glass is its own renderer** (`WindowGlass`, submesh 6 emptied on the ring)
  with rendering layer mask 3 (default + glass bit 1), so the probe's light layer
  (bit 1) reaches only the panes. The hull stays on layer 0 and keeps the sky
  reflection. Light Layers are on in the HDRP asset; without that the whole
  aluminium ring samples the cabin and goes dark.
* **No transparent SSR.** It needs the transparent depth prepass, which writes
  the pane into the main depth buffer; the star field, far disc and gas giant disc
  are transparent and `ZTest LEqual` below queue 3100, so they would disappear
  behind every window. Alpha blend, not transmission, for the same reason: the
  sky is transparent camera-centred domes, not an opaque buffer.
* **A/B by isolation**: disable `CabinReflection` — the hull must not change (that
  proves the light layer); set the glass material metallic 1 to see the probe
  image. Full write-up and limits: **[`Docs/Glass.md`](Docs/Glass.md)**.

## Eclipses — one shadow rule for every body

Solar (Moon in front of Sol from Terra), lunar (Artemis in Terra's penumbra) and a
planet's shadow on a ship are all the same geometry:
`StarSystem.StarVisibilityAt` / `StarVisibilityForBody`, built on
`EclipseGeometry` + `StarPhysics.EclipseVisibleFraction`. Never add a parent-only
eclipse again: every body in the system is an occluder, including a future planet or
moon.

The observer factor (`StarVisibilityAt`) multiplies the sun disc/light
(`StarRenderer`), `_SunLightColor`, `DayFactor`, sky luminance and ambient
(`SkyEnvironment`), atmosphere in-scatter (`PlanetAtmosphereView`), the far disc
(`_BFD_Eclipse`) and the gas giant (`_GG_Eclipse`). Moonlight uses the same
`StarVisibilityForBody`.

`StarVisibilityForBody` applies the centre factor only when
`EclipseGeometry.CoversBody` is true (the occluder can cover the body). Without that
check a small moon transit dimmed Terra's whole far disc by 15 %. The copper lunar
tint is likewise only for an atmospheric, larger occluder (`_BFD_EclipseRed`).

With the authored scale the eclipses are partial: at `t = 88.743 d` Terra sees
`f = 0.846` (Artemis is 0.36 of the Sun's angular size), at `t = 363.486 d` Artemis
sees `f = 0.326` (the Earth's umbra at 90 000 km has a radius of only ~9 km). A total solar
eclipse needs the Moon at ~32 100 km, not a shader threshold. Full write-up:
**[`Docs/Eclipses.md`](Docs/Eclipses.md)**.

## Planets between planets — the SOI is not a visibility boundary

A planet is drawn by its own chunks whenever the **camera** can rasterise it: it is the
camera body, or it is inside the far plane and in front of the eye (`BodyVisibility`).
Never hide a surface because `CameraBody != body` — that made Terra pop out at its SOI
(165 500 km) while still 0.8° across. The far disc (`BodyFarDiscView`) is a **fallback**
for the far-plane cut, not a replacement for a visible mesh (`OnlyWhenMeshMissing`); the
gas giant's disc/mesh switch is by angular size (`MeshHandoverPixels`), not by
`far·0.95` — during a transfer `far` is the Sun's horizon and the destination would be a
0.3 px mesh for the whole flight. The proxy is created automatically for every body by
`BodyView.EnsureFarProxy` (heightfield → far disc with a terrain-derived albedo, gas giant
→ `GasGiantView`); authored components win. Full write-up and the measured numbers:
**[`Docs/Interplanetary.md`](Docs/Interplanetary.md)**.

## The terminator — light must follow the terrain horizon, not just the normal

At 1° sun the *mesh normal* says a crater's inner wall is lit; the real world says the
opposite rim blocks it. Three things must all hold, or craters glow in the dark:
`PlanetSurface.shader` keeps its **`ShadowCaster` pass**, `maxShadowDistance` is
**2000 m on airless bodies** (250 m on Terra) via the `AirlessShadowDistance` volume,
and the terrain samples the **baked horizon map** beyond the cascades. The horizon is
baked by `LunarMacroMapBaker` into `MacroHorizonA/B` (8 azimuth bins, nonlinear 8-bit
angles) and kept current automatically by `LunarMacroMapAutoBaker` (fingerprint +
1.5 s debounce + background worker), so a profile edit or seed change rebakes itself.
Full write-up: **[`Docs/Terminator.md`](Docs/Terminator.md)**.

The regolith *detail normal* is part of the same story: fade it by the surface's own
`dot(normal, sunDir)`, never by the sun's elevation above the observer. Keyed to the
global elevation, a dune's lee face at a 25° sun still gets the 0.5-strength normal map
and its terminator aliases into black/white static. The stipple survives
`_ShadowStrength = 0`, which is how to tell it from a cast shadow.

## Nav tablet — the trail is the selected time window, not a whole orbit

The map draws **every** body's history/forecast over the slider windows, in the
selected ISK: `point(t) = body(t) − frame(t)` for `t ∈ [now − history, now + forecast]`.
It is not just the centred body's trail (that was the "the Moon has no orbit" bug), and
it is **not** a full-period rail: a complete ellipse at T+00:43 ignores the sliders and
is the "green phantom" the player complained about twice. Short-period moons are capped
to three revolutions. The per-body square in the frames table toggles that body's trail;
the frame body has no trail (its path in its own frame is zero). An `ИСК` press must
not reset the wheel zoom. Dim is not used for trails: history is a muted steel blue,
the craft's coast forecast ice cyan, the post-maneuver path pink dashed, and every other
body's forecast a dimmer dashed steel blue. Full write-up and the headless render
recipe: **[`Docs/NavOrbits.md`](Docs/NavOrbits.md)**.

The **Маршрут** window is the mission diagram, not the live map: a top-down system sheet
with the bodies at the scrub day, the flown path (ice) and the path ahead (pink dashed),
numbered burn points and a 1 min → arrival scrubber. It is built from the **planner's
draft**, not from the live `ManeuverPlan` (the plan loses executed maneuvers and would
shrink mid-flight), and its legs are sampled with the planner's n-body propagator, so a
gravity assist is a real swing, not a drawn bend. It warns when the draft is preliminary
or patch-conic. Full write-up: **[`Docs/NavRoute.md`](Docs/NavRoute.md)**.

## Tablet face — Noto Sans on a graphite instrument

The full-screen navigation tablet is UI Toolkit and uses **Noto Sans** (the game face)
for all of it: `NavTablet.uss` for labels/controls and `UnityDefaultRuntimeTheme.tss`
for the dropdown popup. The map bitmap keeps its pixel font. The look is a machined
graphite plate, not a card dashboard: one light from above (raised keys, inset field
wells, a recessed map well), panels square and controls rounded (4 px fields, 5 px keys,
7 px primary, 8 px popup), a 2 px ice bar on the title, one ice-cyan accent and meaning
colours in `NavTheme`. The fader is a 9×14 capsule on a 3 px rail and the scrollbar a
7 px capsule; no full pills (they read as tags, especially stacked in the frames table).
The map is a plotting sheet (`NavPlotGrid`: polar graticule + edge ticks), the turntable
has a semicircular `NavTiltGauge`, and the plan page hangs numbered nodes on a
continuous procedures spine. Four display traps already paid for — the scroller arrows
are `RepeatButton`s (a `Q<Button>` misses them), a 9 px hint needs an explicit height,
a property named `Angle` shadows the `Angle` struct, and per-side border colours are
drawn as straight slices across rounded corners (use a uniform border on every rounded
control) — are in **[`Docs/NavTablet.md`](Docs/NavTablet.md)**, together with the
shape-scale research and the offscreen preview rig.

The tablet is a full-bleed map with **floating windows** opened from the icon rail. The
windows host is inset to the map well in USS (`.windows { top: 57px; bottom: 66px }`), so a
window never covers the top bar or the forecast/history bar; keep those two numbers in
step with `.topbar` (48 + 9 map margin) and `.trailbar` (46 + 10 + 10 stage padding). Each
title bar has a maximize key (double click on the bar does the same,
`NavTabletView.SetMaximized`). The planner is a large three-zone window — settings, an
interactive ΔV map with a crosshair and hover readout (`NavHeatOverlay`), and a result
column (windows table, hero ΔV with budget bar, details, impulses) — with the actions
pinned below; layout and the research behind it are in `Docs/NavTablet.md`.

### How this was got wrong twice — do not repeat

* **"Orbit" in this UI means the trail over the selected window.** The column headers
  are `След` and `Тело`, the bottom sliders are `Прогноз / История`, and the squares
  under `След` toggle the trail. Never draw a full-period conic as the thing those
  squares turn on, and never label it `ОРБИТА`: at T+00:43 with a 14 h slider a whole
  17-day lunar ellipse is a phantom that ignores the sliders.
* **The original "the Moon has no orbit" bug was a missing loop, not a missing renderer
  pass.** `BuildBodyTrails` built only the centred body's path; with Terra centred the
  Moon's row toggled nothing. Fix the model loop (`SampleBodyPath` per body), not the
  renderer.
* **A parent-anchored conic is frame-independent, so it is wrong here.** The camera
  subtracts the same `frame(now)` offset, so a circle pasted on the parent looks
  identical in every ISK and makes the `ИСК` buttons feel broken. The frame's motion
  must be inside the sampled path: `body(t) − frame(t)`.
* **Reproduce the reporter's exact state before changing semantics**: frame, centre,
  mission time, both slider values, forecast on/off. It usually makes the bug obvious
  (T+00:43 + 14 h + forecast off cannot produce a 17-day ellipse). One clarifying
  question is cheaper than two wrong semantic rewrites.
* **Do not recompile scripts while the user is in Play mode.** Runtime-created UI
  Toolkit objects lose their references on a domain reload; the tablet then throws
  `NullReferenceException` every frame (`NavTabletView.TickCardSliders`,
  `ShipTablet.UpdateWorldPointer`). Stop Play (or wait for the user) before
  `AssetDatabase.Refresh`; after a reload the session is already broken, so stopping it
  is the honest move.
* **If `Runner.step`/`Runner.SystemState` are null mid-play while `Runner.System` is
  set**, the session took a script reload: non-serialized state is gone, `Ship` is null
  and every surface/disc stops updating without an exception. Do not measure rendering
  there. For play-mode probes use an ephemeral `run_script` (in-memory compile, no reload)
  instead of repeated `eval`; the probe also proved the near-plane fix above.
* `Tools/P1bTests` currently does not compile for unrelated reasons; `Test572` is the
  contract, but validate with the standalone probe until the harness is repaired.

## Blueprints — saved rockets and the hangar window

`B` in build mode opens the blueprint hangar: a grid of saved rockets rendered by
`BlueprintPreview`, hover grows the card and starts the spin. Files are one JSON per
rocket under `persistentDataPath/Blueprints`, and the launch history in
`Blueprints/Autosaves` — one card per flown design, named by the launch time, at most
100, a repeat launch of an unchanged rocket writes nothing (draft hash), and the
history cannot be renamed, overwritten or deleted by hand. Loading replaces the pad
and is **one undo step**. Full write-up: **[`Docs/Blueprints.md`](Docs/Blueprints.md)**.

* The window is a **sibling modal of the inventory**, not a tab: both set
  `Builder.UiOpen`, `Controller.InputBlocked`, `BuilderUI.AnyOpen` and the same
  `FirstPersonCamera.SetCursorClaim`, and opening one closes the other. If you add a
  third modal, join that list or Esc will open Settings behind it.
* **Pivots are site-absolute.** The preview subtracts the lowest part's full pivot
  (`x, bottom, z`), exactly like `RefreshVisualLocals`; subtracting only Y puts the
  ship 200 m off-camera and the portrait becomes a close-up of a tank.
* **One rig holds one ship.** Thumbnails bake one per frame *before* the live hover;
  otherwise a card under the cursor leaves every other card as `…`. The still cache
  is LRU-capped at 28 textures.
* The portrait is **keyed to a transparent background**, not pasted as a black plate
  (`BlueprintPreview.RenderKeyed`): the ship + floor are rendered over black, then the
  ship alone over white, and `alpha = max(luminance, coverage)` with `coverage` taken
  from how much that pixel dimmed the white pass. Black paint therefore stays opaque
  (it keeps its own colour), while the floor grid — which is not in the white pass —
  comes out as light laid over the card, so the card colour shows through and there is
  no black rectangle. Do not "simplify" this back to one render: `whiteRef` reads the
  white backdrop's actual brightness from the frame, so exposure and tonemap stay out
  of the key. Exposure is fixed at 0 EV with `TonemappingMode.None`. The hangar lives
  on layer 31, 25 km from the world (the same layer as `BuilderPreview`; the cameras
  are too far apart to see each other).
* Cargo cult warning: a black portrait usually means the camera was placed in world
  space instead of rig space (`worldTarget = rig.position + target`), not that HDRP
  failed to render.

## M-06 arc shelf — interior furniture that is still a real part

From the inventory, aim at the **inner wall** of an installed hull ring and press RMB:
a click places the ghost exactly as shown (a fresh shelf is a 2 m × 1 m arc). The
**left button** shapes it live: ←/→ the arc length (up to the full ring), ↑/↓ the
depth from the wall. The release keeps the shape — the shelf stays in hand and the
aim keeps choosing the wall spot — and the next right click installs it. Depth is
capped so the central hole
never gets narrower than Ø 1 m. `PartKind.Shelf` is `Radial = true` (not a stack
node); its `PartMetrics.Radius` is the **bore radius**, the mass centre is carried by
`PhysicsCenterLocal` (the annular-sector centroid), and `PartDefinition.InertiaOnly`
keeps the contact-zone proxy from closing the bore. The visual's chord boxes are the
player's floor. Removing the host ring removes its shelves; blueprints and history store
`ShelfArc`, `ShelfDepth`, `ShelfAngle`.

`VesselMirror` now subtracts **both** `Metrics.Center` and `PhysicsCenterLocal` from
the proxy body to recover the visual pivot — before this, every radial part (RCS
blocks too) shifted outward when the contact zone took over. Full write-up:
**[`Docs/Shelf.md`](Docs/Shelf.md)**.

## Hull caps — the M-08 lid only

`PartKind.HullCap` (M-08) is a **catalog part**: aim anywhere at the top of the stack
(the generous `TryFindTopNodeAim` catches a wide ring's opening, not just the axis
point), RMB places a bolted lid that takes the top part's diameter — a hull ring's on a
ring, the top radius on a tank/separator — with mass in ΔV, blueprints and history;
removing the part below removes the lid. **Nothing closes a ring automatically at
launch**: `HullCaps` defaults to `Off` (and the scene is set to `Off`); if the player
forgot an M-08, fixing it is their job. `Always` is an explicit inspector-only option
that keeps a massless auto lid on free ring tops; `RefreshHullCaps` decides per ring
whether such a lid is needed while the ring's top node is free (`JoinTop`/`TopOccupied`
false, nothing standing on it), and runs at the end of `RefreshHullRingJoins`, so
stacking a ring or tank on top removes the auto lid below. An installed M-08 occupies
the node, so no second lid appears. The collider is a convex 32-gon prism; in
`RefreshCollider` the mesh must be nulled **before** `convex = true`, or the freshly
added `MeshCollider` cooks the lid's 11k vertices convex and floods the console with
the 256-polygon warning. Full write-up: **[`Docs/HullCap.md`](Docs/HullCap.md)**.

## Porthole — the M-11 armoured window on top of a ring

`PartKind.Porthole` (M-11, `Иллюминатор верхний M-11`) is a catalog part that
takes the M-08's place on a stack top (`PartCatalog.IsCap`): aimed anywhere at
the top, it takes the host's top radius. **The entire top of the bolted plate
is a steel cone** rising from the plate edge to the glass rim — there is no
flat annulus around the window (like a rocket nose cone with the window at
its tip; mounting bolts sit on the lower slope and are built perpendicular to
it, a dense bolt ring around the collar only when it fits), then a domed
laminated glass and a bronze armour cage over the glass (hub, meridians,
parallel rings, thick collar crowning the cone; the meridians run past the
glass edge into the collar, so nothing ends in the air). **Two settings are
editable in hand** (LMB held): ←/→ changes the glass diameter by 0.1 m per
step (`PortholeGlassRange`: Ø 3 m ring → glass Ø 0.30…2.69 m, default
Ø 1.65 m); ↑/↓ changes the cone angle by 5° per step (10°…60°, default 30°).
The dome curvature is fixed (rise = 0.4 × glass radius) and never changes.
**Height is not a setting** — it and mass follow the glass and the cone angle
(Ø 3 m, default glass: 10°/30°/45°/60° → height 0.515/0.783/1.065/1.553 m,
mass 970/1033/1151/1420 kg). The glass radius is stored in
`PlacedPart.FloorHole` and the cone angle (degrees) in `PlacedPart.FloorAngle`
(blueprints/history already save both; re-clamped in `AddPart` for the actual
host, M-05W has a 10 mm narrower channel). The part
occupies the top node (so an `Always` auto lid stays off), is removed with the
part below, and floors an M-08 install on the same ring. **The cabin side is a
hollow funnel, not a flat ceiling**: the inner face is a sloped wall from the
spigot lip at `SpigotInner`, `y = 0`, straight up to the glass edge (`glass`,
`EdgeY`) — steel reveal band on the first 15 % next to the glass
(`FunnelSteelShare`), cabin liner below, normals inward/down; the old flat
ceiling, vertical reveal tube and under-plate ribs are gone. **The collider is
the matching hollow body**: `PortholeMesh.FillColliders` builds convex hulls —
ring sectors (plate + cone, inner face = the funnel wall from `SpigotInner` to
the glass edge, no flat floor under it), dome sectors × bands (inner glass
sphere to outer armour radius) and the hub — on a `PortholeCollision` child,
all following the player's glass radius and cone angle; the funnel interior
and dome cavity are free from the cabin. Default Ø 3 m / 30°: 97 hulls, ≤
~1.4 cm chord error. Full
write-up: **[`Docs/Porthole.md`](Docs/Porthole.md)**; probes
`AgentScripts/PortholeProbe.cs`, `AgentScripts/PortholePlayProbe.cs`,
renders `AgentScripts/PortholeShot.cs`.

## M-09 operator chair — imported furniture inside a hull ring

`PartKind.Chair` is the M-09 operator chair: the imported `Operator_Chair.obj`
(1 unit = 1 m, Y up, front +Z, pivot on the floor under the pedestal), standing on
the deck inside an installed hull ring, **back to the wall and facing the axis**.
It is placed exactly like the M-06 shelf: aim at the ring's inner wall and RMB.
The deck is the highest M-07 floor plate **or M-06 shelf** of that ring at or below
the aim (a shelf counts only when its sector fully carries the chair's base — a
full-ring shelf always does), else the ring's own bottom flange. The chair is
`Radial = true` (no stack node, ignored by
the generic overlap tests) but `PhysicsCenterLocal = 0` — it is not an RCS saddle.
The visual carries one `BoxCollider` of the measured 0.72 × 0.835 × 1.40 m frame,
marked `PlayerObstacleOnly` (a wall, not a step);
`ToPartDefinitions` emits a real box proxy (not `InertiaOnly`, unlike the shelf),
offset by the bounds centre 5.7 cm behind the pivot. A ring must be **Ø ≥ ~2 m**
— the leaning backrest needs the bore — but the **open rim is not a ceiling**:
the 1.44 m clearance is measured only to a real cover (an M-08 lid, a floor
above, or an auto lid when `HullCaps = Always`). A chair may stand on a high floor and rise
above the rim; `RefreshHullCaps` then leaves an auto lid off that ring, and
an M-08 on it is refused. The seven HDRP materials and the prefab are made by
`Galilego → Building → Chair M-09 → Install` (`ChairSetupTool`), which also binds
`SpacecraftBuilder.ChairPrefab`. Full write-up: **[`Docs/Chair.md`](Docs/Chair.md)**.

## M-13 flight joystick — physical RMB lever + six seated keys

`PartKind.Joystick` is the imported `joystick_lever` control stand (0.30 m base,
0.248 m tall, 3.2 kg) placed on a deck inside a hull ring exactly like the chair
(global yaw, MMB turns it in place, ring removal removes it). `JoystickSetupTool`
(`Galilego → Building → Joystick M-13 → Install`) remaps the three HDRP
materials, **restores the Y-up `Lever_Pivot (y=0.036) → Lever_Twist → Lever_Stick`
hierarchy** that Blender's FBX export flattens (as imported the stick lies along
+Z and the model is 0.062 m tall), saves `Joystick_Lever.prefab`, and binds
`builder.JoystickPrefab`. `JoystickLever` is attached only by
`ConfigureJoystick` in `AddPart`; it runs at -95 (after `PlayerController`,
before `FlightRuntime`) and `FlightRuntime` adds its clamped axes to the normal
flight keys (seated) or uses only the joystick axes (standing).

Aim at it and hold RMB: the crosshair ray's hit on the local control plane
(y=0.036) drives tilt (right = yaw+, forward = pitch−, back = pitch+, unit-circle
clamped, `TiltMaxMeters=0.14`, 27° visual tilt), mouse wheel twists roll (±82°
visual). Release RMB self-centers. `JoystickLever.PhysicalGrabActive` makes
`FirstPersonCamera` suppress the RMB lean-in while grabbed. While seated in any
chair, Alt opens six glowing spots around the lever (pitch ±, yaw ±, roll ±):
aim with the crosshair, LMB click, then press a keyboard key to bind it; a second
Alt closes the mode and the six keys drive the lever and ship from the seat.
Bindings are a global profile in `JoystickBindings` (`PlayerPrefs`, defaults
arrows for pitch/yaw and Page Up/Page Down for roll), not `GameAction`s.
`JoystickProbe` covers placement, blueprints, binding API, tilt→axis mapping and
self-centering. Full write-up: **[`Docs/Joystick.md`](Docs/Joystick.md)**.

## M-10 ladder — a fitted part, and the one RMB drag left

`PartKind.Ladder` is a real part (mass, ΔV, blueprints, history) bolted to a
**cylinder**: the outer skin of a ring/tank/separator, the **bore** of a hull
ring, or the **rim of an M-06 deck's hole**. `LadderRules.Chain` lets one ladder
run across contiguous same-radius parts (ring → separator → tank); engines,
conical tanks, the capsule, fairings and floors-as-surfaces end the chain. Its
length is a **position** (the foot stands on the floor), so it is the only part
that still uses a held drag on RMB. The drag resolves **two aimed heights**: the
higher is the landing, the lower the foot (`LadderRules.Refit` re-snaps the
landing onto a deck), so the ladder grows both ways and any length is a drag
away. Do not "fix" that into an LMB size drag — the view is frozen during an LMB
drag (`SyncDragLook`), so the ends could not follow the floor.

* Aiming is classification, not a node: `TryClassify` reads the hit radius against
  the outer skin / liner / deck rim. The **landing snaps onto a deck** within
  0.3 m, else the 0.1 m lattice anchored to the chain bottom; the **foot snaps
  onto a deck** only when it is solid under both foot plates and **never goes
  below** the first such deck (aiming lower stops on the floor instead of burying
  the rails), and an interior ladder at a floor landing **turns itself onto the
  keyhole hatch** (±0.45 rad).
* A ladder is `Radial = true` with **both nodes occupied**: it is not a stack
  node, `OverlapsAny`/`TryFindSnap`/`TryFindTopNodeAim` skip it, and
  **`VesselBottom` skips it** — a hanging ladder must not move the assembly
  bottom.
* Aim ray: a frustum of the metrics would be a metre-wide cylinder inside the
  ring, so `BuildMath.RayLadder` tests a fat AABB in the part frame. Without it a
  ladder both blocks the aim at everything behind it and cannot itself be picked
  for deletion.
* The ladder is `InertiaOnly` in the contact zone (box inertia, no proxy
  collider); the visual's two thin rail boxes are the player's collision and stay
  out of `VisualCovered`. The part is removed with its host (`RemoveAt` removes
  `ParentIndex == index` ladders first), and `LadderMode` (0 skin, 1 bore, 2 rim)
  is stored in blueprints, the undo snapshot and its hash.
* Mesh: rails are lathed tubes with domed tips, rungs are evenly distributed
  (~0.30 m) whatever the length, and the **wall plates follow the wall curvature**
  (`LadderMesh.WallZ`, sign flips between a skin and a bore) — that is what keeps
  the ladder straight on a 1.5 m tank. It builds 5 submeshes; width 0.54 m,
  standoff 0.20 m, grab rails 0.80 m. Full write-up:
  **[`Docs/Ladder.md`](Docs/Ladder.md)**; probes `AgentScripts/LadderProbe.cs`
  and `AgentScripts/LadderPlayProbe.cs`.

## Debugging rendering at altitude

* **A cabin that disappears in orbit is the near plane, not the hull.** The camera near
  was floored at `far·2.5e-6` above 10 km; at 200 km that is 2.7 m, so the walls, seat and
  consoles are clipped and only the planet remains ("the capsule vanished, I see a small
  part a couple of metres away"). The floor is gone: the cabin keeps 0.03 m, EVA 0.1 m.
  The "black Moon" that motivated the floor was the far-disc hand-over, not depth; the
  probe at Terra 200 km and Artemis 660 km renders the terrain at 0.03 m exactly like at
  3 m (`Docs/MoonApproach.md` §3).
* Freeze the frame first: `SimulationRunner.Paused = true` (the ship moves at km/s).
* Toggle the **component** (`PlanetAtmosphereView.enabled = false`), not just the
  GameObject — the views re-activate their dome in `LateUpdate`.
* A pixel diff of two frozen frames showing a region with delta exactly `(0,0,0)`
  means the pass never ran there, not that it painted black.
* `CheatMenu.OrbitAltitudeMeters` + `CheatMenu.OrbitCapsule()` is the quickest way to
  get to orbit; `SimulationRunner.TeleportTo` + `SetNoclip(true, up)` for a specific
  altitude.
