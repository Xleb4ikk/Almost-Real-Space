using Galilego.Core;
using UnityEngine;

namespace Galilego.Universe
{
    /// <summary>
    /// Visual clouds. Like PlanetAtmosphereView — a camera-centred
    /// dome sphere (world orientation, radius 0.5·far); the
    /// Galilego/PlanetClouds shader raymarches the ray and analytically intersects it with
    /// TWO spheres of the cloud layer (BottomAltitude/TopAltitude) in the world
    /// frame.
    ///
    /// Drawn AFTER the atmosphere (Queue "Transparent+50" in the shader) with a plain
    /// premultiplied alpha blend (Blend One OneMinusSrcAlpha) over the already
    /// composited frame — unlike the atmosphere, the cloud dome does NOT
    /// resample _ColorPyramidTexture and does not use Blend One Zero: if
    /// two such passes ran in succession, the second would read the PRE-transparent
    /// pyramid snapshot (without the first's contribution) and erase the atmosphere beneath it.
    /// A plain alpha blend over the framebuffer has no such problem and does not
    /// need to know what is drawn underneath.
    ///
    /// Noise domains (shape/detail/weather) are sampled in WORLD Cartesian
    /// coordinates relative to the planet centre — NOT in lat-long/UV. This is a
    /// deliberate choice: any latitude-longitude unwrap at radius
    /// ~1000+ km gives anisotropy at the poles and stripes stretched along the
    /// parallels. 3D tiled textures sampled directly by XYZ avoid this
    /// entirely: no seams and no poles means no such distortion anywhere
    /// on the sphere.
    /// </summary>
    [DefaultExecutionOrder(-30)]
    public sealed class PlanetCloudsView : MonoBehaviour
    {
        [Tooltip("SimulationRunner сцены.")]
        public SimulationRunner Runner;

        [Tooltip("Камера игрока (FirstPersonCamera). Пусто — Camera.main. " +
                 "Купол и проверка «тело рядом» должны смотреть в ТУ камеру, " +
                 "которая рисует кадр, а не в случайную Camera.main.")]
        public Camera PlayerCamera;

        [Tooltip("Сегментов по широте купола.")]
        [Range(4, 128)]
        public int LatitudeSegments = 24;

        [Tooltip("Сегментов по долготе купола.")]
        [Range(8, 256)]
        public int LongitudeSegments = 48;

        [Tooltip("Игнорировать глубину ближе входа в слой облаков (это всегда свой корабль). " +
                 "Включать, только если смотреть сквозь ПРОЗРАЧНЫЙ, но пишущий глубину корпус/стекло: " +
                 "иначе marchEnd обрежется ниже входа в слой и облака исчезнут целиком. " +
                 "Выключено по умолчанию: непрозрачная стена кабины должна закрывать облака, " +
                 "а не быть закрашенной ими.")]
        public bool IgnoreCockpitDepth;

        private OrbitingBody body;
        private CloudProfile profile;
        private Transform shell;
        private Material materialCache;
        private SkyEnvironment skyEnvironment;
        private StarRenderer starRenderer;

        private static readonly int EyeGainId = Shader.PropertyToID("_EyeGain");

        /// <summary>The camera the picture is drawn with (falls back to Camera.main).</summary>
        private Camera ViewCamera => PlayerCamera != null ? PlayerCamera : Camera.main;

        /// <summary>Real Earth mean radius (m). EarthClusters sizes are authored in
        /// real-Earth kilometres and scaled by body.Radius / this value, so cloud
        /// clusters keep the same proportions to the planet as on Earth.</summary>
        private const double EarthMeanRadiusMeters = 6371000d;

        private Texture3D shapeTex;
        private Texture3D detailTex;
        private Cubemap weatherTex;
        private CloudWeatherBaker dynamicWeather;
        private bool bakedDynamicWeather;
        private bool texturesBuilt;
        private bool loggedOnce;

        private int bakedShapeRes;
        private int bakedDetailRes;
        private int bakedWeatherRes;
        private int bakedSeed;
        private float bakedWeatherCellMeters;
        private float bakedClearZoneCellMeters;
        private float bakedClearZoneFraction;
        private float bakedClearZoneSoftness;
        private float bakedEarthClusterCellKm;
        private float bakedEarthDetailCellKm;
        private float bakedEarthWeatherCellKm;
        private float bakedWeatherLongitudeOffsetDegrees;
        private float bakedPlanetRadiusMeters;

