# Ephemerides — the 1024-year product and its runtime use

The scene system is baked as **n-body trajectories** (not two-body rails) for 1024 years and
shipped in `Assets/StreamingAssets/Ephemerides`. At runtime every non-root body attaches its
file; the star stays the fixed root of the rendering frame. "Real orbits" in the game means
these integrated trajectories: after the bake the rails are never evaluated at runtime.

## Product

| | |
|---|---|
| Directory | `Assets/StreamingAssets/Ephemerides` (`manifest.txt` + one `.bin` per body) |
| Horizon | 1024 years = 32 292 864 000 s from `T0 = 0` |
| Format | BG3: gzip + error-budget quantisation + 48-byte Keplerian continuation |
| Bodies | Terra (118 217 segments), Артемида (118 217), Aeolus (5 840), Metus (5 840) |
| Total size | 19.9 MB |
| Bake | DOP853 fixed, 900 s substep cap, degree 12, 2 m quantum budget, 216 s on the editor machine |
| Root | Sol: no ephemeris, `RootPosition`/`RootVelocity` stay fixed |

The continuation block keeps the world moving past the end of the product: the last baked
state is converted to Keplerian elements, so the seam is position-continuous and there is no
`EphemerisRangeException` when the clock crosses 1024 years.

## Verification (2026-12-06)

`AgentScripts/Ephemeris1024.cs --entry Ephemeris1024.Verify` builds a fresh system, attaches
the files and checks the delivered product, not the code that produced it:

| Check | Measured | Gate |
|---|---|---|
| Attach: every non-root body | 4/4 | all |
| Baked start vs the rails it was baked from | no mismatch | `DescribeEphemerisRailMismatch` |
| Horizon | 1024.000 y, all bodies | ≥ 1024 y |
| Finite samples (257 over the span) | all | finite |
| Segment seams (every interior boundary, 1 µs apart) | Terra 0.45 m, Артемида 0.67 m, Aeolus 0.03 m, Metus 0.02 m | < 10 m |
| Continuation seam at 1024 y | ≤ 0.25 m | < 10 m |
| Independent RK4 (450 s) at 2 y | Terra 0.15 m, Артемида 0.57 m, Aeolus 0.21 m, Metus 0.15 m | < 1000 m |
| Relative energy drift over 1024 y | 5.4e-10 | < 1e-4 |
| Relative angular-momentum drift over 1024 y | 2.8e-10 | < 1e-4 |
| Every body bound to its parent | yes (closest: Артемида at 528 y) | all |

The 2-year reference is an independent RK4 with the same Newtonian force model and the
baker's rigid-subtree initial-condition correction. Energy and angular momentum are computed
in the barycentric frame reconstructed from the star-relative product (zero total momentum),
so the non-inertial rendering frame is not mistaken for a drift.

The baked product intentionally diverges from the two-body rails over decades (n-body phase):
at 100 y Terra differs from its rail by ~4.8e6 km, Metus by ~3.5e8 km. That is the product
being used, not a defect — the rails are only the initial condition.

## Runtime edge

`SurfaceGravity.EffectiveLocal` estimates the frame origin's acceleration by a central
difference at `t ± 0.5 s`. The first frame of Play used to query `t = -0.24 s` and threw
`EphemerisRangeException` (the product starts at 0). It now uses a one-sided difference in the
first and last half-second of the product; the rails path is unchanged (no `Baked` → central
difference everywhere).

Verified in Play Mode with `AgentScripts/EphemerisPlayCheck.cs --entry EphemerisPlayCheck.Run`:
4/4 bodies have `Baked`, `BakedEndSeconds = 1024 y`, the full span (1/100/512/1023 y) and both
product edges (End ± 0.25 s) evaluate finite, and the console records no exceptions. A
1e6× full-warp run reached ~2 years of simulation time with no ephemeris exception (the
ship's attitude/altitude after that run is a separate gameplay question, not an ephemeris
one).

## Regenerate

