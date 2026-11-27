using System;
using UnityEditor;
using UnityEngine;
using Galilego.Universe;

// Authoring pass for the mountain look. Outside Assets/ so it never imports.
//   unity command run_script --file AgentScripts/TuneTerrain.cs --entry TuneTerrain.Apply
public static class TuneTerrain
{
    const string TerraPath = "Assets/_Project/Profiles/Terrain/EarthLike_Perlin.asset";
    const string MarsPath = "Assets/_Project/Profiles/Terrain/MarsLike_Metus.asset";
    const string FlatNormalPath = "Assets/_Project/Textures/Terrain/Lunar/regolith_flat_normal.png";
    const string RockNormalPath = "Assets/_Project/Textures/Terrain/Lunar/regolith_rock_normal.png";

    public static string Apply()
    {
        TerrainProfileAsset terraAsset = AssetDatabase.LoadAssetAtPath<TerrainProfileAsset>(TerraPath);
        TerrainProfileAsset marsAsset = AssetDatabase.LoadAssetAtPath<TerrainProfileAsset>(MarsPath);
        if (terraAsset == null || marsAsset == null)
        {
            return "profile missing";
        }

        TerrainProfile terra = terraAsset.Profile;
        TerrainProfile mars = marsAsset.Profile;

        // --- Terra: geology = mountain belts, not isolated cones -----------------
        // The d412628 continent/ocean model is kept; only the relief-shaping knobs move.
        terra.RidgedMode = 0;
        terra.RidgedMix = 0.55;
        terra.PlainFrequency = 4.0;
        terra.PlainMix = 0.85;
        terra.PlainSharpness = 0.3;
        terra.PlainElevation = 0.05;
        terra.OrogenyFrequency = 3.0;
        terra.OrogenyFloor = 0.3;
        terra.OrogenyGain = 0.7;
        terra.OrogenySharpness = 0.3;
        terra.BeachShelfWidth = 0.02;
        terra.BeachShelfWidthMaxScale = 8.0;
        terra.BeachShelfMaxHeightMeters = 400.0;
        terra.DetailMix = 0.015;
        terra.DetailFrequency = 1500.0;
        terra.DetailOctaves = 6;
        // Orbit colour: the biome mask kept the lowlands in large saturated green/tan
        // patches. The mountain geometry/normal is unaffected; only the band noise and
        // the small mottling are calmed so the relief reads instead of the palette.
        terra.ColorNoiseStrength = 0.05;
        terra.ColorDetailStrength = 0.08;

        Texture2D flatNormal = AssetDatabase.LoadAssetAtPath<Texture2D>(FlatNormalPath);
        Texture2D rockNormal = AssetDatabase.LoadAssetAtPath<Texture2D>(RockNormalPath);
        terra.TextureDetailNormal = flatNormal;
        terra.TextureDetailNormalSteep = rockNormal;
        terra.DetailNormalStrength = 0.3f;

        // --- Metus: keep the Martian landforms, restore their scale ---------------
        // 25 km = 1.77x the proportional 14.16 km. The volcanoes, the canyon and the
        // dichotomy are the mountains here; generic ridged noise is not used at all.
        mars.AmplitudeMeters = 25000.0;
        mars.TextureLow = null;
        mars.TextureMid = null;
        mars.TextureHigh = null;
        mars.TextureSteep = null;
        mars.TextureOcclusion = null;
        mars.TextureDetailNormal = flatNormal;
        mars.TextureDetailNormalSteep = rockNormal;
        mars.DetailNormalStrength = 0.35f;
        mars.DetailAlbedoMean = 0f;
        // Mars is a dust/rock world: the red palette is the albedo, the slope bands
        // are rock, and the high dust stays bright.
        mars.ColorRockSlopeTan = 0.45;
        mars.ColorRockSlopeWidth = 0.15;
        mars.ColorRockHeightMin = 0.05;

        EditorUtility.SetDirty(terraAsset);
        EditorUtility.SetDirty(marsAsset);
        AssetDatabase.SaveAssets();

        return "Terra: plain " + terra.PlainFrequency + "/" + terra.PlainMix
            + " orogeny " + terra.OrogenyFrequency + "/" + terra.OrogenyFloor
            + " beach " + terra.BeachShelfWidth + "x" + terra.BeachShelfWidthMaxScale
            + " detail " + terra.DetailMix + "@" + terra.DetailFrequency
            + " normal " + (flatNormal != null) + "/" + (rockNormal != null)
            + " | Metus amp " + mars.AmplitudeMeters
            + " textures " + (mars.TextureLow == null ? "palette" : "textures")
            + " normal " + (flatNormal != null) + "/" + (rockNormal != null);
    }
}
