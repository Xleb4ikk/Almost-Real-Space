using Galilego.Core;
using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// The studio every builder portrait is shot in: the saved-rocket cards and the
    /// part cards must read as the same photograph, so both rigs use this one floor
    /// texture and this one keying rule.
    ///
    /// The floor is a coordinate grid that fades to black before the plane edge, and
    /// black is transparent after keying — so the grid lines lie over the card colour
    /// instead of a black plate being pasted onto it. The subject itself keeps its
    /// true alpha, so black paint stays opaque.
    /// </summary>
    internal static class PreviewStudio
    {
        internal const int FloorTextureSize = 1024;

        /// <summary>
        /// Coordinate-grid floor: a fine grid, bolder lines every fourth cell, two
        /// accent axes through the origin, range rings and a soft light pool under
        /// the subject. Everything fades out well before the plane edge.
        /// </summary>
        internal static Texture2D BuildFloorTexture()
        {
            const int size = FloorTextureSize;
            const float cells = 32f;
            const float texel = cells / size; // cell units per texel
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;
                    float v = (y + 0.5f) / size;
                    float cu = u * cells;
                    float cv = v * cells;

                    float du = Mathf.Abs(cu - Mathf.Round(cu));
                    float dv = Mathf.Abs(cv - Mathf.Round(cv));
                    float minor = Mathf.Max(GridLine(du / texel, 0.45f), GridLine(dv / texel, 0.45f));

                    float mu = Mathf.Abs((cu / 4f) - Mathf.Round(cu / 4f)) * 4f;
                    float mv = Mathf.Abs((cv / 4f) - Mathf.Round(cv / 4f)) * 4f;
                    float major = Mathf.Max(GridLine(mu / texel, 0.85f), GridLine(mv / texel, 0.85f));

                    float axisX = Mathf.Clamp01(1.6f - (Mathf.Abs(v - 0.5f) * size));
                    float axisZ = Mathf.Clamp01(1.6f - (Mathf.Abs(u - 0.5f) * size));

                    float dx = u - 0.5f;
                    float dy = v - 0.5f;
                    float r = Mathf.Sqrt((dx * dx) + (dy * dy));
                    float ring = Mathf.Max(
                        Mathf.Clamp01(1.3f - (Mathf.Abs(r - 0.062f) * size)),
                        Mathf.Clamp01(1.3f - (Mathf.Abs(r - 0.124f) * size)));

                    float f = Mathf.Clamp01((r - 0.045f) / (0.215f - 0.045f));
                    float fade = Mathf.Pow(1f - (f * f * (3f - (2f * f))), 1.3f);
                    float pool = Mathf.Exp(-((r / 0.05f) * (r / 0.05f)) * 1.4f);

                    float cr = pool * 0.10f;
                    float cg = pool * 0.14f;
                    float cb = pool * 0.18f;
                    MaxInto(ref cr, ref cg, ref cb, minor * 0.42f, 0.36f, 0.45f, 0.54f);
                    MaxInto(ref cr, ref cg, ref cb, ring * 0.38f, 0.40f, 0.55f, 0.70f);
                    MaxInto(ref cr, ref cg, ref cb, major * 0.72f, 0.55f, 0.68f, 0.80f);
                    MaxInto(ref cr, ref cg, ref cb, axisX * 0.62f, 1.00f, 0.55f, 0.32f);
                    MaxInto(ref cr, ref cg, ref cb, axisZ * 0.62f, 0.35f, 0.70f, 1.00f);

                    pixels[(y * size) + x] = new Color32(
                        (byte)Mathf.Round(Mathf.Clamp01(cr * fade) * 255f),
                        (byte)Mathf.Round(Mathf.Clamp01(cg * fade) * 255f),
                        (byte)Mathf.Round(Mathf.Clamp01(cb * fade) * 255f),
                        255);
                }
            }

            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = "PreviewFloor",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
                hideFlags = RuntimeAssetFlags.Generated,
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, false);
            return texture;
        }

        /// <summary>
        /// Keys the two passes into one RGBA image. <paramref name="full"/> is the
        /// frame over black (subject + floor), <paramref name="white"/> the subject
        /// alone over white (null when there is no floor to key). Alpha is the larger
        /// of the subject's luminance and how much that pixel dimmed the white pass:
        /// the grid therefore becomes light laid over the card while the subject keeps
        /// its own colour (black paint stays opaque).
        /// </summary>
        internal static void Key(Color32[] full, Color32[] white, ref Color32[] output)
        {
            Key(full, white, null, ref output);
        }

        /// <summary>
        /// Key with an explicit silhouette. <paramref name="mask"/> is the unlit
        /// white coverage of the subject over black: 255 inside, 0 outside, partial
        /// on antialiased edges. It replaces the white-pass difference, which
        /// under-reads a light or white subject and then the unpremultiply turns it
        /// into a flat white blob.
        /// </summary>
        internal static void Key(Color32[] full, Color32[] white, Color32[] mask, ref Color32[] output)
        {
            if (output == null || output.Length != full.Length)
            {
                output = new Color32[full.Length];
            }

            bool hasMask = mask != null && mask.Length == full.Length;

            // Brightness of the empty white backdrop as the camera really outputs it.
            float whiteRef = 0f;
            bool matte = white != null;
            if (matte)
            {
                Color32 corner = white[0];
                whiteRef = (corner.r + corner.g + corner.b) / 765f;
                matte = whiteRef > 0.25f;
            }

            for (int i = 0; i < full.Length; i++)
            {
                Color32 c = full[i];
                float lum = Mathf.Max(c.r, Mathf.Max(c.g, c.b)) / 255f;
                float cover = 0f;
                if (hasMask)
                {
                    Color32 m = mask[i];
                    cover = Mathf.Max(m.r, Mathf.Max(m.g, m.b)) / 255f;
                }
                else if (matte)
                {
                    Color32 w = white[i];
                    float diff = ((w.r + w.g + w.b) - (c.r + c.g + c.b)) / 765f;
                    cover = Mathf.Clamp01(1f - (diff / whiteRef));
                }

                float a = Mathf.Max(lum, cover);
                if (a < 0.004f)
                {
                    output[i] = new Color32(0, 0, 0, 0);
                    continue;
                }

                float k = 1f / a;
                output[i] = new Color32(
                    (byte)Mathf.Min(255f, c.r * k),
                    (byte)Mathf.Min(255f, c.g * k),
                    (byte)Mathf.Min(255f, c.b * k),
                    (byte)Mathf.Min(255f, (a * 255f) + 0.5f));
            }
        }

        /// <summary>Anti-aliased line: distance and half-width are in texels.</summary>
        private static float GridLine(float distanceTexels, float halfWidth)
        {
            return Mathf.Clamp01(1f - (distanceTexels - halfWidth));
        }

        private static void MaxInto(ref float r, ref float g, ref float b, float amount,
            float cr, float cg, float cb)
        {
            r = Mathf.Max(r, amount * cr);
            g = Mathf.Max(g, amount * cg);
            b = Mathf.Max(b, amount * cb);
        }
    }
}
