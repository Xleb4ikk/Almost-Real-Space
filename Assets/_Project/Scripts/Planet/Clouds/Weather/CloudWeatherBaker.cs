using System;
using System.Threading.Tasks;
using UnityEngine;

namespace Galilego.Universe
{
    /// <summary>
    /// Keeps the cloud weather CUBEMAP (R = cover rank, G = depth, B = cluster rank,
    /// A = type — the exact contract the PlanetClouds shader already reads) alive and
    /// evolving. The heavy per-texel evaluation of <see cref="CloudWeatherModel"/> runs on
    /// the thread pool; the main thread only uploads finished pixels (6 SetPixels + Apply).
    ///
    /// Frame compensation: the shader samples the cubemap through
    /// worldToBody = (bodyRotation * windRotation)^-1, so a texel at direction d_F shows the
    /// body-fixed point windRotation * d_F. The bake therefore evaluates the weather at
    /// windRotation * d_F; terrain-locked effects (mountains, coasts) stay glued to the
    /// planet, and between two bakes the pattern simply keeps drifting with the rigid wind.
    /// </summary>
    internal sealed class CloudWeatherBaker : IDisposable
    {
        private const int LutBins = 2048;
        private const double EarthMeanRadiusMeters = 6371000d;

        private readonly int resolution;
        private readonly int texelCount;
        private readonly double radius;
        private readonly WeatherSurfaceMap surface;
        private readonly float[] dirX;
        private readonly float[] dirY;
        private readonly float[] dirZ;
        private readonly float[] texelWeight;
        private readonly Color[][] faces = new Color[6][];
        private readonly float[] coverRaw;
        private readonly float[] depthRaw;
        private readonly float[] typeRaw;
        private readonly float[] clusterRaw;
        private readonly Cubemap cubemap;

        private CloudWeatherSettings settings;
        private CloudWeatherModel model;
        private WeatherSettingsKey settingsKey;
        private float coverage = 0.45f;

        private Task running;
        private bool failed;
        private bool dirty = true;
        private double lastBakedTime = double.NaN;
        private float lastStartRealtime = -100f;
        private float lastComputeSeconds = 0.1f;

        // Published results (written by the worker before the task completes, read afterwards).
        private WeatherFrame latestFrame;
        private float[] latestCdf = new float[LutBins];
        private float[] pendingCdf = new float[LutBins];
        private WeatherFrame pendingFrame;

        public Cubemap Cubemap
        {
            get { return cubemap; }
        }

        public int Resolution
        {
            get { return resolution; }
        }

        public bool Failed
        {
            get { return failed; }
        }

        public CloudWeatherBaker(OrbitingBody body, CloudProfile profile, int resolution)
        {
            this.resolution = Mathf.Clamp(resolution, 48, 384);
            texelCount = this.resolution * this.resolution * 6;
            radius = Math.Max(1000d, body.Radius);

            surface = BakeSurface(body, radius);

            dirX = new float[texelCount];
            dirY = new float[texelCount];
            dirZ = new float[texelCount];
            texelWeight = new float[texelCount];
            coverRaw = new float[texelCount];
            depthRaw = new float[texelCount];
            typeRaw = new float[texelCount];
            clusterRaw = new float[texelCount];

            int faceSize = this.resolution * this.resolution;
            for (int face = 0; face < 6; face++)
            {
                faces[face] = new Color[faceSize];
                for (int y = 0; y < this.resolution; y++)
                {
                    for (int x = 0; x < this.resolution; x++)
                    {
                        float v = ((y + 0.5f) / this.resolution * 2f) - 1f;
                        float u = ((x + 0.5f) / this.resolution * 2f) - 1f;
                        Vector3 d = FaceDirection(face, u, v);
                        int flat = (face * faceSize) + (y * this.resolution) + x;
                        float len = d.magnitude;
                        // solid angle of a cube texel ~ 1 / |p|^3 (p on the unit-offset cube)
                        texelWeight[flat] = 1f / (len * len * len);
                        d /= len;
                        dirX[flat] = d.x;
                        dirY[flat] = d.y;
                        dirZ[flat] = d.z;
                    }
                }
            }

            cubemap = new Cubemap(this.resolution, TextureFormat.RGBAHalf, true)
            {
                name = "CloudWeatherDynamic",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 0,
            };

            Configure(body, profile);
        }

