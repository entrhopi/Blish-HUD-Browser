using System;
using System.Collections.Generic;
using Blish_HUD;
using Blish_HUD.Controls;
using Blish_HUD.Graphics.UI;
using Blish_HUD.Input;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Extended.BitmapFonts;

namespace Browser {

    /// <summary>
    /// Sidebar tab with the user's favorite pages. Clicking a favorite opens it in a new
    /// browser tab; favorites can be removed individually. New favorites are added from the
    /// Add Favorite button on the Browser tab.
    /// </summary>
    public sealed class FavoritesTabView : View {

        private readonly BrowserSettings _settings;
        private readonly Action<string> _openFavorite;
        private FavoritesPanel _panel;

        public FavoritesTabView(BrowserSettings settings, Action<string> openFavorite) {
            this._settings     = settings ?? throw new ArgumentNullException(nameof(settings));
            this._openFavorite = openFavorite ?? throw new ArgumentNullException(nameof(openFavorite));
        }

        protected override void Build(Container buildPanel) {
            this._panel = new FavoritesPanel(this._settings, this._openFavorite) {
                Parent           = buildPanel,
                Location         = Point.Zero,
                Size             = buildPanel.ContentRegion.Size,
                WidthSizingMode  = SizingMode.Fill,
                HeightSizingMode = SizingMode.Fill
            };
        }

        protected override void Unload() {
            this._panel?.Dispose();
            this._panel = null;
        }

        private sealed class FavoritesPanel : Panel {

            private const int PadX        = 24;
            private const int PadTop      = 14;
            private const int PadBottom   = 20;
            private const int IntroHeight = 24;
            private const int IntroGap    = 12;
            private const int RowHeight   = 54;
            private const int RowSpacing  = 10;
            private const int EmptyHeight = 24;
            private const int MaxRowWidth = 640;

            private static readonly Color PanelColor = Color.FromNonPremultiplied(17, 19, 25, 238);
            private static readonly Color HintColor  = Color.FromNonPremultiplied(186, 192, 204, 255);

            private readonly BrowserSettings _settings;
            private readonly Action<string> _openFavorite;

            private readonly Label _introLabel;
            private readonly Label _emptyLabel;
            private readonly List<FavoriteItem> _favorites;
            private readonly List<FavoriteRow> _rows = new List<FavoriteRow>();

            private bool _rowsDirty = true;
            private bool _layoutDirty = true;
            private Point _lastLayoutSize;

            public FavoritesPanel(BrowserSettings settings, Action<string> openFavorite) {
                this._settings     = settings;
                this._openFavorite = openFavorite;
                this._favorites    = settings.GetFavorites();

                this.Title           = "Favorites";
                this.ShowBorder      = true;
                this.ClipsBounds     = true;
                this.BackgroundColor = PanelColor;

                this._introLabel = new Label {
                    Parent              = this,
                    Text                = "Click a favorite to open it in a new tab. Use Favorite in the browser tab to save a page.",
                    Font                = Content.DefaultFont14,
                    TextColor           = HintColor,
                    VerticalAlignment   = VerticalAlignment.Middle,
                    HorizontalAlignment = HorizontalAlignment.Left
                };

                this._emptyLabel = new Label {
                    Parent              = this,
                    Text                = "No favorites yet. Open a page in the browser and click Favorite.",
                    Font                = Content.DefaultFont14,
                    TextColor           = HintColor,
                    VerticalAlignment   = VerticalAlignment.Middle,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Visible             = false
                };
            }

            public override void UpdateContainer(GameTime gameTime) {
                if (this._rowsDirty) {
                    this._rowsDirty = false;
                    this.RebuildRows();
                    this._layoutDirty = true;
                }

                Point size = this.ContentRegion.Size;
                if (this._layoutDirty || size != this._lastLayoutSize) {
                    this._layoutDirty    = false;
                    this._lastLayoutSize = size;
                    this.LayoutChildren();
                }
            }

            private void RebuildRows() {
                foreach (FavoriteRow row in this._rows) {
                    row.Dispose();
                }

                this._rows.Clear();

                foreach (FavoriteItem favorite in this._favorites) {
                    string url = favorite.Url;
                    var row = new FavoriteRow(favorite.Title,
                                              url,
                                              () => this._openFavorite(url),
                                              () => this.RemoveFavorite(url)) {
                        Parent = this
                    };

                    this._rows.Add(row);
                }

                this._emptyLabel.Visible = this._rows.Count == 0;
            }

