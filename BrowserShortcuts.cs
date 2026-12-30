using Microsoft.Xna.Framework.Input;

namespace Browser {

    internal enum BrowserShortcut {
        None,
        FocusAddressBar,
        Find,
        ZoomIn,
        ZoomOut,
        ZoomReset,
        Back,
        Forward,
        Reload,
        NewTab,
        ReopenClosedTab,
        CloseTab,
        CloseWindow,
        NextTab,
        PreviousTab
    }

    internal static class BrowserShortcuts {

        public static BrowserShortcut Resolve(Keys key, bool ctrl, bool alt, bool shift) {
            if (ctrl && !alt) {
                switch (key) {
                    case Keys.L:
                        return BrowserShortcut.FocusAddressBar;
                    case Keys.T:
                        return shift ? BrowserShortcut.ReopenClosedTab : BrowserShortcut.NewTab;
                    case Keys.W:
                        return shift ? BrowserShortcut.CloseWindow : BrowserShortcut.CloseTab;
                    case Keys.Tab:
                        return shift ? BrowserShortcut.PreviousTab : BrowserShortcut.NextTab;
                    case Keys.R:
                        return BrowserShortcut.Reload;
                    case Keys.F:
                        return BrowserShortcut.Find;
                    case Keys.OemPlus:
                    case Keys.Add:
                        return BrowserShortcut.ZoomIn;
                    case Keys.OemMinus:
                    case Keys.Subtract:
                        return BrowserShortcut.ZoomOut;
                    case Keys.D0:
                    case Keys.NumPad0:
                        return BrowserShortcut.ZoomReset;
                }

                return BrowserShortcut.None;
            }

            if (alt && !ctrl) {
                if (key == Keys.Left) {
                    return BrowserShortcut.Back;
                }

                if (key == Keys.Right) {
                    return BrowserShortcut.Forward;
                }

                return BrowserShortcut.None;
            }

            if (key == Keys.F5) {
                return BrowserShortcut.Reload;
            }

            if (key == Keys.F6) {
                return BrowserShortcut.FocusAddressBar;
            }

            return BrowserShortcut.None;
        }

    }

}
