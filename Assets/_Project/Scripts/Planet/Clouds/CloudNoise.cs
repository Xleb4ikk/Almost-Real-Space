using System;
using System.Collections.Generic;
using UnityEngine;

namespace Galilego.Universe
{
    /// <summary>
    /// Pure math of tiled 3D noise (no Unity Texture dependency).
    /// All functions are periodic: the value at p and at p+period·k
    /// (along any axis) is identical — a hard requirement for seamless GPU
    /// wrap (Repeat) at the texture border. The period is passed explicitly on
    /// every call (not fixed in the texture), so the same
    /// lattice serves several octaves at different frequencies.
    ///
    /// Perlin — for the connected, "puffy" base cloud shape. Worley
    /// (cellular) — inverted, gives convex "cumulus" grains;
    /// the combination (Perlin-Worley) is the Horizon Zero Dawn recipe (see the link in
    /// the accompanying .md).
    /// </summary>
    internal static class CloudNoiseGen
    {
        private static uint Hash(int x, int y, int z, int seed)
        {
            unchecked
            {
                uint h = (uint)seed * 374761393u;
                h = (h ^ (uint)x) * 668265263u;
                h ^= (uint)y + 0x9E3779B9u + (h << 6) + (h >> 2);
                h = (h ^ (uint)z) * 2246822519u;
                h ^= h >> 15;
                h *= 2246822519u;
                h ^= h >> 13;
                h *= 3266489917u;
                h ^= h >> 16;
                return h;
            }
        }

        private static int Wrap(int v, int period)
        {
            int m = v % period;
            return m < 0 ? m + period : m;
        }

        /// <summary>Pseudorandom point in [0,1)^3 for a lattice node (Worley feature point).</summary>
        private static Vector3 LatticePoint(int x, int y, int z, int period, int seed)
        {
            uint h = Hash(Wrap(x, period), Wrap(y, period), Wrap(z, period), seed);
            uint hx = h;
            uint hy = h * 2654435761u;
            uint hz = h * 2246822519u;
            return new Vector3(
                (hx & 0xFFFFFF) / (float)0x1000000,
                (hy & 0xFFFFFF) / (float)0x1000000,
                (hz & 0xFFFFFF) / (float)0x1000000);
        }

        /// <summary>Pseudorandom unit gradient for a lattice node (Perlin).</summary>
        private static Vector3 LatticeGradient(int x, int y, int z, int period, int seed)
        {
            uint h = Hash(Wrap(x, period), Wrap(y, period), Wrap(z, period), seed ^ 0x5bd1e995);
            // 12 directions along the cube edges (classic Perlin gradient set).
            switch ((int)(h % 12u))
            {
                case 0: return new Vector3(1, 1, 0).normalized;
                case 1: return new Vector3(-1, 1, 0).normalized;
                case 2: return new Vector3(1, -1, 0).normalized;
                case 3: return new Vector3(-1, -1, 0).normalized;
                case 4: return new Vector3(1, 0, 1).normalized;
                case 5: return new Vector3(-1, 0, 1).normalized;
                case 6: return new Vector3(1, 0, -1).normalized;
                case 7: return new Vector3(-1, 0, -1).normalized;
                case 8: return new Vector3(0, 1, 1).normalized;
                case 9: return new Vector3(0, -1, 1).normalized;
                case 10: return new Vector3(0, 1, -1).normalized;
                default: return new Vector3(0, -1, -1).normalized;
            }
        }

        private static float Quintic(float t)
        {
            return t * t * t * (t * ((t * 6f) - 15f) + 10f);
        }

