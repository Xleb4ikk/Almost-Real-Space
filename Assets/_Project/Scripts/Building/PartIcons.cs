using UnityEngine;

namespace Galilego.Building
{
    /// <summary>
    /// Part icons for the inventory. Primary icons are 3D renders of the parts at
    /// an angle (BuilderPreview supplies them via Set: the same studio light and
    /// transparent background). Without a render (no preview/engine) the fallback
    /// procedural drawing kicks in (flat "photos" in code).
    /// Textures are cached: the static reference is mandatory — otherwise the
    /// garbage collector would eat the native texture and GUIStyle would keep a dangling pointer.
    /// </summary>
    public static class PartIcons
    {
        private const int Size = 96;

        private static Texture2D engine;
        private static Texture2D tank;
        private static Texture2D separator;
        private static Texture2D hullRing;
        private static Texture2D hullRingWindow;
        private static Texture2D shelf;
        private static Texture2D floor;
        private static Texture2D hullCap;
        private static Texture2D chair;
        private static Texture2D ladder;
        private static Texture2D tv;
        private static Texture2D joystick;

        private static readonly System.Collections.Generic.Dictionary<string, Texture2D> overrides =
            new System.Collections.Generic.Dictionary<string, Texture2D>();

        /// <summary>
        /// Store a ready icon (3D render) instead of the procedural one. Key — kind
        /// and (for engines) the model Id: every engine gets its own card icon.
        /// </summary>
        public static void Set(PartKind kind, string engineId, Texture2D texture)
        {
            if (texture != null)
            {
                string key = Key(kind, engineId);
                if (overrides.TryGetValue(key, out Texture2D previous) && previous != null && previous != texture)
                {
                    DestroyIcon(previous);
                }

                overrides[key] = texture;
            }
        }

        /// <summary>
        /// Destroy every cached icon (3D overrides and procedural fallbacks). Called
        /// when the builder UI is torn down so generated icon textures are not left
        /// alive for the next Play session in the Editor.
        /// </summary>
        public static void ReleaseAll()
        {
            var seen = new System.Collections.Generic.HashSet<Texture2D>();
            foreach (Texture2D icon in overrides.Values)
            {
                if (icon != null && seen.Add(icon))
                {
                    DestroyIcon(icon);
                }
            }

            overrides.Clear();
            ReleaseIcon(ref engine, seen);
            ReleaseIcon(ref tank, seen);
            ReleaseIcon(ref separator, seen);
            ReleaseIcon(ref hullRing, seen);
            ReleaseIcon(ref hullRingWindow, seen);
            ReleaseIcon(ref shelf, seen);
            ReleaseIcon(ref floor, seen);
            ReleaseIcon(ref hullCap, seen);
            ReleaseIcon(ref chair, seen);
            ReleaseIcon(ref ladder, seen);
            ReleaseIcon(ref tv, seen);
            ReleaseIcon(ref joystick, seen);
        }

        private static void ReleaseIcon(ref Texture2D icon, System.Collections.Generic.HashSet<Texture2D> seen)
        {
            if (icon != null && seen.Add(icon))
            {
                DestroyIcon(icon);
            }

            icon = null;
        }

        private static void DestroyIcon(Texture2D icon)
        {
            if (icon == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Object.Destroy(icon);
            }
            else
            {
                Object.DestroyImmediate(icon);
            }
        }

        /// <summary>Part icon (created on first use).</summary>
        public static Texture2D Get(PartKind kind, string engineId)
        {
            if (overrides.TryGetValue(Key(kind, engineId), out Texture2D rendered) && rendered != null)
            {
                return rendered;
            }

            switch (kind)
            {
                case PartKind.Engine:
                    if (engine == null)
                    {
                        engine = DrawEngine();
                    }

                    return engine;
                case PartKind.Separator:
                    if (separator == null)
                    {
                        separator = DrawSeparator();
                    }

                    return separator;
                case PartKind.HullRing:
                    if (hullRing == null)
                    {
                        hullRing = DrawHullRing(false);
                    }

                    return hullRing;
                case PartKind.HullRingWindow:
                    if (hullRingWindow == null)
                    {
                        hullRingWindow = DrawHullRing(true);
                    }

                    return hullRingWindow;
                case PartKind.Shelf:
                    if (shelf == null)
                    {
                        shelf = DrawShelf();
                    }

                    return shelf;
                case PartKind.Floor:
                    if (floor == null)
                    {
                        floor = DrawFloor();
                    }

                    return floor;
                case PartKind.HullCap:
                case PartKind.Porthole:
                    // Fallback 2D icon: the flat lid. The real card/hotbar icon is rendered by BuilderPreview.
                    if (hullCap == null)
                    {
                        hullCap = DrawHullCap();
                    }

                    return hullCap;
                case PartKind.Chair:
                    if (chair == null)
                    {
                        chair = DrawChair();
                    }

                    return chair;
                case PartKind.Ladder:
                    if (ladder == null)
                    {
                        ladder = DrawLadder();
                    }

                    return ladder;
                case PartKind.Tv:
                    if (tv == null)
                    {
                        tv = DrawTv();
                    }

                    return tv;
                case PartKind.Joystick:
                    if (joystick == null)
                    {
                        joystick = DrawJoystick();
                    }

                    return joystick;
                default:
                    if (tank == null)
                    {
                        tank = DrawTank();
                    }

                    return tank;
            }
        }

        private static string Key(PartKind kind, string engineId)
        {
            return kind + "|" + (engineId ?? string.Empty);
        }

