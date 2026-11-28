# Mountains — why the relief reads as absent or unnatural

Short version: the height function still contains mountains. They disappear in
three separate layers, and each body fails in its own way:

| Body | What the height function does | What the renderer does | What the player sees |
|---|---|---|---|
| Terra (`EarthLike_Perlin`) | tall peaks (max 8.66 km) but most land is a 12–23 m shelf/plain; mountains are isolated smooth cones | 219 m per vertex at 30 km, 3.5 km at 200 km; **no `MacroNormal`** | a smooth low-poly map with a few spikes |
| Metus (Mars-like) | max 3.68 km, p90 0.55 km; **4.24× flatter than its own editor preview** | 77 m per vertex at 30 km; **no `MacroNormal`**, no detail normal; **Earth photo textures** | a dark green smooth ball |
| Artemis (Moon) | max 4.09 km, slope p90 10°, p99 24°; crater rims are the mountains | 39 m per vertex at 30 km; **2048×1024 `MacroNormal` + `MacroAlbedo` + horizon** | cratered, readable from 30 km |

The Moon is the healthy control: it is the only body with a baked macro normal
and a fine LOD, and it is the only one whose relief survives altitude.

## How this was measured

The diagnostics live outside `Assets/`, so they never trigger an import or a
domain reload:

| Script | What it does |
|---|---|
| `AgentScripts/TerrainAudit.cs` | samples the production `HeightfieldTerrain` per body, writes equirectangular shaded-relief maps and near-surface patches under `AgentScripts/out/audit/` |
| `AgentScripts/TerrainVariants.cs` | the same sampler with profile ablations (plain off, beach off, ridged mode, tail, detail) and area-weighted statistics |
| `AgentScripts/TerrainShot.cs` | places the Play-mode camera at a body point with noclip and a level horizon; screenshots under `AgentScripts/out/ingame/` |

The samples call the same `TerrainNoise.SampleHeight` the Burst tile job and
physics use, so these are model numbers, not a reimplementation.

**Scale trap.** The runtime Terra is **R = 1,143 km**, not 6,371 km (the scene's
`BodyAuthoring.Radius`; `Sol` is real-scale, the planets are compressed). All
slope and metres-per-vertex numbers below use 1,143 km. The profile's 13.66 km
amplitude is an Earth-scale amplitude on a 5.57× smaller body, so the mountains
are proportionally much steeper than Earth's.

## Terra — the profile was flattened

Current game preset: `Assets/_Project/Profiles/Terrain/EarthLike_Perlin.asset`,
seed `24334543`, `AmplitudeMeters = 13,662`, `PlainMix = 0.85`,
`PlainFrequency = 2`, `OrogenyFloor = 0.15`, `RidgedMix = 0.7`,
`RidgedMode = 1` (multifractal), `BeachShelfWidth = 0.03`,
`BeachShelfWidthMaxScale = 14`, `DetailMix = 0`, no `TextureDetailNormal`.

Area-weighted 512×256 statistics on land (pixel ≈ 14 km):

| Variant | land p50 | land p90 | land p99 | max | slope p90 | slope p99 | land > 1 km |
|---|---:|---:|---:|---:|---:|---:|---:|
| **as-is** | **23 m** | **1,352 m** | **4,133 m** | 8,660 m | **5.6°** | **13.2°** | **13.9 %** |
| beach shelf off | 214 m | 1,680 m | 4,676 m | 8,660 m | 6.5° | 14.2° | 18.9 % |
| plains off (`PlainMix = 0`) | 23 m | 1,512 m | 5,440 m | 8,660 m | 8.3° | 16.8° | 12.4 % |
| ridged legacy (`RidgedMode = 0`) | 56 m | 3,732 m | 7,858 m | 8,914 m | 10.3° | 19.9° | 33.7 % |
| beach+plain off | 203 m | 2,238 m | 5,853 m | 8,660 m | 9.5° | 18.0° | 16.3 % |
| all off (tail, legacy ridges, plain, orogeny, beach) | 478 m | 7,207 m | 9,542 m | 12,024 m | 15.9° | 24.5° | 44.0 % |
| old `EarthLike.asset` preset (legacy ridges, `PlainFrequency = 1.8`) | **1,136 m** | **3,794 m** | **5,906 m** | 7,627 m | **11.2°** | **28.5°** | **54.2 %** |

Three knobs account for the loss:

