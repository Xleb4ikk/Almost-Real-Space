using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Galilego.Core;
using Galilego.Universe;

namespace Galilego.Stand
{
    /// <summary>Configuration of one Gravity Stand ephemeris bake.</summary>
    [Serializable]
    public sealed class GravityStandBakeSettings
    {
        public int degree = GravityStandEphemerisPlan.DefaultDegree;
        public double phasePerStep = GravityStandEphemerisPlan.DefaultPhasePerStep;
        public double maxStepSeconds = GravityStandEphemerisPlan.DefaultMaxStepSeconds;
        public double quantBudgetMeters = GravityStandEphemerisPlan.DefaultQuantBudgetMeters;
        public bool solar1Pn = true;
        public bool useEih1Pn = true;
        public bool useUniformSteps = true;
        public bool useBodyOblateness = true;
        public bool useDe441Perturbers = true;

        public BakeConfig ToBakeConfig()
        {
            return new BakeConfig
            {
                Degree = degree,
                PhasePerStep = phasePerStep,
                MaxStepSeconds = maxStepSeconds,
                QuantBudgetMeters = quantBudgetMeters,
                Integrator = BakeIntegrator.Dop853Fixed,
                Solar1Pn = solar1Pn,
                UseEih1Pn = useEih1Pn,
                UseUniformSteps = useUniformSteps,
                UseBodyOblateness = useBodyOblateness,
                UseDe441Perturbers = useDe441Perturbers
            };
        }

