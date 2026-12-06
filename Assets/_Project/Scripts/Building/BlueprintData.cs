using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// One part of a saved blueprint. Flat public fields because JsonUtility is
    /// the serializer (no readonly structs, no properties). Metrics are the frozen
    /// ones the builder stores on a placed part: loading must reproduce the rocket
    /// exactly, not recompute it with today's defaults.
    /// </summary>
    [Serializable]
    public sealed class BlueprintPart
    {
        public int Kind;
        public int Form;
        public float SizeA;
        public float SizeB;
        public float SizeTop;

        public float Radius;
        public float TopRadius;
        public float Height;
        public float Center;
        public float Bottom;
        public float Top;
        public double MassKg;
        public double JointStrengthN;
        public double BreakTorqueNm;
        public double DryMassKg;
        public double PropellantMassKg;
        public double VolumeM3;
        public string LoadId;

        public float Px;
        public float Py;
        public float Pz;
        public float Qx;
        public float Qy;
        public float Qz;
        public float Qw;
        public float PhysX;
        public float PhysY;
        public float PhysZ;

        public int Parent = -1;
        public bool ParentOnTop;
        public bool Radial;
        public int Group;
        public bool Sealed;
        public float WindowShare;
        public bool TopOccupied;
        public bool BottomOccupied;
        public string EngineId;

        public bool HasFairing;
        public int FairingPetals;
        public int FairingEnd;
        public BlueprintRing[] FairingRings;
    }

    /// <summary>One profile ring of a fairing shell (radius, height above the plate, m).</summary>
    [Serializable]
    public sealed class BlueprintRing
    {
        public float Radius;
        public float Y;
    }

    /// <summary>
    /// A saved rocket. The id is a GUID and names the file; the name is what the
    /// player typed and may repeat. Stats are derived from the parts, so a card is
    /// cheap to describe without instantiating the ship.
    /// </summary>
    [Serializable]
    public sealed class ShipBlueprint
    {
        public const int CurrentVersion = 1;

        public int Version = CurrentVersion;
        public string Id;
        public string Name;
        /// <summary>Папка в меню чертежей; пусто = «КОРЕНЬ».</summary>
        public string Folder;
        public long CreatedUtcTicks;
        public long SavedUtcTicks;
        public BlueprintPart[] Parts = Array.Empty<BlueprintPart>();

        public int PartCount
        {
            get { return Parts != null ? Parts.Length : 0; }
        }

        public double MassKg
        {
            get
            {
                double mass = 0d;
                if (Parts != null)
                {
                    for (int i = 0; i < Parts.Length; i++)
                    {
                        if (Parts[i] != null)
                        {
                            mass += Parts[i].MassKg;
                        }
                    }
                }

                return mass;
            }
        }

        /// <summary>Overall height of the assembly, m (top of the highest part minus bottom of the lowest).</summary>
        public float HeightM
        {
            get
            {
                if (Parts == null || Parts.Length == 0)
                {
                    return 0f;
                }

                float low = float.MaxValue;
                float high = float.MinValue;
                for (int i = 0; i < Parts.Length; i++)
                {
                    BlueprintPart p = Parts[i];
                    if (p == null)
                    {
                        continue;
                    }

                    low = Mathf.Min(low, p.Py + p.Bottom);
                    high = Mathf.Max(high, p.Py + p.Top);

                    // The fairing shell is a separate profile above the plate top;
                    // without its rings the card would frame a tall fairing as if it
                    // were a flat plate.
                    if (p.HasFairing && p.FairingRings != null)
                    {
                        for (int r = 0; r < p.FairingRings.Length; r++)
                        {
                            BlueprintRing ring = p.FairingRings[r];
                            if (ring != null)
                            {
                                high = Mathf.Max(high, p.Py + p.Top + ring.Y);
                            }
                        }
                    }
                }

                return high > low ? high - low : 0f;
            }
        }

        public string DisplayName
        {
            get { return string.IsNullOrWhiteSpace(Name) ? "Без имени" : Name; }
        }
    }

    /// <summary>
    /// On-disk blueprint library: one JSON file per rocket under
    /// persistentDataPath/Blueprints, plus the rolling autosave file. All reads are
    /// defensive — a hand-edited or half-written file must not break the window.
    /// Writes go through a temporary file so a crash cannot truncate the only copy.
    /// </summary>
    public static class BlueprintStore
    {
        public const string AutoSaveId = "_autosave";
        public const string FolderName = "Blueprints";
        private const int MaxFiles = 512;

        public static string Folder
        {
            get { return Path.Combine(Application.persistentDataPath, FolderName); }
        }

        public static string PathFor(string id)
        {
            return Path.Combine(Folder, id + ".json");
        }

        /// <summary>
        /// All playable blueprints, newest first, plus the autosave (or null).
        /// Invalid names, versions and empty drafts are skipped silently.
        /// </summary>
        public static List<ShipBlueprint> LoadAll(out ShipBlueprint autosave)
        {
            autosave = null;
            var list = new List<ShipBlueprint>();
            try
            {
                Directory.CreateDirectory(Folder);
                string[] files = Directory.GetFiles(Folder, "*.json");
                int count = Mathf.Min(files.Length, MaxFiles);
                for (int i = 0; i < count; i++)
                {
                    ShipBlueprint bp = TryRead(files[i]);
                    if (bp == null || bp.PartCount == 0)
                    {
                        continue;
                    }

                    if (bp.Id == AutoSaveId)
                    {
                        autosave = bp;
                    }
                    else
                    {
                        list.Add(bp);
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Blueprints] не удалось прочитать библиотеку: " + e.Message);
            }

            list.Sort((a, b) => b.SavedUtcTicks.CompareTo(a.SavedUtcTicks));
            return list;
        }

        public static bool Save(ShipBlueprint bp)
        {
            if (bp == null || string.IsNullOrEmpty(bp.Id))
            {
                return false;
            }

            try
            {
                Directory.CreateDirectory(Folder);
                bp.Version = ShipBlueprint.CurrentVersion;
                bp.SavedUtcTicks = DateTime.UtcNow.Ticks;
                string json = JsonUtility.ToJson(bp, true);
                string path = PathFor(bp.Id);
                string temp = path + ".tmp";
                File.WriteAllText(temp, json);
                try
                {
                    if (File.Exists(path))
                    {
                        File.Replace(temp, path, null);
                    }
                    else
                    {
                        File.Move(temp, path);
                    }
                }
                catch (IOException)
                {
                    // Some file systems do not implement Replace; a copy is still
                    // atomic enough for a single small JSON written on the main thread.
                    File.Copy(temp, path, true);
                    File.Delete(temp);
                }

                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Blueprints] не удалось сохранить «" + bp.Name + "»: " + e.Message);
                return false;
            }
        }

        public static bool Delete(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }

            try
            {
                string path = PathFor(id);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Blueprints] не удалось удалить чертёж: " + e.Message);
                return false;
            }
        }

        private static ShipBlueprint TryRead(string path)
        {
            try
            {
                string json = File.ReadAllText(path);
                ShipBlueprint bp = JsonUtility.FromJson<ShipBlueprint>(json);
                if (bp == null)
                {
                    return null;
                }

                if (string.IsNullOrEmpty(bp.Id))
                {
                    bp.Id = Path.GetFileNameWithoutExtension(path);
                }

                // Only our own format and plausible files: the preview rig and the
                // builder both trust the values, so a broken file is rejected here.
                if (bp.Version != ShipBlueprint.CurrentVersion || bp.Parts == null)
                {
                    return null;
                }

                if (bp.Id != AutoSaveId && !IsSafeId(bp.Id))
                {
                    return null;
                }

                if (string.IsNullOrWhiteSpace(bp.Name))
                {
                    bp.Name = "Ракета";
                }

                return bp.Parts.Length <= SpacecraftBuilder.MaxBlueprintParts ? bp : null;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Blueprints] файл «" + Path.GetFileName(path) + "» пропущен: " + e.Message);
                return null;
            }
        }

        /// <summary>An id becomes a file name: only [a-f0-9] and the autosave marker.</summary>
        private static bool IsSafeId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 40)
            {
                return false;
            }

            for (int i = 0; i < id.Length; i++)
            {
                char c = id[i];
                bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!ok)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
