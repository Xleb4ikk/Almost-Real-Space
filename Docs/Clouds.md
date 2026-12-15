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
`1 / (freq * resolution)` (448 m shape, 15.7 m detail on Terra with the current
profile).

## The EarthClusters field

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

## Ray march and lighting (`PlanetClouds.shader`)

* Camera-centred dome with `SkyDomeLayout.Radius(camera)`; analytic shell
  intersection; `ZTest Always` + depth/planet occlusion as before.
* Steps: `ceil(path / (shapeTexel * 0.35))`, clamped 16..72, spacing `u^1.3`.
* **World-space lighting is radiometrically matched to the ground**:
  `_CldIntensity` scales `_CldRadianceScale` (`_TerrainRadianceScale = 2.8`),
  `_CldSkyAmbient` is `_SkyAmbientColor * _SkyAmbient * TerrainRadianceScale`,
  and colour is kept a little toward neutral so clouds read white under warm
  low sun. `Intensity = 1.15` is calibrated against the surface brightness.
* Self-shadow: 5 steps towards the sun starting at `max(8, thickness * 0.012)`
  (54 m) and doubling, **including the billow detail**; light optical depth
  uses an effective extinction `lerp(1, 0.92, MultipleScattering)` and a
  3-octave multiple-scattering transmittance; powder, Henyey-Greenstein phase
  (g = 0.62) and a small sky + multiple-scattering ambient fill complete it.
* `PlanetCloudsView` sets only shader globals (`_CldDebugMode`,
  `_CldNoiseStyle`, `_CldClusterStrength`, …); a loose material-property
  override makes SRP Batcher shadow the global and breaks runtime profile
  switches.
* Profile rebuild keys: changing `EarthClusterCellKm`, `EarthDetailCellKm`,
  `EarthWeatherCellKm`, `WeatherLongitudeOffsetDegrees`, `NoiseSeed`, texture
  resolutions or the body radius rebakes; `Coverage`, `ClusterStrength` and the
  optics are live shader globals.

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

Expected numbers on Terra (seed 1337, final `EarthClouds.asset`): bake ≈ 12.8 s
at weather 256², shape 64³, detail 32³; weather cell 197 347 m, clump ~76 km,
cluster cell 28 705 m, detail cell 502 m; coverage 0.33 visible (alpha > 0.02)
/ 0.28 opaque (alpha > 0.5). The volume shader did no extra texture fetches in
the raymarch loop, so frame cost is the same as the previous EarthClusters pass.
`recompile` alone does not pick up `.shader`/`.hlsl` edits when no C# changed:
run `CloudTools.Reimport` after editing shaders.

## Limits

* One cloud species: cumulus / stratocumulus columns. There is no separate thin
  high cirrus veil or anvil yet.
* The clump field scale is tied to the weather cell (2.6× frequency); change
  `EarthWeatherCellKm` to rescale the whole hierarchy (systems and clusters).
* The cloud layer is static above terrain; it is intentionally set above the
  highest Terra peak rather than ray-tested against the terrain on the GPU.
* At orbital distances the 4.8 km cumulus masses are only a few pixels wide
  (and ~9 px from 350 km); the field then reads as textured puffs inside
  coherent clusters. That is the 3D shape LOD, not weather speckle — the
  cluster layout stays driven by the synoptic + clump fields.
* Shape texture is 64³; bumping it to 128³ would sharpen individual billows but
  multiplies the CPU bake time (~5× the shape portion).