        private void Start()
        {
            if (Runner == null || Runner.SystemState == null)
            {
                enabled = false;
                return;
            }

            foreach (OrbitingBody candidate in Runner.SystemState.AllBodies)
            {
                if (candidate.Name == gameObject.name)
                {
                    body = candidate;
                    break;
                }
            }

            profile = body?.Clouds;
            if (body == null || profile == null)
            {
                enabled = false;
                return;
            }

            skyEnvironment = FindAnyObjectByType<SkyEnvironment>();
            starRenderer = FindAnyObjectByType<StarRenderer>();

            Shader shader = Shader.Find("Galilego/PlanetClouds");
            if (shader == null)
            {
                Debug.LogError("[PlanetClouds] Шейдер Galilego/PlanetClouds не найден.");
                enabled = false;
                return;
            }

            materialCache = new Material(shader);

            BuildTextures();

            // Dome is top-level, like AtmosphereDome (see PlanetAtmosphereView).
            GameObject go = new GameObject("CloudsDome");
            MeshFilter filter = go.AddComponent<MeshFilter>();
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = materialCache;
            // A dense dome keeps the interpolated view direction smooth across
            // the screen (the old 24x48 tessellation made the big quads' linear
            // direction warp visible in derivative-based LODs and seams).
            filter.sharedMesh = BuildSphereMesh(1f, Mathf.Max(48, LatitudeSegments), Mathf.Max(96, LongitudeSegments));
            shell = go.transform;
            shell.gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            if (shell != null)
            {
                Destroy(shell.gameObject);
            }

            if (materialCache != null)
            {
                Destroy(materialCache);
            }

            if (shapeTex != null)
            {
                Destroy(shapeTex);
            }

            if (detailTex != null)
            {
                Destroy(detailTex);
            }

            DisposeDynamicWeather();

            if (weatherTex != null)
            {
                Destroy(weatherTex);
            }
        }

        /// <summary>Releases the dynamic weather baker (it owns the cubemap it renders into).</summary>
        private void DisposeDynamicWeather()
        {
            if (dynamicWeather == null)
            {
                return;
            }

            if (weatherTex == dynamicWeather.Cubemap)
            {
                weatherTex = null;
            }

            dynamicWeather.Dispose();
            dynamicWeather = null;
        }

        private bool EarthStyle => profile != null && profile.NoiseStyle == CloudNoiseStyle.EarthClusters;

        /// <summary>Live weather model instead of the static baked cubemap.</summary>
        private bool UseDynamicWeather => EarthStyle && profile.DynamicWeather;

        private int EffectiveWeatherResolution => UseDynamicWeather
            ? Mathf.Clamp(profile.DynamicWeatherResolution, 48, 384)
            : profile.WeatherTextureResolution;

        /// <summary>
        /// Effective world-space noise cell sizes. EarthClusters stores its sizes in
        /// real-Earth kilometres and scales them by body.Radius / 6 371 000; the
        /// legacy band preset keeps its direct metre values.
        /// </summary>
        private void ResolveNoiseCells(out float shapeCellMeters, out float weatherCellMeters, out float detailCellMeters)
        {
            if (EarthStyle)
            {
                float earthScale = Mathf.Max(0.0001f, (float)(body.Radius / EarthMeanRadiusMeters));
                shapeCellMeters = Mathf.Max(50f, profile.EarthClusterCellKm * 1000f * earthScale);
                weatherCellMeters = Mathf.Max(5000f, profile.EarthWeatherCellKm * 1000f * earthScale);
                detailCellMeters = Mathf.Max(5f, profile.EarthDetailCellKm * 1000f * earthScale);
            }
            else
            {
                shapeCellMeters = profile.ShapeCellMeters;
                weatherCellMeters = profile.WeatherCellMeters;
                detailCellMeters = profile.DetailCellMeters;
            }
        }

        private bool TexturesNeedRebuild()
        {
            return !texturesBuilt
                || bakedShapeRes != profile.ShapeTextureResolution
                || bakedDetailRes != profile.DetailTextureResolution
                || bakedWeatherRes != EffectiveWeatherResolution
                || bakedDynamicWeather != UseDynamicWeather
                || bakedWeatherCellMeters != profile.WeatherCellMeters
                || bakedClearZoneCellMeters != profile.ClearZoneCellMeters
                || bakedClearZoneFraction != profile.ClearZoneFraction
                || bakedClearZoneSoftness != profile.ClearZoneSoftness
                || bakedEarthClusterCellKm != profile.EarthClusterCellKm
                || bakedEarthDetailCellKm != profile.EarthDetailCellKm
                || bakedEarthWeatherCellKm != profile.EarthWeatherCellKm
                || bakedWeatherLongitudeOffsetDegrees != profile.WeatherLongitudeOffsetDegrees
                || bakedPlanetRadiusMeters != (float)body.Radius
                || bakedSeed != profile.NoiseSeed;
        }

