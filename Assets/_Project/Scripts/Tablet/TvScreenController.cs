using Galilego.Spacecraft;
using Galilego.Universe;
using UnityEngine;

namespace Galilego.Tablet
{
    /// <summary>
    /// Runtime brain of the M-12 wall television. It owns two faces of the same
    /// curved screen:
    ///
    ///   * Mode 0 — DATA: the ship data tablet (TabletScreen + GameTabletLink),
    ///     rendered into a 512x320 texture, with the world pointer and the
    ///     E-focus camera hand-over working exactly like the capsule ShipTablet;
    ///   * Mode 1 — NAVIGATION: a NavTabletStation bound to the same screen and
    ///     InteractiveScreen (live map on the panel, full-screen UI Toolkit
    ///     navigation interface on E).
    ///
    /// The builder toggles the mode with an empty-hand RMB on a placed TV in
    /// build mode. Both modes are ordinary InteractiveScreens once physics is
    /// launched; the wall TV works on foot as well as seated.
    /// </summary>
    public sealed class TvScreenController : MonoBehaviour
    {
        public const int ModeData = 0;
        public const int ModeNavigation = 1;

        private const float DataRefreshHz = 15f;
        private const float ActiveRefreshHz = 30f;
        private const float WorldTouchMeters = 3.0f;
        private const float PointerProbeDegrees = 1.5f;
        private const float ScreenBrightness = 1.35f;

        private static readonly string[] TextureProperties =
        {
            "_UnlitColorMap", "_BaseColorMap", "_BaseMap", "_MainTex", "_EmissiveColorMap",
        };

        [SerializeField] private int mode;

        private ProceduralTv tv;
        private Renderer screenRenderer;
        private Material screenTemplate;
        private Material dataMaterial;
        private Texture2D texture;
        private TabletScreen screen;
        private TabletTelemetry telemetry;
        private GameTabletLink link;
        private InteractiveScreen interactive;
        private NavTabletStation navStation;
        private SimulationRunner runner;
        private PlayerController player;
        private bool initialized;
        private bool dataDirty = true;
        private bool worldPointerHit;
        private float nextRefresh;

        public int Mode { get { return mode; } }
        public Renderer ScreenRenderer { get { return screenRenderer; } }
        public InteractiveScreen Interactive { get { return interactive; } }
        public NavTabletStation Navigation { get { return navStation; } }

        /// <summary>
        /// Bind to the TV visual and create the runtime screen stack. Called by
        /// SpacecraftBuilder.AddPart right after the placed visual is built.
        /// </summary>
        public void Initialize(ProceduralTv tvComponent, int initialMode)
        {
            if (initialized)
            {
                SetMode(initialMode);
                return;
            }

            tv = tvComponent != null ? tvComponent : GetComponent<ProceduralTv>();
            screenRenderer = tv != null ? tv.ScreenRenderer : null;
            if (screenRenderer == null)
            {
                enabled = false;
                return;
            }

            screenTemplate = screenRenderer.sharedMaterial;
            screen = new TabletScreen();
            telemetry = new TabletTelemetry();
            texture = new Texture2D(TabletScreen.W, TabletScreen.H, TextureFormat.RGBA32, false)
            {
                name = "TvScreen",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };

            link = GetComponent<GameTabletLink>();
            if (link == null)
            {
                link = gameObject.AddComponent<GameTabletLink>();
            }

            interactive = GetComponent<InteractiveScreen>();
            if (interactive == null)
            {
                interactive = gameObject.AddComponent<InteractiveScreen>();
            }

            interactive.AutoResolve = false;
            interactive.Tablet = null;
            interactive.ScreenRenderer = screenRenderer;
            interactive.RequireSeated = false;
            interactive.HideInBuildMode = true;
            interactive.FitMargin = 1.08f;
            interactive.HighlightRoot = transform;

            navStation = GetComponent<NavTabletStation>();
            if (navStation == null)
            {
                navStation = gameObject.AddComponent<NavTabletStation>();
            }

            navStation.InitializeStandalone(screenRenderer, requireSeated: false);

            initialized = true;
            ApplyMode(Mathf.Clamp(initialMode, ModeData, ModeNavigation));
        }

