using UnityEditor;
using UnityEngine;

// Editor-side maintenance helpers for the cloud pass. Lives outside Assets/.
public static class CloudTools
{
    public static string Reimport()
    {
        AssetDatabase.ImportAsset("Assets/_Project/Shaders/GalilegoCloudField.hlsl", ImportAssetOptions.ForceUpdate);
        AssetDatabase.ImportAsset("Assets/_Project/Shaders/PlanetClouds.shader", ImportAssetOptions.ForceUpdate);
        AssetDatabase.ImportAsset("Assets/_Project/Shaders/GalilegoSkyRadiance.hlsl", ImportAssetOptions.ForceUpdate);
        AssetDatabase.ImportAsset("Assets/_Project/Profiles/Clouds/EarthClouds.asset", ImportAssetOptions.ForceUpdate);
        AssetDatabase.Refresh();
        return "reimported";
    }
}