        private void BuildTextures()
        {
            texturesBuilt = false;

            if (shapeTex != null) { Destroy(shapeTex); shapeTex = null; }
            if (detailTex != null) { Destroy(detailTex); detailTex = null; }
            DisposeDynamicWeather();
            if (weatherTex != null) { Destroy(weatherTex); weatherTex = null; }

            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();

            ResolveNoiseCells(out float effectiveShapeCell, out float effectiveWeatherCell, out float effectiveDetailCell);
            shapeTex = CloudNoiseBaker.BuildShapeTexture(profile.ShapeTextureResolution, profile.NoiseSeed);
            detailTex = CloudNoiseBaker.BuildDetailTexture(profile.DetailTextureResolution, profile.NoiseSeed);
            if (UseDynamicWeather)
            {
                dynamicWeather = new CloudWeatherBaker(body, profile, profile.DynamicWeatherResolution);
                ComputeWeatherDrivers(out double firstTime, out double firstWindAngle, out Vector3 firstSunBody);
                dynamicWeather.BakeNow(firstTime, firstWindAngle, firstSunBody);
                weatherTex = dynamicWeather.Cubemap;
            }
            else if (EarthStyle)
            {
                weatherTex = CloudNoiseBaker.BuildEarthWeatherCubemap(
                    profile.WeatherTextureResolution,
                    effectiveWeatherCell,
                    body.Radius,
                    profile.NoiseSeed,
                    profile.WeatherLongitudeOffsetDegrees);
            }
            else
            {
                weatherTex = CloudNoiseBaker.BuildWeatherCubemap(
                    profile.WeatherTextureResolution,
                    profile.WeatherCellMeters,
                    profile.ClearZoneCellMeters,
                    profile.ClearZoneFraction,
                    profile.ClearZoneSoftness,
                    body.Radius,
                    profile.NoiseSeed);
            }

            watch.Stop();

            bakedShapeRes = profile.ShapeTextureResolution;
            bakedDetailRes = profile.DetailTextureResolution;
            bakedWeatherRes = EffectiveWeatherResolution;
            bakedDynamicWeather = UseDynamicWeather;
            bakedWeatherCellMeters = profile.WeatherCellMeters;
            bakedClearZoneCellMeters = profile.ClearZoneCellMeters;
            bakedClearZoneFraction = profile.ClearZoneFraction;
            bakedClearZoneSoftness = profile.ClearZoneSoftness;
            bakedEarthClusterCellKm = profile.EarthClusterCellKm;
            bakedEarthDetailCellKm = profile.EarthDetailCellKm;
            bakedEarthWeatherCellKm = profile.EarthWeatherCellKm;
            bakedWeatherLongitudeOffsetDegrees = profile.WeatherLongitudeOffsetDegrees;
            bakedPlanetRadiusMeters = (float)body.Radius;
            bakedSeed = profile.NoiseSeed;
            texturesBuilt = true;

            float earthScale = (float)(body.Radius / EarthMeanRadiusMeters);
            Debug.Log(string.Format(
                "[PlanetClouds] Шум напечен за {0} мс (shape={1}³, detail={2}³, weather={3}², seed={4}, " +
                "style={5}, earthScale={6:F4}, cells: cluster={7:F0} м, weather={8:F0} м, detail={9:F0} м)",
                watch.ElapsedMilliseconds, bakedShapeRes, bakedDetailRes, bakedWeatherRes, bakedSeed,
                profile.NoiseStyle, earthScale, effectiveShapeCell, effectiveWeatherCell, effectiveDetailCell));
        }

        /// <summary>
        /// Inputs of the weather model: simulation time, the rigid wind angle applied to the
        /// whole cloud field (same formula as LateUpdate), and the direction from this body to
        /// its star in the shader body frame (gives the season and the diurnal convection).
        /// </summary>
        private void ComputeWeatherDrivers(out double time, out double windAngleRad, out Vector3 sunDirBody)
        {
            time = Runner.TimeSeconds;

            float windSpeedMps = profile.WindVelocityMps.magnitude;
            double cloudMidRadius = System.Math.Max(1.0, body.Radius + (0.5 * (profile.BottomAltitudeMeters + profile.TopAltitudeMeters)));
            windAngleRad = ((windSpeedMps * time) / cloudMidRadius) % (2.0 * System.Math.PI);
            if (windAngleRad < 0.0)
            {
                windAngleRad += 2.0 * System.Math.PI;
            }

            sunDirBody = Vector3.right;
            if (Runner.SystemState != null && Runner.SystemState.Root != null)
            {
                body.EvaluateWorldState(time, out Vector3d bodyPos, out _);
                Runner.SystemState.Root.EvaluateWorldState(time, out Vector3d starPos, out _);
                Vector3d toStar = starPos - bodyPos;
                double mag = toStar.Magnitude;
                if (mag > 0d)
                {
                    Vector3 sunWorld = AstroFrame.ToSimulation(toStar / mag);
                    Quaternion bodyOnly = FloatingOrigin.RenderRotation(body.GetVisualOrientation(time));
                    sunDirBody = Quaternion.Inverse(bodyOnly) * sunWorld;
                }
            }
        }

