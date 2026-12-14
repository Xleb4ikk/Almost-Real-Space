#ifndef GALILEGO_CLOUD_FIELD_INCLUDED
#define GALILEGO_CLOUD_FIELD_INCLUDED

// Cloud geometry and field shared by the cloud renderer, terrain/decor/water
// shadows and the underwater Snell window. The EarthClusters style is a real
// volumetric field: weather systems come from the baked Earth weather cubemap,
// cloud columns and silhouettes from tiled 3D Perlin-Worley textures, and every
// helper here reads the same shape/weather textures as the raymarcher.
float3 _CldBodyCenterWS;
float3 _CldSunDirWS;
float3 _CldSkyAmbient;
float4x4 _CldWorldToBody;
float _CldPlanetRadius;
float _CldBottomRadius;
float _CldTopRadius;
float _CldCoverage;
float _CldNoiseStyle;
float _CldCloudActive;
float _CldShadowStrength;
float _CldExtinction;
float _CldBottomFeather;
float _CldTopFeather;

// EarthClusters noise inputs (all distances in body-frame metres).
float3 _CldWindOffset;
float3 _CldDetailWindOffset;
float _CldShapeFreq;
float _CldDetailFreq;
float _CldShapeTexelWorldSize;
float _CldDetailTexelWorldSize;
float _CldWeatherTexelWorldSize;
float _CldDetailErosion;
float _CldSizeVariation;
float _CldShapeWarp;

TEXTURE3D(_CldShapeTex);
SAMPLER(sampler_CldShapeTex);
TEXTURE3D(_CldDetailTex);
SAMPLER(sampler_CldDetailTex);
TEXTURECUBE(_CldWeatherTex);
SAMPLER(sampler_CldWeatherTex);

// Legacy fallback mask (not bound by the current renderer; only the procedural
// fallback below is reachable if some old shader asks for it).
TEXTURE3D(_CldEarthMaskTex);
SAMPLER(sampler_CldEarthMaskTex);
float _CldEarthMaskReady;

float CloudHash(float3 p)
{
    p = frac((p * 0.3183099) + float3(0.13, 0.17, 0.19));
    p *= 17.0;
    return frac((p.x * p.y * p.z) * (p.x + p.y + p.z));
}

float CloudNoise(float3 p)
{
    float3 i = floor(p);
    float3 f = frac(p);
    f = f * f * (3.0 - (2.0 * f));
    float n000 = CloudHash(i);
    float n100 = CloudHash(i + float3(1.0, 0.0, 0.0));
    float n010 = CloudHash(i + float3(0.0, 1.0, 0.0));
    float n110 = CloudHash(i + float3(1.0, 1.0, 0.0));
    float n001 = CloudHash(i + float3(0.0, 0.0, 1.0));
    float n101 = CloudHash(i + float3(1.0, 0.0, 1.0));
    float n011 = CloudHash(i + float3(0.0, 1.0, 1.0));
    float n111 = CloudHash(i + float3(1.0, 1.0, 1.0));
    float nx00 = lerp(n000, n100, f.x);
    float nx10 = lerp(n010, n110, f.x);
    float nx01 = lerp(n001, n101, f.x);
    float nx11 = lerp(n011, n111, f.x);
    return lerp(lerp(nx00, nx10, f.y), lerp(nx01, nx11, f.y), f.z);
}

float CloudFbm(float3 p)
{
    float value = 0.0;
    float amplitude = 0.5;
    for (int i = 0; i < 3; i++)
    {
        value += CloudNoise(p) * amplitude;
        p = (p * 2.03) + float3(1.7, 9.2, 3.1);
        amplitude *= 0.5;
    }
    return value / 0.875;
}

float SampleCloudEarthMask(float3 posRel)
{
    float3 bodyPos = mul(_CldWorldToBody, float4(posRel, 1.0)).xyz;
    float3 direction = bodyPos / max(length(bodyPos), 1e-5);
    if (_CldEarthMaskReady > 0.5)
    {
        return SAMPLE_TEXTURE3D_LOD(_CldEarthMaskTex, sampler_CldEarthMaskTex,
            direction * 0.5 + 0.5, 0).r;
    }
    float broad = CloudFbm((direction * 7.0) + float3(2.3, 7.1, 4.6));
    float detail = CloudNoise((direction * 18.0) + float3(6.2, 1.4, 8.7));
    float field = saturate(((broad * 0.90) + (detail * 0.10) - 0.28) / 0.72);
    return smoothstep(0.415, 0.795, field);
}

bool CloudRaySphere(float3 ro, float3 rd, float radius, out float t0, out float t1)
{
    float safeRadius = max(abs(radius), 1e-4);
    float3 safeDirection = rd * rsqrt(max(dot(rd, rd), 1e-8));
    float3 normalizedOrigin = ro / safeRadius;
    float b = dot(normalizedOrigin, safeDirection);
    float c = dot(normalizedOrigin, normalizedOrigin) - 1.0;
    float h = (b * b) - c;
    if (h < -1e-7)
    {
        t0 = 0.0;
        t1 = 0.0;
        return false;
    }

    h = sqrt(max(h, 0.0));
    t0 = (-b - h) * safeRadius;
    t1 = (-b + h) * safeRadius;
    return true;
}