```powershell
# background bake (setup on the main thread, BakeToFiles on a worker)
unity command run_script --file AgentScripts/Ephemeris1024.cs --entry Ephemeris1024.StartBake
# poll AgentScripts/out/ephemeris1024-status.txt until state=done

unity command run_script --file AgentScripts/Ephemeris1024.cs --entry Ephemeris1024.Verify
# report: AgentScripts/out/ephemeris1024-verify.txt

# Play Mode smoke test
unity command editor_play
unity command run_script --file AgentScripts/EphemerisPlayCheck.cs --entry EphemerisPlayCheck.Run
unity command editor_stop
```

`Ephemeris1024.Smoke` bakes 0.1 years into a scratch folder to prove the scene, engine and
attach path before committing to the full run. The product is deterministic for a fixed scene
and config; a scene element change requires a rebake (`DescribeEphemerisRailMismatch` catches a
stale set at startup).

## Real Solar System options (opt-in, defaults preserve the 1024-year product)

The 1024-year scene product in `Assets/StreamingAssets/Ephemerides` was baked with the historical
Newtonian + point-mass force model and is **not rebaked automatically**: every new `BakeConfig`
and `StarSystemAuthoring` option defaults to the old behaviour. Existing scenes that have no such
fields in YAML get the same defaults and therefore the same product.

### Force model

`BakeConfig` (and `StarSystemAuthoring` for the inspector) gained:

