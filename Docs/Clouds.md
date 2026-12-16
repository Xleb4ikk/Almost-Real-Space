# Clouds — real volumetric vapour at Earth proportions

`EarthClouds.asset` (`NoiseStyle = EarthClusters`) is a volumetric cloud deck, not a
2D mask extruded through the layer. It is rendered by `PlanetCloudsView` +
`PlanetClouds.shader`, the shared field lives in `GalilegoCloudField.hlsl`, and the
weather/cluster fields are baked on the CPU by `CloudNoise.cs`.

## Why the old clouds looked like scattered confetti

1. **The synoptic weather field was 2π too fine.** `BuildEarthWeatherCubemap`
   passed `2πR / weatherCellMeters` into `UnitNoise` as the Perlin lattice
   frequency. `UnitNoise` samples `direction * frequency` with `|direction| = 1`,
   so `frequency` is lattice cells per radian and one cell spans `R / frequency`
   metres of surface. The old `2πR / cell` formula put ~226 cells around Terra's
   great circle instead of ~36: the intended 197 km synoptic cell became a
   ~30 km ripple, and the four octaves stacked on top pushed most of the energy
   to 8–20 km. Rank-equalising that fine noise to a uniform cover then painted
   45 % of the sphere with tiny unrelated patches — the "облака в разнобой"
   screenshots. The frequency is now `round(R / cell)` (6 cells/radian on Terra
   → ~197 km systems, with the octave hierarchy taking care of L/2, L/4, …),
   so the same coverage forms large coherent systems with clear sky between them.
2. **The fill ramp spread partial cloud over the whole rim.** `localAmount =
   pow(amount, 0.6)` lifted small amounts strongly and `coverCols = Coverage * 1.45`
   admitted 65 % of the sphere, so every system outline filled with sparse
   2.5 km puffs. That produced uniform white "крупа" around the planet instead
   of clusters. The column now keeps a soft fill ramp for natural puffy edges,
   lets an independent mesoscale **clump field** break each system into banks /
   clusters with open lanes, and closes the deep core into a solid overcast
   shield (`fillMax` up to 1.38) so only the fringe is scattered puffs.

Two older bugs remain fixed for the same reason: the EarthClusters mask used to
be 2D (`SampleCloudEarthMask` filled the whole shell wherever the 2D mask said
cloud), and `_CldShapeTexelWorldSize` used to be clamped to 1 m so every shape
lookup hit the top mip and erased all billows. The texel sizes are
`1 / (freq * resolution)` (224 m shape at 128³, 7.8 m detail at 64³ on Terra
with the current profile).

## Why ground-level clouds had lines and speckles (fixed)

The user's launch-pad screenshot showed diagonal hatching across cloud faces and
salt-and-pepper "вкрапления" along every edge. Four separate causes were found
by A/B-toggling detail in the view march, detail in the shadow march, and the
early-out:

1. **The baked 3D noise was undersampled.** Shape 64³ stacked 4 Perlin / 3
   Worley octaves, so the finest cells were only 1.33 voxels/cell; detail 32³
   reached period 20 = 1.6 voxels/cell. Rank-equalising and thresholding that
   alias grain produced pitted, noisy cloud edges. The bake is now band-limited:
   `BuildShapeTexture` runs 3 octaves (periods 6/12/24) on a 128³ tile
   (5.3 voxels/cell at the finest), `BuildDetailTexture` runs periods 3/6/10
   × 2 octaves on 64³ (3.2 voxels/cell), and the detail field gets a periodic
   low-frequency domain warp plus a 45 % Perlin fBm share per octave so its
   Worley cells read as irregular puffs instead of a honeycomb. The bake is
   `Parallel.For` over voxels/texels (weather 3.8 s, detail 1 s, shape ~10 s
   on 32 threads instead of ~100 s single-threaded).
