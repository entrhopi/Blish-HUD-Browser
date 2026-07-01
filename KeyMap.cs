using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Xna.Framework.Input;
using PuppeteerSharp;

namespace Browser {

    /// <summary>
    /// Describes how a XNA/WinForms virtual key maps to a DOM KeyboardEvent.
    /// </summary>
    internal sealed class KeyDescriptor {

        public Keys SourceKey;
        public string Key;
        public string Code;
        public int VirtualKeyCode;
        public bool IsPrintable;
        public bool IsRepeatable;
        public bool IsModifier;
        public bool IsKeypad;
        public string DefaultText;

        public KeyDescriptor WithDomKey(string domKey) {
            return new KeyDescriptor {
                SourceKey       = this.SourceKey,
                Key             = domKey,
                Code            = this.Code,
                VirtualKeyCode  = this.VirtualKeyCode,
                IsPrintable     = this.IsPrintable,
                IsRepeatable    = this.IsRepeatable,
                IsModifier      = this.IsModifier,
                IsKeypad        = this.IsKeypad,
                DefaultText     = this.DefaultText
            };
        }

    }

    /// <summary>
    /// Maps Microsoft.Xna.Framework.Input.Keys values to the key/code/virtual-key triple
    /// expected by Input.dispatchKeyEvent.
    /// </summary>
    internal static class KeyMap {

        private static readonly Dictionary<Keys, KeyDescriptor> Map = BuildMap();

        public static KeyDescriptor Describe(Keys key) {
            return Map.TryGetValue(key, out KeyDescriptor descriptor) ? descriptor : null;
        }

