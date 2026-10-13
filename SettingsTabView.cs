using Blish_HUD.Controls;
using Blish_HUD.Graphics.UI;
using Blish_HUD.Settings;
using Blish_HUD.Settings.UI.Views;
using Microsoft.Xna.Framework;

namespace Browser {

    /// <summary>
    /// Sidebar tab view that hosts the module's settings inside a scrollable container.
    /// </summary>
    public sealed class SettingsTabView : View {

        private readonly SettingCollection _settings;
        private ViewContainer _container;

        public SettingsTabView(SettingCollection settings) {
            this._settings = settings;
        }

        protected override void Build(Container buildPanel) {
            this._container = new ViewContainer {
                Parent           = buildPanel,
                Location         = Point.Zero,
                Size             = buildPanel.ContentRegion.Size,
                WidthSizingMode  = SizingMode.Fill,
                HeightSizingMode = SizingMode.Fill
            };

            this._container.CanScroll = true;
            this._container.Show(new SettingsView(this._settings));
        }

        protected override void Unload() {
            this._container?.Dispose();
            this._container = null;
        }

    }

}