        // Same face layout as CloudNoiseBaker.FaceDirection (kept private there).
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

        private static WeatherSurfaceMap BakeSurface(OrbitingBody body, double radius)
        {
            ITerrainModel terrain = body.Terrain;
            if (terrain == null)
            {
                return WeatherSurfaceMap.Neutral();
            }

            try
            {
                double sea = terrain.GetSeaLevelMeters();
                return WeatherSurfaceMap.Bake(
                    (lat, lon) => terrain.GetRawHeightMeters(body, lat, lon),
                    sea,
                    radius,
                    192);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[CloudWeather] Не удалось снять карту суши/моря, погода без рельефа: " + e.Message);
                return WeatherSurfaceMap.Neutral();
            }
        }

        private struct WeatherSettingsKey : IEquatable<WeatherSettingsKey>
        {
            public int Seed;
            public float Speed;
            public float Storm;
            public float Front;
            public float Tropical;
            public float Itcz;
            public float Season;
            public float LandSea;
            public float Jet;
            public float StormKm;
            public float Hadley;
            public float PolarFront;
            public float PerTrack;
            public float LonOffset;
            public float Spin;
            public float Coverage;
            public float Interval;

            public bool Equals(WeatherSettingsKey o)
            {
                return Seed == o.Seed && Speed == o.Speed && Storm == o.Storm && Front == o.Front
                    && Tropical == o.Tropical && Itcz == o.Itcz && Season == o.Season && LandSea == o.LandSea
                    && Jet == o.Jet && StormKm == o.StormKm && Hadley == o.Hadley && PolarFront == o.PolarFront
                    && PerTrack == o.PerTrack && LonOffset == o.LonOffset && Spin == o.Spin
                    && Coverage == o.Coverage && Interval == o.Interval;
            }

            public override bool Equals(object obj)
            {
                return obj is WeatherSettingsKey k && Equals(k);
            }

            public override int GetHashCode()
            {
                return Seed ^ Speed.GetHashCode();
            }
        }

        private float updateInterval = 0.5f;

        /// <summary>Pushes profile changes into the model (cheap when nothing changed).</summary>
        public void Configure(OrbitingBody body, CloudProfile p)
        {
            var key = new WeatherSettingsKey
            {
                Seed = p.NoiseSeed,
                Speed = p.WeatherSpeed,
                Storm = p.StormIntensity,
                Front = p.FrontStrength,
                Tropical = p.TropicalCyclones,
                Itcz = p.ItczStrength,
                Season = p.SeasonStrength,
                LandSea = p.LandSeaContrast,
                Jet = p.JetSpeedMps,
                StormKm = p.StormRadiusKm,
                Hadley = p.HadleyEdgeDegrees,
                PolarFront = p.PolarFrontDegrees,
                PerTrack = p.StormsPerTrack,
                LonOffset = p.WeatherLongitudeOffsetDegrees,
                Spin = (float)body.SpinAngularSpeed,
                Coverage = p.Coverage,
                Interval = p.WeatherUpdateIntervalSeconds,
            };

            if (model != null && key.Equals(settingsKey))
            {
                return;
            }

            settingsKey = key;
            settings = new CloudWeatherSettings
            {
                Seed = p.NoiseSeed,
                WeatherSpeed = p.WeatherSpeed,
                StormIntensity = p.StormIntensity,
                FrontStrength = p.FrontStrength,
                TropicalCyclones = p.TropicalCyclones,
                ItczStrength = p.ItczStrength,
                SeasonStrength = p.SeasonStrength,
                LandSeaContrast = p.LandSeaContrast,
                JetSpeedMps = p.JetSpeedMps,
                StormRadiusKm = p.StormRadiusKm,
                HadleyEdgeDegrees = p.HadleyEdgeDegrees,
                PolarFrontDegrees = p.PolarFrontDegrees,
                StormsPerTrack = p.StormsPerTrack,
                LongitudeOffsetDegrees = p.WeatherLongitudeOffsetDegrees,
                SpinRadPerSec = body.SpinAngularSpeed,
            };
            coverage = Mathf.Clamp01(p.Coverage);
            updateInterval = Mathf.Max(0.1f, p.WeatherUpdateIntervalSeconds);

            // The running task keeps the old model it captured; the next bake uses the new one.
            model = new CloudWeatherModel(settings, radius, surface);
            dirty = true;
        }

