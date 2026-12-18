using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Galilego.Universe
{
    /// <summary>
    /// Game input. Keys are asked by ACTION (GameAction), not by physical key: the
    /// action → key table lives in KeyBindings and is edited in the settings menu.
    /// While the settings menu is open every gameplay query returns "nothing pressed",
    /// so no system (flight, builder, throttle, warp) has to know about the menu.
    /// The new Input System is used when active (ENABLE_INPUT_SYSTEM), with a legacy
    /// fallback. Needed because with Active Input Handling = Both the old mouse
    /// module spams "Screen position out of view frustum" while the cursor is locked.
    /// </summary>
    internal static class PlayerInput
    {
        private const float DoubleTapWindowSeconds = 0.3f;

        private static bool[] tapIsDown;
        private static float[] tapLastPress;

        /// <summary>The settings menu consumed Esc on this frame (opened or closed itself).</summary>
        public static int EscapeConsumedFrame = -1;

        private static bool Blocked
        {
            get { return SettingsMenu.IsOpen || TimeControlPanel.BlocksInput; }
        }

        /// <summary>A menu that owns input is open: gameplay queries return "nothing".</summary>
        public static bool IsBlocked
        {
            get { return Blocked; }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            tapIsDown = null;
            tapLastPress = null;
            EscapeConsumedFrame = -1;
        }

        /// <summary>
        /// Gameplay action queries yield while the joystick Alt binding mode is open:
        /// pressing a key there must bind it, not fire the normal flight/builder action
        /// it happens to share. Raw pointer/Alt/capture queries below stay live.
        /// </summary>
        private static bool ActionsBlocked
        {
            get { return Blocked || JoystickLever.SetupModeActive; }
        }

        public static bool Held(GameAction action)
        {
            return !ActionsBlocked && KeyBindings.Held(action);
        }

        public static bool Down(GameAction action)
        {
            return !ActionsBlocked && KeyBindings.Down(action);
        }

        public static bool Up(GameAction action)
        {
            return !ActionsBlocked && KeyBindings.Up(action);
        }

        /// <summary>Double tap on an action's key: Jump — jetpack, Sprint — hover.</summary>
        public static bool DoubleDown(GameAction action)
        {
            if (tapIsDown == null)
            {
                tapIsDown = new bool[ActionTable.Count];
                tapLastPress = new float[ActionTable.Count];
                for (int i = 0; i < tapLastPress.Length; i++)
                {
                    tapLastPress[i] = float.NegativeInfinity;
                }
            }

            int index = (int)action;
            return TrackDoubleTap(ref tapIsDown[index], ref tapLastPress[index],
                Held(action), Down(action), Up(action));
        }

        /// <summary>Esc for gameplay (leave a screen, close a window). Not while the menu is open or just used it.</summary>
        public static bool EscapeDown()
        {
            return !Blocked && EscapeConsumedFrame != Time.frameCount && RawEscapeDown();
        }

        /// <summary>Esc with no filtering — only the settings menu itself uses it.</summary>
        public static bool RawEscapeDown()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;
            return keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Escape);
#endif
        }

        /// <summary>
        /// Either Alt pressed this frame (the joystick key-binding setup toggle
        /// while seated). Respects the menu gate.
        /// </summary>
        public static bool AltDown()
        {
            if (Blocked)
            {
                return false;
            }

#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;
            return keyboard != null
                && (keyboard.leftAltKey.wasPressedThisFrame || keyboard.rightAltKey.wasPressedThisFrame);
#else
            return Input.GetKeyDown(KeyCode.LeftAlt) || Input.GetKeyDown(KeyCode.RightAlt);
#endif
        }

        /// <summary>Right mouse button (the joystick grab gesture), respecting the menu gate.</summary>
        public static bool MouseRightDown()
        {
            if (Blocked)
            {
                return false;
            }

#if ENABLE_INPUT_SYSTEM
            Mouse mouse = Mouse.current;
            return mouse != null && mouse.rightButton.wasPressedThisFrame;
#else
            return Input.GetMouseButtonDown(1);
#endif
        }

        public static bool MouseRightHeld()
        {
            if (Blocked)
            {
                return false;
            }

#if ENABLE_INPUT_SYSTEM
            Mouse mouse = Mouse.current;
            return mouse != null && mouse.rightButton.isPressed;
#else
            return Input.GetMouseButton(1);
#endif
        }

        /// <summary>Held state of a key outside the GameAction table (joystick bindings).</summary>
        public static bool HeldKey(KeyCode key)
        {
            return !Blocked && JoystickBindings.IsBindable(key) && KeyBindings.RawHeld(key);
        }

        /// <summary>Pressed-this-frame state of a key outside the GameAction table.</summary>
        public static bool DownKey(KeyCode key)
        {
            return !Blocked && JoystickBindings.IsBindable(key) && KeyBindings.RawDown(key);
        }

        /// <summary>
        /// Any newly pressed keyboard key this frame, for the joystick's "press a
        /// key to bind" capture. Modifiers used as chords, Alt and Esc are skipped.
        /// </summary>
        public static bool TryCaptureKeyDown(out KeyCode key)
        {
            key = KeyCode.None;
            if (Blocked)
            {
                return false;
            }

#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return false;
            }

            foreach (UnityEngine.InputSystem.Controls.KeyControl control in keyboard.allKeys)
            {
                if (control == null || !control.wasPressedThisFrame)
                {
                    continue;
                }

                KeyCode code = ToKeyCode(control.keyCode);
                if (JoystickBindings.IsBindable(code))
                {
                    key = code;
                    return true;
                }
            }

            return false;
