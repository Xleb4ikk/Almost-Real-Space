using Galilego.Core;
using Galilego.Spacecraft;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// M-12 wall television in the part catalog: metrics, materials, standby
    /// screen texture and the player's collision.
    /// </summary>
    public static partial class PartCatalog
    {
        /// <summary>Bore radius of a default 3 m ring (the card / icon demo size).</summary>
        public const float TvDefaultRadius = HullRingDefaultRadius - 0.128f;

        public const double TvJointNewtons = 2.0e7d;

        /// <summary>
        /// M-12 television metrics. innerRadius is the host ring's BORE radius
        /// (the wall the panel is bent to). The pivot is on the ring axis at the
        /// panel's vertical centre, so the body spans ±Height/2 around it; the
        /// mass centre sits at the housing's mid-thickness (PhysicsCenterLocal).
        /// </summary>
        public static PartMetrics MeasureTv(float innerRadius)
        {
            if (innerRadius <= 0.01f)
            {
                innerRadius = TvDefaultRadius;
            }

            innerRadius = Mathf.Clamp(innerRadius, TvMesh.MinBoreRadius, HullRingMaxRadius);
            double mass = TvMesh.EstimateMassKg(innerRadius);
            float h = TvMesh.Height;
            return new PartMetrics(
                innerRadius, innerRadius, h, 0f, -h * 0.5f, h * 0.5f,
                mass, TvJointNewtons, 1e12d);
        }

        /// <summary>Radial offset of the panel's mass centre from the ring axis, m.</summary>
        public static float TvMeshCenterRadius(float wallRadius)
        {
            return Mathf.Max(0.05f, wallRadius - TvMesh.WallGap - (TvMesh.Depth * 0.5f));
        }

        /// <summary>Minimum host ring height that houses the panel with rim margins, m.</summary>
        public static float TvMinRingHeight
        {
            get { return TvMesh.Height + (2f * TvMesh.RimMargin); }
        }

        // ─── M-12 materials ─────────────────────────────────────────────────

        public static Material TvBodyMaterial { get; private set; }
        public static Material TvBezelMaterial { get; private set; }
        public static Material TvTrimMaterial { get; private set; }
        public static Material TvAccentMaterial { get; private set; }
        public static Material TvScreenMaterial { get; private set; }

        private static Texture2D tvStandbyTexture;

        /// <summary>Create the M-12 materials on demand (builder, icons, tests).</summary>
        public static void EnsureTvMaterials()
        {
            if (TvBodyMaterial != null)
            {
                return;
            }

            // Dark anodised graphite housing.
            Material body = CreateHullRingMaterial(
                "TvBody", new Color(0.055f, 0.060f, 0.068f), 0.85f, 0.52f);

            // Glossy black bezel / cover glass.
            Material bezel = CreateHullRingMaterial(
                "TvBezel", new Color(0.010f, 0.011f, 0.014f), 0.35f, 0.93f);

            // Satin aluminium chamfer.
            Material trim = CreateHullRingMaterial(
                "TvTrim", new Color(0.64f, 0.66f, 0.70f), 1f, 0.72f);

            // Ice-cyan status bar and power dot.
            Material accent = CreateHullRingMaterial(
                "TvAccent", new Color(0.22f, 0.82f, 0.95f), 0.1f, 0.55f);
            if (accent != null)
            {
                Color glow = new Color(0.35f, 1.55f, 1.90f, 1f);
                accent.SetColor("_EmissiveColor", glow);
                accent.SetColor("_EmissiveColorLDR", new Color(0.22f, 0.82f, 0.95f, 1f));
                accent.SetFloat("_EmissiveColorMode", 0f);
                accent.SetFloat("_EmissiveIntensity", 2.2f);
            }

            Material screen = CreateHullRingUnlitScreenMaterial("TvScreenTemplate", CreateTvStandbyTexture());

            TvBodyMaterial = body;
            TvBezelMaterial = bezel;
            TvTrimMaterial = trim;
            TvAccentMaterial = accent;
            TvScreenMaterial = screen;
        }

        /// <summary>HDRP/Unlit screen material with an optional color map.</summary>
        public static Material CreateHullRingUnlitScreenMaterial(string name, Texture map)
        {
            Shader shader = Shader.Find("HDRP/Unlit");
            if (shader == null)
            {
                shader = Shader.Find("Unlit/Texture");
            }

            if (shader == null)
            {
                Debug.LogError("[Tv] шейдер HDRP/Unlit для экрана не найден.");
                return null;
            }

            var material = new Material(shader) { name = name, hideFlags = RuntimeAssetFlags.Generated };
            if (material.HasProperty("_UnlitColor"))
            {
                material.SetColor("_UnlitColor", Color.white);
            }

            if (material.HasProperty("_UnlitColorMap"))
            {
                material.SetTexture("_UnlitColorMap", map);
            }

            if (material.HasProperty("_BaseColorMap"))
            {
                material.SetTexture("_BaseColorMap", map);
            }

            if (material.HasProperty("_EmissiveColor"))
            {
                material.SetColor("_EmissiveColor", Color.black);
            }

            material.enableInstancing = true;
            return material;
        }

        /// <summary>
        /// Standby picture of the screen template: what the TV shows on the
        /// inventory card, in previews and on a placement ghost (a placed TV
        /// immediately gets the live tablet / navigation texture from its
        /// controller). A calm graphite instrument plate with a cyan grid.
        /// </summary>
        private static Texture2D CreateTvStandbyTexture()
        {
            if (tvStandbyTexture != null)
            {
                return tvStandbyTexture;
            }

            const int w = 256;
            const int h = 160;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "TvStandby",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = RuntimeAssetFlags.Generated,
            };

            var px = new Color32[w * h];
            Color32 panel = new Color32(12, 23, 30, 255);
            Color32 line = new Color32(26, 60, 72, 255);
            Color32 cyan = new Color32(70, 190, 220, 255);
            Color32 bright = new Color32(170, 235, 248, 255);
            for (int y = 0; y < h; y++)
            {
                float v = y / (float)(h - 1);
                for (int x = 0; x < w; x++)
                {
                    float u = x / (float)(w - 1);
                    Color c = Color.Lerp(new Color(0.018f, 0.028f, 0.038f), new Color(0.035f, 0.065f, 0.080f), v);
                    bool grid = ((x % 32) == 0) || ((y % 32) == 0);
                    if (grid)
                    {
                        c = Color.Lerp(c, line, 0.30f);
                    }

                    float vig = Mathf.Clamp01(1f - (Mathf.Abs(u - 0.5f) * 0.25f) - (Mathf.Abs(v - 0.5f) * 0.20f));
                    px[(y * w) + x] = (Color32)(c * vig);
                }
            }

            // Frame and a few instrument blocks so the card reads as a display.
            FillRect(px, w, 6, 6, w - 12, 1, cyan);
            FillRect(px, w, 6, h - 7, w - 12, 1, cyan);
            FillRect(px, w, 6, 6, 1, h - 12, cyan);
            FillRect(px, w, w - 7, 6, 1, h - 12, cyan);

            FillRect(px, w, 16, 16, 68, 52, panel);
            Outline(px, w, 16, 16, 68, 52, line);
            FillRect(px, w, 22, 24, 42, 5, cyan);
            FillRect(px, w, 22, 35, 56, 3, line);
            FillRect(px, w, 22, 42, 48, 3, line);
            FillRect(px, w, 22, 49, 52, 3, line);

            FillRect(px, w, 92, 16, 72, 84, panel);
            Outline(px, w, 92, 16, 72, 84, line);
            int ox = 128;
            int oy = 58;
            for (int a = 0; a < 360; a += 12)
            {
                float rad = a * Mathf.Deg2Rad;
                int gx = ox + Mathf.RoundToInt(Mathf.Cos(rad) * 26f);
                int gy = oy + Mathf.RoundToInt(Mathf.Sin(rad) * 26f);
                if (gx >= 0 && gx < w && gy >= 0 && gy < h)
                {
                    px[(gy * w) + gx] = line;
                }
            }

            for (int a = 20; a < 150; a += 3)
            {
                float rad = a * Mathf.Deg2Rad;
                int gx = ox + Mathf.RoundToInt(Mathf.Cos(rad) * 17f);
                int gy = oy + Mathf.RoundToInt(Mathf.Sin(rad) * 17f);
                if (gx >= 0 && gx < w && gy >= 0 && gy < h)
                {
                    px[(gy * w) + gx] = cyan;
                }
            }

            FillRect(px, w, ox - 2, oy - 2, 5, 5, bright);

            FillRect(px, w, 172, 16, 68, 128, panel);
            Outline(px, w, 172, 16, 68, 128, line);
            FillRect(px, w, 180, 26, 50, 6, cyan);
            for (int row = 0; row < 6; row++)
            {
                FillRect(px, w, 180, 42 + (row * 14), 30 + ((row * 7) % 18), 4, line);
                FillRect(px, w, 220, 42 + (row * 14), 10, 4, cyan);
            }

            FillRect(px, w, 16, 78, 68, 66, panel);
            Outline(px, w, 16, 78, 68, 66, line);
            FillRect(px, w, 22, 86, 32, 4, line);
            FillRect(px, w, 22, 96, 56, 20, new Color32(16, 48, 58, 255));
            FillRect(px, w, 22, 122, 56, 16, new Color32(16, 48, 58, 255));
            FillRect(px, w, 22, 96, 18, 20, cyan);
            FillRect(px, w, 22, 122, 40, 16, line);

            tex.SetPixels32(px);
            tex.Apply(false, false);
            tvStandbyTexture = tex;
            return tex;
        }

        private static void FillRect(Color32[] px, int w, int x, int y, int rw, int rh, Color32 c)
        {
            for (int yy = y; yy < y + rh; yy++)
            {
                if (yy < 0 || yy >= px.Length / w)
                {
                    continue;
                }

                for (int xx = x; xx < x + rw; xx++)
                {
                    if (xx >= 0 && xx < w)
                    {
                        px[(yy * w) + xx] = c;
                    }
                }
            }
        }

        private static void Outline(Color32[] px, int w, int x, int y, int rw, int rh, Color32 c)
        {
            FillRect(px, w, x, y, rw, 1, c);
            FillRect(px, w, x, y + rh - 1, rw, 1, c);
            FillRect(px, w, x, y, 1, rh, c);
            FillRect(px, w, x + rw - 1, y, 1, rh, c);
        }

        /// <summary>Give a television every material of the shared M-12 set.</summary>
        public static void ApplyTvMaterials(ProceduralTv tv, Material fallbackBody, Material fallbackFrame)
        {
            EnsureTvMaterials();
            tv.BodyMaterial = TvBodyMaterial != null ? TvBodyMaterial : fallbackBody;
            tv.BezelMaterial = TvBezelMaterial != null ? TvBezelMaterial : tv.BodyMaterial;
            tv.TrimMaterial = TvTrimMaterial != null ? TvTrimMaterial : fallbackFrame;
            tv.AccentMaterial = TvAccentMaterial != null ? TvAccentMaterial : tv.TrimMaterial;
            tv.ScreenMaterial = TvScreenMaterial;
        }

        // ─── M-12 collision ─────────────────────────────────────────────────

        /// <summary>
        /// Player collision of the television: chord boxes hugging the wall
        /// across the panel's arc. Thin (the housing is only 58 mm deep) and
        /// marked PlayerObstacleOnly: it is a wall, not a step.
        /// </summary>
        private static void BuildTvColliders(Transform root, ProceduralTv tv)
        {
            float r = Mathf.Max(TvMesh.MinBoreRadius, tv.Radius);
            float rBack, rEdgeFront, rFace, rScreen;
            TvMesh.Radii(r, out rBack, out rEdgeFront, out rFace, out rScreen);
            float angle = (TvMesh.Width / rBack);
            float rMid = (rFace + rBack) * 0.5f;
            float depth = (rBack - rFace) + 0.012f;
            int count = Mathf.Clamp(Mathf.CeilToInt((angle * rMid) / 0.22f), 4, 24);
            float step = angle / count;
            float chord = (2f * rMid * Mathf.Sin(step * 0.5f)) * 1.04f;

            for (int i = 0; i < count; i++)
            {
                float a = -angle * 0.5f + ((i + 0.5f) * step);
                var go = new GameObject("TvPanel " + (i + 1));
                go.transform.SetParent(root, false);
                go.transform.localPosition = new Vector3(
                    rMid * Mathf.Cos(a), 0f, rMid * Mathf.Sin(a));
                go.transform.localRotation = Quaternion.Euler(0f, -a * Mathf.Rad2Deg, 0f);

                var box = go.AddComponent<BoxCollider>();
                box.size = new Vector3(depth, TvMesh.Height, chord);
            }
        }
    }
}