| Option | Default | Effect |
|---|---|---|
| `UseBodyOblateness` | `false` | Adds zonal harmonics `J2/J4/J6` of every body that has them (`OrbitingBody.J2/J4/J6`, `J2ReferenceRadius`, `SpinAxis = NorthPoleDirection`). Each oblate body P acts on every other body j (not just direct children) inside `PhysicsSolver.J2CutoffRadii · R_ref` (100 R; 50 R excluded the Earth–Moon pair at 60.3 R_E and Saturn–Iapetus at 59.1 R_S). The reaction `a_P −= (μ_j/μ_P)·a_j` is applied to P, so total momentum and the system barycentre are conserved. J2 uses the exact closed form of `PhysicsSolver.CalculateJ2Acceleration`; J4/J6 use the standard Legendre expansion. |
| `UseDe441Perturbers` | `false` | Adds the hidden DE441 small-body layer attached through `StarSystem.De441Perturbers` (`De441PerturberSet`, file `Assets/StreamingAssets/GravityStand/perturbers_1970.bin`, 378 bodies: 337 asteroids + 5 KBOs + 36 KBO-ring points). Coupling follows the JPL reference split: planetary main bodies (Sun, 8 planets, 21 moons, Pluto/Charon) feel all 378; small-body main bodies (the 6 main asteroids + 63 TNOs, marked `OrbitingBody.De441SmallBodySolution` by `SolarSystem100Builder`) feel only the hidden SB441-N16 subset (10 asteroids; together with the 6 main asteroids = 16 most massive main-belt perturbers, matching Horizons small-body solutions on DE441 planets); hidden bodies feel the interacting main bodies but not each other (O(N·M)). Giant-planet/Pluto satellite systems are externally coupled as point masses at their system barycentre (`OrbitingBody.De441CollapseSatelliteSystem`, `AddSystemBarycentreCouplings`) while internal/tidal relative acceleration stays exact and main-body momentum is conserved; Earth-Moon stays explicit. The layer is not part of `AllBodies`, the display lists or the runtime ship gravity field. Fails loudly if the flag is on and no set is attached. |
| `Solar1Pn` | `false` | Sun-only 1PN for main bodies (already used by the Gravity Stand). |
| `UseEih1Pn` | `false` | Full EIH/PPN N-body 1PN (β = γ = 1; Moyer 2003, Park et al. 2021) for all main bodies (the 100-body list: Sun, planets, moons, Pluto/Charon, main asteroids/TNOs). The standard bracket, velocity and `(7/2)·a_j` terms are added as `a_EIH − a_Newton_main` on top of the Newtonian + zonal rows; `Solar1Pn` is ignored when this flag is on. Hidden DE441 perturbers stay Newtonian and are not EIH sources (their potentials/accelerations are below the metre level for this span). Requires `Dop853Fixed`. It includes the external-potential terms `(−4Φ_i − Φ_j)/c²` that the Sun-only test-particle 1PN lacks: for Earth–Moon this is `−5Φ☉/c² = −4.93×10⁻⁸` of the mutual attraction (and scales with the Sun's potential at the planet, so it is ≈19× weaker at Uranus). The Gravity Stand enables it by default. One-year check (1970→1971, `--eih --j2`, 99 bodies + perturbers): Moon 4.03 km → 0.31 km; 5.02-year full NASA grid Moon max 1.37 km (was ~4 km/year); 20-year EIH+J2 without the DE441 small-body layer (needed for planets, weak on the Moon) Moon max 4.66 km vs 79.74 km before; Mercury/Earth/Venus all improve. The pool runs the EIH pass as a second parallel phase on the same worker threads. |
| `UseUniformSteps` | `false` | Uniform DOP853 steps + Hermite sampling of Chebyshev nodes (Gravity Stand uses it; ~6× faster on 100 bodies). |
| `MinSegmentSeconds`, `MaxSegmentSeconds`, `SegmentPeriodDivisor` | `2 d`, `64 d`, `4` | Configurable default segment rule; lower `MinSegmentSeconds` (e.g. `0.05 d`) for moons with period < 2 days, or set the non-serialized `StarSystemAuthoring.SegmentLengthFor` callback. Defaults match the old hard-coded rule. |

`StarSystemAuthoring` also exposes `ValidationMode` (`Game` default, or `RealSolarSystemStand`)
and the `BuildSystem()` method; `SimulationRunner` and `SurfaceSceneSystem` now use it instead of
hard-coding `Game`. Because existing scenes store `Game`, this does not change them.

The ship still receives body oblateness from `StarSystem.BodyJ2Acceleration` (J2 exact old path
when J4 = J6 = 0, and J2+J4+J6 when non-zero); the baker uses the same formula for the bodies, so
the ship and the baked trajectories are consistent and J2 is not counted twice.

### Dataset parameters

`solar100_1970.json` (schema 2) carries `j2`, `j4`, `j6`, `c22`, `j2ReferenceRadiusMeters`,
`polarAxisEcliptic` (unit vector in ecliptic J2000) and provenance strings `oblatenessSource` /
`poleSource` for Sun, Earth, Moon, Mars, Jupiter, Saturn, Uranus and Neptune. Sources retrieved
2026-12-18 (Jupiter 2026-12-19): NASA/JPL D-32296 Appendix C (GGM02C Earth and LP150Q Moon), NASA/JPL PDS MRO120F
(Mars), NASA/JPL JUP365.26 `jup365.cmt` (Jupiter J502/J504/J506), Helled & Howard (2024) arXiv:2407.05853 Table 1
(Cassini Saturn), Helled,
Anderson & Schubert (2010) arXiv:1006.3840 Table 1 (JPL Uranus/Neptune; J6 undetected set to 0),
and poles from NAIF `pck00011.tpc` (IAU WGCCRE 2015; Earth/Moon from IAU 2009). The values are
not fitted to NASA DE441.

### Hidden DE441 perturber file

`Tools/GravityStand/fetch_asteroid_perturbers.py` builds
`Assets/StreamingAssets/GravityStand/perturbers_1970.bin` from the 343 main-belt asteroid GMs
(JPL IOM 392R-21-005 Table 1), 30 KBOs and 36 KBO-ring masses of the JPL dossier, with Horizons
states at the dataset epoch 1970-01-01 (cached under `Tools/GravityStand/cache/perturbers/`).
Bodies already present among the 100 main bodies are excluded so their mass is not counted
twice: the file has **378** hidden perturbers (337 asteroids + 5 KBOs + 36 KBO-ring points;
31 main-set duplicates excluded), total GM 9.05619×10¹² m³/s². `perturbers_1970.json` records
the counts and exclusions.

The Gravity Stand enables both `UseBodyOblateness` and `UseDe441Perturbers` by default; the
re-baked product `Assets/StreamingAssets/GravityStand/Ephemerides/1970-01-01_1990-01-01_000000`
is produced with them. The main game can opt in per scene with the `StarSystemAuthoring`
fields (and a `perturbers_1970.bin` path for the real-system case) without touching existing
scenes or the 1024-year product.

The coupling is split to match the two JPL references without fitting: DE440/DE441 planet
ephemerides integrate the 343 asteroids + 30 KBOs + KBO ring, while Horizons small-body
solutions use those DE441 planets plus SB441-N16 (16 asteroids). In `EphemerisBaker.ForceModel`
the hidden set has an `IsSb441N16` subset (10 hidden asteroid numbers 3,7,15,16,31,65,87,88,107,511);
the 6 main asteroids plus these 10 are the 16. Main small bodies couple only to that subset,
planetary bodies to the full 378. DE441 also integrates planetary *system barycentres*: giant
planet and Pluto satellite systems in the 100-body dataset are collapsed for external Newtonian
coupling (`AddSystemBarycentreCouplings`) so satellite-system quadrupoles (the Jovian one drifts
~4 km over 14 years) do not move the barycentre; all members get the same correction and the
partner macro-body gets the reaction, leaving satellite relative/tidal dynamics and main-body
momentum conservation intact. The dataset builder sets these role flags; authored scenes keep
them false, so their behaviour is unchanged.

### Verification summary

`Tools/GravityStand/physics-tests` (11 checks) verifies J2 bit-identity to
`CalculateJ2Acceleration` (max relative difference 0), J4/J6 against the numerical gradient of
the Legendre potential (≤1.6×10⁻⁹), zonal reaction momentum conservation (≤2.3×10⁻¹⁶), J2
nodal/apsidal precession against analytic rates (0.01%/0.7%, both DOP853 branches and RKN12),
and relative energy conservation with a huge reaction (3.99×10⁻¹⁰ over 10 days).

Full Gravity Stand bake 1970-01-01 → 1990-01-01 (20 calendar years, 20.0137 365-day years,
re-baked 2026-12-20 with full EIH+J2+DE441 and the URA182 Uranian moon masses):
**99 bodies, 138 943 segments, 43 357 641 bytes (41.35 MiB), 832.4 s (16 workers), peak working
set 37.6 MB**. Against Horizons DE441 over the 21 annual epochs 1970–1990: planet centres are
all ≤1.36 km (Mercury 0.16, Venus 0.42, Earth 0.46, Mars 0.013, Jupiter 0.22, Saturn 0.37,
Uranus 0.17, Neptune 1.36 km; Pluto 41.6 km); Moon 4.30 km; system barycentres are Earth 0.44,
Jupiter 0.24, Saturn 0.24, Uranus 0.17, Neptune 0.40 km. Moons at 1990-01-01: Miranda 46.5,
Ariel 362.2, Umbriel 365.1, Titania 235.1 (was 13 284 km with the old satellite GMs — Oberon
205.34 instead of URA182 214.20984 — see `Tools/GravityStand/README.md`), Oberon 348.7 (was 5 325),
Triton 5 490.8, Proteus 7 377.6 (worst body of the NASA grid), Charon 339.0; Io/Europa/Ganymede/
Callisto 125–247 km; Enceladus 565.3, Tethys 2 229.6, Dione 249.1, Rhea 350.2, Titan 844.5,
Iapetus 110.8 km. TNOs: Eris 1.01, Haumea 4.14, Makemake 6.37, Sedna 7.98 km. Main-belt asteroid
residuals remain km-scale (Ceres 14.06, Vesta 13.60, Pallas 9.74, Hygiea 2.81, Interamnia 1.00,
52 Europa 4.37 km) — the simplified N-body model (EIH, N16 coupling on DE441 planet trajectories,
mutual/one-way differences against Horizons SB441-N16) is not the full JPL 373-body solution;
no NASA coefficients were fitted. Detailed tables, causes and remaining limitations are in
`Tools/GravityStand/README.md`.