1. **`RidgedMode = 1` (multifractal).** On its own it drops land p90 from
   3,732 m to 1,352 m and slope p90 from 10.3° to 5.6°. The current preset is
   the multifractal one; the old preset used the legacy ridged sum.
2. **`PlainFrequency = 2`.** The plain mask is ten times wider than the old
   `PlainFrequency = 10`; with `PlainMix = 0.85` it pulls whole regions toward
   `PlainElevation = 0.1` (≈1,366 m) and leaves only isolated peaks between
   them. Turning plains off lifts p99 by 1.3 km and slope p90 by 2.7°.
3. **The beach shelf.** Its width is in continent-mask units and is multiplied
   up to 14× (`0.03 → 0.42` raw units). On Terra's huge continent mask that
   covers most of the lowland and pulls it to `BeachShelfAltitude = 12 m`;
   median land height is 23 m. Width 0.008 with no scale (or `MaxScale ≈ 4`)
   restores the median to ~200 m and 5 % more land above 1 km.

For context, `git show d412628` is the commit that reshaped this profile for
continental connectivity: it moved `PlainFrequency` from 10 to 2, added the
orogeny belts (`OrogenyFloor = 0.15`) and reduced `BeachShelfWidth` from 0.08
to 0.03. That fixed the archipelago coastline and the inland lakes, but the
wide plains plus the shelf are what removed most of the mountain coverage.

`OrogenyFloor = 0.15` is not the main culprit: disabling the belts changes p90
by only +50 m, because the belt mask already covers most of the land.

### The shape is also too smooth

Even the peaks are smooth cones:

* `DetailMix = 0` — no added high-frequency terrain.
* The base fBm has 10 octaves, but the top octave is a **112 m** lattice with a
  **27 m** amplitude on this body; it is quintic value/Perlin noise, so it is C2
  smooth. There is no erosion, ridge sharpening, thermal talus or strata.
* `TextureDetailNormal` and `TextureDetailNormalSteep` are **null**. The
  shader's micro-normal branch is gated by `_TerrainDetailMean > 0` (the
  airless-regolith mode), which Terra has at 0 — so there is no rock normal at
  all. The albedo textures only paint colour; they do not shade facets.
* The in-game 120 m shot (`AgentScripts/out/ingame/ingame_terra_day_peak_120m.png`)
  is a smooth dune-like slope with visible texture moiré, not rock.

## LOD and the missing macro normal

`PlanetSurfaceRenderer.ResolutionForDepth` keeps the on-screen quad at ~5 px,
by design. The physical vertex spacing that this produces on each body:

| Body | settings | 30 km altitude | 200 km altitude |
|---|---|---:|---:|
| Terra | TileRes 65, MaxDepth 12, Split 3.5, halve every 3 | depth 8 / res 32 → **219 m** | depth 5 / res 16 → **3.5 km** |
| Metus | TileRes 129, MaxDepth 12, Split 3, halve every 3 | depth 8 / res 64 → **77 m** | depth 5 / res 32 → **1.2 km** |
| Artemis | TileRes 129, MaxDepth 15, Split 5, no halving | depth 7 / res 129 → **39 m** | depth 5 / res 129 → **157 m** |

At 200 km Terra has one vertex per 3.5 km — a 20 km-wide mountain is six
quads. The shader has a mechanism for exactly this gap: `MacroNormal` /
`MacroAlbedo`, sampled by `fwidth(dir)` against the map's texel angle. Only
Artemis has it:

| Profile | MacroAlbedo | MacroNormal | MacroHorizon | Far-disc NormalMap |
|---|---|---|---|---|
| Artemis | 2048×1024 | 2048×1024 | two maps | assigned |
| Terra | **null** | **null** | null | **0** |
| Metus | **null** | **null** | null | **0** |

So Terra and Metus have nothing to carry relief between the ~5-px mesh quad and
the albedo texture. At altitude the mountains melt into the mesh; from outside
the chunk range, `BodyFarDiscView` draws a **flat coloured disc** (Terra bakes
albedo, but its `NormalMap` is unset; `BodyView.EnsureFarProxy` copies
`terrain.MacroNormal`, which is null for Metus).

`LunarMacroMapBaker` is lunar-specific (`LunarParams`, `LunarRelief.Sample`); a
generic baker that calls `TerrainNoise.SampleHeight` for any `HeightfieldTerrain`
does not exist. That is the single biggest missing piece for Terra and Metus.

