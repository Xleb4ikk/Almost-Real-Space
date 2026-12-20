# Maneuver planner (planning v1)

The tablet's **ПЛАНИРОВЩИК** window finds interplanetary windows, refines a plan
with the game's own n-body physics, and writes the impulses into the maneuver
plan as ordinary, editable maneuvers.

## Auto mode — flyby bodies chosen by the planner (2026-12-20)

`PlannerMode.Auto` is the third mode segment **«Авто»** in the tablet planner and
**«Авто (подбор пролётов)»** in Gravity Stand. The player sets only the start (the
ship's current position/orbit around its body) and the target; the intermediate
flyby bodies, their order and the dates are selected by the engine itself, ranked
by total ΔV.

* **Engine** — `AutoRouteSearch` (`Trajectory/Planner/AutoRouteSearch.cs`, pure C#):
  * `SelectCandidateBodies` — all bodies with the same parent as start and target,
    excluding the target. A body is eligible only if its maximum turn at reference
    `v∞ = max(0.5 km/s, 0.25·v_circ(at its orbit))` is at least 4° (in the Solar
    System this keeps the eight planets and rejects asteroids/TNOs; moon systems
    use their own velocity scale). Bodies between the start and target orbits are
    preferred; if there are fewer than four, the nearest outside bodies are added,
    up to `MaxCandidateBodies = 6`. The start body is allowed as a later flyby
    (a resonant return to the home planet).
  * `ScreenSequences` — one shared coarse beam search (30 departure × 24 stop time
    nodes) over all sequences of 1…`MaxVias` distinct candidate bodies. Lambert
    tables are cached per body pair and reused by every prefix; states keep two
    best (feasible-first, then ΔV) per `(body, time, departure bucket)`. This gives
    up to `AutoFinalistCount = 5` finalist sequences: the overall best, the best
    of each flyby count (different chain lengths) and the next best overall.
  * Finalists are run through the normal exact `RouteSearch.Search` via
    `MultiFlybyPlanner.FindRoutes` (with the usual whole-span date chunking), then
    merged and deduplicated feasible-first by total ΔV (`TopK`, default 12).
  * `SuggestAutoFlightDaysAuto` uses the same candidate pool for the automatic
    flight-time horizon; `RouteRequest.AutoVias = true` is dispatched before the
    outer date chunking, while every finalist uses the normal per-sequence
    chunking. `Progress(done, total, _)` reports the finalist stage.
* **Controller / route model** — `PlannerController` accepts `PlannerMode.Auto`
  without a Via list and sends `AutoVias = true, Via = []`;
  `NavRouteBuilder.Build` derives the actual flyby list of an auto-selected draft
  from its `FlybyBurn` impulses (manual mode keeps using `Settings.Vias`).
* **UI** — `PlannerView` adds the third segmented key «Авто» with a tooltip; the
  route card shows «Пролёты: подбираются автоматически по минимальному ΔV»
  and the «Куда» dropdown, hides the «Лучший порядок обхода» toggle (auto always
  picks the order), keeps the optional time limit. Results, summary and the route
  window show the selected bodies and every flyby exactly as in manual mode.
* **Verification** — `Tools/RouteCheck` now runs 187 checks, 0 failures, including:
  auto candidate selection excludes the target and wrong-parent bodies, an auto
  route is found with no user vias, its ΔV is no worse than the best
  hand-enumerated sequence, `MaxVias` is respected, progress/cancellation work,
  the patched auto draft carries one flyby impulse per selected flyby, and
  `NavRouteBuilder` builds the auto route from those impulses.
  Gravity Stand links the same game sources and its Planner tab has the auto
  mode + smoke key (`mode=auto`):
  `GravityStand.exe --smoke out.png --smoke-plan "mode=auto;from=Earth;to=Saturn;time=1970-01-01T00:00:00Z;build=0"`.
  Measured on the bundled 1970–1990 ephemeris: Earth→Saturn returns 6 routes in
  ~3 s end-to-end, best Earth→Jupiter→Saturn (departure 06.11.1979, arrival
  26.06.1984, 1694.8 d, ΔV 7919.0 m/s); Earth→Neptune returns 12 routes in ~4 s,
  best Earth→Jupiter→Earth→Neptune (4558.7 d, ΔV 10268.5 m/s).
  Limits: auto uses distinct candidate bodies as intermediate stops (a body cannot
  be repeated, though the manual mode still allows repeats); 1-rev Lambert and the
  same-parent rule of v1 apply.

## Multi-flyby routes and the time limit (2026-12-17)

`PlannerMode.Flyby` is now a **multi-flyby route** search instead of one «Через» body:

* the **start** is the player's current position (the ship's state around the body it is
  in — unchanged from v1);
* the gravity-assist route is a vertical chain in the route card: read-only
  **«Старт: текущая позиция · <тело>»** at the top, then each flyby as its own dropdown
  row with a **«−»** key beside it (removes that stop), **«↓»** arrows between the rows,
  the **«+»** key (adds another flyby dropdown, up to 4) and the **«Куда»** arrival
  dropdown at the very bottom. Every flyby dropdown offers any body with the same parent
  as the start except the target, **including the start body** and repeated bodies;
* **«Лучший порядок обхода»** (on by default) tries every unique permutation of the
  selected bodies (`≤ 4! = 24`) and keeps the cheapest routes; off uses the row order;
* **«Ограничить время»** (off by default) lives in the route card under «Лучший порядок
  обхода» and enables the `сут` field, days. Off: the search minimises total ΔV with no
  flight-time limit. On: only routes with `arrival − departure ≤ MaxFlightDays` are
  accepted. The same control is not shown in direct-transfer mode (transfer search stays
  automatic, as before).

The results table shows `№ / Отлёт / Прилёт / Через / ΔV, м/с` (the intermediate bodies
in the route order), the summary lists the full sequence and, for every flyby, the date,
altitude, turn angle (needed / available), v∞ in/out, periapsis impulse and pass side.
The route window (`NavRouteBuilder`) draws every intermediate body and every flyby node
with its own periapsis altitude.

### Engine (`MultiFlybySearch.cs`, pure C#)

* `RouteSpec` — stop sequence `[start, via…, target]`, `BodyTrack`s relative to the
  common parent, `MuVia` / `ViaMinPeriapsis` / `ViaSoiRadius` / `ViaRadius` per stop,
  departure/capture settings, `MinLegS` (1 day) and `MaxFlightS` (0 = unlimited).
* `RouteSearch.Evaluate` — patched conic: prograde Lambert between consecutive stops
  (`LambertPrograde` + `MinCentralRadius` check), `FlybyGeometry.Evaluate` at every
  intermediate stop (periapsis impulse + deficit), `EscapeDvCircular` departure from the
  ship's radius, capture by `CaptureKind`. `Total = dep + Σ(powered + deficit) + arr`;
  `Feasible` tolerates deficits up to the 2 m/s `FlybyPlanner` wall value.
* `RouteSearch.DefaultWindows` — departure span `1.5 × max synodic period` between the
  start and any other stop body; every leg `0.35…2.0 × Hohmann`. With a time limit the
  lower per-leg fraction adapts (`≤ 0.35`, down to `0.005`) so even a short limit keeps a
  non-empty grid, and every stop window is capped at `t0Hi + MaxFlightS`.
* **Search** — one time grid per stop (52 departure / 56 intermediate / 80 arrival
  nodes); every leg's Lambert table is built once in parallel. A beam across stops keeps
  the 4 cheapest states per arrival node together with their incoming v∞ (time-limited
  mode keeps `4` departure-date buckets × `2` per node so an early cheap departure is not
  pruned). Up to 12/16/10/7 diverse grid schedules (≥ 2 grid nodes apart) are refined by
  Nelder–Mead in all stop times (1500/2600/3600/4500 iterations for 1/2/3/4 vias).
  When a body appears at two stops (start body as a later flyby) the refinement uses a
  0.5-day cubic Hermite ephemeris for that body — the single-window `BakedEphemeris`
  would otherwise reload its disk window on every simplex step (18 µs → 219 µs per
  evaluation measured) — and every returned solution is re-evaluated with the exact
  ephemeris. Results from all orders are sorted by total ΔV, near-duplicates in the same
  date basin (≤ max(3 d, 0.6 % of flight)) are merged, top 12 are returned.
* **Plan draft** (`MultiFlybyPlanner.MakeDraftCo`) — `ShipDeparture` from the current
  orbit to the first stop, `FlybyGeometry` hyperbolas for every via, then sequential
  n-body shooting: departure min-norm + TCM1 ladder to the first flyby periapsis; after
  each periapsis burn a TCM ladder at 40 % of the next leg aims at the next via periapsis
  or the target capture periapsis; a capture impulse at the end when requested. If any
  leg fails to converge the whole plan falls back to the patched-conic impulse list
  (`Refined = false`, note says which leg), like the old single-flyby planner. The
  deficit tolerance at the first via is `2 m/s + 1e-3 × total` (the actual departure arc
  from the current orbit differs slightly from the ideal circular one — a few m/s on
  the `rp = rpMin` wall).
* **Aim points** — `MultiFlybyPlanner.TryHyperbolaBefore` computes the incoming-branch
  position `t` before periapsis from the hyperbolic Kepler equation
  `e·sinh H − H = n·t` (F-KEP hyperbolic anomaly; `x = rp − 2a·sinh²(H/2)` avoids
  cancellation). The old `CaptureGeometry.TryPositionBefore` uses `UniversalKepler`,
  which loses convergence on distant points of a high-eccentricity hyperbola (measured:
  Metus capture with `rp = 805 km`, `v∞ = 3.19 km/s`, 20 days before periapsis →
  non-finite; analytic formula agrees with it to sub-micrometre at ≤ 0.5 day).

### Verification (`Tools/RouteCheck`)

`dotnet run --project Tools/RouteCheck -c Release` — 124 checks, 0 failures on the final
tree: analytic hyperbola vs universal Kepler (short leads), hyperbola conic equation and
monotonicity up to 200 days, one-via route cost equals the existing `FlybySearch.Evaluate`
on the same dates, time-limit invariant on one- and two-via searches (every result
`FlightS ≤ MaxFlightS`, 1-day limit yields nothing), order optimisation covers both
permutations, patched drafts have 5 impulses (1 via) / 7 (2 vias) with finite ascending
states and `PatchedDv == TotalDv`, and invalid via sets are rejected with a message.
In Unity on the real Sol system: one-via search ≈ 0.25–0.35 s; two-via best-order search
(2 orders) ≈ 1.3–1.7 s; limit 900 days returns routes with flight exactly ≤ 900 days.
One-via n-body refinement produced a valid refined plan; a two-via route with a powered
home-planet flyby failed leg-2 shooting and fell back to a valid patched plan with a note.

## Arrival, departure orbit and UI (2026-12-17)

* **Arrival** has one field, the final altitude (periapsis at the target), and one
  checkbox **«Остаться у тела (мин. ΔV)»**, on by default. Unchecked = pure flyby
  (`CaptureKind.None`, no capture burn). Checked = cheapest bound capture ellipse:
  the periapsis is the final altitude and the apoapsis sits at the target's sphere
  of influence boundary, so the eccentricity is
  `e = (R_soi − rp) / (R_soi + rp)` and the capture burn is
  `√(v∞² + 2μ/rp) − √(μ(1+e)/rp)`. The old Круг/Эллипс/Пролёт buttons and the
  manual eccentricity field are gone.
* **Departure orbit → «Задать»** takes both **periapsis** and **apoapsis** heights
  (`ParkAltitudeKm`, `ParkApoapsisKm`; equal = circular). The ideal grid price uses
  `ConicMath.EscapeDvEllipse` (departure from the periapsis;
  `TransferSpec.ParkEccentricityFrom`). The draft prepares the orbit with
  `OrbitPrep.TryEllipse`: a two-impulse transfer from the near-circular current
  orbit to the requested ellipse (intermediate ellipse with one apsis at the
  current radius, second burn at the opposite apsis); `OrbitPrep.MatchesEllipse`
  skips preparation when the ship is already on that ellipse.
* **Search limits removed** from the UI: `SearchSpanDays` / `MaxFlightDays`
  fields are gone and the search always uses automatic windows. The «Найти окна»
  command sits in the pinned command bar, not above the map. «В план» is always present:
  grey/locked with a hover tip until a candidate is selected, then enabled — it commits
  a ready draft, or starts the n-body draft and commits it when done; while busy it
  becomes «Отменить поиск» / «Отменить расчёт». «Убрать» appears only when the plan
  holds planner maneuvers.
* **Dropdown popups** in the console skin use explicit label colours (the old
  `color: inherit` rendered labels transparent), compact rows and no horizontal
  scrollbar; this fixes the broken «Куда» / «Через» / frame selectors.

## Files

```
Assets/_Project/Scripts/Trajectory/Planner/      pure math, no Unity
  UniversalKepler  ConicMath  LambertLagrange  LambertPrograde  EscapeSolver
  TransferScanner  FlybyGeometry  FlybySearch  ShipDeparture  CaptureGeometry
  ShootingCorrector  PlannerWorld  PlannerEngine  ManeuverAxes  NelderMead
  MultiFlybySearch  MultiFlybyPlanner        multi-flyby route search + draft
Assets/_Project/Scripts/Tablet/Nav/Planner/      tablet adapters and window
  PlanExport  PlannerController
  GamePlannerWorld  GamePlannerPropagator  PlannerView
```

`Galilego.Tablet` changes:

* `ManeuverPlan` — planner fields on `Maneuver` (`PlannerId`, `Role`,
  `FrameLocked`, `PlannedDvWorld`, `Node*`), `AddPlanned`, `RemoveByPlanner`,
  `IsEdited`, `RestorePlanned`, `ReframeManeuver`, plan clock, and
  `MaxDvPerAxis = double.MaxValue` (interplanetary burns are ≫ 6 km/s). The
  global "СИСТЕМА КООРДИНАТ МАНЁВРА" selector skips `FrameLocked` maneuvers.
* `NavMapModel.ApplyBurn` — writes the burn's node state **before** the zero-ΔV
  early return, so the planner and the per-maneuver frame switch always have a
  world state at the impulse.
* `NavTabletView` — the `ПЛАНИРОВЩИК` tab under the reference-frame tab, the
  wide left-side planner drawer, planner rows in the maneuver cards, `SetViewFrame` /
  `FrameChangeFromPlanner` / `PlannerOpen`, frames/planner exclusivity, and slider
  acceleration scaled to the current ΔV.
* `NavTablet.uxml` — the `NavTabletPlanner.uss` stylesheet reference.
* `NavTabletStation` — `AttachPlannerOnce` (game `StarSystem` + `SpacecraftPhysics`),
  does not pin the map frame on a planner frame switch, leaves the view alone
  while the drawer is open, and skips map rebuilds under it (one forced rebuild
  when it closes).
* `PlannerController` — `Clear()` and `WindowsVersion` for the window list; the
  UI uses them to invalidate results when the target, mode or selection changes.
* `Resources/NavTablet/NavTabletPlanner.uss` — drawer, cards, rows, tiles and a
  themed thin scrollbar; linked from `NavTablet.uxml`.
* `Trajectory/Transfers/LambertSolver` — `TimeOfFlight` returns `0` instead of
  `+∞` on the short-path side of `y ≤ 0`; the old `+∞` made the bisection reject
  fast hyperbolic arcs.

## Tablet drawer (UI pass)

The planner is the **second tab in the left menu rail**, directly under the
reference-frame panel (`СИСТЕМЫ ОТСЧЁТА`). The tab is measured from the frames
panel's live layout, so it stays below it even when the body list grows. The
drawer opens to the right of the rail (left 32 px) at 92 % of the tablet width,
leaving both vertical tabs visible; closing it returns the map frame and the
flight-plan column.

The two menus are **mutually exclusive**: opening the planner collapses the
frames panel (its `Opened` handler), and opening the frames panel calls
`PlannerView.Close`. Both tabs stay visible while the other panel is open, so
the player can switch directly with one click; the first panel collapses
automatically.

`NavTabletPanelSettings` matches **width** (`m_Match: 0`) with a **1280×720** reference
resolution (the compact console layout instead of the old 1024×576 reference). At the
user's 1250×840 window the old 0.5 match scaled by height and cropped the right side of
the tablet, which cut the plan tiles and the heat map; matching width fits the whole
tablet horizontally.

The drawer layout is a two-column scroll:

* left — route (target / flyby-body dropdowns limited to the start body's
  siblings), departure orbit, arrival orbit, search limits and `НАЙТИ ОКНА`;
* right — porkchop heat map, window list, selected-window summary and flags,
  plan tiles, impulse list and note;
* a sticky footer keeps `ПОСТРОИТЬ ПЛАН` / `В ПЛАН` / `УБРАТЬ` visible without
  scrolling. While the n-body draft runs the first button becomes
  `ОТМЕНИТЬ РАСЧЁТ` and is actually enabled (the old button claimed cancel but
  was disabled while busy).

Other behaviour fixes in this pass:

* **`ЗАДАТЬ` orbit** now works in transfer mode and clears stale windows
  (`SetOrbit` calls `PlannerController.Clear`). The gravity-assist v1 engine
  starts only from the current orbit, so in that mode the dead button pair is
  replaced by the caption `ГРАВ. МАНЁВР V1: СТАРТ ТОЛЬКО С ТЕКУЩЕЙ ОРБИТЫ`
  instead of pretending to work;
* target and flyby body are dropdowns instead of a click-to-cycle button, so
  long body lists stay legible;
* `НАЙТИ ОКНА` repaints the status as `ПОИСК ОКОН…` before the synchronous
  Lambert grid and catches a failed search instead of freezing silently;
* window-list rebuilds are keyed by `WindowsVersion`, so a second search with
  the same number of windows no longer leaves stale times on screen;
* the runtime theme's wide white scroller is recoloured/narrowed at runtime
  (its thumb is `unity-base-slider__dragger`, not the USS-visible container);
* the porkchop texture is destroyed when its size changes (no per-search
  texture leak), and the text fields are re-synced from settings on reopen;
* text labels that can be long (`planner-title`, impulse metadata, tile values,
  footer buttons) wrap instead of overflowing, and the footer wraps on a
  narrow map.

The drawer and rail were rendered in a temporary Play-mode UIDocument scene with
the same `NavTablet.uxml`, `NavTabletView`, panel settings and styles. At the
1024-wide layout the planner tab was at `x = 7.2…25.4`, the open drawer started
at `x = 32` and was 942 px wide, its content's rightmost edge was exactly the
drawer edge (no horizontal overflow), and the plan column stayed at
`x = 747.8`. Opening the planner reported `framesOpen=False`; the tabs remain
outside the drawer so the other panel is one click away. The real
`OutdoorsScene` does not contain a `NavTabletStation` at startup (the tablet is
part of the spawned ship), so the actual in-game monitor was not clicked.

## Physics and verification

The package was verified before integration (74 C# checks, 28 independent
mpmath/SciPy checks, 25/25 mutants killed — `Docs/PlannerVerification.md`).
**Those test sources are not in this repository**; that document says so itself,
and no test in `Tools/P1bTests` compiles or references the planner math. Treat
the package numbers as a historical claim, not as something that runs here.

The formulas on `HEAD` were re-checked on 2026-11-26 by an independent
standalone stand (`Tools/PlannerCheck`, pure C# + Python oracles: DOP853 direct
ODE integration, classical elements + Kepler equation in mpmath at 50 digits):
Lambert 1.2e-12, universal Kepler 2.6e-11, escape/flyby/capture geometry
1e-15, Hohmann and capture Δv equal to the closed-form values to < 1e-6 m/s.
Numbers and the two defects found in the plan assembly are in
`Docs/PlannerVerification.md` ("Independent audit of HEAD"). Re-run it after any
edit to `Trajectory/Planner/*`.

* `ShootingCorrector.DampingRatio` was lowered from `1e-3` to `1e-4`. A Unity
  smoke run on a coplanar 1 AU → 1.02 AU transfer (185-day flight) stalled the
  final periapsis aim at ~896 km with `1e-3`; at `1e-4` the same case converges
  to 42.6 m. That behaviour was measured in the package suite, which is not in
  the repository; the current stand does not exercise the corrector.

The claims that matter at runtime:

* transfer cost is the patched-conic optimum + a two-stage n-body shooting
  correction (departure min-norm + TCM1), miss ≈ 50 m on a planet-to-planet
  transfer; flyby plans are flagged `Preliminary` beyond 3 days because the
  ship's own orbit phase is not predictable that far;
* the n-body propagator uses the same `CachedGravitySource` + `DragSource`
  model as `SimulationRunner`, only with a tighter relative tolerance;
* `GamePlannerPropagator` tracked a pure Kepler orbit to 3.3 mm over 185 days in
  the Unity smoke run, so a non-converged shot is a corrector/geometry limit,
  not integration noise. The same run found 2 transfer windows (4616 m/s ideal),
  built a refined 3-impulse draft (42.6 m miss), committed it into
  `ManeuverPlan` and verified that `ReframeManeuver` keeps the physical ΔV.

## Known limits (v1)

* Start and target must orbit the **same parent** (planet↔planet, moon↔moon);
  moon → another planet chains are not implemented.
* One-revolution Lambert arcs; capture-orbit inclination is not optimized.
* Multi-flyby gravity assist: up to 4 intermediate bodies, departure only from the
  current orbit, all stops orbit the same parent (the v1 same-parent rule). The order
  search is bounded to 4! permutations; a 4-body permutation search is heavy in the
  worst case (the real game system has only 2–3 planetary bodies per parent).
* The n-body correction is a local Newton solve. For a pathological geometry it
  can fail to converge (for example a two-via route with a 5.5 km/s powered flyby at the
  home planet); the draft is still valid, keeps the patched-conic
  impulses and carries a note ("n-body уточнение не сошлось …"). The map
  forecast is then the truth — check it before committing.
* Window search runs on the main thread (≈ 0.25–0.35 s for one via, ≈ 0.7–1.7 s for two
  vias with order optimisation; ~40–300 ms per n-body shot while the draft is built),
  so the window can hitch while computing.
* The available-ΔV budget is not wired to `DvResult`: `AttachPlanner` passes
  `double.NaN`, which hides the "not enough fuel" warning and the hatch pattern.
  Pass the same value `DvTabletAdapter` uses when that adapter becomes available.
* The map forecast is capped at 60 days, so an arrival burn hundreds of days out
  is not drawn on the dashed map path; its card and node state come from the
  planner.

## Review fixes (2026-11-26)

Found during an independent audit of the planner; the core math (Lambert, universal
Kepler, escape, hyperbolic flyby, Hohmann) was confirmed against mpmath/SciPy oracles
to `1e-13…1e-14`, but the plan assembly had two logic defects and several smaller ones:

* **`CaptureKind.None` is now honoured.** `TransferScanner`/`FlybySearch` already cost
  a `None` transfer without a capture burn, but `MakeTransferDraftCo`/`MakeDraftCo`
  always appended a `Capture` impulse. The window price and the plan therefore differed,
  and choosing "ПРОЛЁТ" still circularised at the target. Both builders now skip the
  capture impulse; the periapsis aim is still used for the flyby/closest approach.
* **Flyby n-body fallback restores the patched impulses.** If leg 1 converged but leg 2
  did not, `dvDep`/`dvFly` stayed on the n-body values while the states and capture were
  patched — a hybrid plan labelled "ПАТЧ-КОНИКИ". The `!refined` branch now resets
  `dvDep` and `dvFly` to `dep.Burn.DvWorld` / `fl.MotionDir * (SpeedPeriOut - SpeedPeriIn)`.
* Window sorting uses a deterministic two-level sort instead of a non-transitive
  tolerance comparator (`List.Sort` could throw on near-equal windows).
* Departure-phase search is capped at 3 days for the two-body (`Preliminary`) ship track and at
  30 days when the window is within `ShortHorizonS` and the n-body track is used. A GEO/lunar
  orbit no longer has to find its burn point inside an arbitrary 3-day slice while the track
  is exact anyway.
* `PlannerController.Search` rejects a ship below `Radius + SafeAltitude`, a ship that is not
  free-flying (`IPlannerShipState`: landed/destroyed/throttle, wired from `NavTabletStation`),
  and clamps the prep/arrival altitudes to the safe minimum (with a status note);
  `MaxFlightDays` is honoured instead of silently doubling the transfer TOF upper bound.
* `FlybySolution.HelioEnergyGain` includes the `|v∞out|² − |v∞in|²` term for powered
  flybys; the UI no longer calls a powered flyby's total Δv∞ "ДАРОМ".
* The radial-node T/N/B fallback is world Z in both `ManeuverAxes` and
  `NavMapModel.ApplyBurn`, so a degenerate node cannot mean two different impulses.

## Audit fixes 2 (2026-11-26, standalone stand on HEAD)

Second independent audit, this time with the formulas re-checked on the current
tree (`Tools/PlannerCheck`). The core math came out clean to 1e-11…1e-16; the
defects were all in how a gravity assist is priced and assembled:

* **A gravity-assist plan was thrown away over millimetres per second.**
  `MakeDraftCo` rejected the draft whenever the *actual* departure arc asked for
  a hair more turn than `rp = rpMin` allows (`!fl.Feasible`). Measured on
  Earth → Jupiter → Saturn: `need − max = 0.000225°` → `DeficitDv = 0.0074 м/с`,
  yet the plan was cancelled with «пролёт не стыкуется». This is structural: the
  cost `dep + powered(rp) + deficit(rp) + arr` is monotone inside the feasible
  set, so the optimum always sits **exactly on the `rpMin` wall** and any
  deviation of the real orbit flips feasibility. Now a deficit up to
  `FlybyPlanner.FlybyDeficitToleranceM` (2 м/с, plus 1e-4 of the plan cost) is
  accepted, reported in the note and closed by КОРРЕКЦИЯ 2 (which was already in
  the plan and in `RefinedDv`). Only a real shortfall (hundreds of m/s) cancels.
* **No more phantom Δv for a weak flyby.** `FlybyGeometry` used to charge
  `2·v∞·sin((min−need)/2)` when the required turn was *below* the turn at
  `rp = SOI`. A weaker turn is achieved by a periapsis **outside** the SOI and is
  free — the SOI is a patched-conic validity boundary, not a wall. Measured
  before the fix: Jupiter, `need = 0.399 рад`, `min = 0.568 рад`, v∞ = 2.6 км/с →
  439.5 м/с charged for a flyby that costs nothing. Now `DeficitDv = 0` and `rp`
  comes from `TryPeriapsisForTurn` (may exceed the SOI).
* **`PatchedDv` no longer mixes ideal and actual.** The flyby draft took the real
  departure but the window's ideal `win.ArrDv`/`win.Flyby.PoweredDv`. Now it uses
  the recomputed `fl` for the flyby, so `PatchedDv` equals the impulse list
  (17115.7867 → 17115.7895 on an interior window, the 2.9 мм/с periapsis burn is
  no longer lost).
* **Degenerate flyby no longer returns a zero axis.** With `v∞_in ∥ v∞_out`
  `PeriapsisDir`/`MotionDir` stayed `(0,0,0)` while `Rp > 0`, so
  `PeriapsisPosition` was the planet's centre. Now a deterministic perpendicular
  axis is used (regression case `Fdeg/3`).
* **Capture burn is exactly circularising.** It was
  `capVel.normalized·(vTarget − |capVel|)`, which keeps any radial component the
  n-body aim leaves behind (`e ≈ v_r/v_c`). Now the impulse turns the velocity
  onto the tangent (`t̂·vTarget − vCap`); the patched-conic case is unchanged.
* **`PlanePenaltyDv` excludes the requested orbit prep.** A 300→700 км prep was
  reported as a 221.8 м/с "orbit not aligned with the window" penalty.
* The docs no longer claim the missing 74-check suite runs here.

## Do not re-apply the package snapshot wholesale

The package's `Scripts/NavMapModel.cs` and `Scripts/NavTabletStation.cs` predate
the current `HEAD` and contain two older behaviours that this project has
already fixed:

* `NavMapModel` draws full-period **orbit rails** (`BuildBodyOrbits` /
  `BuildFrameOrbit`). The current map deliberately draws only the selected
  history/forecast window — those rails are the "green phantom" regression.
* `NavTabletStation` calls `overlayMap.ResetView()` on every `FrameChanged`.
  The current map keeps the wheel zoom across an `ИСК` press.

Only the planner hunks from those files were taken; the trail semantics and the
no-reset-on-`ИСК` behaviour stay as they are.

## Audit fixes 3 (2026-12-17, gravity-assist-mga skill)

An audit against the skill (`gravity-assist-mga`, Gates 0–7) and a headless run
on the real game bodies/ephemerides (`Sol, Terra, Артемида, Aeolus, Metus`)
found one model defect and several search/export gaps; all are fixed here:

* **SOI validity gate for patched-conic legs.** `RouteSpec.StopSoiRadius` now
  carries the SOI of every stop (start, vias, target; `TryBuildSpec` fills it).
  `RouteSearch.LegClearsSoi` rejects a leg if either endpoint cannot leave its
  SOI: when `v∞·dt` is small versus the SOI (suspicious leg) the ship's arc and
  the body are propagated by two-body Kepler to mid-leg and the arc midpoint must
  lie outside both SOIs. This removes the fictitious "ε-return" to the home
  planet (Terra→Terra in 84 days with `v∞≈10 m/s`, whose heliocentric arc stayed
  within 3 241 km of Terra while the SOI is 129 584 km and carried a fake
  5 520 m/s periapsis burn), which used to rank as the best feasible route and
  failed n-body correction. A genuine home-planet return (leaves the SOI,
  e.g. Terra→Terra in 260.6 d with `v∞≈5.3 km/s`) still passes.
* **Feasible-first ranking and selection.** `RouteSearch.Search` and
  `MultiFlybyPlanner.FindRoutes` sort by `RouteSearch.CompareFeasibleFirst`
  (feasible routes first, then total Δv); `PlannerController` auto-selects
  index 0, so an infeasible «недобор» route no longer becomes the default
  selection / first row while feasible routes exist.
* **Time-limit-independent pruning.** The beam now always uses the same
  departure-bucketed pruning (`nNext × T0Buckets`, 4 states per bucket); the
  time limit only filters states (it used to change pruning, so a non-binding
  limit could return a different, worse optimum: 8 343.4 vs 8 215.8 m/s).
  With the same windows, a non-binding limit now returns the identical best
  route (covered by `Tools/RouteCheck`).
* **Residual gate inside `LambertLagrange.TrySolve`** (skill rule 8): after
  reconstructing `v1, v2`, the solver re-propagates `v1` for `dt` with
  `UniversalKepler` and requires `|r_prop − r2|/|r2| ≤ residualTol` (default
  1e-9); an optional `residualTol` lets tests check rejection. To keep the
  gate affordable in the hot search loop, `TrySolveX` now uses a safeguarded
  Newton iteration with the analytic derivative `T'(x)` (bisection fallback)
  instead of 50+ bisection steps; the `PlannerCheck` oracle suite still passes
  (Lambert worst residual 1.2e-12).
* **Stricter n-body draft gate.** `MakeDraftCo` accepts a leg only when the
  shooting ladder reached its declared aim tolerances (`res.Ok`) or the final
  miss is ≤ `MultiFlybyPlanner.AcceptMissM = 1e5 m` (100 km, declared; the old
  acceptance was 1 000 km regardless of the 10 km ladder tolerance), and puts
  the measured miss in the note. Any unrefined (patched-conic) draft is marked
  `Preliminary = true` as well as `Refined = false`. The flyby deficit
  tolerance is aligned with the skill: `2 m/s + 1e-4·total` (was `1e-3`).
* **Background route search + cancellation.** `PlannerController.Search()` in
  flyby mode snapshots the request and runs `MultiFlybyPlanner.FindRoutes` on
  `Task.Run`, linked to `Application.exitCancellationToken`
  (`CancellationToken` flows through `FindRoutes` → `RouteSearch.Search` →
  `BuildLeg`/Nelder–Mead cost); `Tick()` polls the task and applies results on
  the main thread; `Cancel()`/the UI «Отменить расчёт» cancels the search. The
  worker only uses pure planner code and thread-safe ephemeris reads
  (`BakedEphemeris.TryEvaluate` under its lock). A 4-via/6-order search takes
  ~2.5–3.2 s off the main thread instead of freezing the tablet.
* `Tools/RouteCheck` now also covers the SOI gate, the Lambert residual gate,
  non-binding-limit invariance, feasible-first ordering and cancellation
  (135 checks, 0 failures).

Still open (v1 limits, not regressions): same-parent-only bodies (the moon
Артемида is not reachable from planet routes and a ship around it has no
targets), 0-rev Lambert only (no multi-rev resonant branches), and the local
n-body corrector can still fail on high-speed powered home-planet flybys —
such drafts are now always reported as `Refined = false` / `Preliminary`.

## Audit fixes 4 (2026-12-18, real game bodies and n-body draft gates)

Audit against the skill on the real game bodies/ephemerides (`Sol, Terra,
Артемида, Aeolus, Metus`) with a standalone n-body replay found four defects;
all are fixed here:

* **Route search now validates the real departure orbit.** After
  `RouteSearch.Search`, `MultiFlybyPlanner.FindRoutes` runs the same
  `ShipDeparture` + first-flyby recomputation as `MakeDraftCo`
  (`ApplyActualDeparture`) from the current ship orbit and updates the
  candidate's `DepDv`, first `Flyby`, `FlybyDv`, `DeficitDv`, `Total` and
  feasibility before sorting. Candidates that would fail at draft time are
  dropped instead of being listed as feasible. Measured before the fix:
  `Terra→Terra→Aeolus` best candidate was listed as `feasible=True` at
  6 710.7 m/s but `MakeDraft` rejected it with a 907 m/s flyby-turn deficit;
  after the fix the returned top candidate is the buildable 6 839.9 m/s route
  (all 12 one-via pairs × both vias = 72 returned routes build a patched
  draft; before: 5 feasible candidates failed). For the background worker,
  `PlannerController` puts a ship-state snapshot into `RouteRequest`
  (`HasShipSnapshot/ShipRelPosAtNow/ShipRelVelAtNow`) so the worker never
  calls the main-thread-only `TryShipState`/`ShipBody`. Per-order candidate
  cap was raised from 6 to 8 to leave replacements after rejection; 4-via
  six-order search stays at ~1.6–3.0 s headless.
* **Achieved n-body periapsis is checked, not just the aim tolerance.** The
  periapsis rung of every shooting ladder now targets
  `FlybyPeriToleranceM = 100 m` (was 10 km) and `MakeDraftCo` checks the
  osculating periapsis of the actual n-body state before and after every
  flyby impulse against `Rp,min = R + SafeAltitude`, and the arrival target
  against the safe target radius. Measured before: `Terra→Terra→Aeolus`
  refined draft put the Terra periapsis node at 1 237.1 km (94.1 km altitude,
  below the 102 km safe altitude and inside the 100 km atmosphere) because a
  7.9 km miss was accepted under the 10 km rung; after the fix the same route
  gives 1 246.0 km (103.0 km altitude). `TryOsculatingPeriapsis` computes
  `rp = p/(1+e)` from the planet-relative state; any failed gate keeps the
  patched plan and marks it `Preliminary`.
* **N-body ΔV growth gate.** After a converged n-body chain, the draft
  compares the actual impulse sum with `PatchedDv`:
  `allowed = max(100 m/s, 5 % · PatchedDv)`. If exceeded, the draft is rolled
  back to patched-conic impulses with `Refined=false`, `Preliminary=true` and
  an explicit note instead of being exported as a refined plan. Measured
  before: `Terra→Aeolus→Metus` (weak flyby at Aeolus at 1 617 000 km altitude)
  showed `Ideal 8 014 → n-body 10 540 m/s` (+2 526 m/s, +31.5%) with
  `Refined=True` and an empty note; after the fix the gate catches the
  2 510 m/s growth (allowed 401 m/s), returns the 8 029 m/s patched sketch and
  marks it `Preliminary`. The 100 m aim tolerance also forces the shooting
  ladder to actually converge instead of stopping at its old 10 km rung.
* **UI invalidation on arrival/settings changes.** `PlannerView` now calls
  `PlannerController.Clear` when the arrival altitude, the «Остаться у тела»
  capture/probe toggle, or either departure-orbit altitude field changes, so
  the next draft cannot be built from a stale `RouteRequest`/`RouteSpec`.
  (`fPark`/`fApo` clear only in direct-transfer mode with «Задать».)
* `Tools/RouteCheck` adds regression checks for
  `FindRoutes.Total == PatchedDv` and the background ship-state snapshot path:
  **137 checks, 0 failures**; `Tools/PlannerCheck` + Python oracles and the
  skill oracle stay green.

Remaining limits (not fixed here): same-parent-only bodies (Артемида and
planet↔moon chains), one-rev Lambert only, weak very-far flybys that fail the
n-body ΔV gate now fall back to `Preliminary` rather than being exported as
refined, and the ΔV tank budget passed to the planner is still `NaN` in
`NavTabletStation.AttachPlannerOnce` (no fuel-budget filtering).
