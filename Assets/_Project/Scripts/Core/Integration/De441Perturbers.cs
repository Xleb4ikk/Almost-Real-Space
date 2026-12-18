using System;
using System.IO;
using System.Text;

namespace Galilego.Core
{
    /// <summary>
    /// Hidden DE441 small-body perturbation layer (343 main-belt asteroids + 30 KBOs +
    /// 36 KBO-ring masses in the JPL validation dossier; duplicates already present
    /// among the 100 main bodies are excluded when the file is built).
    ///
    /// Pure data, no UnityEngine dependency. File format GSPERT01 (little-endian):
    /// magic "GSPERT01" | int32 version=1 | int32 count | double epochTdbJd |
    /// double totalGmM3S2 | per body: char name[24], double gmM3S2, double p[3],
    /// double v[3] (barycentric ecliptic J2000, m, m/s). Produced by
    /// Tools/GravityStand/fetch_asteroid_perturbers.py.
    /// </summary>
    public sealed class De441PerturberSet
    {
        public const string Magic = "GSPERT01";
        public const int Version = 1;
        public const int NameBytes = 24;
        public const int BytesPerBody = NameBytes + 8 + 24 + 24;

        public int Count;
        public double EpochTdbJd;
        public double TotalGmM3S2;
        public string[] Names;
        /// <summary>GM (m^3/s^2) of each perturber, length Count.</summary>
        public double[] GmM3S2;
        /// <summary>Barycentric positions, 3·Count doubles (x,y,z per body).</summary>
        public double[] Positions;
        /// <summary>Barycentric velocities, 3·Count doubles (vx,vy,vz per body).</summary>
        public double[] Velocities;
        /// <summary>True for the remaining SB441-N16 asteroids (the 16 most massive main-belt perturbers used by Horizons small-body solutions).</summary>
        public bool[] IsSb441N16;

        public static readonly int[] Sb441N16AsteroidNumbers =
        {
            1, 2, 3, 4, 7, 10, 15, 16, 31, 52, 65, 87, 88, 107, 511, 704
        };

        public static bool IsSb441N16AsteroidName(string name)
        {
            if (string.IsNullOrEmpty(name) || !name.StartsWith("Ast", StringComparison.Ordinal))
            {
                return false;
            }

            int number;
            if (!int.TryParse(name.Substring(3), System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out number))
            {
                return false;
            }

            for (int i = 0; i < Sb441N16AsteroidNumbers.Length; i++)
            {
                if (Sb441N16AsteroidNumbers[i] == number)
                {
                    return true;
                }
            }

            return false;
        }

        public static De441PerturberSet Load(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new ArgumentException("Путь к файлу возмущающих тел не задан.", nameof(path));
            }

            if (!File.Exists(path))
            {
                throw new FileNotFoundException("Файл возмущающих тел DE441 не найден: " + path, path);
            }

            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var br = new BinaryReader(fs, Encoding.ASCII))
            {
                byte[] magic = br.ReadBytes(8);
                if (magic.Length != 8 || Encoding.ASCII.GetString(magic) != Magic)
                {
                    throw new InvalidDataException("Неверный формат файла возмущающих тел DE441: ожидался magic " + Magic);
                }

                int version = br.ReadInt32();
                if (version != Version)
                {
                    throw new InvalidDataException("Неподдерживаемая версия файла возмущающих тел DE441: " + version);
                }

                int count = br.ReadInt32();
                if (count <= 0 || count > 100000)
                {
                    throw new InvalidDataException("Некорректное число возмущающих тел: " + count);
                }

                double epochTdbJd = br.ReadDouble();
                double totalGm = br.ReadDouble();
                long expected = 8L + 4L + 4L + 8L + 8L + ((long)count * BytesPerBody);
                if (fs.Length != expected)
                {
                    throw new InvalidDataException(
                        "Размер файла возмущающих тел не совпадает с заголовком: " + fs.Length + " != " + expected);
                }

                var set = new De441PerturberSet
                {
                    Count = count,
                    EpochTdbJd = epochTdbJd,
                    TotalGmM3S2 = totalGm,
                    Names = new string[count],
                    GmM3S2 = new double[count],
                    Positions = new double[3 * count],
                    Velocities = new double[3 * count],
                    IsSb441N16 = new bool[count]
                };

                for (int i = 0; i < count; i++)
                {
                    byte[] raw = br.ReadBytes(NameBytes);
                    int len = 0;
                    while (len < raw.Length && raw[len] != 0)
                    {
                        len++;
                    }

                    set.Names[i] = Encoding.ASCII.GetString(raw, 0, len);
                    set.IsSb441N16[i] = IsSb441N16AsteroidName(set.Names[i]);
                    double gm = br.ReadDouble();
                    if (!(gm > 0d) || !double.IsFinite(gm))
                    {
                        throw new InvalidDataException("Тело #" + i + " (" + set.Names[i] + "): некорректная GM " + gm);
                    }

                    set.GmM3S2[i] = gm;
                    for (int k = 0; k < 3; k++)
                    {
                        double x = br.ReadDouble();
                        if (!double.IsFinite(x))
                        {
                            throw new InvalidDataException("Тело #" + i + ": некорректная позиция.");
                        }

                        set.Positions[3 * i + k] = x;
                    }

                    for (int k = 0; k < 3; k++)
                    {
                        double x = br.ReadDouble();
                        if (!double.IsFinite(x))
                        {
                            throw new InvalidDataException("Тело #" + i + ": некорректная скорость.");
                        }

                        set.Velocities[3 * i + k] = x;
                    }
                }

                return set;
            }
        }

        public static bool TryLoad(string path, out De441PerturberSet set)
        {
            try
            {
                set = Load(path);
                return true;
            }
            catch
            {
                set = null;
                return false;
            }
        }
    }
}