## Metus (the "Mars" world) — flat by design, and previewed at the wrong scale

`Assets/_Project/Profiles/Terrain/MarsLike_Metus.asset`, seed `4242`:

* `AmplitudeMeters = 14,161`, `HeightUnitMeters = 60,000`.
* `MarsLikePlanetFactory` sets `Amplitude = HeightUnit × (R / 3389.5 km)`;
  for R = 800 km that is 0.236 → 14,161 m. The generator's 1.0 normalized
  height is 60 km of real Mars; the game multiplies it by 14.16 km.
* The factory's own preview (`MarsLikePlanetFactory`, line ~391) renders with
  `unitKm = HeightUnitMeters / 1000` = **60 km**, i.e. **4.24× taller** than
  the game. The preview is what makes the relief look dramatic; the game is
  the flat one.

Measured on the production function:

| Variant | p50 | p90 | p99 | max | slope p90 | slope p99 |
|---|---:|---:|---:|---:|---:|---:|
| as-is | 167 m | 552 m | 1,064 m | 3,683 m | 0.6° | 2.6° |
| craters off | 187 m | 549 m | 1,059 m | 3,683 m | 0.5° | 2.1° |
| volcanoes off | 62 m | 541 m | 1,051 m | 1,340 m | 0.6° | 2.2° |
| amplitude = 60,000 | 991 m | 2,353 m | 4,513 m | 15,604 m | 2.3° | 9.0° |

The craters contribute almost nothing to p99 (1,059 vs 1,064 m); the only real
"mountain" is the volcanic province (turning it off drops the maximum from
3.68 km to 1.34 km). The rest of the world is a smooth 0.5 km shell.

Two more Metus problems, both visible in the same frames:

* **Earth photo textures.** `TextureLow/Mid/High/Steep` use the same GUIDs as
  `EarthLike_Perlin` (`a5d810…`, `21a155…`, `efa875…`, `1363d3…`) and
  `DetailAlbedoMean = 0`, so the Earth grass/dirt albedo replaces the red Mars
  palette. The in-game ground is green-brown.
* **Distance/exposure.** Metus is at 6.14e11 m (≈4.1 AU) from Sol;
  `_TerrainSun = 0.225` versus Terra's 1.0, while the camera exposure is fixed
  at the daylight value. The 120 m and 30 km shots read almost black
  (RGB ≈ 6,12,3). This is a lighting/exposure issue rather than relief, but it
  makes the mountains unjudgeable in flight and should be reproduced with the
  ship at the same body before it is called a bug.

## Artemis (the Moon) — the control

* `LunarRelief` with crater morphology, `MinCraterDiameterMeters = 12`,
  `NormalEpsilonMeters = 2`, `DetailAlbedoMean ≈ 0.29`, regolith normal set.
* Land p90 1,286 m, p99 2,234 m, max 4,093 m; slope p90 10.1°, p99 24.0°;
  local relief p90 1.9 km. Disabling craters drops slope p90 to 1.3°, i.e. the
  roughness **is** the craters.
* The 30 km shot shows a proper crater field; the 120 m highland shot is soft
  because the craters there are small and the regolith normal is centimetre
  scale. That is plausible for a 412 km airless body, not a missing-mountain
  bug.
* The Moon has no tectonic ranges. Its "mountains" are crater rims and basin
  rings; expecting an Everest/Himalaya skyline there is a content expectation,
  not a renderer defect.

## Far disc

`BodyFarDiscView.NormalMap` is only assigned from `HeightfieldTerrain.MacroNormal`
(`BodyView.EnsureFarProxy`). Terra has `BakeTerrainAlbedo = 1` but no normal
map; the far disc is a colour map on a flat quad. Artemis has both maps and its
disc reads as a cratered world. If a body is seen beyond the chunk range, this
is the whole representation.

## Applied fix (2026-11-27)

The diagnosis above is the "before". The game now has the following:

**Terra profile** (`EarthLike_Perlin.asset`): `RidgedMode = 0`,
`RidgedMix = 0.55`, `PlainFrequency = 4`, `PlainMix = 0.85`,
`PlainSharpness = 0.3`, `PlainElevation = 0.05`, `OrogenyFrequency = 3`,
`OrogenyFloor = 0.3`, `OrogenyGain = 0.7`, `BeachShelfWidth = 0.02`,
`BeachShelfWidthMaxScale = 8`, `BeachShelfMaxHeightMeters = 400`,
`DetailMix = 0.015`, `DetailFrequency = 1500`, `DetailOctaves = 6`,
`ColorNoiseStrength = 0.05`, `ColorDetailStrength = 0.08`, and the lunar
rock/scree normal set at `DetailNormalStrength = 0.3`.

