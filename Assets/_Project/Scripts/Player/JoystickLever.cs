using System.Collections.Generic;
using Galilego.Building;
using Galilego.Simulation.ContactZone;
using Galilego.Tablet;
using Galilego.UI;
using UnityEngine;

namespace Galilego.Universe
{
    /// <summary>
    /// M-13 flight joystick: the live control on a placed joystick part.
    ///
    /// Two ways to fly with it:
    ///   * Physical lever — aim the crosshair at the joystick and hold RMB. The
    ///     lever follows the crosshair on its control plane (pitch/yaw, clamped
    ///     to a circle) and the mouse wheel twists the grip for roll. Release RMB
    ///     and the self-centering spring returns it to neutral. This works both
    ///     seated and standing.
    ///   * Seated keys — while sitting in a chair, Alt opens the binding mode:
    ///     six spots appear around the lever (pitch ±, yaw ±, roll ±). Aim at a
    ///     spot with the crosshair, click LMB, then press a keyboard key to bind
    ///     it. Alt again leaves the mode; while seated those six keys then move
    ///     the lever and command the ship. Bindings live in JoystickBindings.
    ///
    /// JoystickLever runs at -95: after PlayerController (-100) updates focus and
    /// before FlightRuntime (-90) reads JoystickLever.GetAxes. The lever output
    /// is clamped and summed with the normal flight keys there.
    /// </summary>
    [DefaultExecutionOrder(-95)]
    public sealed class JoystickLever : Interactable
    {
        /// <summary>Reach of the physical RMB grab ray, m.</summary>
        public const float GrabReachMeters = 4f;

        /// <summary>Reach of the seated Alt setup and keyboard control, m.</summary>
        public const float SetupReachMeters = 5f;

        /// <summary>Full lever tilt at the edge of its travel, degrees.</summary>
        public const float TiltMaxDegrees = 27f;

        /// <summary>Crosshair distance from the pivot that is full lever deflection, m.</summary>
        public const float TiltMaxMeters = 0.14f;

        /// <summary>Full grip twist for roll, degrees.</summary>
        public const float TwistMaxDegrees = 82f;

        /// <summary>Control-plane radius of the six binding spots around the lever, m.</summary>
        private const float MarkerRingRadius = 0.235f;

        /// <summary>Height of the six spots above the base bottom (around the grip), m.</summary>
        private const float MarkerHeight = 0.195f;

        private const float TiltFollowSpeed = 11f;
        private const float TwistFollowSpeed = 8f;
        private const float ReturnSpeed = 8.5f;
        private const float WheelRollGain = 0.65f;

        // Slot directions in the base's local XZ plane, six evenly spaced spots:
        // rear = pitch +, front = pitch −, front-right = yaw →, rear-left = yaw ←,
        // rear-right = roll ↻, front-left = roll ↺. (Angle from +X: 270/90/30/210/330/150°.)
        private static readonly Vector3[] SpotLocalDirections =
        {
            new Vector3(0f, 0f, -1f),
            new Vector3(0f, 0f, 1f),
            new Vector3(0.8660254f, 0f, 0.5f),
            new Vector3(-0.8660254f, 0f, -0.5f),
            new Vector3(0.8660254f, 0f, -0.5f),
            new Vector3(-0.8660254f, 0f, 0.5f),
        };

        // ─── Static state (all reset on SubsystemRegistration: Enter Play has no domain reload) ───

        private static readonly List<JoystickLever> ActiveLevers = new List<JoystickLever>();
        private static JoystickLever grabOwner;
        private static JoystickLever setupOwner;
        private static int altHandledFrame = -1;
        private static int keyboardOwnerFrame = -1;
        private static JoystickLever keyboardOwnerCached;
        private static Mesh markerMesh;
        private static Material markerMaterial;
        private static readonly RaycastHit[] grabHits = new RaycastHit[32];

        /// <summary>True while any joystick is physically grabbed with RMB (FirstPersonCamera suppresses lean).</summary>
        public static bool PhysicalGrabActive
        {
            get { return grabOwner != null; }
        }

        /// <summary>The joystick whose six binding spots are currently shown, or null.</summary>
        public static JoystickLever SetupOwner
        {
            get { return setupOwner; }
        }

        /// <summary>True while the seated Alt binding mode is open.</summary>
        public static bool SetupModeActive
        {
            get { return setupOwner != null; }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            ActiveLevers.Clear();
            grabOwner = null;
            setupOwner = null;
            altHandledFrame = -1;
            keyboardOwnerFrame = -1;
            keyboardOwnerCached = null;
            markerMesh = null;
            markerMaterial = null;
        }

        // ─── Instance state ────────────────────────────────────────────────

        private bool initialized;
        private Transform baseRoot;
        private Transform tiltPivot;
        private Transform twistNode;
        private Quaternion tiltRest = Quaternion.identity;
        private Quaternion twistRest = Quaternion.identity;
        private float pivotHeight = 0.036f;

        private Transform markersRoot;
        private readonly GameObject[] markerObjects = new GameObject[JoystickBindings.SlotCount];
        private readonly MeshRenderer[] markerRenderers = new MeshRenderer[JoystickBindings.SlotCount];
        private MaterialPropertyBlock markerBlock;

        // Lever state: tilt = (right X, forward Z) in base-local axes, twist = roll.
        private Vector2 tilt;
        private float twist;
        private Vector2 targetTilt;
        private float targetTwist;
        private float grabRollTarget;
        private bool grabbing;
        private bool grabWasHeld;
        private int pendingSlot = -1;
        private int hoverSlot = -1;
        private int boundFlashSlot = -1;
        private float boundFlashUntil;

        // Cached scene references (re-resolved lazily: tests and scene reloads replace them).
        private Camera cachedCamera;
        private PlayerController cachedPlayer;
        private SimulationRunner cachedRunner;
        private float nextRefsCheck;