// ---------------------------------------------------------------------------
// EarthClusters volumetric field (real cloud columns, real Earth proportions)
// ---------------------------------------------------------------------------

struct CldEarthWeather
{
    float cov;    // R: rank-equalised cloud-cover potential, uniform 0..1
    float depth;  // G: vertical development potential 0..1
    float type;   // B: 0 = stratiform deck, 1 = cellular cumulus / convective
    float storm;  // A: deep-convection core strength 0..1
};

CldEarthWeather CldEarthWeatherUnpack(float4 w)
{
    CldEarthWeather o;
    o.cov = w.r;
    o.depth = w.g;
    o.type = w.b;
    o.storm = w.a;
    return o;
}

CldEarthWeather CldEarthSampleWeather(float3 posRel, float weatherLod)
{
    float3 bodyPos = mul(_CldWorldToBody, float4(posRel, 1.0)).xyz;
    float3 direction = normalize(bodyPos);
    float4 w = SAMPLE_TEXTURECUBE_LOD(_CldWeatherTex, sampler_CldWeatherTex, direction, weatherLod);
    return CldEarthWeatherUnpack(w);
}

// Local cloudy-column fraction (0 = clear column, 1 = overcast core) and the
// cloud top / base tuned by climate depth and cloud type. With the uniformised
// weather R, cloud columns occupy exactly _CldCoverage of the sphere.
void CldEarthColumn(CldEarthWeather w, out float amount, out float topH, out float baseH)
{
    float cover = clamp(_CldCoverage, 0.0001, 1.0);
    amount = saturate((w.cov - (1.0 - cover)) / cover);

    float dev = saturate((w.depth * 0.88) + (w.storm * 0.22) + ((w.type - 0.5) * 0.12));
    float top = lerp(0.25, 1.0, pow(dev, 1.08));
    top = lerp(top * 0.72, top, saturate(amount * 1.35));
    top *= lerp(0.94, 1.04, w.type);
    topH = saturate(top);
    baseH = 0.015;
}

float CldEarthEnvelope(float h, float hn, CldEarthWeather w)
{
    float shellBottom = smoothstep(0.0, max(0.001, _CldBottomFeather), h);
    float shellTop = 1.0 - smoothstep(1.0 - max(0.001, _CldTopFeather), 1.0, h);
    float baseFade = smoothstep(0.0, 0.13, hn);
    float puffyTop = 1.0 - smoothstep(0.50, 1.0, hn);
    float flatTop = 1.0 - smoothstep(0.74, 1.0, hn);
    float topFade = lerp(puffyTop, flatTop, saturate(1.0 - w.type));
    return shellBottom * shellTop * baseFade * topFade;
}

float CldEarthDensityWithWeather(float3 posRel, CldEarthWeather w, float shapeLod, float detailLod, bool withDetail)
{
    float r = length(posRel);
    float h = (r - _CldBottomRadius) / max(1.0, _CldTopRadius - _CldBottomRadius);
    if (h <= 0.0 || h >= 1.0)
    {
        return 0.0;
    }

    float amount;
    float topH;
    float baseH;
    CldEarthColumn(w, amount, topH, baseH);
    if (amount <= 0.001)
    {
        return 0.0;
    }

    float hn = (h - baseH) / max(1e-4, topH - baseH);
    if (hn <= 0.0 || hn >= 1.0)
    {
        return 0.0;
    }

    float env = CldEarthEnvelope(h, hn, w);
    if (env <= 0.001)
    {
        return 0.0;
    }

    float localCov = saturate(amount * env * 1.15);
    if (localCov <= 0.004)
    {
        return 0.0;
    }

    float3 bodyPos = mul(_CldWorldToBody, float4(posRel, 1.0)).xyz;
    float3 shapeCoord = (bodyPos + _CldWindOffset) * _CldShapeFreq;
    float4 shape = SAMPLE_TEXTURE3D_LOD(_CldShapeTex, sampler_CldShapeTex, shapeCoord, shapeLod);

    // Perlin-Worley shape thresholded by the local column fraction: dense core at
    // the base/middle, rounded billowing top where the envelope shrinks.
    float normShape = saturate((shape.r - 0.12) / 0.68);
    float threshold = 1.0 - localCov;
    float density = saturate((normShape - threshold) / max(0.02, localCov)) * localCov;
    if (density <= 0.0005)
    {
        return 0.0;
    }

    if (withDetail)
    {
        float3 detailCoord = (bodyPos + _CldDetailWindOffset) * _CldDetailFreq;
        float4 det = SAMPLE_TEXTURE3D_LOD(_CldDetailTex, sampler_CldDetailTex, detailCoord, detailLod);
        float detailFbm = dot(det.rgb, float3(0.57, 0.29, 0.14));

        // Wisps: thin bases and edges are eaten away; dense cores survive. A
        // cellular column erodes a little more than a stratiform deck.
        float topWeight = lerp(0.35, 1.0, saturate((hn - 0.20) / 0.80));
        float edgeWeight = 1.0 - saturate(density * 1.7);
        float typeWeight = lerp(0.85, 1.10, w.type);
        float erode = _CldDetailErosion * typeWeight
            * (0.18 + (0.42 * topWeight) + (0.40 * edgeWeight))
            * (1.0 - detailFbm) * 1.25;
        erode = saturate(erode);
        density = saturate((density - erode) / max(0.001, 1.0 - erode));

        // Thin high ice veil (anvil / cirrus shield) above deep convective cores.
        float iceMask = smoothstep(0.55, 0.95, w.storm) * smoothstep(0.54, 0.72, w.depth);
        float iceBand = smoothstep(0.58, 0.78, h) * (1.0 - smoothstep(0.93, 1.0, h));
        float iceShape = dot(shape.gba, float3(0.55, 0.30, 0.15));
        float ice = smoothstep(0.42, 0.74, iceShape) * iceMask * iceBand * 0.42;
        density = saturate(density + ice);
    }

    return density;
}

