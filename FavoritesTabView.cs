using System;
using Blish_HUD;
using Blish_HUD.Controls;
using Blish_HUD.Graphics.UI;
using Blish_HUD.Input;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Browser {

    /// <summary>
    /// Sidebar tab with a simple list of favorite pages. Clicking one opens it in the
    /// Browser sidebar tab.
    /// </summary>
    public sealed class FavoritesTabView : View {

        private static readonly FavoriteEntry[] DefaultFavorites = {
            new FavoriteEntry("Guild Wars 2",      "https://www.guildwars2.com/"),
            new FavoriteEntry("Guild Wars 2 Wiki", "https://wiki.guildwars2.com/"),
            new FavoriteEntry("Blish HUD",         "https://blishhud.com/")
        };

        private readonly Action<string> _openFavorite;
        private FavoritesPanel _panel;

        public FavoritesTabView(Action<string> openFavorite) {
            this._openFavorite = openFavorite ?? throw new ArgumentNullException(nameof(openFavorite));
        }

        protected override void Build(Container buildPanel) {
            this._panel = new FavoritesPanel(this._openFavorite, DefaultFavorites) {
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

        private sealed class FavoriteEntry {

            public string Title { get; }
            public string Url { get; }

            public FavoriteEntry(string title, string url) {
                this.Title = title;
                this.Url   = url;
            }

        }

        private sealed class FavoritesPanel : Panel {

            private const int PadX        = 24;
            private const int PadTop      = 14;
            private const int PadBottom   = 20;
            private const int IntroHeight = 22;
            private const int IntroGap    = 12;
            private const int RowHeight   = 54;
            private const int RowSpacing  = 10;
            private const int MaxRowWidth = 640;

            private static readonly Color PanelColor = Color.FromNonPremultiplied(17, 19, 25, 238);
            private static readonly Color HintColor  = Color.FromNonPremultiplied(186, 192, 204, 255);

            private readonly Label _introLabel;
            private readonly FavoriteRow[] _rows;
            private Point _lastLayoutSize;

            public FavoritesPanel(Action<string> openFavorite, FavoriteEntry[] favorites) {
                this.Title           = "Favorites";
                this.ShowBorder      = true;
                this.ClipsBounds     = true;
                this.BackgroundColor = PanelColor;

                this._introLabel = new Label {
                    Parent              = this,
                    Text                = "Click a favorite to open it in the browser.",
                    Font                = Content.DefaultFont14,
                    TextColor           = HintColor,
                    VerticalAlignment   = VerticalAlignment.Middle,
                    HorizontalAlignment = HorizontalAlignment.Left
                };

                this._rows = new FavoriteRow[favorites.Length];
                for (int i = 0; i < favorites.Length; i++) {
                    string url = favorites[i].Url;
                    this._rows[i] = new FavoriteRow(favorites[i].Title, url, () => openFavorite(url)) {
                        Parent = this
                    };
                }
            }

            public override void UpdateContainer(GameTime gameTime) {
                Point size = this.ContentRegion.Size;
                if (size == this._lastLayoutSize) return;

                this._lastLayoutSize = size;
                this.LayoutChildren();
            }

            private void LayoutChildren() {
                int innerWidth  = Math.Max(1, this.ContentRegion.Width);
                int innerHeight = Math.Max(1, this.ContentRegion.Height);
                int rowWidth    = Math.Min(MaxRowWidth, Math.Max(160, innerWidth - PadX * 2));

                int y = PadTop;

                this._introLabel.Location = new Point(PadX, y);
                this._introLabel.Size     = new Point(Math.Max(1, innerWidth - PadX * 2), IntroHeight);
                y += IntroHeight + IntroGap;

                foreach (FavoriteRow row in this._rows) {
                    row.Location = new Point(PadX, y);
                    row.Size     = new Point(rowWidth, RowHeight);
                    y += RowHeight + RowSpacing;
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

            private static readonly Color RowColor         = Color.FromNonPremultiplied(255, 255, 255, 14);
            private static readonly Color RowHoverColor    = Color.FromNonPremultiplied(255, 255, 255, 28);
            private static readonly Color BorderColor      = Color.FromNonPremultiplied(255, 255, 255, 26);
            private static readonly Color BorderHoverColor = Color.FromNonPremultiplied(255, 215, 150, 110);
            private static readonly Color AccentColor      = Color.FromNonPremultiplied(255, 198, 112, 150);
            private static readonly Color AccentHoverColor = Color.FromNonPremultiplied(255, 221, 160, 255);
            private static readonly Color TitleColor       = Color.FromNonPremultiplied(244, 242, 234, 255);
            private static readonly Color TitleHoverColor  = Color.FromNonPremultiplied(255, 248, 228, 255);
            private static readonly Color UrlColor         = Color.FromNonPremultiplied(170, 180, 198, 255);
            private static readonly Color HintColor        = Color.FromNonPremultiplied(186, 192, 204, 255);

            private readonly string _title;
            private readonly string _url;
            private readonly Action _onClick;

            public FavoriteRow(string title, string url, Action onClick) {
                this._title   = title;
                this._url     = url;
                this._onClick = onClick;
            }

            protected override void OnMouseEntered(MouseEventArgs e) {
                base.OnMouseEntered(e);
                this.Invalidate();
            }

            protected override void OnMouseLeft(MouseEventArgs e) {
                base.OnMouseLeft(e);
                this.Invalidate();
            }

            protected override void OnClick(MouseEventArgs e) {
                Content.PlaySoundEffectByName(@"audio\button-click");
                base.OnClick(e);
                this._onClick?.Invoke();
            }

            protected override void Paint(SpriteBatch spriteBatch, Rectangle bounds) {
                bool hover = this.MouseOver;

                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, bounds, hover ? RowHoverColor : RowColor);

                Color border = hover ? BorderHoverColor : BorderColor;
                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(0, 0, bounds.Width, 1), border);
                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(0, bounds.Height - 1, bounds.Width, 1), border);
                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(bounds.Width - 1, 0, 1, bounds.Height), border);
                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(0, 0, 3, bounds.Height), hover ? AccentHoverColor : AccentColor);

                int textWidth = Math.Max(1, bounds.Width - 116);

                spriteBatch.DrawStringOnCtrl(this,
                                             this._title,
                                             Content.DefaultFont16,
                                             new Rectangle(18, 7, textWidth, 23),
                                             hover ? TitleHoverColor : TitleColor,
                                             false,
                                             false,
                                             1,
                                             HorizontalAlignment.Left,
                                             VerticalAlignment.Middle);

                spriteBatch.DrawStringOnCtrl(this,
                                             this._url,
                                             Content.DefaultFont12,
                                             new Rectangle(18, 29, textWidth, 18),
                                             UrlColor,
                                             false,
                                             false,
                                             1,
                                             HorizontalAlignment.Left,
                                             VerticalAlignment.Middle);

                spriteBatch.DrawStringOnCtrl(this,
                                             hover ? "Open >" : "Open",
                                             Content.DefaultFont14,
                                             new Rectangle(bounds.Width - 96, 0, 80, bounds.Height),
                                             hover ? AccentHoverColor : HintColor,
                                             false,
                                             false,
                                             1,
                                             HorizontalAlignment.Right,
                                             VerticalAlignment.Middle);
            }

        }

    }

}