#else
            foreach (KeyCode code in System.Enum.GetValues(typeof(KeyCode)))
            {
                if (code < KeyCode.Backspace || code >= KeyCode.Mouse0 || !JoystickBindings.IsBindable(code))
                {
                    continue;
                }

                if (Input.GetKeyDown(code))
                {
                    key = code;
                    return true;
                }
            }

            return false;
#endif
        }

#if ENABLE_INPUT_SYSTEM
        /// <summary>Input System Key → Unity KeyCode for the keys a player may bind.</summary>
        private static KeyCode ToKeyCode(Key key)
        {
            string name = key.ToString();
            if (name.StartsWith("Digit", System.StringComparison.Ordinal)
                && int.TryParse(name.Substring(5), out int digit) && digit >= 0 && digit <= 9)
            {
                return KeyCode.Alpha0 + digit;
            }

            if (name.StartsWith("Numpad", System.StringComparison.Ordinal)
                && int.TryParse(name.Substring(6), out int num) && num >= 0 && num <= 9)
            {
                return KeyCode.Keypad0 + num;
            }

            switch (name)
            {
                case "Enter": return KeyCode.Return;
                case "Backquote": return KeyCode.BackQuote;
                case "NumpadEnter": return KeyCode.KeypadEnter;
                case "NumpadPlus": return KeyCode.KeypadPlus;
                case "NumpadMinus": return KeyCode.KeypadMinus;
                case "NumpadMultiply": return KeyCode.KeypadMultiply;
                case "NumpadDivide": return KeyCode.KeypadDivide;
                case "NumpadPeriod": return KeyCode.KeypadPeriod;
                case "PrintScreen": return KeyCode.Print;
            }

            return System.Enum.TryParse(name, out KeyCode code) ? code : KeyCode.None;
        }
#endif

        /// <summary>
        /// Shift held (either side) regardless of the action table — a modifier for build gestures.
        /// Works with either input backend: with Active Input Handling = Input System Package the
        /// legacy UnityEngine.Input class throws, so it must not be used directly.
        /// </summary>
        public static bool ShiftHeld()
        {
            if (Blocked)
            {
                return false;
            }

#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;
            return keyboard != null && keyboard.shiftKey.isPressed;
#else
            return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
#endif
        }

        /// <summary>
        /// Raw physical key press for UI shortcuts that are not rebindable actions
        /// (the RCS ring size on X/Z). Works with either input backend.
        /// </summary>
        public static bool RawKeyDown(KeyCode key)
        {
            if (Blocked)
            {
                return false;
            }

#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return false;
            }

            switch (key)
            {
                case KeyCode.X: return keyboard.xKey.wasPressedThisFrame;
                case KeyCode.Z: return keyboard.zKey.wasPressedThisFrame;
                default: return false;
            }
#else
            return Input.GetKeyDown(key);
#endif
        }

