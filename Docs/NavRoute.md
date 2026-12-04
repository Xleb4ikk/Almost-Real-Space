# Route window — the mission diagram

The **Маршрут** window answers one question at a glance: *where is the craft, and where are
the planets, on day N of the flight?* It is a top-down sheet of the system the flight actually
crosses (the common parent at the centre, the bodies involved moving on their orbits), the
whole trajectory, numbered burn points and a scrubber over the whole flight. It is not the
live map and not the plan table: it is the shape of the mission.

```
┌──────────────────────────────────────────────┬─ side 196…268 ────┐
│  plot: system orbits, flown path (ice),     │ Сутки полёта      │
│  path ahead (pink dashed), burn diamonds,   │ 698.3  из 2308.7  │
│  craft marker + heading, 4 distance rings   │ T+ 698д 07:18:13  │
│  wheel zoom · drag pan · double click reset │ Дата на маршруте  │
│                                             │ 23.07.2028 10:57  │
│                                             │ ┌ selected burn ┐ │
│                                             │ │ 03 Пролёт …   │ │
│                                             │ └───────────────┘ │
├─────────────────────────────────────────────┴───────────────────┤
│ 0 ─────────────●────────────────────────────────── 2308.7 сут   │
└─────────────────────────────────────────────────────────────────┘
```

## Where the numbers come from

`NavRouteBuilder.Build` takes the **planner's draft** (`PlannerController.Draft`) and its
settings, not the committed maneuver list. The draft already has the roles (`Departure`,
`Correction`, `FlybyBurn`, `Capture`) and the world state at every impulse, for both planner
modes; the route is the same solution the plan was committed from.

* `from` is `PlannerController.FromBody`; the central body is its parent. The planner v1 only
  builds transfers between bodies **with a common parent**, so one top-down sheet is always
  valid (a star with its planets, or a planet with its moons).
* The draft's impulses after `Departure` are the route's nodes. `PrepOrbit` is deliberately
  excluded: parking-orbit changes are not part of the flight path.
* If the arrival epoch is later than the last impulse (a fly-by of the target with no capture),
  the path is continued to arrival and a synthetic **Прибытие** node is added.
* A node is **not** a fixed conic point: its position is the draft's world state at that time.
  Speeds before/after are quoted relative to the node's `FrameBody` (the body whose frame the
  impulse was planned in).

### The path

