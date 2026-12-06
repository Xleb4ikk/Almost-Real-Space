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
