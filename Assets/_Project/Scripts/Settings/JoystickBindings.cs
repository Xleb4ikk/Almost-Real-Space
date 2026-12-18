using System;
using UnityEngine;

namespace Galilego.Universe
{
    /// <summary>
    /// The M-13 joystick's six attitude key bindings. They are a profile of
    /// their own (not the rebindable GameAction table): pressing Alt while
    /// seated in a chair shows six spots around the lever, clicking one and
    /// pressing a key assigns it here, and while seated those six keys move the
    /// lever / command the ship.
    ///
    /// Slot order: 0 pitch + (nose up), 1 pitch − (nose down), 2 yaw right,
    /// 3 yaw left, 4 roll right (twist clockwise), 5 roll left. The keys are
    /// stored per slot in PlayerPrefs so the player's setup survives restarts.
    /// </summary>
    public static class JoystickBindings
    {
        public const int SlotCount = 6;

        public const int PitchUp = 0;
        public const int PitchDown = 1;
        public const int YawRight = 2;
        public const int YawLeft = 3;
        public const int RollRight = 4;
        public const int RollLeft = 5;

        /// <summary>Axis titles shown over the six spots around the lever.</summary>
        public static readonly string[] SlotTitles =
        {
            "Тангаж +", "Тангаж −", "Рыскание →", "Рыскание ←", "Крен вправо", "Крен влево"
        };

        /// <summary>Plain-language direction of each spot.</summary>
        public static readonly string[] SlotDirections =
        {
            "вверх", "вниз", "вправо", "влево", "вращение вправо", "вращение влево"
        };

        /// <summary>Default keys: arrows for pitch/yaw, PageUp/PageDown for roll.</summary>
        public static readonly KeyCode[] DefaultKeys =
        {
            KeyCode.UpArrow, KeyCode.DownArrow, KeyCode.RightArrow, KeyCode.LeftArrow,
            KeyCode.PageUp, KeyCode.PageDown
        };

        private const string PrefPrefix = "galilego.joystick.key.";

        private static KeyCode[] keys;
        private static bool loaded;

        public static event Action Changed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            keys = null;
            loaded = false;
            Changed = null;
        }

        private static void Ensure()
        {
            if (keys == null)
            {
                keys = new KeyCode[SlotCount];
                loaded = false;
            }

            if (loaded)
            {
                return;
            }

            loaded = true;
            for (int i = 0; i < SlotCount; i++)
            {
                keys[i] = DefaultKeys[i];
                string saved = PlayerPrefs.GetString(PrefPrefix + i, string.Empty);
                if (!string.IsNullOrEmpty(saved) && Enum.TryParse(saved, out KeyCode code)
                    && IsBindable(code))
                {
                    keys[i] = code;
                }
            }
        }

        public static bool IsBindable(KeyCode key)
        {
            return key != KeyCode.None
                && key != KeyCode.Escape
                && key != KeyCode.LeftAlt && key != KeyCode.RightAlt
                && key != KeyCode.LeftShift && key != KeyCode.RightShift
                && key != KeyCode.LeftControl && key != KeyCode.RightControl
                && key != KeyCode.LeftCommand && key != KeyCode.RightCommand
                && key != KeyCode.LeftWindows && key != KeyCode.RightWindows;
        }

        public static KeyCode Get(int slot)
        {
            if (slot < 0 || slot >= SlotCount)
            {
                return KeyCode.None;
            }

            Ensure();
            return keys[slot];
        }

        /// <summary>
        /// Assign a key to one of the six spots. The same key cannot serve two
        /// spots: another slot holding it is cleared. Reserved modifiers, Alt and
        /// Esc are refused (false).
        /// </summary>
        public static bool Set(int slot, KeyCode key)
        {
            if (slot < 0 || slot >= SlotCount || !IsBindable(key))
            {
                return false;
            }

            Ensure();
            for (int i = 0; i < SlotCount; i++)
            {
                if (i != slot && keys[i] == key)
                {
                    keys[i] = KeyCode.None;
                    PlayerPrefs.SetString(PrefPrefix + i, keys[i].ToString());
                }
            }

            keys[slot] = key;
            PlayerPrefs.SetString(PrefPrefix + slot, key.ToString());
            PlayerPrefs.Save();
            Changed?.Invoke();
            return true;
        }

        public static void ResetSlot(int slot)
        {
            if (slot < 0 || slot >= SlotCount)
            {
                return;
            }

            Ensure();
            KeyCode key = DefaultKeys[slot];
            for (int i = 0; i < SlotCount; i++)
            {
                if (i != slot && keys[i] == key)
                {
                    keys[i] = KeyCode.None;
                    PlayerPrefs.SetString(PrefPrefix + i, keys[i].ToString());
                }
            }

            keys[slot] = key;
            PlayerPrefs.SetString(PrefPrefix + slot, key.ToString());
            PlayerPrefs.Save();
            Changed?.Invoke();
        }

        public static void ResetAll()
        {
            Ensure();
            for (int i = 0; i < SlotCount; i++)
            {
                keys[i] = DefaultKeys[i];
                PlayerPrefs.SetString(PrefPrefix + i, keys[i].ToString());
            }

            PlayerPrefs.Save();
            Changed?.Invoke();
        }

        /// <summary>Player-facing key label (Russian for the special keys, the key name otherwise).</summary>
        public static string Display(KeyCode key)
        {
            switch (key)
            {
                case KeyCode.None: return "—";
                case KeyCode.UpArrow: return "Стрелка вверх";
                case KeyCode.DownArrow: return "Стрелка вниз";
                case KeyCode.LeftArrow: return "Стрелка влево";
                case KeyCode.RightArrow: return "Стрелка вправо";
                case KeyCode.PageUp: return "Page Up";
                case KeyCode.PageDown: return "Page Down";
                case KeyCode.Space: return "Пробел";
                case KeyCode.Return: return "Enter";
                case KeyCode.Tab: return "Tab";
                case KeyCode.Backspace: return "Backspace";
                case KeyCode.Delete: return "Delete";
                case KeyCode.Insert: return "Insert";
                case KeyCode.Home: return "Home";
                case KeyCode.End: return "End";
                case KeyCode.LeftShift: return "L Shift";
                case KeyCode.RightShift: return "R Shift";
                case KeyCode.LeftControl: return "L Ctrl";
                case KeyCode.RightControl: return "R Ctrl";
                case KeyCode.LeftAlt: return "L Alt";
                case KeyCode.RightAlt: return "R Alt";
            }

            string name = key.ToString();
            if (name.StartsWith("Alpha", StringComparison.Ordinal))
            {
                return name.Substring(5);
            }

            if (name.StartsWith("Keypad", StringComparison.Ordinal))
            {
                return "Num " + name.Substring(6);
            }

            return name;
        }

        public static string DisplaySlot(int slot)
        {
            return Display(Get(slot));
        }
    }
}
