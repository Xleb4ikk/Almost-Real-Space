Shader "Galilego/PlanetClouds"
{
    // Planet volumetric clouds: camera-centred dome (PlanetCloudsView), analytic
    // ray intersection with the cloud-layer shell, density raymarch in WORLD
    // Cartesian coordinates relative to the planet centre (no lat-long/UV).
    //
    // Two styles share this pass:
    //  * EarthClusters (_CldNoiseStyle > 0.5): Earth-like weather systems (baked
    //    Earth weather cubemap: cover, vertical development, clump field, type),
    //    real 3D Perlin-Worley cloud columns and Worley billow/detail erosion.
    //    Sizes are authored in real-Earth km and scaled by the body radius; the
    //    clump field splits each synoptic system into clusters and clear lanes.
    //  * LegacyBands (_CldNoiseStyle < 0.5): the original three-band shape field.
    //
    // Lighting: extinction + multi-octave (multiple-scattering) sun optical depth,
    // Henyey-Greenstein phase with forward silver lining, powder edge term, sky
    // ambient and a small multiple-scattering fill. Premultiplied alpha blend
    // over terrain/atmosphere (Queue Transparent+50).
    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+50" }

        Pass
        {
            Name "PlanetCloudsForward"
            Tags { "LightMode" = "ForwardOnly" }

            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Back

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
            #include "GalilegoCloudField.hlsl"

            float3 _CldCameraWS;
            float3 _CldCameraForwardWS;
            float3 _CldSunColor;

            // LegacyBands band offsets/frequencies (EarthClusters uses the shared
            // _CldWindOffset/_CldDetailWindOffset/_CldShapeFreq/_CldDetailFreq).
            float3 _CldSmallWindOffset;
            float3 _CldLargeWindOffset;
            float _CldSmallShapeFreq;
            float _CldMediumShapeFreq;
            float _CldLargeShapeFreq;

            // Optics / lighting.
            float _CldScatterAlbedo;
            float _CldPhaseG;
            float _CldPowderStrength;
            float _CldMultipleScattering;
            float _CldIntensity;
            float _CldRadianceScale;
            float4 _CldAmbientTint;

            // Raymarch / debug.
            float _CldStepCount;
            float _CldLightSteps;
            float _CldEarlyExitT;
            float _CldDebugMode;
            float _CldIgnoreCockpitDepth;
            float _CldPixelAngle;

            #define CLD_PI 3.14159265358979
            #define CLD_NEAR_OCCLUDER_M 1000.0

            struct Attributes
            {
                float3 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 dir        : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.dir = input.positionOS; // unit-radius dome, centre = camera
                return output;
            }

            float CloudRemap(float x, float a, float b, float c, float d)
            {
                return c + (((x - a) / max(1e-5, b - a)) * (d - c));
            }

            float HenyeyGreenstein(float cosTheta, float g)
            {
                g = clamp(g, 0.0, 0.92);
                float g2 = g * g;
                return (1.0 - g2) / pow(max(1e-4, 1.0 + g2 - (2.0 * g * cosTheta)), 1.5);
            }

            // =================================================================
            // LegacyBands (kept for AlienClouds_Legacy)
            // =================================================================

            float4 SampleLegacyWeather(float3 posRel, float weatherLod)
            {
                float3 bodyPos = mul(_CldWorldToBody, float4(posRel, 1.0)).xyz;
                float3 direction = normalize(bodyPos);
                float4 weather = SAMPLE_TEXTURECUBE_LOD(
                    _CldWeatherTex, sampler_CldWeatherTex, direction, weatherLod);
                float coverage = saturate(weather.r * _CldCoverage * 2.0);
                return float4(coverage, weather.g, weather.b, weather.a);
            }

            float MakeLegacyDensity(float shape, float coverage, float heightGradient)
            {
                float normalizedShape = saturate((shape - 0.1) / 0.6);
                float safeCoverage = max(0.001, coverage);
                float threshold = 1.0 - safeCoverage;
                float density = saturate((normalizedShape - threshold) / safeCoverage);
                return density * safeCoverage * heightGradient;
            }

            float SampleLegacyDensity(float3 posRel, float lod, float weatherLod)
            {
                float r = length(posRel);
                float heightFrac = saturate((r - _CldBottomRadius) / max(1.0, _CldTopRadius - _CldBottomRadius));
                float bottomFeather = smoothstep(0.0, max(0.001, _CldBottomFeather), heightFrac);
                float topFeather = 1.0 - smoothstep(1.0 - max(0.001, _CldTopFeather), 1.0, heightFrac);
                float heightGradient = bottomFeather * topFeather;
                if (heightGradient <= 0.0)
                {
                    return 0.0;
                }

                float4 weather = SampleLegacyWeather(posRel, weatherLod);
                if (weather.x <= 0.001)
                {
                    return 0.0;
                }

                float clearFactor = saturate(1.0 - weather.z);
                float3 bodyPos = mul(_CldWorldToBody, float4(posRel, 1.0)).xyz;
                float3 warp = (weather.rgb - 0.5) * _CldShapeWarp;
                float3 samplePos = bodyPos + warp;

                float4 smallSample = SAMPLE_TEXTURE3D_LOD(
                    _CldShapeTex, sampler_CldShapeTex,
                    (samplePos + _CldSmallWindOffset) * _CldSmallShapeFreq, lod);
                float4 mediumSample = SAMPLE_TEXTURE3D_LOD(
                    _CldShapeTex, sampler_CldShapeTex,
                    (samplePos + _CldWindOffset) * _CldMediumShapeFreq, lod);
                float4 largeSample = SAMPLE_TEXTURE3D_LOD(
                    _CldShapeTex, sampler_CldShapeTex,
                    (samplePos + _CldLargeWindOffset) * _CldLargeShapeFreq, lod);

                float sizeT = saturate(0.5 + ((weather.y - 0.5) * (1.0 + (_CldSizeVariation * 2.0))));
                float smallWeight = 1.0 - smoothstep(0.18, 0.42, sizeT);
                float mediumWeight = smoothstep(0.18, 0.42, sizeT) *
                    (1.0 - smoothstep(0.62, 0.86, sizeT));
                float largeWeight = smoothstep(0.68, 0.92, sizeT);

                float smallDensity = MakeLegacyDensity(smallSample.g, weather.x, heightGradient);
                float mediumDensity = MakeLegacyDensity(mediumSample.r, weather.x, heightGradient);
                float largeDensity = MakeLegacyDensity(largeSample.b, weather.x * (0.85 + weather.w * 0.2), heightGradient);
                float density = max(smallDensity * smallWeight, max(mediumDensity * mediumWeight, largeDensity * largeWeight));
                if (density <= 0.0)
                {
                    return 0.0;
                }

                float3 detailSample = SAMPLE_TEXTURE3D_LOD(
                    _CldDetailTex, sampler_CldDetailTex,
                    (samplePos + _CldDetailWindOffset) * _CldDetailFreq, lod).rgb;
                float detailFbm = dot(detailSample, float3(0.55, 0.3, 0.15));
                float legacyErodeWeight = lerp(0.15, 1.0, 1.0 - heightGradient) * _CldDetailErosion;
                return saturate(CloudRemap(density, legacyErodeWeight * detailFbm, 1.0, 0.0, 1.0)) * clearFactor;
            }

            float LegacyLightMarch(float3 posRel, float3 sunDir, float baseStep, float lod, float weatherLod)
            {
                float totalDensity = 0.0;
                float stepSize = max(1.0, baseStep);
                float t = stepSize * 0.5;
                int steps = clamp((int)_CldLightSteps, 2, 8);

                for (int i = 0; i < 8; i++)
                {
                    if (i >= steps)
                    {
                        break;
                    }

                    float3 p = posRel + (sunDir * t);
                    totalDensity += SampleLegacyDensity(p, lod + 1.0, weatherLod) * stepSize;
                    t += stepSize;
                    stepSize *= 1.7;
                }

                return totalDensity;
            }

            // =================================================================
            // EarthClusters lighting
            // =================================================================

            float EarthLightOpticalDepth(float3 posRel, float3 sunDir, CldEarthWeather w,
                float pixelWorld, float baseStep, float aboveLayer)
            {
                float opticalDepth = 0.0;
                // Start with short steps inside the lit cloud skin (~30-60 m):
                // under a low sun a 500 m first step sampled deep shadow and killed
                // the whole sunlit top. Steps double each iteration so five samples
                // still cover the full cloud depth for the dark base.
                float stepSize = max(8.0, baseStep);
                float t = stepSize * 0.5;
                int steps = clamp((int)_CldLightSteps, 2, 8);
                float sigmaExt = max(1e-5, _CldExtinction);
                // Sunlight reaches cloud tops through many scattering events, not
                // one straight Beer-Lambert pass: the single-scatter shadow ray
                // uses an effective extinction reduced by multiple scattering.
                float sunExtinctionScale = lerp(1.0, 0.92, saturate(_CldMultipleScattering));
                float shapeTexel = max(1.0, _CldShapeTexelWorldSize);

                for (int i = 0; i < 8; i++)
                {
                    if (i >= steps)
                    {
                        break;
                    }

                    float3 p = posRel + (sunDir * t);
                    float r = length(p);
                    float h = (r - _CldBottomRadius) / max(1.0, _CldTopRadius - _CldBottomRadius);
                    if (h <= 0.0 || h >= 1.0)
                    {
                        break;
                    }

                    // Band-limit the shadow density to the light sample spacing
                    // (and the pixel footprint). Sampling the 20-500 m detail
                    // octaves with 50-900 m light steps aliased the sun ray into
                    // the fine stripes / hatching that ran along the sun direction.
                    float foot = max(stepSize * 0.85, max(pixelWorld, 8.0));
                    float shapeLod = clamp(log2(max(foot / shapeTexel, 1.0)), 0.0, 5.0) + 0.35;
                    // The far-LOD blur follows the VIEW pixel footprint, not the
                    // light step: at ground level the outer light steps are
                    // intentionally band-limited to their spacing, and that must
                    // stay the detailed field.
                    float viewBlurLod = log2(max(max(pixelWorld, 1.0) / shapeTexel, 1e-4));
                    // Shadow density is shape-only (no billow detail): marching
                    // the 100-500 m Worley field with 50-900 m light steps aliased
                    // the sunlight into stripes/hatching along the sun direction.
                    // Billow shading is applied analytically at the view sample.
                    float d = CldEarthDensityWithWeather(p, w, shapeLod, 0.0, false,
                        CldEarthShapeBlur(viewBlurLod, aboveLayer), 0.0);
                    opticalDepth += d * stepSize * sigmaExt * sunExtinctionScale;
                    if (opticalDepth > 14.0)
                    {
                        break;
                    }

                    t += stepSize;
                    stepSize *= 2.0;
                }

                return opticalDepth;
            }

            // Multiple-scattering approximation: octaves of lower extinction let
            // sunlight diffuse into the cloud instead of a hard single-scatter shadow.
            float EarthSunTransmittance(float opticalDepth)
            {
                float single = exp(-opticalDepth);
                // Three scattering octaves (Schneider's approximation): sunlight
                // diffuses deep into the cloud, so sunlit tops stay bright and
                // shadowed faces keep a soft glow instead of collapsing black.
                float multi = (0.25 * exp(-opticalDepth))
                    + (0.42 * exp(-opticalDepth * 0.30))
                    + (0.33 * exp(-opticalDepth * 0.08));
                return lerp(single, multi, 0.82 * saturate(_CldMultipleScattering));
            }

            float EarthPhase(float cosTheta)
            {
                float g = clamp(_CldPhaseG, 0.0, 0.9);
                float hg = HenyeyGreenstein(cosTheta, g);
                // Normalised so isotropic scattering is 1; the forward lobe gives
                // the bright silver lining around the sun without killing the rest.
                return lerp(1.0, hg, 0.48);
            }

            float4 Frag(Varyings input) : SV_Target
            {
                float3 rd = normalize(input.dir);
                float3 ro = _CldCameraWS - _CldBodyCenterWS;
                float3 sunDir = normalize(_CldSunDirWS);

                float top0;
                float top1;
                bool hitTop = CloudRaySphere(ro, rd, _CldTopRadius, top0, top1);
                if (!hitTop || top1 < 0.0)
                {
                    discard;
                }

                float bot0;
                float bot1;
                bool hitBot = CloudRaySphere(ro, rd, _CldBottomRadius, bot0, bot1);

                float r0 = length(ro);
                float marchStart;
                float marchEnd;
                if (r0 > _CldTopRadius)
                {
                    // Camera above the layer (space/orbit): enter from the top.
                    marchStart = max(top0, 0.0);
                    marchEnd = (hitBot && bot0 > marchStart) ? bot0 : top1;
                }
                else if (r0 >= _CldBottomRadius)
                {
                    // Camera inside the layer (flying through clouds).
                    marchStart = 0.0;
                    marchEnd = (hitBot && bot0 > 0.0) ? bot0 : top1;
                }
                else
                {
                    // Camera below the layer (ground/low flight under clouds).
                    marchStart = hitBot ? max(bot1, 0.0) : max(top0, 0.0);
                    marchEnd = top1;
                }

                if (marchEnd <= marchStart)
                {
                    discard;
                }

                // Scene depth/planet occluder — the same trick as in PlanetAtmosphere.
                uint2 pixel = uint2(input.positionCS.xy);
                float cosFwd = dot(rd, _CldCameraForwardWS);
                float tDepth = 1e30;
                if (cosFwd > 1e-4)
                {
                    float eyeDepth = LinearEyeDepth(LoadCameraDepth(pixel), _ZBufferParams);
                    if (!IsSky(pixel) && eyeDepth > 0.0)
                    {
                        tDepth = eyeDepth / cosFwd;
                    }
                }

                float planet0;
                float planet1;
                bool hitPlanet = CloudRaySphere(ro, rd, _CldPlanetRadius, planet0, planet1) && planet1 > 0.0;
                float tPlanet = hitPlanet ? max(planet0, 0.0) : 1e30;

                if (hitPlanet && r0 > _CldTopRadius && tDepth > CLD_NEAR_OCCLUDER_M)
                {
                    tDepth = tPlanet;
                }

                if (_CldIgnoreCockpitDepth > 0.5 && r0 > _CldTopRadius && tDepth < marchStart)
                {
                    tDepth = hitPlanet ? tPlanet : 1e30;
                }

                marchEnd = min(marchEnd, tDepth);
                marchEnd = min(marchEnd, tPlanet);
                if (marchEnd <= marchStart)
                {
                    discard;
                }

                int maxSteps = clamp((int)_CldStepCount, 8, 128);
                float totalPath = marchEnd - marchStart;
                float thickness = max(1.0, _CldTopRadius - _CldBottomRadius);

                float transmittance = 1.0;
                float3 inScatter = 0.0;
                float debugSteps = 0.0;
                float debugCoverage = 0.0;
                float debugClear = 0.0;
                float debugSize = 0.0;
                float debugLod = 0.0;
                float debugWeatherLod = 0.0;

                float pixelCone = max(_CldPixelAngle, 1e-6);

                if (_CldNoiseStyle > 0.5)
                {
                    // ---- EarthClusters: real volumetric cloud columns ----------
                    // Clear-sky early-out: sample the synoptic cover at three
                    // points along the ray and discard only if ALL of them are
                    // clear. The old single mid-point test rejected rays whose
                    // midpoint fell in a clear column while the entry/exit still
                    // crossed a cloudy one — a hard curved edge that sliced whole
                    // cloud systems out of the sky with straight-topped slivers.
                    if (totalPath < 25000.0)
                    {
                        float3 p0 = ro + (rd * (marchStart + (totalPath * 0.12)));
                        float3 p1 = ro + (rd * (marchStart + (totalPath * 0.50)));
                        float3 p2 = ro + (rd * (marchStart + (totalPath * 0.88)));
                        float maxCov = max(
                            max(CldEarthSampleWeather(p0, 0.0).cov, CldEarthSampleWeather(p1, 0.0).cov),
                            CldEarthSampleWeather(p2, 0.0).cov);
                        float coverCols = min(1.0, clamp(_CldCoverage, 0.0001, 1.0) * 1.12);
                        float amountCheck = saturate((maxCov - (1.0 - coverCols)) / coverCols);
                        if (amountCheck <= 0.001)
                        {
                            discard;
                        }
                    }

                    float shapeTexel = max(1.0, _CldShapeTexelWorldSize);
                    float detailTexel = max(1.0, _CldDetailTexelWorldSize);
                    float weatherTexel = max(1.0, _CldWeatherTexelWorldSize);

                    // Uniform adaptive march: steps target ~2.2 pixel footprints at
                    // the middle of the marched segment (never below 14 m), capped
                    // by the profile's step budget. This replaces the old
                    // shapeTexel*0.35 spacing, which at ground level gave ~31 steps
                    // of up to 200 m across the 4.5 km column — far coarser than
                    // the 20-500 m billow octaves it sampled.
                    float refT = max(1.0, marchStart + (totalPath * 0.5));
                    float targetDs = max(14.0, pixelCone * refT * 2.2);
                    int steps = clamp((int)ceil(totalPath / targetDs), 16, maxSteps);
                    float ds = totalPath / (float)steps;

                    float cosSunView = dot(rd, sunDir);
                    float phase = EarthPhase(cosSunView);
                    float sigmaExt = max(1e-5, _CldExtinction);
                    float lightStepBase = max(8.0, thickness * 0.012);

                    // Per-pixel sample jitter (interleaved gradient noise): shifts
                    // each ray's sample grid by a random fraction of one step.
                    // Coherent uniform steps left faint concentric shells / vertical
                    // striping in flat cloud faces; the jitter turns that quadrature
                    // error into sub-pixel grain instead of visible lines.
                    float ign = frac(52.9829189 * frac(dot(input.positionCS.xy, float2(0.06711056, 0.00583715))));

                    // 0 below/inside the cloud layer, 1 above it: looking down
                    // at cloud tops uses the filled close-up LOD earlier than
                    // looking up at puffs from the ground.
                    float aboveLayer = smoothstep(_CldTopRadius - 400.0, _CldTopRadius + 1200.0, r0);

                    [loop]
                    for (int i = 0; i < 128; i++)
                    {
                        if (i >= steps)
                        {
                            break;
                        }

                        float t = marchStart + (((float)i + ign) * ds);
                        float3 p = ro + (rd * t);

                        float pixelWorld = max(pixelCone * max(t, 1.0), 1.0);
                        // Band-limit every 3D noise lookup to the coarser of the
                        // pixel footprint and the ray step. Sampling the detail
                        // texture at mip 0 with 70-200 m steps aliased the billows
                        // into the salt-and-pepper gravel on every cloud edge.
                        float sampleWorld = max(pixelWorld, ds * 0.80);
                        float rawShapeLod = log2(max(sampleWorld / shapeTexel, 1e-4));
                        float shapeLod = clamp(rawShapeLod, 0.0, 5.0);
                        // The far-LOD blur follows the VIEW pixel footprint
                        // (not the ray step): the same criterion as the light
                        // march, and what the eye sees is the pixel footprint.
                        float blurLod = log2(max(max(pixelWorld, 1.0) / shapeTexel, 1e-4));
                        float shapeBlur = CldEarthShapeBlur(blurLod, aboveLayer);
                        // Shape-texture fill is clean while its finest octave
                        // is still >~4 px (up to ~100 km); from ~120 km the
                        // macro field takes over so no sub-pixel shape grain
                        // leaks into the blended density.
                        float macroMix = smoothstep(-1.2, -0.3, blurLod);
                        float detailLod = clamp(log2(max(sampleWorld / detailTexel, 1.0)), 0.0, 5.0);
                        float weatherLod = clamp(log2(max(pixelWorld / weatherTexel, 1.0)), 0.0, 5.0);
                        debugLod = max(shapeLod, detailLod);
                        debugWeatherLod = weatherLod;

                        CldEarthWeather w = CldEarthSampleWeather(p, weatherLod);
                        float density = CldEarthDensityWithWeather(p, w, shapeLod, detailLod, true, shapeBlur, macroMix);
                        if (density > 0.0005)
                        {
                            debugSteps += 1.0;

                            float tauSun = EarthLightOpticalDepth(p, sunDir, w, pixelWorld, lightStepBase, aboveLayer);
                            float sunTrans = EarthSunTransmittance(tauSun);
                            // Directional billow shading: compare the billow field
                            // at this sample with one offset 150 m toward the sun.
                            // Slopes facing the sun brighten, lee sides cool — real
                            // lumpy shading without the aliased detail shadow ray.
                            // Shading samples use a much blurrier mip than density
                            // (roughly 250-400 m billows, never Worley cell walls),
                            // so the surface reads as soft cumulus, not leather grain.
                            float shadeLod = min(detailLod + 1.6, 5.0);
                            float hFrac = saturate((length(p) - _CldBottomRadius) / thickness);
                            float3 sunBody = mul((float3x3)_CldWorldToBody, sunDir);
                            // Use the same rotated + sheared detail frame as the
                            // density lookup, otherwise the billow shading slides
                            // against the visible wisps as the layer evolves.
                            float3 shadeBodyPos = mul(_CldWorldToBody, float4(p, 1.0)).xyz;
                            float3 shadeZonal = float3(shadeBodyPos.z, 0.0, -shadeBodyPos.x)
                                / max(length(shadeBodyPos), 1e-3);
                            float3 shadeDetailPos = CloudRotateY(
                                shadeBodyPos - (shadeZonal * (_CldShapeShearMeters * hFrac)),
                                _CldDetailRot.x, _CldDetailRot.y);
                            float3 detailCoord = (shadeDetailPos + _CldDetailWindOffset) * _CldDetailFreq;
                            float3 sunDetailDir = CloudRotateY(sunBody, _CldDetailRot.x, _CldDetailRot.y);
                            float4 detCenter = SAMPLE_TEXTURE3D_LOD(
                                _CldDetailTex, sampler_CldDetailTex, detailCoord, shadeLod);
                            float4 detSun = SAMPLE_TEXTURE3D_LOD(
                                _CldDetailTex, sampler_CldDetailTex,
                                detailCoord + (sunDetailDir * 0.30), shadeLod);
                            float detailCenterFbm = dot(detCenter.rgb, float3(0.57, 0.29, 0.14));
                            float detailSunFbm = dot(detSun.rgb, float3(0.57, 0.29, 0.14));
                            float billowLight = saturate(0.5 + ((detailSunFbm - detailCenterFbm) * 4.5));
                            float billowShade = lerp(0.78, 1.22, billowLight);
                            float powder = 1.0 - exp(-density * sigmaExt * 16.0 * _CldPowderStrength);

                            float radialSunRaw = dot(normalize(p), sunDir);
                            float radialSun = saturate(radialSunRaw);
                            float dayW = smoothstep(-0.06, 0.10, radialSunRaw);
                            float ambientW = smoothstep(-0.14, 0.05, radialSunRaw);

                            // Warm the low-sun limb of foreign-body views (local
                            // atmosphere is not in _CldSunColor there).
                            float3 sunTint = _CldSunColor;
                            // White droplets read white even under warm low sun; keep
                            // some of the solar tint but pull it toward neutral.
                            float sunLum = dot(sunTint, float3(0.2126, 0.7152, 0.0722));
                            sunTint = lerp(sunTint, float3(sunLum, sunLum, sunLum), 0.42);
                            float lowSun = 1.0 - smoothstep(0.02, 0.30, radialSun);
                            sunTint = lerp(sunTint, sunTint * float3(1.06, 0.80, 0.60), lowSun * 0.25);

                            float3 sunE = sunTint * (_CldIntensity * _CldRadianceScale);

                            float3 skyAmb = _CldSkyAmbient;
                            // Sky light comes from above: cloud undersides sit in
                            // cooler, darker ambient than sunlit tops. The old
                            // 0.42..0.76 range flattened every underside to gray.
                            float ambHeight = lerp(0.28, 0.86, smoothstep(0.0, 1.0, hFrac));
                            float3 ambient = _CldAmbientTint.rgb * skyAmb * ambHeight;
                            // Multiple-scattered sunlight fills shadows on bodies seen
                            // from deep space, where _CldSkyAmbient is zero.
                            ambient += _CldAmbientTint.rgb * sunE
                                * ((0.016 + (_CldMultipleScattering * 0.036)) * (0.40 + (0.60 * hFrac)));

                            float powderWeight = saturate((cosSunView * 0.5) + 0.5) * 0.85;
                            float powderMul = lerp(1.0, powder, powderWeight);

                            float3 sunLit = sunE * (_CldScatterAlbedo * phase * sunTrans * powderMul * dayW);
                            float3 lit = (sunLit * billowShade) + (ambient * _CldScatterAlbedo * ambientW * lerp(1.0, billowShade, 0.45));

                            float sigmaT = sigmaExt * density;
                            float segT = exp(-sigmaT * ds);
                            inScatter += transmittance * lit * (1.0 - segT);
                            transmittance *= segT;

                            if (transmittance < _CldEarlyExitT)
                            {
                                break;
                            }
                        }
                    }
                }
                else
                {
                    // ---- LegacyBands -------------------------------------------
                    float shapeTexel = max(1.0, _CldShapeTexelWorldSize);
                    float weatherTexel = max(1.0, _CldWeatherTexelWorldSize);

                    float dsTarget = max(1.0, shapeTexel * 0.5);
                    int steps = clamp((int)ceil(totalPath / dsTarget), 3, maxSteps);
                    float ds = totalPath / (float)steps;
                    float pixelWorldSize = max(pixelCone * max(marchStart + ds, 1.0), ds);
                    float lod = clamp(log2(max(pixelWorldSize / shapeTexel, 1.0)), 0.0, 6.0);
                    float weatherLod = clamp(log2(max(pixelWorldSize / weatherTexel, 1.0)), 0.0, 5.0);
                    debugLod = lod;
                    debugWeatherLod = weatherLod;

                    float cosSunView = dot(rd, sunDir);
                    float phase = HenyeyGreenstein(cosSunView, _CldPhaseG);
                    float fill = lerp(0.04, 0.12, saturate(_CldMultipleScattering));
                    float fillScatter = lerp(0.05, 0.16, saturate(_CldMultipleScattering));
                    float3 neutralScatterColor = lerp(float3(1.0, 1.0, 1.0), _CldAmbientTint.rgb, 0.25);
                    float3 ambient = (_CldAmbientTint.rgb * (fill + (_CldSkyAmbient * 0.35))) + (_CldSunColor * 0.02);

                    float sigmaExt = max(1e-5, _CldExtinction);
                    float lightStepBase = max(1.0, thickness / max(1.0, _CldLightSteps));

                    [loop]
                    for (int i = 0; i < 128; i++)
                    {
                        if (i >= steps)
                        {
                            break;
                        }

                        float t = marchStart + ((i + 0.5) * ds);
                        float3 p = ro + (rd * t);
                        float density = SampleLegacyDensity(p, lod, weatherLod);
                        if (density > 0.0001)
                        {
                            debugSteps += 1.0;

                            float sunOpticalDepth = LegacyLightMarch(p, sunDir, lightStepBase, lod, weatherLod);
                            float radialSunRaw = dot(normalize(p), sunDir);
                            float radialSun = saturate(radialSunRaw);
                            float sunFacing = smoothstep(-0.05, 0.72, radialSun);
                            float dayW = smoothstep(-0.10, 0.12, radialSunRaw);
                            float sunTrans = exp(-sunOpticalDepth * sigmaExt * 0.08);
                            sunTrans = max(sunTrans, 0.12 + (sunFacing * 0.40));

                            float powderRaw = 1.0 - exp(-density * sigmaExt * 2.0 * _CldPowderStrength);
                            float powder = lerp(1.0, powderRaw, saturate((cosSunView * 0.5) + 0.5));

                            float directLighting = lerp(0.12, 0.30, sunFacing);
                            float3 sunLit = _CldSunColor * (directLighting + (phase * sunTrans * 0.75)) * powder;
                            float3 lit = ((sunLit + ambient) * _CldScatterAlbedo * _CldIntensity
                                + neutralScatterColor * (fillScatter * density)) * dayW;

                            float sigmaT = sigmaExt * density;
                            float segTrans = exp(-sigmaT * ds);
                            float3 integScatter = lit * (1.0 - segTrans) / max(sigmaT, 1e-6);
                            inScatter += transmittance * integScatter;
                            transmittance *= segTrans;

                            if (transmittance < _CldEarlyExitT)
                            {
                                break;
                            }
                        }
                    }
                }

                float3 highlight = max(inScatter - 1.2, 0.0);
                inScatter -= highlight / (1.0 + (0.8 * highlight));
                float alpha = saturate(1.0 - transmittance);

                if (_CldDebugMode > 0.5)
                {
                    // Weather-channel probes need one sample at the layer mid-point.
                    if ((_CldDebugMode > 1.5 && _CldDebugMode < 2.5)
                        || (_CldDebugMode > 5.5 && _CldDebugMode < 7.5))
                    {
                        float3 pmDbg = ro + (rd * (marchStart + (totalPath * 0.5)));
                        if (_CldNoiseStyle > 0.5)
                        {
                            CldEarthWeather wd = CldEarthSampleWeather(pmDbg, 0.0);
                            debugCoverage = wd.cov;
                            debugClear = wd.cluster;
                            debugSize = wd.depth;
                        }
                        else
                        {
                            float4 wdLegacy = SampleLegacyWeather(pmDbg, 0.0);
                            debugCoverage = wdLegacy.x;
                            debugClear = wdLegacy.z;
                            debugSize = wdLegacy.y;
                        }
                    }

                    if (_CldDebugMode < 1.5)
                    {
                        return float4(alpha.xxx, 1.0);
                    }

                    if (_CldDebugMode < 2.5)
                    {
                        return float4(debugCoverage.xxx, 1.0);
                    }

                    if (_CldDebugMode < 3.5)
                    {
                        return float4(transmittance.xxx, 1.0);
                    }

                    if (_CldDebugMode < 4.5)
                    {
                        return float4(debugSteps / (float)max(1, (int)clamp((int)_CldStepCount, 8, 128)), 0.0, 0.0, 1.0);
                    }

                    if (_CldDebugMode < 5.5)
                    {
                        return float4(debugLod / 6.0, 0.0, 0.0, 1.0);
                    }

                    if (_CldDebugMode < 6.5)
                    {
                        return float4(debugClear.xxx, 1.0);
                    }

                    if (_CldDebugMode < 7.5)
                    {
                        return float4(debugSize.xxx, 1.0);
                    }

                    return float4(debugWeatherLod / 5.0, 0.0, 0.0, 1.0);
                }

                return float4(inScatter, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