        // IMGUI styles, recreated when the screen scale changes.
        private float uiScale = -1f;
        private GUIStyle titleStyle;
        private GUIStyle subStyle;
        private GUIStyle keyStyle;
        private GUIStyle tinyStyle;

        // ─── Public read-only state (probes + HUD) ─────────────────────────

        /// <summary>Current lever tilt in base-local axes: X right, Y forward, each clamped to a unit circle.</summary>
        public Vector2 Tilt
        {
            get { return tilt; }
        }

        /// <summary>Current grip twist (-1..1), positive = roll right.</summary>
        public float Twist
        {
            get { return twist; }
        }

        /// <summary>True while this lever is physically held by RMB.</summary>
        public bool IsGrabbed
        {
            get { return grabbing; }
        }

        /// <summary>Slot waiting for a key press in the setup mode, or -1.</summary>
        public int PendingSlot
        {
            get { return pendingSlot; }
        }

        /// <summary>Spot hovered by the crosshair in the setup mode, or -1.</summary>
        public int HoverSlot
        {
            get { return hoverSlot; }
        }

        /// <summary>True when the six spots are shown for this joystick.</summary>
        public bool IsSetupOpen
        {
            get { return setupOwner == this; }
        }

        // ─── Lifecycle ─────────────────────────────────────────────────────

        private void Awake()
        {
            Initialize();
        }

        private void OnEnable()
        {
            Initialize();
            if (!ActiveLevers.Contains(this))
            {
                ActiveLevers.Add(this);
            }
        }

        private void OnDisable()
        {
            ActiveLevers.Remove(this);
            if (grabbing || grabOwner == this)
            {
                EndGrab();
            }

            if (setupOwner == this)
            {
                ExitSetup();
            }
        }

        private void OnDestroy()
        {
            ActiveLevers.Remove(this);
            if (grabOwner == this)
            {
                grabOwner = null;
                grabbing = false;
            }

            if (setupOwner == this)
            {
                setupOwner = null;
                pendingSlot = -1;
            }
        }

        /// <summary>Find the lever chain inside the prefab and build the hidden binding spots.</summary>
        public void Initialize()
        {
            if (initialized)
            {
                return;
            }

            initialized = true;
            baseRoot = transform;
            tiltPivot = FindDeep(transform, "Lever_Pivot");
            twistNode = FindDeep(transform, "Lever_Twist");
            if (tiltPivot != null)
            {
                tiltRest = tiltPivot.localRotation;
                pivotHeight = Mathf.Max(0.005f, tiltPivot.localPosition.y);
            }

            if (twistNode != null)
            {
                twistRest = twistNode.localRotation;
            }

            BuildMarkers();
        }

        private static Transform FindDeep(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == name)
                {
                    return t;
                }
            }

