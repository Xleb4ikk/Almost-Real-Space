using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Galilego.Universe;
using Unity.Mathematics;

// Terrain audit: samples the SAME height function the game uses, per body, and
// writes shaded-relief maps plus surface statistics (slope, local relief, land
// fraction). Outside Assets/ on purpose: no import, no domain reload.
//   unity command run_script --file AgentScripts/TerrainAudit.cs --entry TerrainAudit.Run
public static class TerrainAudit
{
    struct BodySpec
    {
        public string Name;
        public string ProfilePath;
        public int Seed;
        public double Radius;
        public bool HasSea;
    }

    static readonly BodySpec[] Bodies =
    {
        new BodySpec { Name = "Terra", ProfilePath = "Assets/_Project/Profiles/Terrain/EarthLike_Perlin.asset", Seed = 24334543, Radius = 1143000.0, HasSea = true },
        new BodySpec { Name = "Artemis", ProfilePath = "Assets/_Project/Profiles/Terrain/Lunar/Artemis.asset", Seed = 412, Radius = 412000.0, HasSea = false },
        new BodySpec { Name = "Metus", ProfilePath = "Assets/_Project/Profiles/Terrain/MarsLike_Metus.asset", Seed = 4242, Radius = 800000.0, HasSea = false },
    };

    const string OutDir = "AgentScripts/out/audit";
    const int GlobalW = 1024;
    const int GlobalH = 512;

    public static string Run()
    {
        Directory.CreateDirectory(OutDir);
        var report = new StringBuilder();
        foreach (BodySpec spec in Bodies)
        {
            AuditedBody body = AuditBody(spec);
            report.Append(body.Report);
            SaveGlobal(body, spec);
            SaveSites(body, spec);
        }

        File.WriteAllText(Path.Combine(OutDir, "report.txt"), report.ToString());
        Debug.Log(report.ToString());
        return report.ToString();
    }

    // ---------------------------------------------------------------- model

    sealed class AuditedBody
    {
        public BodySpec Spec;
        public HeightfieldTerrain Terrain;
        public double[] H;          // equirectangular, row 0 = north
        public double[] LatDeg;
        public double[] LonDeg;
        public string Report;
        public List<Site> Sites = new List<Site>();
    }

    struct Site
    {
        public double LatDeg;
        public double LonDeg;
        public double Relief;
        public double Height;
    }

    static HeightfieldTerrain Build(BodySpec spec)
    {
        TerrainProfileAsset asset = AssetDatabase.LoadAssetAtPath<TerrainProfileAsset>(spec.ProfilePath);
        if (asset == null || asset.Profile == null)
        {
            throw new InvalidOperationException("profile not found: " + spec.ProfilePath);
        }

        return HeightfieldTerrain.FromProfile(asset.Profile, spec.Seed);
    }

    static AuditedBody AuditBody(BodySpec spec)
    {
        var b = new AuditedBody { Spec = spec, Terrain = Build(spec) };
        b.H = new double[GlobalW * GlobalH];
        b.LatDeg = new double[GlobalH];
        b.LonDeg = new double[GlobalW];

        for (int y = 0; y < GlobalH; y++)
        {
            b.LatDeg[y] = 90.0 - ((y + 0.5) * 180.0 / GlobalH);
        }

        for (int x = 0; x < GlobalW; x++)
        {
            b.LonDeg[x] = ((x + 0.5) * 360.0 / GlobalW) - 180.0;
        }

        for (int y = 0; y < GlobalH; y++)
        {
            for (int x = 0; x < GlobalW; x++)
            {
                b.H[(y * GlobalW) + x] = Height(b, b.LatDeg[y], b.LonDeg[x]);
            }
        }

        b.Report = BuildReport(b);
        FindSites(b);
        return b;
    }

    static double Height(AuditedBody b, double latDeg, double lonDeg)
    {
        return b.Terrain.GetRawHeightMeters(null, latDeg * Math.PI / 180.0, lonDeg * Math.PI / 180.0);
    }

    // ------------------------------------------------------------- statistics