        /// <summary>
        /// Per-frame driver. simTime in seconds, windAngleRad = rigid wind rotation the view
        /// applies this frame, sunDirBody = unit vector body -> star in the shader body frame.
        /// </summary>
        public void Tick(double simTime, double windAngleRad, Vector3 sunDirBody)
        {
            if (failed)
            {
                return;
            }

            if (running != null)
            {
                if (!running.IsCompleted)
                {
                    return;
                }

                if (running.IsFaulted)
                {
                    failed = true;
                    Debug.LogError("[CloudWeather] Ошибка фонового пересчёта погоды: " + running.Exception);
                    running = null;
                    return;
                }

                Upload();
                running = null;
            }

            bool timeMoved = double.IsNaN(lastBakedTime)
                || Math.Abs(simTime - lastBakedTime) * Math.Max(0.0001d, settings.WeatherSpeed) >= 20d;
            if (!dirty && !timeMoved)
            {
                return;
            }

            // Never saturate a core: wait at least 3x the last compute time and the configured interval.
            float now = Time.realtimeSinceStartup;
            float minGap = Mathf.Max(updateInterval, 3f * lastComputeSeconds);
            if (now - lastStartRealtime < minGap)
            {
                return;
            }

            StartBake(simTime, windAngleRad, sunDirBody, now, false);
        }

        /// <summary>Synchronous first bake so the very first rendered frame is already dynamic.</summary>
        public void BakeNow(double simTime, double windAngleRad, Vector3 sunDirBody)
        {
            if (running != null)
            {
                running.Wait();
                running = null;
            }

            StartBake(simTime, windAngleRad, sunDirBody, Time.realtimeSinceStartup, true);
            Upload();
            running = null;
        }

        private void StartBake(double simTime, double windAngleRad, Vector3 sunDirBody, float now, bool synchronous)
        {
            lastStartRealtime = now;
            lastBakedTime = simTime;
            dirty = false;

            CloudWeatherModel m = model;
            double cosW = Math.Cos(windAngleRad);
            double sinW = Math.Sin(windAngleRad);
            var sun = new WVec3(sunDirBody.x, sunDirBody.y, sunDirBody.z);
            float cov = coverage;

            if (synchronous)
            {
                running = Task.CompletedTask;
                Compute(m, simTime, sun, cosW, sinW, cov);
                return;
            }

            running = Task.Run(() => Compute(m, simTime, sun, cosW, sinW, cov));
        }

        private void Compute(CloudWeatherModel m, double simTime, WVec3 sun, double cosW, double sinW, float cov)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            WeatherFrame frame = m.BuildFrame(simTime, sun);

            Parallel.For(0, texelCount, flat =>
            {
                double x = dirX[flat];
                double y = dirY[flat];
                double z = dirZ[flat];
                double bx = (x * cosW) + (z * sinW);
                double bz = (-x * sinW) + (z * cosW);
                CloudWeatherSample s;
                m.Evaluate(frame, bx, y, bz, out s);
                coverRaw[flat] = s.Cover;
                depthRaw[flat] = s.Depth;
                typeRaw[flat] = s.Type;
                clusterRaw[flat] = s.Cluster;
            });

