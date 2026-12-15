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
        public float ShelfArc;
        public float ShelfDepth;
        public float ShelfAngle;
        public float FloorHole;
        public float FloorAngle;
        /// <summary>M-10 ladder: what it stands on (0 skin, 1 ring bore, 2 deck-hole rim). Old files: 0.</summary>
        public int LadderMode;

        /// <summary>M-12 television: 0 — ship data screen, 1 — navigation screen. Old files: 0.</summary>
        public int TvMode;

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
        /// <summary>Launch history snapshot (read-only, named by the launch time).</summary>
        public bool LaunchSnapshot;
        /// <summary>Draft signature of the design that was flown; a repeat launch is not saved twice.</summary>
        public int DraftHash;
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
        /// <summary>Rolling launch history: the last 100 flown designs, one file each.</summary>
        public const int MaxSnapshots = 100;
        private const int MaxFiles = 512;

        public static string Folder
        {
            get { return Path.Combine(Application.persistentDataPath, FolderName); }
        }

        /// <summary>Launch snapshots live beside the library, not in it: they never mix with saves.</summary>
        public static string SnapshotFolder
        {
            get { return Path.Combine(Folder, "Autosaves"); }
        }

        public static string PathFor(string id)
        {
            return Path.Combine(Folder, id + ".json");
        }

        public static string SnapshotPathFor(string id)
        {
            return Path.Combine(SnapshotFolder, id + ".json");
        }

        /// <summary>Card name of a launch snapshot: the moment it was flown.</summary>
        public static string SnapshotName(DateTime local)
        {
            return local.ToString("dd.MM.yyyy HH:mm:ss");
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
            return Write(bp, Folder);
        }

        /// <summary>
        /// Write one launch snapshot into the history folder and drop the oldest
        /// files beyond <see cref="MaxSnapshots"/>.
        /// </summary>
        public static bool SaveSnapshot(ShipBlueprint bp)
        {
            if (!Write(bp, SnapshotFolder))
            {
                return false;
            }

            PruneSnapshots(MaxSnapshots);
            return true;
        }

        /// <summary>Launch history, newest first (at most <see cref="MaxSnapshots"/>).</summary>
        public static List<ShipBlueprint> LoadSnapshots()
        {
            var list = new List<ShipBlueprint>();
            try
            {
                Directory.CreateDirectory(SnapshotFolder);
                string[] files = Directory.GetFiles(SnapshotFolder, "*.json");
                for (int i = 0; i < files.Length; i++)
                {
                    ShipBlueprint bp = TryRead(files[i]);
                    if (bp != null && bp.PartCount > 0)
                    {
                        list.Add(bp);
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Blueprints] не удалось прочитать автосохранения: " + e.Message);
            }

            list.Sort((a, b) => b.SavedUtcTicks.CompareTo(a.SavedUtcTicks));
            return list;
        }

        /// <summary>
        /// True when the newest launch snapshot already shows this exact design: pressing
        /// physics again without touching the rocket must not add a duplicate card.
        /// Reads only the newest file — a launch must not walk the whole history.
        /// </summary>
        public static bool HasSnapshot(int draftHash)
        {
            try
            {
                Directory.CreateDirectory(SnapshotFolder);
                string[] files = Directory.GetFiles(SnapshotFolder, "*.json");
                string newest = null;
                DateTime newestTime = DateTime.MinValue;
                for (int i = 0; i < files.Length; i++)
                {
                    DateTime time = File.GetLastWriteTimeUtc(files[i]);
                    if (newest == null || time > newestTime)
                    {
                        newest = files[i];
                        newestTime = time;
                    }
                }

                if (newest == null)
                {
                    return false;
                }

                ShipBlueprint bp = TryRead(newest);
                return bp != null && bp.DraftHash == draftHash;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Blueprints] не удалось проверить историю запусков: " + e.Message);
                return false;
            }
        }

        private static void PruneSnapshots(int keep)
        {
            try
            {
                string[] files = Directory.GetFiles(SnapshotFolder, "*.json");
                if (files.Length <= keep)
                {
                    return;
                }

                Array.Sort(files, (a, b) => File.GetLastWriteTimeUtc(a).CompareTo(File.GetLastWriteTimeUtc(b)));
                int remove = files.Length - keep;
                for (int i = 0; i < remove; i++)
                {
                    File.Delete(files[i]);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Blueprints] не удалось почистить историю запусков: " + e.Message);
            }
        }

        private static bool Write(ShipBlueprint bp, string folder)
        {
            if (bp == null || string.IsNullOrEmpty(bp.Id))
            {
                return false;
            }

            try
            {
                Directory.CreateDirectory(folder);
                bp.Version = ShipBlueprint.CurrentVersion;
                bp.SavedUtcTicks = DateTime.UtcNow.Ticks;
                string json = JsonUtility.ToJson(bp, true);
                string path = Path.Combine(folder, bp.Id + ".json");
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

                string snapshot = SnapshotPathFor(id);
                if (File.Exists(snapshot))
                {
                    File.Delete(snapshot);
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