Measured on the final profile: land p50 **472 m**, p90 **3,557 m**, p99
**7,035 m**, max **8,788 m**, slope p90 **8.8°**, p99 **16.7°**, land above
1 km **36.4 %**. That is a deliberate middle ground: the old flat profile had
13.9 % above 1 km, the first mountain pass 42.6 %; the plains are back
(`PlainFrequency 4`, `PlainMix 0.85`, target 683 m) while the belts still stand.

**The coastal cliff.** The first mountain pass also produced the screenshot
regression: a 2 km green wall at the shore with a beach strip at its foot and
"no plains". The beach shelf pulled **any** land above its 12 m target with
weight 1 at the waterline, including a 2 km coastal plateau, then decayed over a
narrow mask band — a vertical step at the shelf's inner edge. `BeachShelfMaxHeightMeters`
(400 m on Terra) now fades the shelf out with height: a low coast gets a beach,
a high coast keeps its own rock. The shelf is no longer a continental planer.

**Metus** (`MarsLike_Metus.asset`): `AmplitudeMeters = 25,000` (1.77× the
proportional 14.16 km), the Earth photo textures removed (the red Mars palette
is the albedo), the same rock normal set at `DetailNormalStrength = 0.35`,
`ColorRockSlopeTan = 0.45`, `ColorRockHeightMin = 0.05`. Max relief **6.5 km**,
p99 **1.9 km**, slope p99 **4.6°**. This keeps the Martian landforms — the
volcanic shields/calderas, the canyon, the layered strata — instead of adding
Earth-style ridged noise.

**Macro maps.** New editor baker
`Assets/_Project/Scripts/Editor/AssetSetup/TerrainMacroNormalBaker.cs`
(menu `Tools ▸ Galilego ▸ Terrain ▸ Bake macro normals`) samples the production
`TerrainNoise.SampleHeight` for any heightfield body and writes, at 2048×1024:

* a body-fixed **normal** in ASTRO axes (xyz = n·0.5+0.5);
* a body-fixed **colour albedo** from `TerrainPalette.SurfaceColor` (ocean,
  coast, rock, snow, ice), imported as sRGB, for Earth-like bodies;
* both are assigned to `MacroNormal`/`MacroAlbedo` and to the far disc; the
  profile gets `MacroAlbedoIsColor = true` when the colour map is baked.

It skips the Moon (its own baker writes the scalar lunar albedo + normal +
horizon) and skips the colour map for Mars-like bodies with a strata colour mask
(`StrataColorStrength > 0`): their geology is read through the bed tones, which
the generic palette map does not carry, so Metus keeps the palette and gets the
normal only. The colour map is the **absolute** albedo, not the per-vertex biome
mask: it is what replaces the green/tan patchwork at altitude and on the far
disc. `PlanetSurfaceRenderer.ApplyTerrainGlobals` allows a normal-only or
colour-only macro map, and the shader gives the normal and the Earth colour map
a LOD gain: at 30–200 km the mesh can no longer hold 5 px per quad, and the map
is the only relief/colour left. The lunar scalar albedo keeps the strict
pixel-vs-texel rule.

**Detail normals.** The shader's micro-normal branch is now driven by
`_TerrainDetailNormalOn`, independent of `_TerrainDetailMean` (the airless
albedo modulation). Terra and Metus use the lunar flat/rock normal set; the
Moon keeps its existing one.

**Photo-texture fade.** A photo tile covers 25 m, so from ~30 km up the
triplanar green/brown photos become a flat patchwork. The shader fades them to
the procedural palette by the tile's angular size; the macro normal continues
to carry relief. Close up (below ~1 km) the photos are unchanged.

**LOD.** Terra and Metus now use `ResolutionHalveEveryLevels = 99` and
`MinTileResolution = 17` in the scene. At 200 km Terra goes from **3.5 km** to
**875 m** per vertex and Metus from **1.2 km** to **304 m**. This is what
removed the long straight LOD-junction seams from the 200 km Metus view.

## Colour bands are not level lines