            private void RemoveFavorite(string url) {
                int index = this.FindFavoriteIndex(url);
                if (index < 0) return;

                this._favorites.RemoveAt(index);
                this._settings.SetFavorites(this._favorites);
                this._rowsDirty = true;
            }

            private int FindFavoriteIndex(string url) {
                for (int i = 0; i < this._favorites.Count; i++) {
                    if (FavoritesHelper.UrlEquals(this._favorites[i].Url, url)) {
                        return i;
                    }
                }

                return -1;
            }

            private void LayoutChildren() {
                int innerWidth  = Math.Max(1, this.ContentRegion.Width);
                int innerHeight = Math.Max(1, this.ContentRegion.Height);
                int rowWidth    = Math.Min(MaxRowWidth, Math.Max(160, innerWidth - PadX * 2));

                int y = PadTop;

                this._introLabel.Location = new Point(PadX, y);
                this._introLabel.Size     = new Point(Math.Max(1, innerWidth - PadX * 2), IntroHeight);
                y += IntroHeight + IntroGap;

                if (this._rows.Count == 0) {
                    this._emptyLabel.Location = new Point(PadX, y);
                    this._emptyLabel.Size     = new Point(rowWidth, EmptyHeight);
                    y += EmptyHeight + RowSpacing;
                } else {
                    foreach (FavoriteRow row in this._rows) {
                        row.Location = new Point(PadX, y);
                        row.Size     = new Point(rowWidth, RowHeight);
                        y += RowHeight + RowSpacing;
                    }
                }

                int contentHeight = y - RowSpacing + PadBottom;
                bool needScroll   = contentHeight > innerHeight;

                if (this.CanScroll != needScroll) {
                    this.CanScroll = needScroll;
                    if (!needScroll) {
                        this.VerticalScrollOffset = 0;
                    }
                }
            }

        }

        private sealed class FavoriteRow : Control {

            private const int RemoveButtonSize   = 24;
            private const int RemoveButtonMargin = 14;

            private static readonly Color RowColor          = Color.FromNonPremultiplied(255, 255, 255, 14);
            private static readonly Color RowHoverColor     = Color.FromNonPremultiplied(255, 255, 255, 28);
            private static readonly Color BorderColor       = Color.FromNonPremultiplied(255, 255, 255, 26);
            private static readonly Color BorderHoverColor  = Color.FromNonPremultiplied(255, 215, 150, 110);
            private static readonly Color AccentColor       = Color.FromNonPremultiplied(255, 198, 112, 150);
            private static readonly Color AccentHoverColor  = Color.FromNonPremultiplied(255, 221, 160, 255);
            private static readonly Color TitleColor        = Color.FromNonPremultiplied(244, 242, 234, 255);
            private static readonly Color TitleHoverColor   = Color.FromNonPremultiplied(255, 248, 228, 255);
            private static readonly Color UrlColor          = Color.FromNonPremultiplied(170, 180, 198, 255);
            private static readonly Color RemoveColor       = Color.FromNonPremultiplied(196, 202, 214, 255);
            private static readonly Color RemoveHoverColor  = Color.FromNonPremultiplied(255, 238, 232, 255);
            private static readonly Color RemoveBgColor     = Color.FromNonPremultiplied(255, 255, 255, 14);
            private static readonly Color RemoveBgHover     = Color.FromNonPremultiplied(120, 45, 45, 190);
            private static readonly Color RemoveBorder      = Color.FromNonPremultiplied(255, 255, 255, 36);
            private static readonly Color RemoveBorderHover = Color.FromNonPremultiplied(255, 150, 140, 200);

            private readonly string _title;
            private readonly string _url;
            private readonly Action _onOpen;
            private readonly Action _onRemove;

            public FavoriteRow(string title, string url, Action onOpen, Action onRemove) {
                this._title    = title;
                this._url      = url;
                this._onOpen   = onOpen;
                this._onRemove = onRemove;
            }

