using UnityEngine;

namespace Galilego.Tablet
{
    /// <summary>
    /// Palette of the navigation tablet: a neutral graphite instrument plate, bone-white
    /// type and a small set of COLOURS THAT MEAN SOMETHING (the same rule as aviation
    /// and NASA displays: colour carries state, not decoration).
    ///
    ///   ice     <see cref="Main"/>    the craft: its coast path, selected / active controls
    ///   pink    <see cref="Plan"/>    the planned trajectory after the maneuvers (aviation "magenta")
    ///   orange  <see cref="Thrust"/>  the engine is firing
    ///   amber   <see cref="Warn"/>    caution (ground impact, not enough fuel, stale forecast)
    ///   red     <see cref="Danger"/>  a plan error that needs fixing (maneuver order)
    ///
    /// The accent was checked for colour-vision deficiency (OKLab ΔE ≥ 8 against the map
    /// surface <see cref="Bg"/> under protan/deutan simulation) and is deliberately less
    /// saturated than a CRT cyan: this is a cold graphite panel, not a neon dashboard.
    /// The other tablet (<see cref="TabletTheme"/>) keeps its own palette.
    /// The same values are mirrored in NavTablet.uss (":root" variables of the .dev element).
    /// </summary>
    public static class NavTheme
    {
        // Surfaces
        public static readonly Color32 Bg = new Color32(5, 12, 13, 255);           // #050C0D
        public static readonly Color32 PanelBg = new Color32(11, 23, 24, 255);     // #0B1718
        public static readonly Color32 Raised = new Color32(18, 35, 36, 255);      // #122324

        // Lines and text
        public static readonly Color32 Line = new Color32(30, 59, 58, 255);        // #1E3B3A
        public static readonly Color32 LineHi = new Color32(47, 92, 88, 255);      // #2F5C58
        public static readonly Color32 OrbitMid = new Color32(95, 138, 130, 255);  // #5F8A82
        public static readonly Color32 Dim = new Color32(127, 158, 152, 255);      // #7F9E98
        public static readonly Color32 Text = new Color32(205, 230, 222, 255);     // #CDE6DE
        public static readonly Color32 Bright = new Color32(238, 251, 246, 255);   // #EEFBF6

        // Meaning
        public static readonly Color32 Main = new Color32(95, 230, 210, 255);      // #5FE6D2
        public static readonly Color32 History = new Color32(110, 150, 166, 255);  // #6E96A6
        public static readonly Color32 Plan = new Color32(219, 140, 240, 255);     // #DB8CF0
        public static readonly Color32 Thrust = new Color32(245, 154, 46, 255);    // #F59A2E
        public static readonly Color32 Warn = new Color32(240, 220, 114, 255);     // #F0DC72
        public static readonly Color32 WarnDim = new Color32(90, 80, 34, 255);     // #5A5022
        public static readonly Color32 Danger = new Color32(242, 87, 87, 255);     // #F25757

        // Plotting sheet over the map: a polar graticule, faint enough to stay behind the orbits.
        public static readonly Color32 Grid = new Color32(130, 175, 168, 7);
        public static readonly Color32 GridTick = new Color32(130, 175, 168, 16);

        // Transfer-window map (porkchop): one hue, best window brightest.
        public static readonly Color32 HeatBest = new Color32(214, 255, 244, 255);
        public static readonly Color32 HeatMid = new Color32(52, 176, 160, 255);
        public static readonly Color32 HeatWorst = new Color32(10, 30, 30, 255);

        /// <summary>Three-stop ramp: best (t = 0) → mid → worst (t = 1).</summary>
        public static Color32 Heat(float t)
        {
            t = Mathf.Clamp01(t);
            return t < 0.5f
                ? Color32.Lerp(HeatBest, HeatMid, t * 2f)
                : Color32.Lerp(HeatMid, HeatWorst, (t - 0.5f) * 2f);
        }
    }
}
