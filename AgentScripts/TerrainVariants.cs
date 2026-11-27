using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using Galilego.Universe;

// Parameter ablation: which profile knobs remove the relief, measured on the
// production height function. 512x256 equirectangular, area-weighted.
//   unity command run_script --file AgentScripts/TerrainVariants.cs --entry TerrainVariants.Run
public static class TerrainVariants
{
    const int W = 512;
    const int H = 256;
    const string TerraPath = "Assets/_Project/Profiles/Terrain/EarthLike_Perlin.asset";
    const string MarsPath = "Assets/_Project/Profiles/Terrain/MarsLike_Metus.asset";
    const string MoonPath = "Assets/_Project/Profiles/Terrain/Lunar/Artemis.asset";

    public static string Run()
    {
        var sb = new StringBuilder();
        Terra(sb);
        Mars(sb);
        Moon(sb);
        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    public static string RunTerra()
    {
        var sb = new StringBuilder();
        Terra(sb);
        return sb.ToString();
    }

    static void Terra(StringBuilder sb)
    {
        sb.AppendLine("### Terra 1143 km");
        Row(sb, "as-is", TerraPath, 24334543, 1143000.0, t => { });
        Row(sb, "beach off", TerraPath, 24334543, 1143000.0, t =>
        {
            t.BeachShelfWidth = 0;
            t.BeachShelfAltitudeMeters = 0;
        });
        Row(sb, "plain off", TerraPath, 24334543, 1143000.0, t => t.PlainMix = 0);
        Row(sb, "orogeny off", TerraPath, 24334543, 1143000.0, t =>
        {
            t.OrogenyFrequency = 0;
            t.OrogenyFloor = 1;
            t.OrogenyGain = 0;
        });
        Row(sb, "beach+plain off", TerraPath, 24334543, 1143000.0, t =>
        {
            t.BeachShelfWidth = 0;
            t.BeachShelfAltitudeMeters = 0;
            t.PlainMix = 0;
        });
        Row(sb, "beach+plain+orogeny off", TerraPath, 24334543, 1143000.0, t =>
        {
            t.BeachShelfWidth = 0;
            t.BeachShelfAltitudeMeters = 0;
            t.PlainMix = 0;
            t.OrogenyFrequency = 0;
            t.OrogenyFloor = 1;
            t.OrogenyGain = 0;
        });
        Row(sb, "all off (tail, legacy ridges)", TerraPath, 24334543, 1143000.0, t =>
        {
            t.BeachShelfWidth = 0;
            t.BeachShelfAltitudeMeters = 0;
            t.PlainMix = 0;
            t.OrogenyFrequency = 0;
            t.OrogenyFloor = 1;
            t.OrogenyGain = 0;
            t.TailKnee = 0;
            t.TailThreshold = 0;
            t.RidgedMode = 0;
        });
        Row(sb, "plain 0.5", TerraPath, 24334543, 1143000.0, t => t.PlainMix = 0.5);
        Row(sb, "beach width 0.008, no scale", TerraPath, 24334543, 1143000.0, t =>
        {
            t.BeachShelfWidth = 0.008;
            t.BeachShelfWidthMaxScale = 1;
        });
        Row(sb, "ridged legacy only", TerraPath, 24334543, 1143000.0, t => t.RidgedMode = 0);
        Row(sb, "tail off only", TerraPath, 24334543, 1143000.0, t => { t.TailKnee = 0; t.TailThreshold = 0; });
        Row(sb, "detail 0.04 @300 x6", TerraPath, 24334543, 1143000.0, t =>
        {
            t.DetailMix = 0.04;
            t.DetailFrequency = 300;
            t.DetailOctaves = 6;
        });
        Row(sb, "plain 0.5 + detail 0.04", TerraPath, 24334543, 1143000.0, t =>
        {
            t.PlainMix = 0.5;
            t.DetailMix = 0.04;
            t.DetailFrequency = 300;
            t.DetailOctaves = 6;
        });
        Row(sb, "EarthLike legacy asset", "Assets/_Project/Profiles/Terrain/EarthLike.asset", 24334543, 1143000.0, t => { });
        Row(sb, "candidate: legacy+plain0.5+beach3", TerraPath, 24334543, 1143000.0, t =>
        {
            t.RidgedMode = 0;
            t.PlainMix = 0.5;
            t.BeachShelfWidthMaxScale = 3;
        });
        sb.AppendLine();
    }

    static void Mars(StringBuilder sb)
    {
        sb.AppendLine("### Metus 800 km (martian)");
        Row(sb, "as-is (amp 14161)", MarsPath, 4242, 800000.0, t => { });
        Row(sb, "amp = HeightUnit 60000", MarsPath, 4242, 800000.0, t => t.AmplitudeMeters = 60000.0);
        Row(sb, "craters off", MarsPath, 4242, 800000.0, t => t.Martian.CraterDensity = 0);
        Row(sb, "volcanoes off", MarsPath, 4242, 800000.0, t => t.Martian.VolcanicProvinces = 0);
        Row(sb, "massifs off", MarsPath, 4242, 800000.0, t => t.Martian.MassifAmplitudeKm = 0);
        Row(sb, "amp 25419 (x1.795)", MarsPath, 4242, 800000.0, t => t.AmplitudeMeters = 25419.0);
        sb.AppendLine();
    }

    static void Moon(StringBuilder sb)
    {
        sb.AppendLine("### Artemis 412 km (lunar)");
        Row(sb, "as-is", MoonPath, 412, 412000.0, t => { });
        Row(sb, "craters off", MoonPath, 412, 412000.0, t =>
        {
            t.Lunar.CraterDensity = 0;
            t.RefreshLunar();
        });
        Row(sb, "maria off", MoonPath, 412, 412000.0, t =>
        {
            t.Lunar.MareCoverage = 0;
            t.RefreshLunar();
        });
        Row(sb, "global+roughness off", MoonPath, 412, 412000.0, t =>
        {
            t.Lunar.GlobalReliefMeters = 0;
            t.Lunar.RoughnessMeters = 0;
            t.RefreshLunar();
        });
        Row(sb, "megaregolith+regolith off", MoonPath, 412, 412000.0, t =>
        {
            t.Lunar.MegaregolithMeters = 0;
            t.Lunar.RegolithMeters = 0;
            t.RefreshLunar();
        });
        sb.AppendLine();
    }

    // ------------------------------------------------------------------- stats

    static void Row(StringBuilder sb, string label, string path, int seed, double radius, Action<HeightfieldTerrain> edit)
    {
        HeightfieldTerrain t = Build(path, seed);
        edit(t);

        var heights = new double[W * H];
        var lats = new double[H];
        var lons = new double[W];
        for (int y = 0; y < H; y++) lats[y] = 90.0 - ((y + 0.5) * 180.0 / H);
        for (int x = 0; x < W; x++) lons[x] = ((x + 0.5) * 360.0 / W) - 180.0;

        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                heights[(y * W) + x] = t.GetRawHeightMeters(null, lats[y] * Math.PI / 180.0, lons[x] * Math.PI / 180.0);
            }
        }

