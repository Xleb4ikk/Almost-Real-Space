using System;
using System.Text;
using UnityEditor;
using UnityEngine;
using Galilego.Universe;
using Galilego.Universe.EditorTools;

// Bake the body-fixed macro normal for the non-lunar heightfield bodies.
//   unity command run_script --file AgentScripts/BakeTerrainMacros.cs --entry BakeTerrainMacros.Run
public static class BakeTerrainMacros
{
    public static string Run()
    {
        var sb = new StringBuilder();
        BodyAuthoring[] bodies = UnityEngine.Object.FindObjectsByType<BodyAuthoring>(
            FindObjectsInactive.Include);
        foreach (BodyAuthoring body in bodies)
        {
            TerrainProfileAsset asset = body.TerrainPreset;
            if (asset == null || asset.Profile == null)
            {
                continue;
            }

            if (body.name != "Terra" && body.name != "Metus")
            {
                continue;
            }

            if (asset.Profile.Lunar != null && asset.Profile.Lunar.Enabled)
            {
                continue;
            }

            TerrainMacroNormalBaker.BakeOne(body, asset);
            sb.Append(body.name).Append(": ")
                .Append(asset.Profile.MacroNormal != null ? "normal ok" : "NORMAL NULL")
                .Append("; ");
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return sb.ToString();
    }
}