        /// <summary>Tiled Perlin. p — coordinates in lattice CELLS (not [0,1)); period — integer cell count per axis.</summary>
        public static float Perlin(Vector3 p, int period, int seed)
        {
            int x0 = Mathf.FloorToInt(p.x);
            int y0 = Mathf.FloorToInt(p.y);
            int z0 = Mathf.FloorToInt(p.z);
            float fx = p.x - x0;
            float fy = p.y - y0;
            float fz = p.z - z0;

            float n000 = Vector3.Dot(LatticeGradient(x0, y0, z0, period, seed), new Vector3(fx, fy, fz));
            float n100 = Vector3.Dot(LatticeGradient(x0 + 1, y0, z0, period, seed), new Vector3(fx - 1, fy, fz));
            float n010 = Vector3.Dot(LatticeGradient(x0, y0 + 1, z0, period, seed), new Vector3(fx, fy - 1, fz));
            float n110 = Vector3.Dot(LatticeGradient(x0 + 1, y0 + 1, z0, period, seed), new Vector3(fx - 1, fy - 1, fz));
            float n001 = Vector3.Dot(LatticeGradient(x0, y0, z0 + 1, period, seed), new Vector3(fx, fy, fz - 1));
            float n101 = Vector3.Dot(LatticeGradient(x0 + 1, y0, z0 + 1, period, seed), new Vector3(fx - 1, fy, fz - 1));
            float n011 = Vector3.Dot(LatticeGradient(x0, y0 + 1, z0 + 1, period, seed), new Vector3(fx, fy - 1, fz - 1));
            float n111 = Vector3.Dot(LatticeGradient(x0 + 1, y0 + 1, z0 + 1, period, seed), new Vector3(fx - 1, fy - 1, fz - 1));

            float u = Quintic(fx);
            float v = Quintic(fy);
            float w = Quintic(fz);

            float nx00 = Mathf.Lerp(n000, n100, u);
            float nx10 = Mathf.Lerp(n010, n110, u);
            float nx01 = Mathf.Lerp(n001, n101, u);
            float nx11 = Mathf.Lerp(n011, n111, u);
            float nxy0 = Mathf.Lerp(nx00, nx10, v);
            float nxy1 = Mathf.Lerp(nx01, nx11, v);
            // ~[-1,1] (not strictly normalized for 3D gradients, but stays in range almost always).
            return Mathf.Lerp(nxy0, nxy1, w) * 1.2f;
        }

