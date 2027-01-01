// SPDX-License-Identifier: MPL-2.0
using UnityEngine;

namespace SilkSongGodHome.Util
{
    /// <summary>
    /// Single source of truth for "keyboard / gamepad mode" vs "mouse mode" in ALL menus
    /// (vanilla Silksong menus AND every Godhome Settings screen).
    /// - Real mouse movement / click / scroll  -> mouse mode (cursor visible).
    /// - Keyboard / gamepad navigation or submit -> keyboard mode (cursor hidden).
    /// The Harmony prefixes on InputHandler.SetCursorEnabled / SetCursorVisible read <see cref="KeyboardMode"/>.
    /// </summary>
    public static class GodhomeCursorState
    {
        public static bool KeyboardMode { get; private set; }

        private static Vector3 _lastMousePos;
        private static bool _init;
        private static int _lastFrame = -1;

        /// <summary>Called once per frame from InputHandler.Update postfix.</summary>
        public static void Tick()
        {
            int frame = Time.frameCount;
            if (frame == _lastFrame) return;
            _lastFrame = frame;

            try
            {
                Vector3 p = Input.mousePosition;
                bool mouse = false;
                if (!_init)
                {
                    _lastMousePos = p;
                    _init = true;
                }
                else
                {
                    mouse = (p - _lastMousePos).sqrMagnitude > 16f ||
                            Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2) ||
                            Mathf.Abs(Input.mouseScrollDelta.y) > 0.05f;
                    // While the cursor is Locked (hidden keyboard mode) Input.mousePosition never changes,
                    // so ALSO watch the raw mouse deltas — otherwise only a click could bring the cursor back!
                    if (!mouse)
                    {
                        float dx = Input.GetAxisRaw("mouse x");
                        float dy = Input.GetAxisRaw("mouse y");
                        mouse = Mathf.Abs(dx) > 0.2f || Mathf.Abs(dy) > 0.2f;
                    }
                    if (mouse) _lastMousePos = p;
                }

                if (mouse)
                {
                    KeyboardMode = false;
                    return;
                }

                bool key = Input.anyKeyDown;
                if (!key)
                {
                    try
                    {
                        var ia = InputHandler.Instance?.inputActions;
                        if (ia != null &&
                            (ia.Up.WasPressed || ia.Down.WasPressed || ia.Left.WasPressed || ia.Right.WasPressed ||
                             ia.MenuSubmit.WasPressed || ia.MenuCancel.WasPressed))
                            key = true;
                    }
                    catch { }
                }

                if (key) KeyboardMode = true;
            }
            catch { }
        }

        public static void ForceKeyboardMode() { KeyboardMode = true; }
        public static void ForceMouseMode() { KeyboardMode = false; }
    }
}
