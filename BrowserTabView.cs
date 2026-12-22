using System;
using Blish_HUD.Controls;
using Blish_HUD.Graphics.UI;

namespace Browser {

    /// <summary>
    /// Sidebar tab view that hosts the browser chrome and viewport.
    /// </summary>
    public sealed class BrowserTabView : View {

        private readonly BrowserSettings _settings;
        private readonly BrowserSession _session;
        private readonly Action<BrowserPanel> _panelChanged;
        private BrowserPanel _panel;

        public BrowserTabView(BrowserSession session, BrowserSettings settings, Action<BrowserPanel> panelChanged) {
            this._session      = session ?? throw new ArgumentNullException(nameof(session));
            this._settings     = settings ?? throw new ArgumentNullException(nameof(settings));
            this._panelChanged = panelChanged;
        }

        protected override void Build(Container buildPanel) {
            this._panel = new BrowserPanel(this._session, this._settings) {
                Parent = buildPanel
            };

            this._panelChanged?.Invoke(this._panel);
        }

        protected override void Unload() {
            this._panelChanged?.Invoke(null);
            this._panel?.Dispose();
            this._panel = null;
        }

    }

}
