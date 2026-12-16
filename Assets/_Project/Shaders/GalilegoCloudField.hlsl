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
float _CldClusterStrength;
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

// Local cloud evolution (zonal angles/shear computed in PlanetCloudsView from
// model time in double): the finer shape octave and the detail layer drift
// slightly faster around the body's spin axis, and the cloud top leads the
// base through vertical wind shear. Continuous and directional — no morphing
// weights, no oscillating domain warp.
float4 _CldShape2Rot;        // xy = cos/sin of the shape2 sampling rotation (rad)
float4 _CldDetailRot;        // xy = cos/sin of the detail sampling rotation (rad)
float _CldShapeShearMeters;  // downwind displacement of the cloud top, m
float _CldEvolutionStrength; // advected local growth/decay amplitude

float3 CloudRotateY(float3 p, float c, float s)
{
    return float3((p.x * c) + (p.z * s), p.y, (p.z * c) - (p.x * s));
}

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
    float cov;      // R: rank-equalised synoptic cloud-cover potential, uniform 0..1
    float depth;    // G: vertical development / cloud-top potential 0..1
    float cluster;  // B: mesoscale clumping field, uniform 0..1
    float type;     // A: 0 = stratiform deck, 1 = cellular cumulus / convective
};

CldEarthWeather CldEarthWeatherUnpack(float4 w)
{
    CldEarthWeather o;
    o.cov = w.r;
    o.depth = w.g;
    o.cluster = w.b;
    o.type = w.a;
    return o;
}

// Deep-convection strength of a column: only the dense cores of well-developed
// systems get it. Drives the tallest tops and the solid overcast core fill.
float CldEarthStorm(CldEarthWeather w, float amount)
{
    return saturate((w.depth - 0.55) * 2.2) * saturate((amount - 0.45) * 2.0);
}

CldEarthWeather CldEarthSampleWeather(float3 posRel, float weatherLod)
{
    float3 bodyPos = mul(_CldWorldToBody, float4(posRel, 1.0)).xyz;
    float3 direction = normalize(bodyPos);
    float4 w = SAMPLE_TEXTURECUBE_LOD(_CldWeatherTex, sampler_CldWeatherTex, direction, weatherLod);
    return CldEarthWeatherUnpack(w);
}

// Column cloud amount (0 = clear sky outside the systems, 1 = dense synoptic
// core) and the cloud top / base tuned by vertical development and cloud type.
// With the uniformised weather R, the systems occupy _CldCoverage of the sphere.
void CldEarthColumn(CldEarthWeather w, out float amount, out float topH, out float baseH)
{
    // Coverage is the fraction of the sphere that belongs to a cloud system.
    // The synoptic cover field is rank-equalised to uniform [0,1], so the
    // threshold selects exactly that area; the small 12% margin is the ragged
    // fringe where 3D shape + erosion breaks a system into separate clusters.
    // Earth's annual mean total cover is ~0.67, but that includes thin high
    // cirrus this single opaque deck does not model; the broken cumulus /
    // stratocumulus systems that read as Earth from space are ~0.45.
    float cover = clamp(_CldCoverage, 0.0001, 1.0);
    float coverCols = min(1.0, cover * 1.12);
    amount = saturate((w.cov - (1.0 - coverCols)) / coverCols);

    float storm = CldEarthStorm(w, amount);
    float dev = saturate((w.depth * 0.90) + (storm * 0.20) + ((w.type - 0.5) * 0.12));
    float top = lerp(0.34, 1.0, pow(dev, 0.92));
    top = lerp(top * 0.78, top, saturate(amount * 1.50));
    top *= lerp(0.96, 1.04, w.type);
    topH = saturate(top);
    baseH = 0.015;
}

// How much of the 3D shape thresholding has to collapse into the continuous
// filled coverage because its hard threshold reads as holes instead of cloud.
// shapeLod is the UNCLAMPED log2(pixel footprint / shape texel) of the VIEW
// pixel. Below/inside the cloud layer (ground, flight, EVA under the deck) the
// puffs + gaps are wanted, so only very distant/horizon rays (footprint
// > ~170 m) blend; above the layer (looking down at cloud tops) the deck is
// filled from ~25-30 km up: raw -3.5 at 25 km, -2.95 at 30 km, -2.2 at 40 km,
// -1.4 at 60 km, -0.5 at 100 km, +1.9 at 477 km. Without that, a 60 km view
// showed 8-30 px "swiss cheese" holes and orbit 1-2 px salt-and-pepper grain.
float CldEarthShapeBlur(float shapeLod, float aboveLayer)
{
    float belowBlur = smoothstep(-2.6, -1.3, shapeLod);
    float aboveBlur = smoothstep(-3.8, -3.0, shapeLod);
    return lerp(belowBlur, aboveBlur, aboveLayer);
}