        /// <summary>Switch between the ship data screen (0) and navigation (1).</summary>
        public void SetMode(int newMode)
        {
            newMode = Mathf.Clamp(newMode, ModeData, ModeNavigation);
            if (!initialized)
            {
                mode = newMode;
                return;
            }

            ApplyMode(newMode);
        }

        private void ApplyMode(int newMode)
        {
            mode = newMode;

            // Hand the screen back to the shared template so the active
            // controller starts from a clean material and never writes into
            // the other controller's instance.
            if (screenRenderer != null && screenTemplate != null)
            {
                screenRenderer.sharedMaterial = screenTemplate;
            }

            if (dataMaterial != null)
            {
                Destroy(dataMaterial);
                dataMaterial = null;
            }

            if (mode == ModeNavigation)
            {
                dataDirty = true;
                worldPointerHit = false;
                if (screen != null)
                {
                    screen.SetWorldPointer(false, 0, 0);
                }

                if (navStation != null)
                {
                    navStation.enabled = true;
                    navStation.Reactivate();
                }
            }
            else
            {
                if (navStation != null)
                {
                    navStation.enabled = false;
                }

                dataDirty = true;
                nextRefresh = 0f;
                EnsureDataMaterial();
                RenderData(true);
            }
        }

        private void OnDestroy()
        {
            if (texture != null)
            {
                Destroy(texture);
                texture = null;
            }

            if (dataMaterial != null)
            {
                Destroy(dataMaterial);
                dataMaterial = null;
            }
        }

        // ─── Data mode ──────────────────────────────────────────────────────

        private bool IsFocused()
        {
            if (interactive == null)
            {
                return false;
            }

            if (player == null)
            {
                player = FindAnyObjectByType<PlayerController>();
            }

            return player != null && player.FocusedScreen == interactive;
        }

        private void EnsureDataMaterial()
        {
            if (screenRenderer == null || screenTemplate == null)
            {
                return;
            }

            // Builder highlights paint the whole part with ghost/delete/select
            // materials and RestoreNatural puts the shared template back. Both
            // drop the live screen material: take a fresh instance and reapply
            // the tablet texture.
            Material current = screenRenderer.sharedMaterial;
            if (dataMaterial != null && current != null
                && current.shader == screenTemplate.shader
                && ReferenceEquals(current, dataMaterial))
            {
                return;
            }

            if (dataMaterial != null)
            {
                Destroy(dataMaterial);
                dataMaterial = null;
            }

            screenRenderer.sharedMaterial = screenTemplate;
            dataMaterial = screenRenderer.material; // own instance of the template
            ApplyDataScreenProperties();
        }

        private void ApplyDataScreenProperties()
        {
            if (dataMaterial == null || texture == null)
            {
                return;
            }

            for (int i = 0; i < TextureProperties.Length; i++)
            {
                if (dataMaterial.HasProperty(TextureProperties[i]))
                {
                    dataMaterial.SetTexture(TextureProperties[i], texture);
                }
            }

            if (dataMaterial.HasProperty("_UnlitColor"))
            {
                dataMaterial.SetColor("_UnlitColor",
                    new Color(ScreenBrightness, ScreenBrightness, ScreenBrightness, 1f));
            }

            if (dataMaterial.HasProperty("_BaseColor"))
            {
                dataMaterial.SetColor("_BaseColor", Color.white);
            }

            if (dataMaterial.HasProperty("_EmissiveColor"))
            {
                // HDRP/Unlit without the color map keyword would light the whole
                // face with _EmissiveColor; keep it black, the map is the picture.
                dataMaterial.SetColor("_EmissiveColor", Color.black);
            }
        }

        private void RenderData(bool force)
        {
            if (!initialized || screen == null || texture == null || link == null)
            {
                return;
            }

            if (!force && !dataDirty && Time.unscaledTime < nextRefresh)
            {
                return;
            }

            if (runner == null)
            {
                runner = FindAnyObjectByType<SimulationRunner>();
            }

            bool build = runner != null && runner.BuildMode;
            bool focused = IsFocused();
            bool interactiveNow = !build && worldPointerHit;

            nextRefresh = Time.unscaledTime + (1f / ((focused || worldPointerHit) ? ActiveRefreshHz : DataRefreshHz));
            dataDirty = false;

            link.Fill(telemetry);
            screen.Render(telemetry, link, interactiveNow);
            texture.SetPixels32(screen.Canvas.Pixels);
            texture.Apply(false);
        }

