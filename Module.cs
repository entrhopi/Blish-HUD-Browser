using System;
using System.ComponentModel.Composition;
using System.IO;
using System.Threading.Tasks;
using Blish_HUD;
using Blish_HUD.Controls;
using Blish_HUD.Graphics.UI;
using Blish_HUD.Input;
using Blish_HUD.Modules;
using Blish_HUD.Modules.Managers;
using Blish_HUD.Settings;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Browser {

    [Export(typeof(Blish_HUD.Modules.Module))]
    public class Module : Blish_HUD.Modules.Module {

        private static readonly Logger Logger = Logger.GetLogger<Module>();

        public static Module Instance { get; private set; }

        #region Service Managers

        internal SettingsManager    SettingsManager    => this.ModuleParameters.SettingsManager;
        internal ContentsManager    ContentsManager    => this.ModuleParameters.ContentsManager;
        internal DirectoriesManager DirectoriesManager => this.ModuleParameters.DirectoriesManager;
        internal Gw2ApiManager      Gw2ApiManager      => this.ModuleParameters.Gw2ApiManager;

        #endregion

        private BrowserSettings _settings;
        private BrowserSession _session;
        private BrowserWindow _window;
        private AdminBlockedWindow _blockedWindow;
        private CornerIcon _cornerIcon;
        private Texture2D _iconTexture;
        private Texture2D _iconHoverTexture;
        private Texture2D _emblemTexture;
        private Texture2D _tabIconTexture;
        private Texture2D _favoritesIconTexture;
        private KeyBinding _boundToggleKeybind;
        private bool _uiCreated;

        [ImportingConstructor]
        public Module([Import("ModuleParameters")] ModuleParameters moduleParameters) : base(moduleParameters) {
            Instance = this;
        }

        protected override void DefineSettings(SettingCollection settings) {
            this._settings = BrowserSettings.Define(settings);
            this._settings.ToggleWindowKeybind.SettingChanged += this.OnToggleKeybindSettingChanged;
            this.BindToggleKeybind(this._settings.ToggleWindowKeybind.Value);
        }

        /// <summary>
        /// Replaces Blish HUD's default settings list on the module settings page with a
        /// button that opens the Settings tab inside the Magitech Browser window.
        /// </summary>
        public override IView GetSettingsView() {
            return new ModuleSettingsView(this.OpenSettingsTab);
        }

        protected override void Initialize() {
            // UI and browser resources are created on the game thread in OnModuleLoaded.
        }

        protected override Task LoadAsync() {
            return Task.CompletedTask;
        }

        protected override void OnModuleLoaded(EventArgs e) {
            if (AdminPrivileges.IsElevated) {
                Logger.Warn("Blish HUD is running as administrator; Magitech Browser is disabled because the browser would also run elevated. Restart Blish HUD without administrator privileges to use the module.");
            }

            try {
                this.CreateUi();
            } catch (Exception ex) {
                Logger.Error(ex, "Failed to initialize the Magitech Browser module UI.");
            }

            // Base handler must be called.
            base.OnModuleLoaded(e);

            // Optional developer convenience: open the browser (or disabled notice) automatically when launched for testing.
            if (string.Equals(Environment.GetEnvironmentVariable("BLISH_BROWSER_AUTOSHOW"), "1", StringComparison.Ordinal)) {
                if (this._blockedWindow != null) {
                    this._blockedWindow.Show();
                } else {
                    this._window?.Show();
                }
            }
        }

        private void CreateUi() {
            if (this._uiCreated) return;
            this._uiCreated = true;

            this._iconTexture      = this.ContentsManager.GetTexture("browser-icon.png");
            this._iconHoverTexture = this.ContentsManager.GetTexture("browser-icon-hover.png", this._iconTexture);
            this._emblemTexture    = this.ContentsManager.GetTexture("browser-emblem.png", this._iconTexture);
            this._tabIconTexture   = this.ContentsManager.GetTexture("browser-tab-icon.png", this._iconTexture);
            this._favoritesIconTexture = this.ContentsManager.GetTexture("browser-favorites-icon.png", this._tabIconTexture);

            if (AdminPrivileges.IsElevated) {
                this._blockedWindow = new AdminBlockedWindow(this._emblemTexture) {
                    Parent = GameService.Graphics.SpriteScreen
                };

                this._cornerIcon = new CornerIcon(this._iconTexture, this._iconHoverTexture, "Magitech Browser") {
                    Priority = 1337
                };
                this._cornerIcon.Click += this.OnCornerIconClick;
                GameService.GameIntegration.Gw2Instance.Gw2Closed += this.OnGw2Closed;
                return;
            }

            string dataDirectory = this.DirectoriesManager.GetFullDirectoryPath("browser");
            if (string.IsNullOrWhiteSpace(dataDirectory)) {
                dataDirectory = Path.Combine(Path.GetTempPath(), "blish-hud-browser");
            }

            string profileDirectory = Path.Combine(dataDirectory, "profile");
            this._session = new BrowserSession(this._settings, profileDirectory);

            this._window = new BrowserWindow(this._settings, this._session, this._emblemTexture, this._tabIconTexture, this._favoritesIconTexture) {
                Parent = GameService.Graphics.SpriteScreen
            };

            this._cornerIcon = new CornerIcon(this._iconTexture, this._iconHoverTexture, "Magitech Browser") {
                Priority = 1337
            };

            this._cornerIcon.Click += this.OnCornerIconClick;
            GameService.GameIntegration.Gw2Instance.Gw2Closed += this.OnGw2Closed;
        }

        private void OnGw2Closed(object sender, EventArgs e) {
            if (this._blockedWindow != null) {
                this._blockedWindow.HandleGameClosed();
            } else {
                this._window?.HandleGameClosed();
            }
        }

        private void OnCornerIconClick(object sender, MouseEventArgs e) {
            Logger.Debug("Magitech Browser corner icon clicked.");
            this.ToggleWindow();
        }

        public void ToggleWindow() {
            if (this._blockedWindow != null) {
                Logger.Debug("Toggle Magitech Browser window requested (currently visible: {visible}).", this._blockedWindow.Visible);
                this._blockedWindow.ToggleWindow();
                return;
            }

            Logger.Debug("Toggle Magitech Browser window requested (currently visible: {visible}).", this._window?.Visible);
            this._window?.ToggleWindow();
        }

        public void OpenSettingsTab() {
            if (this._blockedWindow != null) {
                this._blockedWindow.Show();
                return;
            }

            this._window?.ShowSettingsTab();
        }

        private void OnToggleKeybindSettingChanged(object sender, ValueChangedEventArgs<KeyBinding> e) {
            this.BindToggleKeybind(e.NewValue);
        }

        private void BindToggleKeybind(KeyBinding keyBinding) {
            if (this._boundToggleKeybind != null) {
                this._boundToggleKeybind.Activated -= this.OnToggleKeybindActivated;
                this._boundToggleKeybind.Enabled = false;
            }

            this._boundToggleKeybind = keyBinding;

            if (this._boundToggleKeybind != null) {
                this._boundToggleKeybind.BlockSequenceFromGw2 = true;
                this._boundToggleKeybind.IgnoreWhenInTextField = false;
                this._boundToggleKeybind.Enabled = true;
                this._boundToggleKeybind.Activated += this.OnToggleKeybindActivated;
            }
        }

        private void OnToggleKeybindActivated(object sender, EventArgs e) {
            this.ToggleWindow();
        }

        protected override void Update(GameTime gameTime) {
            // The browser window manages its own update/layout and browser state polling.
        }

        protected override void Unload() {
            if (this._settings?.ToggleWindowKeybind != null) {
                this._settings.ToggleWindowKeybind.SettingChanged -= this.OnToggleKeybindSettingChanged;
            }

            if (this._boundToggleKeybind != null) {
                this._boundToggleKeybind.Activated -= this.OnToggleKeybindActivated;
                this._boundToggleKeybind.Enabled = false;
                this._boundToggleKeybind = null;
            }

            if (this._cornerIcon != null) {
                this._cornerIcon.Click -= this.OnCornerIconClick;
                this._cornerIcon.Dispose();
                this._cornerIcon = null;
            }

            GameService.GameIntegration.Gw2Instance.Gw2Closed -= this.OnGw2Closed;

            if (this._window != null) {
                this._window.Dispose();
                this._window = null;
            }

            if (this._blockedWindow != null) {
                this._blockedWindow.Dispose();
                this._blockedWindow = null;
            }

            if (this._session != null) {
                this._session.Dispose();
                this._session = null;
            }

            if (this._emblemTexture != null
                && !ReferenceEquals(this._emblemTexture, ContentService.Textures.Error)
                && !ReferenceEquals(this._emblemTexture, this._iconTexture)
                && !ReferenceEquals(this._emblemTexture, this._iconHoverTexture)) {
                this._emblemTexture.Dispose();
            }

            if (this._tabIconTexture != null
                && !ReferenceEquals(this._tabIconTexture, ContentService.Textures.Error)
                && !ReferenceEquals(this._tabIconTexture, this._iconTexture)
                && !ReferenceEquals(this._tabIconTexture, this._iconHoverTexture)
                && !ReferenceEquals(this._tabIconTexture, this._emblemTexture)) {
                this._tabIconTexture.Dispose();
            }

            if (this._favoritesIconTexture != null
                && !ReferenceEquals(this._favoritesIconTexture, ContentService.Textures.Error)
                && !ReferenceEquals(this._favoritesIconTexture, this._iconTexture)
                && !ReferenceEquals(this._favoritesIconTexture, this._iconHoverTexture)
                && !ReferenceEquals(this._favoritesIconTexture, this._emblemTexture)
                && !ReferenceEquals(this._favoritesIconTexture, this._tabIconTexture)) {
                this._favoritesIconTexture.Dispose();
            }

            if (this._iconHoverTexture != null
                && !ReferenceEquals(this._iconHoverTexture, ContentService.Textures.Error)
                && !ReferenceEquals(this._iconHoverTexture, this._iconTexture)) {
                this._iconHoverTexture.Dispose();
            }

            if (this._iconTexture != null && !ReferenceEquals(this._iconTexture, ContentService.Textures.Error)) {
                this._iconTexture.Dispose();
            }

            this._tabIconTexture   = null;
            this._favoritesIconTexture = null;
            this._emblemTexture    = null;
            this._iconHoverTexture = null;
            this._iconTexture      = null;
            this._uiCreated        = false;

            Instance = null;
        }

    }

}
