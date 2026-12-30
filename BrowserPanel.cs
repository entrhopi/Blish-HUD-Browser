using System;
using System.Collections.Generic;
using Blish_HUD;
using Blish_HUD.Controls;
using Blish_HUD.Input;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Browser {

    /// <summary>
    /// The browser tab's content: inner browser tab strip, navigation toolbar, address bar
    /// and the rendered browser viewport. This is rebuilt whenever the Browser sidebar tab
    /// is selected, while the underlying <see cref="BrowserSession"/> stays alive.
    /// </summary>
    public sealed class BrowserPanel : Container {

        private const int StateRefreshIntervalMs = 350;
        private const int FavoriteFeedbackDurationMs = 2500;
        private const int FindDebounceMs = 180;
        private const int ZoomIndicatorDurationMs = 1400;

        private readonly BrowserSettings _settings;
        private readonly BrowserSession _session;
        private readonly HashSet<string> _favoriteUrlKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly object _findResultLock = new object();

        private readonly TabStrip _tabStrip;
        private readonly StandardButton _backButton;
        private readonly StandardButton _forwardButton;
        private readonly StandardButton _reloadButton;
        private readonly TextBox _addressBar;
        private readonly StandardButton _goButton;
        private readonly StandardButton _favoriteButton;
        private readonly BrowserView _browserView;
        private readonly FindBar _findBar;

        private int _lastStateRefreshTimestamp;
        private long _favoriteFeedbackStartUtcTicks;
        private bool _showFavoriteFeedback;

        private BrowserTab _findTab;
        private string _findUrl = string.Empty;
        private string _findQuery = string.Empty;
        private bool _findBarVisible;
        private bool _findQueryDirty;
        private int _findQueryDueTick;
        private long _findRequestCounter;
        private long _findResultId;
        private int _findResultCount;
        private int _findResultIndex;
        private long _findShownResultId;

        private bool _showZoomIndicator;
        private int _zoomIndicatorStartTick;

        public event EventHandler CloseWindowRequested;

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

            this._findBar = new FindBar {
                Parent = this
            };

            this.WireEvents();
        }

        private void WireEvents() {
            this._backButton.Click += (sender, args) => {
                this.DismissFindBarForNavigation();
                this._browserView.ReleaseKeyboardCapture();
                this._session.GoBackAsync();
            };

            this._forwardButton.Click += (sender, args) => {
                this.DismissFindBarForNavigation();
                this._browserView.ReleaseKeyboardCapture();
                this._session.GoForwardAsync();
            };

            this._reloadButton.Click += (sender, args) => {
                this.DismissFindBarForNavigation();
                this._browserView.ReleaseKeyboardCapture();
                if (this._session.Status == BrowserSessionStatus.Running) {
                    this._session.ReloadOrStopAsync();
                } else {
                    this._session.StartAsync();
                }
            };

            this._goButton.Click += (sender, args) => this.NavigateFromAddressBar();

            this._favoriteButton.Click += (sender, args) => {
                this.DismissFindBarForNavigation();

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
                    this.CloseFindBar(clearHighlights: true, focusPage: false);
                    this._browserView.ReleaseKeyboardCapture();
                    this.SelectAllAddressBarText();
                }
            };

            this._tabStrip.TabSelected += (sender, args) => {
                this.DismissFindBarForNavigation();
                this._browserView.ReleaseKeyboardCapture();
                this._session.SelectTabAsync(args.Value);
            };

            this._tabStrip.TabClosed += (sender, args) => {
                this.DismissFindBarForNavigation();
                this._browserView.ReleaseKeyboardCapture();
                this._session.CloseTabAsync(args.Value);
            };

            this._tabStrip.NewTabRequested += (sender, args) => {
                this.DismissFindBarForNavigation();
                this._session.NewTabAsync();
            };

            this._findBar.QueryChanged      += (sender, args) => this.OnFindQueryChanged();
            this._findBar.NextRequested     += (sender, args) => this.MoveFindSelection(forward: true);
            this._findBar.PreviousRequested += (sender, args) => this.MoveFindSelection(forward: false);
            this._findBar.CloseRequested    += (sender, args) => this.CloseFindBar(clearHighlights: true, focusPage: true);

            GameService.Input.Keyboard.KeyPressed += this.OnGlobalKeyPressed;
        }

        internal bool HandleBrowserShortcut(BrowserShortcut shortcut) {
            switch (shortcut) {
                case BrowserShortcut.FocusAddressBar:
                    this.FocusAddressBar();
                    return true;
                case BrowserShortcut.Find:
                    if (this._findBarVisible && this._findBar.IsInputFocused) {
                        this._findBar.FocusInput(selectAll: true);
                    } else {
                        this.ShowFindBar();
                    }
                    return true;
                case BrowserShortcut.ZoomIn:
                    this.RequestZoom(1);
                    return true;
                case BrowserShortcut.ZoomOut:
                    this.RequestZoom(-1);
                    return true;
                case BrowserShortcut.ZoomReset:
                    this.RequestZoom(0);
                    return true;
                case BrowserShortcut.Back:
                    this.DismissFindBarForNavigation();
                    this.FocusPageForNavigation();
                    this._session.GoBackAsync();
                    return true;
                case BrowserShortcut.Forward:
                    this.DismissFindBarForNavigation();
                    this.FocusPageForNavigation();
                    this._session.GoForwardAsync();
                    return true;
                case BrowserShortcut.Reload:
                    this.DismissFindBarForNavigation();
                    this._session.ReloadOrStopAsync();
                    return true;
                case BrowserShortcut.NewTab:
                    this.DismissFindBarForNavigation();
                    this.FocusPageForNavigation();
                    this._session.NewTabAsync();
                    return true;
                case BrowserShortcut.ReopenClosedTab:
                    this.DismissFindBarForNavigation();
                    this.FocusPageForNavigation();
                    this._session.ReopenClosedTabAsync();
                    return true;
                case BrowserShortcut.CloseTab: {
                    this.DismissFindBarForNavigation();
                    this.FocusPageForNavigation();
                    BrowserTab active = this._session.ActiveTab;
                    if (active != null) {
                        this._session.CloseTabAsync(active);
                    }
                    return true;
                }
                case BrowserShortcut.CloseWindow:
                    this.CloseWindowRequested?.Invoke(this, EventArgs.Empty);
                    return true;
                case BrowserShortcut.NextTab:
                    this.DismissFindBarForNavigation();
                    this.FocusPageForNavigation();
                    this._session.SelectRelativeTabAsync(1);
                    return true;
                case BrowserShortcut.PreviousTab:
                    this.DismissFindBarForNavigation();
                    this.FocusPageForNavigation();
                    this._session.SelectRelativeTabAsync(-1);
                    return true;
                default:
                    return false;
            }
        }

        private void FocusPageForNavigation() {
            if (this._addressBar != null && this._addressBar.Focused) {
                this._addressBar.Focused = false;
            }
            this._browserView.CaptureKeyboard();
        }

        private void FocusAddressBar() {
            this.CloseFindBar(clearHighlights: true, focusPage: false);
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
            this.DismissFindBarForNavigation();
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
            this.CloseFindBar(clearHighlights: true, focusPage: false);
            this._browserView?.ReleaseKeyboardCapture();
            if (this._addressBar != null) {
                this._addressBar.Focused = false;
            }
        }

        public override void UpdateContainer(GameTime gameTime) {
            if (this.Parent != null) {
                Point targetSize = this.Parent.ContentRegion.Size;
                if (targetSize.X > 0 && targetSize.Y > 0 && this.Size != targetSize) {
                    this.Size = targetSize;
                }

                if (this.Location != Point.Zero) {
                    this.Location = Point.Zero;
                }
            }

            this.LayoutChildren();
            this.UpdateUiState();
            this.UpdateFindState();

            if (this._showFavoriteFeedback) {
                double elapsedMs = (DateTime.UtcNow.Ticks - this._favoriteFeedbackStartUtcTicks) / (double)TimeSpan.TicksPerMillisecond;
                if (elapsedMs >= FavoriteFeedbackDurationMs) {
                    this._showFavoriteFeedback = false;
                }
            }

            if (this._showZoomIndicator
                && unchecked(Environment.TickCount - this._zoomIndicatorStartTick) >= ZoomIndicatorDurationMs) {
                this._showZoomIndicator = false;
            }

            base.UpdateContainer(gameTime);
        }

        public override void PaintAfterChildren(SpriteBatch spriteBatch, Rectangle bounds) {
            if (this._showZoomIndicator) {
                this.PaintZoomIndicator(spriteBatch);
            }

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

        private void RequestZoom(int direction) {
            this._session.AdjustZoomAsync(direction);
            this._showZoomIndicator = true;
            this._zoomIndicatorStartTick = Environment.TickCount;
        }

        private void PaintZoomIndicator(SpriteBatch spriteBatch) {
            int percent = (int)Math.Round(this._session.ActiveZoomFactor * 100.0);
            string text = "Zoom " + percent.ToString() + "%";
            int textWidth = (int)Math.Ceiling(Content.DefaultFont14.MeasureString(text).Width);
            int boxWidth  = textWidth + 24;
            const int boxHeight = 26;

            var box = new Rectangle(this._browserView.Left + 12, this._browserView.Top + 10, boxWidth, boxHeight);
            int elapsed = unchecked(Environment.TickCount - this._zoomIndicatorStartTick);
            float alpha = elapsed > ZoomIndicatorDurationMs - 300
                ? Math.Max(0f, (ZoomIndicatorDurationMs - elapsed) / 300f)
                : 1f;

            Color background = Color.FromNonPremultiplied(20, 16, 12, 238) * alpha;
            Color border     = Color.FromNonPremultiplied(126, 101, 62, 230) * alpha;
            Color accent     = Color.FromNonPremultiplied(235, 176, 92, 255) * alpha;
            Color textColor  = Color.FromNonPremultiplied(244, 232, 208, 255) * alpha;

            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, box, background);
            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(box.Left, box.Top, 3, box.Height), accent);
            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(box.Left, box.Bottom - 1, box.Width, 1), border);
            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(box.Right - 1, box.Top, 1, box.Height), border);

            spriteBatch.DrawStringOnCtrl(this,
                                         text,
                                         Content.DefaultFont14,
                                         new Rectangle(box.Left + 10, box.Top, box.Width - 14, box.Height),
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

            this._findBar.Location = new Point(Math.Max(8, width - FindBar.BarWidth - 12), viewY + 10);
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

        private void ShowFindBar() {
            if (this._addressBar != null && this._addressBar.Focused) {
                this._addressBar.Focused = false;
            }
            this._browserView.ReleaseKeyboardCapture();

            this._findTab       = this._session.ActiveTab;
            this._findUrl       = this._findTab?.Url ?? string.Empty;
            this._findBarVisible = true;
            this._findBar.ShowBar();
            this.LayoutChildren();

            this._findQuery      = this._findBar.Query;
            this._findQueryDirty = false;
            this._findBar.FocusInput(selectAll: true);

            if (!string.IsNullOrEmpty(this._findQuery)) {
                this._findBar.SetStatus("...", false);
                this.RequestFind(this._findQuery, forward: true, restart: true);
            } else {
                this._findBar.SetStatus(string.Empty, false);
            }
        }

        private void CloseFindBar(bool clearHighlights, bool focusPage) {
            if (!this._findBarVisible) return;

            this._findBarVisible  = false;
            this._findQueryDirty  = false;
            this._findTab         = null;
            this._findUrl         = string.Empty;
            this._findBar.HideBar();

            if (clearHighlights) {
                this.RequestFind(string.Empty, forward: true, restart: true);
            }

            if (focusPage) {
                this._browserView.CaptureKeyboard();
            }
        }

        private void DismissFindBarForNavigation() {
            this.CloseFindBar(clearHighlights: true, focusPage: false);
        }

        private void OnFindQueryChanged() {
            if (!this._findBarVisible) return;

            this._findQuery = this._findBar.Query;

            if (string.IsNullOrEmpty(this._findQuery)) {
                this._findQueryDirty = false;
                this._findBar.SetStatus(string.Empty, false);
                this.RequestFind(string.Empty, forward: true, restart: true);
            } else {
                this._findQueryDirty = true;
                this._findQueryDueTick = unchecked(Environment.TickCount + FindDebounceMs);
                this._findBar.SetStatus("...", false);
            }
        }

        private void MoveFindSelection(bool forward) {
            if (!this._findBarVisible || string.IsNullOrEmpty(this._findQuery)) return;

            this._findQueryDirty = false;
            this.RequestFind(this._findQuery, forward, restart: false);
        }

        private void RequestFind(string query, bool forward, bool restart) {
            long requestId;
            lock (this._findResultLock) {
                requestId = ++this._findRequestCounter;
            }

            this._session.FindInPageAsync(query, forward, restart, (count, index) => {
                lock (this._findResultLock) {
                    if (requestId < this._findRequestCounter) return;

                    this._findResultId    = requestId;
                    this._findResultCount = count;
                    this._findResultIndex = index;
                }
            });
        }

        private void UpdateFindState() {
            if (!this._findBarVisible) return;

            BrowserTab active = this._session.ActiveTab;
            if (this._findTab != null
                && active != null
                && (!ReferenceEquals(active, this._findTab)
                    || !string.Equals(active.Url ?? string.Empty, this._findUrl, StringComparison.Ordinal))) {
                this.CloseFindBar(clearHighlights: true, focusPage: false);
                return;
            }

            int now = Environment.TickCount;
            if (this._findQueryDirty && unchecked(now - this._findQueryDueTick) >= 0) {
                this._findQueryDirty = false;
                this.RequestFind(this._findQuery, forward: true, restart: true);
            }

            long resultId;
            int count;
            int index;
            lock (this._findResultLock) {
                resultId = this._findResultId;
                count    = this._findResultCount;
                index    = this._findResultIndex;
            }

            if (resultId == this._findShownResultId) return;
            this._findShownResultId = resultId;

            if (string.IsNullOrEmpty(this._findQuery)) {
                this._findBar.SetStatus(string.Empty, false);
            } else if (count <= 0) {
                this._findBar.SetStatus("0/0", false);
            } else {
                int displayIndex = Math.Max(0, Math.Min(index, count - 1));
                this._findBar.SetStatus((displayIndex + 1).ToString() + "/" + count.ToString(), true);
            }
        }

        private void OnGlobalKeyPressed(object sender, KeyboardEventArgs e) {
            if (!this._findBarVisible || e == null) return;

            if (e.Key == Keys.Escape) {
                this.CloseFindBar(clearHighlights: true, focusPage: true);
            }
        }

        protected override void DisposeControl() {
            GameService.Input.Keyboard.KeyPressed -= this.OnGlobalKeyPressed;
            this.ReleaseInputCapture();
            base.DisposeControl();
        }

    }

}