        public string Describe()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "DOP853 fixed, шаг≤{0:F0} с, фаза/шаг {1:F2}, degree {2}, {3}, {4}, 1PN={5}, J2/J4/J6={6}, DE441={7}, банк={8:F1} м",
                maxStepSeconds, phasePerStep, degree,
                useUniformSteps ? "равномерный шаг + Hermite-выборка узлов" : "пошаговая выборка узлов",
                "BE2 (float64)", useEih1Pn ? "EIH (все основные тела)" : solar1Pn ? "Солнце" : "выкл",
                useBodyOblateness ? "вкл" : "выкл",
                useDe441Perturbers ? "вкл" : "выкл", quantBudgetMeters);
        }
    }

    /// <summary>Result metadata of a bake / loaded product.</summary>
    [Serializable]
    public sealed class GravityStandBakeInfo
    {
        public string startUtc;
        public string endUtc;
        public double spanYears;
        public double spanSeconds;
        public int bodyCount;
        public int segmentCount;
        public long bytes;
        public double bakeSeconds;
        public string createdAtUtc;
        public string settingsDescription;
        public int degree;
        public double phasePerStep;
        public double maxStepSeconds;
        public bool compress;
        public double quantBudgetMeters;
        public bool solar1Pn;
        public bool useEih1Pn;
        public bool useUniformSteps;
        public bool useBodyOblateness;
        public bool useDe441Perturbers;
        public int perturberCount;
        public double perturberTotalGmM3S2;
        public string directory;
    }

    /// <summary>One verification row: residuals against JPL Horizons reference states.</summary>
    public sealed class GravityStandVerificationRow
    {
        public string label;
        public string utc;
        public double secondsFromEpoch;
        public double maxBodyKm;
        public string worstBody;
        public double jupiterBaryKm;
        public double saturnBaryKm;
        public double uranusBaryKm;
        public double neptuneBaryKm;
        public double earthBaryKm;
        public double jupiterKm;
        public double saturnKm;
        public double uranusKm;
        public double neptuneKm;
        public double earthKm;
    }

    public sealed class GravityStandVerificationSummary
    {
        public List<GravityStandVerificationRow> rows = new List<GravityStandVerificationRow>();
        public double initialMaxBodyMeters;
        public string initialWorstBody;
        public double worstBaryKm;
        public string worstBaryEpoch;
    }

    /// <summary>
    /// Pure-C# Gravity Stand ephemeris product service: bakes through the game's
    /// EphemerisBaker (DOP853 fixed, same force model + Chebyshev BE2 files),
    /// loads a fresh StarSystem with the files attached (optionally into RAM),
    /// and measures residuals against the JPL Horizons check states embedded in
    /// the dataset. No UnityEngine types here: the console probe and the Unity
    /// stand call exactly the same code.
    /// </summary>
    public static class GravityStandEphemerisService
    {
        public const double YearSeconds = 365d * 86400d;
        public const int MemorySegmentCap = 300000;

        public static string SpanKey(GravityStandClock clock, double endSeconds)
        {
            DateTime startUtc = GravityStandTime.UtcJdToDateTime(clock.EpochUtcJd);
            DateTime endUtc = clock.SecondsToUtcDateTime(endSeconds);
            return startUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "_"
                + endUtc.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture);
        }

        public static double EndSecondsToYears(double endSeconds)
        {
            return endSeconds / YearSeconds;
        }

        public static GravityStandBakeInfo Bake(
            SolarSystemDataset data,
            double endSeconds,
            string outputDirectory,
            GravityStandBakeSettings settings,
            Action<double, string> progress,
            Func<bool> cancelled,
            string perturberFilePath = null)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (settings == null) settings = new GravityStandBakeSettings();
            if (!(endSeconds > 0d)) throw new ArgumentOutOfRangeException(nameof(endSeconds), "Дата окончания должна быть позже эпохи 01.01.1970 00:00 UTC.");
            GravityStandClock clock = data.CreateClock();
            double spanYears = EndSecondsToYears(endSeconds);
            if (spanYears > 5000d) throw new ArgumentOutOfRangeException(nameof(endSeconds), "Слишком большой интервал (максимум 5000 лет).");

            SolarSystem100Build build = SolarSystem100Builder.Build(data);
            StarSystem sys = build.BuildSystem();
            Func<OrbitingBody, double> selector = GravityStandEphemerisPlan.CreateSegmentSelector(data, build);
            BakeConfig config = settings.ToBakeConfig();
            config.Validate();

            De441PerturberSet perturberSet = null;
            if (settings.useDe441Perturbers)
            {
                string path = ResolvePerturberPath(perturberFilePath);
                perturberSet = De441PerturberSet.Load(path);
                sys.AttachDe441Perturbers(perturberSet);
            }

            string effectiveDescription = settings.Describe();
            if (perturberSet != null)
            {
                effectiveDescription += string.Format(
                    CultureInfo.InvariantCulture,
                    ", скрытых малых тел DE441={0}, ΣGM={1:E6} м³/с²",
                    perturberSet.Count, perturberSet.TotalGmM3S2);
            }

            Directory.CreateDirectory(outputDirectory);
            foreach (string file in Directory.GetFiles(outputDirectory))
            {
                string name = Path.GetFileName(file);
                if (name.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) || name == "manifest.txt" || name == "meta.json")
                {
                    File.Delete(file);
                }
            }

            var watch = System.Diagnostics.Stopwatch.StartNew();
            if (progress != null) progress(0d, "Старт выпечки: " + effectiveDescription);
            Dictionary<OrbitingBody, BakedEphemeris> files = EphemerisBaker.BakeToFiles(
                sys, outputDirectory, spanYears, config, selector,
                p => { if (progress != null) progress(p, "Интеграция " + (p * 100d).ToString("F1", CultureInfo.InvariantCulture) + "%"); },
                cancelled, compress: false);
            watch.Stop();

            long bytes = 0L;
            int segments = 0;
            int bodies = 0;
            foreach (KeyValuePair<OrbitingBody, BakedEphemeris> kv in files)
            {
                bodies++;
                segments += kv.Value.SegmentCount;
                if (!string.IsNullOrEmpty(kv.Value.FilePath) && File.Exists(kv.Value.FilePath))
                {
                    bytes += new FileInfo(kv.Value.FilePath).Length;
                }
            }

            var info = new GravityStandBakeInfo
            {
                startUtc = data.epochUtc,
                endUtc = clock.FormatIsoUtc(endSeconds),
                spanYears = spanYears,
                spanSeconds = spanYears * YearSeconds,
                bodyCount = bodies,
                segmentCount = segments,
                bytes = bytes,
                bakeSeconds = watch.Elapsed.TotalSeconds,
                createdAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                settingsDescription = effectiveDescription,
                degree = settings.degree,
                phasePerStep = settings.phasePerStep,
                maxStepSeconds = settings.maxStepSeconds,
                compress = false,
                quantBudgetMeters = settings.quantBudgetMeters,
                solar1Pn = settings.solar1Pn,
                useEih1Pn = settings.useEih1Pn,
                useUniformSteps = settings.useUniformSteps,
                useBodyOblateness = settings.useBodyOblateness,
                useDe441Perturbers = settings.useDe441Perturbers,
                perturberCount = perturberSet != null ? perturberSet.Count : 0,
                perturberTotalGmM3S2 = perturberSet != null ? perturberSet.TotalGmM3S2 : 0d,
                directory = outputDirectory
            };

            WriteMeta(outputDirectory, info);
            if (progress != null) progress(1d, "Готово");
            return info;
        }

        /// <summary>
        /// Writes the product's meta.json (the same fields TryReadMeta reads). Used by the
        /// bake and by the Gravity Stand's BE2 → BG3 compression window, which copies the
        /// metadata and sets compress/quantBudgetMeters to the compressed product.
        /// </summary>
        public static void WriteMeta(string directory, GravityStandBakeInfo info)
        {
            if (info == null) throw new ArgumentNullException(nameof(info));
            string meta = "{\n"
                + " \"startUtc\": \"" + (info.startUtc ?? string.Empty) + "\",\n"
                + " \"endUtc\": \"" + (info.endUtc ?? string.Empty) + "\",\n"
                + " \"spanYears\": " + info.spanYears.ToString("R", CultureInfo.InvariantCulture) + ",\n"
                + " \"spanSeconds\": " + info.spanSeconds.ToString("R", CultureInfo.InvariantCulture) + ",\n"
                + " \"bodyCount\": " + info.bodyCount + ",\n"
                + " \"segmentCount\": " + info.segmentCount + ",\n"
                + " \"bytes\": " + info.bytes + ",\n"
                + " \"bakeSeconds\": " + info.bakeSeconds.ToString("R", CultureInfo.InvariantCulture) + ",\n"
                + " \"createdAtUtc\": \"" + (info.createdAtUtc ?? string.Empty) + "\",\n"
                + " \"settingsDescription\": \"" + (info.settingsDescription ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"") + "\",\n"
                + " \"degree\": " + info.degree + ",\n"
                + " \"phasePerStep\": " + info.phasePerStep.ToString("R", CultureInfo.InvariantCulture) + ",\n"
                + " \"maxStepSeconds\": " + info.maxStepSeconds.ToString("R", CultureInfo.InvariantCulture) + ",\n"
                + " \"compress\": " + (info.compress ? "true" : "false") + ",\n"
                + " \"quantBudgetMeters\": " + info.quantBudgetMeters.ToString("R", CultureInfo.InvariantCulture) + ",\n"
                + " \"solar1Pn\": " + (info.solar1Pn ? "true" : "false") + ",\n"
                + " \"useEih1Pn\": " + (info.useEih1Pn ? "true" : "false") + ",\n"
                + " \"useUniformSteps\": " + (info.useUniformSteps ? "true" : "false") + ",\n"
                + " \"useBodyOblateness\": " + (info.useBodyOblateness ? "true" : "false") + ",\n"
                + " \"useDe441Perturbers\": " + (info.useDe441Perturbers ? "true" : "false") + ",\n"
                + " \"perturberCount\": " + info.perturberCount + ",\n"
                + " \"perturberTotalGmM3S2\": " + info.perturberTotalGmM3S2.ToString("R", CultureInfo.InvariantCulture) + "\n"
                + "}\n";
            File.WriteAllText(Path.Combine(directory, "meta.json"), meta, new UTF8Encoding(false));
        }

        public sealed class LoadedEphemeris
        {
            public SolarSystem100Build Build;
            public StarSystem System;
            public double SpanSeconds;
            public int BodyCount;
            public int SegmentCount;
            public long Bytes;
            public bool InMemory;
            public bool LoadedFromFiles;
            public string Directory;
        }

        public static LoadedEphemeris Load(
            SolarSystemDataset data,
            string directory,
            double spanSeconds,
            Action<string> log = null)
        {
            if (!Directory.Exists(directory))
            {
                throw new DirectoryNotFoundException("Каталог эфемерид не найден: " + directory);
            }

            string manifest = Path.Combine(directory, "manifest.txt");
            if (!File.Exists(manifest))
            {
                throw new FileNotFoundException("Нет manifest.txt в каталоге эфемерид: " + directory);
            }

            SolarSystem100Build build = SolarSystem100Builder.Build(data);
            StarSystem sys = build.BuildSystem();
            EphemerisBaker.AttachFiles(sys, directory);

            int segmentCount = 0;
            long bytes = 0L;
            int bodyCount = 0;
            for (int i = 1; i < sys.AllBodies.Count; i++)
            {
                OrbitingBody body = sys.AllBodies[i];
                if (body.Baked == null)
                {
                    continue;
                }

                bodyCount++;
                segmentCount += body.Baked.SegmentCount;
                if (body.Baked.FilePath != null && File.Exists(body.Baked.FilePath))
                {
                    bytes += new FileInfo(body.Baked.FilePath).Length;
                }
            }

            bool useMemory = segmentCount <= MemorySegmentCap;
            if (useMemory)
            {
                for (int i = 1; i < sys.AllBodies.Count; i++)
                {
                    OrbitingBody body = sys.AllBodies[i];
                    BakedEphemeris file = body.Baked;
                    if (file == null)
                    {
                        continue;
                    }

                    BakedEphemeris memory = file.LoadRangeToMemory(0d, file.EndSeconds, 1000000);
                    if (memory == null)
                    {
                        continue;
                    }

                    memory.T0Seconds = 0d;
                    memory.FilePath = null;
                    body.Baked = memory;
                    if (file.FilePath != null)
                    {
                        file.Dispose();
                    }
                }

                sys.InvalidatePositionCache();
            }

            if (log != null)
            {
                log("Эфемериды загружены: " + bodyCount + " тел, " + segmentCount + " сегментов, "
                    + (bytes / 1048576d).ToString("F2", CultureInfo.InvariantCulture) + " МБ"
                    + (useMemory ? " (в память)" : " (файлы, окно 4 сегмента)"));
            }

            return new LoadedEphemeris
            {
                Build = build,
                System = sys,
                SpanSeconds = spanSeconds,
                BodyCount = bodyCount,
                SegmentCount = segmentCount,
                Bytes = bytes,
                InMemory = useMemory,
                LoadedFromFiles = true,
                Directory = directory
            };
        }

        /// <summary>Reads a prior bake's meta.json if present (simple tolerant parser).</summary>
        public static GravityStandBakeInfo TryReadMeta(string directory)
        {
            string path = Path.Combine(directory, "meta.json");
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                string text = File.ReadAllText(path);
                var info = new GravityStandBakeInfo { directory = directory };
                info.startUtc = ReadJsonString(text, "startUtc");
                info.endUtc = ReadJsonString(text, "endUtc");
                info.createdAtUtc = ReadJsonString(text, "createdAtUtc");
                info.settingsDescription = ReadJsonString(text, "settingsDescription");
                info.spanYears = ReadJsonDouble(text, "spanYears");
                info.spanSeconds = ReadJsonDouble(text, "spanSeconds");
                info.bodyCount = (int)ReadJsonDouble(text, "bodyCount");
                info.segmentCount = (int)ReadJsonDouble(text, "segmentCount");
                info.bytes = (long)ReadJsonDouble(text, "bytes");
                info.bakeSeconds = ReadJsonDouble(text, "bakeSeconds");
                info.degree = (int)ReadJsonDouble(text, "degree");
                info.phasePerStep = ReadJsonDouble(text, "phasePerStep");
                info.maxStepSeconds = ReadJsonDouble(text, "maxStepSeconds");
                info.compress = text.Contains("\"compress\": true");
                info.quantBudgetMeters = ReadJsonDouble(text, "quantBudgetMeters");
                info.solar1Pn = text.Contains("\"solar1Pn\": true");
                info.useEih1Pn = text.Contains("\"useEih1Pn\": true");
                info.useUniformSteps = text.Contains("\"useUniformSteps\": true");
                info.useBodyOblateness = text.Contains("\"useBodyOblateness\": true");
                info.useDe441Perturbers = text.Contains("\"useDe441Perturbers\": true");
                info.perturberCount = (int)ReadJsonDouble(text, "perturberCount");
                info.perturberTotalGmM3S2 = ReadJsonDouble(text, "perturberTotalGmM3S2");
                return info;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Resolves perturbers_1970.bin: explicit path, env override, next to the executable
        /// (StreamingAssets/GravityStand), or walking up to the repository Assets folder.
        /// </summary>
        public static string ResolvePerturberPath(string explicitPath = null)
        {
            if (!string.IsNullOrEmpty(explicitPath))
            {
                if (File.Exists(explicitPath))
                {
                    return explicitPath;
                }

                throw new FileNotFoundException("Файл возмущающих тел DE441 не найден: " + explicitPath, explicitPath);
            }

            string env = Environment.GetEnvironmentVariable("GRAVITY_STAND_PERTURBERS");
            if (!string.IsNullOrEmpty(env) && File.Exists(env))
            {
                return env;
            }

            const string fileName = "perturbers_1970.bin";
            string[] direct =
            {
                Path.Combine(AppContext.BaseDirectory, "StreamingAssets", "GravityStand", fileName),
                Path.Combine(Directory.GetCurrentDirectory(), "Assets", "StreamingAssets", "GravityStand", fileName)
            };
            foreach (string p in direct)
            {
                if (File.Exists(p))
                {
                    return p;
                }
            }

            string[] starts = { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
            foreach (string start in starts)
            {
                DirectoryInfo dir = new DirectoryInfo(start);
                for (int i = 0; i < 10 && dir != null; i++)
                {
                    string candidate = Path.Combine(dir.FullName, "Assets", "StreamingAssets", "GravityStand", fileName);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }

                    dir = dir.Parent;
                }
            }

            throw new FileNotFoundException(
                "Не найден perturbers_1970.bin (ожидался рядом с exe в StreamingAssets\\GravityStand или в Assets\\StreamingAssets\\GravityStand). " +
                "Запустите Tools/GravityStand/fetch_asteroid_perturbers.py или задайте GRAVITY_STAND_PERTURBERS.");
        }

        private static string ReadJsonString(string text, string key)
        {
            string marker = "\"" + key + "\": \"";
            int i = text.IndexOf(marker, StringComparison.Ordinal);
            if (i < 0)
            {
                return string.Empty;
            }

            i += marker.Length;
            int end = text.IndexOf('"', i);
            return end < 0 ? string.Empty : text.Substring(i, end - i);
        }

        private static double ReadJsonDouble(string text, string key)
        {
            string marker = "\"" + key + "\": ";
            int i = text.IndexOf(marker, StringComparison.Ordinal);
            if (i < 0)
            {
                return 0d;
            }

            i += marker.Length;
            int end = text.IndexOfAny(new[] { ',', '\n', '\r' }, i);
            string s = end < 0 ? text.Substring(i) : text.Substring(i, end - i);
            double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v);
            return v;
        }

        /// <summary>Residuals of the loaded ephemeris against the JPL Horizons check states in the dataset.</summary>
        public static GravityStandVerificationSummary Verify(SolarSystemDataset data, StarSystem sys, double spanSeconds)
        {
            var summary = new GravityStandVerificationSummary();
            if (data == null || sys == null || data.bodies == null || data.bodies.Length == 0)
            {
                return summary;
            }

            int sunIdx = data.FindIndex("Sun");
            if (sunIdx < 0)
            {
                return summary;
            }

            var bodyByName = new Dictionary<string, OrbitingBody>(StringComparer.Ordinal);
            foreach (OrbitingBody b in sys.AllBodies)
            {
                bodyByName[b.Name] = b;
            }

            // Initial state check (t = 0): telemetry against the dataset epoch states.
            SolarBodyRecord sunRec = data.bodies[sunIdx];
            sys.EvaluateBodyState(bodyByName["Sun"], 0d, out Vector3d sunPos, out _);
            double maxInit = 0d;
            string worstInit = string.Empty;
            for (int i = 0; i < data.bodies.Length; i++)
            {
                SolarBodyRecord rec = data.bodies[i];
                if (i == sunIdx || !bodyByName.ContainsKey(rec.name))
                {
                    continue;
                }

                data.GetHeliocentricEpochState(i, out Vector3d targetPos, out _);
                sys.EvaluateBodyState(bodyByName[rec.name], 0d, out Vector3d p, out _);
                double error = (p - sunPos - targetPos).Magnitude;
                if (error > maxInit)
                {
                    maxInit = error;
                    worstInit = rec.name;
                }
            }

            summary.initialMaxBodyMeters = maxInit;
            summary.initialWorstBody = worstInit;
            if (sunRec.checks == null)
            {
                return summary;
            }

            int nEpochs = sunRec.checks.Length;
            for (int j = 0; j < nEpochs; j++)
            {
                SolarCheckState sunCheck = sunRec.checks[j];
                double t = (sunCheck.tdbJd - data.epochTdbJd) * 86400d;
                if (t < -1d || t > spanSeconds + 1d)
                {
                    continue;
                }

                string label = (data.checkEpochs != null && j < data.checkEpochs.Length && data.checkEpochs[j] != null)
                    ? data.checkEpochs[j].label
                    : string.Empty;
                string utc = (data.checkEpochs != null && j < data.checkEpochs.Length && data.checkEpochs[j] != null)
                    ? data.checkEpochs[j].utc
                    : string.Empty;
                sys.EvaluateBodyState(bodyByName["Sun"], t, out Vector3d spos, out _);
                double maxBody = 0d;
                string worst = string.Empty;
                var posCache = new Dictionary<string, Vector3d>(StringComparer.Ordinal);
                for (int i = 0; i < data.bodies.Length; i++)
                {
                    SolarBodyRecord rec = data.bodies[i];
                    if (i == sunIdx || !bodyByName.ContainsKey(rec.name) || rec.checks == null || j >= rec.checks.Length)
                    {
                        continue;
                    }

                    SolarCheckState chk = rec.checks[j];
                    sys.EvaluateBodyState(bodyByName[rec.name], t, out Vector3d p, out _);
                    posCache[rec.name] = p - spos;
                    double rx = chk.p[0] - sunCheck.p[0];
                    double ry = chk.p[1] - sunCheck.p[1];
                    double rz = chk.p[2] - sunCheck.p[2];
                    double dx = p.X - spos.X - rx;
                    double dy = p.Y - spos.Y - ry;
                    double dz = p.Z - spos.Z - rz;
                    double km = Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz)) / 1000d;
                    if (km > maxBody)
                    {
                        maxBody = km;
                        worst = rec.name;
                    }
                }

                var row = new GravityStandVerificationRow
                {
                    label = label,
                    utc = utc,
                    secondsFromEpoch = t,
                    maxBodyKm = maxBody,
                    worstBody = worst,
                    earthBaryKm = BarycentreError(data, j, "Earth", posCache, sunCheck),
                    jupiterBaryKm = BarycentreError(data, j, "Jupiter", posCache, sunCheck),
                    saturnBaryKm = BarycentreError(data, j, "Saturn", posCache, sunCheck),
                    uranusBaryKm = BarycentreError(data, j, "Uranus", posCache, sunCheck),
                    neptuneBaryKm = BarycentreError(data, j, "Neptune", posCache, sunCheck),
                    earthKm = BodyError(data, j, "Earth", posCache, sunCheck),
                    jupiterKm = BodyError(data, j, "Jupiter", posCache, sunCheck),
                    saturnKm = BodyError(data, j, "Saturn", posCache, sunCheck),
                    uranusKm = BodyError(data, j, "Uranus", posCache, sunCheck),
                    neptuneKm = BodyError(data, j, "Neptune", posCache, sunCheck)
                };
                summary.rows.Add(row);
                if (row.earthBaryKm > summary.worstBaryKm) { summary.worstBaryKm = row.earthBaryKm; summary.worstBaryEpoch = label; }
                if (row.jupiterBaryKm > summary.worstBaryKm) { summary.worstBaryKm = row.jupiterBaryKm; summary.worstBaryEpoch = label; }
                if (row.saturnBaryKm > summary.worstBaryKm) { summary.worstBaryKm = row.saturnBaryKm; summary.worstBaryEpoch = label; }
                if (row.uranusBaryKm > summary.worstBaryKm) { summary.worstBaryKm = row.uranusBaryKm; summary.worstBaryEpoch = label; }
                if (row.neptuneBaryKm > summary.worstBaryKm) { summary.worstBaryKm = row.neptuneBaryKm; summary.worstBaryEpoch = label; }
            }

            return summary;
        }

        private static double BodyError(
            SolarSystemDataset data, int epochIndex, string bodyName,
            Dictionary<string, Vector3d> posCache, SolarCheckState sunCheck)
        {
            int idx = data.FindIndex(bodyName);
            if (idx < 0 || !posCache.TryGetValue(bodyName, out Vector3d ours))
            {
                return double.NaN;
            }

            SolarBodyRecord rec = data.bodies[idx];
            if (rec.checks == null || epochIndex >= rec.checks.Length)
            {
                return double.NaN;
            }

            SolarCheckState chk = rec.checks[epochIndex];
            double dx = ours.X - (chk.p[0] - sunCheck.p[0]);
            double dy = ours.Y - (chk.p[1] - sunCheck.p[1]);
            double dz = ours.Z - (chk.p[2] - sunCheck.p[2]);
            return Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz)) / 1000d;
        }

        private static double BarycentreError(
            SolarSystemDataset data, int epochIndex, string planetName,
            Dictionary<string, Vector3d> posCache, SolarCheckState sunCheck)
        {
            int pidx = data.FindIndex(planetName);
            if (pidx < 0)
            {
                return double.NaN;
            }

            double weightSum = 0d;
            double px = 0d, py = 0d, pz = 0d;
            double hx = 0d, hy = 0d, hz = 0d;
            for (int i = 0; i < data.bodies.Length; i++)
            {
                SolarBodyRecord rec = data.bodies[i];
                if (rec.parentIndex != pidx)
                {
                    continue;
                }

                if (!posCache.TryGetValue(rec.name, out Vector3d ours) || rec.checks == null || epochIndex >= rec.checks.Length)
                {
                    continue;
                }

                double w = rec.gmM3S2;
                SolarCheckState chk = rec.checks[epochIndex];
                px += w * ours.X; py += w * ours.Y; pz += w * ours.Z;
                hx += w * (chk.p[0] - sunCheck.p[0]);
                hy += w * (chk.p[1] - sunCheck.p[1]);
                hz += w * (chk.p[2] - sunCheck.p[2]);
                weightSum += w;
            }

            SolarBodyRecord prec = data.bodies[pidx];
            if (!posCache.TryGetValue(planetName, out Vector3d ppos) || prec.checks == null || epochIndex >= prec.checks.Length)
            {
                return double.NaN;
            }

            double pw = prec.gmM3S2;
            SolarCheckState pchk = prec.checks[epochIndex];
            px += pw * ppos.X; py += pw * ppos.Y; pz += pw * ppos.Z;
            hx += pw * (pchk.p[0] - sunCheck.p[0]);
            hy += pw * (pchk.p[1] - sunCheck.p[1]);
            hz += pw * (pchk.p[2] - sunCheck.p[2]);
            weightSum += pw;
            if (!(weightSum > 0d))
            {
                return double.NaN;
            }

            px /= weightSum; py /= weightSum; pz /= weightSum;
            hx /= weightSum; hy /= weightSum; hz /= weightSum;
            double dx = px - hx, dy = py - hy, dz = pz - hz;
            return Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz)) / 1000d;
        }
    }
}