    static string BuildReport(AuditedBody b)
    {
        BodySpec s = b.Spec;
        TerrainProfile p = null;
        TerrainProfileAsset asset = AssetDatabase.LoadAssetAtPath<TerrainProfileAsset>(s.ProfilePath);
        p = asset.Profile;

        double sea = b.Terrain.SeaLevelMeters;
        bool hasSea = s.HasSea;
        double landWeight = 0.0, totalWeight = 0.0;
        double min = double.MaxValue, max = double.MinValue;
        double sum = 0.0, sum2 = 0.0;
        var landHeights = new List<double>(GlobalW * GlobalH / 2);
        var slopes = new List<double>(GlobalW * GlobalH / 2);
        var reliefs = new List<double>(GlobalW * GlobalH / 2);
        double above1km = 0.0, above3km = 0.0;

        for (int y = 1; y < GlobalH - 1; y++)
        {
            double lat = b.LatDeg[y] * Math.PI / 180.0;
            double w = Math.Cos(lat);
            for (int x = 0; x < GlobalW; x++)
            {
                int i = (y * GlobalW) + x;
                double h = b.H[i];
                min = Math.Min(min, h);
                max = Math.Max(max, h);
                sum += h;
                sum2 += h * h;
                totalWeight += w;

                // slope from central differences, physical metric
                int xl = x > 0 ? x - 1 : GlobalW - 1;
                int xr = x < GlobalW - 1 ? x + 1 : 0;
                double dLon = ((b.LonDeg[xr] - b.LonDeg[xl]) + 360.0) % 360.0;
                if (dLon > 180.0) dLon -= 360.0;
                dLon *= Math.PI / 180.0;
                double east = (b.H[(y * GlobalW) + xr] - b.H[(y * GlobalW) + xl])
                    / Math.Max(1e-9, dLon * s.Radius * Math.Max(0.02, Math.Cos(lat)));
                double north = (b.H[((y - 1) * GlobalW) + x] - b.H[((y + 1) * GlobalW) + x])
                    / Math.Max(1e-9, (2.0 * Math.PI / 180.0) * s.Radius);
                double slope = Math.Atan(Math.Sqrt((east * east) + (north * north))) * 180.0 / Math.PI;

                // local relief: 3x3 (120 km on Terra at this grid)
                double lo = double.MaxValue, hi = double.MinValue;
                for (int dy = -1; dy <= 1; dy++)
                {
                    int yy = y + dy;
                    if (yy < 0 || yy >= GlobalH) continue;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = (x + dx + GlobalW) % GlobalW;
                        double hh = b.H[(yy * GlobalW) + xx];
                        if (hh < lo) lo = hh;
                        if (hh > hi) hi = hh;
                    }
                }

                bool land = !hasSea || h > sea;
                if (land)
                {
                    landWeight += w;
                    landHeights.Add(h);
                    slopes.Add(slope);
                    reliefs.Add(hi - lo);
                    if (h - (hasSea ? sea : 0.0) > 1000.0) above1km += w;
                    if (h - (hasSea ? sea : 0.0) > 3000.0) above3km += w;
                }
            }
        }

        landHeights.Sort();
        slopes.Sort();
        reliefs.Sort();

        double mean = sum / (GlobalW * GlobalH);
        double std = Math.Sqrt(Math.Max(0.0, (sum2 / (GlobalW * GlobalH)) - (mean * mean)));
        double landFrac = landWeight / totalWeight;
        double seaLevel = hasSea ? sea : 0.0;

