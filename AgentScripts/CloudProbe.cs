using System;
using System.Globalization;
using System.Text;
using Galilego.Core;
using Galilego.Universe;
using UnityEngine;

// Play-mode diagnostics for the cloud system. Lives outside Assets/.
//   unity command run_script --file AgentScripts/CloudProbe.cs --entry CloudProbe.Report
public static class CloudProbe
{
    public static string Report()
    {
        SimulationRunner runner = UnityEngine.Object.FindAnyObjectByType<SimulationRunner>();
        if (runner == null || runner.SystemState == null)
        {
            return "NO RUNNER";
        }

        OrbitingBody terra = null;
        foreach (OrbitingBody b in runner.SystemState.AllBodies)
        {
            if (b.Name == "Terra")
            {
                terra = b;
                break;
            }
        }

        if (terra == null)
        {
            return "NO TERRA";
        }

        var sb = new StringBuilder();
        sb.Append("Terra R=").Append(terra.Radius.ToString("F0", CultureInfo.InvariantCulture));
        if (terra.Clouds != null)
        {
            CloudProfile c = terra.Clouds;
            sb.Append(" clouds=").Append(c.BottomAltitudeMeters.ToString("F0", CultureInfo.InvariantCulture))
                .Append("..").Append(c.TopAltitudeMeters.ToString("F0", CultureInfo.InvariantCulture))
                .Append("m style=").Append(c.NoiseStyle)
                .Append(" coverage=").Append(c.Coverage.ToString("F3", CultureInfo.InvariantCulture));
        }

        // Sample terrain height globally.
        var terrain = terra.Terrain as HeightfieldTerrain;
        if (terrain != null)
        {
            float maxH = float.MinValue;
            float minH = float.MaxValue;
            double maxLat = 0d, maxLon = 0d;
            int n = 0;
            for (int lat = -86; lat <= 86; lat += 2)
            {
                for (int lon = 0; lon < 360; lon += 2)
                {
                    double h = terrain.GetHeightMeters(terra, lat * Math.PI / 180d, lon * Math.PI / 180d);
                    if (h > maxH) { maxH = (float)h; maxLat = lat; maxLon = lon; }
                    if (h < minH) { minH = (float)h; }
                    n++;
                }
            }

            sb.Append(" terrainMax=").Append(maxH.ToString("F0", CultureInfo.InvariantCulture))
                .Append("m@").Append(maxLat.ToString("F0", CultureInfo.InvariantCulture)).Append(",")
                .Append(maxLon.ToString("F0", CultureInfo.InvariantCulture))
                .Append(" terrainMin=").Append(minH.ToString("F0", CultureInfo.InvariantCulture)).Append("m");
        }

        sb.Append(" | Sun=").Append(FormatVec(Shader.GetGlobalVector("_SunLightColor")))
            .Append(" SkyAmbient=").Append(FormatVec(Shader.GetGlobalVector("_SkyAmbientColor")))
            .Append(" _SkyAmbient=").Append(Shader.GetGlobalFloat("_SkyAmbient").ToString("F4", CultureInfo.InvariantCulture))
            .Append(" _TerrainSun=").Append(Shader.GetGlobalFloat("_TerrainSun").ToString("F4", CultureInfo.InvariantCulture))
            .Append(" _TerrainRadianceScale=").Append(Shader.GetGlobalFloat("_TerrainRadianceScale").ToString("F4", CultureInfo.InvariantCulture))
            .Append(" _EyeGain=").Append(Shader.GetGlobalFloat("_EyeGain").ToString("F4", CultureInfo.InvariantCulture))
            .Append(" _CldIntensity=").Append(Shader.GetGlobalFloat("_CldIntensity").ToString("F5", CultureInfo.InvariantCulture))
            .Append(" _CldSunColor=").Append(FormatVec(Shader.GetGlobalVector("_CldSunColor")))
            .Append(" _CldSkyAmbient=").Append(FormatVec(Shader.GetGlobalVector("_CldSkyAmbient")))
            .Append(" dayFactor=").Append(FormatVec(Shader.GetGlobalVector("_CldSunDirWS")));

        return sb.ToString();
    }

    private static string FormatVec(Vector4 v)
    {
        return string.Format(CultureInfo.InvariantCulture, "({0:F3},{1:F3},{2:F3})", v.x, v.y, v.z);
    }
}
