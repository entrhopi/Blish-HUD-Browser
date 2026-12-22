using System;
using Blish_HUD;
using Blish_HUD.Content;
using Blish_HUD.Controls;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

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

        private readonly BrowserSettings _settings;
        private readonly BrowserSession _session;
        private readonly Texture2D _emblemTexture;
        private readonly bool _isElevated;
        private Texture2D _emblemPlaceholder;
        private readonly Tab _browserTab;
        private readonly Tab _favoritesTab;
        private readonly Tab _settingsTab;

        private BrowserPanel _browserPanel;
        private Point _initialLocation;
        private Point _lastScreenSize = Point.Zero;

        public BrowserWindow(BrowserSettings settings, BrowserSession session, Texture2D emblem, Texture2D tabIcon)
            : base(AsyncTexture2D.FromAssetId(155976), WindowRigidRegion, ContentRegionRect, DefaultWindowSize) {
            this._settings = settings ?? throw new ArgumentNullException(nameof(settings));
            this._session  = session ?? throw new ArgumentNullException(nameof(session));
            this._isElevated = AdminPrivileges.IsElevated;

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

            this._favoritesTab = new Tab(AsyncTexture2D.FromAssetId(156627),
                                         () => new FavoritesTabView(this._settings, this.OpenFavoriteInNewTab),
                                         "Favorites");

            this._settingsTab = new Tab(AsyncTexture2D.FromAssetId(155052),
                                        () => new SettingsTabView(this._settings),
                                        "Settings");

            this.Tabs.Add(this._browserTab);
            this.Tabs.Add(this._favoritesTab);
            this.Tabs.Add(this._settingsTab);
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

            // The pedestal tip in the 128x128 emblem is at texture x=63. Offset the badge so
            // the tip lines up with the sidebar tab icons (centered at local x=24), while the
            // rest can stick out above the window frame without being clipped.
            return new Rectangle(-width / 2 + 25, -46 * height / 128, width, height);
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

        public int ContentTopInset => this._isElevated ? AdminWarningBanner.BannerHeight : 0;

        public override void PaintAfterChildren(SpriteBatch spriteBatch, Rectangle bounds) {
            if (this._isElevated) {
                AdminWarningBanner.Paint(spriteBatch,
                                         this,
                                         new Rectangle(this.ContentRegion.X,
                                                       this.ContentRegion.Y,
                                                       this.ContentRegion.Width,
                                                       AdminWarningBanner.BannerHeight));
            }

            base.PaintAfterChildren(spriteBatch, bounds);
        }

        private void OnBrowserPanelChanged(BrowserPanel panel) {
            this._browserPanel = panel;
        }

        private void OpenFavoriteInNewTab(string url) {
            // Start/navigate before switching tabs so a fresh session opens the favorite
            // directly instead of briefly loading the start page first.
            this._session.OpenUrlInNewTabAsync(url);
            this.SelectedTab = this._browserTab;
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
            // WindowBase2.Show has already restored any saved position/size at this point.
            Point screen = GameService.Graphics.SpriteScreen.Size;
            this.ApplyScreenBounds(screen, firstShow: this._lastScreenSize == Point.Zero);
            Logger.Debug("Magitech Browser window shown at {location} on screen {screen}.", this.Location, screen);

            base.OnShown(e);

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
            if (this._browserPanel != null) {
                this._browserPanel.ReleaseInputCapture();
            }

            base.OnHidden(e);

            if (this._session != null && this._settings != null) {
                Logger.Debug("Magitech Browser window hidden.");
                if (!this._settings.GetKeepBrowserRunning()) {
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
            } else if (this._settings != null && !this._settings.GetKeepBrowserRunning()) {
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
            this._browserPanel?.ReleaseInputCapture();
            this._emblemPlaceholder?.Dispose();
            this._emblemPlaceholder = null;
            base.DisposeControl();
        }

    }

}
