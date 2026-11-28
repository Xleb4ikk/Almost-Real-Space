using System.Text;
using Galilego.Universe;
using UnityEngine;

// Prints the palette colour curve of the camera body as a function of height —
// the exact CPU mirror of PlanetSurface.shader's TerrainAlbedo — so a visible
// band can be attributed to a step in the curve rather than guessed at.
//   ... --entry PaletteCurve.Run --args '["Terra", 0.75]'
public static class PaletteCurve
{
    public static string Run(string bodyName, double slopeTan)
    {
        SimulationRunner runner = UnityEngine.Object.FindAnyObjectByType<SimulationRunner>();
        if (runner == null || runner.SystemState == null)
        {
            return "NO RUNNER";
        }

        OrbitingBody body = null;
        foreach (OrbitingBody b in runner.SystemState.AllBodies)
        {
            if (b.Name == bodyName)
            {
                body = b;
                break;
            }
        }

        var t = body != null ? body.Terrain as HeightfieldTerrain : null;
        if (t == null)
        {
            return "NO TERRAIN";
        }

        var sb = new StringBuilder();
        sb.Append("amp=").Append(t.AmplitudeMeters.ToString("F0"))
            .Append(" sea=").Append(t.SeaLevelMeters.ToString("F0"))
            .Append(" beach=").Append(t.BeachHeightMeters.ToString("F1"))
            .Append(" rockTan=").Append(t.ColorRockSlopeTan.ToString("F2"))
            .Append(" rockWidth=").Append(t.ColorRockSlopeWidth.ToString("F2"))
            .Append(" rockHMin=").Append(t.ColorRockHeightMin.ToString("F2"))
            .Append(" snowTan=").Append(t.ColorSnowSlopeTan.ToString("F2"))
            .Append(" noiseStr=").Append(t.ColorNoiseStrength.ToString("F2"))
            .Append(" detailStr=").Append(t.ColorDetailStrength.ToString("F2"))
            .Append(" longMid=").Append(t.LowMidBlendStart.ToString("F0")).Append('-').Append(t.LowMidBlendEnd.ToString("F0"))
            .Append(" midHigh=").Append(t.MidHighBlendStart.ToString("F0")).Append('-').Append(t.MidHighBlendEnd.ToString("F0"))
            .Append(" texScale=").Append(t.TextureScale.ToString("F3"))
            .AppendLine();

        sb.AppendLine("height  t      color(sRGB)          hex");
        var type = System.Type.GetType("Galilego.Universe.TerrainPalette, Assembly-CSharp");
        var method = type != null ? type.GetMethod("HeightColorEx", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public) : null;
        if (method == null)
        {
            return sb.Append("NO HeightColorEx").ToString();
        }

        for (double h = 0.0; h <= 9200.0; h += 200.0)
        {
            Color c = (Color)method.Invoke(null, new object[]
            {
                h, t.SeaLevelMeters, t.AmplitudeMeters,
                slopeTan, 0.0,
                t.ColorRockSlopeTan, t.ColorRockSlopeWidth,
                t.ColorSnowSlopeTan, 0.0,
                0.0, 0.0,
                0.0, t.ColorRockHeightMin,
                t.BeachHeightMeters, 0.0,
                t.ColorRockHeightFade,
            });
            var b32 = (Color32)c;
            double tNorm = (h - t.SeaLevelMeters) / System.Math.Max(1.0, t.AmplitudeMeters);
            sb.Append(h.ToString("F0").PadRight(7))
                .Append(tNorm.ToString("F3").PadRight(7))
                .Append("(").Append(c.r.ToString("F2")).Append(",").Append(c.g.ToString("F2")).Append(",").Append(c.b.ToString("F2")).Append(")  ")
                .Append("#").Append(b32.r.ToString("X2")).Append(b32.g.ToString("X2")).Append(b32.b.ToString("X2"))
                .AppendLine();
        }

        return sb.ToString();
    }
}
