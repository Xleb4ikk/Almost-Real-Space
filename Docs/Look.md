# The launch-site look — concrete, steel and a blue shadow

The first thing a new player sees is the pad at 07:00: a low warm sun, a
weathered apron, the VAB behind it and the stack in the foreground. The scene
used to be flat fills and a pitch-black shadow:

* `RoadAsphalt` was a near-black 30/255 albedo, so the largest surface in the
  opening shot absorbed all fill light; the pad read as a hole, and the
  rocket's shadow was indistinguishable from the ground.
* `launchpad_tarmac` was the same flat fill plus the yellow markings.
* The VAB and the fuel tank were HDRP/Lit materials with base colours only — no
  seams, panels, rivets or roughness variation.
* The terrain "photo" set was a flat green fill (low and mid differed by
  ~1 sRGB unit), so the grass had no blades, soil or stones.
* The only grade was the sky profile: no AO, no colour adjustments, no vignette.
* `SkyFill` (the HDRP fill for buildings and the pad) was authored as a
  Directional Light in **Lumen**, not Lux, so it contributed almost nothing.

## What is in the scene now

### Grade — `Assets/_Project/Settings/LookGradeProfile.asset`

A global `Look Grade` Volume (priority 1, child of `Sky and Fog Volume`) with:

| Override | Value | Why |
|---|---|---|
| `ScreenSpaceAmbientOcclusion` | intensity 1.1, radius 1.25 m, direct 0.35, High, full res | grounds the VAB, the stack, the pad markings and the trees |
| `ColorAdjustments` | contrast +10, saturation +6, filter (1.00, 0.975, 0.935) | keeps the warm sun / cool shadow split, removes the flat default |
| `Vignette` | 0.22, smoothness 0.45, deep blue-black | frames the pad without crushing the sky |

The HDRP Volume stack is: `Sky and Fog Volume` (0) → `Star Volume` (100) →
`Look Grade` (1, but only the three components above; it does not touch the
star's exposure/tonemapping/bloom) → `GameSettingsVolume` (1000, player
settings). Do not put exposure or tonemapping in `LookGradeProfile`: the star
volume owns those, and the exposure is deliberately a fixed −1 EV camera.

`SkyEnvironment.TwilightAmbientStrength` (default **0.25**) is the other half:
single-scatter `SkyAmbientRadiance` collapses to zero exactly at the
terminator while the sky still glows, so the shadow side of the terrain and
every HDRP prop went pure black at sunrise/sunset. The floor follows
`SkyPhysics.SkyLuminance` and is gone by `sinEl = −0.15`, so a moonless night
stays physical. It feeds `AmbientAmount`, the sky-fill light and the pupil
together, because it is light in the scene, not a post effect.

`SkyFill` must be a Directional Light in **Lux** (the scene was authored with
`m_LightUnit` missing, i.e. Lumen). The light is also `affectsSpecular = false`
on purpose; it is a sky fill, not a second sun.

### Shadow fill — HDRP props and the terrain are lit on different paths

`SkyAmbient` and `HdrpAmbientBoost` are two numbers for two paths:

| Knob | Scene | What it moves |
|---|---|---|
| `SkyAmbient` | **0.18** | custom terrain/decor ambient (`_SkyAmbient`) **and** the HDRP GradientSky base |
| `TerrainRadianceScale` | **2.8** | direct + ambient of terrain/decor and the HDRP sun (via `MaterialLightScale`) |
| `HdrpAmbientBoost` | **2.5** | HDRP-only ambient (`GradientSky` + `SkyFill`); custom shaders do not read it |
| `FillLightScale` | **4** | the directional `SkyFill` light, now in Lux |
| `HdrpAmbientDesaturation` | **0.45** | neutralises the sky hue for HDRP props only |

Why the boost: HDRP's GradientSky convolution is in scene units and was ~4×
dimmer than the terrain's `albedo·ambient·radiance` path. A VAB wall or the
pad in shadow sat at ~3 % of the sun while the grass next to it got ~12 % and
stayed readable — hence the black pad in the player's screenshots. The boost
makes the two paths agree. The desaturation is art, not physics: a white VAB
under a saturated blue sky read as a swimming-pool tile wall (the player
screenshot), so the HDRP ambient is pulled 45 % toward its luminance. The
terrain keeps the physical blue shadow.

### Textures

All generators live outside `Assets/` and write over the existing files, so
the material GUIDs and the `TerrainProfileAsset` references do not change.
Run them from the project root:

```powershell
python Tools/Textures/GeneratePadTextures.py          # pad albedo + normal, tarmac + normal
python Tools/Textures/GenerateEarthTerrainTextures.py # grass/rock/occlusion + detail normal
python Tools/Textures/GenerateIndustrialDetail.py     # VAB panel detail (kept as a tool; not assigned — walls are flat)
python Tools/Textures/GenerateRocketHull.py           # fuel-tank albedo/normal/mask
python Tools/Textures/GenerateFoliageDetail.py        # tree foliage detail
```