#if ENABLE_INPUT_SYSTEM
        /// <summary>Mouse delta for this frame in axis units (like the old Mouse X/Y).</summary>
        public static Vector2 MouseDelta()
        {
            Mouse mouse = Mouse.current;
            return mouse != null ? mouse.delta.ReadValue() * 0.1f : Vector2.zero;
        }

        /// <summary>Cursor position in screen pixels.</summary>
        public static Vector2 MousePosition()
        {
            Mouse mouse = Mouse.current;
            return mouse != null ? mouse.position.ReadValue() : Vector2.zero;
        }

        public static bool MouseLeftDown()
        {
            Mouse mouse = Mouse.current;
            return !Blocked && mouse != null && mouse.leftButton.wasPressedThisFrame;
        }

        public static bool MouseLeftHeld()
        {
            Mouse mouse = Mouse.current;
            return !Blocked && mouse != null && mouse.leftButton.isPressed;
        }

        /// <summary>
        /// Middle mouse click, unbound by the action table: the build mode uses
        /// it as the "take the part under the reticle" picker (a short click) and
        /// as the held rotation gesture for the part in hand.
        /// </summary>
        public static bool MouseMiddleDown()
        {
            Mouse mouse = Mouse.current;
            return !Blocked && mouse != null && mouse.middleButton.wasPressedThisFrame;
        }

        /// <summary>Middle mouse button held (the build rotation gesture).</summary>
        public static bool MouseMiddleHeld()
        {
            Mouse mouse = Mouse.current;
            return !Blocked && mouse != null && mouse.middleButton.isPressed;
        }

        /// <summary>Wheel scroll for this frame (positive is away from the user).</summary>
        public static float MouseScroll()
        {
            Mouse mouse = Mouse.current;
            return !Blocked && mouse != null ? mouse.scroll.ReadValue().y * 0.01f : 0f;
        }
#else
        public static Vector2 MouseDelta() => new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y"));

        public static Vector2 MousePosition() => Input.mousePosition;

        public static bool MouseLeftDown() => !Blocked && Input.GetMouseButtonDown(0);

        public static bool MouseLeftHeld() => !Blocked && Input.GetMouseButton(0);

        /// <summary>
        /// Middle mouse click, unbound by the action table: the build mode uses
        /// it as the "take the part under the reticle" picker.
        /// </summary>
        public static bool MouseMiddleDown() => !Blocked && Input.GetMouseButtonDown(2);

        public static bool MouseMiddleHeld() => !Blocked && Input.GetMouseButton(2);

        public static float MouseScroll() => Blocked ? 0f : Input.mouseScrollDelta.y;
#endif

        /// <summary>
        /// Cheat menu: a rebindable key (the backquote `~` by default), optionally
        /// with Alt or Ctrl held. F10 stays supported for compatibility, but it
        /// is a poor hotkey here: Windows treats it as the menu key, NVIDIA and
        /// other apps register Alt+F10/Alt+F2 system-wide (RegisterHotKey returns
        /// 1409), and Ctrl+F10 is the Editor's "Focus Player Two" shortcut. The
        /// modifier is checked as held rather than pressed: the combo is pressed
        /// in one motion, so it may be held well before the key.
        /// </summary>
        public static bool CheatMenuDown(KeyCode key, bool requireModifier)
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !TryToInputKey(key, out Key inputKey))
            {
                return false;
            }

            if (!keyboard[inputKey].wasPressedThisFrame)
            {
                return false;
            }

            return !requireModifier || keyboard.altKey.isPressed || keyboard.ctrlKey.isPressed;
#else
            if (!Input.GetKeyDown(key))
            {
                return false;
            }

            return !requireModifier
                || Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)
                || Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
#endif
        }

#if ENABLE_INPUT_SYSTEM
        /// <summary>KeyCode to Input System key for the keys used as menu shortcuts.</summary>
        private static bool TryToInputKey(KeyCode key, out Key inputKey)
        {
            if (key == KeyCode.BackQuote)
            {
                inputKey = Key.Backquote;
                return true;
            }

            return System.Enum.TryParse(key.ToString(), out inputKey);
        }
#endif

        private static bool TrackDoubleTap(ref bool isDown, ref float lastPressTime,
            bool isPressed, bool wasPressedThisFrame, bool wasReleasedThisFrame)
        {
            bool doubleDown = false;
            if (wasPressedThisFrame && !isDown)
            {
                doubleDown = Time.unscaledTime - lastPressTime <= DoubleTapWindowSeconds;
                lastPressTime = Time.unscaledTime;
                isDown = true;
            }

            if (wasReleasedThisFrame || (!isPressed && isDown))
            {
                isDown = false;
            }

            return doubleDown;
        }
    }
}