            // Area-weighted rank equalisation (histogram CDF): R and B become uniform on [0,1]
            // over the sphere, so Coverage keeps meaning "fraction of the sphere covered".
            var cdfCover = new float[LutBins];
            var cdfCluster = new float[LutBins];
            BuildCdf(coverRaw, cdfCover);
            BuildCdf(clusterRaw, cdfCluster);

            int faceSize = resolution * resolution;
            Parallel.For(0, 6, face =>
            {
                Color[] pixels = faces[face];
                for (int i = 0; i < faceSize; i++)
                {
                    int flat = (face * faceSize) + i;
                    float uCov = Lookup(cdfCover, coverRaw[flat]);
                    float uCluster = Lookup(cdfCluster, clusterRaw[flat]);
                    float depth = Mathf.Clamp01((0.95f * depthRaw[flat]) + 0.05f + (0.12f * (uCov - 0.5f)));
                    float type = Mathf.Clamp01(typeRaw[flat]);
                    pixels[i] = new Color(uCov, depth, uCluster, type);
                }
            });

            Array.Copy(cdfCover, pendingCdf, LutBins);
            pendingFrame = frame;
            watch.Stop();
            lastComputeSeconds = (float)watch.Elapsed.TotalSeconds;
        }

        private void BuildCdf(float[] values, float[] cdf)
        {
            var hist = new double[LutBins];
            double total = 0d;
            for (int i = 0; i < values.Length; i++)
            {
                float v = values[i];
                int b = (int)(v * LutBins);
                b = b < 0 ? 0 : (b >= LutBins ? LutBins - 1 : b);
                hist[b] += texelWeight[i];
                total += texelWeight[i];
            }

            double acc = 0d;
            for (int b = 0; b < LutBins; b++)
            {
                // mid-rank inside a bin keeps equal values from collapsing to the bin edge
                cdf[b] = (float)((acc + (0.5d * hist[b])) / total);
                acc += hist[b];
            }
        }

        private static float Lookup(float[] cdf, float v)
        {
            float f = (v * LutBins) - 0.5f;
            if (f <= 0f)
            {
                return cdf[0];
            }

            if (f >= LutBins - 1)
            {
                return cdf[LutBins - 1];
            }

            int i = (int)f;
            float t = f - i;
            return cdf[i] + ((cdf[i + 1] - cdf[i]) * t);
        }

        private void Upload()
        {
            for (int face = 0; face < 6; face++)
            {
                cubemap.SetPixels(faces[face], (CubemapFace)face);
            }

            cubemap.Apply(true, false);
            latestFrame = pendingFrame;
            var tmp = latestCdf;
            latestCdf = pendingCdf;
            pendingCdf = tmp;
        }

        /// <summary>
        /// Weather at a direction in the BODY-fixed shader frame (no wind rotation), from the most
        /// recent bake. coverRank is the equalised 0..1 cover (compare with 1 - 1.12 * Coverage to
        /// know whether the shader draws cloud there).
        /// </summary>
        public bool TrySample(Vector3 dirBody, out CloudWeatherSample sample, out float coverRank)
        {
            sample = default(CloudWeatherSample);
            coverRank = 0f;
            WeatherFrame f = latestFrame;
            CloudWeatherModel m = model;
            if (f == null || m == null)
            {
                return false;
            }

            m.EvaluateDirection(f, new WVec3(dirBody.x, dirBody.y, dirBody.z), out sample);
            coverRank = Lookup(latestCdf, sample.Cover);
            return true;
        }

        public void Dispose()
        {
            if (running != null)
            {
                try
                {
                    running.Wait(2000);
                }
                catch (Exception)
                {
                    // faulted task: nothing to wait for
                }

                running = null;
            }

            if (cubemap != null)
            {
                UnityEngine.Object.Destroy(cubemap);
            }
        }
    }
}