2. **The shadow ray marched the 15-500 m detail field with 54-900 m steps.**
   That aliased the sun transmittance into grid/stripes along the sun's screen
   projection. `EarthLightOpticalDepth` is now shape-only (no billow detail) and
   band-limits its shape LOD to the light step; the billow definition comes
   from a directional shading term at the view sample: two blurry detail
   fetches (`shadeLod = detailLod + 1.6`, i.e. ~300-500 m lumps) offset 150 m
   toward the sun, used as `billowShade` 0.78..1.22. Using a sharper shader LOD
   (`+0.85`) exposed the 167 m Worley lattice as a woven-mesh pattern, so the
   blurry LOD is deliberate.
3. **The view ray march sampled detail at mip 0 regardless of step size.** The
   old spacing `shapeTexel * 0.35` gave ~31 steps of up to 200 m across the
   4.5 km column from the ground, while the detail cells are 25-170 m. The
   march is now uniform and adaptive: `targetDs = max(14 m, pixelCone * refT *
   2.2)` (~35-50 m at ground level), capped by the profile's `StepCount` (96),
   and every lookup is band-limited to `sampleWorld = max(pixelWorld, ds *
   0.8)` (`shapeLod`, `detailLod`) with weather on the pixel footprint. The
   density output also gets a smoothstep skirt so silhouettes fade in softly
   instead of quantising onto step shells. A per-pixel interleaved-gradient
   jitter shifts each ray's sample grid by a random fraction of one step, turning
   the remaining coherent concentric-shell quadrature error into sub-pixel grain.
4. **The clear-sky early-out used one midpoint weather sample.** Rays whose
   midpoint direction fell in a clear column were discarded even when the
   entry/exit crossed a cloudy column, cutting whole cloud systems with a hard
   curved arc and straight-topped slivers. It now samples the synoptic cover at
   12 %, 50 % and 88 % of the marched segment and discards only if all three are
   clear (paths < 25 km; longer grazing paths are never discarded early).

`pixelCone` no longer uses `fwidth(rd)`: on the old 24×48 dome the derivative
jumped at triangle edges and fed seams into the LOD selection. `PlanetCloudsView`
passes an analytic `_CldPixelAngle = 2·tan(fov/2)/pixelHeight` global and builds
the dome at 48×96 minimum.

## Orbital and close-above distance — why the deck was holey (fixed)

Two reports, one root cause. At 477 km the clouds were white sheets punched
with 1–3 px holes and grain ("очень много мелкого шума"); at 60.8 km looking
down the same hard threshold became 8–30 px "swiss cheese" holes and ragged
confetti puffs. The weather cubemap is smooth there (`DebugMode = Coverage`
shows clean large blobs), turning detail erosion off (`DetailErosion = 0`)
changed almost nothing, and the alpha debug view put the holes in the density
itself: the 3D shape field is hard-thresholded per sample.