        // ─── Tank: cylinder, front view ──────────────────────────────────────

        private static Texture2D DrawTank()
        {
            var pixels = NewCanvas(new Color(0f, 0f, 0f, 0f));
            int left = 26;
            int right = 70;
            int top = 12;
            int bottom = 84;
            int centerX = (left + right) / 2;
            float halfWidth = (right - left) * 0.5f;

            // Shell: horizontal metal gradient (cylindrical shading).
            for (int y = top; y <= bottom; y++)
            {
                for (int x = left; x <= right; x++)
                {
                    float t = (x - centerX) / halfWidth;              // -1..1
                    float shade = 0.55f + (0.45f * Mathf.Cos(t * Mathf.PI * 0.5f));
                    var color = new Color(0.45f * shade, 0.52f * shade, 0.60f * shade);
                    Set(pixels, x, y, color);
                }
            }

            // Butt rings (horizontal bands) — makes the metal read as a tank.
            for (int band = 1; band <= 3; band++)
            {
                int y = top + ((bottom - top) * band) / 4;
                for (int x = left; x <= right; x++)
                {
                    Set(pixels, x, y, new Color(0.30f, 0.35f, 0.41f));
                }
            }

            // Caps: ellipses at the top and bottom.
            DrawEllipse(pixels, centerX, top, halfWidth, 5f, new Color(0.35f, 0.40f, 0.47f));
            DrawEllipse(pixels, centerX, top - 1, halfWidth * 0.82f, 3.4f, new Color(0.50f, 0.56f, 0.63f));
            DrawEllipse(pixels, centerX, bottom, halfWidth, 5f, new Color(0.22f, 0.26f, 0.31f));
            Outline(pixels, left, top, right, bottom, new Color(0.14f, 0.17f, 0.21f));
            return Finish(pixels);
        }

        // ─── Hull ring: short double-wall segment, three-quarter view ─────────

        private static Texture2D DrawHullRing(bool glazed)
        {
            var pixels = NewCanvas(new Color(0f, 0f, 0f, 0f));
            int cx = Size / 2;
            int topY = 34;
            int bottomY = 64;
            const float rx = 36f;
            const float ry = 11f;

            // Metal body: elliptical cross-sections blended into a cylinder.
            for (int y = topY; y <= bottomY; y++)
            {
                float t = (y - ((topY + bottomY) * 0.5f)) / ((bottomY - topY) * 0.5f);
                float half = rx * Mathf.Sqrt(Mathf.Max(0f, 1f - (t * t * 0.35f)));
                for (int x = cx - Mathf.RoundToInt(half); x <= cx + Mathf.RoundToInt(half); x++)
                {
                    float shade = 0.62f + (0.38f * Mathf.Cos(((x - cx) / half) * Mathf.PI * 0.5f));
                    Set(pixels, x, y, new Color(0.52f * shade, 0.55f * shade, 0.58f * shade));
                }
            }

            // Flanges: near and far rims of the top/bottom ellipses.
            DrawEllipse(pixels, cx, topY, rx, ry, new Color(0.70f, 0.72f, 0.75f));
            DrawEllipse(pixels, cx, topY, rx * 0.80f, ry * 0.62f, new Color(0.16f, 0.13f, 0.12f));
            DrawEllipse(pixels, cx, topY, rx * 0.72f, ry * 0.52f, new Color(0.27f, 0.30f, 0.25f));
            DrawEllipse(pixels, cx, bottomY, rx, ry, new Color(0.58f, 0.60f, 0.63f));
            DrawEllipse(pixels, cx, bottomY, rx * 0.72f, ry * 0.52f, new Color(0.15f, 0.16f, 0.18f));

            // Cavity back wall seen through the opening: open primer green.
            for (int y = topY - 2; y <= topY + 7; y++)
            {
                int half = Mathf.RoundToInt((rx * 0.72f) * Mathf.Sqrt(Mathf.Max(0f,
                    1f - Mathf.Pow((y - topY) / (ry * 0.52f), 2f))));
                for (int x = cx - half; x <= cx + half; x++)
                {
                    Set(pixels, x, y, new Color(0.19f, 0.23f, 0.18f));
                }
            }

            // Glazing: two window bands in the near half of the barrel (M-05W).
            if (glazed)
            {
                for (int w = -1; w <= 1; w += 2)
                {
                    int wx = cx + (w * 18);
                    int halfW = 9;
                    int wy0 = 38;
                    int wy1 = 59;
                    for (int x = wx - halfW; x <= wx + halfW; x++)
                    {
                        float t = 1f - (Mathf.Abs(x - wx) / (float)halfW);
                        var glass = new Color(0.30f + (0.16f * t), 0.46f + (0.20f * t), 0.45f + (0.20f * t));
                        for (int y = wy0; y <= wy1; y++)
                        {
                            Set(pixels, x, y, glass);
                        }

                        Set(pixels, x, wy0, new Color(0.78f, 0.84f, 0.86f));
                        Set(pixels, x, wy1, new Color(0.16f, 0.18f, 0.19f));
                    }

                    Set(pixels, wx - halfW, wy0, new Color(0.58f, 0.61f, 0.63f));
                    Set(pixels, wx + halfW, wy0, new Color(0.58f, 0.61f, 0.63f));
                }
            }

            // Bolt heads on the near rim of the top flange.
            for (int i = 0; i < 9; i++)
            {
                float a = Mathf.PI * (0.08f + (0.84f * i / 8f));
                int bx = cx + Mathf.RoundToInt(Mathf.Cos(a) * rx * 0.88f);
                int by = topY + Mathf.RoundToInt(Mathf.Sin(a) * ry * 0.88f);
                Set(pixels, bx, by, new Color(0.82f, 0.84f, 0.87f));
                Set(pixels, bx + 1, by, new Color(0.66f, 0.68f, 0.71f));
                Set(pixels, bx, by + 1, new Color(0.52f, 0.54f, 0.57f));
            }

            Outline(pixels, cx - 36, topY - 11, cx + 36, bottomY + 11, new Color(0.13f, 0.15f, 0.17f));
            return Finish(pixels);
        }