Each leg between two impulses is sampled with the planner's own `IPlannerPropagator`
(`GamePlannerPropagator`: the game's n-body gravity, ephemerides, J2 and drag), taking that
leg's start state and applying the next burn at its node. This is what makes a gravity assist
look right: the swing around the flyby planet is the propagation of the same state through the
planet's field, not a hand-drawn bend. If a propagator is not supplied, `NavRouteBuilder` falls
back to an unperturbed two-body arc around the common parent and marks the model with a
warning.

The path budget is 320 samples plus the exact node points, and the build is done **once per
planner solution** while the window is open (about 0.25 s for a 900-day route on the current
machine), never per frame. Body tracks (256 points over the flight) and full orbits (160
points) are sampled with `TryBodyState`; the moving markers interpolate those tracks.

### The scrubber

The scrubber is **absolute**, not a rate fader: it selects a moment from **1 minute after
departure to arrival**. The dot on the rail is the selected day; ticks mark the burns, and a
click within 6 px of a tick lands exactly on that burn. The readout shows both the day since
departure and the in-world date (`NavState.WorldEpochUtc + t`). The model exposes
`ScrubMin`/`ScrubMax`; a sub-minute flight degenerates to its arrival time.

The plot draws the path split at the scrub time: the flown part in ice (`NavTheme.Main`,
solid), the part ahead in planned pink (`NavTheme.Plan`, dashed), and the craft as a bright dot
with a heading tick. The body markers are evaluated at the scrub time, so scrubbing to day 234
puts every planet where it will be on day 234 — that is the point of the window.

## Interaction and hit testing

* **Click a burn diamond** → selects it, moves the scrubber to its time and fills the side card
  (role, date, T+, ΔV, frame body, burn duration, speed before/after). Clicking the selected
  point again, or empty sheet, clears it.
* **Wheel** zooms about the pointer (0.35×…24×), **drag** pans, **double click**/Home resets the
  fit. Arrow keys zoom when the plot has focus. The fit is based on the outermost body orbit or
  path point, whichever is farther; the parent stays at the origin until the player pans.
* The cursor becomes a hand only over a node (`is-node-hot`), because the rest of the sheet is
  direct manipulation like the map.
* The side column holds the day/date readout and the selected-burn card; the scrubber spans
  the full width under both. This is deliberate: a full-width sheet with the card underneath
  left the plot 185 px tall at the 16:9 map well, and the route became a 144 px circle. The
  side layout gives a 390–520 px square-ish sheet at the default window size.

## Data and code

| file | role |
| --- | --- |
| `Scripts/Tablet/Nav/NavRouteModel.cs` | data model + `NavRouteBuilder` (no Unity types) |
| `Scripts/Tablet/Nav/NavRoutePlot.cs` | Painter2D sheet, node hit testing, zoom/pan, labels |
| `Scripts/Tablet/Nav/NavScrub.cs` | absolute scrubber with burn ticks |
| `Scripts/Tablet/Nav/NavTabletView.cs` | route page binding, card, readout |
| `Scripts/Tablet/Nav/NavTabletStation.cs` | `TickRoute`: rebuild on `PlannerController.Version` while visible |
| `Resources/NavTablet/NavTablet.uxml` / `.uss` | `#win-route`, `#page-route`, `.route-*` |

The tab is `NavTab.Route`, the slug is `route`, the rail glyph is `NavTabGlyph.Route` (a ring
with a body and a transfer node). Adding the tab requires the `#tab-route` + `#win-route` pair
in the UXML and the `TabDef` entry, exactly like the other windows.

## Limits and semantics (read before changing)

* **The route is the planner's solution.** Editing a committed maneuver in «План полёта» does
  not rebuild it: the draft is the source of truth, and the window says «Ориентировочный
  план» when the draft is preliminary or the n-body refinement failed. To change the route,
  search/build a new plan in «Планировщик».
* **The path is n-body between impulses, but the nodes come from the draft.** With a refined
  draft that is the same solution the flight will follow; with the patch-conic fallback the
  positions are approximate and the warning says so. The note is not decorative: the direct
  Terra→Metus window on 2026-04-01 is 931 days away and the planner's own status says the
  n-body refinement did not converge, so the route is a sketch.
* **A gravity assist needs a flyby draft.** `PlannerMode.Flyby` with a valid `Via` body; the
  flyby burn node may have ΔV = 0 (a free assist). The card says «Пролёт у тела» and quotes the
  periapsis altitude when the draft has `FlybyPeriapsisRadius`.
* **Do not build the route from the live plan.** After the maneuvers execute, `ManeuverPlan`
  loses them; the route would shrink mid-flight. The planning solution stays whole.
* **The plot is a drawing, not a propagator UI.** The burn nodes are clickable; they are not
  editable here, and a scrubber jump never changes the plan.

## Verification

The preview rig (`AgentScripts/NavPreviewRig.cs`) can open the real window, run a real
planner search and build the route end to end. It has to put the capsule in orbit first,
because the planner refuses a craft on the surface:

```powershell
$u = "C:\Users\xleb4ikk\AppData\Local\Unity\bin\unity.exe"
& $u cmd editor_play
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.Build
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.PrepareOrbit
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootRouteEmpty
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootRoute
& $u cmd run_script --file AgentScripts/NavPreviewRig.cs --entry Galilego.AgentScripts.NavPreviewRig.ShootRouteFlyby
& $u cmd editor_stop
```

`nav-route.png` shows the direct transfer with the capture selected; `nav-route-flyby.png`
shows Terra → Aeolus → Metus with the flyby node selected, the scrub on the flyby day, the
future dashed to the capture and the planets standing where they are on that day. The console
line reports `found`, the route node/path counts and `buildMs`. `DiagRoute` prints the model's
node radii in AU, the basis and the plot projection (useful when a path looks wrong).