* **Pad** — 2048² weathered concrete (mean sRGB ~103) with aggregate, repairs,
  restrained oil stains, hairline cracks and a cavity map.
  `asphalt_pad_normal.png` is the normal; `RoadAsphalt` carries it at 0.65.
  The raised `launchpad_lowpoly` texture
  (`launchpad_lowpoly.fbm/launchpad_tarmac.png`) keeps the **yellow markings**
  extracted from the old image, only the ground under the paint changes. The
  access ramp (`launchpad_ramp.png`) is **plain concrete**: its baked yellow
  edge lines never lined up with the pad's markings at the joint, so they were
  removed; the ramp's red trim is geometry and stays. The first pass had
  stains at 60 % and a 1024 texture: at close range they read as mud blobs and
  the yellow line was soft.
* **Roads** — the road, the VAB apron and the start pad are all
  `RoadAsphalt` now, on the same level (see the plate joint below). The
  earlier `RoadAsphaltDark` copy (0.40, then 0.65) made the 400 m access road
  a dark wedge beside the bright apron; it is kept as an unused asset.
* **Terrain** — a 1024 seamless set with macro patches, meso clumps, blades,
  grit and stones; the mean is kept at the old value so the distance palette
  and the exposure do not shift. `terrain_detail_normal.png` is assigned to
  the Earth-like `TerrainProfileAsset`s at strength 0.35.
* **VAB** — **no detail map at all**. The scene's VAB renderers use
  `Assets/_Project/Materials/Building/VAB_*_Look.mat` (asset overrides, so a
  model reimport cannot silently revert them), and every `_DetailMap` is
  cleared with the `_DETAIL_MAP` keyword off. The wall is flat cream/white.
  The first pass put a tiled panel grid on it (8 tiles, then 16, with and
  without rivets); the player asked for the cells/tiles to be removed
  entirely, and a flat wall matches the low-poly VAB better than a fake panel
  grid. The cream/white base colours stay warmed to (1.00, 0.94, 0.83) and
  (1.00, 0.96, 0.88) so the shaded wall does not go cyan.
  The entrance passage's black `TransportVoid` panels (LOD0/1/2) were exactly
  edge-to-edge with the white `EntranceWing` hole, leaving a hairline slot;
  they are scaled **1 % wider/taller** (local X/Z 100 → 101, depth untouched)
  so the black panel covers the model's cut edge. The passage is ~0.2 m wider
  per side; visually invisible.
* **The plate joint** — this was the flicker. `Дорога`, `Площадка VAB` and
  `Площадка стартовая` are all `SurfaceRoad` plates, and all three were
  authored at `LiftMeters = 0.300` — exactly coplanar, so the dark road and the
  bright apron fought for the same depth. A height offset "fixed" the fight
  but produced the visible step the player rejected: **all three are back at
  `0.300` and all use the same `RoadAsphalt` material**. `SurfaceRoad` builds
  its UVs from site metres (`east / TileMeters`, `north / TileMeters`), so the
  three coplanar plates sample the same texel at the same world point; a depth
  tie between them is now visually identical and cannot flicker. The access
  ramp's base is sunk 1.5 cm into the plate so its seam is hidden without a
  step. **The rule: one level, one material, one UV space — never offset a
  plate to hide a z-fight.**
* **Fuel tank** — `rocket_hull_*` maps: barrel-section seams, rivets, an
  orange band and a mask (metallic 1, AO, smoothness 0.90 with streaks). This
  is the hero object at 10 m; it was a bare grey cylinder.
* **Trees** — `GroundDecorSolid.shader` now has:
  * `_ColorVariation` (per 20 m cell) and `_BaseOcclusion` (contact darkening);
  * a bark/foliage split: the two vertex colours are sienna bark (r > g) and a
    very dark foliage green (g > r), so `_BarkDarken` 0.55 and
    `_FoliageBoost` 2.2 are applied separately, gated by `_VertexColorTint`;
  * a ~1.4 m clump hash and an underside darkening on the crowns, plus
    `tree_foliage_detail.png` as a linear detail map.

### How to check / A-B

* Stand on the pad at spawn and look east: the concrete should show cracks,
  the yellow paint, and a blue-black (not pure black) rocket shadow.
* `SkyEnvironment.TwilightAmbientStrength = 0` restores the old terminator;
  at `sinEl ≈ 0` the shadow side should be visibly cooler with the floor on.
* Toggle `Look Grade` off/on: the pad, VAB and stack lose contact shading and
  the warm/cool separation, but the sky/terrain colours should not shift
  (they are custom shaders and do not read the volume).
* Toggle `PlanetSurfaceRenderer.MacroHorizonStrength` only for the airless
  terminator, not for this pass.

## Known limits / next levers

* The trees are still low-poly crowns; the material now breaks up their
  colour, but a better silhouette needs leaf cards or a new mesh, not a
  texture.
* The site is clear of clouds at this time of day; raising `EarthClouds.Coverage`
  is the lever if a cloud deck is wanted.
* The VAB has no emissive windows or floodlights yet. At night the building
  is a silhouette; a few emissive strips and the `HangarLight*` point lights
  are the natural next pass.