// Band-limited procedural billow field for the far LOD: two value-noise
// octaves at a FIXED world cell (~11 km / ~5 km on Terra, tied to the shape
// tile, not to the view distance). Each octave fades out as its cell drops
// below ~2-4 pixels, so orbital views of any altitude stay free of aliasing
// and the pattern never stretches radially with the ray length. A domain
// warp bends the value-noise lattice so its cells do not read as quilted
// ridges on a sphere.
float CldEarthMacroNoise(float3 p, float shapeLod)
{
    float freq = _CldShapeFreq * 2.6;
    float foot = exp2(shapeLod) / (_CldShapeFreq * 128.0);
    float cells1 = 1.0 / max(foot * freq, 1e-6);
    float cells2 = cells1 / 2.03;
    float w1 = smoothstep(2.0, 4.0, cells1);
    float w2 = smoothstep(2.0, 4.0, cells2);
    float wSum = (w1 * 0.62) + (w2 * 0.38);
    if (wSum <= 0.001)
    {
        return 0.0;
    }
    float3 q = p * freq;
    float3 warp = float3(
        CloudNoise((q * 0.57) + float3(2.1, 7.3, 4.9)),
        CloudNoise((q * 0.53) + float3(9.4, 1.7, 6.2)),
        CloudNoise((q * 0.61) + float3(5.5, 8.8, 3.3))) - 0.5;
    q += warp * 1.15;
    float3 q2 = float3((q.x * 0.8) - (q.y * 0.6), (q.x * 0.6) + (q.y * 0.8), q.z) * 2.03;
    float n1 = CloudNoise(q + float3(11.3, 5.7, 23.1));
    float n2 = CloudNoise(q2 + float3(37.9, 61.2, 4.4));
    return (((n1 - 0.5) * w1 * 0.62) + ((n2 - 0.5) * w2 * 0.38)) / max(wSum, 1e-4);
}

float CldEarthEnvelope(float h, float hn, CldEarthWeather w)
{
    float shellBottom = smoothstep(0.0, max(0.001, _CldBottomFeather), h);
    float shellTop = 1.0 - smoothstep(1.0 - max(0.001, _CldTopFeather), 1.0, h);
    float baseFade = smoothstep(0.0, 0.10, hn);
    // Cumulus: the height envelope narrows from low-mid height upward, so only
    // the peaks of the 3D shape survive -> rounded cauliflower tops.
    float puffyTop = 1.0 - smoothstep(0.12, 1.0, hn);
    float flatTop = 1.0 - smoothstep(0.62, 1.0, hn);
    float topFade = lerp(puffyTop, flatTop, saturate(1.0 - w.type));
    return shellBottom * shellTop * baseFade * topFade;
}

