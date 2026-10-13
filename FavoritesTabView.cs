using System;
using Blish_HUD;
using Blish_HUD.Controls;
using Blish_HUD.Graphics.UI;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Browser {

    /// <summary>
    /// Placeholder for the future browser favorites / bookmarks view.
    /// </summary>
    public sealed class FavoritesTabView : View {

        private PlaceholderPanel _panel;

        protected override void Build(Container buildPanel) {
            this._panel = new PlaceholderPanel("Favorites", "Saved pages and bookmarks will appear here.") {
                Parent = buildPanel
            };
        }

        protected override void Unload() {
            this._panel?.Dispose();
            this._panel = null;
        }

    }

    /// <summary>
    /// Simple centered message used by placeholder sidebar tabs.
    /// </summary>
    public sealed class PlaceholderPanel : Control {

        private readonly string _title;
        private readonly string _message;

        public PlaceholderPanel(string title, string message) {
            this._title   = title;
            this._message = message;
            this.Size     = new Point(800, 500);
        }

        public override void DoUpdate(GameTime gameTime) {
            if (this.Parent != null) {
                Point targetSize = this.Parent.ContentRegion.Size;
                if (targetSize.X > 0 && targetSize.Y > 0 && this.Size != targetSize) {
                    this.Size = targetSize;
                }

                if (this.Location != Point.Zero) {
                    this.Location = Point.Zero;
                }
            }
        }

        protected override void Paint(SpriteBatch spriteBatch, Rectangle bounds) {
            int width = Math.Max(1, bounds.Width - 60);
            int centerY = bounds.Height / 2;

            Rectangle titleBounds = new Rectangle(30, Math.Max(0, centerY - 80), width, 50);
            Rectangle messageBounds = new Rectangle(30, Math.Max(0, centerY - 20), width, 100);

            spriteBatch.DrawStringOnCtrl(this,
                                         this._title,
                                         Content.DefaultFont32,
                                         titleBounds,
                                         Color.FromNonPremultiplied(255, 247, 222, 255),
                                         wrap: false,
                                         stroke: true,
                                         strokeDistance: 1,
                                         horizontalAlignment: HorizontalAlignment.Center,
                                         verticalAlignment: VerticalAlignment.Middle);

            spriteBatch.DrawStringOnCtrl(this,
                                         this._message,
                                         Content.DefaultFont16,
                                         messageBounds,
                                         Color.FromNonPremultiplied(226, 230, 238, 255),
                                         wrap: true,
                                         stroke: true,
                                         strokeDistance: 1,
                                         horizontalAlignment: HorizontalAlignment.Center,
                                         verticalAlignment: VerticalAlignment.Top);
        }

    }

}
