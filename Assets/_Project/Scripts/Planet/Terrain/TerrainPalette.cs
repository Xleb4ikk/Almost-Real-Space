using UnityEngine;

namespace Galilego.Universe
{
    /// <summary>
    /// Surface palette: height bands (beach -> lowland -> rock -> snow) plus
    /// biomes by "wetness" from a noise mask (desert/steppe/forest). Layer order:
    /// (0) the mask shifts t BEFORE the layers and sets the biome; (1) base by height;
    /// (2) rock override by slope; (3) snow only on gentle slopes. With all features
    /// off (rock/snow/mask = 0) -> neutral base (= HeightColorLegacy).
    /// </summary>
    internal static class TerrainPalette
    {
        // Colors are authored in familiar sRGB (as in the editor) while the project
        // renders in Linear: without conversion the albedo enters the shader as
        // linear and comes out gamma-brightened/washed out (pale surface).
        internal static float ToLinear(float c)
        {
            return c <= 0.04045f
                ? c / 12.92f
                : (float)System.Math.Pow((c + 0.055f) / 1.055f, 2.4d);
        }

        /// <summary>sRGB->Linear for the palette from TerrainProfile.Palette.</summary>
        internal static Color ToLinear(Color c)
        {
            return new Color(ToLinear(c.r), ToLinear(c.g), ToLinear(c.b), 1f);
        }

        private static Color Srgb(float r, float g, float b)
        {
            return new Color(ToLinear(r), ToLinear(g), ToLinear(b), 1f);
        }

        internal static readonly Color Sand = Srgb(0.80f, 0.73f, 0.55f);
        internal static readonly Color Desert = Srgb(0.74f, 0.60f, 0.36f);
        internal static readonly Color DryGrass = Srgb(0.50f, 0.52f, 0.27f);
        internal static readonly Color Grass = Srgb(0.102f, 0.290f, 0.145f);
        internal static readonly Color Forest = Srgb(0.12f, 0.28f, 0.10f);
        internal static readonly Color Tundra = Srgb(0.46f, 0.44f, 0.37f);
        internal static readonly Color Rock = Srgb(0.45f, 0.41f, 0.36f);
        internal static readonly Color Snow = Srgb(0.96f, 0.97f, 0.99f);
        internal static readonly Color Sea = Srgb(0.05f, 0.20f, 0.42f);
        // Ground mottling: patches of soil (warm brown) and lush green.
        internal static readonly Color Soil = Srgb(0.50f, 0.40f, 0.26f);
        internal static readonly Color Lush = Srgb(0.13f, 0.40f, 0.12f);

        /// <summary>
        /// Slope angle tangent from the cosine between normal and radial.
        /// Dimensionless (rise/run), so thresholds don't drift with tile/LOD scale.
        /// cos &lt;= 1e-6 (overhang/degeneracy) counts as a vertical slope.
        /// </summary>
        internal static double SlopeTan(double cosA)
        {
            if (!(cosA > 1e-6d))
            {
                return 1e6d;
            }

            double sinA = System.Math.Sqrt(System.Math.Max(0d, 1d - (cosA * cosA)));
            return sinA / cosA;
        }

        /// <summary>
        /// Sea level tolerance in ABSOLUTE meters — the same as in
        /// PlanetSurface.shader (SeaEpsilon), so both sides decide identically.
        /// </summary>
        internal static double SeaEpsilon(double amplitude)
        {
            return System.Math.Max(0.05d, amplitude * 1e-6d);
        }

