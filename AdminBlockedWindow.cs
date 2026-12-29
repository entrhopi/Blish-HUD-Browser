using System;
using System.Security.Principal;
using Blish_HUD;
using Blish_HUD.Content;
using Blish_HUD.Controls;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Browser {

    /// <summary>
    /// Detects whether the Blish HUD process (and therefore the browser it would launch) is
    /// running with administrator privileges.
    /// </summary>
    internal static class AdminPrivileges {

        private static bool? _isElevated;

        public static bool IsElevated {
            get {
                if (_isElevated.HasValue) return _isElevated.Value;

                bool elevated = false;
                try {
                    using (WindowsIdentity identity = WindowsIdentity.GetCurrent()) {
                        if (identity != null) {
                            elevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
                        }
                    }
                } catch {
                    elevated = false;
                }

                _isElevated = elevated;
                return elevated;
            }
        }

    }

    /// <summary>
    /// Window displayed instead of the browser while Blish HUD is running as administrator.
    /// No browser session or content is created in this state.
    /// </summary>
    public sealed class AdminBlockedWindow : WindowBase2 {

        private static readonly Rectangle WindowRigidRegion = new Rectangle(40, 26, 913, 691);
        private static readonly Rectangle ContentRegionRect  = new Rectangle(90, 17, 831, 668);
        private static readonly Point DefaultWindowSize      = new Point(1180, 800);

        private const int MinWindowWidth  = 760;
        private const int MinWindowHeight = 520;

        private readonly Texture2D _emblemTexture;
        private Texture2D _emblemPlaceholder;
        private Point _initialLocation;
        private Point _lastScreenSize = Point.Zero;

        public AdminBlockedWindow(Texture2D emblem) : base() {
            this.ConstructWindow(AsyncTexture2D.FromAssetId(155976), WindowRigidRegion, ContentRegionRect, DefaultWindowSize);

            this.Padding     = new Thickness(this.Padding.Top, this.Padding.Right, this.Padding.Bottom, 0);
            this.ClipsBounds = true;

            this.Title    = "Magitech Browser";
            this.Subtitle = "Disabled";

            this._emblemTexture = emblem;
            if (emblem != null) {
                this._emblemPlaceholder = CreateTransparentTexture();
                this.Emblem             = this._emblemPlaceholder;
            }

            this.CanClose           = true;
            this.CanCloseWithEscape = true;
            this.CanResize          = true;
            this.SavesPosition      = false;
            this.SavesSize          = false;

            Point screenSize = GameService.Graphics.SpriteScreen.Size;
            this._initialLocation = new Point(Math.Max(0, (screenSize.X - this.Width) / 2),
                                              Math.Max(0, (screenSize.Y - this.Height) / 2));
            this.Location = this._initialLocation;
        }

        protected override Point HandleWindowResize(Point newSize) {
            Point screen = GameService.Graphics.SpriteScreen.Size;
            int maxWidth  = Math.Max(MinWindowWidth, screen.X);
            int maxHeight = Math.Max(MinWindowHeight, screen.Y);

            return new Point(MathHelper.Clamp(newSize.X, MinWindowWidth, maxWidth),
                             MathHelper.Clamp(newSize.Y, MinWindowHeight, maxHeight));
        }

        protected override void OnShown(EventArgs e) {
            Point screen = GameService.Graphics.SpriteScreen.Size;
            this.ApplyScreenBounds(screen, firstShow: this._lastScreenSize == Point.Zero);
            base.OnShown(e);
        }

        public override void UpdateContainer(GameTime gameTime) {
            // The overlay can be resized when the game window moves, changes resolution or UI scale.
            Point screen = GameService.Graphics.SpriteScreen.Size;
            if (screen != this._lastScreenSize && screen.X > 0 && screen.Y > 0) {
                this.ApplyScreenBounds(screen, firstShow: this._lastScreenSize == Point.Zero);
            }

            base.UpdateContainer(gameTime);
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

        public void HandleGameClosed() {
            if (this.Visible) {
                this.Visible = false;
            }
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

        public override void PaintAfterChildren(SpriteBatch spriteBatch, Rectangle bounds) {
            this.PaintBlockedMessage(spriteBatch);
            base.PaintAfterChildren(spriteBatch, bounds);
        }

        private void PaintBlockedMessage(SpriteBatch spriteBatch) {
            Rectangle content = new Rectangle(this.ContentRegion.X, this.ContentRegion.Y, this.ContentRegion.Width, this.ContentRegion.Height);
            if (content.Width <= 0 || content.Height <= 0) return;

            Color panelBackground = Color.FromNonPremultiplied(26, 16, 16, 242);
            Color panelBorder     = Color.FromNonPremultiplied(200, 95, 70, 180);
            Color panelAccent     = Color.FromNonPremultiplied(235, 130, 60, 255);
            Color titleColor      = Color.FromNonPremultiplied(255, 238, 214, 255);
            Color subtitleColor   = Color.FromNonPremultiplied(255, 190, 130, 255);
            Color bodyColor       = Color.FromNonPremultiplied(244, 228, 214, 255);
            Color footerColor     = Color.FromNonPremultiplied(255, 221, 160, 255);
            Color iconTextColor   = Color.FromNonPremultiplied(40, 18, 16, 255);

            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, content, panelBackground);
            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(content.Left, content.Top, content.Width, 2), panelAccent);
            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(content.Left, content.Bottom - 1, content.Width, 1), panelBorder);
            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(content.Left, content.Top, 1, content.Height), panelBorder);
            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(content.Right - 1, content.Top, 1, content.Height), panelBorder);

            int textWidth = Math.Max(200, Math.Min(760, content.Width - 80));
            int textX     = content.X + (content.Width - textWidth) / 2;

            const int iconSize    = 56;
            const int titleHeight = 44;
            const int subHeight   = 26;
            const int bodyHeight  = 70;
            const int footHeight  = 44;
            int totalHeight = iconSize + 14 + titleHeight + 2 + subHeight + 16 + bodyHeight + 12 + footHeight;
            int y = content.Top + Math.Max(24, (content.Height - totalHeight) / 2);

            var iconBounds = new Rectangle(content.X + (content.Width - iconSize) / 2, y, iconSize, iconSize);
            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, iconBounds, panelAccent);
            spriteBatch.DrawStringOnCtrl(this,
                                         "!",
                                         Content.DefaultFont32,
                                         iconBounds,
                                         iconTextColor,
                                         false,
                                         false,
                                         1,
                                         HorizontalAlignment.Center,
                                         VerticalAlignment.Middle);
            y += iconSize + 14;

            var titleBounds = new Rectangle(textX, y, textWidth, titleHeight);
            spriteBatch.DrawStringOnCtrl(this,
                                         "Magitech Browser is disabled",
                                         Content.DefaultFont32,
                                         titleBounds,
                                         titleColor,
                                         false,
                                         false,
                                         1,
                                         HorizontalAlignment.Center,
                                         VerticalAlignment.Middle);
            y += titleHeight + 2;

            var subtitleBounds = new Rectangle(textX, y, textWidth, subHeight);
            spriteBatch.DrawStringOnCtrl(this,
                                         "Blish HUD is running as administrator",
                                         Content.DefaultFont16,
                                         subtitleBounds,
                                         subtitleColor,
                                         false,
                                         false,
                                         1,
                                         HorizontalAlignment.Center,
                                         VerticalAlignment.Middle);
            y += subHeight + 16;

            var bodyBounds = new Rectangle(textX, y, textWidth, bodyHeight);
            spriteBatch.DrawStringOnCtrl(this,
                                         "Magitech Browser has been disabled because the headless browser would inherit administrator privileges. Browsing the internet as administrator is strongly discouraged.",
                                         Content.DefaultFont16,
                                         bodyBounds,
                                         bodyColor,
                                         true,
                                         false,
                                         1,
                                         HorizontalAlignment.Center,
                                         VerticalAlignment.Top);
            y += bodyHeight + 12;

            var footerBounds = new Rectangle(textX, y, textWidth, footHeight);
            spriteBatch.DrawStringOnCtrl(this,
                                         "Restart Blish HUD without administrator privileges to use Magitech Browser.",
                                         Content.DefaultFont16,
                                         footerBounds,
                                         footerColor,
                                         true,
                                         false,
                                         1,
                                         HorizontalAlignment.Center,
                                         VerticalAlignment.Top);
        }

        protected override void DisposeControl() {
            this._emblemPlaceholder?.Dispose();
            this._emblemPlaceholder = null;
            base.DisposeControl();
        }

    }

}
