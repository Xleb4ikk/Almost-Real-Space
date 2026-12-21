using Galilego.Core;
using Galilego.Spacecraft;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace Galilego.Building
{
    /// <summary>
    /// 3D part portrait for the inventory. The big live card in the stats column stands
    /// the part on the shared coordinate-grid floor (see <see cref="PreviewStudio"/>) and
    /// keys it onto a transparent background exactly like a saved-rocket card, so the
    /// grid lines lie over the card colour and there is no dark plate or vignette around
    /// the model. The small grid cards and the hotbar use the same studio with the floor
    /// hidden (a clean portrait). The rig bakes the still icons (one per frame, once) and
    /// the live spinning frame of the stats column (30 Hz).
    ///
    /// The rig lives on layer 31 far below the world — the main camera never sees it
    /// (and the layer is cleared from its mask); rendering is manual.
    /// </summary>
    internal sealed class BuilderPreview
    {
        private const int Layer = 31;

        /// <summary>Square card portrait: the inventory cell and the stats card are square too.</summary>
        private const int Size = 384;

        private const float SpinDegreesPerSecond = 20f;
        private const float FieldOfView = 28f;
        private const float FrameMargin = 1.34f;
        private const float IconMargin = 1.26f;
        private const float IconSpinDegrees = 25f;
        private const float RenderInterval = 1f / 30f;

        /// <summary>
        /// Fixed exposure of the portrait (EV100). Calibrated for the scene's
        /// physical sun (Sol at 0.368 AU ≈ 7.6× the reference irradiance): the parts
        /// read the same as before the star became physical, without clipping.
        /// The value is only meaningful because the rig's local volume is actually
        /// applied (see the camera volume layer mask in EnsureRig).
        /// </summary>
        private const float FixedExposureEv = 0f;

        /// <summary>Frame background (LINEAR) — black, i.e. transparent after keying.</summary>
        private static readonly Color Background = Color.black;

        private static readonly Vector3 RigPosition = new Vector3(0f, -10000f, 0f);

        private GameObject rig;
        private GameObject floor;
        private Transform spinner;
        private Camera camera;
        private RenderTexture target;
        private PartCatalog.PartVisual visual;
        private PartKind kind = (PartKind)(-1);
        private string engineId;
        private float radius = -1f;
        private float topRadius = -1f;
        private float height = -1f;
        private bool hullRingSealed;
        // Bounds centre of the live part in the spinner's local frame: the
        // turntable spins around this point, not around the part pivot (radial
        // parts such as the TV live at the ring axis, far from the panel centre).
        private Vector3 visualCenterLocal;

        /// <summary>Rendered size of the live part (renderer bounds, not metrics).</summary>
        private float frameHeight = 1f;
        private float frameRadius = 0.5f;
        private float spin;
        private float nextRender;
        private Light keyLight;
        private Material maskMaterial;
        private Color32[] pxMask;
        private VolumeProfile previewProfile;
        private bool iconsReady;
        private Texture2D floorTexture;
        private Material floorMaterial;
        private Cubemap probeCubemap;

        /// <summary>One queued card portrait: the part and the sizes it is shot with.</summary>
        private sealed class IconJob
        {
            public PartKind Kind;
            public string EngineId;
            public PartMetrics Metrics;
            public PartCatalog.EngineTemplate Engine;
        }

        private readonly System.Collections.Generic.List<IconJob> iconJobs =
            new System.Collections.Generic.List<IconJob>();
        private int iconJobIndex;
        private Material iconTankSide;
        private Material iconTankCap;
        private Material iconSeparator;
        private float rigBuiltAt;

        // Keyed frames: the two render passes and the merged image.
        private Texture2D live;
        private Texture2D scratch;
        private Color32[] pxFull;
        private Color32[] pxWhite;
        private Color32[] pxOut;

        private readonly System.Collections.Generic.List<GameObject> studioLights =
            new System.Collections.Generic.List<GameObject>();

        /// <summary>Live spinning portrait of the part in the stats column (keyed, RGBA).</summary>
        public Texture Texture => live;

        /// <summary>
        /// HDRP builds the filtered cubemap of a custom probe a few frames after the rig
        /// exists; a capture taken before that falls back to the scene sky and bakes a
        /// dark portrait. A second of rig life is enough, and the player never sees it —
        /// the inventory opens much later.
        /// </summary>
        public bool ReadyToCapture => rig != null && Time.unscaledTime > rigBuiltAt + 1.5f;

        // ─── Public surface ─────────────────────────────────────────────────

        /// <summary>
        /// Update the preview: set up the rig, rebuild the part when it or its size
        /// changes, spin it and (at most 30 Hz) render a keyed frame.
        /// </summary>
        public void Ensure(PartKind nextKind, PartMetrics metrics, PartCatalog.EngineTemplate engine,
            Material tankSide, Material tankCap, Material separator, bool hullRingSealed = false)
        {
            EnsureRig();
            if (rig == null)
            {
                return;
            }

            string nextEngineId = engine != null && engine.Spec != null ? engine.Spec.Id : null;
            if (nextKind != kind
                || nextEngineId != engineId
                || hullRingSealed != this.hullRingSealed
                || !Mathf.Approximately(radius, metrics.Radius)
                || !Mathf.Approximately(topRadius, metrics.TopRadius)
                || !Mathf.Approximately(height, metrics.Height))
            {
                Rebuild(nextKind, metrics, engine, tankSide, tankCap, separator, hullRingSealed);
            }

            spin += Time.unscaledDeltaTime * SpinDegreesPerSecond;
            spinner.localRotation = Quaternion.Euler(0f, spin, 0f);
            spinner.localPosition = new Vector3(0f, frameHeight * 0.5f, 0f)
                - (spinner.localRotation * visualCenterLocal);

            if (visual != null && visual.Root != null && Time.unscaledTime >= nextRender)
            {
                nextRender = Time.unscaledTime + RenderInterval;
                RenderKeyed(ref live, "PartPreview", true, visual.Root);
            }
        }

        /// <summary>
        /// Queue the part-kind portraits: the same studio and three-quarter angle as the
        /// live frame, keyed onto a transparent background. The small inventory cards are
        /// CLEAN (no floor — it would only be noise at 100 px); the coordinate grid lives
        /// on the big live card in the stats column. Sizes are the defaults; hotbar slots
        /// with their own sizes re-render themselves (CaptureIcon). Each engine gets its
        /// own icon (by model Id).
        ///
        /// The captures are taken one per frame by <see cref="TickIcons"/>, never in
        /// Start: HDRP needs a moment to register the probe and convolve its cubemap, and
        /// an icon baked before that kept the scene sky and came out unlit.
        /// </summary>
        public void PrepareIcons(System.Collections.Generic.IReadOnlyList<PartCatalog.EngineTemplate> engines,
            Material tankSide, Material tankCap, Material separator)
        {
            if (iconsReady)
            {
                return;
            }

            EnsureRig();
            if (rig == null)
            {
                return;
            }

            iconsReady = true;
            iconTankSide = tankSide;
            iconTankCap = tankCap;
            iconSeparator = separator;
            iconJobs.Clear();

            PartCatalog.EngineTemplate firstEngine = engines != null && engines.Count > 0 ? engines[0] : null;
            if (engines != null)
            {
                for (int i = 0; i < engines.Count; i++)
                {
                    PartCatalog.EngineTemplate engine = engines[i];
                    AddIconJob(PartKind.Engine, engine.Spec != null ? engine.Spec.Id : null, engine.Metrics, engine);
                }
            }

            AddIconJob(PartKind.FuelTank, null,
                PartCatalog.Measure(PartKind.FuelTank, PartCatalog.TankDefaultRadius, PartCatalog.TankDefaultHeight, firstEngine),
                firstEngine);
            AddIconJob(PartKind.Separator, null,
                PartCatalog.Measure(PartKind.Separator, PartCatalog.SeparatorDefaultRadius, 0f, firstEngine),
                firstEngine);

            // Capsule: dimensions from the template (RegisterCapsule), icon from
            // the model render. Without a prefab, Measure returns empty metrics
            // and the icon stays procedural (tank default).
            AddIconJob(PartKind.Capsule, null,
                PartCatalog.Measure(PartKind.Capsule, 0f, 0f, firstEngine), null);

            // RCS block: the saddle-mounted model (Models/Parts/RCS). Without the
            // model registered the root is empty and the icon stays procedural.
            AddIconJob(PartKind.RcsBlock, null,
                PartCatalog.Measure(PartKind.RcsBlock, 0f, 0f, firstEngine), null);

            // Fairing: plate with a demo shell (the capture swaps the metrics).
            AddIconJob(PartKind.Fairing, null,
                PartCatalog.Measure(PartKind.Fairing, PartCatalog.SeparatorDefaultRadius, 0f, firstEngine), null);

            // Hull ring: the M-05 double-wall segment, open cavity.
            AddIconJob(PartKind.HullRing, null,
                PartCatalog.MeasureHullRing(
                    PartCatalog.HullRingDefaultRadius, PartCatalog.HullRingDefaultHeight, false), null);

            // Glazed ring: same segment, two windows (authored model, glazed).
            AddIconJob(PartKind.HullRingWindow, null,
                PartCatalog.MeasureHullRingWindow(
                    PartCatalog.HullRingDefaultRadius, PartCatalog.HullRingDefaultHeight, false), null);

            // M-06 shelf: a short default arc; the installed size is chosen live
            // from the host ring, so the card shows the 2 m / 1 m demo sector.
            AddIconJob(PartKind.Shelf, null,
                PartCatalog.MeasureShelf(
                    PartCatalog.ShelfDefaultRadius, PartCatalog.ShelfDefaultArc,
                    PartCatalog.ShelfDefaultDepth), null);

            // M-07 floor: the default full disc with a Ø 0.72 m keyhole hatch.
            AddIconJob(PartKind.Floor, null,
                PartCatalog.MeasureFloor(
                    PartCatalog.FloorDefaultRadius, PartCatalog.FloorDefaultHole), null);

            // M-08 cap: the default Ø 3 m lid; the installed one takes the host
            // ring's diameter, so this is the card's demo size.
            AddIconJob(PartKind.HullCap, null,
                PartCatalog.MeasureHullCap(PartCatalog.HullCapDefaultRadius), null);

            // M-11 porthole: the default Ø 3 m plate with the default armoured glass.
            AddIconJob(PartKind.Porthole, null,
                PartCatalog.MeasurePorthole(PartCatalog.PortholeDefaultRadius), null);

            // M-09 operator chair: fixed model; the card shows it standing.
            AddIconJob(PartKind.Chair, null, PartCatalog.MeasureChair(), null);

            // M-10 ladder: the default demo ladder (outer skin, 2.4 m under the landing).
            AddIconJob(PartKind.Ladder, null, PartCatalog.MeasureLadderDefault(), null);

            // M-12 wall television: bent to a default 3 m ring's bore.
            AddIconJob(PartKind.Tv, null, PartCatalog.MeasureTv(PartCatalog.TvDefaultRadius), null);

            // M-13 flight joystick: fixed model; the card shows the upright lever.
            AddIconJob(PartKind.Joystick, null, PartCatalog.MeasureJoystick(), null);
        }

        /// <summary>
        /// Bake one queued portrait per frame (see PrepareIcons). Called every frame while
        /// the build mode runs, window open or not.
        /// </summary>
        public void TickIcons()
        {
            if (!iconsReady || iconJobIndex >= iconJobs.Count || !ReadyToCapture)
            {
                return;
            }

            IconJob job = iconJobs[iconJobIndex++];
            Texture2D texture = CaptureIcon(job.Kind, job.Metrics, job.Engine,
                iconTankSide, iconTankCap, iconSeparator, onGrid: false);
            if (texture != null)
            {
                PartIcons.Set(job.Kind, job.EngineId, texture);
            }
        }

        private void AddIconJob(PartKind kind, string engineId, PartMetrics metrics,
            PartCatalog.EngineTemplate engine)
        {
            iconJobs.Add(new IconJob
            {
                Kind = kind,
                EngineId = engineId,
                Metrics = metrics,
                Engine = engine,
            });
        }

        /// <summary>
        /// Render a part icon for ARBITRARY sizes (a hotbar slot with its own
        /// sizes): same studio and angle as the default cards. <paramref name="onGrid"/>
        /// true — the card portrait (the part standing on the coordinate grid); false —
        /// the clean hotbar portrait, no floor (a 50 px slot would only show grid noise).
        /// The texture belongs to the caller, which destroys it. null if the rig/geometry
        /// is unavailable.
        /// </summary>
        public Texture2D CaptureIcon(PartKind kind, PartMetrics metrics, PartCatalog.EngineTemplate engine,
            Material tankSide, Material tankCap, Material separator, bool hullRingSealed = false,
            bool onGrid = true)
        {
            EnsureRig();
            if (rig == null || metrics.Radius <= 0f)
            {
                return null;
            }

            if (kind == PartKind.Fairing)
            {
                metrics = PartCatalog.MeasureFairingIcon(metrics.Radius);   // plate + demo shell
            }

            PartCatalog.PartVisual probe = PartCatalog.CreateVisual(
                kind, metrics, engine, tankSide, tankCap, separator, spinner,
                withCollider: false, hullRingSealed: hullRingSealed);
            if (probe == null || probe.Root == null)
            {
                return null;
            }

            SetLayerRecursive(probe.Root, Layer);
            DisableShadows(probe.Root);

            // The live part shares the spinner: hide it so the capture frame holds
            // only the icon's own geometry.
            if (visual != null && visual.Root != null)
            {
                visual.Root.SetActive(false);
            }

            Vector3 previousPosition = spinner.localPosition;
            Quaternion previousRotation = spinner.localRotation;
            // Spin FIRST, then centre: StandOnGrid shifts the spinner by the
            // bounds centre measured in the current pose, so the portrait is
            // centred even for radial parts whose pivot is far from the panel.
            spinner.localRotation = Quaternion.Euler(0f, IconSpinDegrees, 0f);
            StandOnGrid(probe.Root, onGrid, out float iconHeight, out float iconRadius);

            Vector3 previousCameraPosition = camera.transform.position;
            Quaternion previousCameraRotation = camera.transform.rotation;
            float previousNear = camera.nearClipPlane;
            float previousFar = camera.farClipPlane;
            Vector3 previousFloor = floor != null ? floor.transform.localScale : Vector3.one;

            float iconMargin = kind == PartKind.Shelf ? IconMargin * 1.16f
                : kind == PartKind.Floor || kind == PartKind.HullCap || kind == PartKind.Porthole ? IconMargin * 1.20f
                : kind == PartKind.Tv ? IconMargin * 1.14f : IconMargin;
            Frame(iconHeight, iconRadius, ViewDirection(kind), iconMargin, onGrid);

            // The icon is shot in the same studio as the live frame: without its own
            // lights it would be lit by the sun alone and read as a dark silhouette.
            BuildStudioLights(Mathf.Max(iconHeight, iconRadius * 2f), kind);

            Texture2D texture = null;
            RenderKeyed(ref texture, "PartIcon_" + kind, onGrid, probe.Root);
            if (texture != null)
            {
                texture.name = "PartIcon_" + kind;
            }

            // Back to the live part: its own framing, floor and lights.
            camera.transform.SetPositionAndRotation(previousCameraPosition, previousCameraRotation);
            camera.nearClipPlane = previousNear;
            camera.farClipPlane = previousFar;
            if (floor != null)
            {
                floor.transform.localScale = previousFloor;
            }

            spinner.localPosition = previousPosition;
            spinner.localRotation = previousRotation;

            // Destroy is deferred to the end of the frame, so deactivate now:
            // otherwise the next capture renders together with this geometry.
            probe.Root.SetActive(false);
            Object.Destroy(probe.Root);

            if (visual != null && visual.Root != null)
            {
                visual.Root.SetActive(true);
                BuildStudioLights(Mathf.Max(frameHeight, frameRadius * 2f), this.kind);
            }
            else
            {
                DestroyStudioLights();
            }

            return texture;
        }

        /// <summary>Tear down the rig and texture (window closed / component disabled).</summary>
        public void Release()
        {
            if (rig != null)
            {
                rig.SetActive(false);
                Object.Destroy(rig);
            }

            rig = null;
            floor = null;
            spinner = null;
            camera = null;
            keyLight = null;
            pxMask = null;
            if (maskMaterial != null)
            {
                Object.Destroy(maskMaterial);
                maskMaterial = null;
            }

            studioLights.Clear();

            if (target != null)
            {
                target.Release();
                Object.Destroy(target);
                target = null;
            }

            if (previewProfile != null)
            {
                Object.Destroy(previewProfile);
                previewProfile = null;
            }

            if (floorMaterial != null)
            {
                Object.Destroy(floorMaterial);
                floorMaterial = null;
            }

            if (floorTexture != null)
            {
                Object.Destroy(floorTexture);
                floorTexture = null;
            }

            if (probeCubemap != null)
            {
                Object.Destroy(probeCubemap);
                probeCubemap = null;
            }

            if (live != null)
            {
                Object.Destroy(live);
                live = null;
            }

            if (scratch != null)
            {
                Object.Destroy(scratch);
                scratch = null;
            }

            pxFull = null;
            pxWhite = null;
            pxOut = null;

            visual = null;
            kind = (PartKind)(-1);
            engineId = null;
            radius = -1f;
            topRadius = -1f;
            height = -1f;
            frameHeight = 1f;
            frameRadius = 0.5f;
        }

        // ─── Rig ────────────────────────────────────────────────────────────

        private void EnsureRig()
        {
            if (rig != null)
            {
                KeepHidden();
                return;
            }

            rig = new GameObject("BuilderPreview")
            {
                hideFlags = RuntimeAssetFlags.GeneratedHidden,
                layer = Layer,
            };

            // Far from the world: even if the camera mask is not cleared, the rig
            // never enters the frame.
            rig.transform.position = RigPosition;
            rigBuiltAt = Time.unscaledTime;

            var spinnerGo = new GameObject("Spinner") { layer = Layer };
            spinnerGo.transform.SetParent(rig.transform, false);
            spinner = spinnerGo.transform;

            var cameraGo = new GameObject("Camera") { layer = Layer };
            cameraGo.transform.SetParent(rig.transform, false);
            camera = cameraGo.AddComponent<Camera>();
            camera.enabled = false;
            camera.cullingMask = 1 << Layer;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Background;
            camera.fieldOfView = FieldOfView;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 500f;
            camera.allowHDR = true;
            camera.useOcclusionCulling = false;

            var hd = cameraGo.AddComponent<HDAdditionalCameraData>();
            hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
            hd.backgroundColorHDR = Background;
            hd.antialiasing = HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing;

            // HDRP only evaluates a local (non-global) Volume when its GameObject
            // is in the camera's volume layer mask; the default mask is layer 0
            // alone, while the rig lives on layer 31. Without this the exposure
            // volume (fixed exposure, bloom off) was silently ignored.
            hd.volumeLayerMask = (1 << 0) | (1 << Layer);

            target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32)
            {
                name = "BuilderPreviewRT",
                antiAliasing = 1,
                hideFlags = RuntimeAssetFlags.Generated,
            };
            target.Create();
            camera.targetTexture = target;

            BuildProfile(cameraGo);
            BuildFloor();
            BuildStudioProbe();

            keyLight = FindKeyLight();
            maskMaterial = CreateMaskMaterial();
            KeepHidden();

            // Warm the pipeline before anyone can capture: HDRP builds the filtered
            // cubemap of a custom probe on the frames that use it, and a portrait taken
            // before that falls back to the scene sky (dark or blown, by the hour).
            camera.Render();
            camera.Render();
        }

        /// <summary>
        /// The silhouette material: one unlit white surface for every submesh. The
        /// coverage pass renders the part alone with it, so a white or light deck
        /// still gives a full silhouette; the shaded colour pass cannot be used for
        /// that (there a bright part is almost as white as the backdrop).
        /// </summary>
        private static Material CreateMaskMaterial()
        {
            Shader shader = Shader.Find("HDRP/Unlit");
            if (shader == null)
            {
                return null;
            }

            var material = new Material(shader)
            {
                name = "PartPreviewMask",
                hideFlags = RuntimeAssetFlags.Generated,
                renderQueue = 2000,
            };
            material.SetColor("_UnlitColor", Color.white);
            if (material.HasProperty("_EmissiveColor"))
            {
                material.SetColor("_EmissiveColor", Color.white);
            }

            if (material.HasProperty("_CullMode"))
            {
                material.SetFloat("_CullMode", 0f);
            }

            if (material.HasProperty("_CullModeForward"))
            {
                material.SetFloat("_CullModeForward", 0f);
            }

            material.SetFloat("_DoubleSidedEnable", 1f);
            material.EnableKeyword("_DOUBLESIDED_ON");
            material.SetShaderPassEnabled("ShadowCaster", false);
            material.SetShaderPassEnabled("DepthOnly", false);
            material.SetShaderPassEnabled("MOTIONVECTORS", false);
            return material;
        }

        /// <summary>Render one view over a solid backdrop into the cached pixels.</summary>
        private void RenderPass(ref Color32[] cache, Color background, bool showFloor)
        {
            if (floor != null)
            {
                floor.SetActive(showFloor);
            }

            SetBackdrop(background);
            camera.Render();
            ReadTarget(ref cache);
        }

        /// <summary>
        /// The true silhouette of the part: every renderer is swapped to the unlit
        /// white mask for one view (the floor is hidden). Materials are restored in
        /// the same call, so the live preview never sees the mask.
        /// </summary>
        private void RenderMask(GameObject root)
        {
            if (root == null || maskMaterial == null)
            {
                pxMask = null;
                return;
            }

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            var previous = new Material[renderers.Length][];
            for (int i = 0; i < renderers.Length; i++)
            {
                previous[i] = renderers[i].sharedMaterials;
                var slots = new Material[previous[i].Length];
                for (int s = 0; s < slots.Length; s++)
                {
                    slots[s] = maskMaterial;
                }

                renderers[i].sharedMaterials = slots;
            }

            RenderPass(ref pxMask, Color.black, false);

            for (int i = 0; i < renderers.Length; i++)
            {
                renderers[i].sharedMaterials = previous[i];
            }
        }

        /// <summary>Fixed exposure, a neutral highlight roll-off and no bloom: a stable studio frame at any time of day.</summary>
        private void BuildProfile(GameObject cameraGo)
        {
            var volumeGo = new GameObject("Exposure") { layer = Layer };
            volumeGo.transform.SetParent(cameraGo.transform, false);

            previewProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            previewProfile.name = "BuilderPreviewProfile";
            previewProfile.hideFlags = RuntimeAssetFlags.Generated;

            var volume = volumeGo.AddComponent<Volume>();
            volume.isGlobal = false;
            // Above every global volume: the game's exposure volume sits at 1000 and a
            // local volume at the same priority lost the blend (the portraits were
            // exposed by the scene's night adaptation and came out white).
            volume.priority = 1500f;
            volume.weight = 1f;
            volume.profile = previewProfile;

            var exposure = previewProfile.Add<Exposure>(true);
            exposure.mode.value = ExposureMode.Fixed;
            exposure.fixedExposure.value = FixedExposureEv;
            exposure.compensation.value = 0f;

            // The blueprint plate is rendered with no tone curve at all. The part
            // studio cannot: a white-painted block under this light clips into a flat
            // blob, while Neutral rolls only the highlights back (the tank does not move).
            var tonemapping = previewProfile.Add<Tonemapping>(true);
            tonemapping.mode.value = TonemappingMode.Neutral;

            // Icons are UI thumbnails: the scene Bloom (Star Volume, threshold 1)
            // turned every specular highlight into a halo baked into the icon, and
            // the key then kept the halo as "part", so the slots glowed.
            var bloom = previewProfile.Add<Bloom>(true);
            bloom.active = true;
            bloom.intensity.Override(0f);

            var box = volumeGo.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(4000f, 4000f, 4000f);
        }

        /// <summary>
        /// The coordinate-grid floor shared with the saved-rocket cards. Unlit, no
        /// shadows: it is a photograph backdrop, not geometry.
        /// </summary>
        private void BuildFloor()
        {
            floorTexture = PreviewStudio.BuildFloorTexture();
            floorMaterial = new Material(Shader.Find("HDRP/Unlit"))
            {
                name = "PartCardFloor",
                hideFlags = RuntimeAssetFlags.Generated,
            };
            floorMaterial.SetColor("_UnlitColor", Color.white);
            floorMaterial.SetTexture("_UnlitColorMap", floorTexture);

            floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "Floor";
            floor.layer = Layer;
            floor.transform.SetParent(rig.transform, false);
            floor.transform.localPosition = new Vector3(0f, -0.02f, 0f);
            floor.transform.localScale = new Vector3(1f, 1f, 1f);

            Collider collider = floor.GetComponent<Collider>();
            if (collider != null)
            {
                Object.Destroy(collider);
            }

            var renderer = floor.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = floorMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }
        }

        /// <summary>
        /// A custom studio cubemap for the metals. A smooth metal (the tank is metallic 1,
        /// smoothness 0.88) has almost no diffuse colour: it shows whatever it reflects.
        /// With no probe in the rig HDRP fell back to the scene's sky, so the portrait
        /// changed with the time of day. This cubemap is the studio the part is supposed
        /// to stand in — a dark room, a soft ceiling and two soft light banks — baked in
        /// code, one 128² texture.
        /// </summary>
        private void BuildStudioProbe()
        {
            probeCubemap = new Cubemap(128, TextureFormat.RGBA32, true)
            {
                name = "PartStudioCubemap",
                hideFlags = RuntimeAssetFlags.Generated,
            };
            FillStudioCubemap(probeCubemap);

            var probeGo = new GameObject("StudioReflection") { layer = Layer };
            probeGo.transform.SetParent(rig.transform, false);

            var probe = probeGo.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Custom;
            probe.customBakedTexture = probeCubemap;
            probe.size = new Vector3(200f, 200f, 200f);
            probe.intensity = 1f;
            probe.nearClipPlane = 0.1f;
            probe.farClipPlane = 100f;
            probe.boxProjection = false;

            var hd = probeGo.AddComponent<HDAdditionalReflectionData>();
            hd.mode = ProbeSettings.Mode.Custom;
            hd.customTexture = probeCubemap;

            // HDRP decides whether a probe lights a point from its INFLUENCE VOLUME, not
            // from ReflectionProbe.size. A probe created from code gets the default (a
            // 1 m box around its pivot), so the part stood outside its own studio and the
            // hull kept mirroring the sky; the volume has to be set by hand.
            InfluenceVolume influence = hd.influenceVolume;
            influence.shape = InfluenceShape.Box;
            influence.boxSize = new Vector3(200f, 200f, 200f);
            influence.boxBlendDistancePositive = Vector3.zero;
            influence.boxBlendDistanceNegative = Vector3.zero;
        }

        /// <summary>
        /// The studio the part reflects: a dark floor, light walls, a bright ceiling strip
        /// and two soft banks (one warm key, one cool rim) on the camera's side. It is what
        /// a smooth metal actually shows — without it the hull mirrored the scene sky and
        /// the portrait changed with the time of day.
        ///
        /// The numbers are the cubemap's sRGB values: a polished hull reads the walls, so
        /// the wall level is what decides whether the tank is a grey hull or a black tube.
        /// </summary>
        private static void FillStudioCubemap(Cubemap cubemap)
        {
            const int size = 128;
            var floor = new Color(0.32f, 0.33f, 0.35f);
            var wall = new Color(0.95f, 0.97f, 1.00f);
            var ceiling = new Color(1.00f, 1.00f, 1.00f);
            var key = new Color(1.00f, 0.97f, 0.92f);
            var rim = new Color(0.55f, 0.65f, 0.85f);
            Vector3 keyDir = new Vector3(-0.35f, 0.55f, 0.76f).normalized;
            Vector3 rimDir = new Vector3(0.62f, 0.30f, -0.72f).normalized;
            var pixels = new Color[size * size];

            for (int face = 0; face < 6; face++)
            {
                var cubemapFace = (CubemapFace)face;
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float u = ((x + 0.5f) / size * 2f) - 1f;
                        float v = ((y + 0.5f) / size * 2f) - 1f;
                        Vector3 direction = CubemapDirection(cubemapFace, u, v);

                        float up = Mathf.Clamp01((direction.y * 0.5f) + 0.5f);
                        Color color = Color.Lerp(floor, wall, Mathf.SmoothStep(0f, 1f, up * 1.25f));

                        // Ceiling: the long light bank above the part.
                        float ceilingAmount = Mathf.Pow(Mathf.Clamp01(direction.y), 5f);
                        color = Color.Lerp(color, ceiling, ceilingAmount);

                        // Warm key bank on the camera side.
                        float keyAmount = Mathf.Pow(Mathf.Clamp01(Vector3.Dot(direction, keyDir)), 16f);
                        color = Color.Lerp(color, key, keyAmount * 0.9f);

                        // Cool rim behind the part: keeps a turned-away hull from going flat.
                        float rimAmount = Mathf.Pow(Mathf.Clamp01(Vector3.Dot(direction, rimDir)), 14f);
                        color = Color.Lerp(color, rim, rimAmount * 0.7f);

                        pixels[(y * size) + x] = color;
                    }
                }

                cubemap.SetPixels(pixels, cubemapFace);
            }

            cubemap.Apply(true, false);
        }

        /// <summary>Direction of a cubemap texel (Unity's face order, axis convention approximated).</summary>
        private static Vector3 CubemapDirection(CubemapFace face, float u, float v)
        {
            Vector3 direction;
            switch (face)
            {
                case CubemapFace.PositiveX: direction = new Vector3(1f, -v, -u); break;
                case CubemapFace.NegativeX: direction = new Vector3(-1f, -v, u); break;
                case CubemapFace.PositiveY: direction = new Vector3(u, 1f, v); break;
                case CubemapFace.NegativeY: direction = new Vector3(u, -1f, -v); break;
                case CubemapFace.PositiveZ: direction = new Vector3(u, -v, 1f); break;
                default: direction = new Vector3(-u, -v, -1f); break;
            }

            return direction.normalized;
        }

        private static Light FindKeyLight()
        {
            Light best = null;
            var lights = Object.FindObjectsByType<Light>(FindObjectsSortMode.None);
            for (int i = 0; i < lights.Length; i++)
            {
                Light light = lights[i];
                if (light != null && light.type == LightType.Directional && light.isActiveAndEnabled
                    && (best == null || light.intensity > best.intensity))
                {
                    best = light;
                }
            }

            return best;
        }

        /// <summary>
        /// Camera direction: from the sun side, its azimuth kept and its elevation
        /// fixed at ~34° (as the saved-rocket cards) so the grid reads as a floor
        /// under the part. Without a sun the fallback keeps the same angle.
        /// </summary>
        private Vector3 ViewDirection(PartKind kind)
        {
            Vector3 direction;
            if (keyLight == null)
            {
                direction = new Vector3(0.62f, 0.79f, 1f).normalized;
            }
            else
            {
                Vector3 toLight = -keyLight.transform.forward;
                var horizontal = new Vector3(toLight.x, 0f, toLight.z);
                if (horizontal.sqrMagnitude < 1e-4f)
                {
                    horizontal = Vector3.forward;
                }

                horizontal.Normalize();
                Vector3 side = Vector3.Cross(Vector3.up, horizontal);
                side.Normalize();
                direction = (horizontal + (side * 0.62f) + (Vector3.up * 0.79f)).normalized;
            }

            // Flat parts (separator, hull ring): raise the camera, otherwise the frame
            // shows a thin stripe instead of a ring on the grid.
            if (kind == PartKind.Separator)
            {
                direction = (direction + (Vector3.up * 0.60f)).normalized;
            }
            else if (PartCatalog.IsHullRing(kind))
            {
                direction = (direction + (Vector3.up * 0.45f)).normalized;
            }
            else if (kind == PartKind.Shelf || kind == PartKind.Floor)
            {
                // A flat interior deck: look down on it so the arc/hatch read,
                // but keep a 3/4 side so the trim and the brackets show.
                direction = (direction + (Vector3.up * (kind == PartKind.Floor ? 0.85f : 0.65f))).normalized;
            }
            else if (kind == PartKind.HullCap || kind == PartKind.Porthole)
            {
                // A lid is a 4 cm disc: a low camera would show a stripe. Look
                // down steeply so the bolts, the field and the hatch read.
                direction = (direction + (Vector3.up * 0.95f)).normalized;
            }
            else if (kind == PartKind.Chair)
            {
                // A chair reads as a chair only from a little above: show the
                // seat, the arms and the backrest together.
                direction = (direction + (Vector3.up * 0.45f)).normalized;
            }
            else if (kind == PartKind.Tv)
            {
                // The panel is shot from the FRONT (its screen faces local -X)
                // at a slight three-quarter angle, so the card shows the display
                // and the bent chamfered housing, never the blank back.
                direction = Quaternion.Euler(0f, IconSpinDegrees, 0f)
                    * new Vector3(-1f, 0.34f, 0.30f).normalized;
            }
            else if (kind == PartKind.Joystick)
            {
                // A small stand-mounted lever: raise the camera a little so the
                // base, the recessed pit and the upright grip all read on the card.
                direction = (direction + (Vector3.up * 0.52f)).normalized;
            }

            return direction;
        }

        /// <summary>Rig layers must not be rendered by the main camera.</summary>
        private void KeepHidden()
        {
            Camera main = Camera.main;
            if (main != null)
            {
                main.cullingMask &= ~(1 << Layer);
            }
        }

        // ─── Transparent background ─────────────────────────────────────────

        private void SetBackdrop(Color color)
        {
            camera.backgroundColor = color;
            var hd = camera.GetComponent<HDAdditionalCameraData>();
            if (hd != null)
            {
                hd.backgroundColorHDR = color;
            }
        }

        private void ReadTarget(ref Color32[] cache)
        {
            if (cache == null || cache.Length != Size * Size)
            {
                cache = new Color32[Size * Size];
            }

            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = target;
            scratch.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
            RenderTexture.active = previous;
            scratch.GetRawTextureData<Color32>().CopyTo(cache);
        }

        /// <summary>
        /// Two passes into one RGBA image (<see cref="PreviewStudio.Key"/>): the frame over
        /// black (the part, plus the grid when <paramref name="withFloor"/>) and the part
        /// alone over white, which gives its coverage. The card colour shows through the
        /// grid, and the part itself stays opaque — no dark rectangle, no washed-out hotbar
        /// icon.
        /// </summary>
        private void RenderKeyed(ref Texture2D dest, string name, bool withFloor = true,
            GameObject subject = null)
        {
            if (camera == null || target == null)
            {
                return;
            }

            if (scratch == null)
            {
                scratch = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
                {
                    hideFlags = RuntimeAssetFlags.Generated,
                };
            }

            if (dest == null)
            {
                dest = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
                {
                    name = name,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = RuntimeAssetFlags.Generated,
                };
            }

            // The HDRP exposure debug overlay is a global full-screen pass; if the
            // Rendering Debugger left it on, the portrait would bake it in.
            bool hadExposureDebug = TryGetExposureDebugMode(out ExposureDebugMode previousExposureDebug);
            if (hadExposureDebug && previousExposureDebug != ExposureDebugMode.None)
            {
                SetExposureDebugMode(ExposureDebugMode.None);
            }

            SetBackdrop(Color.black);
            if (floor != null)
            {
                floor.SetActive(withFloor);
            }

            // HDRP resolves a camera's exposure one render late: the FIRST render of a
            // camera in a frame still shows the exposure of whatever rendered before it
            // (the game camera at night, lifted by its own adaptation), so the part came
            // out as a white blob and the key kept it. One thrown-away frame lets the
            // exposure land, and every pass read below is the real studio frame.
            camera.Render();

            // Coverage: a true unlit silhouette when a subject root is known;
            // otherwise the old white-background pass as the fallback. The mask
            // replaces that pass, so the live preview keeps its three renders.
            bool useMask = subject != null && maskMaterial != null;
            if (useMask)
            {
                RenderMask(subject);
            }
            else
            {
                RenderPass(ref pxWhite, Color.white, false);
            }

            // Colour pass: the frame as the card shows it.
            RenderPass(ref pxFull, Color.black, withFloor);

            if (floor != null)
            {
                floor.SetActive(true);
            }

            PreviewStudio.Key(pxFull, useMask ? null : pxWhite, pxMask, ref pxOut);

            dest.SetPixelData(pxOut, 0);
            dest.Apply(false, false);

            if (hadExposureDebug && previousExposureDebug != ExposureDebugMode.None)
            {
                SetExposureDebugMode(previousExposureDebug);
            }
        }

        /// <summary>
        /// HDRP's Rendering Debugger exposure overlay is a global full-screen pass. It
        /// lands in the portrait render textures and made the inventory/hotbar icons
        /// look empty. Access the live pipeline debug settings; false — nothing to do.
        /// </summary>
        private static bool TryGetExposureDebugMode(out ExposureDebugMode mode)
        {
            mode = ExposureDebugMode.None;
            HDRenderPipeline pipeline = RenderPipelineManager.currentPipeline as HDRenderPipeline;
            DebugDisplaySettings settings = pipeline != null ? pipeline.debugDisplaySettings : null;
            if (settings == null || settings.data == null || settings.data.lightingDebugSettings == null)
            {
                return false;
            }

            mode = settings.data.lightingDebugSettings.exposureDebugMode;
            return true;
        }

        private static void SetExposureDebugMode(ExposureDebugMode mode)
        {
            HDRenderPipeline pipeline = RenderPipelineManager.currentPipeline as HDRenderPipeline;
            DebugDisplaySettings settings = pipeline != null ? pipeline.debugDisplaySettings : null;
            if (settings == null || settings.data == null || settings.data.lightingDebugSettings == null)
            {
                return;
            }

            if (settings.data.lightingDebugSettings.exposureDebugMode != mode)
            {
                settings.data.lightingDebugSettings.exposureDebugMode = mode;
            }
        }

        private void Rebuild(PartKind nextKind, PartMetrics metrics, PartCatalog.EngineTemplate engine,
            Material tankSide, Material tankCap, Material separator, bool hullRingSealed = false)
        {
            if (nextKind == PartKind.Fairing)
            {
                metrics = PartCatalog.MeasureFairingIcon(metrics.Radius);   // plate + demo shell
            }

            kind = nextKind;
            engineId = engine != null && engine.Spec != null ? engine.Spec.Id : null;
            radius = metrics.Radius;
            topRadius = metrics.TopRadius;
            height = metrics.Height;
            this.hullRingSealed = hullRingSealed;

            if (visual != null && visual.Root != null)
            {
                visual.Root.SetActive(false);
                Object.Destroy(visual.Root);
            }

            visual = PartCatalog.CreateVisual(kind, metrics, engine, tankSide, tankCap, separator, spinner,
                withCollider: false, hullRingSealed: hullRingSealed);
            if (visual == null || visual.Root == null)
            {
                return;
            }

            SetLayerRecursive(visual.Root, Layer);
            DisableShadows(visual.Root);

            // The part stands ON the grid: its rendered bottom sits on the floor and
            // its footprint is centred over the origin (a radial block is modelled off
            // its pivot, and would otherwise hang over the card edge).
            spinner.localRotation = Quaternion.identity;
            StandOnGrid(visual.Root, true, out frameHeight, out frameRadius);
            visualCenterLocal = new Vector3(0f, frameHeight * 0.5f, 0f) - spinner.localPosition;

            float previewMargin = kind == PartKind.Shelf ? FrameMargin * 1.10f
                : kind == PartKind.Floor || kind == PartKind.HullCap || kind == PartKind.Porthole ? FrameMargin * 1.14f
                : kind == PartKind.Tv ? FrameMargin * 1.10f : FrameMargin;
            Frame(frameHeight, frameRadius, ViewDirection(kind), previewMargin);
            BuildStudioLights(Mathf.Max(frameHeight, frameRadius * 2f), kind);

            // A rebuilt part is a new photograph: render it now, not at the next tick.
            nextRender = 0f;
        }

        /// <summary>
        /// Frame the camera on the part's dimensions. A card portrait has the part
        /// standing on the floor, so the target is the middle of its height above y = 0;
        /// a floating portrait is centred on the rig origin.
        /// </summary>
        private void Frame(float partHeight, float partRadius, Vector3 direction, float margin,
            bool onFloor = true)
        {
            float biggest = Mathf.Max(partHeight, partRadius * 2f);
            float half = Mathf.Max(0.05f, biggest * 0.5f);
            float distance = (half / Mathf.Tan(FieldOfView * 0.5f * Mathf.Deg2Rad)) * margin;
            distance = Mathf.Max(distance, partHeight * 1.15f);

            var targetPoint = new Vector3(0f, onFloor ? partHeight * 0.5f : 0f, 0f);
            Vector3 worldTarget = rig.transform.position + targetPoint;
            camera.transform.position = worldTarget + (direction * distance);
            camera.transform.LookAt(worldTarget, Vector3.up);
            camera.nearClipPlane = Mathf.Max(0.05f, distance - (half * 2.2f));
            camera.farClipPlane = distance + (partHeight * 6f) + 100f;

            if (floor != null)
            {
                float size = Mathf.Max(8f, biggest * 7.5f);
                floor.transform.localScale = new Vector3(size / 10f, 1f, size / 10f);
            }
        }

        /// <summary>
        /// Places the spinner so the part is centred in frame. <paramref name="onFloor"/>
        /// true — the rendered bottom sits on the grid and the footprint is centred over
        /// the origin (a card portrait); false — the rendered centre sits at the origin
        /// (a floating hotbar portrait).
        /// </summary>
        private void StandOnGrid(GameObject root, bool onFloor, out float partHeight, out float partRadius)
        {
            spinner.localPosition = Vector3.zero;
            partHeight = 1f;
            partRadius = 0.5f;

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0)
            {
                return;
            }

            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                {
                    bounds.Encapsulate(renderers[i].bounds);
                }
            }

            Vector3 origin = rig.transform.position;
            spinner.localPosition = new Vector3(
                origin.x - bounds.center.x,
                onFloor ? origin.y - bounds.min.y : origin.y - bounds.center.y,
                origin.z - bounds.center.z);

            partHeight = Mathf.Max(0.05f, bounds.size.y);
            partRadius = Mathf.Max(0.05f, Mathf.Max(bounds.size.x, bounds.size.z) * 0.5f);
        }

        /// <summary>
        /// One field light from the camera side, one cool rim from behind and a soft
        /// top light: the sun is the key, these keep a turned-away hull readable.
        /// </summary>
        private void BuildStudioLights(float height, PartKind partKind)
        {
            DestroyStudioLights();
            if (rig == null)
            {
                return;
            }

            Vector3 direction = ViewDirection(partKind);
            float distance = Mathf.Max(12f, height * 1.35f);
            Vector3 centre = new Vector3(0f, height * 0.55f, 0f);

            // Lumen figures for a rig-sized light at ~10 m from the part: the same order
            // as the sun (8 lx at this site), so the fill shapes a diffuse part without
            // clipping a polished one.
            PointLight("KeyFill", centre + (direction * distance * 0.85f), 1.8e4f, distance * 4f,
                new Color(1f, 0.965f, 0.92f));
            PointLight("Rim", centre - (direction * distance * 0.95f) + (Vector3.up * height * 0.25f),
                9.0e3f, distance * 4f, new Color(0.62f, 0.76f, 1f));
            PointLight("Top", centre + (Vector3.up * height * 0.8f) + (direction * distance * 0.2f),
                5.0e3f, distance * 3f, new Color(1f, 0.93f, 0.84f));
        }

        private void PointLight(string name, Vector3 localPosition, float lumens, float range, Color color)
        {
            var go = new GameObject(name) { layer = Layer };
            go.transform.SetParent(rig.transform, false);
            go.transform.localPosition = localPosition;

            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.range = range;
            // The unit must be set BEFORE the intensity: Unity converts the value when
            // the unit changes, and setting it the other way round turned the lumen
            // figure into a fraction of a lumen (the studio lights did nothing).
            light.lightUnit = LightUnit.Lumen;
            light.intensity = lumens;
            light.shadows = LightShadows.None;
            studioLights.Add(go);
        }

        private void DestroyStudioLights()
        {
            for (int i = 0; i < studioLights.Count; i++)
            {
                if (studioLights[i] != null)
                {
                    studioLights[i].SetActive(false);
                    Object.Destroy(studioLights[i]);
                }
            }

            studioLights.Clear();
        }

        private static void DisableShadows(GameObject root)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                // The part may not throw a shadow across the grid: a 6 m tank's shadow
                // reads as a blob, and the studio light is soft anyway.
                renderers[i].shadowCastingMode = ShadowCastingMode.Off;
                renderers[i].receiveShadows = false;
                renderers[i].lightProbeUsage = LightProbeUsage.Off;
            }
        }

        private static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            Transform t = go.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                SetLayerRecursive(t.GetChild(i).gameObject, layer);
            }
        }
    }
}


