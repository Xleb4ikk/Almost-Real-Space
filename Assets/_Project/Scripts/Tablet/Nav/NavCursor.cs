using System.Collections.Generic;
using UnityEngine;

namespace Galilego.Tablet
{
    /// <summary>Cursor states of the navigation tablet.</summary>
    public enum NavCursorKind
    {
        Default = 0,
        Hand,
        Move,
        ResizeHorizontal,
        ResizeVertical,
        ResizeNWSE,
        ResizeNESW,
        Text,
    }

    /// <summary>
    /// Runtime cursors for the tablet. USS cursor keywords only work in Editor UI, so the
    /// runtime cursor needs textures. They are generated once into 32x32 white silhouettes
    /// with a black outline, which stays readable on the graphite plate and on the map.
    /// </summary>
    public static class NavCursor
    {
        private const int Size = 32;

        private static readonly Dictionary<NavCursorKind, Texture2D> Textures =
            new Dictionary<NavCursorKind, Texture2D>();

        /// <summary>Sets the OS cursor for the tablet. Called on pointer moves, so it must stay cheap.</summary>
        public static void Apply(NavCursorKind kind)
        {
            if (kind == NavCursorKind.Default)
            {
                UnityEngine.Cursor.SetCursor(null, Vector2.zero, CursorMode.ForceSoftware);
                return;
            }

            Texture2D texture = Get(kind);
            if (texture == null)
            {
                UnityEngine.Cursor.SetCursor(null, Vector2.zero, CursorMode.ForceSoftware);
                return;
            }

            Vector2 hotspot = kind == NavCursorKind.Hand ? new Vector2(10f, 3f) : new Vector2(Size * 0.5f, Size * 0.5f);
            UnityEngine.Cursor.SetCursor(texture, hotspot, CursorMode.ForceSoftware);
        }

        /// <summary>Restores the game cursor (tablet closed, pointer left the panel).</summary>
        public static void Reset()
        {
            UnityEngine.Cursor.SetCursor(null, Vector2.zero, CursorMode.ForceSoftware);
        }

        private static Texture2D Get(NavCursorKind kind)
        {
            Texture2D texture;
            if (Textures.TryGetValue(kind, out texture) && texture != null) { return texture; }

            texture = Build(BuildMask(kind));
            Textures[kind] = texture;
            return texture;
        }