        internal static Color HeightColorEx(
            double height, double seaLevel, double amplitude,
            double slopeTan, double colorMask,
            double rockSlopeTan, double rockWidth,
            double snowSlopeTan, double maskStrength,
            double colorDetail = 0d, double detailStrength = 0d,
            double latitudeRadians = 0d, double rockHeightMin = 0d,
            double beachHeightMeters = 0d, double polarIce = 0d,
            double rockHeightFade = 0.12d)
        {
            if (rockSlopeTan <= 0d && snowSlopeTan <= 0d && maskStrength == 0d
                && detailStrength == 0d && beachHeightMeters <= 0d && polarIce <= 0d)
            {
                return HeightColorLegacy(height, seaLevel, amplitude);
            }

            bool maskOn = maskStrength != 0d;
            Color c = BaseColor(height, seaLevel, amplitude, colorMask, maskOn, maskStrength, latitudeRadians, beachHeightMeters);
            bool isSea = height <= seaLevel + SeaEpsilon(amplitude);
            // Beach is in absolute meters: mottling and rock leave it alone
            // (shader parity) even if the mask raised t above the sand band.
            // Bounds are the same as in BaseColor (SandWeight).
            double beachWeight = SandWeight(height - seaLevel, beachHeightMeters);
            bool isBeach = !isSea && beachWeight > 0d;

            // Normalized height t as in the shader (mask shifts the thresholds),
            // ramped in above the beach exactly like the shader's albedoHeight:
            // near the sea the wobble is zero, so the crowded bands do not move.
            double jitterRamp = Clamp01((height - seaLevel) / System.Math.Max(1d, amplitude * 0.12d));
            double tMasked = (height - seaLevel) / System.Math.Max(1d, amplitude);
            if (maskOn)
            {
                tMasked += colorMask * maskStrength * jitterRamp;
            }

            if (tMasked < 0d)
            {
                tMasked = 0d;
            }

            // Small-scale ground variation: patches of soil (warm brown) and
            // lusher/darker green. Only on land above the beach zone — no patches
            // on sand.
            if (!isSea && !isBeach && detailStrength != 0d)
            {
                double d = Clamp(colorDetail, -1d, 1d);
                if (d > 0d)
                {
                    c = Color.Lerp(c, Soil, (float)(d * detailStrength));
                }
                else
                {
                    c = Color.Lerp(c, Lush, (float)((-d) * detailStrength * 0.6d));
                }
            }

            bool snowBand = !isSea && IsSnowBand(height, seaLevel, amplitude);

            // Rock only on steep AND sufficiently high slopes (tall mountains).
            // The height threshold cuts off the beach, dunes and lowlands, and it is
            // a RAMP (rockHeightFade), never a step: a hard `t >= min` comparison
            // painted a razor-straight contour line at that altitude across every
            // ridge, which is not what a rock/tree line looks like. Mirrors the
            // shader's `gate`.
            if (!isSea && !isBeach && rockSlopeTan > 0d && slopeTan >= rockSlopeTan)
            {
                double gate = rockHeightMin > 0d
                    ? Smoothstep01((tMasked - rockHeightMin) / System.Math.Max(1e-3d, rockHeightFade))
                    : 1d;
                double w = (slopeTan - rockSlopeTan) / System.Math.Max(1e-9d, rockWidth);
                w = System.Math.Min(1d, w);
                w = w * w * (3d - (2d * w));
                w *= gate;
                c = w >= 1d ? Rock : Color.Lerp(c, Rock, (float)w);
            }

            // Bare rock through the snow band on steep faces — a fade, not a switch
            // (the hard cut drew the same kind of level line at the snow line).
            if (snowBand && snowSlopeTan > 0d)
            {
                double bareRock = Smoothstep01((tMasked - 0.55d) / 0.05d)
                    * Smoothstep01((slopeTan - snowSlopeTan) / ((snowSlopeTan * 0.25d) + 1e-6d));
                c = Color.Lerp(c, Rock, (float)bareRock);
            }

            // Polar ice LAST: it covers rock, snow bands and mottling alike.
            // The weight doubles before the smoothstep, so the surface is fully
            // white from the nominal cap edge inward and fades over the outer
            // half of the edge band. Mirrors PlanetSurface.shader.
            if (polarIce > 0d)
            {
                double w = Smoothstep01(System.Math.Min(1d, polarIce * 2d));
                c = Color.Lerp(c, Snow, (float)w);
            }

            return c;
        }

        internal static Color HeightColorLegacy(double height, double seaLevel, double amplitude)
        {
            return BaseColor(height, seaLevel, amplitude, 0d, false, 0d, 0d, 0d);
        }

        private static bool IsSnowBand(double height, double seaLevel, double amplitude)
        {
            double t = (height - seaLevel) / System.Math.Max(1d, amplitude);
            return t >= 0.55d;
        }

