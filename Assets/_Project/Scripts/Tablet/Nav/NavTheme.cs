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
        public static readonly Color32 Bg = new Color32(5, 7, 10, 255);            // #05070A map canvas
        public static readonly Color32 PanelBg = new Color32(12, 16, 22, 255);     // #0C1016 window plates, panels
        public static readonly Color32 Raised = new Color32(20, 26, 34, 255);      // #141A22 keys, selected rows

        // Lines and text
        public static readonly Color32 Line = new Color32(30, 37, 47, 255);        // #1E252F hairlines, far orbits
        public static readonly Color32 LineHi = new Color32(50, 60, 73, 255);      // #323C49 planet orbits
        public static readonly Color32 OrbitMid = new Color32(105, 119, 136, 255); // #697788 moon orbits
        public static readonly Color32 Dim = new Color32(134, 146, 160, 255);      // #8692A0 secondary text (6:1 on the plate)
        public static readonly Color32 Text = new Color32(236, 239, 243, 255);     // #ECEFF3 primary text
        public static readonly Color32 Bright = new Color32(250, 251, 253, 255);   // #FAFBFD emphasis

        // Meaning
        public static readonly Color32 Main = new Color32(103, 199, 220, 255);     // #67C7DC craft / active
        public static readonly Color32 History = new Color32(124, 147, 166, 255);  // #7C93A6 where the craft has been
        public static readonly Color32 Plan = new Color32(217, 135, 176, 255);     // #D987B0 planned path
        public static readonly Color32 Thrust = new Color32(221, 138, 69, 255);    // #DD8A45 engine firing
        public static readonly Color32 Warn = new Color32(227, 180, 94, 255);      // #E3B45E caution
        public static readonly Color32 WarnDim = new Color32(92, 74, 38, 255);     // #5C4A26 hatch over budget
        public static readonly Color32 Danger = new Color32(222, 107, 96, 255);    // #DE6B60 error

        // Plotting sheet over the map: a polar graticule, faint enough to stay behind the orbits.
        public static readonly Color32 Grid = new Color32(150, 165, 180, 7);
        public static readonly Color32 GridTick = new Color32(150, 165, 180, 16);

        // Transfer-window map (porkchop): one hue, best window brightest.
        public static readonly Color32 HeatBest = new Color32(206, 238, 248, 255);
        public static readonly Color32 HeatMid = new Color32(78, 162, 196, 255);
        public static readonly Color32 HeatWorst = new Color32(20, 32, 44, 255);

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