        // ─── M-06 shelf: an arc deck seen from above ──────────────────────────

        private static Texture2D DrawShelf()
        {
            var pixels = NewCanvas(new Color(0f, 0f, 0f, 0f));
            const int cx = Size / 2;
            const int cy = 10;
            const float outer = 40f;
            const float inner = 24f;
            const float from = 52f * Mathf.Deg2Rad;
            const float to = 128f * Mathf.Deg2Rad;

            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    float dx = x - cx;
                    float dy = y - cy;
                    float r = Mathf.Sqrt((dx * dx) + (dy * dy));
                    if (r < inner || r > outer)
                    {
                        continue;
                    }

                    float angle = Mathf.Atan2(dy, dx);
                    if (angle < from || angle > to)
                    {
                        continue;
                    }

                    // Brushed deck: brighter toward the wall, darker at the free edge.
                    float t = (r - inner) / (outer - inner);
                    float shade = 0.56f + (0.16f * t);
                    var color = new Color(0.70f * shade, 0.71f * shade, 0.72f * shade);

                    // Dark trim along both curved edges.
                    if (r < inner + 1.6f || r > outer - 1.6f)
                    {
                        color = new Color(0.20f * shade, 0.21f * shade, 0.23f * shade);
                    }

                    // Radial panel seams.
                    float a = angle * Mathf.Rad2Deg;
                    if (Mathf.Abs(Mathf.Repeat(a - 90f + 14f, 28f) - 14f) < 1.2f)
                    {
                        color *= 0.62f;
                    }

                    // Bolt heads near the wall rail.
                    for (int b = 0; b < 5; b++)
                    {
                        float ba = Mathf.Lerp(from + 0.18f, to - 0.18f, b / 4f);
                        float bx = cx + (Mathf.Cos(ba) * (outer - 4f));
                        float by = cy + (Mathf.Sin(ba) * (outer - 4f));
                        float bd = Mathf.Sqrt(((x - bx) * (x - bx)) + ((y - by) * (y - by)));
                        if (bd < 1.6f)
                        {
                            color = new Color(0.86f, 0.87f, 0.89f);
                        }
                    }

                    Set(pixels, x, y, color);
                }
            }

            // A dark cut line where the central hole is, so the arc reads as a ledge.
            for (int angle = 52; angle <= 128; angle++)
            {
                float a = angle * Mathf.Deg2Rad;
                int hx = cx + Mathf.RoundToInt(Mathf.Cos(a) * inner);
                int hy = cy + Mathf.RoundToInt(Mathf.Sin(a) * inner);
                Set(pixels, hx, hy, new Color(0.11f, 0.12f, 0.14f, 0.85f));
            }

