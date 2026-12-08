# Windows — a dielectric pane, not a sheen texture

The M-05W glazing used to be an HDRP Lit transparent material with a 256²
procedurally painted "sheen" in its albedo: three diagonal reflection bands and
a teal rim. It read as glass only while the eye was still. Turn the camera and
the band stayed glued to the UVs, which is the one thing a real reflection never
does. The report was "блик тупо текстурный" — a dumb texture glare.

## The pane

`PartCatalog.CreateHullRingGlassMaterial` is now physical:

| Property | Value | Why |
|---|---|---|
| `_BaseColor` | (0.94, 0.99, 0.97), alpha **0.05** | 10 mm low-iron float glass is clear: 95 % of the background passes, the rest is the glass's own (clear) shading. The whisper of green is the iron, far below a visible film. |
| `_Smoothness` | **0.98** | polished float glass; a trace of roughness keeps the reflection from being a mathematical mirror |
| `_Metallic` | 0 | dielectric: F0 = 4 % at normal incidence, Fresnel to a mirror at grazing |
| clear coat | **off** | each pane is one air/glass interface in the mesh; the two panes are the real double reflection. A coat would add a second 4 % Fresnel lobe on the *same* interface and double the grazing brightness |
| `_EnableBlendModePreserveSpecularLighting` | 1 | the HDRP alpha blend multiplies diffuse by opacity; the reflection must not lose its highlight where the pane is nearly clear |
| material queue | **3100** | after the camera-centred sky proxies (atmosphere 3000/3005, stars 3001, discs 3003…3012, clouds 3050) |

No `_BaseColorMap` at all. Nothing in the albedo encodes a reflection.

**Alpha blend, not transmission.** HDRP's transmission pass samples the opaque
colour buffer only. This project's sky is a set of transparent, camera-centred
proxy domes, so a transmission pane would show no sky through the window. Alpha
blending keeps the whole transparent stack.

**No transparent SSR.** Transparent SSR requires the transparent depth prepass:
the pane writes its depth into the *main* depth buffer before the transparent
queue. The star field (`StarField.shader`), the far disc (`BodyFarDisc.shader`)
and the gas giant disc (`GasGiantDisc.shader`) are transparent objects with
`ZTest LEqual` at queues below 3100, so they would vanish behind every window.
The reflection is a real cube probe instead.

## The reflection — `HullRingCabinReflection`

Every placed glazed ring (colliders on: never a ghost or the hangar preview rig)
gets one realtime cube probe at the ring centre, the local space of the pane:

* **256²**, HDRP `OnDemand`: a script calls `RequestRenderNextUpdate()` once a
  second while the camera is within `NearMeters` (12 m) of the ring. A parked
  ship costs nothing; a lit, moving cabin stays current. The probe is not
  rendered every frame.
* **Time-sliced**: the six cube faces are rendered one per frame
  (`ProbeSettings.timeSlicing`). A full update costs 7–10 ms on the pad scene
  (~11 M triangles, editor, 1902×1109); slicing turns that into six 1–2 ms
  frames. At 1 Hz the average is 0.1–0.2 ms/frame, and outside 12 m it is zero.
* **Influence box = the cabin**, a little outside the ring (R + 2 cm), and
  `useInfluenceVolumeAsProxyVolume = true`: the reflected liner is projected at
  the wall it really is, not at infinity.
* The probe captures the liner, consoles, the opposite window apertures and the
  sky/terrain seen through them. When the player looks into the pane, the
  reflection is the room; the sun is the directional light's specular, so its
  glint appears only at the true mirror direction.

### Why the glass has its own renderer and light layer

A reflection probe's influence is spatial, but HDRP selects and filters it per
**renderer / light layer**, not per pixel. A probe at the ring centre would make
the aluminium hull reflect the cabin wall too (it went dark in the A/B).

`ProceduralHullRing.RefreshWindowGlass` moves submesh 6 into a `WindowGlass`
child renderer (the parent's submesh is emptied, not duplicated) and gives it:

* rendering layer mask **3** — default layer 0 + `GlassLightLayer` 1, so the sun,
  sky fill and ordinary lights (all on layer 0) still light it;
* the probe's `lightLayers` = **bit 1** only.

The hull stays on layer 0, does not match the probe, and keeps the sky
reflection. This requires **Light Layers** in the HDRP asset
(`HDRenderPipelineAsset.asset` → `supportLightLayers: 1`); the default Camera
frame settings already have `LightLayers` on. No other object or light uses
layer 1, so the rest of the game is unchanged.

## Cost

Measured in the editor on the pad scene (1902×1109, ~11.3 M triangles, ~80 fps
baseline, 12 ms frame):

| Item | Cost |
|---|---|
| Full 6-face probe update, 256², unsliced | 7–10 ms |
| Same, time-sliced | six frames of 1–2 ms |
| Average at 1 Hz while within 12 m | 0.1–0.2 ms/frame (~1 % FPS) |
| Outside 12 m / probe influence not visible | 0 |
| Glass shader (one submesh draw + cubemap sample) | < 0.2 ms |
| Light Layers | a shader flag, no extra pass; within noise |
| Memory | ~2 MB probe cube (HDRP cache) + ~0.4 MB pane mesh copy per ring |

The probe is the only non-trivial cost. If it ever matters, `UpdateSeconds = 2`
is enough for a parked cabin (the sun moves 0.004°/s), and the pane still
refreshes over six frames.

## How to check / A-B

* Build a glazed ring, stand inside, look at the pane: head-on it is clear; at an
  angle it shows the cabin; turn around and the reflection follows the room.
* `CabinReflection.SetActive(false)`: the hull must **not** change (it must stay
  the sky's light grey, not the cabin's dark grey). That is the light-layer
  check.
* Set the glass material `_Metallic = 1`, `_Smoothness = 1`, `_BaseColor.a = 1`
  to see the probe image directly. Restore (0, 0.98, 0.05) afterwards.
* The old sheen texture must be gone: there is no `HullRingGlassSheen` and no
  `_BaseColorMap` on the material.

## Known limits

* The HDRP cube cache is 256² (`reflectionCubemapSize: 256`); a 512 probe would
  be clamped. The cabin is ~3 m, so 256 is ~1–2 cm per texel.
* The probe far clip is 3 km. The cabin reflection is unaffected; distant hills
  through the opposite window are not in the cubemap.
* The glass is one double-sided sheet per pane, so the outer pane also samples
  the cabin probe. From outside the window reads darker than the sky it would
  reflect; inside (the normal view) it is correct.
* No refraction: 10 mm of flat glass displaces the view by ~2 mm, below what the
  pane's own tilt shows.