        /// <summary>
        /// Weather right now above a point of the planet (direction from the body centre, world space):
        /// precipitation potential, cloud-level wind and the raw cloud potential. coverRank is the
        /// equalised cover: the shader draws cloud where coverRank > 1 - 1.12 * Coverage.
        /// For rain, wind, sound and similar systems. False while the dynamic weather is off.
        /// </summary>
        public bool TrySampleWeather(Vector3 worldDirection, out CloudWeatherSample sample, out float coverRank)
        {
            sample = default(CloudWeatherSample);
            coverRank = 0f;
            if (dynamicWeather == null || body == null || Runner == null || worldDirection.sqrMagnitude < 1e-12f)
            {
                return false;
            }

            Quaternion bodyOnly = FloatingOrigin.RenderRotation(body.GetVisualOrientation(Runner.TimeSeconds));
            return dynamicWeather.TrySample(Quaternion.Inverse(bodyOnly) * worldDirection.normalized, out sample, out coverRank);
        }

        private void LateUpdate()
        {
            Shader.SetGlobalFloat("_CldCloudActive", 0f);
            Shader.SetGlobalFloat("_CldShadowStrength", 0f);
            // The switch is a global: push it before any early return so flipping it
            // in the inspector takes effect immediately.
            Shader.SetGlobalFloat("_CldIgnoreCockpitDepth", IgnoreCockpitDepth ? 1f : 0f);

            if (Runner == null || Runner.SystemState == null || Runner.SystemState.Root == null
                || body == null || profile == null || shell == null)
            {
                return;
            }

            bool active = profile.VisualEnabled
                && profile.TopAltitudeMeters > profile.BottomAltitudeMeters
                && (Runner.CameraBody == body || IsCloudBodyRelevant(ViewCamera))
                && !UnderwaterEffect.CameraIsUnderwater;
            if (shell.gameObject.activeSelf != active)
            {
                shell.gameObject.SetActive(active);

                // Same reasoning as PlanetAtmosphere: name the condition that closed
                // the dome, so a cockpit report can be diagnosed from the console.
                Debug.Log(string.Format(
                    "[PlanetClouds] {0}: dominant={1}, body={2}, relevant={3}, underwater={4}, carried={5}, seated={6}, mode={7}",
                    active ? "ON" : "OFF",
                    Runner.DominantBody != null ? Runner.DominantBody.Name : "null",
                    body != null ? body.Name : "null",
                    IsCloudBodyRelevant(ViewCamera),
                    UnderwaterEffect.CameraIsUnderwater,
                    Runner.PlayerCarried, Runner.PlayerSeated, Runner.PlayerMode));
            }

            if (!active)
            {
                return;
            }

            Shader.SetGlobalFloat("_CldCloudActive", 1f);
            Shader.SetGlobalFloat("_CldShadowStrength", Mathf.Clamp01(profile.CloudShadowStrength));

            if (TexturesNeedRebuild())
            {
                BuildTextures();
            }

            Camera camera = ViewCamera;
            if (camera == null)
            {
                return;
            }

            // Same approach as AtmosphereDome: the dome is ONLY a screen-covering
            // proxy, the shader marches the ray analytically against the cloud
            // spheres, so it does not have to reach the planet. The radius is a
            // fixed depth-safe distance instead of a fraction of far — see
            // SkyDomeLayout for why (domes near 0.5·far lost fragments at altitude).
            // This view must NOT touch camera.farClipPlane: FirstPersonCamera owns
            // near/far (it sets them every frame from the horizon), and a LateUpdate
            // that inflated far here fought it — the sun billboard sits at 0.9·far,
            // so the star jumped millions of metres between frames.
            float domeRadius = SkyDomeLayout.Radius(camera);
            Vector3 cameraPosition = camera.transform.position;
            shell.position = cameraPosition;
            shell.rotation = Quaternion.identity;
            shell.localScale = new Vector3(domeRadius, domeRadius, domeRadius);

            body.EvaluateWorldState(Runner.TimeSeconds, out Vector3d bodyPos, out _);
            Vector3 bodyRenderPosition = FloatingOrigin.ToRender(bodyPos);

            Vector3 sunDirWorld = Vector3.up;
            if (Runner.SystemState.Root != null && Runner.Ship != null)
            {
                Runner.SystemState.Root.EvaluateWorldState(Runner.TimeSeconds, out Vector3d starPos, out _);
                Vector3d toStar = starPos - Runner.PlayerPosition;
                double mag = toStar.Magnitude;
                if (mag > 0d)
                {
                    sunDirWorld = AstroFrame.ToSimulation(toStar / mag);
                }
            }

            ResolveNoiseCells(out float shapeCellMeters, out float weatherCellMeters, out float detailCellMeters);
            float shapeFreq = 1f / Mathf.Max(1f, shapeCellMeters);
            float detailFreq = 1f / Mathf.Max(1f, detailCellMeters);

            double planetRadius = body.Radius;
            double bottomRadius = planetRadius + profile.BottomAltitudeMeters;
            double topRadius = planetRadius + profile.TopAltitudeMeters;

            Vector3d starLinear = SkyEnvironment.PhotosphereLinear;
            Vector3 cloudSunColor = new Vector3((float)starLinear.X, (float)starLinear.Y, (float)starLinear.Z);
            bool foreignBody = Runner.CameraBody != body;
            if (skyEnvironment != null && !foreignBody)
            {
                Vector3 transmittance = skyEnvironment.Transmittance;
                float directVisibility = Mathf.Clamp01(skyEnvironment.DayFactor * skyEnvironment.SunOcclusion);
                cloudSunColor = new Vector3(
                    cloudSunColor.x * transmittance.x * directVisibility,
                    cloudSunColor.y * transmittance.y * directVisibility,
                    cloudSunColor.z * transmittance.z * directVisibility);
            }
            // A cloud deck seen from ANOTHER body is lit by direct sunlight only. The
            // observer's sky — its night, its extinction, its ambient — has nothing to do
            // with that planet; using it turned Terra's clouds black from Artemis at night
            // and dimmed them by an atmosphere they never sat under.
            Vector4 skyAmbientVector = foreignBody
                ? Vector4.zero
                : Shader.GetGlobalVector("_SkyAmbientColor");
            float terrainRadianceScale = Shader.GetGlobalFloat("_TerrainRadianceScale");
            if (!(terrainRadianceScale > 0f))
            {
                terrainRadianceScale = 1f;
            }

            Vector3 cloudSkyAmbient;
            if (EarthStyle)
            {
                // Same hemispherical ambient the ground gets (albedo·ndl·TerrainRadianceScale):
                // _SkyAmbientColor is only the tint, _SkyAmbient is the magnitude.
                float ambientScale = foreignBody ? 0f : Mathf.Max(0f, Shader.GetGlobalFloat("_SkyAmbient")) * terrainRadianceScale;
                cloudSkyAmbient = new Vector3(
                    skyAmbientVector.x * ambientScale,
                    skyAmbientVector.y * ambientScale,
                    skyAmbientVector.z * ambientScale);
            }
            else
            {
                cloudSkyAmbient = new Vector3(skyAmbientVector.x, skyAmbientVector.y, skyAmbientVector.z);
            }

            // The deck is lit by the STAR at THIS body, seen through the OBSERVER's
            // pupil: the same two factors the atmosphere and the ground use. _CldSunColor
            // above carries the photosphere colour and the air's transmittance, but no
            // flux — so a distant planet's clouds kept Terra's brightness while its
            // ground followed L/d^2 (~5x too bright at 4.1 AU). The body owns the flux,
            // the eye owns the adaptation. Only the emitted radiance is scaled: the
            // shader multiplies _CldIntensity into the lit term, never into extinction.
            double bodyStarLight = starRenderer != null
                ? starRenderer.StarLightAt(body, Runner.TimeSeconds)
                : 1d;
            float eyeGain = Shader.GetGlobalFloat(EyeGainId);
            if (!(eyeGain > 0f))
            {
                // SkyEnvironment has not written the global yet (first frame).
                eyeGain = 1f;
            }

            float cloudIntensity = (float)(profile.Intensity * bodyStarLight * eyeGain);

            // World size of one texture texel. Do NOT clamp the denominator to 1:
            // shapeFreq * resolution is ~0.007 (texel ~134 m), and clamping it
            // produced "texel = 1 m", forcing every lookup to the top mip (an
            // almost flat average) — the reason clouds rendered as smooth slabs.
            float shapeTexelWorldSize = 1f / Mathf.Max(1e-6f, shapeFreq * Mathf.Max(1, bakedShapeRes));
            float detailTexelWorldSize = 1f / Mathf.Max(1e-6f, detailFreq * Mathf.Max(1, bakedDetailRes));
            // Cubemap face spans 90°; EarthClusters weather is a hemispheric-scale
            // pattern, so use the true angular texel size at the cloud layer.
            float weatherTexelWorldSize = EarthStyle
                ? (float)((System.Math.PI * 0.5 * bottomRadius) / Mathf.Max(1f, bakedWeatherRes))
                : (float)(2.0 * System.Math.PI * planetRadius) / Mathf.Max(1f, bakedWeatherRes);

            float smallFreq = 1f / Mathf.Max(1f, profile.SmallCloudCellMeters);
            float mediumFreq = 1f / Mathf.Max(1f, profile.MediumCloudCellMeters);
            float largeFreq = 1f / Mathf.Max(1f, profile.LargeCloudCellMeters);
            float legacyDetailFreq = 1f / Mathf.Max(1f, profile.DetailCellMeters);

            // Wind drifts the WHOLE cloud field (weather cover, clump, 3D shape and
            // detail) rigidly around the body's spin axis. Advecting only the 3D noise
            // through a stationary weather cubemap made puffs stream across the sky and
            // vanish at the same fixed weather-contour line; a rigid zonal rotation keeps
            // every layer in step and wraps seamlessly (no tile-period pop at warp).
            // Cloud middle radius gives the same world-space drift speed as the profile's
            // wind vector for the cloud layer.
            float windSpeedMps = profile.WindVelocityMps.magnitude;
            double cloudMidRadius = System.Math.Max(1.0, 0.5 * (bottomRadius + topRadius));
            double windAngleRad = ((windSpeedMps * Runner.TimeSeconds) / cloudMidRadius) % (2.0 * System.Math.PI);
            if (windAngleRad < 0.0)
            {
                windAngleRad += 2.0 * System.Math.PI;
            }

            Quaternion windRotation = Quaternion.AngleAxis((float)(windAngleRad * Mathf.Rad2Deg), Vector3.up);

            // Live weather: the model decides which fronts, cyclones and clear belts exist right now;
            // the baker re-renders them into the weather cubemap on a worker thread.
            if (dynamicWeather != null)
            {
                dynamicWeather.Configure(body, profile);
                ComputeWeatherDrivers(out double weatherTime, out _, out Vector3 weatherSunBody);
                dynamicWeather.Tick(weatherTime, windAngleRad, weatherSunBody);
            }
            Quaternion bodyRotation = FloatingOrigin.RenderRotation(body.GetVisualOrientation(Runner.TimeSeconds)) * windRotation;
            Matrix4x4 worldToBody = Matrix4x4.Rotate(Quaternion.Inverse(bodyRotation));

            // Local cloud evolution: continuous, directional wind shear instead of
            // an in-place morph. The whole field already drifts rigidly with the
            // wind through _CldWorldToBody; inside that advected frame the finer
            // shape octave and the detail layer drift slightly faster around the
            // same spin axis, and the top of the layer leads its base. Angles are
            // computed in double and wrapped mod 2pi, so time warp stays
            // continuous and float error never accumulates.
            double shape2SlipAngle = WrapAngleRad(
                (profile.ShapeSlipSpeedMps * Runner.TimeSeconds) / cloudMidRadius);
            double detailSlipAngle = WrapAngleRad(
                (profile.DetailSlipSpeedMps * Runner.TimeSeconds) / cloudMidRadius);
            // A layer that leads the base by +angle in world space is sampled by
            // rotating the base-frame point by -angle around +Y.
            Shader.SetGlobalVector("_CldShape2Rot", new Vector4(
                (float)System.Math.Cos(-shape2SlipAngle),
                (float)System.Math.Sin(-shape2SlipAngle), 0f, 0f));
            Shader.SetGlobalVector("_CldDetailRot", new Vector4(
                (float)System.Math.Cos(-detailSlipAngle),
                (float)System.Math.Sin(-detailSlipAngle), 0f, 0f));
            // Vertical shear relaxes to a steady lean (top displaced downwind by
            // shearSpeed * settleTime) instead of growing without bound: a steady
            // cloud field is already sheared, and an unbounded offset would smear
            // the 3D noise into vertical streaks after enough model time. Monotone
            // (no oscillation), continuous through time warp, bounded in float.
            const double ShearSettleSeconds = 600d;
            double shearProgress = Runner.TimeSeconds > 0d
                ? 1d - System.Math.Exp(-Runner.TimeSeconds / ShearSettleSeconds)
                : 0d;
            Shader.SetGlobalFloat("_CldShapeShearMeters",
                (float)(profile.VerticalShearMps * ShearSettleSeconds * shearProgress));
            Shader.SetGlobalFloat("_CldEvolutionStrength", Mathf.Max(0f, profile.EvolutionStrength));

            // Analytic angular size of one pixel (radians). Lives in the shader
            // instead of fwidth(rd): the dome is a coarse sphere mesh, so
            // screen-space derivatives jump at triangle edges and feed visible
            // seams into the texture LOD selection.
            float pixelAngle = 2f * Mathf.Tan(0.5f * camera.fieldOfView * Mathf.Deg2Rad)
                / Mathf.Max(1f, camera.pixelHeight);
            Shader.SetGlobalFloat("_CldPixelAngle", pixelAngle);

            Shader.SetGlobalVector("_CldCameraWS", cameraPosition);
            Shader.SetGlobalVector("_CldCameraForwardWS", camera.transform.forward);
            Shader.SetGlobalVector("_CldBodyCenterWS", bodyRenderPosition);
            Shader.SetGlobalVector("_CldSunDirWS", sunDirWorld);
            Shader.SetGlobalVector("_CldSunColor", cloudSunColor);
            Shader.SetGlobalVector("_CldSkyAmbient", cloudSkyAmbient);
            Shader.SetGlobalFloat("_CldPlanetRadius", (float)planetRadius);
            Shader.SetGlobalFloat("_CldBottomRadius", (float)bottomRadius);
            Shader.SetGlobalFloat("_CldTopRadius", (float)topRadius);

            Shader.SetGlobalMatrix("_CldWorldToBody", worldToBody);
            // Wind is folded into _CldWorldToBody (rigid zonal rotation); keep the
            // translation offsets zero so every cloud layer drifts together.
            Shader.SetGlobalVector("_CldWindOffset", Vector3.zero);
            Shader.SetGlobalVector("_CldSmallWindOffset", Vector3.zero);
            Shader.SetGlobalVector("_CldLargeWindOffset", Vector3.zero);
            Shader.SetGlobalVector("_CldDetailWindOffset", Vector3.zero);

            Shader.SetGlobalFloat("_CldShapeFreq", shapeFreq);
            Shader.SetGlobalFloat("_CldDetailFreq", EarthStyle ? detailFreq : legacyDetailFreq);
            Shader.SetGlobalFloat("_CldSmallShapeFreq", smallFreq);
            Shader.SetGlobalFloat("_CldMediumShapeFreq", mediumFreq);
            Shader.SetGlobalFloat("_CldLargeShapeFreq", largeFreq);
            Shader.SetGlobalFloat("_CldShapeTexelWorldSize", shapeTexelWorldSize);
            Shader.SetGlobalFloat("_CldDetailTexelWorldSize", detailTexelWorldSize);
            Shader.SetGlobalFloat("_CldWeatherTexelWorldSize", weatherTexelWorldSize);
            Shader.SetGlobalFloat("_CldSizeVariation", profile.SizeVariation);
            Shader.SetGlobalFloat("_CldNoiseStyle", (float)profile.NoiseStyle);
            Shader.SetGlobalFloat("_CldShapeWarp", Mathf.Max(0f, profile.ShapeWarpMeters));
            Shader.SetGlobalFloat("_CldRadianceScale", EarthStyle ? terrainRadianceScale : 1f);

            Shader.SetGlobalFloat("_CldCoverage", profile.Coverage);
            Shader.SetGlobalFloat("_CldClusterStrength", Mathf.Clamp01(profile.ClusterStrength));
            Shader.SetGlobalFloat("_CldDetailErosion", profile.DetailErosion);
            Shader.SetGlobalFloat("_CldBottomFeather", profile.BottomFeather);
            Shader.SetGlobalFloat("_CldTopFeather", profile.TopFeather);

            Shader.SetGlobalFloat("_CldExtinction", Mathf.Max(0f, profile.Extinction));
            Shader.SetGlobalFloat("_CldScatterAlbedo", Mathf.Clamp01(profile.ScatterAlbedo));
            Shader.SetGlobalFloat("_CldPhaseG", Mathf.Clamp(profile.PhaseAnisotropy, 0f, 0.95f));
             Shader.SetGlobalFloat("_CldPowderStrength", Mathf.Max(0f, profile.PowderStrength));
             Shader.SetGlobalFloat("_CldMultipleScattering", Mathf.Clamp01(profile.MultipleScattering));
             Shader.SetGlobalFloat("_CldIntensity", Mathf.Max(0f, cloudIntensity));
            Shader.SetGlobalColor("_CldAmbientTint", profile.AmbientTint);

            Shader.SetGlobalFloat("_CldStepCount", Mathf.Clamp(profile.StepCount, 8, 128));
            Shader.SetGlobalFloat("_CldLightSteps", Mathf.Clamp(profile.LightSteps, 2, 8));
            Shader.SetGlobalFloat("_CldEarlyExitT", Mathf.Clamp(profile.EarlyExitTransmittance, 0.001f, 0.1f));
            Shader.SetGlobalFloat("_CldDebugMode", (float)(int)profile.DebugMode);

            if (shapeTex != null) Shader.SetGlobalTexture("_CldShapeTex", shapeTex);
            if (detailTex != null) Shader.SetGlobalTexture("_CldDetailTex", detailTex);
            if (weatherTex != null) Shader.SetGlobalTexture("_CldWeatherTex", weatherTex);
            Shader.SetGlobalFloat("_CldEarthMaskReady", 0f);

            if (!loggedOnce)
            {
                loggedOnce = true;
                float logEarthScale = (float)(body.Radius / EarthMeanRadiusMeters);
                Debug.Log(string.Format(
                    "[PlanetClouds] active=True, domeR={0:E2}, planetR={1}, bottomR={2}, topR={3}, " +
                    "style={4}, earthScale={5:F4} (R={1} / 6371000), cells: cluster={6:F0}m, weather={7:F0}m, detail={8:F0}m, " +
                    "cover={9:F2}, Intensity={10} (star={11:F4}, pupil={12:F2}, eff={13:F3}), dominant={14}",
                    domeRadius, planetRadius, bottomRadius, topRadius, profile.NoiseStyle, logEarthScale,
                    shapeCellMeters, weatherCellMeters, detailCellMeters, profile.Coverage,
                    profile.Intensity, bodyStarLight, eyeGain, cloudIntensity,
                    Runner.DominantBody != null ? Runner.DominantBody.Name : "null"));
            }
        }