        var sb = new StringBuilder();
        sb.AppendLine("=== " + s.Name + "  R=" + (s.Radius / 1000.0).ToString("F0") + " km"
            + "  seed=" + s.Seed + "  amp=" + p.AmplitudeMeters.ToString("F1") + " m ===");
        sb.AppendLine("  mode: lunar=" + (b.Terrain.Lunar != null && b.Terrain.Lunar.Enabled)
            + " martian=" + (b.Terrain.Martian.Enabled != 0)
            + " ridged=" + b.Terrain.RidgedMix.ToString("F2") + "/mode" + b.Terrain.RidgedMode
            + " plain=" + b.Terrain.PlainMix.ToString("F2") + "@" + b.Terrain.PlainFrequency.ToString("F1")
            + " orogeny=" + b.Terrain.OrogenyFrequency.ToString("F2") + " floor" + b.Terrain.OrogenyFloor.ToString("F2")
            + " gain" + b.Terrain.OrogenyGain.ToString("F2"));
        sb.AppendLine("  h: min " + min.ToString("F0") + "  max " + max.ToString("F0")
            + "  mean " + mean.ToString("F0") + "  std " + std.ToString("F0")
            + "  land " + (landFrac * 100.0).ToString("F1") + "%");
        if (landHeights.Count > 0)
        {
            sb.AppendLine("  land h: p50 " + Pct(landHeights, 0.50).ToString("F0")
                + "  p90 " + Pct(landHeights, 0.90).ToString("F0")
                + "  p99 " + Pct(landHeights, 0.99).ToString("F0")
                + "  max " + landHeights[landHeights.Count - 1].ToString("F0")
                + "   >1km " + (above1km / Math.Max(1e-9, landWeight) * 100.0).ToString("F1") + "%"
                + "  >3km " + (above3km / Math.Max(1e-9, landWeight) * 100.0).ToString("F1") + "%");
            sb.AppendLine("  slope deg: p50 " + Pct(slopes, 0.50).ToString("F1")
                + "  p90 " + Pct(slopes, 0.90).ToString("F1")
                + "  p99 " + Pct(slopes, 0.99).ToString("F1")
                + "  >10deg " + FracAbove(slopes, 10.0).ToString("F1") + "%"
                + "  >20deg " + FracAbove(slopes, 20.0).ToString("F1") + "%");
            sb.AppendLine("  local relief (3x3~120-240 km): p50 " + Pct(reliefs, 0.50).ToString("F0")
                + "  p90 " + Pct(reliefs, 0.90).ToString("F0")
                + "  p99 " + Pct(reliefs, 0.99).ToString("F0")
                + "   >500m " + FracAbove(reliefs, 500.0).ToString("F1") + "%"
                + "  >1500m " + FracAbove(reliefs, 1500.0).ToString("F1") + "%");
        }