* The shape texture R carries three octave bands (periods 6/12/24 on the 28.7 km
  Terra tile → finest 1.2 km); the second shape octave is sampled 1.93× finer
  (0.62 km). At 477 km one pixel is ~0.85 km, so those octaves are only 1–2 px
  wide and `saturate((normShape - threshold) / localCov)` turns them into
  binary holes. At 60 km the same octaves are 8–30 px — no longer noise, but
  the threshold still cuts every mid-coverage (`localCov < 1`) column into
  explicit holes. The per-pixel IGN jitter and the 2.5 km evolution wave
  (`evolve` on the second octave's GBA channels, ±38 % of `localCov`) add
  another sub-pixel modulation.
* `shapeLod` was clamped at 0 (`max(…, 1)`), so at 100–180 km the LOD stayed at
  mip 0 while the footprint was already 200–300 m; and mips ≥ 2 of the 128³
  shape tile alias period 24 (1.33 texels/cell), so raising the LOD alone did
  not remove the grain.

Fix (`GalilegoCloudField.hlsl`, `PlanetClouds.shader`):

* `CldEarthDensityWithWeather` takes an explicit `shapeBlur` computed from the
  unclamped view-pixel LOD `log2(pixelFootprint / shapeTexel)` via
  `CldEarthShapeBlur(lod, aboveLayer)`. `aboveLayer` is
  `smoothstep(_CldTopRadius - 400, _CldTopRadius + 1200, |camera - centre|)`:
  below/inside the layer (ground, flight, EVA under the deck) the threshold is
  only a distant/horizon guard (`smoothstep(-2.6, -1.3, lod)`), so ground
  cumulus keeps its puffs and gaps; above the layer (looking down at cloud
  tops) it fills from ~25–30 km up (`smoothstep(-3.8, -3.0, lod)`): raw lod
  ≈ −3.5 at 25 km, −2.95 at 30 km, −2.2 at 40 km, −1.4 at 60 km, −0.5 at
  100 km, +1.9 at 477 km. Ground/low-altitude overhead views stay on the exact
  old detail path.
* The far density is continuous filled coverage:
  `smoothstep(0.08, 1.0, localCov + noise)`. The `noise` slot blends from the
  resolved shape texture, `(normShape - 0.5) * 0.65`, to the band-limited
  procedural macro field, `macro * 0.95`, by
  `macroMix = smoothstep(-1.2, -0.3, lod)`. Close above the deck (20–100 km)
  the shape fill gives crisp puffy structure with no zero-cut holes — pure
  macro there looked like out-of-focus bokeh; from ~120 km the 0.62 km shape
  octave would be sub-pixel, so the macro field takes over. `macro` is a
  domain-warped two-octave value noise at a **fixed world cell** (≈ 11 km /
  5.4 km on Terra, `shapeFreq * 2.6`); each octave fades out below 2–4 px, so
  477 km, 1200 km and whole-disc views stay alias-free. The frequency must be
  fixed in world space: tying it to the pixel footprint (`2^-shapeLod`) made
  the cell size change with ray length and produced radial streaks at
  250–300 km.
* The evolution wave fades with the same blur factor. The view density uses the
  noise slot, while the self-shadow light march (`withDetail == false`) uses
  only the smooth column coverage — macro-driven density inside the light march
  embossed the lumps into dark creases.
* Ground cloud shadows (`SampleCloudShadowDirection`) and the underwater sky
  window (`CldEarthDensity`) pass `shapeBlur = 0, macroMix = 0`, keeping their
  old samples bit-for-bit. The self-shadow march computes its blur from the
  view pixel footprint (`pixelWorld`) and the same `aboveLayer`, not from the
  light step `foot`, so the outer light steps at ground level keep their
  original step-spacing band-limit.
* Measured A/B at 477 km: mean |3×3 high-pass| on bright cloud pixels fell
  0.0313 → 0.0055 (~5.7× less pixel grain) and bright cloud area rose
  0.148 → 0.309 of the frame (the holes filled in). Visually checked overhead
  and oblique 477 km, 150 / 180 / 250 / 300 / 1200 km, 60 / 50 / 40 / 30 /
  25 km top-down, 26 km horizon and the ground launch-site view (unchanged
  puffy cumulus, soft shadows).

## The EarthClusters field (unchanged layout, updated sizes)

`CloudNoiseBaker.BuildEarthWeatherCubemap` bakes a 256² cubemap in the shader's
body frame (the sim bridge maps the astro north pole +Z to **+Y**, so latitude is
`asin(direction.y)` and yaw turns around +Y):

| channel | meaning |
|---|---|
| R | synoptic cloud-cover potential, **rank-equalised to uniform [0,1]** over the sphere |
| G | vertical development / cloud-top height potential 0..1, correlated with the systems |
| B | mesoscale clumping field, **rank-equalised to uniform [0,1]**, independent warp/seeds, 2.6× weather frequency |
| A | cloud type: 0 = smooth stratiform deck, 1 = cellular cumulus / puffy field |

The cover potential is `0.5 + 0.22·plan + 0.52·main + 0.12·meso + 0.10·fine`:
`main` is 4 octaves of domain-warped Perlin at the weather frequency, `plan` is
a half-frequency planetary field so system sizes vary, and `meso`/`fine` only
roughen the outlines. The clump field is built from different seeds at the same
warped direction, 2.6× the weather frequency. Depth and type are large-scale
fields: deep systems grow tall tops, their cores read as stratiform decks,
fair-weather fringes as cumulus (`type = 0.52 + 0.62·(typeNoise-0.5) +
0.18·(cluster-0.5) + 0.20·(depth-0.35)`). There are **no zonal climate belts**
(ITCZ / storm tracks / subtropical minima): rank-equalisation makes the field
isotropic, so systems occur at every latitude instead of piling clouds into
bands. Deep-convection strength (`storm`) is derived in the shader from depth
and column amount.

Sizes are authored in **real-Earth kilometres** and scaled by
`body.Radius / 6 371 000`:

| parameter | Earth value | Terra (R = 1 143 000 m, scale 0.17941) |
|---|---|---|
| `EarthWeatherCellKm` | 1100 km synoptic base wavelength | **197.3 km → 6 lattice cells/radian**, systems ~200–400 km |
| clump field | weather cell / 2.6 ≈ 420 km Earth | **~76 km** mesoscale cloud banks / clusters |
| `EarthClusterCellKm` | 160 km 3D tile (6 base cells → ~27 km masses) | **28.7 km tile → ~4.8 km cumulus masses** |
| `EarthDetailCellKm` | 2.8 km | **502 m** (billows/wisps at 100–300 m) |

`WeatherLongitudeOffsetDegrees = 164` rotates the weather field around the
pole so the launch site (lat −6.36, lon 241.87) sits in a broken cumulus field
(cov 0.69, depth 0.42, cluster 0.96, type 0.56): the ground view shows clusters
of cumulus with blue gaps instead of clear sky or an overcast core.

## Column, clump and fill (`GalilegoCloudField.hlsl`)

* `CldEarthColumn`: `coverCols = min(1, Coverage * 1.12)` (the 12 % margin is the
  ragged fringe), `amount = saturate((cov - (1 - coverCols)) / coverCols)`,
  `storm = saturate((depth - 0.55) * 2.2) * saturate((amount - 0.45) * 2.0)`.
  Top height = `lerp(0.34, 1, pow(dev, 0.92))`, scaled down at the fringe and
  lifted by type.
* `CldEarthDensityWithWeather`: the mesoscale clump modulates the column
  multiplicatively over the whole system:
  `clump = 1 + (cluster - 0.5) * 2 * ClusterStrength` — `ClusterStrength = 0.55`
  gives the range 0.45..1.55 with mean 1 (coverage unchanged); `0` disables
  the splitting and leaves smooth systems. `amountEff = saturate(amount * clump)`,
  `localAmount = pow(amountEff, 0.60)`,
  `fillMax = lerp(1.14, 0.85, type) + 0.16·storm`, then deep cores are closed
  up: `fillMax = lerp(fillMax, 1.38, smoothstep(0.55, 0.92, amountEff))`, and
  `localCov = min(1.18, localAmount * env * fillMax)`. The envelope `env` still
  tapers puffy cumulus tops and keeps stratiform decks flat. A dense core has
  `localCov > 1`, which pushes the 3D shape threshold below zero and gives a
  solid white shield; edges stay at 0.05–0.5 and keep separate 4.8 km puffs.
* Layer: **9 000–13 500 m** above sea level (4.5 km thick). The highest sampled
  terrain on Terra is 8 752 m, so the deck clears the mountains.
* `Coverage = 0.45` is the target fraction of the sphere belonging to cloud
  systems: 50.4 % of columns are admitted (with the fringe margin), the 3D
  shape and detail erosion take the visible fraction down to the measured
  numbers. `CloudProbe.CoverageEstimate` (1500 Fibonacci columns, 40 vertical
  samples, same formulas/textures as the shader) gives:

  | metric | value |
  |---|---|
  | cloudy columns (amount > 0.001) | 0.50 |
  | any cloud, alpha > 0.02 | **0.33** |
  | optically thick, alpha > 0.5 | **0.28** |
  | mean vertical alpha | 0.276 |
  | mean top height | 0.47 |

  The cover bins are strongly bimodal — clear bands have almost no cloud while
  cloudy systems are nearly overcast — which is the cluster signature:
  cov < 0.45 → mean alpha 0.00; 0.45–0.58 → 0.08; 0.58–0.72 → 0.34;
  0.72–0.86 → 0.71; > 0.86 → 0.84.

## Wind drift and local evolution

Wind moves the **whole cloud field** as one rigid zonal rotation around the body's
spin axis (+Y): `PlanetCloudsView` folds the rotation into `_CldWorldToBody`, so the
weather cover, clump field, 3D shape, detail billows and cloud shadows all drift in
step. The linear speed is `|WindVelocityMps|` at the cloud-layer middle radius, and
the angle wraps by 2π in double precision. Do not go back to translating only the
3D noise offsets (`_CldWindOffset` and friends are zero): the weather cubemap is
anchored to the body, so puffs streamed across the sky and were erased at the same
fixed weather-contour line — the "cloud deletion line" seen under time warp. The
per-octave translation also desynchronised the 1.93× shape octave (1.37× wind ×
1.93× frequency) and popped at the tile wrap.

Local shape evolution is a separate, **directional wind shear** inside that
advected frame — not an in-place morph. The old implementation (2026-12-15) fed
global sine weights (`_CldMorphWeights`, 1200 s periods), a breathing octave
cross-fade (`_CldOctaveMix` 0.32 ± 0.10) and a ±1300 m oscillating warp; it made
whole clouds inhale/exhale in sync, cross-fade one shape into a different one at
the same spot and wobble the 1.93× octave back and forth at up to ~10 m/s
(faster than the wind itself) — the unnatural "clouds melting into each other"
look. It is replaced by:

* **Layer slip.** The second shape octave (1.93× finer ≈ 2.5 km puffs) is sampled
  through an extra zonal rotation at `wind + ShapeSlipSpeedMps` (`_CldShape2Rot`,
  cos/sin of a double-precision angle wrapped mod 2π). It slides continuously past
  the base 4.8 km masses, so puffs grow on the windward side of a cloud and dissolve
  on the leeward side. The octave mix is fixed at 0.68 / 0.32 again (no cross-fade).
* **Detail slip.** The 0.5 km detail layer drifts slightly faster again
  (`_CldDetailRot`, default +3.5 m/s). Both density erosion and the directional
  billow shading in `PlanetClouds.shader` use the same rotated coordinate, so the
  shading stays locked to the visible wisps.
* **Vertical shear.** `VerticalShearMps` (default 1.2 m/s across the layer) offsets
  the noise sample downwind by `zonal · _CldShapeShearMeters · h`, where `h` is the
  height fraction in the layer and `zonal = (z, 0, -x)/r` is the unit tangent along
  the spin rotation (its length `sin(colatitude)` matches the rigid wind vanishing
  at the poles). Cloud tops lean and stream downwind relative to the base. The lean
  relaxes monotonically as `speed · 600 s · (1 − exp(−t/600 s))` (≈ 720 m steady
  tilt at the default): it never reverses, never grows unbounded (a growing offset
  would eventually smear the 3D noise into vertical streaks and lose float
  precision), and is never wrapped (the tile is periodic along lattice axes, not
  along zonal, so wrapping the zonal offset would pop).
* **Advected growth/decay.** `EvolutionStrength` multiplies `localCov` by
  `1 + clamp(evolve · strength, ±0.38)`, where `evolve` is a zero-centred mix
  `(shape2.g − 0.48)·0.55 + (shape2.b − 0.48)·0.30 + (shape2.a − 0.48)·0.15` of the
  drifting second-octave Worley channels. Because the field translates with the
  layer, every patch thickens and thins in sequence (a travelling wave) instead of
  a planet-wide pulse; mean coverage is conserved.

All angles run in double in `PlanetCloudsView` and wrap mod 2π; the shader only
applies a `RotateY` (cos/sin uniforms) and a height shear offset — no per-sample
trig and no extra texture fetches. Profile fields live under
`Локальная эволюция формы (ветровой сдвиг слоёв)` in `CloudProfile` /
`EarthClouds.asset`.

## Ray march and lighting (`PlanetClouds.shader`)

* Camera-centred dome with `SkyDomeLayout.Radius(camera)`; analytic shell
  intersection; `ZTest Always` + depth/planet occlusion as before.
* Steps: uniform adaptive `targetDs = max(14, pixelCone * (marchStart +
  totalPath/2) * 2.2)`, at least 16, at most the profile's `StepCount` (96);
  per-pixel IGN jitter; `sampleWorld = max(pixelWorld, ds * 0.8)` drives
  `shapeLod`/`detailLod` (weather uses the pixel footprint). The unclamped
  view-pixel LOD feeds `CldEarthShapeBlur(lod, aboveLayer)`: above the deck the
  thresholded 3D shape gives way to filled coverage (shape-texture fill from
  ~25–30 km, band-limited macro from ~120 km); below the deck only distant
  horizon rays blend (see the orbital/close-above section). Early-out: three
  synoptic-cover samples at 12/50/88 % of the path, discard only if all clear
  and `totalPath < 25000`.
* **World-space lighting is radiometrically matched to the ground**:
  `_CldIntensity` scales `_CldRadianceScale` (`_TerrainRadianceScale = 2.8`),
  `_CldSkyAmbient` is `_SkyAmbientColor * _SkyAmbient * TerrainRadianceScale`,
  `sunTint` is pulled 42 % toward neutral and warmed 25 % at low sun so clouds
  read white under the warm low sun. `Intensity = 2.1` is calibrated against
  the surface brightness.
* Self-shadow: 5 doubling steps toward the sun starting at `max(8, thickness *
  0.012)` (54 m), **shape-only** and band-limited to the light step; light
  optical depth uses an effective extinction `lerp(1, 0.92, MultipleScattering)`
  and the 3-octave transmittance `0.25·exp(-τ) + 0.42·exp(-0.30τ) +
  0.33·exp(-0.08τ)` blended by `0.82·MS`. Powder, Henyey-Greenstein phase
  (g = 0.78, forward-lobe weight 0.48), a directional billow shade (two
  blurry detail fetches `shadeLod = detailLod + 1.6`, offset 0.30 tile toward
  the sun) and a sky + multiple-scattering ambient that now drops from 0.86 at
  cloud top to 0.28 at the base (`ambHeight = lerp(0.28, 0.86, smoothstep(0,1,
  hFrac))`) complete it.
* `PlanetCloudsView` sets only shader globals (`_CldDebugMode`,
  `_CldNoiseStyle`, `_CldClusterStrength`, `_CldPixelAngle`, …); a loose
  material-property override makes SRP Batcher shadow the global and breaks
  runtime profile switches.
* Profile rebuild keys: changing `EarthClusterCellKm`, `EarthDetailCellKm`,
  `EarthWeatherCellKm`, `WeatherLongitudeOffsetDegrees`, `NoiseSeed`, texture
  resolutions or the body radius rebakes; `Coverage`, `ClusterStrength` and the
  optics are live shader globals.
* Current `EarthClouds.asset` optics: `Extinction 0.009`, `PhaseAnisotropy
  0.78`, `PowderStrength 0.30`, `MultipleScattering 0.88`, `Intensity 2.1`,
  `DetailErosion 0.80`, `StepCount 96`, `LightSteps 5`,
  `ShapeTextureResolution 128`, `DetailTextureResolution 64`.

## Ground shadows and other shaders

`SampleCloudShadowDirection` in `GalilegoCloudField.hlsl` traces 2–5 samples up to
the light through the same weather + clump + shape field (no second 2D mask),
clamps the ground shadow to ≥ 0.20 direct sun and blends by
`CloudShadowStrength = 0.7`. It is shared by terrain, water, grass and decor.
The underwater Snell window (`GalilegoSkyRadiance.hlsl` → `CldEarthSkyCoverage`)
uses the new field too. `AlienClouds_Legacy.asset` (`NoiseStyle = 0`) still
uses the original three-band path unchanged.

## Checking it

Outside `Assets/`:

```powershell
# bake + scale log, coverage numbers, weather grid, local weather
unity command run_script --file AgentScripts/CloudProbe.cs --entry CloudProbe.Report
unity command run_script --file AgentScripts/CloudProbe.cs --entry CloudProbe.CoverageEstimate
unity command run_script --file AgentScripts/CloudProbe.cs --entry CloudProbe.WeatherStats
unity command run_script --file AgentScripts/CloudProbe.cs --entry CloudProbe.WeatherGrid
unity command run_script --file AgentScripts/CloudProbe.cs --entry CloudProbe.FindCloudySpot
unity command run_script --file AgentScripts/CloudProbe.cs --entry CloudProbe.LaunchScan

# whole-disc / high-altitude cloud shot: body, altitude above surface, sun offset lon/lat (deg)
unity command run_script --file AgentScripts/CloudOrbitShot.cs --entry CloudOrbitShot.Place \
  --args '["Terra", 1500000, 20, 10]'

# fixed camera over a body point: lat, lon, altitude (m), azimuth, pitch
unity command run_script --file AgentScripts/BandShot.cs --entry BandShot.Place \
  --args '["Terra", 15, 263, 26000, 0, -30]'

# hot-reload the cloud shader/profile while Play mode is running
unity command run_script --file AgentScripts/CloudTools.cs --entry CloudTools.Reimport
```

Debug modes on the profile: 1 alpha, 2 coverage (R), 3 transmittance, 4 step
fraction, 5 shape LOD, 6 clump field (B), 7 vertical depth (G), 8 weather LOD.

Expected numbers on Terra (seed 1337, final `EarthClouds.asset`): bake ≈ 15 s
parallel (weather 256² ~3.8 s, shape 128³ ~10 s, detail 64³ ~1 s); weather cell
197 347 m, clump ~76 km, cluster cell 28 705 m, detail cell 502 m; texel sizes
224 m shape / 7.8 m detail; coverage ~0.33 visible (alpha > 0.02) / ~0.28
opaque (alpha > 0.5). StepCount 96 / LightSteps 5 gave the same clean ground
look as 128/6 in the final A/B.
`recompile` alone does not pick up `.shader`/`.hlsl` edits when no C# changed:
run `CloudTools.Reimport` after editing shaders.

## Limits

* One cloud species: cumulus / stratocumulus columns. There is no separate thin
  high cirrus veil or anvil yet.
* The clump field scale is tied to the weather cell (2.6× frequency); change
  `EarthWeatherCellKm` to rescale the whole hierarchy (systems and clusters).
* The cloud layer is static above terrain; it is intentionally set above the
  highest Terra peak rather than ray-tested against the terrain on the GPU.
* Looking down from above the deck, from ~25–30 km up the thresholded 3D shape
  is replaced by filled coverage: close above (20–100 km) it is textured by the
  resolved shape value with no zero-cut holes, and from ~120 km the shape
  octaves become sub-pixel and the fixed-cell band-limited macro takes over.
  Below/inside the layer (ground, low flight, EVA under the deck) the detailed
  puffs + gaps stay (only horizon rays blend), so ground cumulus is unchanged;
  the system layout stays driven by the weather cubemap and clump field at every
  altitude.
* Shape texture is 128³ (bake ~10 s parallel, ~25 s cold single-threaded);
  96³ is the minimum for the 3-octave period-24 lattice to stay at >= 4
  voxels/cell. Detail is 64³ so the period-20 Worley octave is 3.2 voxels/cell.
* Detail billow shading is deliberately evaluated at a blurred mip
  (`detailLod + 1.6`); sharper LODs reveal the ~167 m Worley lattice as a
  woven-mesh pattern even after the domain warp and Perlin mix.