        private static Texture2D Build(bool[,] mask)
        {
            var pixels = new Color32[Size * Size];
            var clear = new Color32(0, 0, 0, 0);
            var ink = new Color32(255, 255, 255, 255);
            var outline = new Color32(0, 0, 0, 255);

            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    int index = ((Size - 1 - y) * Size) + x;   // texture rows are bottom-up
                    if (mask[x, y]) { pixels[index] = ink; }
                    else if (HasMaskNeighbour(mask, x, y)) { pixels[index] = outline; }
                    else { pixels[index] = clear; }
                }
            }

            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return texture;
        }

        private static bool HasMaskNeighbour(bool[,] mask, int x, int y)
        {
            for (int oy = -1; oy <= 1; oy++)
            {
                for (int ox = -1; ox <= 1; ox++)
                {
                    int nx = x + ox;
                    int ny = y + oy;
                    if (nx >= 0 && nx < Size && ny >= 0 && ny < Size && mask[nx, ny]) { return true; }
                }
            }

            return false;
        }

        private static bool[,] BuildMask(NavCursorKind kind)
        {
            var mask = new bool[Size, Size];
            switch (kind)
            {
                case NavCursorKind.Move:
                    FillRect(mask, 14, 8, 17, 24);
                    FillRect(mask, 8, 14, 24, 17);
                    FillTriangle(mask, new Vector2(16f, 2f), new Vector2(10f, 9f), new Vector2(22f, 9f));
                    FillTriangle(mask, new Vector2(16f, 30f), new Vector2(10f, 23f), new Vector2(22f, 23f));
                    FillTriangle(mask, new Vector2(2f, 16f), new Vector2(9f, 10f), new Vector2(9f, 22f));
                    FillTriangle(mask, new Vector2(30f, 16f), new Vector2(23f, 10f), new Vector2(23f, 22f));
                    break;

                case NavCursorKind.ResizeHorizontal:
                    FillRect(mask, 8, 14, 24, 17);
                    FillTriangle(mask, new Vector2(2f, 16f), new Vector2(9f, 10f), new Vector2(9f, 22f));
                    FillTriangle(mask, new Vector2(30f, 16f), new Vector2(23f, 10f), new Vector2(23f, 22f));
                    break;

                case NavCursorKind.ResizeVertical:
                    FillRect(mask, 14, 8, 17, 24);
                    FillTriangle(mask, new Vector2(16f, 2f), new Vector2(10f, 9f), new Vector2(22f, 9f));
                    FillTriangle(mask, new Vector2(16f, 30f), new Vector2(10f, 23f), new Vector2(22f, 23f));
                    break;

                case NavCursorKind.ResizeNWSE:
                    FillLine(mask, new Vector2(8f, 8f), new Vector2(24f, 24f), 4f);
                    FillTriangle(mask, new Vector2(3f, 3f), new Vector2(11f, 5f), new Vector2(5f, 11f));
                    FillTriangle(mask, new Vector2(29f, 29f), new Vector2(21f, 27f), new Vector2(27f, 21f));
                    break;

                case NavCursorKind.ResizeNESW:
                    FillLine(mask, new Vector2(24f, 8f), new Vector2(8f, 24f), 4f);
                    FillTriangle(mask, new Vector2(29f, 3f), new Vector2(27f, 11f), new Vector2(21f, 5f));
                    FillTriangle(mask, new Vector2(3f, 29f), new Vector2(5f, 21f), new Vector2(11f, 27f));
                    break;

                case NavCursorKind.Text:
                    FillRect(mask, 15, 6, 17, 26);
                    FillRect(mask, 10, 5, 22, 7);
                    FillRect(mask, 10, 25, 22, 27);
                    break;

                case NavCursorKind.Hand:
                    // Index finger, palm, thumb and folded knuckles: a pointing hand.
                    FillRect(mask, 9, 4, 12, 18);
                    FillCircle(mask, 10.5f, 4.5f, 2.2f);
                    FillRect(mask, 9, 15, 23, 26);
                    FillCircle(mask, 21.5f, 23f, 3.5f);
                    FillCircle(mask, 11f, 23f, 3f);
                    FillRect(mask, 5, 16, 9, 22);
                    FillCircle(mask, 6.5f, 20f, 2.5f);
                    FillRect(mask, 12, 12, 15, 17);
                    FillRect(mask, 16, 13, 19, 18);
                    FillRect(mask, 20, 14, 23, 19);
                    break;
            }

            return mask;
        }

        private static void FillRect(bool[,] mask, int x0, int y0, int x1, int y1)
        {
            for (int y = Mathf.Max(0, y0); y <= Mathf.Min(Size - 1, y1); y++)
            {
                for (int x = Mathf.Max(0, x0); x <= Mathf.Min(Size - 1, x1); x++)
                {
                    mask[x, y] = true;
                }
            }
        }

        private static void FillCircle(bool[,] mask, float cx, float cy, float radius)
        {
            float radiusSqr = radius * radius;
            int minX = Mathf.Max(0, Mathf.FloorToInt(cx - radius));
            int maxX = Mathf.Min(Size - 1, Mathf.CeilToInt(cx + radius));
            int minY = Mathf.Max(0, Mathf.FloorToInt(cy - radius));
            int maxY = Mathf.Min(Size - 1, Mathf.CeilToInt(cy + radius));
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    float dx = (x + 0.5f) - cx;
                    float dy = (y + 0.5f) - cy;
                    if ((dx * dx) + (dy * dy) <= radiusSqr) { mask[x, y] = true; }
                }
            }
        }

        private static void FillTriangle(bool[,] mask, Vector2 a, Vector2 b, Vector2 c)
        {
            int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))));
            int maxX = Mathf.Min(Size - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))));
            int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))));
            int maxY = Mathf.Min(Size - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))));
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    var point = new Vector2(x + 0.5f, y + 0.5f);
                    float d1 = Edge(point, a, b);
                    float d2 = Edge(point, b, c);
                    float d3 = Edge(point, c, a);
                    bool hasNegative = d1 < 0f || d2 < 0f || d3 < 0f;
                    bool hasPositive = d1 > 0f || d2 > 0f || d3 > 0f;
                    if (!(hasNegative && hasPositive)) { mask[x, y] = true; }
                }
            }
        }

        private static void FillLine(bool[,] mask, Vector2 a, Vector2 b, float thickness)
        {
            float half = thickness * 0.5f;
            float halfSqr = half * half;
            int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, b.x) - half));
            int maxX = Mathf.Min(Size - 1, Mathf.CeilToInt(Mathf.Max(a.x, b.x) + half));
            int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, b.y) - half));
            int maxY = Mathf.Min(Size - 1, Mathf.CeilToInt(Mathf.Max(a.y, b.y) + half));
            Vector2 ab = b - a;
            float lengthSqr = ab.sqrMagnitude;
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    var point = new Vector2(x + 0.5f, y + 0.5f);
                    float t = lengthSqr > 1e-6f ? Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSqr) : 0f;
                    if ((point - (a + (ab * t))).sqrMagnitude <= halfSqr) { mask[x, y] = true; }
                }
            }
        }

        private static float Edge(Vector2 point, Vector2 a, Vector2 b)
        {
            return ((point.x - a.x) * (b.y - a.y)) - ((point.y - a.y) * (b.x - a.x));
        }
    }
}
