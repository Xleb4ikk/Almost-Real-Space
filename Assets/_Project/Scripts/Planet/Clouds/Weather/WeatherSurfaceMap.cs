using System;

namespace Galilego.Universe
{
    /// <summary>
    /// Coarse, static surface description the weather model needs to tell land from
    /// sea and to feel mountains: an equirectangular lat/lon grid baked ONCE from the
    /// body's terrain (ITerrainModel). Weather itself never touches the terrain:
    /// the model only reads these small float arrays, so it stays thread-safe and cheap.
    ///
    /// Fields (all bilinear-sampled):
    ///   Land          0 sea .. 1 land (hard coast, softened by bilinear filtering)
    ///   LandBlur      land fraction smoothed over ~8 deg  (coastal vs inland climate)
    ///   Continental   land fraction smoothed over ~22 deg (deep interior = dry, big sea = moist)
    ///   SlopeE/N      terrain slope along east/north (m/m, dimensionless) of the smoothed relief
    ///                 — used for orographic lift (wind · slope)
    /// </summary>
    internal sealed class WeatherSurfaceMap
    {
        public readonly int Width;
        public readonly int Height;
        public readonly bool HasSea;

        private readonly float[] land;
        private readonly float[] landSoft;
        private readonly float[] landBlur;
        private readonly float[] continental;
        private readonly float[] slopeE;
        private readonly float[] slopeN;

        private WeatherSurfaceMap(int width, int height, bool hasSea)
        {
            Width = width;
            Height = height;
            HasSea = hasSea;
            int n = width * height;
            land = new float[n];
            landSoft = new float[n];
            landBlur = new float[n];
            continental = new float[n];
            slopeE = new float[n];
            slopeN = new float[n];
        }

        /// <summary>No terrain information: uniform, mildly maritime surface, no mountains.</summary>
        public static WeatherSurfaceMap Neutral()
        {
            var map = new WeatherSurfaceMap(4, 2, false);
            for (int i = 0; i < map.land.Length; i++)
            {
                map.land[i] = 0.25f;
                map.landSoft[i] = 0.25f;
                map.landBlur[i] = 0.25f;
                map.continental[i] = 0.25f;
            }

            return map;
        }

        /// <summary>
        /// Bakes the map. rawHeightMeters(lat, lon) must return relief above Radius
        /// WITHOUT the sea clamp (ITerrainModel.GetRawHeightMeters); seaLevelMeters &lt;= -1e29
        /// means "no sea", and the surface is then treated as neutral (a world with no
        /// ocean has no land/sea contrast to model).
        /// </summary>
        public static WeatherSurfaceMap Bake(
            Func<double, double, double> rawHeightMeters,
            double seaLevelMeters,
            double radiusMeters,
            int width)
        {
            if (rawHeightMeters == null || seaLevelMeters <= -1e29d || double.IsNaN(seaLevelMeters))
            {
                return Neutral();
            }

            width = Math.Max(32, Math.Min(512, width));
            int height = Math.Max(16, width / 2);
            var map = new WeatherSurfaceMap(width, height, true);
            var relief = new float[width * height];

            double dLon = WeatherMath.TwoPi / width;
            double dLat = Math.PI / height;
            for (int j = 0; j < height; j++)
            {
                double lat = -(Math.PI * 0.5d) + ((j + 0.5d) * dLat);
                for (int i = 0; i < width; i++)
                {
                    double lon = (i + 0.5d) * dLon;
                    double h = rawHeightMeters(lat, lon) - seaLevelMeters;
                    int idx = (j * width) + i;
                    bool isLand = h > 0d;
                    map.land[idx] = isLand ? 1f : 0f;
                    relief[idx] = isLand ? (float)h : 0f;
                }
            }

            Array.Copy(map.land, map.landSoft, map.land.Length);
            BoxBlurAngular(map.landSoft, width, height, 1.8d * WeatherMath.Deg, 2);
            Array.Copy(map.land, map.landBlur, map.land.Length);
            BoxBlurAngular(map.landBlur, width, height, 8d * WeatherMath.Deg, 3);
            Array.Copy(map.land, map.continental, map.land.Length);
            BoxBlurAngular(map.continental, width, height, 22d * WeatherMath.Deg, 3);

            // Smoothed relief (about two cells) so the slope is the range-scale one, not noise.
            BoxBlurAngular(relief, width, height, 2.2d * dLat, 2);
            for (int j = 0; j < height; j++)
            {
                double lat = -(Math.PI * 0.5d) + ((j + 0.5d) * dLat);
                double cosLat = Math.Max(0.08d, Math.Cos(lat));
                double dy = radiusMeters * dLat * 2d;
                double dx = radiusMeters * cosLat * dLon * 2d;
                for (int i = 0; i < width; i++)
                {
                    int iw = (i - 1 + width) % width;
                    int ie = (i + 1) % width;
                    int js = Math.Max(0, j - 1);
                    int jn = Math.Min(height - 1, j + 1);
                    double dhE = relief[(j * width) + ie] - relief[(j * width) + iw];
                    double dhN = relief[(jn * width) + i] - relief[(js * width) + i];
                    int idx = (j * width) + i;
                    map.slopeE[idx] = (float)(dhE / dx);
                    map.slopeN[idx] = (float)(dhN / dy);
                }
            }

            return map;
        }

