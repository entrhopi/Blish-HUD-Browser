using System;
using Blish_HUD;
using Blish_HUD.Content;
using Blish_HUD.Controls;
using Blish_HUD.Input;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Browser {

    /// <summary>
    /// The Magitech Browser window: a standard Guild Wars 2 tabbed window with sidebar tabs
    /// for the browser, favorites and module settings.
    /// </summary>
    public sealed class BrowserWindow : TabbedWindow2 {

        private static readonly Logger Logger = Logger.GetLogger<BrowserWindow>();

        private static readonly Rectangle WindowRigidRegion = new Rectangle(40, 26, 913, 691);
        // WindowBase2 maps this to local content offsets (50, 46): 1px clear of the selected
        // sidebar-tab overhang (which ends at x=49) and just below the titlebar fade, keeping
        // top padding <= left padding. The right/bottom margins (32/32) leave the painted
        // background frame and resize corner visible while maximizing usable content space.
        private static readonly Rectangle ContentRegionRect  = new Rectangle(90, 17, 831, 668);
        private static readonly Point DefaultWindowSize      = new Point(1180, 800);

        private const int MinWindowWidth  = 760;
        private const int MinWindowHeight = 520;

        // Prevents keys from leaking to Guild Wars 2 when focus is on non-text chrome
        // (title bar, tab strip, toolbar) inside the browser window.
        private static readonly Action<string> BlockTextInput = _ => { };

        private readonly BrowserSettings _settings;
        private readonly BrowserSession _session;
        private readonly Texture2D _emblemTexture;
        private Texture2D _emblemPlaceholder;
        private readonly Tab _browserTab;
        private readonly Tab _favoritesTab;
        private readonly Tab _settingsTab;

        private BrowserPanel _browserPanel;
        private BrowserShortcut _pendingShortcut = BrowserShortcut.None;
        private bool _shortcutsActive;
        private bool _passiveInputListenerActive;
        private bool _preserveBrowserOnHide;
        private bool _explicitClose;
        private bool _hideWasUnmarked;
        private Point _initialLocation;
        private Point _lastScreenSize = Point.Zero;

        public BrowserWindow(BrowserSettings settings, BrowserSession session, Texture2D emblem, Texture2D tabIcon, Texture2D favoritesIcon)
            : base(AsyncTexture2D.FromAssetId(155976), WindowRigidRegion, ContentRegionRect, DefaultWindowSize) {
            this._settings = settings ?? throw new ArgumentNullException(nameof(settings));
            this._session  = session ?? throw new ArgumentNullException(nameof(session));

            // Clip the background at the left window edge so the painted texture does not peek out
            // beside the TabbedWindow2 sidebar (WindowBase2 normally pads the scissor by windowRegion.Left).
            // ClipsBounds must be true for Padding to affect the window scissor; top/right/bottom padding
            // is kept so the titlebar and outer glow still render normally.
            this.Padding    = new Thickness(this.Padding.Top, this.Padding.Right, this.Padding.Bottom, 0);
            this.ClipsBounds = true;

            this.Title              = "Magitech Browser";
            this.Subtitle           = "Browser";
            this._emblemTexture     = emblem;
            if (emblem != null) {
                // WindowBase2 only reserves the wide title offset when an emblem is set.
                // Use a transparent placeholder there and draw the real emblem ourselves so
                // the large badge can extend past the window bounds without being clipped.
                this._emblemPlaceholder = CreateTransparentTexture();
                this.Emblem             = this._emblemPlaceholder;
            }
            this.CanClose           = true;
            this.CanCloseWithEscape = true;
            this.CanResize          = true;
            this.SavesPosition      = true;
            this.SavesSize          = true;
            this.Id                 = "entrhopi_browser_window_v1";

            Point screenSize = GameService.Graphics.SpriteScreen.Size;
            this._initialLocation = new Point(Math.Max(0, (screenSize.X - this.Width) / 2),
                                              Math.Max(0, (screenSize.Y - this.Height) / 2));
            this.Location = this._initialLocation;

            this._browserTab = new Tab(new AsyncTexture2D(tabIcon ?? emblem),
                                       () => new BrowserTabView(this._session, this._settings, this.OnBrowserPanelChanged),
                                       "Browser");

            this._favoritesTab = new Tab(new AsyncTexture2D(favoritesIcon ?? tabIcon ?? emblem),
                                         () => new FavoritesTabView(this._settings, this.OpenFavoriteInNewTab),
                                         "Favorites");

            this._settingsTab = new Tab(AsyncTexture2D.FromAssetId(155052),
                                        () => new SettingsTabView(this._settings),
                                        "Settings");

            this.Tabs.Add(this._browserTab);
            this.Tabs.Add(this._favoritesTab);
            this.Tabs.Add(this._settingsTab);

            GameService.Input.Mouse.LeftMouseButtonPressed  += this.OnGlobalMouseButtonPressed;
            GameService.Input.Mouse.RightMouseButtonPressed += this.OnGlobalMouseButtonPressed;
            GameService.Input.Keyboard.KeyPressed           += this.OnGlobalKeyPressed;
        }

        private static Texture2D CreateTransparentTexture() {
            using (var context = GameService.Graphics.LendGraphicsDeviceContext()) {
                var texture = new Texture2D(context.GraphicsDevice, 1, 1);
                texture.SetData(new[] { Color.Transparent });
                return texture;
            }
        }

        private Rectangle GetEmblemDrawBounds() {
            int width  = this._emblemTexture.Width;
            int height = this._emblemTexture.Height;

            // The bottom diamond tip is centered horizontally in the icon texture.
            // Offset the badge so the tip lines up with the sidebar tab icons
            // (centered at local x=24), while the rest can stick out above the
            // window frame without being clipped.
            return new Rectangle(-width / 2 + 24, -46 * height / 128 + 10, width, height);
        }

        public override void Draw(SpriteBatch spriteBatch, Rectangle drawBounds, Rectangle scissor) {
            base.Draw(spriteBatch, drawBounds, scissor);

            if (this._emblemTexture == null || ReferenceEquals(this._emblemTexture, ContentService.Textures.Error)) {
                return;
            }

            GraphicsDevice graphicsDevice = spriteBatch.GraphicsDevice;
            Rectangle savedScissor = graphicsDevice.ScissorRectangle;
            graphicsDevice.ScissorRectangle = GameService.Graphics.SpriteScreen.LocalBounds.ScaleBy(GameService.Graphics.UIScaleMultiplier);

            spriteBatch.Begin(this.SpriteBatchParameters);
            spriteBatch.DrawOnCtrl(this, this._emblemTexture, this.GetEmblemDrawBounds());
            spriteBatch.End();

            graphicsDevice.ScissorRectangle = savedScissor;
        }

        private void OnBrowserPanelChanged(BrowserPanel panel) {
            if (this._browserPanel != null) {
                this._browserPanel.CloseWindowRequested -= this.OnBrowserPanelCloseWindowRequested;
            }

            this._browserPanel = panel;

            if (this._browserPanel != null) {
                this._browserPanel.CloseWindowRequested += this.OnBrowserPanelCloseWindowRequested;

                if (this._pendingShortcut != BrowserShortcut.None && ReferenceEquals(this.SelectedTab, this._browserTab)) {
                    BrowserShortcut pending = this._pendingShortcut;
                    this._pendingShortcut = BrowserShortcut.None;
                    this._browserPanel.HandleBrowserShortcut(pending);
                }
            }
        }

        private void OnBrowserPanelCloseWindowRequested(object sender, EventArgs e) {
            this.CloseWindow();
        }

        public override void Hide() {
            if (this.Visible) {
                this._hideWasUnmarked = !this._preserveBrowserOnHide && !this._explicitClose;
                this._explicitClose = false;
            }

            base.Hide();
        }

        protected override void OnLeftMouseButtonPressed(MouseEventArgs e) {
            if (this.MouseOverExitButton && this.CanClose) {
                this._explicitClose = true;
            }

            base.OnLeftMouseButtonPressed(e);

            // If the base control did not actually hide the window, don't leave a stale flag.
            this._explicitClose = false;
        }

        private void CloseWindow() {
            if (!this.CanClose) return;

            this._preserveBrowserOnHide = false;
            this._explicitClose = true;
            this.Hide();
        }

        private void OnGlobalMouseButtonPressed(object sender, MouseEventArgs e) {
            if (!this.Visible) {
                this._shortcutsActive = false;
                this.ClearPassiveTextInputListener();
                return;
            }

            this._shortcutsActive = this.IsPointerInsideWindow(GameService.Input.Mouse.Position);
            this.UpdatePassiveTextInputListener();
        }

        private bool IsPointerInsideWindow(Point position) {
            if (!this.Visible || !this.AbsoluteBounds.Contains(position)) return false;

            Control active = GameService.Input.Mouse.ActiveControl;
            if (active == null || ReferenceEquals(active, this)) return true;

            foreach (Control ancestor in active.GetAncestors()) {
                if (ReferenceEquals(ancestor, this)) return true;
            }

            return false;
        }

        private void OnGlobalKeyPressed(object sender, KeyboardEventArgs e) {
            if (e == null || !this.Visible || GameService.Overlay.InterfaceHidden) return;

            if (e.Key == Keys.Escape) {
                // Blish HUD hides the active window from its Escape handler before raising
                // this event. Treat that hide like the toggle hide instead of a close.
                if (this._hideWasUnmarked) {
                    this._preserveBrowserOnHide = true;
                    this._hideWasUnmarked = false;
                }
                return;
            }

            if (!this._shortcutsActive) return;

            KeyboardState state = GameService.Input.Keyboard.State;
            bool ctrl  = state.IsKeyDown(Keys.LeftControl) || state.IsKeyDown(Keys.RightControl);
            bool alt   = state.IsKeyDown(Keys.LeftAlt) || state.IsKeyDown(Keys.RightAlt);
            bool shift = state.IsKeyDown(Keys.LeftShift) || state.IsKeyDown(Keys.RightShift);

            BrowserShortcut shortcut = BrowserShortcuts.Resolve(e.Key, ctrl, alt, shift);
            if (shortcut == BrowserShortcut.None) return;

            if (this._browserPanel != null
                && ReferenceEquals(this.SelectedTab, this._browserTab)
                && this._browserPanel.HandleBrowserShortcut(shortcut)) {
                return;
            }

            this.HandleWindowShortcut(shortcut);
        }

        private bool HandleWindowShortcut(BrowserShortcut shortcut) {
            switch (shortcut) {
                case BrowserShortcut.CloseWindow:
                    this.CloseWindow();
                    return true;
                case BrowserShortcut.FocusAddressBar:
                case BrowserShortcut.Find:
                    this.SelectedTab = this._browserTab;
                    this._pendingShortcut = shortcut;
                    return true;
                case BrowserShortcut.NewTab:
                    this.SelectedTab = this._browserTab;
                    this._session.NewTabAsync();
                    return true;
                case BrowserShortcut.ReopenClosedTab:
                    this.SelectedTab = this._browserTab;
                    this._session.ReopenClosedTabAsync();
                    return true;
                case BrowserShortcut.CloseTab: {
                    this.SelectedTab = this._browserTab;
                    BrowserTab active = this._session.ActiveTab;
                    if (active != null) {
                        this._session.CloseTabAsync(active);
                    }
                    return true;
                }
                case BrowserShortcut.NextTab:
                    this.SelectedTab = this._browserTab;
                    this._session.SelectRelativeTabAsync(1);
                    return true;
                case BrowserShortcut.PreviousTab:
                    this.SelectedTab = this._browserTab;
                    this._session.SelectRelativeTabAsync(-1);
                    return true;
                case BrowserShortcut.Reload:
                    this.SelectedTab = this._browserTab;
                    this._session.ReloadOrStopAsync();
                    return true;
                case BrowserShortcut.Back:
                    this.SelectedTab = this._browserTab;
                    this._session.GoBackAsync();
                    return true;
                case BrowserShortcut.Forward:
                    this.SelectedTab = this._browserTab;
                    this._session.GoForwardAsync();
                    return true;
                case BrowserShortcut.ZoomIn:
                    this.SelectedTab = this._browserTab;
                    this._session.AdjustZoomAsync(1);
                    return true;
                case BrowserShortcut.ZoomOut:
                    this.SelectedTab = this._browserTab;
                    this._session.AdjustZoomAsync(-1);
                    return true;
                case BrowserShortcut.ZoomReset:
                    this.SelectedTab = this._browserTab;
                    this._session.AdjustZoomAsync(0);
                    return true;
                default:
                    return false;
            }
        }

        private void UpdatePassiveTextInputListener() {
            // Address/find/settings text boxes and page keyboard capture own the text listener
            // while they are focused; only install the blocking listener for chrome focus.
            bool shouldBlock = this.Visible && this._shortcutsActive && !GameService.Overlay.InterfaceHidden;
            if (shouldBlock) {
                Control focused = GameService.Input.Keyboard.FocusedControl;
                if (focused is TextInputBase || focused is BrowserView) {
                    shouldBlock = false;
                }
            }

            if (shouldBlock) {
                GameService.Input.Keyboard.SetTextInputListner(BlockTextInput);
                this._passiveInputListenerActive = true;
            } else {
                this.ClearPassiveTextInputListener();
            }
        }

        private void ClearPassiveTextInputListener() {
            if (!this._passiveInputListenerActive) return;

            GameService.Input.Keyboard.UnsetTextInputListner(BlockTextInput);
            this._passiveInputListenerActive = false;
        }

        private void OpenFavoriteInNewTab(string url) {
            // Start/navigate before switching tabs so a fresh session opens the favorite
            // directly instead of briefly loading the start page first.
            this._session.OpenUrlInNewTabAsync(url);
            this.SelectedTab = this._browserTab;
        }

        /// <summary>
        /// Toggles window visibility for the module keybind and corner icon. Hiding this way
        /// preserves the browser session and open tabs, like minimizing rather than closing.
        /// </summary>
        public void ToggleVisibility() {
            if (this.Visible) {
                this._preserveBrowserOnHide = true;
                this.Hide();
            } else {
                this.Show();
            }
        }

        /// <summary>
        /// Shows the window and switches it to the Settings sidebar tab.
        /// </summary>
        public void ShowSettingsTab() {
            this.SelectedTab = this._settingsTab;

            if (!this.Visible) {
                this.Show();
            } else {
                this.BringWindowToFront();
            }
        }

        protected override void OnTabChanged(ValueChangedEventArgs<Tab> e) {
            base.OnTabChanged(e);

            if (!ReferenceEquals(e.NewValue, this._browserTab)) {
                this._pendingShortcut = BrowserShortcut.None;
            }

            this.UpdateSubtitle();

            if (this.Visible && ReferenceEquals(e.NewValue, this._browserTab)) {
                this._session.StartAsync();
            }
        }

        protected override Point HandleWindowResize(Point newSize) {
            Point screen = GameService.Graphics.SpriteScreen.Size;
            int maxWidth  = Math.Max(MinWindowWidth, screen.X);
            int maxHeight = Math.Max(MinWindowHeight, screen.Y);

            return new Point(MathHelper.Clamp(newSize.X, MinWindowWidth, maxWidth),
                             MathHelper.Clamp(newSize.Y, MinWindowHeight, maxHeight));
        }

        protected override void OnShown(EventArgs e) {
            this._preserveBrowserOnHide = false;
            this._explicitClose = false;
            this._hideWasUnmarked = false;

            // WindowBase2.Show has already restored any saved position/size at this point.
            Point screen = GameService.Graphics.SpriteScreen.Size;
            this.ApplyScreenBounds(screen, firstShow: this._lastScreenSize == Point.Zero);
            Logger.Debug("Magitech Browser window shown at {location} on screen {screen}.", this.Location, screen);

            base.OnShown(e);

            // Showing via the toggle keybind or corner icon should grab window focus even
            // before the user clicks inside it, so browser shortcuts work immediately.
            this._shortcutsActive = true;
            this.UpdatePassiveTextInputListener();

            if (ReferenceEquals(this.SelectedTab, this._browserTab)) {
                this._session.StartAsync();
            }
        }

        private void ApplyScreenBounds(Point screen, bool firstShow) {
            if (screen.X <= 0 || screen.Y <= 0) return;

            Point previousScreen = this._lastScreenSize;
            this._lastScreenSize = screen;

            int targetWidth  = Math.Min(this.Width, Math.Max(MinWindowWidth, screen.X));
            int targetHeight = Math.Min(this.Height, Math.Max(MinWindowHeight, screen.Y));

            if (targetWidth != this.Width || targetHeight != this.Height) {
                this.Size = new Point(targetWidth, targetHeight);
            }

            bool wasCentered;

            if (previousScreen.X <= 0 || previousScreen.Y <= 0) {
                // On the very first show, only recenter if the saved/default position is still the
                // one computed when the window was constructed (Show may have clamped it already).
                Point clampedInitial = new Point(MathHelper.Clamp(this._initialLocation.X, 0, Math.Max(0, screen.X - 64)),
                                                 MathHelper.Clamp(this._initialLocation.Y, 0, Math.Max(0, screen.Y - 64)));
                wasCentered = firstShow && (this.Location == this._initialLocation || this.Location == clampedInitial);
            } else {
                wasCentered = Math.Abs(this.Location.X - Math.Max(0, (previousScreen.X - this.Width) / 2)) <= 4
                              && Math.Abs(this.Location.Y - Math.Max(0, (previousScreen.Y - this.Height) / 2)) <= 4;
            }

            if (wasCentered) {
                this.Location = new Point(Math.Max(0, (screen.X - this.Width) / 2),
                                          Math.Max(0, (screen.Y - this.Height) / 2));
            } else {
                this.Location = new Point(MathHelper.Clamp(this.Location.X, 0, Math.Max(0, screen.X - this.Width)),
                                          MathHelper.Clamp(this.Location.Y, 0, Math.Max(0, screen.Y - this.Height)));
            }
        }

        protected override void OnHidden(EventArgs e) {
            // WindowBase2's constructor sets Visible = false, which calls OnHidden before our fields exist.
            this._shortcutsActive = false;
            this._pendingShortcut = BrowserShortcut.None;
            this.ClearPassiveTextInputListener();

            bool preserveBrowser = this._preserveBrowserOnHide;
            this._preserveBrowserOnHide = false;
            this._explicitClose = false;
            this._hideWasUnmarked = false;

            if (this._browserPanel != null) {
                this._browserPanel.ReleaseInputCapture();
            }

            base.OnHidden(e);

            if (this._session != null) {
                Logger.Debug("Magitech Browser window hidden.");
                if (!preserveBrowser) {
                    this._session.StopAsync();
                }
            }
        }

        /// <summary>
        /// Called when Guild Wars 2 exits. The overlay disappears with the game, so hide the
        /// browser immediately (without waiting for the fade animation) and release resources.
        /// </summary>
        public void HandleGameClosed() {
            if (this.Visible) {
                this.Visible = false;
            } else {
                this._session?.StopAsync();
            }
        }

        public override void UpdateContainer(GameTime gameTime) {
            // The overlay can be resized when the game window moves, changes resolution or UI scale.
            Point screen = GameService.Graphics.SpriteScreen.Size;
            if (screen != this._lastScreenSize && screen.X > 0 && screen.Y > 0) {
                this.ApplyScreenBounds(screen, firstShow: false);
            }

            this.UpdateSubtitle();
            this.UpdatePassiveTextInputListener();
            base.UpdateContainer(gameTime);
        }

        private void UpdateSubtitle() {
            string subtitle;

            if (ReferenceEquals(this.SelectedTab, this._browserTab)) {
                subtitle = this.BuildSubtitle(this._session.ActiveTab);
            } else {
                subtitle = this.SelectedTab?.Name ?? "Ready";
            }

            if (this.Subtitle != subtitle) {
                this.Subtitle = subtitle;
            }
        }

        private string BuildSubtitle(BrowserTab active) {
            switch (this._session.Status) {
                case BrowserSessionStatus.Starting:
                    return "Starting...";
                case BrowserSessionStatus.Stopping:
                    return "Closing...";
                case BrowserSessionStatus.Failed:
                    return "Unavailable";
                case BrowserSessionStatus.NotStarted:
                    return "Ready";
            }

            if (active == null) return "No tabs";

            string title = active.Title;
            if (string.IsNullOrWhiteSpace(title)) {
                title = active.Url;
            }

            if (string.IsNullOrWhiteSpace(title) || string.Equals(title, "about:blank", StringComparison.OrdinalIgnoreCase)) {
                title = "New Tab";
            }

            title = title.Replace('\r', ' ').Replace('\n', ' ').Trim();

            if (active.IsLoading) {
                title = "Loading... - " + title;
            }

            if (title.Length > 72) {
                title = title.Substring(0, 69) + "...";
            }

            return title;
        }

        protected override void DisposeControl() {
            GameService.Input.Mouse.LeftMouseButtonPressed  -= this.OnGlobalMouseButtonPressed;
            GameService.Input.Mouse.RightMouseButtonPressed -= this.OnGlobalMouseButtonPressed;
            GameService.Input.Keyboard.KeyPressed           -= this.OnGlobalKeyPressed;
            this._shortcutsActive = false;
            this._pendingShortcut = BrowserShortcut.None;
            this._preserveBrowserOnHide = false;
            this._explicitClose = false;
            this._hideWasUnmarked = false;
            this.ClearPassiveTextInputListener();

            if (this._browserPanel != null) {
                this._browserPanel.CloseWindowRequested -= this.OnBrowserPanelCloseWindowRequested;
            }
            this._browserPanel?.ReleaseInputCapture();
            this._emblemPlaceholder?.Dispose();
            this._emblemPlaceholder = null;
            base.DisposeControl();
        }

    }

}