        bool hasSea = t.SeaLevelMeters > -1e29;
        double sea = t.SeaLevelMeters;
        var landH = new List<double>();
        var slopes = new List<double>();
        var relief = new List<double>();
        double landW = 0, allW = 0;
        double max = double.MinValue;

        for (int y = 1; y < H - 1; y++)
        {
            double lat = lats[y] * Math.PI / 180.0;
            double w = Math.Cos(lat);
            for (int x = 0; x < W; x++)
            {
                double h = heights[(y * W) + x];
                max = Math.Max(max, h);
                allW += w;
                if (hasSea && h <= sea) continue;
                landW += w;
                landH.Add(h);

                int xl = (x - 1 + W) % W, xr = (x + 1) % W;
                double dLon = ((lons[xr] - lons[xl]) + 360.0) % 360.0;
                if (dLon > 180.0) dLon -= 360.0;
                double gx = (heights[(y * W) + xr] - heights[(y * W) + xl])
                    / Math.Max(1e-9, dLon * Math.PI / 180.0 * radius * Math.Max(0.02, Math.Cos(lat)));
                double dLat = (lats[y - 1] - lats[y + 1]) * Math.PI / 180.0 * radius;
                double gy = (heights[((y - 1) * W) + x] - heights[((y + 1) * W) + x])
                    / Math.Max(1e-9, dLat);
                slopes.Add(Math.Atan(Math.Sqrt((gx * gx) + (gy * gy))) * 180.0 / Math.PI);

                double lo = double.MaxValue, hi = double.MinValue;
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        double hh = heights[((y + dy) * W) + ((x + dx + W) % W)];
                        if (hh < lo) lo = hh;
                        if (hh > hi) hi = hh;
                    }
                }

                relief.Add(hi - lo);
            }
        }

        landH.Sort();
        slopes.Sort();
        relief.Sort();
        sb.AppendLine(string.Format(
            "  {0,-32} land {1,5:F1}%  h p50 {2,6:F0} p90 {3,6:F0} p99 {4,6:F0} max {5,6:F0}"
            + "  slope p90 {6,4:F1} p99 {7,4:F1}  rel p90 {8,5:F0} p99 {9,5:F0}  >1km {10,4:F1}%",
            label, landW / allW * 100.0, Pct(landH, 0.50), Pct(landH, 0.90), Pct(landH, 0.99), max,
            Pct(slopes, 0.90), Pct(slopes, 0.99), Pct(relief, 0.90), Pct(relief, 0.99),
            FracAbove(landH, (hasSea ? sea : 0.0) + 1000.0)));
    }

    static HeightfieldTerrain Build(string path, int seed)
    {
        TerrainProfileAsset a = AssetDatabase.LoadAssetAtPath<TerrainProfileAsset>(path);
        if (a == null) throw new InvalidOperationException("no profile " + path);
        return HeightfieldTerrain.FromProfile(a.Profile, seed);
    }

    static double Pct(List<double> sorted, double q)
    {
        if (sorted.Count == 0) return 0.0;
        return sorted[Math.Min(sorted.Count - 1, Math.Max(0, (int)Math.Round(q * (sorted.Count - 1))))];
    }

    static double FracAbove(List<double> sorted, double v)
    {
        if (sorted.Count == 0) return 0.0;
        int lo = 0, hi = sorted.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (sorted[mid] <= v) lo = mid + 1; else hi = mid;
        }

        return (sorted.Count - lo) * 100.0 / sorted.Count;
    }
}


