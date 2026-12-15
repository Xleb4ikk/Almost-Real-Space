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
                .Append(" coverage=").Append(c.Coverage.ToString("F3", CultureInfo.InvariantCulture))
                .Append(" yaw=").Append(c.WeatherLongitudeOffsetDegrees.ToString("F1", CultureInfo.InvariantCulture))
                .Append(" res=").Append(c.WeatherTextureResolution)
                .Append(" wcell=").Append(c.EarthWeatherCellKm.ToString("F0", CultureInfo.InvariantCulture));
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

        var sky = UnityEngine.Object.FindAnyObjectByType<SkyEnvironment>();
        if (sky != null)
        {
            sb.Append(" sunEl=").Append(sky.SunElevationDeg.ToString("F1", CultureInfo.InvariantCulture))
                .Append(" day=").Append(sky.DayFactor.ToString("F2", CultureInfo.InvariantCulture))
                .Append(" sunOcc=").Append(sky.SunOcclusion.ToString("F2", CultureInfo.InvariantCulture));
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
            .Append(" dayFactor=").Append(FormatVec(Shader.GetGlobalVector("_CldSunDirWS")))
            .Append(" | shapeTexel=").Append(Shader.GetGlobalFloat("_CldShapeTexelWorldSize").ToString("F1", CultureInfo.InvariantCulture))
            .Append(" detailTexel=").Append(Shader.GetGlobalFloat("_CldDetailTexelWorldSize").ToString("F1", CultureInfo.InvariantCulture))
            .Append(" weatherTexel=").Append(Shader.GetGlobalFloat("_CldWeatherTexelWorldSize").ToString("F1", CultureInfo.InvariantCulture))
            .Append(" shapeFreq=").Append(Shader.GetGlobalFloat("_CldShapeFreq").ToString("F6", CultureInfo.InvariantCulture))
            .Append(" detailFreq=").Append(Shader.GetGlobalFloat("_CldDetailFreq").ToString("F6", CultureInfo.InvariantCulture))
            .Append(" cldExt=").Append(Shader.GetGlobalFloat("_CldExtinction").ToString("F4", CultureInfo.InvariantCulture))
            .Append(" cldErosion=").Append(Shader.GetGlobalFloat("_CldDetailErosion").ToString("F3", CultureInfo.InvariantCulture))
            .Append(" cldSteps=").Append(Shader.GetGlobalFloat("_CldStepCount").ToString("F1", CultureInfo.InvariantCulture))
            .Append(" cldNoiseStyle=").Append(Shader.GetGlobalFloat("_CldNoiseStyle").ToString("F1", CultureInfo.InvariantCulture));

        return sb.ToString();
    }

    public static string WeatherStats()
    {
        var view = UnityEngine.Object.FindAnyObjectByType<PlanetCloudsView>();
        if (view == null)
        {
            return "NO CLOUD VIEW";
        }

        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var wt = typeof(PlanetCloudsView).GetField("weatherTex", flags)?.GetValue(view) as Cubemap;
        var st = typeof(PlanetCloudsView).GetField("shapeTex", flags)?.GetValue(view) as Texture3D;
        var dt = typeof(PlanetCloudsView).GetField("detailTex", flags)?.GetValue(view) as Texture3D;
        var sb = new StringBuilder();
        if (wt != null)
        {
            var vals = new float[4][];
            int n = wt.width * wt.height * 6;
            for (int c = 0; c < 4; c++) vals[c] = new float[n];
            int k = 0;
            for (int face = 0; face < 6; face++)
            {
                Color[] px = wt.GetPixels((CubemapFace)face);
                for (int i = 0; i < px.Length; i++, k++)
                {
                    vals[0][k] = px[i].r;
                    vals[1][k] = px[i].g;
                    vals[2][k] = px[i].b;
                    vals[3][k] = px[i].a;
                }
            }

            string[] names = { "cov", "depth", "cluster", "type" };
            for (int c = 0; c < 4; c++)
            {
                float sum = 0f, min = 1e9f, max = -1e9f;
                foreach (float v in vals[c]) { sum += v; if (v < min) min = v; if (v > max) max = v; }
                sb.Append(names[c]).Append(": mean=").Append((sum / n).ToString("F3", CultureInfo.InvariantCulture))
                    .Append(" min=").Append(min.ToString("F3", CultureInfo.InvariantCulture))
                    .Append(" max=").Append(max.ToString("F3", CultureInfo.InvariantCulture)).Append("; ");
            }

            foreach (float cov in new[] { 0.25f, 0.5f, 0.68f, 0.8f })
            {
                int cloudy = 0, deep = 0;
                for (int i = 0; i < n; i++)
                {
                    if (vals[0][i] > 1f - cov) cloudy++;
                    if (vals[0][i] > 1f - cov && vals[1][i] > 0.5f) deep++;
                }

                sb.Append("cover@").Append(cov.ToString("F2", CultureInfo.InvariantCulture)).Append("=")
                    .Append(((float)cloudy / n).ToString("F3", CultureInfo.InvariantCulture))
                    .Append("(deep=").Append(((float)deep / n).ToString("F3", CultureInfo.InvariantCulture)).Append(") ");
            }
        }

        AppendTexStats(sb, "shape", st);
        AppendTexStats(sb, "detail", dt);
        if (dt != null)
        {
            double sum = 0, sum2 = 0; float mn = 1e9f, mx = -1e9f;
            foreach (Color c in dt.GetPixels())
            {
                float v = (c.r * 0.57f) + (c.g * 0.29f) + (c.b * 0.14f);
                sum += v; sum2 += v * v; if (v < mn) mn = v; if (v > mx) mx = v;
            }
            double mean = sum / dt.GetPixels().Length;
            double std = System.Math.Sqrt(System.Math.Max(0, (sum2 / dt.GetPixels().Length) - (mean * mean)));
            sb.Append("detailFbm: mean=").Append(mean.ToString("F3", CultureInfo.InvariantCulture))
                .Append(" std=").Append(std.ToString("F3", CultureInfo.InvariantCulture))
                .Append(" min=").Append(mn.ToString("F3", CultureInfo.InvariantCulture))
                .Append(" max=").Append(mx.ToString("F3", CultureInfo.InvariantCulture)).Append("; ");
        }
        return sb.ToString();
    }

    private static void AppendTexStats(StringBuilder sb, string label, Texture3D tex)
    {
        if (tex == null) { sb.Append(label).Append("=null; "); return; }
        Color[] px = tex.GetPixels();
        float rSum = 0f, rMin = 1e9f, rMax = -1e9f, rAbove55 = 0f, rAbove35 = 0f;
        foreach (Color c in px)
        {
            rSum += c.r; if (c.r < rMin) rMin = c.r; if (c.r > rMax) rMax = c.r;
            if (c.r > 0.55f) rAbove55 += 1f;
            if (c.r > 0.35f) rAbove35 += 1f;
        }

        sb.Append(label).Append(": R mean=").Append((rSum / px.Length).ToString("F3", CultureInfo.InvariantCulture))
            .Append(" min=").Append(rMin.ToString("F3", CultureInfo.InvariantCulture))
            .Append(" max=").Append(rMax.ToString("F3", CultureInfo.InvariantCulture))
            .Append(" >0.55=").Append((rAbove55 / px.Length).ToString("F2", CultureInfo.InvariantCulture))
            .Append(" >0.35=").Append((rAbove35 / px.Length).ToString("F2", CultureInfo.InvariantCulture)).Append("; ");
    }

    public static string WeatherGrid()
    {
        SimulationRunner runner = UnityEngine.Object.FindAnyObjectByType<SimulationRunner>();
        var view = UnityEngine.Object.FindAnyObjectByType<PlanetCloudsView>();
        if (runner == null || view == null) return "NO RUNNER/VIEW";
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var wt = typeof(PlanetCloudsView).GetField("weatherTex", flags)?.GetValue(view) as Cubemap;
        OrbitingBody terra = null;
        foreach (OrbitingBody b in runner.SystemState.AllBodies) if (b.Name == "Terra") terra = b;
        if (wt == null || terra == null) return "NO TEX";
        double t = runner.TimeSeconds;
        Quaternion inv = Quaternion.Inverse(FloatingOrigin.RenderRotation(terra.GetVisualOrientation(t)));
        var sb = new StringBuilder();
        for (int lat = -60; lat <= 60; lat += 15)
        {
            sb.Append("lat").Append(lat.ToString("+0;-0", CultureInfo.InvariantCulture)).Append(": ");
            for (int lon = 0; lon < 360; lon += 20)
            {
                terra.GetSurfaceState(lat, lon, 1000d, t, out Vector3d wp, out _);
                terra.EvaluateWorldState(t, out Vector3d bp, out _);
                Vector3 dir = inv * AstroFrame.ToSimulation((wp - bp).Normalized);
                float cov = SampleWeatherCov(wt, dir, out float depth, out float cluster, out float type);
                sb.Append((cov * 100f).ToString("F0", CultureInfo.InvariantCulture).PadLeft(3)).Append(' ');
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    public static string LaunchCandidates()
    {
        SimulationRunner runner = UnityEngine.Object.FindAnyObjectByType<SimulationRunner>();
        var view = UnityEngine.Object.FindAnyObjectByType<PlanetCloudsView>();
        if (runner == null || view == null) return "NO RUNNER/VIEW";
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var wt = typeof(PlanetCloudsView).GetField("weatherTex", flags)?.GetValue(view) as Cubemap;
        OrbitingBody terra = null;
        foreach (OrbitingBody b in runner.SystemState.AllBodies) if (b.Name == "Terra") terra = b;
        if (wt == null || terra == null) return "NO TEX";
        double t = runner.TimeSeconds;
        Quaternion inv = Quaternion.Inverse(FloatingOrigin.RenderRotation(terra.GetVisualOrientation(t)));
        terra.EvaluateWorldState(t, out Vector3d bp, out _);
        var sb = new StringBuilder();
        terra.GetSurfaceState(-6.36, 240, 1000d, t, out Vector3d tw, out _);
        Vector3 tdir = inv * AstroFrame.ToSimulation((tw - bp).Normalized);
        sb.Append("testDir=").Append(tdir.ToString("F3")).Append(" lon=")
            .Append((Mathf.Atan2(tdir.y, tdir.x) * Mathf.Rad2Deg).ToString("F1", CultureInfo.InvariantCulture))
            .Append(" lat=").Append((Mathf.Asin(tdir.z) * Mathf.Rad2Deg).ToString("F1", CultureInfo.InvariantCulture)).Append('\n');
        for (int lon = 0; lon < 360; lon += 10)
        {
            float sum = 0f, sumMod = 0f, min = 9f, max = -1f;
            int n = 0;
            for (int dlat = -3; dlat <= 3; dlat += 2)
            {
                for (int dlon = -3; dlon <= 3; dlon += 2)
                {
                    terra.GetSurfaceState(-6.36 + dlat, lon + dlon, 1000d, t, out Vector3d wp, out _);
                    Vector3 dir = inv * AstroFrame.ToSimulation((wp - bp).Normalized);
                    float cov = SampleWeatherCov(wt, dir, out float depth, out float cluster, out float type);
                    sum += cov; if (cov < min) min = cov; if (cov > max) max = cov;
                    // "moderate" cloudiness is where broken cumulus fields look best.
                    if (cov > 0.15f && cov < 0.65f) sumMod += 1f;
                    n++;
                }
            }

            sb.Append("lon").Append(lon.ToString(CultureInfo.InvariantCulture))
                .Append(": mean=").Append((sum / n).ToString("F2", CultureInfo.InvariantCulture))
                .Append(" min=").Append(min.ToString("F2", CultureInfo.InvariantCulture))
                .Append(" max=").Append(max.ToString("F2", CultureInfo.InvariantCulture))
                .Append(" mod=").Append((sumMod / n).ToString("F2", CultureInfo.InvariantCulture)).Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>Exact launch-latitude weather cover vs body longitude (for yaw tuning).</summary>
    public static string LaunchScan()
    {
        SimulationRunner runner = UnityEngine.Object.FindAnyObjectByType<SimulationRunner>();
        var view = UnityEngine.Object.FindAnyObjectByType<PlanetCloudsView>();
        if (runner == null || view == null) return "NO RUNNER/VIEW";
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var wt = typeof(PlanetCloudsView).GetField("weatherTex", flags)?.GetValue(view) as Cubemap;
        OrbitingBody terra = null;
        foreach (OrbitingBody b in runner.SystemState.AllBodies) if (b.Name == "Terra") terra = b;
        if (wt == null || terra == null) return "NO TEX";
        double t = runner.TimeSeconds;
        Quaternion inv = Quaternion.Inverse(FloatingOrigin.RenderRotation(terra.GetVisualOrientation(t)));
        terra.EvaluateWorldState(t, out Vector3d bp, out _);
        var sb = new StringBuilder();
        sb.Append("yaw=").Append(terra.Clouds.WeatherLongitudeOffsetDegrees.ToString("F2", CultureInfo.InvariantCulture)).Append('\n');
        for (int lon = 0; lon < 360; lon += 2)
        {
            terra.GetSurfaceState(-6.36, lon, 1000d, t, out Vector3d wp, out _);
            Vector3 dir = inv * AstroFrame.ToSimulation((wp - bp).Normalized);
            float cov = SampleWeatherCov(wt, dir, out float depth, out float cluster, out float type);
            if (cov >= 0.45f && cov <= 0.72f)
            {
                sb.Append(lon.ToString(CultureInfo.InvariantCulture)).Append(':')
                    .Append(cov.ToString("F2", CultureInfo.InvariantCulture)).Append(' ')
                    .Append("d").Append(depth.ToString("F1", CultureInfo.InvariantCulture))
                    .Append(" cl").Append(cluster.ToString("F1", CultureInfo.InvariantCulture))
                    .Append(" ty").Append(type.ToString("F1", CultureInfo.InvariantCulture)).Append('\n');
            }
        }

        return sb.ToString();
    }

    private static Vector3 FaceDir(int face, float u, float v)
    {
        switch (face)
        {
            case 0: return new Vector3(1f, -v, -u);
            case 1: return new Vector3(-1f, -v, u);
            case 2: return new Vector3(u, 1f, v);
            case 3: return new Vector3(u, -1f, -v);
            case 4: return new Vector3(u, -v, 1f);
            default: return new Vector3(-u, -v, -1f);
        }
    }

    private static float SampleWeatherCov(Cubemap tex, Vector3 dir, out float depth, out float cluster, out float type)
    {
        dir.Normalize();
        float ax = Mathf.Abs(dir.x), ay = Mathf.Abs(dir.y), az = Mathf.Abs(dir.z);
        int face; float u, v;
        if (ax >= ay && ax >= az)
        {
            if (dir.x >= 0f) { face = 0; u = -dir.z / ax; v = -dir.y / ax; }
            else { face = 1; u = dir.z / ax; v = -dir.y / ax; }
        }
        else if (ay >= ax && ay >= az)
        {
            if (dir.y >= 0f) { face = 2; u = dir.x / ay; v = dir.z / ay; }
            else { face = 3; u = dir.x / ay; v = -dir.z / ay; }
        }
        else
        {
            if (dir.z >= 0f) { face = 4; u = dir.x / az; v = -dir.y / az; }
            else { face = 5; u = -dir.x / az; v = -dir.y / az; }
        }

        int res = tex.width;
        int px = Mathf.Clamp(Mathf.FloorToInt((((u * 0.5f) + 0.5f) * res)), 0, res - 1);
        int py = Mathf.Clamp(Mathf.FloorToInt((((v * 0.5f) + 0.5f) * res)), 0, res - 1);
        Color c = tex.GetPixel((CubemapFace)face, px, py);
        depth = c.g; cluster = c.b; type = c.a;
        return c.r;
    }

    public static string FindCloudySpot()
    {
        SimulationRunner runner = UnityEngine.Object.FindAnyObjectByType<SimulationRunner>();
        var view = UnityEngine.Object.FindAnyObjectByType<PlanetCloudsView>();
        if (runner == null || view == null) return "NO RUNNER/VIEW";
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var wt = typeof(PlanetCloudsView).GetField("weatherTex", flags)?.GetValue(view) as Cubemap;
        if (wt == null) return "NO WEATHER";
        OrbitingBody terra = null;
        foreach (OrbitingBody b in runner.SystemState.AllBodies) if (b.Name == "Terra") terra = b;
        if (terra == null) return "NO TERRA";
        double t = runner.TimeSeconds;
        Quaternion bodyRot = FloatingOrigin.RenderRotation(terra.GetVisualOrientation(t));
        Quaternion inv = Quaternion.Inverse(bodyRot);
        float bestScore = -1f; double bestLat = 0, bestLon = 0; float bestCov = 0, bestDepth = 0, bestType = 0, bestCluster = 0;
        var sb = new StringBuilder();
        for (int lat = -60; lat <= 60; lat += 15)
        {
            for (int lon = 0; lon < 360; lon += 15)
            {
                terra.GetSurfaceState(lat, lon, 1000d, t, out Vector3d wp, out _);
                terra.EvaluateWorldState(t, out Vector3d bp, out _);
                Vector3d radialAstro = (wp - bp).Normalized;
                Vector3 radialSim = AstroFrame.ToSimulation(radialAstro);
                Vector3 dir = inv * radialSim;
                float cov = SampleWeatherCov(wt, dir, out float depth, out float cluster, out float type);
                // Prefer a spot with lots of cloud around the centre and at 0-30 deg latitude.
                if (cov > bestScore && Mathf.Abs(lat) <= 30)
                {
                    bestScore = cov; bestLat = lat; bestLon = lon; bestCov = cov; bestDepth = depth; bestType = type; bestCluster = cluster;
                }
            }
        }

        sb.Append("best lat=").Append(bestLat.ToString("F0", CultureInfo.InvariantCulture))
            .Append(" lon=").Append(bestLon.ToString("F0", CultureInfo.InvariantCulture))
            .Append(" cov=").Append(bestCov.ToString("F3", CultureInfo.InvariantCulture))
            .Append(" depth=").Append(bestDepth.ToString("F3", CultureInfo.InvariantCulture))
            .Append(" cluster=").Append(bestCluster.ToString("F3", CultureInfo.InvariantCulture))
            .Append(" type=").Append(bestType.ToString("F3", CultureInfo.InvariantCulture));
        // Also report launch spot weather.
        terra.GetSurfaceState(-6.36, 241.87, 500d, t, out Vector3d lw, out _);
        terra.EvaluateWorldState(t, out Vector3d lb, out _);
        Vector3 lr = AstroFrame.ToSimulation((lw - lb).Normalized);
        Vector3 ld = inv * lr;
        float lcov = SampleWeatherCov(wt, ld, out float ldepth, out float lcluster, out float ltype);
        sb.Append(" | launch cov=").Append(lcov.ToString("F3", CultureInfo.InvariantCulture))
            .Append(" depth=").Append(ldepth.ToString("F3", CultureInfo.InvariantCulture))
            .Append(" cluster=").Append(lcluster.ToString("F3", CultureInfo.InvariantCulture))
            .Append(" type=").Append(ltype.ToString("F3", CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    private static float Sample3D(Texture3D tex, Vector3 uvw)
    {
        int res = tex.width;
        // wrap for Repeat textures; clamp for none
        uvw.x = uvw.x - Mathf.Floor(uvw.x);
        uvw.y = uvw.y - Mathf.Floor(uvw.y);
        uvw.z = uvw.z - Mathf.Floor(uvw.z);
        int x = Mathf.Clamp((int)(uvw.x * res), 0, res - 1);
        int y = Mathf.Clamp((int)(uvw.y * res), 0, res - 1);
        int z = Mathf.Clamp((int)(uvw.z * res), 0, res - 1);
        return tex.GetPixel(x, y, z).r;
    }

    private static Color Sample3DColor(Texture3D tex, Vector3 uvw)
    {
        int res = tex.width;
        uvw.x = uvw.x - Mathf.Floor(uvw.x);
        uvw.y = uvw.y - Mathf.Floor(uvw.y);
        uvw.z = uvw.z - Mathf.Floor(uvw.z);
        int x = Mathf.Clamp((int)(uvw.x * res), 0, res - 1);
        int y = Mathf.Clamp((int)(uvw.y * res), 0, res - 1);
        int z = Mathf.Clamp((int)(uvw.z * res), 0, res - 1);
        return tex.GetPixel(x, y, z);
    }

    public static string CoverageEstimate()
    {
        SimulationRunner runner = UnityEngine.Object.FindAnyObjectByType<SimulationRunner>();
        var view = UnityEngine.Object.FindAnyObjectByType<PlanetCloudsView>();
        if (runner == null || view == null) return "NO RUNNER/VIEW";
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var wt = typeof(PlanetCloudsView).GetField("weatherTex", flags)?.GetValue(view) as Cubemap;
        var st = typeof(PlanetCloudsView).GetField("shapeTex", flags)?.GetValue(view) as Texture3D;
        var dt = typeof(PlanetCloudsView).GetField("detailTex", flags)?.GetValue(view) as Texture3D;
        if (wt == null || st == null || dt == null) return "NO TEX";
        OrbitingBody terra = null;
        foreach (OrbitingBody b in runner.SystemState.AllBodies) if (b.Name == "Terra") terra = b;
        if (terra == null) return "NO TERRA";
        CloudProfile c = terra.Clouds;
        float planetR = (float)terra.Radius;
        float bottomR = planetR + (float)c.BottomAltitudeMeters;
        float topR = planetR + (float)c.TopAltitudeMeters;
        float thickness = topR - bottomR;
        float earthScale = planetR / 6371000f;
        float shapeFreq = 1f / Mathf.Max(1f, c.EarthClusterCellKm * 1000f * earthScale);
        float detailFreq = 1f / Mathf.Max(1f, c.EarthDetailCellKm * 1000f * earthScale);
        float sigmaExt = c.Extinction;
        float cover = c.Coverage;
        float erosion = c.DetailErosion;

        // Sample 1500 uniform body-frame directions (Fibonacci sphere) as vertical columns.
        int N = 1500;
        int V = 40;
        float sumAlpha = 0f, fracAlpha50 = 0f, fracAny = 0f, fracCloudCol = 0f, sumTop = 0f;
        int bins = 6;
        float[] binSumAlpha = new float[bins];
        float[] binSumOpq = new float[bins];
        int[] binCount = new int[bins];
        for (int i = 0; i < N; i++)
        {
            float z = 1f - (2f * (i + 0.5f) / N);
            float rr = Mathf.Sqrt(Mathf.Max(0f, 1f - z * z));
            float phi = i * 2.39996323f;
            Vector3 dir = new Vector3(Mathf.Cos(phi) * rr, Mathf.Sin(phi) * rr, z);
            float cov = SampleWeatherCov(wt, dir, out float depth, out float cluster, out float type);
            int bin = cov < 0.32f ? 0 : (cov < 0.45f ? 1 : (cov < 0.58f ? 2 : (cov < 0.72f ? 3 : (cov < 0.86f ? 4 : 5))));
            binCount[bin]++;
            float coverCols = Mathf.Min(1f, cover * 1.12f);
            float amount = Mathf.Clamp01((cov - (1f - coverCols)) / Mathf.Max(0.0001f, coverCols));
            if (amount > 0.001f) fracCloudCol += 1f;
            float storm = Mathf.Clamp01((depth - 0.55f) * 2.2f) * Mathf.Clamp01((amount - 0.45f) * 2.0f);
            float dev = Mathf.Clamp01((depth * 0.90f) + (storm * 0.20f) + ((type - 0.5f) * 0.12f));
            float top = Mathf.Lerp(0.34f, 1.00f, Mathf.Pow(dev, 0.92f));
            top = Mathf.Lerp(top * 0.78f, top, Mathf.Clamp01(amount * 1.50f));
            top *= Mathf.Lerp(0.96f, 1.04f, type);
            top = Mathf.Clamp01(top);
            float baseH = 0.015f;
            float clump = 1f + ((cluster - 0.5f) * (2f * Mathf.Clamp01(c.ClusterStrength)));
            float amountEff = Mathf.Clamp01(amount * clump);
            float localAmount = Mathf.Pow(amountEff, 0.60f);
            float fillMax = Mathf.Lerp(1.14f, 0.85f, Mathf.Clamp01(type)) + (0.16f * storm);
            float core = Smooth(0.55f, 0.92f, amountEff);
            fillMax = Mathf.Lerp(fillMax, 1.38f, core);
            sumTop += top;
            float T = 1f;
            float dh = 1f / V;
            for (int v = 1; v < V; v++)
            {
                float h = (v + 0.5f) / V;
                float hn = (h - baseH) / Mathf.Max(1e-4f, top - baseH);
                if (hn <= 0f || hn >= 1f) continue;
                float bottom = Mathf.SmoothStep(0f, 0.001f, h); // smoothstep args in Unity are (from,to,t) reversed order! care
                float shellB = Smooth(0f, c.BottomFeather, h);
                float shellT = 1f - Smooth(1f - c.TopFeather, 1f, h);
                float baseFade = Smooth(0f, 0.10f, hn);
                float puffyTop = 1f - Smooth(0.12f, 1f, hn);
                float flatTop = 1f - Smooth(0.62f, 1f, hn);
                float topFade = Mathf.Lerp(puffyTop, flatTop, Mathf.Clamp01(1f - type));
                float env = shellB * shellT * baseFade * topFade;
                float localCov = Mathf.Min(1.18f, localAmount * env * fillMax);
                if (localCov <= 0.004f) continue;
                // (same formula as shader)
                Vector3 pos = dir * (bottomR + (h * thickness));
                // Base shape is flattened radially by 0.90 (wider than tall) so
                // cloud footprints stay coherent with height.
                Vector3 posShape = pos * 0.90f;
                Vector3 c1 = posShape * shapeFreq;
                float r1 = Sample3D(st, c1);
                Vector3 p2 = posShape + new Vector3(131f, 71f, 197f);
                float r2 = Sample3D(st, p2 * (shapeFreq * 1.93f));
                float normShape = Mathf.Clamp01((((r1 * 0.68f) + (r2 * 0.32f) - 0.5f) * 1.33f) + 0.5f);
                Color det = Sample3DColor(dt, pos * detailFreq);
                float detailFbm = (det.r * 0.57f) + (det.g * 0.29f) + (det.b * 0.14f);
                normShape = Mathf.Clamp01(normShape + ((detailFbm - 0.485f) * 0.75f));
                float thr = 1f - localCov;
                float density = Mathf.Clamp01((normShape - thr) / Mathf.Max(0.02f, localCov)) * Mathf.Clamp01(localCov * 1.15f);
                if (density <= 0.0005f) continue;
                float topWeight = Mathf.Lerp(0.30f, 1f, Mathf.Clamp01((hn - 0.20f) / 0.80f));
                float edgeWeight = 1f - Mathf.Clamp01(density * 1.6f);
                float typeWeight = Mathf.Lerp(0.85f, 1.12f, type);
                float er = Mathf.Clamp01(erosion * typeWeight * (0.16f + (0.42f * topWeight) + (0.42f * edgeWeight)) * (1f - detailFbm) * 0.72f);
                density = Mathf.Clamp01((density - er) / Mathf.Max(0.001f, 1f - er));
                T *= Mathf.Exp(-sigmaExt * density * (thickness * dh));
            }
            float alpha = 1f - T;
            sumAlpha += alpha;
            binSumAlpha[bin] += alpha;
            if (alpha > 0.5f) binSumOpq[bin] += 1f;
            if (alpha > 0.5f) fracAlpha50 += 1f;
            if (alpha > 0.02f) fracAny += 1f;
        }

        string binText = "";
        for (int b = 0; b < bins; b++)
        {
            if (binCount[b] > 0)
            {
                binText += string.Format(CultureInfo.InvariantCulture, " b{0}(n={1}) meanA={2:F2} opq={3:F2};",
                    b, binCount[b], binSumAlpha[b] / binCount[b], binSumOpq[b] / binCount[b]);
            }
        }

        return string.Format(CultureInfo.InvariantCulture,
            "columns: cloudy={0:F2} anyAlpha>0.02={1:F2} alpha>0.5={2:F2} meanAlpha={3:F3} meanTopH={4:F2} (layer {5:F0}..{6:F0}m, sigma={7}, cover={8:F2}, cluster={9:F2}, shapeCell={10:F0}m, detailCell={11:F0}m) | {12}",
            fracCloudCol / N, fracAny / N, fracAlpha50 / N, sumAlpha / N, sumTop / N,
            c.BottomAltitudeMeters, c.TopAltitudeMeters, sigmaExt, cover, c.ClusterStrength,
            c.EarthClusterCellKm * 1000f * earthScale, c.EarthDetailCellKm * 1000f * earthScale, binText);
    }

    private static float Smooth(float a, float b, float x)
    {
        float t = Mathf.Clamp01((x - a) / Mathf.Max(1e-6f, b - a));
        return t * t * (3f - (2f * t));
    }

    public static string DumpWeather(string tag)
    {
        var view = UnityEngine.Object.FindAnyObjectByType<PlanetCloudsView>();
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var wt = typeof(PlanetCloudsView).GetField("weatherTex", flags)?.GetValue(view) as Cubemap;
        if (wt == null) return "NO WEATHER";
        int res = 256;
        Color[] outPx = new Color[res * res];
        for (int y = 0; y < res; y++)
        {
            for (int x = 0; x < res; x++)
            {
                float u = ((x + 0.5f) / res * 2f) - 1f;
                float v = ((y + 0.5f) / res * 2f) - 1f;
                Vector3 d = new Vector3(u, -v, 1f).normalized; // face +Z
                float cov = SampleWeatherCov(wt, d, out float depth, out float type, out float storm);
                outPx[(y * res) + x] = new Color(cov, cov, cov, 1f);
            }
        }

        Texture2D t2 = new Texture2D(res, res, TextureFormat.RGBA32, false);
        t2.SetPixels(outPx);
        t2.Apply();
        string path = "AgentScripts/out/weather_z_" + tag + ".png";
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)));
        System.IO.File.WriteAllBytes(path, t2.EncodeToPNG());
        UnityEngine.Object.Destroy(t2);
        return "dumped " + tag;
    }

    public static string DumpTextures()
    {
        var view = UnityEngine.Object.FindAnyObjectByType<PlanetCloudsView>();
        if (view == null) return "NO CLOUD VIEW";
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var st = typeof(PlanetCloudsView).GetField("shapeTex", flags)?.GetValue(view) as Texture3D;
        var dt = typeof(PlanetCloudsView).GetField("detailTex", flags)?.GetValue(view) as Texture3D;
        if (st == null) return "NO SHAPE";
        SaveSlice(st, 0, "AgentScripts/out/shape_z.png");
        SaveSlice(st, 1, "AgentScripts/out/shape_y.png");
        SaveSlice(dt, 0, "AgentScripts/out/detail_z.png");
        return "dumped";
    }

    private static void SaveSlice(Texture3D tex, int mode, string path)
    {
        int w = tex.width, h = tex.height, d = tex.depth;
        int scale = 4;
        Color[] all = tex.GetPixels();
        Color[] outPx = new Color[w * scale * h * scale];
        int z = d / 2;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = x + (y * w) + (z * w * h);
                float v = all[i].r;
                Color c = new Color(v, v, v, 1f);
                for (int sy = 0; sy < scale; sy++)
                {
                    for (int sx = 0; sx < scale; sx++)
                    {
                        outPx[((y * scale + sy) * w * scale) + (x * scale + sx)] = c;
                    }
                }
            }
        }

        Texture2D t2 = new Texture2D(w * scale, h * scale, TextureFormat.RGBA32, false);
        t2.SetPixels(outPx);
        t2.Apply();
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path)));
        System.IO.File.WriteAllBytes(path, t2.EncodeToPNG());
        UnityEngine.Object.Destroy(t2);
    }

    public static string SetDebug(int mode)
    {
        SimulationRunner runner = UnityEngine.Object.FindAnyObjectByType<SimulationRunner>();
        if (runner == null || runner.SystemState == null) return "NO RUNNER";
        foreach (OrbitingBody b in runner.SystemState.AllBodies)
        {
            if (b.Name == "Terra" && b.Clouds != null)
            {
                b.Clouds.DebugMode = (CloudDebugMode)mode;
                var view = UnityEngine.Object.FindAnyObjectByType<PlanetCloudsView>();
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var prof = typeof(PlanetCloudsView).GetField("profile", flags)?.GetValue(view) as CloudProfile;
                var mat = typeof(PlanetCloudsView).GetField("materialCache", flags)?.GetValue(view) as Material;
                return "debug=" + b.Clouds.DebugMode + " | sameProfile=" + ReferenceEquals(b.Clouds, prof)
                    + " | profDebug=" + (prof != null ? prof.DebugMode.ToString() : "null")
                    + " | matDebug=" + (mat != null ? mat.GetFloat("_CldDebugMode").ToString(CultureInfo.InvariantCulture) : "null")
                    + " | globalDebug=" + Shader.GetGlobalFloat("_CldDebugMode").ToString(CultureInfo.InvariantCulture)
                    + " | view=" + (view != null ? view.name : "null");
            }
        }

        return "NO TERRA";
    }

    public static string Tune(string key, float value)
    {
        SimulationRunner runner = UnityEngine.Object.FindAnyObjectByType<SimulationRunner>();
        if (runner == null || runner.SystemState == null) return "NO RUNNER";
        foreach (OrbitingBody b in runner.SystemState.AllBodies)
        {
            if (b.Name != "Terra" || b.Clouds == null) continue;
            CloudProfile c = b.Clouds;
            switch (key)
            {
                case "coverage": c.Coverage = value; break;
                case "clusterstrength": c.ClusterStrength = Mathf.Clamp01(value); break;
                case "cluster": c.ClusterStrength = Mathf.Clamp01(value); break;
                case "extinction": c.Extinction = value; break;
                case "intensity": c.Intensity = value; break;
                case "erosion": c.DetailErosion = value; break;
                case "phase": c.PhaseAnisotropy = value; break;
                case "powder": c.PowderStrength = value; break;
                case "multi": c.MultipleScattering = value; break;
                case "steps": c.StepCount = (int)value; break;
                case "lightsteps": c.LightSteps = (int)value; break;
                case "bottom": c.BottomAltitudeMeters = value; break;
                case "top": c.TopAltitudeMeters = value; break;
                case "clusterkm": c.EarthClusterCellKm = value; break;
                case "detailkm": c.EarthDetailCellKm = value; break;
                case "weatherkm": c.EarthWeatherCellKm = value; break;
                case "yaw": c.WeatherLongitudeOffsetDegrees = value; break;
                case "early": c.EarlyExitTransmittance = value; break;
                default: return "UNKNOWN " + key;
            }

            return key + "=" + value.ToString(CultureInfo.InvariantCulture);
        }

        return "NO TERRA";
    }

    private static string FormatVec(Vector4 v)
    {
        return string.Format(CultureInfo.InvariantCulture, "({0:F3},{1:F3},{2:F3})", v.x, v.y, v.z);
    }
}
