using System;
using System.IO;
using System.Threading.Tasks;
using Galilego.Universe;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Galilego.Universe.EditorTools
{
    /// <summary>
    /// Bakes the BODY-FIXED surface normal of any heightfield body, not just the
    /// cratered Moon. The mesh LOD keeps an on-screen quad at ~5 px by design, so
    /// at orbital distance a mountain range is a handful of smooth quads; the
    /// per-fragment macro normal is what carries the relief between that quad and
    /// the albedo map. Terra and Metus had no macro normal at all — their far
    /// discs were flat colour discs and their mountains melted with altitude.
    ///
    /// The source is the production height function
    /// (<see cref="TerrainNoise.SampleHeight"/> × AmplitudeMeters), the same one
    /// the Burst tile job and physics read, so the map cannot drift from the mesh.
    ///
    /// Output: one RGBA PNG per body, xyz = n*0.5+0.5 in ASTRO body axes (Z = pole),
    /// exactly the frame <c>PlanetSurface.shader</c> and <c>BodyFarDisc.shader</c>
    /// expect. The map is assigned to <see cref="TerrainProfile.MacroNormal"/> and
    /// to the body's <see cref="BodyFarDiscView.NormalMap"/>.
    ///
    /// Menu: Tools/Galilego/Terrain/Bake macro normals.
    /// </summary>
    public static class TerrainMacroNormalBaker
    {
        internal const string Folder = "Assets/_Project/Profiles/Terrain";
        internal const int Width = 2048;
        internal const int Height = 1024;
        internal const int BakeVersion = 1;

        [MenuItem("Tools/Galilego/Terrain/Bake macro normals", priority = 22)]
        private static void BakeAll()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("Terrain macro normals",
                    "Остановите Play: бейк пишет ассеты, а в Play они не сохранятся.", "OK");
                return;
            }

            BodyAuthoring[] bodies = UnityEngine.Object.FindObjectsByType<BodyAuthoring>(
                FindObjectsInactive.Include);
            int baked = 0;
            try
            {
                for (int i = 0; i < bodies.Length; i++)
                {
                    BodyAuthoring body = bodies[i];
                    TerrainProfileAsset asset = body.TerrainPreset;
                    if (asset == null || asset.Profile == null)
                    {
                        continue;
                    }

                    // The Moon has its own baker: it also writes albedo + horizon and
                    // owns MacroBakeHash. Do not overwrite that set with a normal-only bake.
                    if (asset.Profile.Lunar != null && asset.Profile.Lunar.Enabled)
                    {
                        continue;
                    }

                    if (EditorUtility.DisplayCancelableProgressBar("Terrain macro normals",
                            body.name + ": " + Width + "x" + Height, i / (float)bodies.Length))
                    {
                        break;
                    }

                    BakeOne(body, asset);
                    baked++;
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            AssetDatabase.SaveAssets();
            Debug.Log("[TerrainMacroNormalBaker] готово, тел: " + baked);
        }

        /// <summary>Bake one body synchronously. Main thread only (writes assets).</summary>
        public static void BakeOne(BodyAuthoring body, TerrainProfileAsset asset)
        {
            if (body == null || asset == null || asset.Profile == null)
            {
                return;
            }

            TerrainProfile profile = asset.Profile;
            HeightfieldTerrain terrain = HeightfieldTerrain.FromProfile(profile, body.TerrainSeed);
            TerrainNoiseParams parameters = TerrainNoiseParams.FromTerrain(terrain);
            parameters.Mods = default;
            parameters.DecorExclusions = default;

            double radius = Math.Max(1000d, body.Radius);
            double amplitude = Math.Max(1d, terrain.AmplitudeMeters);
            double seaLevel = terrain.SeaLevelMeters > -1e29 ? terrain.SeaLevelMeters : double.NegativeInfinity;
            long hash = ComputeHash(profile, body.TerrainSeed);

            Color32[] pixels = Compute(parameters, amplitude, radius, seaLevel,
                out double minH, out double maxH);

            // Colour map from the SAME height/palette path the far disc uses. It is the
            // absolute albedo (ocean/coast/rock/snow), not the biome mask: from altitude
            // the 25 m photo tiles are already sub-pixel and the vertex mask is a
            // patchwork, so this is the surface colour the planet should show.
            //
            // Mars-like bodies are the exception: their geology is read through the
            // strata/bed colour mask, which the generic palette map does not carry.
            // Keep the palette there and bake only the normal.
            bool bakeColor = profile.Martian.Enabled == 0
                || profile.Martian.StrataColorStrength <= 0d;
            Color32[] colorPixels = null;
            if (bakeColor)
            {
                TerrainMacroAlbedo.Input colorInput = TerrainMacroAlbedo.Capture(
                    terrain, radius, Width, Height);
                colorPixels = TerrainMacroAlbedo.Build(colorInput);
            }

            EnsureFolder(Folder);
            string safe = Sanitize(string.IsNullOrEmpty(asset.name) ? body.name : asset.name);
            string path = Folder + "/" + safe + "_macro_normal.png";
            string colorPath = Folder + "/" + safe + "_macro_albedo.png";
            WritePng(path, pixels);
            if (bakeColor)
            {
                WritePng(colorPath, colorPixels, sRGB: true);
            }

            Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Texture2D colorTexture = bakeColor
                ? AssetDatabase.LoadAssetAtPath<Texture2D>(colorPath)
                : null;
            profile.MacroNormal = texture;
            profile.MacroNormalStrength = 1f;
            profile.MacroAlbedo = colorTexture;
            profile.MacroAlbedoIsColor = colorTexture != null;
            profile.MacroAlbedoStrength = 1f;
            profile.MacroBakeHash = hash;
            EditorUtility.SetDirty(asset);

            BodyFarDiscView disc = body.GetComponent<BodyFarDiscView>();
            if (disc != null)
            {
                disc.NormalMap = texture;
                disc.NormalStrength = 1f;
                disc.SurfaceMap = colorTexture;
                disc.SurfaceMapIsColor = colorTexture != null;
                disc.SurfaceMapStrength = 1f;
                disc.BakeTerrainAlbedo = colorTexture == null;
                EditorUtility.SetDirty(disc);
                EditorSceneManager.MarkSceneDirty(body.gameObject.scene);
            }

            Debug.Log("[TerrainMacroNormalBaker] " + body.name + ": " + path
                + (bakeColor ? ", " + colorPath : " (palette colour kept: strata)")
                + " (" + Width + "x" + Height + ", h " + minH.ToString("F0")
                + "…" + maxH.ToString("F0") + " m)");
        }

        /// <summary>
        /// Height grid → body-fixed surface normal. PURE: arrays and math only, safe on
        /// worker threads. The gradient is taken on the sphere, not in texel units:
        /// dr/dlon and dr/dlat include the (R+h) tangential term, so the normal is the
        /// real surface normal of the heightfield at this texel, not a slope exaggeration.
        /// </summary>
        internal static Color32[] Compute(TerrainNoiseParams parameters, double amplitude,
            double radius, double seaLevel, out double minHeight, out double maxHeight)
        {
            bool hasSea = seaLevel > -1e29;
            int width = Width;
            int height = Height;
            var heights = new double[width * height];

            int threads = Math.Max(1, Math.Min(Environment.ProcessorCount - 1, 8));
            var options = new ParallelOptions { MaxDegreeOfParallelism = threads };
            Parallel.For(0, height, options, y =>
            {
                double lat = (((y + 0.5d) / height) - 0.5d) * Math.PI;
                double cl = Math.Cos(lat);
                double sl = Math.Sin(lat);
                for (int x = 0; x < width; x++)
                {
                    double lon = ((((x + 0.5d) / width) * 2d) - 1d) * Math.PI;
                    var dir = new double3(cl * Math.Cos(lon), cl * Math.Sin(lon), sl);
                    double meters;
                    try
                    {
                        meters = TerrainNoise.SampleHeight(parameters, dir) * amplitude;
                    }
                    catch (Exception)
                    {
                        meters = 0d;
                    }

                    // The sea surface is flat: a macro normal over the ocean must not
                    // expose the hidden seabed to the shading (the water is a separate
                    // mesh, and from orbit the body must read as water, not as a canyon).
                    if (hasSea && meters < seaLevel)
                    {
                        meters = seaLevel;
                    }

                    heights[(y * width) + x] = meters;
                }
            });

            double lo = double.MaxValue;
            double hi = double.MinValue;
            for (int i = 0; i < heights.Length; i++)
            {
                if (heights[i] < lo) lo = heights[i];
                if (heights[i] > hi) hi = heights[i];
            }

            minHeight = lo;
            maxHeight = hi;

            var normalPixels = new Color32[width * height];
            double dLon = (2d * Math.PI) / width;
            double dLat = Math.PI / height;

            Parallel.For(0, height, options, y =>
            {
                double lat = (((y + 0.5d) / height) - 0.5d) * Math.PI;
                double cl = Math.Cos(lat);
                double sl = Math.Sin(lat);
                int yu = Math.Max(0, y - 1);
                int yd = Math.Min(height - 1, y + 1);
                for (int x = 0; x < width; x++)
                {
                    int i = (y * width) + x;
                    int xl = (x + width - 1) % width;
                    int xr = (x + 1) % width;
                    double lon = ((((x + 0.5d) / width) * 2d) - 1d) * Math.PI;

                    double hLon = (heights[(y * width) + xr] - heights[(y * width) + xl]) / (2d * dLon);
                    double hLat = (heights[(yd * width) + x] - heights[(yu * width) + x]) / (2d * dLat);
                    double rr = radius + heights[i];
                    double cosLon = Math.Cos(lon);
                    double sinLon = Math.Sin(lon);

                    var dir = new double3(cl * cosLon, cl * sinLon, sl);
                    var east = new double3(-sinLon, cosLon, 0d);
                    var north = new double3(-sl * cosLon, -sl * sinLon, cl);
                    double3 dLonVec = (east * (rr * cl)) + (dir * hLon);
                    double3 dLatVec = (north * rr) + (dir * hLat);
                    double3 n = math.normalize(math.cross(dLonVec, dLatVec));
                    if (double.IsNaN(n.x) || double.IsNaN(n.y) || double.IsNaN(n.z))
                    {
                        n = dir;
                    }

                    normalPixels[i] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt(((float)n.x * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(((float)n.y * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt(((float)n.z * 0.5f + 0.5f) * 255f), 0, 255),
                        255);
                }
            });

            return normalPixels;
        }

        // ------------------------------------------------------------------ assets

        internal static long ComputeHash(TerrainProfile profile, int seed)
        {
            // JsonUtility is editor-only and allocates; a bake is rare and the hash only
            // has to notice profile edits. The macro texture fields and the hash itself
            // are cleared for the snapshot: hashing them would make every bake produce a
            // new hash and the fingerprint could never match again.
            Texture2D normal = profile.MacroNormal;
            Texture2D albedo = profile.MacroAlbedo;
            Texture2D horizonA = profile.MacroHorizonA;
            Texture2D horizonB = profile.MacroHorizonB;
            long previousHash = profile.MacroBakeHash;
            profile.MacroNormal = null;
            profile.MacroAlbedo = null;
            profile.MacroHorizonA = null;
            profile.MacroHorizonB = null;
            profile.MacroBakeHash = 0L;
            string json;
            try
            {
                json = JsonUtility.ToJson(profile);
            }
            finally
            {
                profile.MacroNormal = normal;
                profile.MacroAlbedo = albedo;
                profile.MacroHorizonA = horizonA;
                profile.MacroHorizonB = horizonB;
                profile.MacroBakeHash = previousHash;
            }
            unchecked
            {
                long h = 1469598103934665603L;
                for (int i = 0; i < json.Length; i++)
                {
                    h ^= json[i];
                    h *= 1099511628211L;
                }

                h ^= seed;
                h *= 1099511628211L;
                h ^= Width;
                h *= 1099511628211L;
                h ^= Height;
                h *= 1099511628211L;
                h ^= BakeVersion;
                h *= 1099511628211L;
                return h == 0 ? 1 : h;
            }
        }

        private static void WritePng(string path, Color32[] pixels, bool sRGB = false)
        {
            var texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
            try
            {
                texture.SetPixels32(pixels);
                texture.Apply(false);
                File.WriteAllBytes(path, texture.EncodeToPNG());
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }

            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null)
            {
                return;
            }

            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = sRGB;
            importer.alphaSource = TextureImporterAlphaSource.None;
            importer.mipmapEnabled = true;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 4;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = Width;
            // BC7 keeps the smooth 3-channel body-space normal; BC1 smears it.
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
        }

        private static string Sanitize(string name)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            var buffer = name.ToCharArray();
            for (int i = 0; i < buffer.Length; i++)
            {
                if (Array.IndexOf(invalid, buffer[i]) >= 0)
                {
                    buffer[i] = '_';
                }
            }

            return new string(buffer);
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
            {
                return;
            }

            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            string name = Path.GetFileName(path);
            if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(name))
            {
                return;
            }

            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, name);
        }
    }
}
