# M-13 flight joystick — imported lever, physical RMB grab and six seated keys

`PartKind.Joystick` is the M-13 flight joystick: the imported `joystick_lever`
model (0.30 × 0.30 m base, 0.248 m to the grip top, 3.2 kg) standing on a deck
inside a hull ring. It lives in the interior furniture family
with the M-09 chair: **global** yaw (aimed wall spot chooses only the position),
MMB turns it in place in 90° steps, and removing the host ring removes it.

## Placement

* Take it from the inventory (tab **КОРПУС**) and aim at an M-07 floor / M-06
  shelf top, or at the inner wall of an M-05/M-05W ring; **RMB** installs it.
  On a wall aim it stands next to the wall on the highest deck not above the
  aim. On a floor/shelf aim it stands at the reticle point, clamped so the
  whole square base stays inside the bore.
* A second joystick must be at least 0.42 m from the first; a chair's pedestal
  keeps 0.58 m clear of it (`JoystickSpotFree` / `ChairSpotFree`).
* The joystick is a real part: mass and inertia go into ΔV, blueprints, launch
  history, undo and the contact-zone box (`BuildMath.ToPartDefinitions`). Its
  visual carries one `BoxCollider` + `PlayerObstacleOnly` (furniture, not a
  step), and the analytic pick box is `BuildMath.RayJoystick`.
* A placed joystick gets `JoystickLever` in `SpacecraftBuilder.AddPart`
  (`ConfigureJoystick`); ghosts, icons and blueprint previews stay plain models.

## Model

`Assets/_Project/Models/Parts/Joystick/joystick_lever.fbx` is imported by
`JoystickSetupTool` (`Galilego → Building → Joystick M-13 → Install`) into
`Joystick_Lever.prefab` with HDRP/Lit `Base_Grey`, `Pit_Dark`, `Lever_Dark`.
The tool also restores the authored hierarchy that Blender's FBX exporter
flattens:

```
Joystick_Lever
  Joystick_Base          (y 0..0.060)
  Lever_Pivot            local (0, 0.036, 0)   ← tilt: Euler(x=tiltZ*27°, z=-tiltX*27°)
    Lever_Twist          local (0, 0, 0)       ← roll twist: Euler(y=roll*82°)
      Lever_Stick        local (0, 0, 0)       ← mesh local y −0.014..0.212 → world y 0.022..0.248
```

The tool writes `builder.JoystickPrefab` in `OutdoorsScene`; `BuildSceneSetupTool`
also binds it from `JoystickPath`. Re-run the tool after touching the FBX or
palette.

## Flying with it

`JoystickLever` runs at `DefaultExecutionOrder(-95)`: after `PlayerController`
(-100) updates focus and before `FlightRuntime` (-90) reads
`JoystickLever.GetAxes`. Axes are summed and clamped in `FlightRuntime` with the
normal flight keys (`seated` adds them; standing applies only the joystick
axes, so a physically grabbed lever also flies the ship on foot).

### Physical lever (RMB + crosshair)

* Aim the crosshair at the joystick (its box collider, ≤ 4 m, nearest real
  collider; `ContactZoneProxy` overlays and `PlayerIgnore` colliders are skipped
  like in `PlayerController.UpdateFocus`), then **hold RMB**.
* While held, the crosshair ray intersects the horizontal control plane through
  the lever pivot (`y = 0.036` local). The local (x, z) offset divided by
  `TiltMaxMeters = 0.14` and clamped to a unit circle is the tilt target:
  * right → `Yaw +` (yaw right), left → `Yaw −`;
  * forward → nose **down** (`Pitch −`), back toward the pilot → nose **up**
    (`Pitch +`), the usual stick convention.
* **Mouse wheel** twists the grip target (`WheelRollGain = 0.65`, clamped
  −1..1): positive = roll right. The twist stays while RMB is held; release RMB
  and both tilt and twist self-center to neutral (`ReturnSpeed = 8.5/s`).
* PRESS RMB is physical (`PlayerInput.MouseRightDown/Held`), independent of
  the rebindable `Lean` action; while a lever is grabbed,
  `JoystickLever.PhysicalGrabActive` makes `FirstPersonCamera` suppress the
  lean-in so the camera does not rush toward the base. The crosshair stays
  locked and turns the camera normally.
* Works seated or standing. The grab hint at the bottom reads «Рычаг захвачен ·
  ведите прицелом · колесо мыши — крен · отпустите ПКМ — вернуть».

### Seated Alt mode — six binding spots

* While sitting in a chair (`PlayerController.Seated`) and in flight, **Alt**
  (either side) opens the mode for the focused joystick, or the closest joystick
  in reach (≤ 5 m, preferring the one in front of the eye) if none is aimed at.
  Alt again closes it. Standing up, opening a menu/screen/tablet, or entering
  build mode closes it automatically.