        private void Update()
        {
            if (!initialized || mode != ModeData)
            {
                return;
            }

            // Every frame: survives the builder repainting the part.
            EnsureDataMaterial();
            RenderData(false);
        }

        /// <summary>
        /// World pointer AFTER the camera (FirstPersonCamera runs at -40): the
        /// camera must carry this frame's pose, otherwise the ray starts from a
        /// stale origin while the ship moves. Same idea as ShipTablet, but the
        /// ray is tested analytically against the curved screen.
        /// </summary>
        private void LateUpdate()
        {
            if (!initialized || mode != ModeData)
            {
                return;
            }

            UpdateDataPointer();
        }

        private void UpdateDataPointer()
        {
            worldPointerHit = false;

            if (screenRenderer == null || screen == null || tv == null)
            {
                return;
            }

            if (runner == null)
            {
                runner = FindAnyObjectByType<SimulationRunner>();
            }

            bool build = runner != null && runner.BuildMode;
            bool focused = IsFocused();
            bool cursorClaimed = FirstPersonCamera.CursorClaimed;

            // In build mode the crosshair belongs to the builder; another UI
            // owning the cursor (menu, expanded tablet) takes it away from the
            // screen too. During E-focus the controller itself claimed it for
            // this screen, so the mouse aim is allowed.
            if (build || (cursorClaimed && !focused))
            {
                screen.SetWorldPointer(false, 0, 0);
                return;
            }

            Camera cam = Camera.main;
            if (cam == null)
            {
                screen.SetWorldPointer(false, 0, 0);
                return;
            }

            screen.DrawArrow = Cursor.lockState == CursorLockMode.Locked;

            bool mouseAim = focused;
            Ray ray = mouseAim || Cursor.lockState != CursorLockMode.Locked
                ? cam.ScreenPointToRay(PlayerInput.MousePosition())
                : new Ray(cam.transform.position, cam.transform.forward);

            Transform screenTransform = screenRenderer.transform;
            Vector3 localOrigin = screenTransform.InverseTransformPoint(ray.origin);
            Vector3 direction = ray.direction;

            int best = -1;
            float bestDistance = float.MaxValue;
            float bestU = 0f;
            float bestV = 0f;
            for (int probe = 0; probe < 5; probe++)
            {
                Vector3 probeDirection = direction;
                if (probe == 1) probeDirection = Quaternion.AngleAxis(PointerProbeDegrees, cam.transform.up) * direction;
                else if (probe == 2) probeDirection = Quaternion.AngleAxis(-PointerProbeDegrees, cam.transform.up) * direction;
                else if (probe == 3) probeDirection = Quaternion.AngleAxis(PointerProbeDegrees, cam.transform.right) * direction;
                else if (probe == 4) probeDirection = Quaternion.AngleAxis(-PointerProbeDegrees, cam.transform.right) * direction;

                Vector3 localDir = screenTransform.InverseTransformDirection(probeDirection);
                if (localDir.sqrMagnitude < 1e-10f)
                {
                    continue;
                }

                localDir.Normalize();
                if (TvMesh.TryRayScreen(localOrigin, localDir, tv.Radius, out float u, out float v, out float distance)
                    && distance <= WorldTouchMeters && distance < bestDistance)
                {
                    best = probe;
                    bestDistance = distance;
                    bestU = u;
                    bestV = v;
                }
            }

            if (best < 0)
            {
                screen.SetWorldPointer(false, 0, 0);
                return;
            }

            int px = Mathf.Clamp((int)(bestU * TabletScreen.W), 0, TabletScreen.W - 1);
            int py = Mathf.Clamp((int)((1f - bestV) * TabletScreen.H), 0, TabletScreen.H - 1);
            screen.SetWorldPointer(true, px, py);
            worldPointerHit = true;

            if (PlayerInput.MouseLeftDown())
            {
                screen.Click();
            }

            if (PlayerInput.MouseLeftHeld())
            {
                screen.Drag();
            }
        }
    }
}
