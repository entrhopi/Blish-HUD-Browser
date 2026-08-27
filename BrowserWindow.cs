using System;
using Blish_HUD;
using Blish_HUD.Content;
using Blish_HUD.Controls;
using Blish_HUD.Input;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Browser {

    /// <summary>
    /// The in-game browser window: a standard Guild Wars 2 style window hosting a tab strip,
    /// navigation toolbar and the rendered browser viewport.
    /// </summary>
    public sealed class BrowserWindow : WindowBase2 {

        private static readonly Logger Logger = Logger.GetLogger<BrowserWindow>();

        private static readonly Rectangle WindowRigidRegion = new Rectangle(40, 26, 913, 691);
        private static readonly Rectangle ContentRegionRect  = new Rectangle(70, 71, 839, 605);
        private static readonly Point DefaultWindowSize      = new Point(1180, 800);

        private const int MinWindowWidth  = 760;
        private const int MinWindowHeight = 520;
        private const int StateRefreshIntervalMs = 350;

        private readonly BrowserSettings _settings;
        private readonly BrowserSession _session;

        private readonly TabStrip _tabStrip;
        private readonly StandardButton _backButton;
        private readonly StandardButton _forwardButton;
        private readonly StandardButton _reloadButton;
        private readonly TextBox _addressBar;
        private readonly StandardButton _goButton;
        private readonly BrowserView _browserView;

        private int _lastStateRefreshTimestamp;
        private bool _layoutInitialized;
        private Point _initialLocation;
        private Point _lastScreenSize = Point.Zero;

        public BrowserWindow(BrowserSettings settings, BrowserSession session, Texture2D emblem) {
            this._settings = settings ?? throw new ArgumentNullException(nameof(settings));
            this._session  = session ?? throw new ArgumentNullException(nameof(session));

            this.ConstructWindow(AsyncTexture2D.FromAssetId(155985), WindowRigidRegion, ContentRegionRect, DefaultWindowSize);

            this.Title           = "Magitech Browser";
            this.Subtitle        = "Ready";
            this.Emblem          = emblem;
            this.CanClose        = true;
            this.CanCloseWithEscape = true;
            this.CanResize       = true;
            this.SavesPosition   = true;
            this.SavesSize       = true;
            this.Id              = "entrhopi_browser_window_v1";

            Point screenSize = GameService.Graphics.SpriteScreen.Size;
            this._initialLocation = new Point(Math.Max(0, (screenSize.X - this.Width) / 2),
                                              Math.Max(0, (screenSize.Y - this.Height) / 2));
            this.Location = this._initialLocation;

            this._tabStrip = new TabStrip(session) {
                Parent = this
            };

            this._backButton = new StandardButton {
                Text   = "Back",
                Parent = this,
                Size   = new Point(48, 26)
            };

            this._forwardButton = new StandardButton {
                Text   = "Fwd",
                Parent = this,
                Size   = new Point(44, 26)
            };

            this._reloadButton = new StandardButton {
                Text   = "Reload",
                Parent = this,
                Size   = new Point(62, 26)
            };

            this._addressBar = new TextBox {
                Parent          = this,
                PlaceholderText = "Search or enter address",
                MaxLength       = 4096
            };

            this._goButton = new StandardButton {
                Text   = "Go",
                Parent = this,
                Size   = new Point(40, 26)
            };

            this._browserView = new BrowserView(session) {
                Parent = this
            };

            this.WireEvents();
            this.EnsureLayout();
        }

        private void WireEvents() {
            this._backButton.Click += (sender, args) => {
                this._browserView.ReleaseKeyboardCapture();
                this._session.GoBackAsync();
            };

            this._forwardButton.Click += (sender, args) => {
                this._browserView.ReleaseKeyboardCapture();
                this._session.GoForwardAsync();
            };

            this._reloadButton.Click += (sender, args) => {
                this._browserView.ReleaseKeyboardCapture();
                if (this._session.Status == BrowserSessionStatus.Running) {
                    this._session.ReloadOrStopAsync();
                } else {
                    this._session.StartAsync();
                }
            };

            this._goButton.Click += (sender, args) => this.NavigateFromAddressBar();

            this._addressBar.EnterPressed += (sender, args) => this.NavigateFromAddressBar();

            this._addressBar.InputFocusChanged += (sender, args) => {
                if (args.Value) {
                    this._browserView.ReleaseKeyboardCapture();
                }
            };

            this._tabStrip.TabSelected += (sender, args) => {
                this._browserView.ReleaseKeyboardCapture();
                this._session.SelectTabAsync(args.Value);
            };

            this._tabStrip.TabClosed += (sender, args) => {
                this._browserView.ReleaseKeyboardCapture();
                this._session.CloseTabAsync(args.Value);
            };

            this._tabStrip.NewTabRequested += (sender, args) => this._session.NewTabAsync();

            this._browserView.FocusAddressBarRequested += (sender, args) => this.FocusAddressBar();
            this._browserView.BackRequested          += (sender, args) => this._session.GoBackAsync();
            this._browserView.ForwardRequested       += (sender, args) => this._session.GoForwardAsync();
            this._browserView.ReloadRequested        += (sender, args) => this._session.ReloadOrStopAsync();
            this._browserView.NewTabRequested        += (sender, args) => this._session.NewTabAsync();
            this._browserView.CloseTabRequested      += (sender, args) => {
                BrowserTab active = this._session.ActiveTab;
                if (active != null) {
                    this._session.CloseTabAsync(active);
                }
            };
            this._browserView.SwitchTabRequested += (sender, args) => this._session.SelectRelativeTabAsync(args.Value);
        }

        private void FocusAddressBar() {
            this._browserView.ReleaseKeyboardCapture();
            this._addressBar.Focused = true;
        }

        private void NavigateFromAddressBar() {
            string text = this._addressBar.Text;
            this._browserView.ReleaseKeyboardCapture();
            this._addressBar.Focused = false;

            this._session.NavigateAsync(text);
            if (this._session.Status != BrowserSessionStatus.Running) {
                this._session.StartAsync();
            }

            this._browserView.CaptureKeyboard();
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
            Logger.Debug("Browser window shown at {location} on screen {screen}.", this.Location, screen);

            this.EnsureLayout();
            base.OnShown(e);
            this._session.StartAsync();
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
            // WindowBase2's constructor sets Visible = false, which calls OnHidden before our children exist.
            if (this._browserView != null) {
                this._browserView.ReleaseKeyboardCapture();
            }

            if (this._addressBar != null) {
                this._addressBar.Focused = false;
            }

            base.OnHidden(e);

            if (this._session != null && this._settings != null) {
                Logger.Debug("Browser window hidden.");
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
            } else if (this._browserView != null && this._settings != null && !this._settings.GetKeepBrowserRunning()) {
                this._session?.StopAsync();
            }
        }

        public override void UpdateContainer(GameTime gameTime) {
            // The overlay can be resized when the game window moves, changes resolution or UI scale.
            Point screen = GameService.Graphics.SpriteScreen.Size;
            if (screen != this._lastScreenSize && screen.X > 0 && screen.Y > 0) {
                this.ApplyScreenBounds(screen, firstShow: false);
            }

            this.LayoutChildren();
            this.UpdateUiState();
            base.UpdateContainer(gameTime);
        }

        private void EnsureLayout() {
            if (this._layoutInitialized) return;
            this.LayoutChildren();
            this._layoutInitialized = true;
        }

        private void LayoutChildren() {
            int width  = Math.Max(1, this.ContentRegion.Width);
            int height = Math.Max(1, this.ContentRegion.Height);

            const int pad = 2;
            const int tabHeight = 26;
            int toolbarY = tabHeight + 4;

            this._tabStrip.Location = new Point(pad, 0);
            this._tabStrip.Size     = new Point(Math.Max(1, width - pad * 2), tabHeight);

            int x = pad;

            this._backButton.Location = new Point(x, toolbarY + 1);
            x += this._backButton.Width + 3;

            this._forwardButton.Location = new Point(x, toolbarY + 1);
            x += this._forwardButton.Width + 3;

            this._reloadButton.Location = new Point(x, toolbarY + 1);
            x += this._reloadButton.Width + 5;

            int goWidth = this._goButton.Width;
            int addressWidth = Math.Max(120, width - x - goWidth - 4 - pad);

            this._addressBar.Location = new Point(x, toolbarY);
            this._addressBar.Size     = new Point(addressWidth, 27);

            this._goButton.Location = new Point(x + addressWidth + 4, toolbarY + 1);

            int viewY = toolbarY + 30;
            this._browserView.Location = new Point(0, viewY);
            this._browserView.Size     = new Point(width, Math.Max(64, height - viewY));
        }

        private void UpdateUiState() {
            int now = Environment.TickCount;

            if (this._session.Status == BrowserSessionStatus.Running
                && unchecked(now - this._lastStateRefreshTimestamp) >= StateRefreshIntervalMs) {
                this._lastStateRefreshTimestamp = now;
                this._session.RequestStateRefresh();
            }

            BrowserTab active = this._session.ActiveTab;

            this._backButton.Enabled    = active != null && active.CanGoBack;
            this._forwardButton.Enabled = active != null && active.CanGoForward;

            string reloadText = active != null && active.IsLoading ? "Stop" : "Reload";
            if (this._reloadButton.Text != reloadText) {
                this._reloadButton.Text = reloadText;
            }

            if (!this._addressBar.Focused) {
                string url = active?.Url;
                if (string.Equals(url, "about:blank", StringComparison.OrdinalIgnoreCase)) {
                    url = string.Empty;
                }

                url = url ?? string.Empty;

                if (!string.Equals(this._addressBar.Text, url, StringComparison.Ordinal)) {
                    this._addressBar.Text = url;
                }
            }

            string subtitle = this.BuildSubtitle(active);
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
            this._browserView?.ReleaseKeyboardCapture();
            base.DisposeControl();
        }

    }

}
