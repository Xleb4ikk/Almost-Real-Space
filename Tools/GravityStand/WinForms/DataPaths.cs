using System;
using System.IO;

namespace GravityStand.Win
{
    /// <summary>Locates the dataset / prebaked ephemerides next to the exe or in the repo checkout.</summary>
    internal static class DataPaths
    {
        public const string DefaultEndLabel = "01.01.1990 00:00:00";
        public const string DefaultEndIso = "1990-01-01T00:00:00Z";
        public const string PrebakedFolderName = "1970-01-01_1990-01-01_000000";

        private static string cachedRoot;

        public static string FindStreamingGravityStand()
        {
            if (cachedRoot != null)
            {
                return cachedRoot;
            }

            // 1) Copied next to the executable (StreamingAssets/GravityStand/...)
            string exeDir = AppContext.BaseDirectory;
            string local = Path.Combine(exeDir, "StreamingAssets", "GravityStand");
            if (File.Exists(Path.Combine(local, "solar100_1970.json")))
            {
                cachedRoot = local;
                return cachedRoot;
            }

            // 2) Walk up from the executable and from the current directory to the repo root.
            string[] starts = { exeDir, Directory.GetCurrentDirectory() };
            foreach (string start in starts)
            {
                DirectoryInfo dir = new DirectoryInfo(start);
                for (int i = 0; i < 10 && dir != null; i++)
                {
                    string candidate = Path.Combine(dir.FullName, "Assets", "StreamingAssets", "GravityStand");
                    if (File.Exists(Path.Combine(candidate, "solar100_1970.json")))
                    {
                        cachedRoot = candidate;
                        return cachedRoot;
                    }

                    dir = dir.Parent;
                }
            }

            throw new FileNotFoundException(
                "Не найден Assets/StreamingAssets/GravityStand/solar100_1970.json ни рядом с exe, ни вверх по дереву от " + exeDir);
        }

        public static string DatasetPath => Path.Combine(FindStreamingGravityStand(), "solar100_1970.json");

        public static string NasaReferencePath => Path.Combine(FindStreamingGravityStand(), "nasa_reference.bin");

        public static string PerturberPath => Path.Combine(FindStreamingGravityStand(), "perturbers_1970.bin");

        public static string VoyagerMissionPath => Path.Combine(FindStreamingGravityStand(), "voyager2_mission.json");

        public static string VoyagerTrajectoryPath => Path.Combine(FindStreamingGravityStand(), "voyager2_trajectory.bin");

        public static string VoyagerTrajectoryMetaPath => Path.Combine(FindStreamingGravityStand(), "voyager2_trajectory_meta.json");

        public static string VoyagerParkingOrbitPath => Path.Combine(FindStreamingGravityStand(), "voyager2_parking_orbit.bin");

        public static string VoyagerParkingOrbitMetaPath => Path.Combine(FindStreamingGravityStand(), "voyager2_parking_orbit_meta.json");

        public static string PrebakedDirectory => Path.Combine(FindStreamingGravityStand(), "Ephemerides", PrebakedFolderName);

        public static string CacheRoot
        {
            get
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(local))
                {
                    local = AppContext.BaseDirectory;
                }

                return Path.Combine(local, "GravityStand", "Ephemerides");
            }
        }

        public static string LogDirectory
        {
            get
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(local))
                {
                    local = AppContext.BaseDirectory;
                }

                return Path.Combine(local, "GravityStand", "Logs");
            }
        }

        /// <summary>Persistent per-planet minimum flyby altitudes set in the stand's planner tab.</summary>
        public static string MinFlybySettingsPath
        {
            get
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(local))
                {
                    local = AppContext.BaseDirectory;
                }

                return Path.Combine(local, "GravityStand", "planner_min_flyby.txt");
            }
        }
    }
}