            protected override void OnMouseEntered(MouseEventArgs e) {
                base.OnMouseEntered(e);
                this.Invalidate();
            }

            protected override void OnMouseLeft(MouseEventArgs e) {
                base.OnMouseLeft(e);
                this.Invalidate();
            }

            protected override void OnMouseMoved(MouseEventArgs e) {
                base.OnMouseMoved(e);
                this.Invalidate();
            }

            protected override void OnClick(MouseEventArgs e) {
                Content.PlaySoundEffectByName(@"audio\button-click");
                base.OnClick(e);

                if (GetRemoveRegion(this.Width, this.Height).Contains(this.RelativeMousePosition)) {
                    this._onRemove?.Invoke();
                } else {
                    this._onOpen?.Invoke();
                }
            }

            private static Rectangle GetRemoveRegion(int width, int height) {
                return new Rectangle(width - RemoveButtonMargin - RemoveButtonSize,
                                     (height - RemoveButtonSize) / 2,
                                     RemoveButtonSize,
                                     RemoveButtonSize);
            }

            private static string TruncateText(string text, BitmapFont font, int maxWidth) {
                if (string.IsNullOrEmpty(text) || maxWidth <= 0) return string.Empty;
                if (font.MeasureString(text).Width <= maxWidth) return text;

                const string ellipsis = "...";
                for (int length = text.Length - 1; length > 0; length--) {
                    string candidate = text.Substring(0, length).TrimEnd() + ellipsis;
                    if (font.MeasureString(candidate).Width <= maxWidth) {
                        return candidate;
                    }
                }

                return ellipsis;
            }

            protected override void Paint(SpriteBatch spriteBatch, Rectangle bounds) {
                bool hover = this.MouseOver;
                Rectangle removeRect = GetRemoveRegion(bounds.Width, bounds.Height);
                bool removeHover = hover && removeRect.Contains(this.RelativeMousePosition);

                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, bounds, hover ? RowHoverColor : RowColor);

                Color border = hover ? BorderHoverColor : BorderColor;
                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(0, 0, bounds.Width, 1), border);
                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(0, bounds.Height - 1, bounds.Width, 1), border);
                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(bounds.Width - 1, 0, 1, bounds.Height), border);
                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(0, 0, 3, bounds.Height), hover ? AccentHoverColor : AccentColor);

                int textWidth = Math.Max(1, bounds.Width - 70);
                Rectangle titleRect = new Rectangle(18, 7, textWidth, 23);
                Rectangle urlRect   = new Rectangle(18, 29, textWidth, 18);

                spriteBatch.DrawStringOnCtrl(this,
                                             TruncateText(this._title, Content.DefaultFont16, titleRect.Width),
                                             Content.DefaultFont16,
                                             titleRect,
                                             hover ? TitleHoverColor : TitleColor,
                                             false,
                                             false,
                                             1,
                                             HorizontalAlignment.Left,
                                             VerticalAlignment.Middle);

                spriteBatch.DrawStringOnCtrl(this,
                                             TruncateText(this._url, Content.DefaultFont12, urlRect.Width),
                                             Content.DefaultFont12,
                                             urlRect,
                                             UrlColor,
                                             false,
                                             false,
                                             1,
                                             HorizontalAlignment.Left,
                                             VerticalAlignment.Middle);

                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, removeRect, removeHover ? RemoveBgHover : RemoveBgColor);

                Color removeBorder = removeHover ? RemoveBorderHover : RemoveBorder;
                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(removeRect.Left, removeRect.Top, removeRect.Width, 1), removeBorder);
                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(removeRect.Left, removeRect.Bottom - 1, removeRect.Width, 1), removeBorder);
                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(removeRect.Left, removeRect.Top, 1, removeRect.Height), removeBorder);
                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(removeRect.Right - 1, removeRect.Top, 1, removeRect.Height), removeBorder);

                spriteBatch.DrawStringOnCtrl(this,
                                             "X",
                                             Content.DefaultFont16,
                                             removeRect,
                                             removeHover ? RemoveHoverColor : RemoveColor,
                                             false,
                                             false,
                                             1,
                                             HorizontalAlignment.Center,
                                             VerticalAlignment.Middle);
            }

        }

    }

}
