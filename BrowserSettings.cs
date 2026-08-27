using Blish_HUD.Input;
using Blish_HUD.Settings;
using Microsoft.Xna.Framework.Input;

namespace Browser {

    /// <summary>
    /// Strongly typed handles to the module's user-configurable settings.
    /// </summary>
    public sealed class BrowserSettings {

        public const string StartPageKey = "StartPage";
        public const string SearchUrlKey = "SearchUrl";
        public const string ExecutablePathKey = "BrowserExecutablePath";
        public const string ToggleKeybindKey = "ToggleWindowKeybind";
        public const string FrameQualityKey = "FrameQuality";
        public const string MaxFrameRateKey = "MaxFrameRate";
        public const string KeepRunningKey = "KeepBrowserRunning";

        public const string DefaultStartPage = "https://duckduckgo.com/";
        public const string DefaultSearchUrl = "https://html.duckduckgo.com/html/?q={0}";

        public SettingEntry<string> StartPage { get; set; }
        public SettingEntry<string> SearchUrl { get; set; }
        public SettingEntry<string> BrowserExecutablePath { get; set; }
        public SettingEntry<KeyBinding> ToggleWindowKeybind { get; set; }
        public SettingEntry<int> FrameQuality { get; set; }
        public SettingEntry<int> MaxFrameRate { get; set; }
        public SettingEntry<bool> KeepBrowserRunning { get; set; }

        public static BrowserSettings Define(SettingCollection settings) {
            var result = new BrowserSettings {
                StartPage = settings.DefineSetting(
                    StartPageKey,
                    DefaultStartPage,
                    () => "Start page",
                    () => "Page opened when the browser starts or a new tab is created."),

                SearchUrl = settings.DefineSetting(
                    SearchUrlKey,
                    DefaultSearchUrl,
                    () => "Search URL",
                    () => "Used when the address bar text is not a URL. {0} is replaced with the URL-encoded search query."),

                BrowserExecutablePath = settings.DefineSetting(
                    ExecutablePathKey,
                    string.Empty,
                    () => "Browser executable path",
                    () => "Optional full path to msedge.exe, chrome.exe or another Chromium-based browser. Leave empty to auto-detect."),

                ToggleWindowKeybind = settings.DefineSetting(
                    ToggleKeybindKey,
                    new KeyBinding(ModifierKeys.Shift | ModifierKeys.Ctrl, Keys.O),
                    () => "Toggle window keybind",
                    () => "Global hotkey that shows or hides the Magitech Browser window."),

                FrameQuality = settings.DefineSetting(
                    FrameQualityKey,
                    80,
                    () => "JPEG frame quality",
                    () => "Screencast quality between 30 and 95. Higher values look sharper but use more CPU and bandwidth."),

                MaxFrameRate = settings.DefineSetting(
                    MaxFrameRateKey,
                    30,
                    () => "Max frame rate",
                    () => "Maximum number of browser frames decoded per second (5-60).")
            };

            result.FrameQuality.SetRange(30, 95);
            result.MaxFrameRate.SetRange(5, 60);

            result.KeepBrowserRunning = settings.DefineSetting(
                KeepRunningKey,
                false,
                () => "Keep browser running when window is closed",
                () => "When enabled, the headless browser stays alive while the window is hidden so reopening is instant. Uses more memory.");

            return result;
        }

        public string GetStartPage() {
            string value = this.StartPage?.Value;
            return string.IsNullOrWhiteSpace(value) ? DefaultStartPage : value.Trim();
        }

        public string GetSearchUrlTemplate() {
            string value = this.SearchUrl?.Value;
            return string.IsNullOrWhiteSpace(value) ? DefaultSearchUrl : value.Trim();
        }

        public string GetConfiguredExecutablePath() {
            return this.BrowserExecutablePath?.Value?.Trim() ?? string.Empty;
        }

        public int GetFrameQuality() {
            int value = this.FrameQuality?.Value ?? 80;
            if (value < 30) return 30;
            if (value > 95) return 95;
            return value;
        }

        public int GetMaxFrameRate() {
            int value = this.MaxFrameRate?.Value ?? 30;
            if (value < 5) return 5;
            if (value > 60) return 60;
            return value;
        }

        public bool GetKeepBrowserRunning() {
            return this.KeepBrowserRunning?.Value ?? false;
        }

    }

}