            return null;
        }

        // ─── Flight axes ───────────────────────────────────────────────────

        /// <summary>Pitch command of this lever: −1..1, positive = nose up (lever pulled back).</summary>
        public double CommandPitch
        {
            get { return -tilt.y; }
        }

        /// <summary>Yaw command: −1..1, positive = yaw right (lever pushed right).</summary>
        public double CommandYaw
        {
            get { return tilt.x; }
        }

        /// <summary>Roll command: −1..1, positive = roll right (grip twisted clockwise).</summary>
        public double CommandRoll
        {
            get { return twist; }
        }

        /// <summary>Summed, clamped attitude command of every live joystick in the scene.</summary>
        public static void GetAxes(out double pitch, out double yaw, out double roll)
        {
            pitch = 0d;
            yaw = 0d;
            roll = 0d;
            if (setupOwner != null)
            {
                return;                                  // Alt binding mode holds the ship neutral
            }

            for (int i = 0; i < ActiveLevers.Count; i++)
            {
                JoystickLever lever = ActiveLevers[i];
                if (lever == null || !lever.isActiveAndEnabled)
                {
                    continue;
                }

                pitch += lever.CommandPitch;
                yaw += lever.CommandYaw;
                roll += lever.CommandRoll;
            }

            pitch = System.Math.Max(-1d, System.Math.Min(1d, pitch));
            yaw = System.Math.Max(-1d, System.Math.Min(1d, yaw));
            roll = System.Math.Max(-1d, System.Math.Min(1d, roll));
        }

        // ─── Interactable ──────────────────────────────────────────────────

        public override string Prompt
        {
            get { return "Взяться за рычаг и вести прицелом (ПКМ)"; }
        }

        public override string PromptKey
        {
            get { return "ПКМ"; }
        }

        public override bool IsAvailableTo(PlayerController player)
        {
            if (setupOwner != null || grabbing || grabOwner == this)
            {
                return false;
            }

            if (cachedRunner == null)
            {
                cachedRunner = FindAnyObjectByType<SimulationRunner>();
            }

            return cachedRunner == null || !cachedRunner.BuildMode;
        }

        public override void Interact(PlayerController player)
        {
            // E on the joystick while seated behaves like E on empty space: stand up.
            if (player != null && player.Seated)
            {
                player.StandUp();
            }
        }

        // ─── Update ────────────────────────────────────────────────────────

        private void Update()
        {
            if (!initialized)
            {
                Initialize();
            }

            ResolveRefs();
            float dt = Mathf.Min(0.05f, Time.deltaTime);
            bool buildMode = cachedRunner != null && cachedRunner.BuildMode;

            if (buildMode)
            {
                if (grabOwner == this)
                {
                    EndGrab();
                }

                if (setupOwner == this)
                {
                    ExitSetup();
                }

                ClearTargets();
                StepLever(dt);
                return;
            }

            HandleAltToggle();

            // The setup owner drives the spots; every other joystick stays neutral.
            if (setupOwner == this)
            {
                if (cachedPlayer == null || !cachedPlayer.Seated || cachedCamera == null
                    || !SetupPointerFree(cachedPlayer, cachedCamera))
                {
                    ExitSetup();
                }
                else
                {
                    if (grabOwner == this)
                    {
                        EndGrab();
                    }

                    UpdateSetupMode(cachedCamera);
                    ClearTargets();
                    StepLever(dt);
                    UpdateMarkerVisuals();
                    return;
                }
            }

            if (setupOwner != null && setupOwner != this)
            {
                if (grabOwner == this)
                {
                    EndGrab();
                }

                ClearTargets();
                StepLever(dt);
                return;
            }

            if (grabOwner != null && grabOwner != this)
            {
                ClearTargets();
                StepLever(dt);
                return;
            }

            UpdatePhysicalControl(dt);
        }

        private void ResolveRefs()
        {
            if (Time.unscaledTime < nextRefsCheck && cachedCamera != null && cachedPlayer != null)
            {
                return;
            }

            nextRefsCheck = Time.unscaledTime + 1f;
            if (cachedCamera == null)
            {
                cachedCamera = Camera.main;
            }

            if (cachedPlayer == null)
            {
                cachedPlayer = FindAnyObjectByType<PlayerController>();
            }

            if (cachedRunner == null)
            {
                cachedRunner = FindAnyObjectByType<SimulationRunner>();
            }
        }

        /// <summary>No UI owns the pointer: the six spots / seated keys may be used.</summary>
        private static bool SetupPointerFree(PlayerController player, Camera cam)
        {
            return cam != null && player != null
                && !FirstPersonCamera.CursorClaimed
                && !NavOverlayState.Open
                && !ShipTablet.AnyExpanded
                && !PlayerInput.IsBlocked;
        }

        /// <summary>Physical grab also needs the cursor captured, so the crosshair is the aim.</summary>
        private static bool PhysicalPointerFree(PlayerController player, Camera cam)
        {
            return SetupPointerFree(player, cam) && Cursor.lockState == CursorLockMode.Locked;
        }

        private void ClearTargets()
        {
            targetTilt = Vector2.zero;
            targetTwist = 0f;
        }

        private void StepLever(float dt)
        {
            float tiltSpeed = (grabbing || targetTilt.sqrMagnitude > 1e-6f) ? TiltFollowSpeed : ReturnSpeed;
            float twistSpeed = (grabbing || Mathf.Abs(targetTwist) > 1e-4f) ? TwistFollowSpeed : ReturnSpeed;
            tilt = Vector2.MoveTowards(tilt, targetTilt, tiltSpeed * dt);
            if (tilt.sqrMagnitude > 1f)
            {
                tilt.Normalize();
            }

            twist = Mathf.MoveTowards(twist, Mathf.Clamp(targetTwist, -1f, 1f), twistSpeed * dt);
            ApplyLeverPose();
        }

        private void ApplyLeverPose()
        {
            if (tiltPivot != null)
            {
                tiltPivot.localRotation = tiltRest * Quaternion.Euler(
                    tilt.y * TiltMaxDegrees, 0f, -tilt.x * TiltMaxDegrees);
            }

            if (twistNode != null)
            {
                twistNode.localRotation = twistRest * Quaternion.Euler(0f, twist * TwistMaxDegrees, 0f);
            }
        }

        // ─── Physical RMB grab ─────────────────────────────────────────────

        private void UpdatePhysicalControl(float dt)
        {
            Camera cam = cachedCamera;
            if (cam == null)
            {
                if (grabOwner == this)
                {
                    EndGrab();
                }

                ClearTargets();
                StepLever(dt);
                return;
            }

            if (grabbing)
            {
                bool pointerFree = PhysicalPointerFree(cachedPlayer, cam);
                bool held = PlayerInput.MouseRightHeld();
                if (!held || !pointerFree)
                {
                    EndGrab();
                }
            }

            if (!grabbing && PhysicalPointerFree(cachedPlayer, cam))
            {
                // Start a grab when the reticle is on this joystick and RMB goes down.
                // The nearest real collider decides what is aimed at; contact-zone proxy
                // bodies are skipped exactly like PlayerController.UpdateFocus skips them.
                if (IsAimedAtMe(cam) && PlayerInput.MouseRightDown())
                {
                    BeginGrab(cam);
                }
            }

            if (grabbing)
            {
                ComputeGrabTarget(cam, out Vector2 grabTilt, out float grabTwist);
                targetTilt = grabTilt;
                targetTwist = grabTwist;
                StepLever(dt);
                return;
            }

            // Not grabbing: the six bound keys drive the lever while seated and no
            // menu, screen focus, tablet or overlay owns the pointer.
            bool keyboard = false;
            if (cachedPlayer != null && cachedPlayer.Seated && setupOwner == null
                && SetupPointerFree(cachedPlayer, cam)
                && ResolveKeyboardOwner(cachedPlayer, cam) == this)
            {
                keyboard = ReadKeyboardTarget(out targetTilt, out targetTwist);
            }

            if (!keyboard)
            {
                ClearTargets();
            }

            StepLever(dt);
        }

        private void BeginGrab(Camera cam)
        {
            if (grabOwner != null && grabOwner != this)
            {
                grabOwner.EndGrab();
            }

            if (setupOwner == this)
            {
                ExitSetup();
            }

            grabbing = true;
            grabOwner = this;
            grabWasHeld = true;
            grabRollTarget = 0f;
            targetTwist = 0f;
            ComputeGrabTarget(cam, out targetTilt, out _);
            targetTwist = 0f;
        }

        private void EndGrab()
        {
            grabbing = false;
            grabWasHeld = false;
            grabRollTarget = 0f;
            targetTwist = 0f;
            targetTilt = Vector2.zero;
            if (grabOwner == this)
            {
                grabOwner = null;
            }
        }

        /// <summary>
        /// True when the camera's centre ray hits this joystick's collider before any
        /// other real surface. Proxy contact-zone bodies and the player's own ignored
        /// colliders do not count.
        /// </summary>
        private bool IsAimedAtMe(Camera cam)
        {
            if (cam == null)
            {
                return false;
            }

            var ray = new Ray(cam.transform.position, cam.transform.forward);
            int count = Physics.RaycastNonAlloc(ray, grabHits, GrabReachMeters, ~0, QueryTriggerInteraction.Ignore);
            if (count == 0)
            {
                return false;
            }

            float nearest = float.MaxValue;
            JoystickLever nearestLever = null;
            for (int i = 0; i < count; i++)
            {
                Collider collider = grabHits[i].collider;
                if (collider == null || grabHits[i].distance >= nearest)
                {
                    continue;
                }

                if (collider.GetComponentInParent<ContactZoneProxy>() != null)
                {
                    continue;
                }

                if (collider.GetComponentInParent<PlayerIgnore>() != null)
                {
                    continue;
                }

                nearest = grabHits[i].distance;
                nearestLever = collider.GetComponentInParent<JoystickLever>();
            }

            return nearestLever == this;
        }

        /// <summary>
        /// Lever target from the aim ray: the intersection of the crosshair ray with
        /// the horizontal control plane through the pivot gives the local (x, z)
        /// offset, divided by TiltMaxMeters and clamped to the unit circle. The mouse
        /// wheel nudges the twist target while RMB is held.
        /// </summary>
        private void ComputeGrabTarget(Camera cam, out Vector2 tiltTarget, out float twistTarget)
        {
            tiltTarget = Vector2.zero;
            twistTarget = grabRollTarget;
            if (cam == null || baseRoot == null)
            {
                return;
            }

            Vector3 planeOrigin = baseRoot.TransformPoint(new Vector3(0f, pivotHeight, 0f));
            Vector3 planeNormal = baseRoot.up;
            Vector3 rayOrigin = cam.transform.position;
            Vector3 rayDirection = cam.transform.forward;
            float denom = Vector3.Dot(planeNormal, rayDirection);
            Vector3 localOffset = Vector3.zero;
            bool usePlane = false;
            if (Mathf.Abs(denom) > 1e-4f)
            {
                float t = Vector3.Dot(planeOrigin - rayOrigin, planeNormal) / denom;
                if (t > 0.01f)
                {
                    usePlane = true;
                    Vector3 point = rayOrigin + (rayDirection * t);
                    localOffset = baseRoot.InverseTransformPoint(point) - new Vector3(0f, pivotHeight, 0f);
                }
            }

            if (!usePlane)
            {
                // Looking parallel to / away from the control plane: use the look
                // direction projected on that plane as the lever direction (full
                // deflection), or keep the previous target when the projection vanishes.
                Vector3 localDir = baseRoot.InverseTransformDirection(rayDirection);
                localDir.y = 0f;
                if (localDir.sqrMagnitude < 1e-6f)
                {
                    localOffset = new Vector3(tilt.x, 0f, tilt.y) * TiltMaxMeters;
                }
                else
                {
                    localDir.Normalize();
                    localOffset = localDir * TiltMaxMeters;
                }
            }

            tiltTarget = new Vector2(localOffset.x, localOffset.z) / TiltMaxMeters;
            if (tiltTarget.sqrMagnitude > 1f)
            {
                tiltTarget.Normalize();
            }

            float wheel = PlayerInput.MouseScroll();
            if (Mathf.Abs(wheel) > 0.01f)
            {
                grabRollTarget = Mathf.Clamp(grabRollTarget + (wheel * WheelRollGain), -1f, 1f);
            }

            twistTarget = grabRollTarget;
            grabWasHeld = true;
        }

        // ─── Seated keyboard control ───────────────────────────────────────

        private static JoystickLever ResolveKeyboardOwner(PlayerController player, Camera cam)
        {
            if (player == null || !player.Seated)
            {
                return null;
            }

            if (keyboardOwnerFrame == Time.frameCount)
            {
                return keyboardOwnerCached;
            }

            keyboardOwnerFrame = Time.frameCount;
            keyboardOwnerCached = null;
            Vector3 reference = player.SeatedSeat != null && player.SeatedSeat.Anchor != null
                ? player.SeatedSeat.Anchor.position
                : (cam != null ? cam.transform.position : Vector3.zero);
            float best = SetupReachMeters * SetupReachMeters;
            for (int i = 0; i < ActiveLevers.Count; i++)
            {
                JoystickLever lever = ActiveLevers[i];
                if (lever == null || !lever.isActiveAndEnabled)
                {
                    continue;
                }

                float distance = (lever.transform.position - reference).sqrMagnitude;
                if (distance <= best)
                {
                    best = distance;
                    keyboardOwnerCached = lever;
                }
            }

            return keyboardOwnerCached;
        }

        private static bool ReadKeyboardTarget(out Vector2 tiltTarget, out float twistTarget)
        {
            tiltTarget = Vector2.zero;
            twistTarget = 0f;
            float pitch = (Pressed(JoystickBindings.PitchUp) ? 1f : 0f) - (Pressed(JoystickBindings.PitchDown) ? 1f : 0f);
            float yaw = (Pressed(JoystickBindings.YawRight) ? 1f : 0f) - (Pressed(JoystickBindings.YawLeft) ? 1f : 0f);
            float roll = (Pressed(JoystickBindings.RollRight) ? 1f : 0f) - (Pressed(JoystickBindings.RollLeft) ? 1f : 0f);
            tiltTarget = new Vector2(yaw, -pitch);
            if (tiltTarget.sqrMagnitude > 1f)
            {
                tiltTarget.Normalize();
            }

            twistTarget = Mathf.Clamp(roll, -1f, 1f);
            return pitch != 0f || yaw != 0f || roll != 0f;
        }

        private static bool Pressed(int slot)
        {
            return PlayerInput.HeldKey(JoystickBindings.Get(slot));
        }

        // ─── Alt binding mode ──────────────────────────────────────────────

        /// <summary>
        /// Global Alt handler. One frame guard: the first joystick that sees Alt
        /// either closes the open setup or opens it for the best joystick in reach
        /// of the seated player. Also driven once per frame by every live lever.
        /// </summary>
        private void HandleAltToggle()
        {
            if (altHandledFrame == Time.frameCount || !PlayerInput.AltDown())
            {
                return;
            }

            altHandledFrame = Time.frameCount;
            if (setupOwner != null)
            {
                setupOwner.ExitSetup();
                return;
            }

            PlayerController player = cachedPlayer;
            if (player == null || !player.Seated || cachedRunner == null || cachedRunner.BuildMode)
            {
                return;
            }

            Camera cam = cachedCamera;
            if (!SetupPointerFree(player, cam))
            {
                return;
            }

            JoystickLever candidate = FindSetupCandidate(player, cam);
            if (candidate != null)
            {
                candidate.EnterSetup();
            }
        }

        private static JoystickLever FindSetupCandidate(PlayerController player, Camera cam)
        {
            if (player == null || cam == null)
            {
                return null;
            }

            // Aiming at a joystick makes its Interactable the focus target: that is
            // the one the player means. Otherwise pick the closest joystick in reach,
            // preferring the one in front of the seated eye.
            if (player.Focused is JoystickLever focused && focused != null && focused.isActiveAndEnabled
                && Vector3.Distance(cam.transform.position, focused.transform.position + (focused.transform.up * 0.12f))
                    <= SetupReachMeters)
            {
                return focused;
            }

            JoystickLever best = null;
            float bestScore = float.MaxValue;
            Vector3 eye = cam.transform.position;
            Vector3 forward = cam.transform.forward;
            for (int i = 0; i < ActiveLevers.Count; i++)
            {
                JoystickLever lever = ActiveLevers[i];
                if (lever == null || !lever.isActiveAndEnabled)
                {
                    continue;
                }

                Vector3 center = lever.transform.position + (lever.transform.up * 0.12f);
                Vector3 to = center - eye;
                float distance = to.magnitude;
                if (distance > SetupReachMeters)
                {
                    continue;
                }

                float angle = distance > 1e-4f
                    ? Mathf.Acos(Mathf.Clamp01(Vector3.Dot(forward, to / distance))) * Mathf.Rad2Deg
                    : 0f;
                float score = distance + (angle * 0.02f);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = lever;
                }
            }

            return best;
        }

        /// <summary>Open the six-spot binding mode for this joystick (seated player, no menus).</summary>
        public void EnterSetup()
        {
            if (setupOwner == this)
            {
                return;
            }

            if (setupOwner != null)
            {
                setupOwner.ExitSetup();
            }

            if (grabOwner == this)
            {
                EndGrab();
            }

            setupOwner = this;
            pendingSlot = -1;
            hoverSlot = -1;
            boundFlashSlot = -1;
            if (markersRoot != null)
            {
                markersRoot.gameObject.SetActive(true);
            }

            UpdateMarkerVisuals();
        }

        /// <summary>Close this joystick's binding mode (leaves any pending capture).</summary>
        public void ExitSetup()
        {
            if (setupOwner != this)
            {
                return;
            }

            setupOwner = null;
            pendingSlot = -1;
            hoverSlot = -1;
            if (markersRoot != null)
            {
                markersRoot.gameObject.SetActive(false);
            }
        }

        /// <summary>Click one of the six spots: the next keyboard key will be bound to it.</summary>
        public bool BeginBind(int slot)
        {
            if (setupOwner != this || slot < 0 || slot >= JoystickBindings.SlotCount)
            {
                return false;
            }

            pendingSlot = slot;
            return true;
        }

        /// <summary>Finish a pending spot capture with a key. False when refused (reserved key).</summary>
        public bool CompleteBind(KeyCode key)
        {
            if (setupOwner != this || pendingSlot < 0 || pendingSlot >= JoystickBindings.SlotCount)
            {
                return false;
            }

            if (!JoystickBindings.Set(pendingSlot, key))
            {
                return false;
            }

            boundFlashSlot = pendingSlot;
            boundFlashUntil = Time.unscaledTime + 0.35f;
            pendingSlot = -1;
            return true;
        }

        private void UpdateSetupMode(Camera cam)
        {
            hoverSlot = PickHoveredSpot(cam);
            if (PlayerInput.EscapeDown())
            {
                pendingSlot = -1;
                return;
            }

            bool click = PlayerInput.MouseLeftDown();
            if (pendingSlot >= 0)
            {
                if (PlayerInput.TryCaptureKeyDown(out KeyCode key))
                {
                    CompleteBind(key);
                    return;
                }

                // Clicking another spot while waiting for a key switches the capture;
                // clicking empty space cancels it. The click is not a keyboard key.
                if (click)
                {
                    pendingSlot = hoverSlot;
                }
            }
            else if (click && hoverSlot >= 0)
            {
                pendingSlot = hoverSlot;
            }
        }

        /// <summary>Pick the spot nearest the screen-centre crosshair inside its click radius.</summary>
        private int PickHoveredSpot(Camera cam)
        {
            if (cam == null || markersRoot == null)
            {
                return -1;
            }

            float scale = Mathf.Max(1f, Screen.height / 1080f);
            float minPixels = 24f * scale;
            float maxPixels = 90f * scale;
            float halfFov = cam.fieldOfView * 0.5f * Mathf.Deg2Rad;
            float tanHalfFov = Mathf.Max(0.01f, Mathf.Tan(halfFov));
            int best = -1;
            float bestDistance = float.MaxValue;
            for (int slot = 0; slot < JoystickBindings.SlotCount; slot++)
            {
                Vector3 world = markersRoot.TransformPoint(SpotLocalPosition(slot));
                Vector3 viewport = cam.WorldToViewportPoint(world);
                if (viewport.z <= 0.05f || viewport.x < -0.05f || viewport.x > 1.05f
                    || viewport.y < -0.05f || viewport.y > 1.05f)
                {
                    continue;
                }

                float dx = (viewport.x - 0.5f) * Screen.width;
                float dy = (viewport.y - 0.5f) * Screen.height;
                float distance = Mathf.Sqrt((dx * dx) + (dy * dy));
                float pixelsPerMeter = Screen.height / (2f * tanHalfFov * viewport.z);
                float radiusPixels = Mathf.Clamp(0.068f * pixelsPerMeter, minPixels, maxPixels);
                if (distance <= radiusPixels && distance < bestDistance)
                {
                    bestDistance = distance;
                    best = slot;
                }
            }

            return best;
        }

        // ─── Six spots: meshes, positions, visuals ─────────────────────────

        private static Vector3 SpotLocalPosition(int slot)
        {
            int index = Mathf.Clamp(slot, 0, JoystickBindings.SlotCount - 1);
            return (SpotLocalDirections[index] * MarkerRingRadius) + (Vector3.up * MarkerHeight);
        }

        private void BuildMarkers()
        {
            EnsureSharedMarkerAssets();
            if (markersRoot != null)
            {
                return;
            }

            var rootGo = new GameObject("JoystickMarkers");
            markersRoot = rootGo.transform;
            markersRoot.SetParent(baseRoot, false);
            markersRoot.localPosition = Vector3.zero;
            markersRoot.localRotation = Quaternion.identity;
            markersRoot.localScale = Vector3.one;

            for (int i = 0; i < JoystickBindings.SlotCount; i++)
            {
                var go = new GameObject("JoystickSpot_" + i + "_" + JoystickBindings.SlotTitles[i]);
                go.transform.SetParent(markersRoot, false);
                go.transform.localPosition = SpotLocalPosition(i);
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = new Vector3(0.032f, 0.046f, 0.032f);
                MeshFilter filter = go.AddComponent<MeshFilter>();
                filter.sharedMesh = markerMesh;
                MeshRenderer renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = markerMaterial;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                markerObjects[i] = go;
                markerRenderers[i] = renderer;
            }

            markersRoot.gameObject.SetActive(false);
        }

        private static void EnsureSharedMarkerAssets()
        {
            if (markerMesh == null)
            {
                markerMesh = CreateOctahedronMesh();
                markerMesh.name = "JoystickSpotMesh";
                markerMesh.hideFlags = HideFlags.HideAndDontSave;
            }

            if (markerMaterial == null)
            {
                Shader shader = Shader.Find("HDRP/Unlit");
                if (shader == null)
                {
                    shader = Shader.Find("HDRP/Lit");
                }

                if (shader == null)
                {
                    shader = Shader.Find("Unlit/Color");
                }

                if (shader != null)
                {
                    markerMaterial = new Material(shader)
                    {
                        name = "JoystickSpotMaterial",
                        hideFlags = HideFlags.HideAndDontSave,
                    };
                    SetMarkerMaterialColor(markerMaterial, new Color(0.25f, 0.85f, 1.0f, 1f));
                }
            }
        }

        private static void SetMarkerMaterialColor(Material material, Color color)
        {
            if (material == null)
            {
                return;
            }

            if (material.HasProperty("_UnlitColor"))
            {
                material.SetColor("_UnlitColor", color);
            }

            if (material.HasProperty("_BaseColor"))
            {
                material.SetColor("_BaseColor", new Color(color.r * 0.4f, color.g * 0.4f, color.b * 0.4f, 1f));
            }

            if (material.HasProperty("_EmissiveColor"))
            {
                material.SetColor("_EmissiveColor", new Color(color.r * 1.4f, color.g * 1.4f, color.b * 1.4f, 1f));
            }

            if (material.HasProperty("_Color"))
            {
                material.SetColor("_Color", color);
            }
        }

        private static Mesh CreateOctahedronMesh()
        {
            // A small elongated diamond: readable from every angle, zero textures.
            Vector3[] vertices =
            {
                new Vector3(1f, 0f, 0f), new Vector3(-1f, 0f, 0f),
                new Vector3(0f, 1.45f, 0f), new Vector3(0f, -1.45f, 0f),
                new Vector3(0f, 0f, 1f), new Vector3(0f, 0f, -1f),
            };
            int[] triangles =
            {
                0, 2, 4, 4, 2, 1, 1, 2, 5, 5, 2, 0,
                4, 3, 0, 1, 3, 4, 5, 3, 1, 0, 3, 5,
            };
            var mesh = new Mesh { vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private void UpdateMarkerVisuals()
        {
            if (markersRoot == null)
            {
                return;
            }

            float time = Time.unscaledTime;
            Color cyan = new Color(0.22f, 0.82f, 1.0f, 1f) * 1.15f;
            Color hover = new Color(1.0f, 0.86f, 0.48f, 1f) * 1.35f;
            Color pending = new Color(1.0f, 0.66f, 0.22f, 1f) * (1.25f + (0.2f * Mathf.Sin(time * 9f)));
            Color flash = new Color(0.45f, 1.0f, 0.52f, 1f) * 1.4f;
            Color heldKey = new Color(0.55f, 0.95f, 1.0f, 1f) * 1.3f;
            for (int i = 0; i < JoystickBindings.SlotCount; i++)
            {
                MeshRenderer renderer = markerRenderers[i];
                if (renderer == null)
                {
                    continue;
                }

                Color color = cyan;
                float size = 1f;
                if (pendingSlot == i)
                {
                    color = pending;
                    size = 1.28f + (0.08f * Mathf.Sin(time * 9f));
                }
                else if (hoverSlot == i)
                {
                    color = hover;
                    size = 1.22f;
                }
                else if (boundFlashSlot == i && time < boundFlashUntil)
                {
                    color = flash;
                    size = 1.25f;
                }
                else if (PlayerInput.HeldKey(JoystickBindings.Get(i)))
                {
                    color = heldKey;
                    size = 1.16f;
                }

                markerObjects[i].transform.localScale = new Vector3(0.032f, 0.046f, 0.032f) * size;
                if (markerBlock == null)
                {
                    markerBlock = new MaterialPropertyBlock();
                }

                markerBlock.Clear();
                markerBlock.SetColor("_UnlitColor", color);
                markerBlock.SetColor("_EmissiveColor", new Color(color.r * 1.4f, color.g * 1.4f, color.b * 1.4f, 1f));
                renderer.SetPropertyBlock(markerBlock);
            }
        }

        // ─── IMGUI: spot captions + hints ──────────────────────────────────

        private void EnsureStyles(float scale)
        {
            if (titleStyle != null && Mathf.Approximately(scale, uiScale))
            {
                return;
            }

            uiScale = scale;
            titleStyle = new GUIStyle(GUI.skin.label)
            {
                font = UiFonts.SemiBold,
                fontSize = UiFonts.FitSize(Mathf.RoundToInt(15f * scale)),
                alignment = TextAnchor.MiddleCenter,
                wordWrap = false,
                richText = false,
            };
            subStyle = new GUIStyle(GUI.skin.label)
            {
                font = UiFonts.Regular,
                fontSize = UiFonts.FitSize(Mathf.RoundToInt(12f * scale)),
                alignment = TextAnchor.MiddleCenter,
                wordWrap = false,
                richText = false,
            };
            keyStyle = new GUIStyle(GUI.skin.label)
            {
                font = UiFonts.Bold,
                fontSize = UiFonts.FitSize(Mathf.RoundToInt(13f * scale)),
                alignment = TextAnchor.MiddleCenter,
                wordWrap = false,
                richText = false,
            };
            tinyStyle = new GUIStyle(GUI.skin.label)
            {
                font = UiFonts.Regular,
                fontSize = UiFonts.FitSize(Mathf.RoundToInt(12f * scale)),
                alignment = TextAnchor.MiddleCenter,
                wordWrap = false,
                richText = false,
            };
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || cachedRunner == null || cachedRunner.BuildMode
                || NavOverlayState.Open || TimeControlPanel.BlocksInput)
            {
                return;
            }

            float scale = Mathf.Max(1f, Screen.height / 1080f);
            EnsureStyles(scale);

            if (setupOwner == this)
            {
                DrawSetupLabels(scale);
                DrawSetupHeader(scale);
                return;
            }

            if (setupOwner != null)
            {
                return;
            }

            if (grabOwner == this)
            {
                DrawGrabHint(scale);
                return;
            }

            if (cachedPlayer != null && cachedPlayer.Seated && cachedCamera != null
                && ResolveKeyboardOwner(cachedPlayer, cachedCamera) == this
                && !FirstPersonCamera.CursorClaimed && !ShipTablet.AnyExpanded)
            {
                DrawSeatedHint(scale);
            }
        }

        private void DrawPill(Rect rect, Color fill, Color border, float borderWidth, float radius)
        {
            Color old = GUI.color;
            GUI.color = Color.white;
            if (borderWidth > 0f)
            {
                Rect outer = new Rect(rect.x - borderWidth, rect.y - borderWidth,
                    rect.width + (borderWidth * 2f), rect.height + (borderWidth * 2f));
                GUI.DrawTexture(outer, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, border,
                    Vector4.zero, Vector4.one * (radius + borderWidth));
            }

            GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, fill,
                Vector4.zero, Vector4.one * radius);
            GUI.color = old;
        }

        private void DrawSpotLabel(int slot, Camera cam, Vector2 centerPixels, float scale)
        {
            Vector3 world = markersRoot.TransformPoint(SpotLocalPosition(slot));
            Vector3 viewport = cam.WorldToViewportPoint(world);
            if (viewport.z <= 0.05f || viewport.x < -0.15f || viewport.x > 1.15f
                || viewport.y < -0.15f || viewport.y > 1.15f)
            {
                return;
            }

            Vector2 point = new Vector2(viewport.x * Screen.width, (1f - viewport.y) * Screen.height);
            Vector2 away = point - centerPixels;
            if (away.sqrMagnitude < 1f)
            {
                away = new Vector2(0f, -1f);
            }

            away.Normalize();
            float offset = 46f * scale;
            Vector2 labelCenter = point + (away * offset);

            bool pending = pendingSlot == slot;
            bool hovered = hoverSlot == slot && pendingSlot < 0;
            bool flash = boundFlashSlot == slot && Time.unscaledTime < boundFlashUntil;
            string keyText = pending
                ? "нажмите клавишу…"
                : (JoystickBindings.DisplaySlot(slot)
                    + (flash ? "  ✓" : string.Empty));

            Vector2 titleSize = titleStyle.CalcSize(new GUIContent(JoystickBindings.SlotTitles[slot]));
            Vector2 keySize = keyStyle.CalcSize(new GUIContent(keyText));
            float w = Mathf.Max(titleSize.x, keySize.x) + (26f * scale);
            float h = 46f * scale;
            var rect = new Rect(
                Mathf.Clamp(labelCenter.x - (w * 0.5f), 8f, Screen.width - w - 8f),
                Mathf.Clamp(labelCenter.y - (h * 0.5f), 8f, Screen.height - h - 8f),
                w, h);

            Color fill;
            Color border;
            if (pending)
            {
                fill = new Color(0.16f, 0.10f, 0.025f, 0.94f);
                border = new Color(1f, 0.68f, 0.24f, 0.98f);
            }
            else if (hovered)
            {
                fill = new Color(0.05f, 0.10f, 0.14f, 0.94f);
                border = new Color(1f, 0.86f, 0.48f, 0.98f);
            }
            else if (flash)
            {
                fill = new Color(0.04f, 0.13f, 0.08f, 0.94f);
                border = new Color(0.45f, 1f, 0.55f, 0.98f);
            }
            else
            {
                fill = new Color(0.035f, 0.055f, 0.075f, 0.88f);
                border = new Color(0.25f, 0.68f, 0.84f, 0.85f);
            }

            DrawPill(rect, fill, border, Mathf.Max(1f, 1.5f * scale), 7f * scale);
            titleStyle.normal.textColor = pending || hovered
                ? new Color(1f, 0.93f, 0.78f, 1f)
                : new Color(0.86f, 0.95f, 1f, 1f);
            keyStyle.normal.textColor = pending
                ? new Color(1f, 0.78f, 0.42f, 1f)
                : (hovered ? new Color(1f, 0.90f, 0.60f, 1f) : new Color(0.66f, 0.90f, 1f, 1f));
            GUI.Label(new Rect(rect.x + (4f * scale), rect.y + (3f * scale), rect.width - (8f * scale), 22f * scale),
                JoystickBindings.SlotTitles[slot], titleStyle);
            GUI.Label(new Rect(rect.x + (4f * scale), rect.y + (23f * scale), rect.width - (8f * scale), 20f * scale),
                keyText, keyStyle);
        }

        private void DrawSetupLabels(float scale)
        {
            Camera cam = cachedCamera;
            if (cam == null || markersRoot == null)
            {
                return;
            }

            Vector3 centerVp = cam.WorldToViewportPoint(markersRoot.TransformPoint(Vector3.up * MarkerHeight));
            Vector2 center = new Vector2(centerVp.x * Screen.width, (1f - centerVp.y) * Screen.height);
            for (int slot = 0; slot < JoystickBindings.SlotCount; slot++)
            {
                DrawSpotLabel(slot, cam, center, scale);
            }
        }

        private void DrawSetupHeader(float scale)
        {
            string line1 = "Настройка джойстика  ·  Alt — выйти";
            string line2;
            Color border;
            if (pendingSlot >= 0)
            {
                line2 = "Нажмите клавишу для «" + JoystickBindings.SlotTitles[pendingSlot]
                    + "»  ·  Esc — отмена";
                border = new Color(1f, 0.70f, 0.25f, 0.98f);
            }
            else
            {
                line2 = "Наведите прицел на место вокруг рычага, нажмите ЛКМ — затем клавишу клавиатуры";
                border = new Color(0.30f, 0.75f, 0.92f, 0.95f);
            }

            Vector2 titleSize = titleStyle.CalcSize(new GUIContent(line1));
            Vector2 subSize = subStyle.CalcSize(new GUIContent(line2));
            float w = Mathf.Min(Screen.width - (32f * scale), Mathf.Max(titleSize.x, subSize.x) + (44f * scale));
            float h = 68f * scale;
            var rect = new Rect((Screen.width - w) * 0.5f, 20f * scale, w, h);
            DrawPill(rect, new Color(0.025f, 0.04f, 0.055f, 0.92f), border, Mathf.Max(1f, 1.5f * scale), 9f * scale);
            titleStyle.normal.textColor = new Color(0.90f, 0.97f, 1f, 1f);
            subStyle.normal.textColor = new Color(0.76f, 0.86f, 0.92f, 1f);
            GUI.Label(new Rect(rect.x, rect.y + (7f * scale), w, 26f * scale), line1, titleStyle);
            GUI.Label(new Rect(rect.x, rect.y + (35f * scale), w, 22f * scale), line2, subStyle);
        }

        private void DrawSeatedHint(float scale)
        {
            string line1 = "ДЖОЙСТИК  ·  Alt — настроить 6 клавиш  ·  ПКМ — взяться за рычаг";
            string line2 = "Тангаж ↑/↓:  " + JoystickBindings.DisplaySlot(JoystickBindings.PitchUp)
                + " / " + JoystickBindings.DisplaySlot(JoystickBindings.PitchDown)
                + "   ·   Рыскание →/←:  " + JoystickBindings.DisplaySlot(JoystickBindings.YawRight)
                + " / " + JoystickBindings.DisplaySlot(JoystickBindings.YawLeft)
                + "   ·   Крен вправо/влево:  " + JoystickBindings.DisplaySlot(JoystickBindings.RollRight)
                + " / " + JoystickBindings.DisplaySlot(JoystickBindings.RollLeft);

            Vector2 titleSize = keyStyle.CalcSize(new GUIContent(line1));
            Vector2 subSize = tinyStyle.CalcSize(new GUIContent(line2));
            float w = Mathf.Min(Screen.width - (32f * scale), Mathf.Max(titleSize.x, subSize.x) + (40f * scale));
            float h = 54f * scale;
            // Bottom-left: the builder's physics toast and flight readouts live at the
            // bottom/centre and top-left is the flight HUD, so this corner stays free.
            var rect = new Rect(16f * scale, Screen.height - h - (44f * scale), w, h);
            DrawPill(rect, new Color(0.025f, 0.04f, 0.055f, 0.82f), new Color(0.25f, 0.58f, 0.72f, 0.70f),
                Mathf.Max(1f, scale), 8f * scale);
            keyStyle.normal.textColor = new Color(0.78f, 0.93f, 1f, 1f);
            tinyStyle.normal.textColor = new Color(0.74f, 0.83f, 0.88f, 1f);
            GUI.Label(new Rect(rect.x, rect.y + (5f * scale), w, 22f * scale), line1, keyStyle);
            GUI.Label(new Rect(rect.x, rect.y + (27f * scale), w, 20f * scale), line2, tinyStyle);
        }

        private void DrawGrabHint(float scale)
        {
            string text = "Рычаг захвачен  ·  ведите прицелом  ·  колесо мыши — крен  ·  отпустите ПКМ — вернуть";
            Vector2 size = keyStyle.CalcSize(new GUIContent(text));
            float w = Mathf.Min(Screen.width - (32f * scale), size.x + (40f * scale));
            float h = 38f * scale;
            // Top centre, clear of the bottom builder toast and the crosshair.
            var rect = new Rect((Screen.width - w) * 0.5f, 22f * scale, w, h);
            DrawPill(rect, new Color(0.025f, 0.04f, 0.055f, 0.86f), new Color(0.32f, 0.78f, 0.95f, 0.85f),
                Mathf.Max(1f, scale), 8f * scale);
            keyStyle.normal.textColor = new Color(0.82f, 0.95f, 1f, 1f);
            GUI.Label(new Rect(rect.x, rect.y + (8f * scale), w, 22f * scale), text, keyStyle);
        }
    }
}