        private static Color BaseColor(
            double height, double seaLevel, double amplitude,
            double mask, bool maskOn, double maskStrength, double latitudeRadians,
            double beachHeightMeters)
        {
            if (height <= seaLevel + SeaEpsilon(amplitude))
            {
                return Sea;
            }

            // Beach is in absolute meters above sea and is not erased by the mask:
            // otherwise on "positive" shores green would start at the water's edge.
            // A fade, not a step: full sand band only up to 0.4·beach, nothing left by
            // 1.6·beach, and exactly half at beach. Mirrors the smoothstep in
            // PlanetSurface.
            double sandW = SandWeight(height - seaLevel, beachHeightMeters);
            if (sandW >= 1d)
            {
                return Sand;
            }

            double t = (height - seaLevel) / System.Math.Max(1d, amplitude);
            if (maskOn)
            {
                // Same ramp as HeightColorEx / the shader's albedoHeight: the mask
                // wobbles the bands with full strength on mountains and not at all at
                // the waterline, where the beach and the sea test live.
                double ramp = Clamp01((height - seaLevel) / System.Math.Max(1d, amplitude * 0.12d));
                t += mask * maskStrength * ramp;
            }

            if (t < 0d)
            {
                t = 0d;
            }

            // Biome by wetness: dry -> desert -> dry grass -> meadow -> forest.
            // No normalized sand band below: sand is only the absolute beach
            // (beachHeightMeters) earlier in the code.
            //
            // The wet curve is shared with the decor
            // (GroundDecorDistribution.BiomeWetness, mirrored in PlanetSurface.shader):
            // soft tanh instead of clamp.
            double wet = maskOn ? GroundDecorDistribution.BiomeWetness(mask) : 0.5d;
            Color lowland = BiomeColor(wet);
            Color c;
            if (t < 0.45d)
            {
                c = lowland;
            }
            else if (t < 0.70d)
            {
                c = Color.Lerp(lowland, Rock, (float)((t - 0.45d) * (1d / 0.25d)));
            }
            else
            {
                c = Color.Lerp(Rock, Snow, (float)((t - 0.70d) * (1d / 0.30d)));
            }

            // Polar latitudes: tundra at the tree line, ice cap at the poles.
            double lat01 = Clamp01(System.Math.Abs(latitudeRadians) / (System.Math.PI * 0.5d));
            double tundra = Smoothstep01((lat01 - 0.52d) / 0.22d);
            double ice = Smoothstep01((lat01 - 0.70d) / 0.16d);
            if (tundra > 0d)
            {
                c = Color.Lerp(c, Tundra, (float)(tundra * 0.85d));
            }

            if (ice > 0d)
            {
                c = Color.Lerp(c, Snow, (float)ice);
            }

            // Sand goes on top of the biome rather than replacing the branch: in the
            // band's fade the green biome must show through the sand, not vanish.
            if (sandW > 0d)
            {
                c = Color.Lerp(c, Sand, (float)sandW);
            }

            return c;
        }

        /// <summary>
        /// Sand weight by height above sea: 1 up to 0.4·beach, 0 from 1.6·beach,
        /// exactly 0.5 at the beach edge. Zero beach means no beach.
        /// Single source of the numbers: the shader and the decor use the same beach.
        /// </summary>
        internal static double SandWeight(double aboveSea, double beachHeightMeters)
        {
            if (beachHeightMeters <= 0d)
            {
                return 0d;
            }

            return 1d - Smoothstep01((aboveSea - (0.4d * beachHeightMeters)) / (1.2d * beachHeightMeters));
        }

        /// <summary>Lowland color by normalized wetness 0..1.</summary>
        private static Color BiomeColor(double wet)
        {
            if (wet < 0.18d)
            {
                return Desert;
            }

            if (wet < 0.38d)
            {
                return Color.Lerp(Desert, DryGrass, (float)((wet - 0.18d) / 0.20d));
            }

            if (wet < 0.58d)
            {
                return Color.Lerp(DryGrass, Grass, (float)((wet - 0.38d) / 0.20d));
            }

            if (wet < 0.80d)
            {
                return Color.Lerp(Grass, Forest, (float)((wet - 0.58d) / 0.22d));
            }

            return Forest;
        }