        public static bool IsModifier(Keys key) {
            switch (key) {
                case Keys.LeftShift:
                case Keys.RightShift:
                case Keys.LeftControl:
                case Keys.RightControl:
                case Keys.LeftAlt:
                case Keys.RightAlt:
                case Keys.LeftWindows:
                case Keys.RightWindows:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Builds the CDP modifiers bitmask (Alt=1, Ctrl=2, Meta=4, Shift=8).
        /// </summary>
        public static int GetModifierMask(IEnumerable<Keys> heldKeys) {
            int mask = 0;
            if (heldKeys == null) return mask;

            foreach (Keys key in heldKeys) {
                switch (key) {
                    case Keys.LeftAlt:
                    case Keys.RightAlt:
                        mask |= 1;
                        break;
                    case Keys.LeftControl:
                    case Keys.RightControl:
                        mask |= 2;
                        break;
                    case Keys.LeftWindows:
                    case Keys.RightWindows:
                        mask |= 4;
                        break;
                    case Keys.LeftShift:
                    case Keys.RightShift:
                        mask |= 8;
                        break;
                }
            }

            return mask;
        }

        private static Dictionary<Keys, KeyDescriptor> BuildMap() {
            var map = new Dictionary<Keys, KeyDescriptor>();

            void Add(Keys source, string key, string code, int vk, bool printable = false, bool repeatable = false, bool modifier = false, bool keypad = false, string defaultText = null) {
                map[source] = new KeyDescriptor {
                    SourceKey      = source,
                    Key            = key,
                    Code           = code,
                    VirtualKeyCode = vk,
                    IsPrintable    = printable,
                    IsRepeatable   = repeatable,
                    IsModifier     = modifier,
                    IsKeypad       = keypad,
                    DefaultText    = defaultText
                };
            }

            // Letters.
            for (Keys k = Keys.A; k <= Keys.Z; k++) {
                string letter = k.ToString();
                Add(k, letter.ToLowerInvariant(), "Key" + letter, (int)k, printable: true);
            }

            // Top-row digits.
            Add(Keys.D0, "0", "Digit0", 48, printable: true);
            Add(Keys.D1, "1", "Digit1", 49, printable: true);
            Add(Keys.D2, "2", "Digit2", 50, printable: true);
            Add(Keys.D3, "3", "Digit3", 51, printable: true);
            Add(Keys.D4, "4", "Digit4", 52, printable: true);
            Add(Keys.D5, "5", "Digit5", 53, printable: true);
            Add(Keys.D6, "6", "Digit6", 54, printable: true);
            Add(Keys.D7, "7", "Digit7", 55, printable: true);
            Add(Keys.D8, "8", "Digit8", 56, printable: true);
            Add(Keys.D9, "9", "Digit9", 57, printable: true);

            // Numpad.
            Add(Keys.NumPad0, "0", "Numpad0", 96, printable: true, keypad: true);
            Add(Keys.NumPad1, "1", "Numpad1", 97, printable: true, keypad: true);
            Add(Keys.NumPad2, "2", "Numpad2", 98, printable: true, keypad: true);
            Add(Keys.NumPad3, "3", "Numpad3", 99, printable: true, keypad: true);
            Add(Keys.NumPad4, "4", "Numpad4", 100, printable: true, keypad: true);
            Add(Keys.NumPad5, "5", "Numpad5", 101, printable: true, keypad: true);
            Add(Keys.NumPad6, "6", "Numpad6", 102, printable: true, keypad: true);
            Add(Keys.NumPad7, "7", "Numpad7", 103, printable: true, keypad: true);
            Add(Keys.NumPad8, "8", "Numpad8", 104, printable: true, keypad: true);
            Add(Keys.NumPad9, "9", "Numpad9", 105, printable: true, keypad: true);
            Add(Keys.Multiply, "*", "NumpadMultiply", 106, printable: true, keypad: true);
            Add(Keys.Add, "+", "NumpadAdd", 107, printable: true, keypad: true);
            Add(Keys.Subtract, "-", "NumpadSubtract", 109, printable: true, keypad: true);
            Add(Keys.Decimal, ".", "NumpadDecimal", 110, printable: true, keypad: true);
            Add(Keys.Divide, "/", "NumpadDivide", 111, printable: true, keypad: true);

            // OEM / punctuation keys (US layout defaults; actual characters come from the typed text).
            Add(Keys.OemSemicolon, ";", "Semicolon", 186, printable: true);
            Add(Keys.OemPlus, "=", "Equal", 187, printable: true);
            Add(Keys.OemComma, ",", "Comma", 188, printable: true);
            Add(Keys.OemMinus, "-", "Minus", 189, printable: true);
            Add(Keys.OemPeriod, ".", "Period", 190, printable: true);
            Add(Keys.OemQuestion, "/", "Slash", 191, printable: true);
            Add(Keys.OemTilde, "`", "Backquote", 192, printable: true);
            Add(Keys.OemOpenBrackets, "[", "BracketLeft", 219, printable: true);
            Add(Keys.OemPipe, "\\", "Backslash", 220, printable: true);
            Add(Keys.OemCloseBrackets, "]", "BracketRight", 221, printable: true);
            Add(Keys.OemQuotes, "'", "Quote", 222, printable: true);
            Add(Keys.OemBackslash, "\\", "IntlBackslash", 226, printable: true);

            // Whitespace and editing keys.
            Add(Keys.Space, " ", "Space", 32, printable: true);
            Add(Keys.Back, "Backspace", "Backspace", 8, repeatable: true);
            Add(Keys.Tab, "Tab", "Tab", 9);
            Add(Keys.Enter, "Enter", "Enter", 13, repeatable: true, defaultText: "\r");
            Add(Keys.Escape, "Escape", "Escape", 27);
            Add(Keys.Insert, "Insert", "Insert", 45);
            Add(Keys.Delete, "Delete", "Delete", 46, repeatable: true);

            // Navigation.
            Add(Keys.PageUp, "PageUp", "PageUp", 33, repeatable: true);
            Add(Keys.PageDown, "PageDown", "PageDown", 34, repeatable: true);
            Add(Keys.End, "End", "End", 35, repeatable: true);
            Add(Keys.Home, "Home", "Home", 36, repeatable: true);
            Add(Keys.Left, "ArrowLeft", "ArrowLeft", 37, repeatable: true);
            Add(Keys.Up, "ArrowUp", "ArrowUp", 38, repeatable: true);
            Add(Keys.Right, "ArrowRight", "ArrowRight", 39, repeatable: true);
            Add(Keys.Down, "ArrowDown", "ArrowDown", 40, repeatable: true);

            // Locks and system keys.
            Add(Keys.CapsLock, "CapsLock", "CapsLock", 20);
            Add(Keys.NumLock, "NumLock", "NumLock", 144);
            Add(Keys.Scroll, "ScrollLock", "ScrollLock", 145);
            Add(Keys.PrintScreen, "PrintScreen", "PrintScreen", 44);
            Add(Keys.Pause, "Pause", "Pause", 19);
            Add(Keys.Apps, "ContextMenu", "ContextMenu", 93);

            // Modifiers.
            Add(Keys.LeftShift, "Shift", "ShiftLeft", 160, modifier: true);
            Add(Keys.RightShift, "Shift", "ShiftRight", 161, modifier: true);
            Add(Keys.LeftControl, "Control", "ControlLeft", 162, modifier: true);
            Add(Keys.RightControl, "Control", "ControlRight", 163, modifier: true);
            Add(Keys.LeftAlt, "Alt", "AltLeft", 164, modifier: true);
            Add(Keys.RightAlt, "Alt", "AltRight", 165, modifier: true);
            Add(Keys.LeftWindows, "Meta", "MetaLeft", 91, modifier: true);
            Add(Keys.RightWindows, "Meta", "MetaRight", 92, modifier: true);

            // Function keys.
            for (int i = 1; i <= 24; i++) {
                Keys key = (Keys)((int)Keys.F1 + (i - 1));
                Add(key, "F" + i, "F" + i, 111 + i);
            }

            return map;
        }

    }

    /// <summary>
    /// Small wrappers around the raw CDP Input domain calls used by the browser view.
    /// </summary>
    internal static class CdpInput {

        public static Task DispatchKeyEventAsync(BrowserTab tab, string type, KeyDescriptor descriptor, int modifiers, string text, bool autoRepeat) {
            if (tab == null || tab.IsClosed || descriptor == null) return Task.CompletedTask;

            bool hasText = !string.IsNullOrEmpty(text);
            if (type == "keyDown" && !hasText) {
                type = "rawKeyDown";
            }

            var args = new Dictionary<string, object> {
                ["type"]                  = type,
                ["modifiers"]             = modifiers,
                ["key"]                   = descriptor.Key,
                ["code"]                  = descriptor.Code,
                ["windowsVirtualKeyCode"] = descriptor.VirtualKeyCode,
                ["nativeVirtualKeyCode"]  = descriptor.VirtualKeyCode,
                ["autoRepeat"]            = autoRepeat
            };

            if (descriptor.IsKeypad) {
                args["isKeypad"] = true;
                args["location"] = 3;
            }

            if (type != "keyUp" && hasText) {
                args["text"]           = text;
                args["unmodifiedText"] = text;
            }

            return tab.Cdp.SendAsync("Input.dispatchKeyEvent", args);
        }

        public static Task InsertTextAsync(BrowserTab tab, string text) {
            if (tab == null || tab.IsClosed || string.IsNullOrEmpty(text)) return Task.CompletedTask;
            return tab.Cdp.SendAsync("Input.insertText", new { text });
        }

        public static Task MouseMoveAsync(BrowserTab tab, float x, float y, string button, int buttons, int modifiers) {
            if (tab == null || tab.IsClosed) return Task.CompletedTask;

            return tab.Cdp.SendAsync("Input.dispatchMouseEvent", new Dictionary<string, object> {
                ["type"]      = "mouseMoved",
                ["x"]         = x,
                ["y"]         = y,
                ["button"]    = button,
                ["buttons"]   = buttons,
                ["modifiers"] = modifiers
            });
        }

        public static Task MouseDownAsync(BrowserTab tab, float x, float y, string button, int buttons, int clickCount, int modifiers) {
            if (tab == null || tab.IsClosed) return Task.CompletedTask;

            return tab.Cdp.SendAsync("Input.dispatchMouseEvent", new Dictionary<string, object> {
                ["type"]       = "mousePressed",
                ["x"]          = x,
                ["y"]          = y,
                ["button"]     = button,
                ["buttons"]    = buttons,
                ["clickCount"] = clickCount,
                ["modifiers"]  = modifiers
            });
        }

        public static Task MouseUpAsync(BrowserTab tab, float x, float y, string button, int buttons, int clickCount, int modifiers) {
            if (tab == null || tab.IsClosed) return Task.CompletedTask;

            return tab.Cdp.SendAsync("Input.dispatchMouseEvent", new Dictionary<string, object> {
                ["type"]       = "mouseReleased",
                ["x"]          = x,
                ["y"]          = y,
                ["button"]     = button,
                ["buttons"]    = buttons,
                ["clickCount"] = clickCount,
                ["modifiers"]  = modifiers
            });
        }

        public static Task MouseWheelAsync(BrowserTab tab, float x, float y, float deltaX, float deltaY, int modifiers) {
            if (tab == null || tab.IsClosed) return Task.CompletedTask;

            return tab.Cdp.SendAsync("Input.dispatchMouseEvent", new Dictionary<string, object> {
                ["type"]      = "mouseWheel",
                ["x"]         = x,
                ["y"]         = y,
                ["deltaX"]    = deltaX,
                ["deltaY"]    = deltaY,
                ["modifiers"] = modifiers
            });
        }

    }

}