Every colour rule in `PlanetSurface.shader` is keyed to height, and at altitude
a constant-height line **is** a straight, level seam across a ridge. The player
saw exactly that: green lowland up to a razor edge, rock above it, and the edge
ran horizontally across mountains at different distances.

Two things caused it, both fixed in the shader **and** in its CPU mirror
(`TerrainPalette.HeightColorEx`, used by the chunk paint and the surface
preview — the two must agree or the paint and the pixels drift apart):

1. **The rock gate was a step.** `t >= ColorRockHeightMin` switched the rock
   override on at one altitude (Terra: `0.40 × 13 662 m = 5.46 km`) with full
   strength on every slope steeper than `ColorRockSlopeTan`. The palette curve
   had a hard jump `#172209 → #2C241B` between 5.4 and 5.6 km. It is now a ramp
   over the new profile field `ColorRockHeightFade` (0.12 → 1.6 km on Terra,
   0.03 on Metus), multiplied into the slope weight. The bare-rock-through-snow
   rule (`snowT >= 0.55`) got the same treatment instead of a hard `c = Rock`.
2. **The height that the bands read carried no noise at distance.** The
   per-vertex colour mask is faded out by `vertexDetail = 1 − macroAlbedoLod`,
   so on the horizon — where the line was most visible — the bands were pure
   altitude contours. `Frag` now renders `albedoHeight = raw + mask · strength ·
   amplitude · ramp` for the colour bands only: the RAW (unfaded) mask, ramped in
   above the beach so the sand and the sea test keep using the real height. The
   mask's wavelength is hundreds of km, so the tree/rock line wobbles on a
   mountain scale; it is not per-pixel fuzz.

`_TerrainRockHeightFade` is pushed by `ApplyTerrainGlobals` and is part of
`TerrainColorState`, so a slider change in the inspector re-uploads the globals
without rebuilding chunks.

Re-check recipe: `AgentScripts/BandShot.cs` (`Place` → body, lat, lon, altitude,
azimuth, pitch) plus `AgentScripts/PaletteCurve.cs` (`Run` → body, slopeTan),
which prints the palette curve as a table — a step there is a line on screen.

**Result, in Play:**

| Shot | What it shows |
|---|---|
| `final4_terra_range_30km.png` | a real ridge line with a dark shadowed crest, snow patches and rough flanks — not a smooth cone |
| `coast_pad_east_2km.png` | the launch-pad coast: a broad green plain, scattered trees, a distant ridge — plains exist |
| `coast_pad_west_2km.png` | the same plain toward the sea: a low beach, no shelf cliff |
| `final3_terra_200km.png` | the range reads from 200 km as dark ridges and the 2048 colour map has taken over most of the biome patchwork |
| `final_metus_volcano_200km.png` | the Martian shield/caldera plus layered strata, no Earth ridges |
| `final_metus_caldera_30km.png` | the caldera ring on the shield (Mars volcanoes are broad and smooth by nature) |
| `final_terra_2000km.png` | the planet as a blue marble; at this distance mountains are below a pixel, as on the real Earth |

## Remaining

* At 200 km the atmosphere/haze still gives Terra's ground a stylized tint;
  the 2048 colour map is fully in charge from ~500–1,000 km and on the far disc.
  A biome-aware palette (or a 4096 colour map) is the next art pass, not a
  geometry fix.
* A 1-px cube-face LOD line can still appear at some angles; it is the known
  artifact from `Docs/MoonLook.md` ("Known remaining artifact"), not the long
  straight seams that the no-halving LOD removed.
* Metus is at 6.14e11 m from Sol; `_TerrainSun = 0.225`. The distant-planet
  exposure is a separate pass. The test view used a runtime prime-meridian
  offset to put the volcano in daylight; in the game it rotates into day
  normally.
* `MarsLikePlanetFactory` now previews with `profile.AmplitudeMeters` and the
  body's own radius, so the preview matches the game; it no longer shows the
  4.24× exaggerated 60 km relief.

## Evidence

Offline model maps: `AgentScripts/out/audit/` (`terra_global.png`,
`metus_global.png`, `artemis_global.png`, `*_s*_*.png`, `report.txt`).
In-game Play captures: `AgentScripts/out/ingame/`
(`final4_terra_range_30km.png`, `coast_pad_east_2km.png`,
`coast_pad_west_2km.png`, `final3_terra_200km.png`,
`final_terra_2000km.png`, `final_metus_volcano_200km.png`,
`final_metus_caldera_30km.png`, plus the earlier before/after set).
