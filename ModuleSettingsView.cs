using System;
using Blish_HUD.Controls;
using Blish_HUD.Graphics.UI;
using Microsoft.Xna.Framework;

namespace Browser {

    /// <summary>
    /// Displayed on Blish HUD's built-in module settings page. All real settings live in the
    /// Settings sidebar tab of the Magitech Browser window; this view only provides a shortcut.
    /// </summary>
    public sealed class ModuleSettingsView : View {

        private readonly Action _openSettings;
        private ModuleSettingsPanel _panel;

        public ModuleSettingsView(Action openSettings) {
            this._openSettings = openSettings ?? throw new ArgumentNullException(nameof(openSettings));
        }

        protected override void Build(Container buildPanel) {
            this._panel = new ModuleSettingsPanel(this._openSettings) {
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

        private sealed class ModuleSettingsPanel : Container {

            private const int ButtonWidth  = 260;
            private const int ButtonHeight = 26;

            private readonly Action _openSettings;
            private readonly StandardButton _openButton;
            private Point _lastSize;

            public ModuleSettingsPanel(Action openSettings) {
                this._openSettings = openSettings;

                this._openButton = new StandardButton {
                    Text   = "Open Magitech Browser Settings",
                    Size   = new Point(ButtonWidth, ButtonHeight),
                    Parent = this
                };

                this._openButton.Click += (sender, args) => this._openSettings();
            }

            public override void UpdateContainer(GameTime gameTime) {
                Point size = this.ContentRegion.Size;
                if (size == this._lastSize) return;

                this._lastSize = size;
                this._openButton.Location = new Point(Math.Max(0, (size.X - ButtonWidth) / 2),
                                                      Math.Max(0, (size.Y - ButtonHeight) / 2));
            }

        }

    }

}