        /// <summary>Tiled Worley (cellular). Returns the distance to the nearest feature point among the 3x3x3 neighboring cells, in cell units (typically 0..~1.2).</summary>
        public static float Worley(Vector3 p, int period, int seed)
        {
            int xi = Mathf.FloorToInt(p.x);
            int yi = Mathf.FloorToInt(p.y);
            int zi = Mathf.FloorToInt(p.z);

            float minDistSq = 9f;
            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int cx = xi + dx;
                        int cy = yi + dy;
                        int cz = zi + dz;
                        Vector3 feature = LatticePoint(cx, cy, cz, period, seed);
                        Vector3 featureWorld = new Vector3(cx + feature.x, cy + feature.y, cz + feature.z);
                        Vector3 delta = featureWorld - p;
                        float d = delta.sqrMagnitude;
                        if (d < minDistSq)
                        {
                            minDistSq = d;
                        }
                    }
                }
            }

            return Mathf.Sqrt(minDistSq);
        }

        /// <summary>fBm of Perlin sums, period0 — first octave period (cells); each octave doubles the period (required for seamlessness).</summary>
        public static float PerlinFbm(Vector3 pCells0, int period0, int octaves, float gain, int seed)
        {
            float sum = 0f;
            float amp = 1f;
            float totalAmp = 0f;
            int period = period0;
            Vector3 p = pCells0;
            for (int i = 0; i < octaves; i++)
            {
                sum += Perlin(p, period, seed + (i * 101)) * amp;
                totalAmp += amp;
                amp *= gain;
                p *= 2f;
                period *= 2;
            }

            return totalAmp > 0f ? sum / totalAmp : 0f; // ~[-1,1]
        }

        /// <summary>fBm of inverted Worley (1 - distance, clamped to 0..1) — "cumulus" bulges; more octaves give finer erosion.</summary>
        public static float WorleyFbm(Vector3 pCells0, int period0, int octaves, float gain, int seed)
        {
            float sum = 0f;
            float amp = 1f;
            float totalAmp = 0f;
            int period = period0;
            Vector3 p = pCells0;
            for (int i = 0; i < octaves; i++)
            {
                float w = 1f - Mathf.Clamp01(Worley(p, period, seed + (i * 197)));
                sum += w * amp;
                totalAmp += amp;
                amp *= gain;
                p *= 2f;
                period *= 2;
            }

            return totalAmp > 0f ? sum / totalAmp : 0f; // [0,1]
        }

        public static float Remap(float x, float a, float b, float c, float d)
        {
            return c + ((Mathf.Clamp(x, Mathf.Min(a, b), Mathf.Max(a, b)) - a) * (d - c) / Mathf.Max(1e-5f, b - a));
        }
    }

    /// <summary>
    /// Bakes cloud 3D/static textures on the CPU (like AtmosphereOptics bakes
    /// the atmosphere LUTs) — once at PlanetCloudsView start, rebuilt only
    /// when the profile changes. No compute shader is used: resolutions are
    /// deliberately modest (64³/32³/24³) and baking takes fractions of a second — the same
    /// budget as the existing atmosphere LUTs.
    /// </summary>
    internal static class CloudNoiseBaker
    {
        /// <summary>
        /// R = Perlin-Worley base (low frequency, period=3 cells across the whole
        /// texture — "medium" cumulus shapes). G/B/A = fBm of inverted
        /// Worley at three increasing frequencies (period 4/7/11) — erosion weights
        /// in the shader (SampleCloudDensity), from coarse to fine.
        /// </summary>
        public static Texture3D BuildShapeTexture(int resolution, int seed)
        {
            resolution = Mathf.Clamp(resolution, 8, 128);
            var pixels = new Color[resolution * resolution * resolution];

            // Six base cells per tile. Every octave is band-limited to the voxel
            // grid: the old 4-octave Perlin / 3-octave Worley stacks reached a
            // 48-cell period on 64 voxels (1.33 voxels per cell), which baked
            // alias grain into the texture — the sphere then thresholded that
            // grain into jagged, pixel-scale silhouettes. With up to 3 octaves
            // (periods 6/12/24) a 96+ voxel tile keeps >= 4 voxels per cell.
            // The periodic domain warp bends the lattice into organic, connected
            // shapes (q(p+1) = q(p) + 1, so the tile stays seamless).
            const int basePeriod = 6;
            const float warpAmplitude = 0.055f;
            int octaves = resolution >= 88 ? 3 : 2;
            int smallOctaves = resolution >= 72 ? 2 : 1;
            System.Threading.Tasks.Parallel.For(0, resolution, z =>
            {
                for (int y = 0; y < resolution; y++)
                {
                    for (int x = 0; x < resolution; x++)
                    {
                        Vector3 uvw = new Vector3(x, y, z) / resolution;

                        float warpX = CloudNoiseGen.PerlinFbm(uvw * 3f, 3, 2, 0.5f, seed + 811);
                        float warpY = CloudNoiseGen.PerlinFbm(uvw * 3f, 3, 2, 0.5f, seed + 1223);
                        float warpZ = CloudNoiseGen.PerlinFbm(uvw * 3f, 3, 2, 0.5f, seed + 1637);
                        Vector3 q = uvw + (new Vector3(warpX, warpY, warpZ) * warpAmplitude);

                        float perlin = CloudNoiseGen.PerlinFbm(q * basePeriod, basePeriod, octaves, 0.5f, seed);
                        perlin = (perlin * 0.5f) + 0.5f; // -> [0,1]

                        float worleyBase = CloudNoiseGen.WorleyFbm(q * basePeriod, basePeriod, octaves, 0.5f, seed + 991);

                        // Horizon Zero Dawn recipe: Worley "inflates" Perlin while keeping connectivity.
                        float perlinWorley = CloudNoiseGen.Remap(perlin, worleyBase - 1f, 1f, 0f, 1f);

                        float w1 = CloudNoiseGen.WorleyFbm(q * 4, 4, smallOctaves, 0.5f, seed + 13);
                        float w2 = CloudNoiseGen.WorleyFbm(q * 7, 7, smallOctaves, 0.5f, seed + 29);
                        float w3 = CloudNoiseGen.WorleyFbm(q * 10, 10, smallOctaves, 0.5f, seed + 47);

                        int i = x + (y * resolution) + (z * resolution * resolution);
                        pixels[i] = new Color(perlinWorley, w1, w2, w3);
                    }
                }
            });

            // Equalise the Perlin-Worley base (R) to a uniform [0,1] distribution.
            // Raw Perlin-Worley sits in a narrow band (~0.45..0.84, mean 0.67) and
            // left almost no billow contrast: a low coverage threshold filled the
            // whole cell into flat slabs. A uniform base makes the shader's
            // coverage threshold mean exactly "fraction of the cell above threshold",
            // so puffs break into real cumulus with holes between them.
            var sortedR = new float[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                sortedR[i] = pixels[i].r;
            }

            Array.Sort(sortedR);
            int count = sortedR.Length;
            for (int i = 0; i < pixels.Length; i++)
            {
                float value = pixels[i].r;
                int lo = 0;
                int hi = count;
                while (lo < hi)
                {
                    int mid = (lo + hi) >> 1;
                    if (sortedR[mid] < value)
                    {
                        lo = mid + 1;
                    }
                    else
                    {
                        hi = mid;
                    }
                }

                float uniform = Mathf.Clamp01((lo + 0.5f) / count);
                Color c = pixels[i];
                pixels[i] = new Color(uniform, c.g, c.b, c.a);
            }

            return ToTexture3D(pixels, resolution, TextureFormat.RGBA32);
        }

        /// <summary>RGB = 3 octaves of Worley fBm at increasing frequency (period 3/6/10) — fine edge erosion ("smoke" at the base).</summary>
        public static Texture3D BuildDetailTexture(int resolution, int seed)
        {
            resolution = Mathf.Clamp(resolution, 4, 64);
            var pixels = new Color[resolution * resolution * resolution];

            // Keep the finest Worley octave (period 20) at >= 3.2 voxels per cell:
            // on a 32³ tile it was 1.6 voxels/cell, which baked the salt-and-pepper
            // "вкрапления" straight into the detail field. Use 64³ (profile
            // DetailTextureResolution) with the same 3/6/10 periods, 2 octaves each.
            // A periodic low-frequency domain warp bends the Worley cells into
            // organic cumulus billows instead of a regular honeycomb lattice
            // (the honeycomb read as embossed leather under directional shading).
            const float warpAmplitude = 0.10f;
            System.Threading.Tasks.Parallel.For(0, resolution, z =>
            {
                for (int y = 0; y < resolution; y++)
                {
                    for (int x = 0; x < resolution; x++)
                    {
                        Vector3 uvw = new Vector3(x, y, z) / resolution;

                        float wx = CloudNoiseGen.PerlinFbm(uvw * 2f, 2, 2, 0.5f, seed + 811);
                        float wy = CloudNoiseGen.PerlinFbm(uvw * 2f, 2, 2, 0.5f, seed + 1223);
                        float wz = CloudNoiseGen.PerlinFbm(uvw * 2f, 2, 2, 0.5f, seed + 1637);
                        Vector3 q = uvw + (new Vector3(wx, wy, wz) * warpAmplitude);

                        // Mix each Worley octave with a same-scale Perlin fBm:
                        // pure Worley cells form a regular honeycomb lattice that
                        // read as embossed leather under directional billow shading;
                        // the Perlin share turns the cells into irregular, fluffy
                        // puffs while keeping the rounded Worley volumes.
                        float p1 = (CloudNoiseGen.PerlinFbm(q * 3f, 3, 2, 0.5f, seed + 911) * 0.5f) + 0.5f;
                        float p2 = (CloudNoiseGen.PerlinFbm(q * 6f, 6, 2, 0.5f, seed + 917) * 0.5f) + 0.5f;
                        float p3 = (CloudNoiseGen.PerlinFbm(q * 10f, 10, 2, 0.5f, seed + 931) * 0.5f) + 0.5f;
                        float d1 = (0.55f * CloudNoiseGen.WorleyFbm(q * 3, 3, 2, 0.5f, seed + 501)) + (0.45f * p1);
                        float d2 = (0.55f * CloudNoiseGen.WorleyFbm(q * 6, 6, 2, 0.5f, seed + 613)) + (0.45f * p2);
                        float d3 = (0.55f * CloudNoiseGen.WorleyFbm(q * 10, 10, 2, 0.5f, seed + 727)) + (0.45f * p3);

                        int i = x + (y * resolution) + (z * resolution * resolution);
                        pixels[i] = new Color(d1, d2, d3, 1f);
                    }
                }
            });

            return ToTexture3D(pixels, resolution, TextureFormat.RGB24);
        }

        private static Vector3 FaceDirection(int face, float u, float v)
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

        private static float UnitNoise(Vector3 direction, int period, int octaves, float gain, int seed)
        {
            float value = CloudNoiseGen.PerlinFbm(direction * period, period, octaves, gain, seed);
            return Mathf.Clamp01((value * 0.5f) + 0.5f);
        }

        private static Vector3 WarpDirection(Vector3 direction, int scale, int seed)
        {
            float x = UnitNoise(direction, Mathf.Max(2, scale / 2), 2, 0.5f, seed + 811);
            float y = UnitNoise(direction, Mathf.Max(2, scale / 2), 2, 0.5f, seed + 1223);
            float z = UnitNoise(direction, Mathf.Max(2, scale / 2), 2, 0.5f, seed + 1637);
            Vector3 warp = new Vector3(x, y, z) - new Vector3(0.5f, 0.5f, 0.5f);
            return (direction + (warp * 0.18f)).normalized;
        }

        public static Cubemap BuildWeatherCubemap(
            int resolution,
            float weatherCellMeters,
            float clearZoneCellMeters,
            float clearZoneFraction,
            float clearZoneSoftness,
            double planetRadius,
            int seed)
        {
            resolution = Mathf.Clamp(resolution, 16, 256);
            int weatherPeriod = Mathf.Clamp(
                Mathf.RoundToInt((float)((2.0 * Math.PI * planetRadius) / Math.Max(1.0, weatherCellMeters))),
                2, 32);
            int clearPeriod = Mathf.Clamp(
                Mathf.RoundToInt((float)((2.0 * Math.PI * planetRadius) / Math.Max(1.0, clearZoneCellMeters))),
                2, 32);

            var faces = new Color[6][];
            var clearFields = new float[6][];
            var clearValues = new List<float>(resolution * resolution * 6);
            for (int face = 0; face < 6; face++)
            {
                faces[face] = new Color[resolution * resolution];
                clearFields[face] = new float[resolution * resolution];
            }

            for (int face = 0; face < 6; face++)
            {
                for (int y = 0; y < resolution; y++)
                {
                    float v = (y + 0.5f) / resolution;
                    for (int x = 0; x < resolution; x++)
                    {
                        float u = (x + 0.5f) / resolution;
                        Vector3 direction = FaceDirection(face, u, v).normalized;
                        Vector3 warped = WarpDirection(direction, weatherPeriod, seed);

                        float broad = UnitNoise(warped, weatherPeriod, 4, 0.55f, seed + 71);
                        float medium = UnitNoise(direction, weatherPeriod * 2, 3, 0.5f, seed + 173);
                        float coverage = Mathf.Clamp01(((broad * 0.72f) + (medium * 0.28f) - 0.16f) / 0.68f);

                        float size = UnitNoise(warped, Mathf.Max(2, weatherPeriod - 1), 3, 0.55f, seed + 311);
                        size = Mathf.Clamp01((size - 0.2f) / 0.6f);
                        float clear = UnitNoise(direction, clearPeriod, 3, 0.5f, seed + 577);
                        float storm = Mathf.Clamp01((coverage * 0.65f) + (size * 0.35f));

                        int index = x + (y * resolution);
                        faces[face][index] = new Color(coverage, size, clear, storm);
                        clearFields[face][index] = clear;
                        clearValues.Add(clear);
                    }
                }
            }

            float[] sortedClear = clearValues.ToArray();
            Array.Sort(sortedClear);
            float fraction = Mathf.Clamp(clearZoneFraction, 0f, 0.1f);
            int thresholdIndex = Mathf.Clamp(
                Mathf.FloorToInt((sortedClear.Length - 1) * (1f - fraction)),
                0,
                sortedClear.Length - 1);
            float threshold = sortedClear[thresholdIndex];
            float softness = Mathf.Max(0.001f, clearZoneSoftness);

            var weather = new Cubemap(resolution, TextureFormat.RGBAHalf, true)
            {
                name = "CloudWeather",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 0,
            };

            for (int face = 0; face < 6; face++)
            {
                Color[] pixels = faces[face];
                for (int i = 0; i < pixels.Length; i++)
                {
                    float clear = clearFields[face][i];
                    float t = Mathf.Clamp01((clear - (threshold - softness)) / (softness * 2f));
                    pixels[i].b = t * t * (3f - (2f * t));
                }

                weather.SetPixels(pixels, (CubemapFace)face);
            }

            weather.Apply(true, false);
            return weather;
        }

        /// <summary>
        /// Earth-like meteorological field for the volumetric EarthClusters renderer.
        ///
        /// R — synoptic cloud-cover potential, rank-equalised to a uniform
        ///     distribution over the sphere. Thresholded at (1 - Coverage * 1.12),
        ///     so Coverage is the fraction of the sphere that belongs to a cloud
        ///     system. Because the base wavelength is the synoptic cell (see
        ///     SCALE below), the covered area forms large coherent systems with
        ///     clear sky between them instead of fine scattered speckle.
        /// G — vertical development / cloud-top height potential (0..1), correlated
        ///     with the systems (deep cores are taller, fringes are low cumulus).
        /// B — mesoscale clumping field, rank-equalised to uniform [0,1]: cloud
        ///     clumps and lanes at ~1/2.6 of the synoptic wavelength. The shader
        ///     uses it to split the fringe of a system into separate clusters and
        ///     open gaps between them while the dense core stays solid.
        /// A — cloud type: 0 = smooth stratiform deck, 1 = cellular cumulus /
        ///     puffy convective field. Cores of systems read as stratiform sheets,
        ///     fair-weather fringes and gaps as cellular cumulus.
        ///
        /// SCALE: UnitNoise samples Perlin at direction * frequency with
        /// |direction| = 1, i.e. frequency is lattice cells per radian: one cell
        /// spans R / frequency metres on the surface. Frequency = R / cell gives
        /// one synoptic cell per weatherCellMeters (for Terra's 197 km cell that
        /// is 6 cells/radian). Earlier code passed 2πR / cell, which put 2π more
        /// cells around the sphere than intended — a 197 km synoptic cell became
        /// a ~30 km ripple, and the 4 stacked octaves turned the whole weather
        /// map into uniform salt-and-pepper noise. The octaves inside UnitNoise
        /// then supply the real L/2, L/4 hierarchy.
        ///
        /// weatherCellMeters is the ALREADY planet-scaled synoptic wavelength
        /// (Earth reference × body.Radius / Earth radius), so cloud systems keep
        /// their proportions relative to the planet.
        /// </summary>
        public static Cubemap BuildEarthWeatherCubemap(
            int resolution,
            float weatherCellMeters,
            double planetRadius,
            int seed,
            float weatherLongitudeOffsetDegrees = 0f)
        {
            resolution = Mathf.Clamp(resolution, 32, 512);
            // Lattice cells per radian: one synoptic cell ~ weatherCellMeters across.
            int weatherFrequency = Mathf.Clamp(
                Mathf.RoundToInt((float)(planetRadius / Math.Max(1.0, weatherCellMeters))),
                2, 32);
            int planFrequency = Mathf.Max(2, Mathf.RoundToInt(weatherFrequency * 0.5f));
            int mesoFrequency = Mathf.Max(2, Mathf.RoundToInt(weatherFrequency * 2.5f));
            int fineFrequency = Mathf.Max(2, Mathf.RoundToInt(weatherFrequency * 4.5f));
            int clusterFrequency = Mathf.Max(2, Mathf.RoundToInt(weatherFrequency * 2.6f));
            int typeFrequency = Mathf.Max(2, weatherFrequency * 2);
            float yaw = weatherLongitudeOffsetDegrees * Mathf.Deg2Rad;
            float yawCos = Mathf.Cos(yaw);
            float yawSin = Mathf.Sin(yaw);

            int count = resolution * resolution * 6;
            var coverageRaw = new float[count];
            var clusterValues = new float[count];
            var depthValues = new float[count];
            var typeValues = new float[count];

            // Pure-math per-texel work: evaluate all six faces in parallel (the
            // 256² weather bake was the bulk of a ~100 s single-threaded load).
            int faceSize = resolution * resolution;
            System.Threading.Tasks.Parallel.For(0, count, flat =>
            {
                int face = flat / faceSize;
                int rem = flat - (face * faceSize);
                int y = rem / resolution;
                int x = rem - (y * resolution);
                float v = ((y + 0.5f) / resolution * 2f) - 1f;
                float u = ((x + 0.5f) / resolution * 2f) - 1f;
                Vector3 faceDir = FaceDirection(face, u, v).normalized;
                // Weather cubemap coordinates are the SHADER's body frame
                // (AstroFrame sim axes): the astro body-frame +Z north pole
                // was mapped to +Y by the (x, z, -y) bridge, so +Y is the
                // spin axis and longitude runs (cos L, 0, -sin L). The yaw
                // rotation below turns the field about +Y (the pole), so the
                // weather changes longitude without moving the poles or
                // changing the global coverage.
                Vector3 direction = new Vector3(
                    (faceDir.x * yawCos) + (faceDir.z * yawSin),
                    faceDir.y,
                    (-faceDir.x * yawSin) + (faceDir.z * yawCos)).normalized;

                Vector3 warped = WarpDirection(direction, weatherFrequency, seed);
                // Synoptic systems: one base frequency (weather cell) with
                // its own octave hierarchy, plus a half-frequency planetary
                // field so some systems grow much larger than others. The
                // smaller terms only rough the outlines into ragged fronts.
                float main = UnitNoise(warped, weatherFrequency, 4, 0.5f, seed + 71);
                float plan = UnitNoise(warped, planFrequency, 2, 0.5f, seed + 911);
                float meso = UnitNoise(direction, mesoFrequency, 2, 0.5f, seed + 173);
                float fine = UnitNoise(warped, fineFrequency, 2, 0.5f, seed + 311);
                float rawCov = 0.5f
                    + (0.22f * (plan - 0.5f))
                    + (0.52f * (main - 0.5f))
                    + (0.12f * (meso - 0.5f))
                    + (0.10f * (fine - 0.5f));

                // Independent mesoscale clumping field (its own warp and
                // seeds) so clusters do not line up with the cover contours.
                Vector3 clusterWarped = WarpDirection(direction, clusterFrequency, seed + 555);
                float rawCluster = UnitNoise(clusterWarped, clusterFrequency, 2, 0.5f, seed + 1051);

                // Vertical development and type are large-scale fields:
                // deep systems grow tall tops, their cores read as
                // stratiform decks, fair-weather fringes as cumulus.
                float rawDepth = (0.60f * (main - 0.5f)) + (0.40f * (plan - 0.5f)) + (0.25f * (meso - 0.5f));
                float typeNoise = UnitNoise(warped, typeFrequency, 2, 0.5f, seed + 733);

                coverageRaw[flat] = rawCov;
                clusterValues[flat] = rawCluster;
                // Coverage-coupled part is added after rank equalisation.
                depthValues[flat] = 0.30f + (1.30f * rawDepth);
                typeValues[flat] = typeNoise;
            });

            // Rank-equalise coverage and clumping to a uniform [0,1] over the
            // sphere: coverage then means an exact area fraction, and the clump
            // field has a known distribution for the shader's cluster threshold.
            float[] uniformCov = RankEqualise(coverageRaw);
            float[] uniformCluster = RankEqualise(clusterValues);

            var weather = new Cubemap(resolution, TextureFormat.RGBAHalf, true)
            {
                name = "CloudWeatherEarth",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 0,
            };

            var pixels = new Color[resolution * resolution];
            for (int face = 0; face < 6; face++)
            {
                for (int y = 0; y < resolution; y++)
                {
                    for (int x = 0; x < resolution; x++)
                    {
                        int flat = ((face * resolution) + y) * resolution + x;
                        float uCov = uniformCov[flat];
                        float uCluster = uniformCluster[flat];

                        float depth = Mathf.Clamp01(depthValues[flat] + (0.40f * (uCov - 0.5f)));
                        float type = Mathf.Clamp01(
                            0.52f
                            + (0.62f * (typeValues[flat] - 0.5f))
                            + (0.18f * (uCluster - 0.5f))
                            + (0.20f * (depth - 0.35f)));
                        pixels[(y * resolution) + x] = new Color(uCov, depth, uCluster, type);
                    }
                }

                weather.SetPixels(pixels, (CubemapFace)face);
            }

            weather.Apply(true, false);
            return weather;
        }

        /// <summary>Maps values to uniform [0,1] by rank (ties impossible for continuous noise).</summary>
        private static float[] RankEqualise(float[] values)
        {
            int count = values.Length;
            var order = new int[count];
            var sorted = new float[count];
            Array.Copy(values, sorted, count);
            for (int i = 0; i < count; i++)
            {
                order[i] = i;
            }

            Array.Sort(sorted, order);
            var uniform = new float[count];
            for (int rank = 0; rank < count; rank++)
            {
                uniform[order[rank]] = (rank + 0.5f) / count;
            }

            return uniform;
        }

        private static Texture3D ToTexture3D(Color[] pixels, int resolution, TextureFormat format)
        {
            var tex = new Texture3D(resolution, resolution, resolution, format, true)
            {
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 0,
            };
            tex.SetPixels(pixels);
            tex.Apply(true, false);
            return tex;
        }
    }
}