float CldEarthDensityWithWeather(float3 posRel, CldEarthWeather w, float shapeLod, float detailLod, bool withDetail, float shapeBlur, float macroMix)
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

    float storm = CldEarthStorm(w, amount);

    // Mesoscale clumping: the clump field (independent noise at ~2.6x the
    // synoptic frequency) turns each synoptic system into banks / clusters of
    // cloud with open lanes between them. Multiplicative over the whole
    // system, not just the edge: a core where the clump field is high stays
    // dense, while a low clump region opens a clear gap, and the 0.45..1.55
    // range keeps the mean coverage unchanged (ClusterStrength = 0 disables
    // the modulation and leaves smooth systems).
    float clump = 1.0 + ((w.cluster - 0.5) * (2.0 * _CldClusterStrength));
    float amountEff = saturate(amount * clump);

    float localAmount = pow(amountEff, 0.60);
    float fillMax = lerp(1.14, 0.85, saturate(w.type)) + (0.16 * storm);
    // Deep cores of strong systems close into an overcast shield: from orbit
    // they read as solid white cloud masses instead of 2.5 km confetti, while
    // the fringe stays a field of separate puffs.
    float core = smoothstep(0.55, 0.92, amountEff);
    fillMax = lerp(fillMax, 1.38, core);
    float localCovBase = min(1.18, localAmount * env * fillMax);
    // The morph factor can lift a column by at most ~1.6x; reject the rest
    // before the 3D texture fetches (the old plain <= 0.004 test).
    if (localCovBase <= 0.0025)
    {
        return 0.0;
    }

    // Two shape octaves on non-commensurate lattices (1 : 1.93): the 4.8 km
    // cumulus masses from the tile (default profile) and ~2.5 km puffs from the
    // second sample break tiling and give a real size hierarchy. A gentle
    // radial flatten (0.90) keeps a cloud's footprint coherent with height
    // so gaps between puffs stay open.
    const float kVerticalFlatten = 0.90;
    float3 bodyPos = mul(_CldWorldToBody, float4(posRel, 1.0)).xyz;
    float3 shapeBody = bodyPos * kVerticalFlatten;
    // Zonal unit tangent around the body's +Y spin axis: the direction the
    // rigid wind rotation carries the field. Its length is sin(colatitude),
    // so the shear vanishes at the poles exactly as the zonal wind speed does.
    float3 zonal = float3(bodyPos.z, 0.0, -bodyPos.x) / max(r, 1e-3);
    // Vertical wind shear: the cloud top leads its base. Sampling the field
    // upwind by h * shear makes the features themselves lean downwind. The
    // offset relaxes to a bounded steady lean in PlanetCloudsView and is never
    // wrapped (the tile is periodic in lattice space, not along zonal, so
    // wrapping the zonal offset would pop).
    float3 shear = zonal * (_CldShapeShearMeters * h);
    float3 shapeCoord = ((shapeBody - shear) + _CldWindOffset) * _CldShapeFreq;
    float4 shape = SAMPLE_TEXTURE3D_LOD(_CldShapeTex, sampler_CldShapeTex, shapeCoord, shapeLod);
    // Second shape octave (~1.93x finer cumulus masses): sampled in a frame
    // that rotates slightly faster around +Y than the base field, so the two
    // lattices slide past each other continuously — puffs grow on the
    // windward side of a mass and dissolve on the leeward side. No cross-fade
    // of unrelated shapes and no back-and-forth warp.
    float3 shape2Body = CloudRotateY(shapeBody - shear, _CldShape2Rot.x, _CldShape2Rot.y);
    float3 shapeCoord2 = (shape2Body + (_CldWindOffset * 1.37) + float3(131.0, 71.0, 197.0))
        * (_CldShapeFreq * 1.93);
    float4 shape2 = SAMPLE_TEXTURE3D_LOD(_CldShapeTex, sampler_CldShapeTex, shapeCoord2, shapeLod + 0.5);

    // Advected local growth/decay: the Worley channels of the drifting second
    // octave modulate this column's local coverage. Because the field
    // translates with the layer, each patch thickens and thins in sequence
    // (a travelling wave) instead of a planet-wide in-place pulse. The mix is
    // zero-centred around the baked channel mean (~0.48) and clamped so the
    // mean coverage stays put.
    float evolve = ((shape2.g - 0.48) * 0.55)
        + ((shape2.b - 0.48) * 0.30)
        + ((shape2.a - 0.48) * 0.15);
    // The evolution wave lives on the 2.5 km second octave; at orbital LOD it
    // is a sub-pixel modulation that punched coverage-scale holes, so fade it
    // with the same blur factor as the shape thresholding.
    float evolveStrength = _CldEvolutionStrength * (1.0 - shapeBlur);
    float localCov = min(1.18,
        localCovBase * (1.0 + clamp(evolve * evolveStrength, -0.38, 0.38)));
    if (localCov <= 0.004)
    {
        return 0.0;
    }

    // R is rank-equalised to uniform [0,1] at bake time. The blend of two
    // uniforms has std ~0.22; stretching it by 1.33 restores uniform-like
    // coverage so thresholding at (1 - localCov) fills ~localCov of the cell.
    const float kShapeOctaveMix = 0.32;
    float shapeBlend = (shape.r * (1.0 - kShapeOctaveMix)) + (shape2.r * kShapeOctaveMix);
    float normShape = saturate(((shapeBlend - 0.5) * 1.33) + 0.5);

    float detailFbm = 0.5;
    if (withDetail)
    {
        // Detail drifts a little faster again than the base field, in the same
        // rotated sampling frame and with the same vertical shear.
        float3 detailBody = CloudRotateY(bodyPos - (zonal * (_CldShapeShearMeters * h)),
            _CldDetailRot.x, _CldDetailRot.y);
        float3 detailCoord = (detailBody + _CldDetailWindOffset) * _CldDetailFreq;
        float4 det = SAMPLE_TEXTURE3D_LOD(_CldDetailTex, sampler_CldDetailTex, detailCoord, detailLod);
        detailFbm = dot(det.rgb, float3(0.57, 0.29, 0.14));

        // Billows: the 100-500 m detail field wrinkles the iso-surface itself,
        // not only its rim, so tops are bumpy instead of reading as smooth
        // puddles. The amplitude is deliberately moderate and band-limited by
        // detailLod: a strong wrinkle turns into pixel-sized pitting as soon as
        // the 50-150 m Worley cells approach the pixel/step footprint (the old
        // 0.75 amplitude was the salt-and-pepper "вкрапления" at ground level).
        normShape = saturate(normShape + ((detailFbm - 0.485) * 0.36));
    }

    float threshold = 1.0 - localCov;
    float shapeDensity = saturate((normShape - threshold) / max(0.02, localCov));
    shapeDensity *= saturate(localCov * 1.15);

    if (withDetail)
    {
        // Wisps: thin bases and edges are eaten away; dense cores survive. A
        // cellular column erodes a little more than a stratiform deck.
        float topWeight = lerp(0.30, 1.0, saturate((hn - 0.20) / 0.80));
        float edgeWeight = 1.0 - saturate(shapeDensity * 1.6);
        float typeWeight = lerp(0.85, 1.12, w.type);
        float erode = _CldDetailErosion * typeWeight
            * (0.16 + (0.42 * topWeight) + (0.42 * edgeWeight))
            * (1.0 - detailFbm) * 0.50;
        erode = saturate(erode);
        shapeDensity = saturate((shapeDensity - erode) / max(0.001, 1.0 - erode));
    }

    // Soft optical skirt: density ramps in gently at the cloud boundary instead
    // of switching on linearly, so silhouettes stay wispy and stop quantising
    // onto the ray-march step shells.
    float detailDensity = shapeDensity * shapeDensity * (3.0 - (2.0 * shapeDensity));

    // Far-LOD density: continuous filled coverage instead of the hard shape
    // threshold that punched holes in every mid-coverage region. Close-up
    // (40-100 km) it is textured by the resolved 3D shape value (normShape,
    // no zero-cut holes); from orbit the shape octaves are sub-pixel and the
    // same slot is driven by the band-limited fixed-cell macro noise. The
    // light march (withDetail == false) uses the smooth column coverage only,
    // so the self-shadow follows the synoptic thickness instead of embossing
    // the noise into dark creases.
    float smoothDensity = detailDensity;
    if (shapeBlur > 0.001)
    {
        float farCov = localCov;
        if (withDetail)
        {
            float noise = (normShape - 0.5) * 0.65;
            if (macroMix > 0.001)
            {
                float macroNoise = CldEarthMacroNoise(shapeBody - shear, shapeLod) * 0.95;
                noise = lerp(noise, macroNoise, macroMix);
            }
            farCov += noise;
        }
        float farDensity = smoothstep(0.08, 1.00, farCov);
        smoothDensity = lerp(detailDensity, farDensity, shapeBlur);
    }
    return smoothDensity;
}



float CldEarthDensity(float3 posRel, float shapeLod, float detailLod, float weatherLod, bool withDetail)
{
    CldEarthWeather w = CldEarthSampleWeather(posRel, weatherLod);
    // Single-point consumers (underwater sky window, ground cloud shadows)
    // keep the original thresholded field; the orbital blur is for the view
    // and self-shadow march, which compute it from the actual pixel footprint.
    return CldEarthDensityWithWeather(posRel, w, shapeLod, detailLod, withDetail, 0.0, 0.0);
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
        float density = CldEarthDensityWithWeather(samplePosition, w, 2.0, 6.0, false, 0.0, 0.0);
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