* Six glowing octahedron spots appear in a ring around the lever at knob height
  (`MarkerRingRadius = 0.235`, `MarkerHeight = 0.195`): rear = pitch +, front =
  pitch −, front-right = yaw →, rear-left = yaw ←, rear-right = roll right,
  front-left = roll left. Each spot has an IMGUI pill with its axis name and
  current key, and the header explains the gesture.
* Aim the crosshair at a spot (screen-centre pick within a clamped pixel radius
  computed from the spot's projected angular size) and **LMB** click: the spot
  turns amber and waits for a keyboard key. The next bindable key
  (`PlayerInput.TryCaptureKeyDown`, Alt/Esc/pure modifiers excluded) is assigned
  through `JoystickBindings.Set`. Clicking another spot switches the capture;
  clicking empty space or Esc cancels it.
* With Alt closed, holding the six bound keys moves the lever and commands the
  ship (pitch backward/forward, yaw right/left, twist roll right/left). The
  lever's physical pose and the flight axes come from the same smoothed tilt and
  twist values, so the animation matches what the ship receives.
* While the Alt binding mode is open it is modal for gameplay actions:
  `PlayerInput.Held/Down/Up(GameAction)` return false (so pressing W/E/1 to bind
  does not also pitch, stand up, warp or fire a builder action), and
  `JoystickLever.GetAxes` returns zeros so the ship holds still. Alt, LMB,
  crosshair capture and the setup UI use the raw queries and keep working.
* Bindings are a separate profile from `GameAction`: defaults are arrows for
  pitch/yaw and `Page Up` / `Page Down` for roll (`JoystickBindings`), stored in
  `PlayerPrefs` under `galilego.joystick.key.<slot>`. Assigning a key already in
  another slot clears the old slot. `JoystickBindings.ResetAll()` restores
  defaults. They are global (one profile for all joysticks), not per part.
* The same key bound in two joystick slots is impossible by construction; the
  flight-frame keys still add to the joystick axes (`ClampAxis`), so binding W to
  pitch + simply saturates at ±1 instead of doubling.

## Gotchas

* **Blender FBX flattens the lever.** Imported as-is, `Lever_Twist` gets a 90°
  X rotation and the stick lies along +Z (height read 0.062 m). `JoystickSetupTool`
  restores `Lever_Pivot.localPosition = (0, 0.036, 0)`, zeroes `Lever_Twist`
  and `Lever_Stick` positions/rotations, and only then saves the prefab. Never
  bypass the tool's normalization.
* **The marker material is `HDRP/Unlit` + `MaterialPropertyBlock`.** HDRP keeps
  the exact cyan/amber colour in any cabin lighting; `MaterialPropertyBlock`
  and the shared octahedron mesh are static, reset by `SubsystemRegistration`
  (`Enter Play` has no domain reload). If a material lookup fails the fallback
  is `HDRP/Lit`/`Unlit/Color`.
* **Ray aims use the camera's crosshair, not the OS mouse position.** The cursor
  is locked during normal play, so the spots are clicked with LMB at the
  crosshair projection, and the wheel scroll is read through
  `PlayerInput.MouseScroll()` (Input System value × 0.01, so one notch ≈ 1.2).
* **Physical grab requires a locked cursor; setup mode does not.** Setup,
  markers and keyboard axes use `SetupPointerFree` (no UI claim, no open
  overlay/tablet, not blocked by a menu) so a probe/screenshot can hold the
  mode open; a physical grab additionally requires
  `Cursor.lockState == CursorLockMode.Locked`, otherwise the crosshair is not
  the pointer. On losing focus `FirstPersonCamera` releases the lock, which
  cancels a grab.
* **Alt is not a `GameAction`.** `PlayerInput.AltDown()` reads the physical
  `leftAltKey/rightAltKey` (legacy fallback for old input handling). The global
  Alt toggle has a once-per-frame static guard (`altHandledFrame`) so with two
  joysticks in the scene only one handles the press; `FindSetupCandidate`
  prefers the focused joystick. In Editor Play the Input System disables
  keyboard/mouse devices while the Editor window is unfocused — simulated keys
  only arrive while the Game view is focused.
* **`JoystickLever` is added only in `AddPart`.** A prefab/preview/icon never
  gets the component, so `FindObjectsByType<JoystickLever>` only sees real
  placed joysticks; removing the ring or undoing destroys them and `OnDisable`/
  `OnDestroy` clear the static owner/grab references.
* **Joysticks count for auto-lid clearance.** A joystick above a ring's rim
  leaves an `Always` auto cap off that ring and refuses a hand-installed M-08
  with «джойстик выше торца кольца», exactly like an M-09 chair.

## Probe

`AgentScripts/JoystickProbe.cs` (Play mode): catalog template/hierarchy,
wall and floor placement, duplicate refusal, blueprint/undo round-trip, ring
removal, live component/markers/binding API, mechanical tilt→axis mapping,
transform tilt sign and self-centering, axis clamping. Run:

```
unity command run_script --file AgentScripts/JoystickProbe.cs --entry JoystickProbe.Run
```