        private static double WrapAngleRad(double value)
        {
            double wrapped = value % (2.0 * System.Math.PI);
            return wrapped < 0.0 ? wrapped + (2.0 * System.Math.PI) : wrapped;
        }

        private bool IsCloudBodyRelevant(Camera camera)
        {
            if (camera == null)
            {
                return false;
            }

            body.EvaluateWorldState(Runner.TimeSeconds, out Vector3d bodyPosition, out _);
            Vector3 renderPosition = FloatingOrigin.ToRender(bodyPosition);
            double distance = (camera.transform.position - renderPosition).magnitude;
            double limit = System.Math.Max(
                body.Radius * 1000d,
                body.SphereOfInfluenceRadius * 4d);
            return distance <= limit;
        }

        private static Mesh BuildSphereMesh(float radius, int latSegments, int lonSegments)
        {
            int latVerts = latSegments + 1;
            int lonVerts = lonSegments + 1;
            var vertices = new Vector3[latVerts * lonVerts];
            var normals = new Vector3[latVerts * lonVerts];
            var uv = new Vector2[latVerts * lonVerts];
            for (int lat = 0; lat <= latSegments; lat++)
            {
                double theta = System.Math.PI * lat / latSegments;
                double sinTheta = System.Math.Sin(theta);
                double cosTheta = System.Math.Cos(theta);
                for (int lon = 0; lon <= lonSegments; lon++)
                {
                    double phi = 2d * System.Math.PI * lon / lonSegments;
                    var dir = new Vector3(
                        (float)(sinTheta * System.Math.Cos(phi)),
                        (float)cosTheta,
                        (float)(sinTheta * System.Math.Sin(phi)));
                    int index = (lat * lonVerts) + lon;
                    vertices[index] = dir * radius;
                    normals[index] = dir;
                    uv[index] = new Vector2((float)lon / lonSegments, (float)lat / latSegments);
                }
            }

            var triangles = new int[latSegments * lonSegments * 6];
            int t = 0;
            for (int lat = 0; lat < latSegments; lat++)
            {
                for (int lon = 0; lon < lonSegments; lon++)
                {
                    int a = (lat * lonVerts) + lon;
                    int b = a + 1;
                    int c = a + lonVerts;
                    int d = c + 1;
                    triangles[t++] = a;
                    triangles[t++] = c;
                    triangles[t++] = b;
                    triangles[t++] = b;
                    triangles[t++] = c;
                    triangles[t++] = d;
                }
            }

            Mesh mesh = new Mesh();
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uv;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
