using System;
using System.Collections.Generic;
using Blish_HUD;
using Blish_HUD.Controls;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Browser {

    /// <summary>
    /// The browser tab's content: inner browser tab strip, navigation toolbar, address bar
    /// and the rendered browser viewport. This is rebuilt whenever the Browser sidebar tab
    /// is selected, while the underlying <see cref="BrowserSession"/> stays alive.
    /// </summary>
    public sealed class BrowserPanel : Container {

        private const int StateRefreshIntervalMs = 350;
        private const int FavoriteFeedbackDurationMs = 2500;

        private readonly BrowserSettings _settings;
        private readonly BrowserSession _session;
        private readonly HashSet<string> _favoriteUrlKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private readonly TabStrip _tabStrip;
        private readonly StandardButton _backButton;
        private readonly StandardButton _forwardButton;
        private readonly StandardButton _reloadButton;
        private readonly TextBox _addressBar;
        private readonly StandardButton _goButton;
        private readonly StandardButton _favoriteButton;
        private readonly BrowserView _browserView;

        private int _lastStateRefreshTimestamp;
        private long _favoriteFeedbackStartUtcTicks;
        private bool _showFavoriteFeedback;

        public BrowserPanel(BrowserSession session, BrowserSettings settings) {
            this._session  = session ?? throw new ArgumentNullException(nameof(session));
            this._settings = settings ?? throw new ArgumentNullException(nameof(settings));

            foreach (FavoriteItem favorite in settings.GetFavorites()) {
                string key = FavoritesHelper.GetUrlKey(favorite.Url);
                if (key.Length > 0) {
                    this._favoriteUrlKeys.Add(key);
                }
            }

            this.Size = new Point(800, 500);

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

            this._favoriteButton = new StandardButton {
                Text   = "Favorite",
                Parent = this,
                Size   = new Point(88, 26)
            };

            this._browserView = new BrowserView(session) {
                Parent = this
            };

            this.WireEvents();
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

            this._favoriteButton.Click += (sender, args) => {
                BrowserTab active = this._session.ActiveTab;
                if (!FavoritesHelper.AddCurrentPage(this._settings, active)) return;

                string key = FavoritesHelper.GetUrlKey(FavoritesHelper.GetPageUrl(active));
                if (key.Length > 0) {
                    this._favoriteUrlKeys.Add(key);
                }

                this.UpdateFavoriteButton(active);

                this._favoriteFeedbackStartUtcTicks = DateTime.UtcNow.Ticks;
                this._showFavoriteFeedback         = true;
            };

            this._addressBar.EnterPressed += (sender, args) => this.NavigateFromAddressBar();

            this._addressBar.InputFocusChanged += (sender, args) => {
                if (args.Value) {
                    this._browserView.ReleaseKeyboardCapture();
                    this.SelectAllAddressBarText();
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
            this.SelectAllAddressBarText();
        }

        private void SelectAllAddressBarText() {
            if (this._addressBar == null) return;

            this._addressBar.SelectionStart = 0;
            this._addressBar.SelectionEnd   = this._addressBar.Length;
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

        /// <summary>
        /// Releases browser keyboard capture and unfocuses the address bar, e.g. when the
        /// window is hidden or the Browser sidebar tab is left.
        /// </summary>
        public void ReleaseInputCapture() {
            this._browserView?.ReleaseKeyboardCapture();
            if (this._addressBar != null) {
                this._addressBar.Focused = false;
            }
        }

        public override void UpdateContainer(GameTime gameTime) {
            if (this.Parent != null) {
                Point parentSize = this.Parent.ContentRegion.Size;
                int topInset = (this.Parent as BrowserWindow)?.ContentTopInset ?? 0;
                Point targetSize = new Point(parentSize.X, Math.Max(1, parentSize.Y - topInset));
                Point targetLocation = new Point(0, topInset);

                if (parentSize.X > 0 && parentSize.Y > 0 && this.Size != targetSize) {
                    this.Size = targetSize;
                }

                if (this.Location != targetLocation) {
                    this.Location = targetLocation;
                }
            }

            this.LayoutChildren();
            this.UpdateUiState();

            if (this._showFavoriteFeedback) {
                double elapsedMs = (DateTime.UtcNow.Ticks - this._favoriteFeedbackStartUtcTicks) / (double)TimeSpan.TicksPerMillisecond;
                if (elapsedMs >= FavoriteFeedbackDurationMs) {
                    this._showFavoriteFeedback = false;
                }
            }

            base.UpdateContainer(gameTime);
        }

        public override void PaintAfterChildren(SpriteBatch spriteBatch, Rectangle bounds) {
            if (!this._showFavoriteFeedback) return;

            const string message = "Added to Favorites";
            int textWidth = (int)Math.Ceiling(Content.DefaultFont14.MeasureString(message).Width);
            int boxWidth  = textWidth + 30;
            int boxHeight = 28;
            var box = new Rectangle(Math.Max(8, bounds.Width - boxWidth - 12), 68, boxWidth, boxHeight);

            double elapsedMs = (DateTime.UtcNow.Ticks - this._favoriteFeedbackStartUtcTicks) / (double)TimeSpan.TicksPerMillisecond;
            float alpha = elapsedMs > FavoriteFeedbackDurationMs - 400
                ? (float)Math.Max(0.0, (FavoriteFeedbackDurationMs - elapsedMs) / 400.0)
                : 1f;

            Color background = Color.FromNonPremultiplied(26, 42, 32, 238) * alpha;
            Color border     = Color.FromNonPremultiplied(120, 220, 150, 220) * alpha;
            Color accent     = Color.FromNonPremultiplied(110, 220, 140, 255) * alpha;
            Color textColor  = Color.FromNonPremultiplied(240, 255, 242, 255) * alpha;

            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, box, background);
            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(box.Left, box.Top, box.Width, 1), border);
            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(box.Left, box.Bottom - 1, box.Width, 1), border);
            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(box.Right - 1, box.Top, 1, box.Height), border);
            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(box.Left, box.Top, 3, box.Height), accent);

            spriteBatch.DrawStringOnCtrl(this,
                                         message,
                                         Content.DefaultFont14,
                                         new Rectangle(box.Left + 12, box.Top, box.Width - 18, box.Height),
                                         textColor,
                                         false,
                                         false,
                                         1,
                                         HorizontalAlignment.Left,
                                         VerticalAlignment.Middle);
        }

        private void LayoutChildren() {
            int width  = Math.Max(1, this.Width);
            int height = Math.Max(1, this.Height);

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

            int goWidth       = this._goButton.Width;
            int favoriteWidth = this._favoriteButton.Width;
            int addressWidth  = Math.Max(120, width - x - goWidth - 4 - favoriteWidth - 4 - pad);

            this._addressBar.Location = new Point(x, toolbarY);
            this._addressBar.Size     = new Point(addressWidth, 27);

            this._goButton.Location       = new Point(x + addressWidth + 4, toolbarY + 1);
            this._favoriteButton.Location = new Point(this._goButton.Right + 4, toolbarY + 1);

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

            this.UpdateFavoriteButton(active);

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
        }

        private void UpdateFavoriteButton(BrowserTab active) {
            string url = FavoritesHelper.GetPageUrl(active);
            bool hasPage = !string.IsNullOrEmpty(url);
            bool exists  = hasPage && this._favoriteUrlKeys.Contains(FavoritesHelper.GetUrlKey(url));

            this._favoriteButton.Enabled = hasPage && !exists;
            this._favoriteButton.Text    = exists ? "In Favorites" : "Favorite";

            if (!hasPage) {
                this._favoriteButton.BasicTooltipText = "Open a page first.";
            } else if (exists) {
                this._favoriteButton.BasicTooltipText = "This page is already in your favorites.";
            } else {
                this._favoriteButton.BasicTooltipText = "Add this page to Favorites";
            }
        }

        protected override void DisposeControl() {
            this.ReleaseInputCapture();
            base.DisposeControl();
        }

    }

}