        /// <summary>
        /// Box blur of angular radius radiusRad on the sphere grid. The longitude
        /// kernel widens by 1/cos(lat) so the blur is isotropic on the globe.
        /// </summary>
        private static void BoxBlurAngular(float[] data, int width, int height, double radiusRad, int passes)
        {
            double dLon = WeatherMath.TwoPi / width;
            double dLat = Math.PI / height;
            var tmp = new float[width];
            var column = new float[height];

            for (int pass = 0; pass < passes; pass++)
            {
                // Longitude pass (wraps).
                for (int j = 0; j < height; j++)
                {
                    double lat = -(Math.PI * 0.5d) + ((j + 0.5d) * dLat);
                    double cosLat = Math.Max(0.05d, Math.Cos(lat));
                    int r = (int)Math.Round(radiusRad / (cosLat * dLon) / Math.Sqrt(passes));
                    r = Math.Max(0, Math.Min((width / 2) - 1, r));
                    if (r == 0)
                    {
                        continue;
                    }

                    int row = j * width;
                    double sum = 0d;
                    for (int k = -r; k <= r; k++)
                    {
                        sum += data[row + ((k + width) % width)];
                    }

                    double inv = 1d / ((2 * r) + 1);
                    for (int i = 0; i < width; i++)
                    {
                        tmp[i] = (float)(sum * inv);
                        sum += data[row + ((i + r + 1) % width)];
                        sum -= data[row + ((i - r + width) % width)];
                    }

                    Array.Copy(tmp, 0, data, row, width);
                }

                // Latitude pass (clamped at the poles).
                int rl = (int)Math.Round(radiusRad / dLat / Math.Sqrt(passes));
                rl = Math.Max(0, Math.Min(height / 2, rl));
                if (rl == 0)
                {
                    continue;
                }

                for (int i = 0; i < width; i++)
                {
                    for (int j = 0; j < height; j++)
                    {
                        column[j] = data[(j * width) + i];
                    }

                    for (int j = 0; j < height; j++)
                    {
                        double sum = 0d;
                        int count = 0;
                        int lo = Math.Max(0, j - rl);
                        int hi = Math.Min(height - 1, j + rl);
                        for (int k = lo; k <= hi; k++)
                        {
                            sum += column[k];
                            count++;
                        }

                        data[(j * width) + i] = (float)(sum / count);
                    }
                }
            }
        }

        private static float Bilinear(float[] a, int width, int height, double lat, double lon)
        {
            double fx = (lon / WeatherMath.TwoPi * width) - 0.5d;
            double fy = ((lat + (Math.PI * 0.5d)) / Math.PI * height) - 0.5d;
            fx -= Math.Floor(fx / width) * width;
            int x0 = (int)Math.Floor(fx);
            double tx = fx - x0;
            int x1 = (x0 + 1) % width;
            x0 %= width;
            int y0 = (int)Math.Floor(fy);
            double ty = fy - y0;
            int y1 = Math.Min(height - 1, Math.Max(0, y0 + 1));
            y0 = Math.Min(height - 1, Math.Max(0, y0));

            double a00 = a[(y0 * width) + x0];
            double a10 = a[(y0 * width) + x1];
            double a01 = a[(y1 * width) + x0];
            double a11 = a[(y1 * width) + x1];
            double top = a00 + ((a10 - a00) * tx);
            double bottom = a01 + ((a11 - a01) * tx);
            return (float)(top + ((bottom - top) * ty));
        }

        public double Land(double lat, double lon)
        {
            return Bilinear(land, Width, Height, lat, lon);
        }

        /// <summary>Land fraction softened over ~2 degrees: removes grid-scale jaggies from cloud edges.</summary>
        public double LandSoft(double lat, double lon)
        {
            return Bilinear(landSoft, Width, Height, lat, lon);
        }

        public double LandBlur(double lat, double lon)
        {
            return Bilinear(landBlur, Width, Height, lat, lon);
        }

        public double Continental(double lat, double lon)
        {
            return Bilinear(continental, Width, Height, lat, lon);
        }

        public void Slope(double lat, double lon, out double east, out double north)
        {
            if (!HasSea)
            {
                east = 0d;
                north = 0d;
                return;
            }

            east = Bilinear(slopeE, Width, Height, lat, lon);
            north = Bilinear(slopeN, Width, Height, lat, lon);
        }
    }
}