        sb.AppendLine();
        return sb.ToString();
    }

    static double Pct(List<double> sorted, double q)
    {
        if (sorted.Count == 0) return 0.0;
        int i = Math.Min(sorted.Count - 1, Math.Max(0, (int)Math.Round(q * (sorted.Count - 1))));
        return sorted[i];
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

    // ------------------------------------------------------------------- sites

    static void FindSites(AuditedBody b)
    {
        // Score = local relief in a ~60 km window at this grid; keep peaks apart.
        var cand = new List<Site>();
        for (int y = 4; y < GlobalH - 4; y += 2)
        {
            for (int x = 0; x < GlobalW; x += 2)
            {
                if (b.Spec.HasSea && b.H[(y * GlobalW) + x] <= b.Terrain.SeaLevelMeters)
                {
                    continue;
                }

                double lo = double.MaxValue, hi = double.MinValue;
                bool wet = false;
                for (int dy = -2; dy <= 2; dy++)
                {
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        double h = b.H[((y + dy) * GlobalW) + ((x + dx + GlobalW) % GlobalW)];
                        if (b.Spec.HasSea && h <= b.Terrain.SeaLevelMeters) wet = true;
                        if (h < lo) lo = h;
                        if (h > hi) hi = h;
                    }
                }

                if (wet)
                {
                    continue;
                }

                cand.Add(new Site
                {
                    LatDeg = b.LatDeg[y],
                    LonDeg = b.LonDeg[x],
                    Relief = hi - lo,
                    Height = b.H[(y * GlobalW) + x]
                });
            }
        }

        cand.Sort((a, c) => c.Relief.CompareTo(a.Relief));
        foreach (Site s in cand)
        {
            bool far = true;
            foreach (Site chosen in b.Sites)
            {
                double dLat = s.LatDeg - chosen.LatDeg;
                double dLon = Math.Abs(s.LonDeg - chosen.LonDeg);
                if (dLon > 180.0) dLon = 360.0 - dLon;
                if (Math.Sqrt((dLat * dLat) + (dLon * dLon)) < 20.0)
                {
                    far = false;
                    break;
                }
            }

            if (far)
            {
                b.Sites.Add(s);
                if (b.Sites.Count == 3) break;
            }
        }
    }

    // --------------------------------------------------------------- rendering

    static void SaveGlobal(AuditedBody b, BodySpec spec)
    {
        var tex = new Texture2D(GlobalW, GlobalH, TextureFormat.RGBA32, false);
        tex.hideFlags = HideFlags.HideAndDontSave;
        var px = new Color32[GlobalW * GlobalH];
        double sea = spec.HasSea ? b.Terrain.SeaLevelMeters : double.NegativeInfinity;

        // height percentiles for colouring
        var hs = new List<double>(b.H);
        hs.Sort();
        double lo = Pct(hs, 0.01), hi = Pct(hs, 0.995);

        Color tint = spec.Name == "Terra" ? new Color(0.86f, 0.80f, 0.68f)
            : spec.Name == "Metus" ? new Color(0.82f, 0.55f, 0.35f)
            : new Color(0.75f, 0.74f, 0.72f);

        for (int y = 0; y < GlobalH; y++)
        {
            for (int x = 0; x < GlobalW; x++)
            {
                int i = (y * GlobalW) + x;
                double h = b.H[i];
                double shade = Shade(b, x, y, spec.Radius);
                double rel = Math.Max(0.0, Math.Min(1.0, (h - lo) / Math.Max(1.0, hi - lo)));

                Color c;
                if (spec.HasSea && h <= sea)
                {
                    double depth = Math.Max(0.0, Math.Min(1.0, (sea - h) / 5000.0));
                    c = Color.Lerp(new Color(0.24f, 0.44f, 0.62f), new Color(0.03f, 0.09f, 0.22f), (float)depth);
                    c *= (float)(0.65 + (0.35 * shade));
                }
                else
                {
                    float lum = (float)(0.35 + (0.65 * shade));
                    c = new Color(tint.r * (0.55f + (0.45f * (float)rel)) * lum,
                                  tint.g * (0.55f + (0.45f * (float)rel)) * lum,
                                  tint.b * (0.55f + (0.45f * (float)rel)) * lum);
                }

                px[i] = c;
            }
        }

        tex.SetPixels32(px);
        tex.Apply(false);
        File.WriteAllBytes(Path.Combine(OutDir, spec.Name.ToLowerInvariant() + "_global.png"), tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
    }

    static double Shade(AuditedBody b, int x, int y, double radius)
    {
        int xl = x > 0 ? x - 1 : GlobalW - 1;
        int xr = x < GlobalW - 1 ? x + 1 : 0;
        int yu = Math.Max(0, y - 1);
        int yd = Math.Min(GlobalH - 1, y + 1);
        double lat = b.LatDeg[y] * Math.PI / 180.0;
        double dLon = ((b.LonDeg[xr] - b.LonDeg[xl]) + 360.0) % 360.0;
        if (dLon > 180.0) dLon -= 360.0;
        dLon *= Math.PI / 180.0;
        double ew = Math.Max(1e-6, dLon * radius * Math.Max(0.02, Math.Cos(lat)));
        double ns = Math.Max(1e-6, (b.LatDeg[yu] - b.LatDeg[yd]) * Math.PI / 180.0 * radius);
        double gx = (b.H[(y * GlobalW) + xr] - b.H[(y * GlobalW) + xl]) / ew;
        double gy = (b.H[(yu * GlobalW) + x] - b.H[(yd * GlobalW) + x]) / ns;
        double nx = -gx, ny = -gy, nz = 1.0;
        double inv = 1.0 / Math.Sqrt((nx * nx) + (ny * ny) + 1.0);
        // sun from north-west, 30 deg up (in map space)
        double sx = -0.45, sy = 0.45, sz = 0.77;
        double d = ((nx * sx) + (ny * sy) + nz * sz) * inv;
        return Math.Max(0.0, Math.Min(1.0, 0.25 + (0.9 * d)));
    }

    static void SaveSites(AuditedBody b, BodySpec spec)
    {
        Color tint = spec.Name == "Terra" ? new Color(0.82f, 0.78f, 0.68f)
            : spec.Name == "Metus" ? new Color(0.8f, 0.52f, 0.33f)
            : new Color(0.73f, 0.72f, 0.70f);

        for (int si = 0; si < b.Sites.Count; si++)
        {
            Site s = b.Sites[si];
            RenderPatch(b, spec, s, 200000.0, 320, tint, "_s" + si + "_200km");
            RenderPatch(b, spec, s, 40000.0, 320, tint, "_s" + si + "_40km");
            RenderPatch(b, spec, s, 8000.0, 320, tint, "_s" + si + "_8km");
            RenderPatch(b, spec, s, 2000.0, 320, tint, "_s" + si + "_2km");
        }
    }

    static void RenderPatch(AuditedBody b, BodySpec spec, Site site, double spanMetres, int w, Color tint, string suffix)
    {
        var hs = new double[w * w];
        double span = spanMetres / spec.Radius;
        double step = span / w;
        double3 up = Dir(site.LonDeg, site.LatDeg);
        double3 east = new double3(-Math.Sin(site.LonDeg * Math.PI / 180.0), Math.Cos(site.LonDeg * Math.PI / 180.0), 0.0);
        double3 north = math.cross(up, east);

        for (int y = 0; y < w; y++)
        {
            double dy = ((w - 1) * 0.5 - y) * step;
            for (int x = 0; x < w; x++)
            {
                double dx = (x - ((w - 1) * 0.5)) * step;
                double3 d = math.normalize(up + (dx * east) + (dy * north));
                double lat = Math.Asin(Math.Max(-1.0, Math.Min(1.0, d.z)));
                double lon = Math.Atan2(d.y, d.x);
                hs[(y * w) + x] = b.Terrain.GetRawHeightMeters(null, lat, lon);
            }
        }

        // physical slope per pixel (tangent plane), for a true hillshade
        double metresPerPixel = spanMetres / w;
        double lo = double.MaxValue, hi = double.MinValue;
        for (int i = 0; i < hs.Length; i++)
        {
            if (hs[i] < lo) lo = hs[i];
            if (hs[i] > hi) hi = hs[i];
        }

        double spanH = Math.Max(1.0, hi - lo);
        var tex = new Texture2D(w, w, TextureFormat.RGBA32, false);
        tex.hideFlags = HideFlags.HideAndDontSave;
        var px = new Color32[w * w];
        double sea = spec.HasSea ? b.Terrain.SeaLevelMeters : double.NegativeInfinity;
        for (int y = 0; y < w; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = (y * w) + x;
                int xl = Math.Max(0, x - 1), xr = Math.Min(w - 1, x + 1);
                int yu = Math.Max(0, y - 1), yd = Math.Min(w - 1, y + 1);
                double gx = (hs[(y * w) + xr] - hs[(y * w) + xl]) / Math.Max(1, xr - xl) / metresPerPixel;
                double gy = (hs[(yd * w) + x] - hs[(yu * w) + x]) / Math.Max(1, yd - yu) / metresPerPixel;
                double nx = -gx, ny = gy, nz = 1.0;
                double inv = 1.0 / Math.Sqrt((nx * nx) + (ny * ny) + 1.0);
                double sx = -0.5, sy = 0.55, sz = 0.67;
                double d = ((nx * sx) + (ny * sy) + nz * sz) * inv;
                double shade = Math.Max(0.0, Math.Min(1.0, 0.22 + (1.05 * d)));
                double rel = (hs[i] - lo) / spanH;
                Color c;
                if (spec.HasSea && hs[i] <= sea)
                {
                    c = new Color(0.08f, 0.18f, 0.32f) * (float)(0.6 + (0.4 * shade));
                }
                else
                {
                    float k = (float)(0.45 + (0.55 * rel));
                    c = new Color(tint.r * k * (float)shade, tint.g * k * (float)shade, tint.b * k * (float)shade);
                }

                px[i] = c;
            }
        }

        tex.SetPixels32(px);
        tex.Apply(false);
        string name = spec.Name.ToLowerInvariant() + suffix + ".png";
        File.WriteAllBytes(Path.Combine(OutDir, name), tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
    }

    static double3 Dir(double lonDeg, double latDeg)
    {
        double la = latDeg * Math.PI / 180.0;
        double lo = lonDeg * Math.PI / 180.0;
        double c = Math.Cos(la);
        return new double3(c * Math.Cos(lo), c * Math.Sin(lo), Math.Sin(la));
    }
}

