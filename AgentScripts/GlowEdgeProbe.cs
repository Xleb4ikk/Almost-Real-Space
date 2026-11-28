using System;
using System.Reflection;
using UnityEngine;

// Diagnostic: BuilderSkin.Glow is a 9-slice of a 64 px glow texture with a 30 px
// border. A pill's glow rect is only ~54 px tall, so the top/bottom border slices
// overlap and their solid part collapses into a hard 1 px line — the grey line the
// player sees above/below the summary pill on a bright background.
//
// This probe swaps in the fixed style (border = 20, alpha reaching 0 at the
// texture edge) and tints the shadow white so the halo's shape is obvious.
// Nothing is written to disk; a domain reload is NOT triggered.
public static class GlowEdgeProbe
{
    public static string Apply()
    {
        Type skin = null;
        foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (skin == null)
            {
                skin = asm.GetType("Galilego.Building.BuilderSkin");
            }
        }

        if (skin == null)
        {
            return "BuilderSkin not found";
        }

        PropertyInfo glowProperty = skin.GetProperty("Glow", BindingFlags.Public | BindingFlags.Static);
        FieldInfo shadowField = skin.GetField("Shadow", BindingFlags.Public | BindingFlags.Static);
        var old = (GUIStyle)glowProperty.GetValue(null);
        if (old == null)
        {
            return "Glow style not built yet (builder HUD never drew)";
        }

        Texture2D texture = MakeGlow(64, 20f, 12f);
        var style = new GUIStyle(old) { border = new RectOffset(20, 20, 20, 20) };
        style.normal.background = texture;
        style.hover.background = texture;
        style.active.background = texture;
        style.onNormal.background = texture;
        style.onHover.background = texture;
        style.onActive.background = texture;
        glowProperty.SetValue(null, style, null);
        shadowField.SetValue(null, Color.white);

        Color32 edge = texture.GetPixel(32, 0);
        Color32 mid = texture.GetPixel(32, 32);
        return "old border=" + old.border.left + "/" + old.border.top
            + " new border=20  edgeAlpha=" + (edge.a / 255f).ToString("F3")
            + " coreAlpha=" + (mid.a / 255f).ToString("F3")
            + " shadow=white (probe)";
    }

    public static string Restore()
    {
        Type skin = null;
        foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (skin == null)
            {
                skin = asm.GetType("Galilego.Building.BuilderSkin");
            }
        }

        if (skin == null)
        {
            return "BuilderSkin not found";
        }

        // Force a rebuild on the next OnGUI: the guard texture is the Cheap dot.
        FieldInfo built = skin.GetField("built", BindingFlags.NonPublic | BindingFlags.Static);
        FieldInfo guard = skin.GetField("guard", BindingFlags.NonPublic | BindingFlags.Static);
        if (guard != null)
        {
            guard.SetValue(null, null);
        }

        if (built != null)
        {
            built.SetValue(null, false);
        }

        FieldInfo shadowField = skin.GetField("Shadow", BindingFlags.Public | BindingFlags.Static);
        shadowField.SetValue(null, new Color(0f, 0f, 0f, 0.45f));
        return "restored: skin rebuilds on next OnGUI";
    }

    private static Texture2D MakeGlow(int size, float inset, float falloff)
    {
        float half = size * 0.5f;
        float boxHalf = half - inset;
        float aEdge = Mathf.Exp(-((inset - 1f) / falloff) * 1.6f);
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x + 0.5f - half;
                float dy = y + 0.5f - half;
                float d = RoundedBox(dx, dy, boxHalf, boxHalf, 12f);
                float a = d <= 0f ? 1f : Mathf.Exp(-d / falloff * 1.6f);
                a = Mathf.Clamp01((a - aEdge) / (1f - aEdge));
                pixels[(y * size) + x] = new Color(1f, 1f, 1f, a);
            }
        }

        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.HideAndDontSave
        };
        texture.SetPixels(pixels);
        texture.Apply();
        return texture;
    }

    private static float RoundedBox(float px, float py, float halfW, float halfH, float radius)
    {
        float qx = Mathf.Abs(px) - (halfW - radius);
        float qy = Mathf.Abs(py) - (halfH - radius);
        float ax = Mathf.Max(qx, 0f);
        float ay = Mathf.Max(qy, 0f);
        return Mathf.Sqrt((ax * ax) + (ay * ay)) + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
    }
}
