using Galilego.Spacecraft;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace Galilego.Building
{
    /// <summary>
    /// 3D portrait rig for the blueprint window: the whole saved rocket is rebuilt
    /// from its JSON on a dedicated layer, stands on a faint hangar grid and renders
    /// into one RenderTexture. The same rig bakes still thumbnails (one per card)
    /// and the live spinning preview of the hovered card.
    ///
    /// The rig is parked 25 km from the world and 12 km below it; the main camera
    /// never sees the layer. Only the hovered ship is rendered per frame (30 Hz);
    /// a still card costs one render, ever.
    /// </summary>
    internal sealed class BlueprintPreview
    {
        /// <summary>Ship layer. Shared with BuilderPreview, which lives 25 km away.</summary>
        private const int Layer = 31;

        /// <summary>Portrait frame: the card photo is the same aspect, so nothing stretches.</summary>
        public const int Width = 384;
        public const int Height = 402;

        private const float FieldOfView = 28f;
        private const float StartYaw = 24f;
        private const float ThumbnailYaw = 24f;
        private const float SpinDegreesPerSecond = 52f;
        private const float RenderInterval = 1f / 30f;
        private const float FrameMargin = 1.32f;
        private const int FloorTextureSize = 1024;

        private static readonly Color Background = Color.black;
        private static readonly Vector3 RigPosition = new Vector3(25000f, -12000f, 0f);

        private GameObject rig;
        private GameObject floor;
        private Transform shipRoot;
        private string shipKey;
        private Camera camera;
        private RenderTexture target;
        private Light keyLight;
        private VolumeProfile profile;
        private Texture2D floorTexture;
        private Material floorMaterial;
        private float yaw = StartYaw;
        private float nextRender;
        private Texture2D liveKeyed;
        private Texture2D scratch;
        private Color32[] pxFull;
        private Color32[] pxWhite;
        private Color32[] pxOut;

        /// <summary>Hovered ship on a transparent background (null until the first live frame).</summary>
        public Texture LiveTexture { get { return liveKeyed; } }

        // ─── Public surface ─────────────────────────────────────────────────

        /// <summary>Live preview frame for the hovered blueprint (rendered by Tick).</summary>
        public void Tick(string key, ShipBlueprint blueprint, SpacecraftBuilder builder, bool spin,
            float deltaTime)
        {
            if (string.IsNullOrEmpty(key) || blueprint == null || builder == null)
            {
                return;
            }

            EnsureRig();
            EnsureShip(key, blueprint, builder);
            if (shipRoot == null)
            {
                return;
            }

            if (spin)
            {
                yaw += deltaTime * SpinDegreesPerSecond;
                shipRoot.localRotation = Quaternion.Euler(0f, yaw, 0f);
                if (Time.unscaledTime >= nextRender)
                {
                    nextRender = Time.unscaledTime + RenderInterval;
                    RenderKeyed(ref liveKeyed);
                }
            }
        }

        /// <summary>
        /// Bake the still card image. The caller owns the texture. Returns null when
        /// the blueprint could not be built. Do not call while a live ship is being
        /// shown: the rig holds one ship at a time.
        /// </summary>
        public Texture2D Capture(string key, ShipBlueprint blueprint, SpacecraftBuilder builder)
        {
            if (blueprint == null || builder == null)
            {
                return null;
            }

            EnsureRig();
            EnsureShip(key, blueprint, builder);
            if (shipRoot == null || target == null)
            {
                return null;
            }

            yaw = ThumbnailYaw;
            shipRoot.localRotation = Quaternion.Euler(0f, yaw, 0f);
            Texture2D texture = null;
            RenderKeyed(ref texture);
            if (texture != null)
            {
                texture.name = "BlueprintThumbnail_" + key;
            }

            return texture;
        }

        /// <summary>Whether the rig currently holds this blueprint.</summary>
        public bool HasShip(string key)
        {
            return shipRoot != null && shipKey == key;
        }

        /// <summary>Tear the rig down (window closed / component disabled).</summary>
        public void Release()
        {
            if (rig != null)
            {
                rig.SetActive(false);
                Object.Destroy(rig);
            }

            rig = null;
            floor = null;
            shipRoot = null;
            shipKey = null;
            camera = null;
            keyLight = null;

            if (target != null)
            {
                target.Release();
                Object.Destroy(target);
                target = null;
            }

            if (profile != null)
            {
                Object.Destroy(profile);
                profile = null;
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

            if (liveKeyed != null)
            {
                Object.Destroy(liveKeyed);
                liveKeyed = null;
            }

            if (scratch != null)
            {
                Object.Destroy(scratch);
                scratch = null;
            }

            pxFull = null;
            pxWhite = null;
            pxOut = null;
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
            if (cache == null || cache.Length != Width * Height)
            {
                cache = new Color32[Width * Height];
            }

            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = target;
            scratch.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            RenderTexture.active = previous;
            scratch.GetRawTextureData<Color32>().CopyTo(cache);
        }

        /// <summary>
        /// Renders the ship + floor over black, then the ship alone over white, and
        /// merges them into one RGBA image: the ship keeps its true alpha (black paint
        /// stays opaque), the floor grid becomes light added over whatever the card is.
        /// The card colour then shows through the photo — no black rectangle.
        /// </summary>
        private void RenderKeyed(ref Texture2D dest)
        {
            if (camera == null || target == null)
            {
                return;
            }

            if (scratch == null)
            {
                scratch = new Texture2D(Width, Height, TextureFormat.RGBA32, false)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                };
            }

            if (dest == null)
            {
                dest = new Texture2D(Width, Height, TextureFormat.RGBA32, false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.HideAndDontSave,
                };
            }

            SetBackdrop(Color.black);
            camera.Render();
            ReadTarget(ref pxFull);

            bool matte = floor != null;
            if (matte)
            {
                floor.SetActive(false);
                SetBackdrop(Color.white);
                camera.Render();
                ReadTarget(ref pxWhite);
                floor.SetActive(true);
                SetBackdrop(Color.black);
            }

            if (pxOut == null || pxOut.Length != pxFull.Length)
            {
                pxOut = new Color32[pxFull.Length];
            }

            // Brightness of the empty white backdrop as the camera really outputs it.
            float whiteRef = 0f;
            if (matte)
            {
                Color32 corner = pxWhite[0];
                whiteRef = (corner.r + corner.g + corner.b) / 765f;
                matte = whiteRef > 0.25f;
            }

            for (int i = 0; i < pxFull.Length; i++)
            {
                Color32 c = pxFull[i];
                float lum = Mathf.Max(c.r, Mathf.Max(c.g, c.b)) / 255f;
                float cover = 0f;
                if (matte)
                {
                    Color32 w = pxWhite[i];
                    float diff = ((w.r + w.g + w.b) - (c.r + c.g + c.b)) / 765f;
                    cover = Mathf.Clamp01(1f - (diff / whiteRef));
                }

                float a = Mathf.Max(lum, cover);
                if (a < 0.004f)
                {
                    pxOut[i] = new Color32(0, 0, 0, 0);
                    continue;
                }

                float k = 1f / a;
                pxOut[i] = new Color32(
                    (byte)Mathf.Min(255f, c.r * k),
                    (byte)Mathf.Min(255f, c.g * k),
                    (byte)Mathf.Min(255f, c.b * k),
                    (byte)Mathf.Min(255f, (a * 255f) + 0.5f));
            }

            dest.SetPixelData(pxOut, 0);
            dest.Apply(false, false);
        }

        // ─── Rig ────────────────────────────────────────────────────────────

        private void EnsureRig()
        {
            if (rig != null)
            {
                KeepHidden();
                return;
            }

            rig = new GameObject("BlueprintPreview")
            {
                hideFlags = HideFlags.HideAndDontSave,
                layer = Layer,
            };
            rig.transform.position = RigPosition;

            var cameraGo = new GameObject("Camera") { layer = Layer };
            cameraGo.transform.SetParent(rig.transform, false);
            camera = cameraGo.AddComponent<Camera>();
            camera.enabled = false;
            camera.cullingMask = 1 << Layer;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Background;
            camera.fieldOfView = FieldOfView;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 500f;
            camera.allowHDR = true;
            camera.useOcclusionCulling = false;
            camera.allowMSAA = false;

            var hd = cameraGo.AddComponent<HDAdditionalCameraData>();
            hd.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
            hd.backgroundColorHDR = Background;
            hd.antialiasing = HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            hd.volumeLayerMask = (1 << 0) | (1 << Layer);

            target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32)
            {
                name = "BlueprintPreviewRT",
                antiAliasing = 1,
                hideFlags = HideFlags.HideAndDontSave,
            };
            target.Create();
            camera.targetTexture = target;

            BuildProfile(cameraGo);
            BuildFloor();

            keyLight = FindKeyLight();
            KeepHidden();
        }

        /// <summary>Fixed exposure, no tone curve, no bloom: a stable studio frame at any time of day.</summary>
        private void BuildProfile(GameObject cameraGo)
        {
            var volumeGo = new GameObject("Exposure") { layer = Layer };
            volumeGo.transform.SetParent(cameraGo.transform, false);

            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "BlueprintPreviewProfile";
            profile.hideFlags = HideFlags.HideAndDontSave;

            var volume = volumeGo.AddComponent<Volume>();
            volume.isGlobal = false;
            volume.priority = 1500f;
            volume.weight = 1f;
            volume.profile = profile;

            var exposure = profile.Add<Exposure>(true);
            exposure.mode.value = ExposureMode.Fixed;
            exposure.fixedExposure.value = 0f;
            exposure.compensation.value = 0f;

            // The scene's filmic curve would lift the black background off zero and
            // make the floor edge, the photo and the card disagree. A blueprint
            // portrait is a plate, not a shot.
            var tonemapping = profile.Add<Tonemapping>(true);
            tonemapping.mode.value = TonemappingMode.None;

            var bloom = profile.Add<Bloom>(true);
            bloom.active = true;
            bloom.intensity.Override(0f);

            var box = volumeGo.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(5000f, 5000f, 5000f);
        }

        private void BuildFloor()
        {
            floorTexture = BuildFloorTexture();
            floorMaterial = new Material(Shader.Find("HDRP/Unlit"))
            {
                name = "BlueprintFloor",
                hideFlags = HideFlags.HideAndDontSave,
            };
            floorMaterial.SetColor("_UnlitColor", Color.white);
            floorMaterial.SetTexture("_UnlitColorMap", floorTexture);

            floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "Floor";
            floor.layer = Layer;
            floor.transform.SetParent(rig.transform, false);
            floor.transform.localPosition = new Vector3(0f, -0.02f, 0f);
            floor.transform.localScale = new Vector3(8f, 1f, 8f);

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
        /// Coordinate-grid floor: a fine grid, bolder lines every fourth cell, two
        /// accent axes through the origin, range rings and a soft light pool under the
        /// ship. Everything fades to black well before the plane edge. Black is
        /// transparent after keying, so only the lines lie over the card.
        /// </summary>
        private static Texture2D BuildFloorTexture()
        {
            const int size = FloorTextureSize;
            const float cells = 32f;
            const float texel = cells / size; // cell units per texel
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;
                    float v = (y + 0.5f) / size;
                    float cu = u * cells;
                    float cv = v * cells;

                    float du = Mathf.Abs(cu - Mathf.Round(cu));
                    float dv = Mathf.Abs(cv - Mathf.Round(cv));
                    float minor = Mathf.Max(GridLine(du / texel, 0.45f), GridLine(dv / texel, 0.45f));

                    float mu = Mathf.Abs((cu / 4f) - Mathf.Round(cu / 4f)) * 4f;
                    float mv = Mathf.Abs((cv / 4f) - Mathf.Round(cv / 4f)) * 4f;
                    float major = Mathf.Max(GridLine(mu / texel, 0.85f), GridLine(mv / texel, 0.85f));

                    float axisX = Mathf.Clamp01(1.6f - (Mathf.Abs(v - 0.5f) * size));
                    float axisZ = Mathf.Clamp01(1.6f - (Mathf.Abs(u - 0.5f) * size));

                    float dx = u - 0.5f;
                    float dy = v - 0.5f;
                    float r = Mathf.Sqrt((dx * dx) + (dy * dy));
                    float ring = Mathf.Max(
                        Mathf.Clamp01(1.3f - (Mathf.Abs(r - 0.062f) * size)),
                        Mathf.Clamp01(1.3f - (Mathf.Abs(r - 0.124f) * size)));

                    float f = Mathf.Clamp01((r - 0.045f) / (0.215f - 0.045f));
                    float fade = Mathf.Pow(1f - (f * f * (3f - (2f * f))), 1.3f);
                    float pool = Mathf.Exp(-((r / 0.05f) * (r / 0.05f)) * 1.4f);

                    float cr = pool * 0.10f;
                    float cg = pool * 0.14f;
                    float cb = pool * 0.18f;
                    MaxInto(ref cr, ref cg, ref cb, minor * 0.42f, 0.36f, 0.45f, 0.54f);
                    MaxInto(ref cr, ref cg, ref cb, ring * 0.38f, 0.40f, 0.55f, 0.70f);
                    MaxInto(ref cr, ref cg, ref cb, major * 0.72f, 0.55f, 0.68f, 0.80f);
                    MaxInto(ref cr, ref cg, ref cb, axisX * 0.62f, 1.00f, 0.55f, 0.32f);
                    MaxInto(ref cr, ref cg, ref cb, axisZ * 0.62f, 0.35f, 0.70f, 1.00f);

                    pixels[(y * size) + x] = new Color32(
                        (byte)Mathf.Round(Mathf.Clamp01(cr * fade) * 255f),
                        (byte)Mathf.Round(Mathf.Clamp01(cg * fade) * 255f),
                        (byte)Mathf.Round(Mathf.Clamp01(cb * fade) * 255f),
                        255);
                }
            }

            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = "BlueprintFloor",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
                hideFlags = HideFlags.HideAndDontSave,
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, false);
            return texture;
        }

        /// <summary>Anti-aliased line: distance and half-width are in texels.</summary>
        private static float GridLine(float distanceTexels, float halfWidth)
        {
            return Mathf.Clamp01(1f - (distanceTexels - halfWidth));
        }

        private static void MaxInto(ref float r, ref float g, ref float b, float amount,
            float cr, float cg, float cb)
        {
            r = Mathf.Max(r, amount * cr);
            g = Mathf.Max(g, amount * cg);
            b = Mathf.Max(b, amount * cb);
        }

        private static Light FindKeyLight()
        {
            Light best = null;
            var lights = Object.FindObjectsByType<Light>();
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

        /// <summary>The sun's azimuth at ~34° elevation: the floor grid reads as a floor, never a silhouette, never overhead.</summary>
        private Vector3 ViewDirection()
        {
            if (keyLight == null)
            {
                return new Vector3(0.62f, 0.79f, 1f).normalized;
            }

            Vector3 toLight = -keyLight.transform.forward;
            var horizontal = new Vector3(toLight.x, 0f, toLight.z);
            if (horizontal.sqrMagnitude < 1e-4f)
            {
                horizontal = Vector3.forward;
            }

            horizontal.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, horizontal);
            side.Normalize();
            return (horizontal + (side * 0.62f) + (Vector3.up * 0.79f)).normalized;
        }

        private void KeepHidden()
        {
            Camera main = Camera.main;
            if (main != null)
            {
                main.cullingMask &= ~(1 << Layer);
            }
        }

        // ─── Ship ───────────────────────────────────────────────────────────

        private void EnsureShip(string key, ShipBlueprint bp, SpacecraftBuilder builder)
        {
            if (shipRoot != null && shipKey == key)
            {
                return;
            }

            DestroyShip();
            shipKey = key;

            var rootGo = new GameObject("Ship") { layer = Layer };
            rootGo.transform.SetParent(rig.transform, false);
            shipRoot = rootGo.transform;

            Vector3 bottom = BottomOf(bp);
            Material tankSide = builder.TankSideMaterial;
            Material tankCap = builder.TankCapMaterial;
            Material separator = builder.SeparatorMaterial;
            int count = Mathf.Min(bp.Parts.Length, SpacecraftBuilder.MaxBlueprintParts);

            for (int i = 0; i < count; i++)
            {
                BlueprintPart d = bp.Parts[i];
                if (!SpacecraftBuilder.IsPlausiblePart(d))
                {
                    continue;
                }

                PartKind kind = (PartKind)d.Kind;
                var metrics = new PartMetrics(
                    d.Radius, d.TopRadius, d.Height, d.Center, d.Bottom, d.Top,
                    d.MassKg, d.JointStrengthN, d.BreakTorqueNm,
                    d.DryMassKg, d.PropellantMassKg, d.VolumeM3,
                    kind == PartKind.FuelTank ? PropellantLoads.Get(d.LoadId) : null);

                PartCatalog.EngineTemplate engine = kind == PartKind.Engine
                    ? builder.EngineFor(d.EngineId)
                    : null;
                float share = kind == PartKind.HullRingWindow
                    ? Mathf.Clamp(d.WindowShare, PartCatalog.HullRingWindowShareMin, PartCatalog.HullRingWindowShareMax)
                    : 0f;

                PartCatalog.PartVisual visual = PartCatalog.CreateVisual(
                    kind, metrics, engine, tankSide, tankCap, separator, shipRoot,
                    withCollider: false, hullRingSealed: d.Sealed, hullRingWindowShare: share);
                if (visual == null || visual.Root == null)
                {
                    continue;
                }

                visual.Root.transform.localPosition = new Vector3(d.Px, d.Py, d.Pz) - bottom;
                Quaternion rotation = new Quaternion(d.Qx, d.Qy, d.Qz, d.Qw);
                float rotationLength = Mathf.Sqrt((rotation.x * rotation.x) + (rotation.y * rotation.y)
                    + (rotation.z * rotation.z) + (rotation.w * rotation.w));
                visual.Root.transform.localRotation = rotationLength > 1e-4f
                    ? new Quaternion(rotation.x / rotationLength, rotation.y / rotationLength,
                        rotation.z / rotationLength, rotation.w / rotationLength)
                    : Quaternion.identity;

                if (d.HasFairing && d.FairingRings != null && d.FairingRings.Length > 0)
                {
                    var fairing = visual.Root.GetComponent<ProceduralFairing>();
                    if (fairing != null)
                    {
                        var shell = new FairingShell
                        {
                            Petals = FairingShell.ClampPetals(d.FairingPetals),
                            End = (FairingEnd)Mathf.Clamp(d.FairingEnd, 0, 2),
                        };
                        for (int r = 0; r < d.FairingRings.Length; r++)
                        {
                            BlueprintRing ring = d.FairingRings[r];
                            if (ring != null && !float.IsNaN(ring.Radius) && !float.IsInfinity(ring.Radius)
                                && !float.IsNaN(ring.Y) && !float.IsInfinity(ring.Y))
                            {
                                shell.Rings.Add(new FairingRing(ring.Radius, ring.Y));
                            }
                        }

                        fairing.Shell = shell;
                        fairing.Rebuild();
                    }
                }
            }

            SetLayerRecursive(rootGo, Layer);
            DisablePhysics(rootGo);

            yaw = StartYaw;
            shipRoot.localRotation = Quaternion.Euler(0f, yaw, 0f);
            Frame(bp, bottom);

            // One field light from the camera side and one cool rim from behind:
            // the sun is the key, these keep a turned-away hull readable.
            BuildStudioLights(bp.HeightM);
            camera.Render();
        }

        private void DestroyShip()
        {
            if (shipRoot != null)
            {
                shipRoot.gameObject.SetActive(false);
                Object.Destroy(shipRoot.gameObject);
            }

            shipRoot = null;
            shipKey = null;
        }

        private void Frame(ShipBlueprint bp, Vector3 bottom)
        {
            float height = Mathf.Max(1f, bp.HeightM);
            float radius = 0.5f;
            if (bp.Parts != null)
            {
                for (int i = 0; i < bp.Parts.Length; i++)
                {
                    BlueprintPart p = bp.Parts[i];
                    if (p == null)
                    {
                        continue;
                    }

                    float dx = p.Px - bottom.x;
                    float dz = p.Pz - bottom.z;
                    float horizontal = Mathf.Sqrt((dx * dx) + (dz * dz));
                    radius = Mathf.Max(radius, horizontal + Mathf.Max(p.Radius, p.TopRadius));

                    if (p.HasFairing && p.FairingRings != null)
                    {
                        for (int r = 0; r < p.FairingRings.Length; r++)
                        {
                            BlueprintRing ring = p.FairingRings[r];
                            if (ring != null)
                            {
                                radius = Mathf.Max(radius, horizontal + ring.Radius);
                            }
                        }
                    }
                }
            }

            float centerY = height * 0.5f;
            float halfV = Mathf.Max(centerY, radius) * FrameMargin;
            float tanV = Mathf.Tan(FieldOfView * 0.5f * Mathf.Deg2Rad);
            float tanH = tanV * (Width / (float)Height);
            float distance = Mathf.Max(halfV / tanV, (radius * FrameMargin) / tanH);
            distance = Mathf.Max(distance, height * 1.15f);

            Vector3 direction = ViewDirection();
            var targetPoint = new Vector3(0f, centerY, 0f);
            Vector3 worldTarget = rig.transform.position + targetPoint;
            camera.transform.position = worldTarget + (direction * distance);
            camera.transform.LookAt(worldTarget, Vector3.up);
            camera.nearClipPlane = Mathf.Max(0.05f, distance - (halfV * 2.2f));
            camera.farClipPlane = distance + (height * 6f) + 100f;

            if (floor != null)
            {
                float size = Mathf.Max(40f, height * 7.5f);
                floor.transform.localScale = new Vector3(size / 10f, 1f, size / 10f);
                floor.transform.localPosition = new Vector3(0f, -0.02f, 0f);
            }
        }

        private readonly System.Collections.Generic.List<GameObject> studioLights =
            new System.Collections.Generic.List<GameObject>();

        private void BuildStudioLights(float height)
        {
            DestroyStudioLights();
            if (rig == null)
            {
                return;
            }

            Vector3 direction = ViewDirection();
            float distance = Mathf.Max(12f, height * 1.35f);
            Vector3 centre = new Vector3(0f, height * 0.55f, 0f);

            // Camera-side fill: keeps the visible half from falling into the black.
            PointLight("KeyFill", centre + (direction * distance * 0.85f), 2.6e7f, distance * 4f,
                new Color(1f, 0.965f, 0.92f));
            // Cool rim from behind: separates the silhouette from the void.
            PointLight("Rim", centre - (direction * distance * 0.95f) + (Vector3.up * height * 0.25f),
                1.5e7f, distance * 4f, new Color(0.62f, 0.76f, 1f));
            // Soft top light on the nose / upper stages.
            PointLight("Top", centre + (Vector3.up * height * 0.8f) + (direction * distance * 0.2f),
                7.0e6f, distance * 3f, new Color(1f, 0.93f, 0.84f));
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
            light.intensity = lumens;
            light.lightUnit = LightUnit.Lumen;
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

        private static Vector3 BottomOf(ShipBlueprint bp)
        {
            if (bp == null || bp.Parts == null || bp.Parts.Length == 0)
            {
                return Vector3.zero;
            }

            float lowest = float.MaxValue;
            float x = 0f;
            float z = 0f;
            for (int i = 0; i < bp.Parts.Length; i++)
            {
                BlueprintPart p = bp.Parts[i];
                if (p == null)
                {
                    continue;
                }

                float bottom = p.Py + p.Bottom;
                if (bottom < lowest)
                {
                    lowest = bottom;
                    x = p.Px;
                    z = p.Pz;
                }
            }

            return lowest < float.MaxValue ? new Vector3(x, lowest, z) : Vector3.zero;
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

        private static void DisablePhysics(GameObject root)
        {
            Collider[] colliders = root.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++)
            {
                // Disable, do not destroy: capsule/engine scripts still expect their
                // own colliders; the rig is 25 km from the world, so a disabled
                // collider is enough to keep the preview out of physics.
                colliders[i].enabled = false;
            }

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                renderers[i].shadowCastingMode = ShadowCastingMode.Off;
                renderers[i].receiveShadows = false;
                renderers[i].lightProbeUsage = LightProbeUsage.Off;
            }
        }
    }
}
