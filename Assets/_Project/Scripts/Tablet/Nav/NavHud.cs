using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Galilego.Tablet
{
    /// <summary>
    /// What the map HUD says, as data. The map bitmap no longer carries any HUD text in the
    /// full-screen overlay: the renderer fills this object and <see cref="NavTabletView"/> shows it
    /// with vector UI text in reserved map corners. That way the HUD is crisp at any resolution
    /// and can never be painted under another window.
    /// </summary>
    public sealed class NavHud
    {
        /// <summary>One legend row: a line sample and its caption.</summary>
        public struct LegendItem
        {
            public string Text;
            public Color32 Color;
            public bool Dashed;
            public bool Warn;
        }

        /// <summary>The map shows the terrain of the dominant body (readouts instead of a legend).</summary>
        public bool Surface;

        /// <summary>"Рельеф: Terra" in surface view, empty otherwise.</summary>
        public string Title = string.Empty;

        public readonly List<LegendItem> Legend = new List<LegendItem>();
        public readonly List<string> Readouts = new List<string>();

        /// <summary>Status line from the map model ("удар через…", "аппарат стоит"…).</summary>
        public string Note = string.Empty;

        public bool NoteWarn;

        /// <summary>The turntable elevation, degrees; <see cref="ShowTilt"/> is false in surface view.</summary>
        public int TiltDegrees;

        public bool ShowTilt;

        /// <summary>"Верх" for the orbit map (north of the frame is up), "Север" for terrain.</summary>
        public string NorthLabel = "Верх";

        /// <summary>Scale bar caption ("1 200 км") and its length as a fraction of the map width.</summary>
        public string ScaleText = string.Empty;

        public float ScaleFraction;

        private static readonly HashSet<string> Acronyms = new HashSet<string> { "ИСК", "СК", "ДВ", "АП", "ПР" };

        /// <summary>
        /// The simulation produces ALL-CAPS status strings for the bitmap font. The UI shows them in
        /// sentence case (all-caps Cyrillic is slow to read); Latin tokens (N-BODY, AGL, ΔV) and
        /// acronyms keep their form.
        /// </summary>
        public static string Sentence(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(text.Length);
            bool first = true;
            int i = 0;
            while (i < text.Length)
            {
                if (!char.IsLetter(text[i]))
                {
                    sb.Append(text[i]);
                    i++;
                    continue;
                }

                int j = i;
                while (j < text.Length && (char.IsLetterOrDigit(text[j]) || text[j] == '-'))
                {
                    j++;
                }

                string word = text.Substring(i, j - i);
                bool latin = false;
                for (int k = 0; k < word.Length; k++)
                {
                    if (word[k] >= 'A' && word[k] <= 'Z')
                    {
                        latin = true;
                        break;
                    }
                }

                if (latin || Acronyms.Contains(word))
                {
                    sb.Append(word);
                }
                else
                {
                    string lower = word.ToLowerInvariant();
                    sb.Append(first ? char.ToUpperInvariant(lower[0]) + lower.Substring(1) : lower);
                }

                first = false;
                i = j;
            }

            return sb.ToString();
        }

        public void Clear()
        {
            Surface = false;
            Title = string.Empty;
            Legend.Clear();
            Readouts.Clear();
            Note = string.Empty;
            NoteWarn = false;
            TiltDegrees = 0;
            ShowTilt = false;
            NorthLabel = "Верх";
            ScaleText = string.Empty;
            ScaleFraction = 0f;
        }
    }
}
