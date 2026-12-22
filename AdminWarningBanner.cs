using System;
using System.Security.Principal;
using Blish_HUD;
using Blish_HUD.Controls;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Browser {

    /// <summary>
    /// Detects whether the Blish HUD process (and therefore the browser it launches) is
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
    /// Permanent warning strip painted at the top of the content area while Blish HUD is
    /// running as administrator.
    /// </summary>
    internal static class AdminWarningBanner {

        public const int BannerHeight = 42;

        private static readonly Color BackgroundColor  = Color.FromNonPremultiplied(70, 24, 22, 245);
        private static readonly Color AccentColor      = Color.FromNonPremultiplied(235, 130, 60, 255);
        private static readonly Color BorderColor      = Color.FromNonPremultiplied(200, 95, 70, 180);
        private static readonly Color IconTextColor    = Color.FromNonPremultiplied(40, 18, 16, 255);
        private static readonly Color TitleColor       = Color.FromNonPremultiplied(255, 238, 214, 255);
        private static readonly Color MessageColor     = Color.FromNonPremultiplied(240, 214, 200, 255);

        public static void Paint(SpriteBatch spriteBatch, Control owner, Rectangle bounds) {
            spriteBatch.DrawOnCtrl(owner, ContentService.Textures.Pixel, bounds, BackgroundColor);
            spriteBatch.DrawOnCtrl(owner, ContentService.Textures.Pixel, new Rectangle(bounds.Left, bounds.Top, 4, bounds.Height), AccentColor);
            spriteBatch.DrawOnCtrl(owner, ContentService.Textures.Pixel, new Rectangle(bounds.Left, bounds.Bottom - 1, bounds.Width, 1), BorderColor);

            var iconBounds = new Rectangle(bounds.Left + 12, bounds.Top + 10, 22, 22);
            spriteBatch.DrawOnCtrl(owner, ContentService.Textures.Pixel, iconBounds, AccentColor);
            spriteBatch.DrawStringOnCtrl(owner,
                                         "!",
                                         GameService.Content.DefaultFont16,
                                         iconBounds,
                                         IconTextColor,
                                         false,
                                         false,
                                         1,
                                         HorizontalAlignment.Center,
                                         VerticalAlignment.Middle);

            int textX = iconBounds.Right + 10;
            int textWidth = Math.Max(1, bounds.Right - textX - 12);
            var titleBounds = new Rectangle(textX, bounds.Top + 2, textWidth, 20);
            var messageBounds = new Rectangle(textX, bounds.Top + 21, textWidth, 17);

            spriteBatch.DrawStringOnCtrl(owner,
                                         "Running as administrator",
                                         GameService.Content.DefaultFont16,
                                         titleBounds,
                                         TitleColor,
                                         false,
                                         false,
                                         1,
                                         HorizontalAlignment.Left,
                                         VerticalAlignment.Middle);

            spriteBatch.DrawStringOnCtrl(owner,
                                         "Blish HUD (and therefore Magitech Browser) is elevated. Browsing the internet as administrator is strongly discouraged.",
                                         GameService.Content.DefaultFont12,
                                         messageBounds,
                                         MessageColor,
                                         false,
                                         false,
                                         1,
                                         HorizontalAlignment.Left,
                                         VerticalAlignment.Middle);
        }

    }

}