float CldEarthDensity(float3 posRel, float shapeLod, float detailLod, float weatherLod, bool withDetail)
{
    CldEarthWeather w = CldEarthSampleWeather(posRel, weatherLod);
    return CldEarthDensityWithWeather(posRel, w, shapeLod, detailLod, withDetail);
}

// Cheap single-sample density for the sky window under water.
float CldEarthSkyCoverage(float3 posRel)
{
    if (_CldNoiseStyle < 0.5)
    {
        float heightFraction;
        float h = (length(posRel) - _CldBottomRadius) / max(1.0, _CldTopRadius - _CldBottomRadius);
        heightFraction = saturate(h);
        float bottomFeather = smoothstep(0.0, max(0.001, _CldBottomFeather), heightFraction);
        float topFeather = 1.0 - smoothstep(1.0 - max(0.001, _CldTopFeather), 1.0, heightFraction);
        float legacy = smoothstep(0.08, 0.78, SampleCloudEarthMask(posRel))
            * saturate(_CldCoverage * 1.35) * bottomFeather * topFeather;
        return legacy;
    }

    return saturate(CldEarthDensity(posRel, 2.0, 4.0, 1.0, true) * 2.2);
}

// Cloud shadow along an arbitrary light direction. The direct source changes at
// night: the clouds' own _CldSunDirWS points at the (set) sun, whose ray no longer
// hits the shell, so a moonlit ground would lose its cloud shadows. MoonlightSystem
// moves the scene's one direct source to the moon, and the caller passes that
// direction here instead of always using the sun's.
float SampleCloudShadowDirection(float3 positionWS, float3 lightDirWS)
{
    if (_CldCloudActive < 0.5 || _CldShadowStrength <= 0.0 || _CldNoiseStyle < 0.5)
    {
        return 1.0;
    }

    float3 origin = positionWS - _CldBodyCenterWS;
    float directionLength = length(lightDirWS);
    float3 direction = directionLength > 1e-6 ? (lightDirWS / directionLength) : normalize(_CldSunDirWS);
    float top0;
    float top1;
    if (!CloudRaySphere(origin, direction, _CldTopRadius, top0, top1))
    {
        return 1.0;
    }

    float bottom0;
    float bottom1;
    bool hitBottom = CloudRaySphere(origin, direction, _CldBottomRadius, bottom0, bottom1);
    float start = max(top0, 0.0);
    float end = (hitBottom && bottom0 > start) ? bottom0 : top1;
    if (end <= start)
    {
        return 1.0;
    }

    // Sample the same weather + 3D shape field the visible clouds come from, so
    // the shadow on the ground is the shadow of a real cloud column (no separate
    // 2D mask that can drift away from the picture).
    const int SHADOW_STEPS_MAX = 5;
    int steps = clamp((int)ceil((end - start) / 550.0), 2, SHADOW_STEPS_MAX);
    float stepLength = (end - start) / (float)steps;
    float opticalDepth = 0.0;
    for (int i = 0; i < 5; i++)
    {
        if (i >= steps)
        {
            break;
        }

        float3 samplePosition = origin + (direction * (start + (stepLength * (i + 0.5))));
        CldEarthWeather w = CldEarthSampleWeather(samplePosition, 2.0);
        float density = CldEarthDensityWithWeather(samplePosition, w, 2.0, 6.0, false);
        opticalDepth += density * stepLength * max(_CldExtinction, 0.0);
    }

    // Clouds scatter strongly: the direct beam is attenuated but the shadow
    // never goes below ~1/5 of full sun (the rest is diffuse skylight already
    // handled by the ambient term of every surface shader).
    float attenuation = exp(-opticalDepth * 0.50);
    attenuation = max(attenuation, 0.20);
    return lerp(1.0, attenuation, saturate(_CldShadowStrength));
}

// Back-compatible entry point: the sun's direction, as before.
float SampleCloudShadow(float3 positionWS)
{
    return SampleCloudShadowDirection(positionWS, _CldSunDirWS);
}

#endif