            return Finish(pixels);
        }

        // ─── M-07 floor: a circular deck with a keyhole hatch at the top ─────

        private static Texture2D DrawFloor()
        {
            var pixels = NewCanvas(new Color(0f, 0f, 0f, 0f));
            const int cx = Size / 2;
            const int cy = Size / 2;
            const float outer = 38f;
            const float hole = 8f;
            const float center = outer - (1.15f * hole);
            const int bolts = 10;

            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    float dx = x - cx;
                    float dy = y - cy;
                    float r = Mathf.Sqrt((dx * dx) + (dy * dy));
                    if (r > outer)
                    {
                        continue;
                    }

                    // Local hatch coordinates: +u points at the wall (up).
                    float u = -dy;
                    float v = dx;
                    float hx = u - center;
                    bool inSlot = u >= center && Mathf.Abs(v) <= hole;
                    bool inHead = ((hx * hx) + (v * v)) <= (hole * hole);
                    if (inSlot || inHead)
                    {
                        continue;
                    }

                    bool nearCut = false;
                    float hm = hole + 1.8f;
                    float cm = center - 1.0f;
                    if (u >= cm && Mathf.Abs(v) <= hm)
                    {
                        nearCut = true;
                    }

                    float hxm = u - center;
                    if (((hxm * hxm) + (v * v)) <= (hm * hm))
                    {
                        nearCut = true;
                    }

                    // Satin deck, a little brighter toward the rim.
                    float t = r / outer;
                    float shade = 0.56f + (0.16f * t);
                    var color = new Color(0.70f * shade, 0.71f * shade, 0.72f * shade);

                    // Fine coin grip: staggered dots, low contrast.
                    float rowF = (dy + 48f) * 0.42f;
                    int row = Mathf.FloorToInt(rowF);
                    float du = Mathf.Repeat(((dx + 48f) * 0.42f) + (((row & 1) == 1) ? 0.5f : 0f), 1f) - 0.5f;
                    float dv = Mathf.Repeat(rowF, 1f) - 0.5f;
                    float dot = 1f - Mathf.Clamp01(Mathf.Sqrt((du * du) + (dv * dv)) * 4.2f);
                    color += new Color(0.025f, 0.026f, 0.027f) * (dot * dot);

                    // Dark trim at the rim, with bright bolt heads.
                    if (r > outer - 3.4f)
                    {
                        color = new Color(0.17f, 0.18f, 0.20f);
                    }
                    else if (r > outer - 4.4f)
                    {
                        color = new Color(0.82f, 0.84f, 0.87f);
                    }

                    // Painted band outside the hatch trim.
                    if (nearCut)
                    {
                        color = new Color(0.74f, 0.42f, 0.055f);
                    }

                    for (int b = 0; b < bolts; b++)
                    {
                        float a = (Mathf.PI * 2f * b / bolts) + 0.16f;
                        float bx = cx + (Mathf.Cos(a) * (outer - 4.6f));
                        float by = cy + (Mathf.Sin(a) * (outer - 4.6f));
                        float bd = Mathf.Sqrt(((x - bx) * (x - bx)) + ((y - by) * (y - by)));
                        if (bd < 1.7f)
                        {
                            color = new Color(0.88f, 0.89f, 0.91f);
                        }
                    }

                    Set(pixels, x, y, color);
                }
            }

            // Dark edge around the whole plate, then a bright top-left highlight.
            for (int angle = 0; angle < 360; angle++)
            {
                float a = angle * Mathf.Deg2Rad;
                int ox = cx + Mathf.RoundToInt(Mathf.Cos(a) * outer);
                int oy = cy + Mathf.RoundToInt(Mathf.Sin(a) * outer);
                Set(pixels, ox, oy, new Color(0.12f, 0.13f, 0.15f));
            }

            // The hatch edge itself: a dark cut line so the keyhole reads.
            for (int angle = -90; angle <= 270; angle++)
            {
                float a = angle * Mathf.Deg2Rad;
                int hx = cx + Mathf.RoundToInt(Mathf.Cos(a) * hole);
                int hy = cy - Mathf.RoundToInt((center + (Mathf.Sin(a) * hole)));
                Set(pixels, hx, hy, new Color(0.10f, 0.11f, 0.13f));
            }

            int mouth = Mathf.RoundToInt(Mathf.Sqrt((outer * outer) - (hole * hole)));
            for (int i = 0; i <= Mathf.RoundToInt(mouth - center); i++)
            {
                int y = cy - Mathf.RoundToInt(center + i);
                Set(pixels, cx - Mathf.RoundToInt(hole), y, new Color(0.10f, 0.11f, 0.13f));
                Set(pixels, cx + Mathf.RoundToInt(hole), y, new Color(0.10f, 0.11f, 0.13f));
            }

            return Finish(pixels);
        }

        // ─── M-08 hull cap: a bolted lid seen from above ─────────────────────

        private static Texture2D DrawHullCap()
        {
            var pixels = NewCanvas(new Color(0f, 0f, 0f, 0f));
            const int cx = Size / 2;
            const int cy = Size / 2;
            const float outer = 38f;
            const float boltCircle = 33.5f;
            const int bolts = 16;

            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    float dx = x - cx;
                    float dy = y - cy;
                    float r = Mathf.Sqrt((dx * dx) + (dy * dy));
                    if (r > outer)
                    {
                        continue;
                    }

                    // Satin aluminium plate, slightly brighter toward the rim.
                    float t = r / outer;
                    float shade = 0.62f + (0.12f * t);
                    var color = new Color(0.70f * shade, 0.71f * shade, 0.72f * shade);

                    // Recessed field: a faint dark step inside the bolt band and
                    // the raised bead ring around the hatch well.
                    if (r < boltCircle - 5.5f)
                    {
                        color *= 0.965f;
                    }

                    if (r > 26.5f && r < 27.6f)
                    {
                        color = new Color(0.60f, 0.615f, 0.63f);
                    }

                    // Black rubber seal, steel hatch, boss handle.
                    if (r > 9.6f && r < 11.2f)
                    {
                        color = new Color(0.055f, 0.055f, 0.06f);
                    }
                    else if (r <= 9.6f)
                    {
                        float hatchShade = 0.30f + (0.10f * (1f - (r / 9.6f)));
                        color = new Color(hatchShade, hatchShade * 1.02f, hatchShade * 1.06f);
                    }

                    if (r < 2.2f)
                    {
                        color = new Color(0.46f, 0.47f, 0.49f);
                    }

                    // Rim: dark trim and a bright chamfer line.
                    if (r > outer - 3.2f)
                    {
                        color = new Color(0.18f, 0.19f, 0.21f);
                    }
                    else if (r > outer - 4.2f)
                    {
                        color = new Color(0.82f, 0.84f, 0.87f);
                    }

                    // Bolt heads on the ring's bolt circle.
                    for (int b = 0; b < bolts; b++)
                    {
                        float a = (Mathf.PI * 2f * b / bolts) + 0.12f;
                        float bx = cx + (Mathf.Cos(a) * boltCircle);
                        float by = cy + (Mathf.Sin(a) * boltCircle);
                        float bd = Mathf.Sqrt(((x - bx) * (x - bx)) + ((y - by) * (y - by)));
                        if (bd < 1.6f)
                        {
                            color = new Color(0.87f, 0.88f, 0.90f);
                        }
                        else if (bd < 2.1f)
                        {
                            color = new Color(0.30f, 0.31f, 0.33f);
                        }
                    }

                    Set(pixels, x, y, color);
                }
            }

            // Dark edge around the whole plate.
            for (int angle = 0; angle < 360; angle++)
            {
                float a = angle * Mathf.Deg2Rad;
                int ox = cx + Mathf.RoundToInt(Mathf.Cos(a) * outer);
                int oy = cy + Mathf.RoundToInt(Mathf.Sin(a) * outer);
                Set(pixels, ox, oy, new Color(0.12f, 0.13f, 0.15f));
            }

            return Finish(pixels);
        }

        // ─── M-09 operator chair: front three-quarter silhouette ─────────────

        private static Texture2D DrawChair()
        {
            var pixels = NewCanvas(new Color(0f, 0f, 0f, 0f));

            // Backrest frame: a light shell around a dark padded face.
            FillRect(pixels, 47, 7, 76, 60, new Color(0.62f, 0.64f, 0.67f));
            FillRect(pixels, 50, 10, 73, 57, new Color(0.135f, 0.140f, 0.155f));

            // Five seat-pad blocks on the backrest face, like the model.
            for (int pad = 0; pad < 5; pad++)
            {
                int top = 13 + (pad * 9);
                FillRect(pixels, 52, top, 71, top + 6, new Color(0.185f, 0.190f, 0.210f));
                FillRect(pixels, 52, top + 6, 71, top + 7, new Color(0.085f, 0.090f, 0.100f));
            }

            // Red side status strip and the cyan guide line.
            FillRect(pixels, 67, 18, 69, 27, new Color(0.85f, 0.14f, 0.10f));
            FillRect(pixels, 64, 31, 65, 52, new Color(0.30f, 0.86f, 0.98f));

            // Armrests and their posts (drawn before the seat so they sit behind).
            FillRect(pixels, 26, 45, 49, 52, new Color(0.105f, 0.110f, 0.125f));
            FillRect(pixels, 72, 45, 88, 52, new Color(0.105f, 0.110f, 0.125f));
            FillRect(pixels, 32, 52, 38, 61, new Color(0.42f, 0.44f, 0.47f));
            FillRect(pixels, 75, 52, 80, 60, new Color(0.42f, 0.44f, 0.47f));
            FillRect(pixels, 30, 44, 33, 47, new Color(0.28f, 0.80f, 0.95f));
            FillRect(pixels, 81, 44, 84, 47, new Color(0.28f, 0.80f, 0.95f));

            // Seat: light cushion with a dark front lip.
            FillRect(pixels, 28, 56, 74, 64, new Color(0.70f, 0.71f, 0.73f));
            FillRect(pixels, 28, 63, 74, 67, new Color(0.145f, 0.150f, 0.165f));
            FillRect(pixels, 31, 57, 44, 62, new Color(0.76f, 0.77f, 0.79f));
            FillRect(pixels, 46, 57, 62, 62, new Color(0.68f, 0.69f, 0.71f));

            // Swivel bellows and the pedestal column.
            FillRect(pixels, 44, 67, 56, 70, new Color(0.10f, 0.105f, 0.12f));
            FillRect(pixels, 45, 70, 55, 73, new Color(0.52f, 0.54f, 0.57f));
            FillRect(pixels, 45, 73, 55, 76, new Color(0.10f, 0.105f, 0.12f));
            FillRect(pixels, 45, 76, 55, 79, new Color(0.52f, 0.54f, 0.57f));
            FillRect(pixels, 45, 79, 55, 82, new Color(0.10f, 0.105f, 0.12f));

            // Base plate: a light hexagonal pedestal seen in perspective.
            DrawEllipse(pixels, 50, 86, 23f, 5f, new Color(0.16f, 0.17f, 0.19f));
            DrawEllipse(pixels, 50, 85, 21f, 4.2f, new Color(0.66f, 0.68f, 0.71f));
            DrawEllipse(pixels, 50, 84, 12f, 2.6f, new Color(0.30f, 0.32f, 0.35f));
            FillRect(pixels, 30, 83, 38, 85, new Color(0.28f, 0.80f, 0.95f));
            FillRect(pixels, 62, 83, 70, 85, new Color(0.28f, 0.80f, 0.95f));

            // The silhouette is already dark-edged; no outer rectangle — it would
            // read as a box, not as furniture.
            return Finish(pixels);
        }

        // ─── M-13 flight joystick: three-quarter silhouette ─────────────────

        private static Texture2D DrawJoystick()
        {
            var pixels = NewCanvas(new Color(0f, 0f, 0f, 0f));

            // Base plate seen slightly from above: dark lower lip + light top.
            FillRect(pixels, 18, 70, 78, 88, new Color(0.22f, 0.24f, 0.27f));
            FillRect(pixels, 22, 62, 74, 78, new Color(0.55f, 0.57f, 0.60f));
            FillRect(pixels, 25, 61, 71, 68, new Color(0.68f, 0.70f, 0.73f));
            FillRect(pixels, 18, 74, 22, 88, new Color(0.15f, 0.17f, 0.20f));

            // Dark recessed pit with its raised collar.
            FillRect(pixels, 36, 66, 62, 82, new Color(0.30f, 0.32f, 0.36f));
            FillRect(pixels, 39, 68, 59, 80, new Color(0.035f, 0.038f, 0.048f));
            FillRect(pixels, 38, 67, 60, 69, new Color(0.12f, 0.13f, 0.16f));

            // Shaft rising out of the pit, leaning a little to the right.
            for (int y = 39; y <= 76; y++)
            {
                float t = (76 - y) / 37f;
                int cx = Mathf.RoundToInt(49f + (6f * t));
                int half = Mathf.RoundToInt(4f + (1.5f * t));
                for (int x = cx - half; x <= cx + half; x++)
                {
                    float shade = 0.65f + (0.35f * (1f - Mathf.Abs(x - cx) / (float)(half + 1)));
                    Set(pixels, x, y, new Color(0.10f * shade, 0.11f * shade, 0.13f * shade));
                }
            }

            // Faceted light grip: tapered capsule with a dark band near its foot.
            for (int y = 14; y <= 50; y++)
            {
                float v = (y - 32f) / 18f;                 // -1 top .. +1 bottom
                float width = 9.5f * Mathf.Sqrt(Mathf.Max(0.06f, 1f - (v * v * 0.86f)));
                int cx = Mathf.RoundToInt(56f - (3f * v));
                int half = Mathf.Max(2, Mathf.RoundToInt(width));
                for (int x = cx - half; x <= cx + half; x++)
                {
                    float u = (x - cx) / (float)half;
                    float shade = 0.72f + (0.26f * (1f - Mathf.Abs(u)));
                    Color c = new Color(0.63f * shade, 0.65f * shade, 0.68f * shade);
                    if (y >= 42)
                    {
                        c = new Color(0.16f * shade, 0.17f * shade, 0.20f * shade);
                    }

                    Set(pixels, x, y, c);
                }
            }

            // Small cyan power dot and status ticks on the base.
            FillRect(pixels, 28, 72, 32, 75, new Color(0.25f, 0.86f, 1.0f));
            FillRect(pixels, 64, 72, 68, 74, new Color(0.25f, 0.86f, 1.0f));

            return Finish(pixels);
        }

        private static void FillRect(Color[] pixels, int left, int top, int right, int bottom, Color color)
        {
            for (int y = top; y <= bottom; y++)
            {
                for (int x = left; x <= right; x++)
                {
                    Set(pixels, x, y, color);
                }
            }
        }

        // ─── Separator: solid ribbed disc seen from above ────────────────────

        /// <summary>M-10 fallback icon: two rails, rungs, orange tips, dark brackets.</summary>
        private static Texture2D DrawLadder()
        {
            var pixels = NewCanvas(new Color(0f, 0f, 0f, 0f));
            const int railLeft = (Size / 2) - 15;
            const int railRight = (Size / 2) + 15;
            const int top = Size - 8;
            const int bottom = 8;

            for (int y = bottom; y <= top; y++)
            {
                for (int side = 0; side < 2; side++)
                {
                    int cx = side == 0 ? railLeft : railRight;
                    for (int dx = -3; dx <= 3; dx++)
                    {
                        // Round tube: bright ridge a little off-centre.
                        float t = (dx + 1f) / 4f;
                        float shade = 0.55f + (0.40f * Mathf.Clamp01(1f - (t * t)));
                        var rail = new Color(0.78f * shade, 0.80f * shade, 0.84f * shade);
                        if (y > top - 14 && y < top - 8)
                        {
                            rail = new Color(0.92f * shade, 0.46f * shade, 0.06f * shade);
                        }

                        Set(pixels, cx + dx, y, rail);
                    }
                }
            }

            for (int y = bottom + 10; y < top - 16; y += 11)
            {
                for (int x = railLeft + 3; x <= railRight - 3; x++)
                {
                    Set(pixels, x, y, new Color(0.62f, 0.64f, 0.68f));
                    Set(pixels, x, y + 1, new Color(0.84f, 0.86f, 0.90f));
                    Set(pixels, x, y - 1, new Color(0.34f, 0.36f, 0.40f));
                }
            }

            for (int y = bottom + 18; y < top - 20; y += 33)
            {
                for (int side = 0; side < 2; side++)
                {
                    int cx = side == 0 ? railLeft : railRight;
                    int outward = side == 0 ? -1 : 1;
                    for (int dx = 4; dx <= 9; dx++)
                    {
                        Set(pixels, cx + (outward * dx), y, new Color(0.16f, 0.17f, 0.20f));
                        Set(pixels, cx + (outward * dx), y + 1, new Color(0.16f, 0.17f, 0.20f));
                    }

                    for (int py = -5; py <= 6; py++)
                    {
                        Set(pixels, cx + (outward * 10), y + py, new Color(0.20f, 0.21f, 0.24f));
                        Set(pixels, cx + (outward * 11), y + py, new Color(0.13f, 0.14f, 0.16f));
                    }
                }
            }

            return Finish(pixels);
        }

        private static Texture2D DrawSeparator()
        {
            var pixels = NewCanvas(new Color(0f, 0f, 0f, 0f));
            int cx = Size / 2;
            int cy = Size / 2;
            const float outer = 36f;
            const float hub = 5f;
            const int ribs = 12;

            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    float dx = x - cx;
                    float dy = y - cy;
                    float r = Mathf.Sqrt((dx * dx) + (dy * dy));
                    if (r > outer)
                    {
                        continue;
                    }

                    float shade = 0.72f + (0.28f * (dy / outer));
                    var color = new Color(0.15f * shade, 0.16f * shade, 0.18f * shade);

                    // Concentric frames.
                    if (Mathf.Abs(r - 30f) < 1f || Mathf.Abs(r - 22f) < 1f || Mathf.Abs(r - 14f) < 1f)
                    {
                        color = new Color(0.32f, 0.34f, 0.38f) * shade;
                    }

                    // Radial stringers.
                    float angle = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg;
                    const float step = 360f / ribs;
                    float phase = Mathf.Repeat(angle, step);
                    if (r > hub && r < 30f && (phase < 2.5f || phase > step - 2.5f))
                    {
                        color = new Color(0.27f, 0.29f, 0.33f) * shade;
                    }

                    Set(pixels, x, y, color);
                }
            }

            // Hub.
            DrawEllipse(pixels, cx, cy, hub, hub, new Color(0.42f, 0.45f, 0.50f));

            // Flange bolts.
            for (int i = 0; i < 12; i++)
            {
                float a = (2f * Mathf.PI * i) / 12f;
                int bx = cx + Mathf.RoundToInt(Mathf.Cos(a) * 31.5f);
                int by = cy + Mathf.RoundToInt(Mathf.Sin(a) * 31.5f);
                Set(pixels, bx, by, new Color(0.60f, 0.63f, 0.69f));
            }

            // Outer rim.
            for (int angle = 0; angle < 360; angle++)
            {
                float a = angle * Mathf.Deg2Rad;
                int ox = cx + Mathf.RoundToInt(Mathf.Cos(a) * outer);
                int oy = cy + Mathf.RoundToInt(Mathf.Sin(a) * outer);
                Set(pixels, ox, oy, new Color(0.66f, 0.70f, 0.76f));
            }

            return Finish(pixels);
        }

        // ─── Engine: RS-25 nozzle, front view ────────────────────────────────

        private static Texture2D DrawEngine()
        {
            var pixels = NewCanvas(new Color(0f, 0f, 0f, 0f));
            int top = 10;
            int bottom = 86;
            int centerX = Size / 2;

            // Bell: width grows from the chamber (top) to the exit plane (bottom).
            for (int y = top; y <= bottom; y++)
            {
                float v = (y - top) / (float)(bottom - top);          // 0..1
                int halfWidth = Mathf.RoundToInt(Mathf.Lerp(9f, 30f, Mathf.Pow(v, 0.72f)));
                for (int x = centerX - halfWidth; x <= centerX + halfWidth; x++)
                {
                    float t = (x - centerX) / (float)halfWidth;
                    float shade = 0.62f + (0.38f * Mathf.Cos(t * Mathf.PI * 0.5f));
                    var color = new Color(0.78f * shade, 0.76f * shade, 0.74f * shade);
                    Set(pixels, x, y, color);
                }
            }

            // Turbopump block and chamber on top.
            for (int y = 2; y < top + 6; y++)
            {
                for (int x = centerX - 8; x <= centerX + 8; x++)
                {
                    Set(pixels, x, y, new Color(0.55f, 0.57f, 0.60f));
                }
            }

            // RS-25 red band near the exit and dark ribs.
            for (int x = centerX - 27; x <= centerX + 27; x++)
            {
                Set(pixels, x, bottom - 10, new Color(0.75f, 0.16f, 0.12f));
                Set(pixels, x, bottom - 9, new Color(0.60f, 0.12f, 0.10f));
            }

            for (int rib = 0; rib < 3; rib++)
            {
                float v = 0.35f + (rib * 0.2f);
                int y = top + Mathf.RoundToInt((bottom - top) * v);
                int halfWidth = Mathf.RoundToInt(Mathf.Lerp(9f, 30f, Mathf.Pow(v, 0.72f)));
                for (int x = centerX - halfWidth; x <= centerX + halfWidth; x++)
                {
                    if (((x + Size) % 6) == 0)
                    {
                        Set(pixels, x, y, new Color(0.42f, 0.40f, 0.38f));
                    }
                }
            }

            // Dark nozzle exit.
            for (int x = centerX - 28; x <= centerX + 28; x++)
            {
                Set(pixels, x, bottom + 1, new Color(0.16f, 0.15f, 0.14f));
            }

            return Finish(pixels);
        }

        // ─── M-12 wall television: curved flat panel, front view ─────────────

        private static Texture2D DrawTv()
        {
            var pixels = NewCanvas(new Color(0f, 0f, 0f, 0f));
            int left = 9;
            int right = 86;
            int top = 24;
            int bottom = 70;

            // Curved housing: the top and bottom edges bow slightly like the
            // bent panel, the sides are darker anodised graphite.
            for (int x = left; x <= right; x++)
            {
                float t = (x - ((left + right) * 0.5f)) / ((right - left) * 0.5f);
                int bow = Mathf.RoundToInt(3f * (1f - (t * t)));
                for (int y = top - bow; y <= bottom + bow; y++)
                {
                    float v = (y - top) / (float)(bottom - top);
                    float shade = 0.85f + (0.25f * Mathf.Cos((t * Mathf.PI) * 0.5f));
                    var c = new Color(0.085f * shade, 0.095f * shade, 0.110f * shade);
                    if (y <= top - bow + 1 || y >= bottom + bow - 1 || x <= left + 1 || x >= right - 1)
                    {
                        c = new Color(0.24f, 0.26f, 0.29f);
                    }

                    Set(pixels, x, y, c);
                }
            }

            // Satin chamfer line and glossy bezel.
            for (int x = left + 3; x <= right - 3; x++)
            {
                float t = (x - ((left + right) * 0.5f)) / ((right - left) * 0.5f);
                int bow = Mathf.RoundToInt(3f * (1f - (t * t)));
                Set(pixels, x, top - bow + 3, new Color(0.46f, 0.49f, 0.53f));
                Set(pixels, x, bottom + bow - 3, new Color(0.32f, 0.34f, 0.37f));
            }

            // Screen glass.
            int sl = 14;
            int sr = 81;
            int st = 29;
            int sb = 64;
            for (int y = st; y <= sb; y++)
            {
                for (int x = sl; x <= sr; x++)
                {
                    float u = (x - sl) / (float)(sr - sl);
                    float v = (y - st) / (float)(sb - st);
                    var c = Color.Lerp(new Color(0.025f, 0.045f, 0.060f), new Color(0.045f, 0.095f, 0.115f), v);
                    if (((x - sl) % 12) == 0 || ((y - st) % 12) == 0)
                    {
                        c = Color.Lerp(c, new Color(0.10f, 0.28f, 0.34f), 0.55f);
                    }

                    Set(pixels, x, y, c);
                }
            }

            // Mini telemetry panels on the display.
            FillTvRect(pixels, sl + 3, st + 3, 20, 14, new Color(0.045f, 0.085f, 0.105f));
            FillTvRect(pixels, sl + 5, st + 5, 12, 2, new Color(0.28f, 0.76f, 0.88f));
            FillTvRect(pixels, sl + 5, st + 9, 15, 1, new Color(0.15f, 0.38f, 0.46f));
            FillTvRect(pixels, sl + 5, st + 12, 13, 1, new Color(0.15f, 0.38f, 0.46f));

            FillTvRect(pixels, sl + 27, st + 3, 22, 14, new Color(0.045f, 0.085f, 0.105f));
            FillTvRect(pixels, sl + 27, st + 3, 22, 1, new Color(0.15f, 0.38f, 0.46f));
            FillTvRect(pixels, sl + 27, st + 16, 22, 1, new Color(0.15f, 0.38f, 0.46f));
            FillTvRect(pixels, sl + 36, st + 7, 4, 4, new Color(0.66f, 0.93f, 0.98f));
            FillTvRect(pixels, sl + 30, st + 14, 6, 1, new Color(0.28f, 0.76f, 0.88f));

            FillTvRect(pixels, sl + 52, st + 4, 12, 12, new Color(0.045f, 0.085f, 0.105f));
            FillTvRect(pixels, sl + 54, st + 6, 7, 2, new Color(0.28f, 0.76f, 0.88f));
            FillTvRect(pixels, sl + 54, st + 10, 8, 1, new Color(0.15f, 0.38f, 0.46f));
            FillTvRect(pixels, sl + 54, st + 13, 5, 1, new Color(0.15f, 0.38f, 0.46f));

            FillTvRect(pixels, sl + 3, st + 21, 61, 10, new Color(0.045f, 0.085f, 0.105f));
            FillTvRect(pixels, sl + 5, st + 25, 10, 3, new Color(0.28f, 0.76f, 0.88f));
            FillTvRect(pixels, sl + 18, st + 25, 6, 3, new Color(0.15f, 0.38f, 0.46f));
            FillTvRect(pixels, sl + 27, st + 25, 14, 3, new Color(0.15f, 0.38f, 0.46f));
            FillTvRect(pixels, sl + 44, st + 25, 18, 3, new Color(0.28f, 0.76f, 0.88f));

            // Cyan accent bar and power dot on the bottom bezel.
            FillTvRect(pixels, 40, sb + 2, 16, 1, new Color(0.30f, 0.85f, 0.97f));
            FillTvRect(pixels, sr - 5, sb + 2, 2, 2, new Color(0.45f, 0.92f, 1f));

            // Small wall shadow line under the panel.
            for (int x = left + 4; x <= right - 4; x++)
            {
                float t = (x - ((left + right) * 0.5f)) / ((right - left) * 0.5f);
                int bow = Mathf.RoundToInt(3f * (1f - (t * t)));
                Set(pixels, x, bottom + bow + 1, new Color(0f, 0f, 0f, 0.35f));
            }

            return Finish(pixels);
        }

        private static void FillTvRect(Color[] pixels, int x, int y, int w, int h, Color color)
        {
            for (int yy = y; yy < y + h; yy++)
            {
                for (int xx = x; xx < x + w; xx++)
                {
                    Set(pixels, xx, yy, color);
                }
            }
        }

        // ─── Primitives ──────────────────────────────────────────────────────

        private static Color[] NewCanvas(Color fill)
        {
            var pixels = new Color[Size * Size];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = fill;
            }

            return pixels;
        }

        private static void Set(Color[] pixels, int x, int y, Color color)
        {
            if (x < 0 || y < 0 || x >= Size || y >= Size)
            {
                return;
            }

            int index = ((Size - 1 - y) * Size) + x;
            pixels[index] = color;
        }

        private static void DrawEllipse(Color[] pixels, int cx, int cy, float rx, float ry, Color color)
        {
            for (int y = Mathf.FloorToInt(cy - ry); y <= Mathf.CeilToInt(cy + ry); y++)
            {
                for (int x = Mathf.FloorToInt(cx - rx); x <= Mathf.CeilToInt(cx + rx); x++)
                {
                    float nx = (x - cx) / rx;
                    float ny = (y - cy) / ry;
                    if ((nx * nx) + (ny * ny) <= 1f)
                    {
                        Set(pixels, x, y, color);
                    }
                }
            }
        }

        private static void Outline(Color[] pixels, int left, int top, int right, int bottom, Color color)
        {
            for (int x = left; x <= right; x++)
            {
                Set(pixels, x, top, color);
                Set(pixels, x, bottom, color);
            }

            for (int y = top; y <= bottom; y++)
            {
                Set(pixels, left, y, color);
                Set(pixels, right, y, color);
            }
        }

        private static Texture2D Finish(Color[] pixels)
        {
            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            texture.SetPixels(pixels);
            texture.Apply();
            return texture;
        }
    }
}