        /// <summary>
        /// One surface colour for an equirectangular map (nav globe, body far disc):
        /// the same height/biome/polar-ice rules the terrain uses, in the palette's
        /// authored sRGB. <paramref name="light"/> bakes a little directional relief
        /// into the texel (nav globe); pass 1 for a pure albedo map — a real shader
        /// lights it itself and a second baked light would spin with the world.
        /// </summary>
        internal static Color32 SurfaceColor(
            TerrainPaletteData palette, double height, double seaLevel, double amplitude,
            double latitude, double slopeEast, double slopeNorth, float light, double polarIce = 0d)
        {
            if (palette == null)
            {
                palette = new TerrainPaletteData();
            }

            bool hasSea = seaLevel > -1e29d;
            double rel;
            Color color;

            if (hasSea && height < seaLevel)
            {
                double depth = System.Math.Min(1d, (seaLevel - height) / System.Math.Max(100d, amplitude * 0.5d));
                color = Color.Lerp(palette.Sea, new Color(0.01f, 0.04f, 0.11f, 1f), (float)(depth * 0.8d));
                float shade = 0.82f + (0.18f * light);
                return SurfaceColor32(color, shade);
            }

            if (hasSea)
            {
                rel = System.Math.Max(0d, System.Math.Min(1d, (height - seaLevel) / amplitude));
            }
            else
            {
                rel = System.Math.Max(0d, System.Math.Min(1d, ((height + (amplitude * 0.5d)) / amplitude)));
            }

            if (rel < 0.02d)
            {
                color = palette.Sand;
            }
            else if (rel < 0.08d)
            {
                color = Color.Lerp(palette.Sand, palette.Grass, (float)(rel / 0.08d));
            }
            else if (rel < 0.25d)
            {
                color = Color.Lerp(palette.Grass, palette.Forest, (float)((rel - 0.08d) / 0.17d));
            }
            else if (rel < 0.55d)
            {
                color = Color.Lerp(palette.Forest, palette.Rock, (float)((rel - 0.25d) / 0.30d));
            }
            else
            {
                color = Color.Lerp(palette.Rock, palette.Snow, (float)System.Math.Min(1d, (rel - 0.55d) / 0.45d));
            }

            double absLat = System.Math.Abs(latitude);
            if (absLat > 1.0d)
            {
                color = Color.Lerp(color, palette.Tundra, (float)System.Math.Min(1d, (absLat - 1.0d) / 0.35d));
            }

            double slope = System.Math.Sqrt((slopeEast * slopeEast) + (slopeNorth * slopeNorth));
            if (slope > 0.35d)
            {
                color = Color.Lerp(color, palette.Rock, (float)System.Math.Min(0.85d, (slope - 0.35d) / 1.1d));
            }

            if (slope > 1.2d || rel > 0.9d)
            {
                color = Color.Lerp(color, palette.Snow,
                    (float)System.Math.Min(0.8d, System.Math.Max((slope - 1.2d) / 1.4d, (rel - 0.9d) / 0.1d)));
            }

            // Polar ice cap: same weight and curve as the 3D surface, so a distant
            // disc does not show beige sand where the player would stand on white ice.
            if (polarIce > 0d)
            {
                float w = Mathf.Clamp01((float)(polarIce * 2d));
                w = w * w * (3f - (2f * w));
                color = Color.Lerp(color, palette.Snow, w);
            }

            float shading = 0.55f + (0.45f * light);
            return SurfaceColor32(color, shading);
        }

        internal static Color32 SurfaceColor32(Color color, float shade)
        {
            return new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt(color.r * shade * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(color.g * shade * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(color.b * shade * 255f), 0, 255),
                255);
        }

        private static double Smoothstep01(double t)
        {
            if (t <= 0d)
            {
                return 0d;
            }

            if (t >= 1d)
            {
                return 1d;
            }

            return t * t * (3d - (2d * t));
        }

        private static double Clamp(double v, double min, double max)
        {
            return v < min ? min : (v > max ? max : v);
        }

        private static double Clamp01(double v)
        {
            return v < 0d ? 0d : (v > 1d ? 1d : v);
        }
    }
}
