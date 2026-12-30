using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Blish_HUD;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PuppeteerSharp;

namespace Browser {

    public enum BrowserSessionStatus {
        NotStarted,
        Starting,
        Running,
        Stopping,
        Failed
    }

    /// <summary>
    /// Owns the headless browser process, its tabs and the screencast frame pipeline.
    /// All browser/CDP operations are serialized through a single command worker so
    /// callers may enqueue work from any thread.
    /// </summary>
    public sealed class BrowserSession : IDisposable {

        private static readonly Logger Logger = Logger.GetLogger<BrowserSession>();

        public const int MaxTabs = 12;

        private const int MinViewportDimension = 64;
        private const int MaxViewportDimension = 4096;
        private const int MaxClosedTabs = 25;

        private sealed class ClosedTabEntry {

            public readonly string Url;
            public readonly string Title;
            public readonly double ZoomFactor;

            public ClosedTabEntry(string url, string title, double zoomFactor) {
                this.Url        = url;
                this.Title      = title;
                this.ZoomFactor = zoomFactor;
            }

        }

        private readonly BrowserSettings _settings;
        private readonly string _profileDirectory;
        private readonly object _lifecycleLock = new object();
        private readonly object _tabsLock = new object();
        private readonly List<BrowserTab> _tabs = new List<BrowserTab>();
        private readonly List<ClosedTabEntry> _closedTabs = new List<ClosedTabEntry>();

        private BrowserTab _autoStartTab;

        private readonly BlockingCollection<WorkItem> _commands = new BlockingCollection<WorkItem>();
        private readonly Task _commandWorker;

        private readonly ManualResetEventSlim _frameSignal = new ManualResetEventSlim(false);
        private readonly object _framePoolLock = new object();
        private readonly Stack<FrameBuffer> _framePool = new Stack<FrameBuffer>();

        private IBrowser _browser;
        private volatile BrowserTab _activeTab;
        private volatile BrowserSessionStatus _status = BrowserSessionStatus.NotStarted;
        private volatile string _errorMessage;
        private volatile bool _disposed;
        private Task _pendingStart;
        private string _lastUrl;

        private int _generation;
        private int _desiredViewportWidth = 1024;
        private int _desiredViewportHeight = 600;
        private int _viewportWidth = 1024;
        private int _viewportHeight = 600;
        private int _refreshQueued;

        private byte[] _pendingJpeg;
        private FrameBuffer _latestFrame;
        private CancellationTokenSource _decodeCts;
        private Task _decodeTask;

        public BrowserSession(BrowserSettings settings, string profileDirectory) {
            this._settings         = settings ?? throw new ArgumentNullException(nameof(settings));
            this._profileDirectory = profileDirectory ?? throw new ArgumentNullException(nameof(profileDirectory));
            this._commandWorker    = Task.Factory.StartNew(this.CommandWorkerLoop,
                                                           CancellationToken.None,
                                                           TaskCreationOptions.LongRunning,
                                                           TaskScheduler.Default);
        }

        public BrowserSessionStatus Status => this._status;

        public string ErrorMessage => this._errorMessage;

        public int Generation => Volatile.Read(ref this._generation);

        public BrowserTab ActiveTab => this._activeTab;

        public int ViewportWidth => Volatile.Read(ref this._viewportWidth);

        public int ViewportHeight => Volatile.Read(ref this._viewportHeight);

        public BrowserTab[] GetTabs() {
            lock (this._tabsLock) {
                return this._tabs.ToArray();
            }
        }

        public int TabCount {
            get {
                lock (this._tabsLock) {
                    return this._tabs.Count;
                }
            }
        }

        #region Lifecycle

        /// <summary>
        /// Starts the headless browser if it is not already running. Safe to call repeatedly.
        /// </summary>
        public Task StartAsync() {
            lock (this._lifecycleLock) {
                if (this._disposed) return Task.CompletedTask;

                if (this._status == BrowserSessionStatus.Running || this._status == BrowserSessionStatus.Starting) {
                    return this._pendingStart ?? Task.CompletedTask;
                }

                this._errorMessage = null;
                this._status = BrowserSessionStatus.Starting;
                this._pendingStart = this.Enqueue(this.StartCoreAsync);
                return this._pendingStart;
            }
        }

        /// <summary>
        /// Stops the browser. The current URL is remembered and reopened the next time the browser starts.
        /// </summary>
        public Task StopAsync() {
            lock (this._lifecycleLock) {
                if (this._disposed) return Task.CompletedTask;

                if (this._status == BrowserSessionStatus.NotStarted && this._browser == null) {
                    return Task.CompletedTask;
                }

                this._status = BrowserSessionStatus.Stopping;
                return this.Enqueue(this.StopCoreAsync);
            }
        }

        private async Task StartCoreAsync() {
            if (this._disposed) return;

            if (this._status == BrowserSessionStatus.Stopping) {
                // A stop was requested before this start command reached the worker.
                this._status = BrowserSessionStatus.NotStarted;
                return;
            }

            if (this._browser != null) {
                this._status = BrowserSessionStatus.Running;
                return;
            }

            string executable = BrowserLocator.FindExecutable(this._settings.GetConfiguredExecutablePath());
            if (executable == null) {
                this.SetFailed("No Chromium-based browser was found. Install Microsoft Edge or Google Chrome, or set the browser executable path in the module settings.");
                return;
            }

            int width  = Volatile.Read(ref this._desiredViewportWidth);
            int height = Volatile.Read(ref this._desiredViewportHeight);

            try {
                IBrowser browser = await this.LaunchBrowserAsync(executable, width, height).ConfigureAwait(false);

                if (this._disposed || this._status == BrowserSessionStatus.Stopping) {
                    // The module was unloaded or the window was hidden while the browser was still launching.
                    try { await browser.CloseAsync().ConfigureAwait(false); } catch { /* ignore */ }
                    try { browser.Dispose(); } catch { /* ignore */ }
                    if (this._status == BrowserSessionStatus.Stopping) {
                        this._status = BrowserSessionStatus.NotStarted;
                    }
                    return;
                }

                this._browser = browser;
                browser.Disconnected += this.OnBrowserDisconnected;

                Volatile.Write(ref this._viewportWidth, width);
                Volatile.Write(ref this._viewportHeight, height);
                Interlocked.Increment(ref this._generation);
                this._errorMessage = null;
                this._status = BrowserSessionStatus.Running;

                this.StartDecodeLoop();

                string targetUrl = !string.IsNullOrWhiteSpace(this._lastUrl) && !string.Equals(this._lastUrl, "about:blank", StringComparison.OrdinalIgnoreCase)
                    ? this._lastUrl
                    : this._settings.GetStartPage();

                await this.CreateTabCoreAsync(targetUrl, select: true).ConfigureAwait(false);

                Logger.Info("Browser session is ready ({version}).", await browser.GetVersionAsync().ConfigureAwait(false));
            } catch (Exception ex) {
                Logger.Error(ex, "Failed to start the browser session.");
                await this.CleanupAfterFailedStartAsync().ConfigureAwait(false);
                this.SetFailed("Could not start the browser: " + GetInnermostMessage(ex));
            }
        }

        private async Task StopCoreAsync() {
            Logger.Debug("Stopping browser session.");
            this.CaptureLastUrl();

            await this.StopDecodeLoopAsync().ConfigureAwait(false);

            BrowserTab[] tabs;
            lock (this._tabsLock) {
                tabs = this._tabs.ToArray();
                this._tabs.Clear();
            }

            this._activeTab = null;
            this._autoStartTab = null;

            foreach (BrowserTab tab in tabs) {
                tab.IsClosed = true;
                if (tab.Cdp != null) {
                    tab.Cdp.MessageReceived -= this.OnCdpMessageReceived;
                }
            }

            IBrowser browser = this._browser;
            this._browser = null;

            if (browser != null) {
                browser.Disconnected -= this.OnBrowserDisconnected;
                try {
                    await browser.CloseAsync().ConfigureAwait(false);
                } catch (Exception ex) {
                    Logger.Debug(ex, "Closing the browser failed; disposing it instead.");
                }

                try {
                    browser.Dispose();
                } catch (Exception ex) {
                    Logger.Debug(ex, "Disposing the browser failed.");
                }
            }

            Interlocked.Increment(ref this._generation);

            if (this._status == BrowserSessionStatus.Stopping) {
                this._status = BrowserSessionStatus.NotStarted;
            }
        }

        private async Task<IBrowser> LaunchBrowserAsync(string executable, int width, int height) {
            Directory.CreateDirectory(this._profileDirectory);
            this.TerminateStaleProfileBrowsers(this._profileDirectory);

            LaunchOptions options = this.CreateLaunchOptions(executable, width, height, this._profileDirectory);
            Logger.Info("Launching headless browser '{executable}' with profile '{profile}'.", executable, this._profileDirectory);

            try {
                return await Puppeteer.LaunchAsync(options).ConfigureAwait(false);
            } catch (Exception ex) {
                Logger.Warn(ex, "Launching the browser with the persistent profile failed; retrying with a fresh recovery profile.");
                this.TerminateStaleProfileBrowsers(this._profileDirectory);

                string profileParent = Path.GetDirectoryName(this._profileDirectory) ?? this._profileDirectory;
                string recoveryProfile = Path.Combine(profileParent, "profile-recovery-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
                Directory.CreateDirectory(recoveryProfile);

                Logger.Info("Retrying headless browser launch with recovery profile '{profile}'.", recoveryProfile);
                return await Puppeteer.LaunchAsync(this.CreateLaunchOptions(executable, width, height, recoveryProfile)).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// A previous Blish HUD session can be killed before it closes its headless browser
        /// (debugger stop, crash, etc.), leaving an Edge/Chrome process holding the profile lock.
        /// A new launch with the same user-data-dir then exits immediately, which Puppeteer reports
        /// as "Failed to launch browser!". Terminate only headless/remote-debugging processes that
        /// use our profile directory so the persistent profile can be opened again.
        /// </summary>
        private void TerminateStaleProfileBrowsers(string profileDirectory) {
            try {
                string normalizedProfile = Path.GetFullPath(profileDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                const string query = "SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = 'msedge.exe' OR Name = 'chrome.exe' OR Name = 'brave.exe' OR Name = 'chromium.exe'";

                using (var searcher = new ManagementObjectSearcher(query))
                using (ManagementObjectCollection results = searcher.Get()) {
                    foreach (ManagementBaseObject item in results) {
                        string commandLine = item["CommandLine"] as string;
                        if (string.IsNullOrEmpty(commandLine)) continue;
                        if (commandLine.IndexOf(normalizedProfile, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if (commandLine.IndexOf("--headless", StringComparison.OrdinalIgnoreCase) < 0
                            && commandLine.IndexOf("--remote-debugging-port", StringComparison.OrdinalIgnoreCase) < 0) {
                            continue;
                        }

                        object pidValue = item["ProcessId"];
                        if (pidValue == null) continue;

                        int processId;
                        try {
                            processId = Convert.ToInt32(pidValue);
                        } catch {
                            continue;
                        }

                        if (processId == Process.GetCurrentProcess().Id) continue;

                        try {
                            using (Process staleProcess = Process.GetProcessById(processId)) {
                                Logger.Info("Stopping stale headless browser process {pid} using profile '{profile}'.", processId, profileDirectory);
                                staleProcess.Kill();
                                staleProcess.WaitForExit(2000);
                            }
                        } catch (ArgumentException) {
                            // Already exited.
                        } catch (InvalidOperationException) {
                            // Already exited.
                        } catch (Exception ex) {
                            Logger.Debug(ex, "Could not stop stale browser process {pid}.", processId);
                        }
                    }
                }

                // Give the OS a moment to release the profile lock files.
                Thread.Sleep(200);
            } catch (Exception ex) {
                // WMI can be unavailable under Wine/Proton; the recovery-profile retry still applies.
                Logger.Debug(ex, "Checking for stale browser processes failed.");
            }
        }

        private LaunchOptions CreateLaunchOptions(string executable, int width, int height, string profileDirectory) {
            var args = new List<string> {
                "--no-first-run",
                "--no-default-browser-check",
                "--disable-background-timer-throttling",
                "--disable-backgrounding-occluded-windows",
                "--disable-renderer-backgrounding",
                "--disable-session-crashed-bubble",
                "--hide-crash-restore-bubble",
                "--disable-features=Translate,TranslateUI",
                "--password-store=basic"
            };

            // Chromium enables automation mode (navigator.webdriver = true) when launched
            // with --remote-debugging-port=0 or with Puppeteer's --enable-automation flag.
            // YouTube restricts playback in automation mode after roughly 45 seconds, so
            // use an explicit localhost debugging port and exclude --enable-automation.
            args.Add("--remote-debugging-port=" + GetAvailableTcpPort());

            if (WineDetector.IsWine) {
                // Chromium's sandbox and GPU process are unreliable inside Wine/Proton prefixes.
                args.Add("--no-sandbox");
                args.Add("--disable-gpu");
                args.Add("--disable-dev-shm-usage");
            }

            return new LaunchOptions {
                Headless           = true,
                ExecutablePath     = executable,
                UserDataDir        = profileDirectory,
                DefaultViewport    = CreateViewportOptions(width, height),
                Args               = args.ToArray(),
                // Puppeteer adds --mute-audio for headless launches; exclude it so page audio
                // is routed to the default output device like a normal browser.
                IgnoredDefaultArgs = new[] { "--mute-audio", "--enable-automation" },
                Timeout            = 30000
            };
        }

        private static int GetAvailableTcpPort() {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            try {
                listener.Start();
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            } finally {
                listener.Stop();
            }
        }

        private static ViewPortOptions CreateViewportOptions(int width, int height) {
            return new ViewPortOptions {
                Width             = ClampDimension(width),
                Height            = ClampDimension(height),
                DeviceScaleFactor = 1,
                IsMobile          = false,
                HasTouch          = false
            };
        }

        private static int ClampDimension(int value) {
            if (value < MinViewportDimension) return MinViewportDimension;
            if (value > MaxViewportDimension) return MaxViewportDimension;
            return value;
        }

        private void SetFailed(string message) {
            this._errorMessage = message;
            this._status = BrowserSessionStatus.Failed;
            Logger.Warn("Browser unavailable: {message}", message);
        }

        private async Task CleanupAfterFailedStartAsync() {
            await this.StopDecodeLoopAsync().ConfigureAwait(false);

            lock (this._tabsLock) {
                foreach (BrowserTab tab in this._tabs) {
                    tab.IsClosed = true;
                    if (tab.Cdp != null) {
                        tab.Cdp.MessageReceived -= this.OnCdpMessageReceived;
                    }
                }

                this._tabs.Clear();
            }

            this._activeTab = null;

            IBrowser browser = this._browser;
            this._browser = null;
            if (browser != null) {
                browser.Disconnected -= this.OnBrowserDisconnected;
                try { await browser.CloseAsync().ConfigureAwait(false); } catch { /* ignore */ }
                try { browser.Dispose(); } catch { /* ignore */ }
            }

            Interlocked.Increment(ref this._generation);
        }

        private void OnBrowserDisconnected(object sender, EventArgs e) {
            if (!ReferenceEquals(sender, this._browser)) return;

            if (this._status == BrowserSessionStatus.Running || this._status == BrowserSessionStatus.Starting) {
                Logger.Warn("The headless browser process disconnected unexpectedly.");
                this.SetFailed("The browser process closed unexpectedly. Click Reload to start it again.");
                this.Enqueue(this.CleanupAfterDisconnectAsync);
            }
        }

        private async Task CleanupAfterDisconnectAsync() {
            await this.StopDecodeLoopAsync().ConfigureAwait(false);

            lock (this._tabsLock) {
                foreach (BrowserTab tab in this._tabs) {
                    tab.IsClosed = true;
                    if (tab.Cdp != null) {
                        tab.Cdp.MessageReceived -= this.OnCdpMessageReceived;
                    }
                }

                this._tabs.Clear();
            }

            this._activeTab = null;

            IBrowser browser = this._browser;
            this._browser = null;
            if (browser != null) {
                browser.Disconnected -= this.OnBrowserDisconnected;
                try { browser.Dispose(); } catch { /* ignore */ }
            }

            Interlocked.Increment(ref this._generation);
        }

        private void CaptureLastUrl() {
            BrowserTab active = this._activeTab;
            string url = active?.Url;
            if (!string.IsNullOrWhiteSpace(url) && !string.Equals(url, "about:blank", StringComparison.OrdinalIgnoreCase)) {
                this._lastUrl = url;
            }
        }

        private static string GetInnermostMessage(Exception ex) {
            Exception current = ex;
            while (current.InnerException != null) current = current.InnerException;
            return current.Message;
        }

        #endregion

        #region Command Queue

        private sealed class WorkItem {

            public readonly Func<Task> Action;
            public readonly TaskCompletionSource<bool> Completion;

            public WorkItem(Func<Task> action, TaskCompletionSource<bool> completion) {
                this.Action     = action;
                this.Completion = completion;
            }

        }

        private Task Enqueue(Func<Task> action) {
            if (this._commands.IsAddingCompleted) return Task.CompletedTask;

            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            try {
                this._commands.Add(new WorkItem(action, completion));
            } catch (InvalidOperationException) {
                return Task.CompletedTask;
            }

            return completion.Task;
        }

        private void CommandWorkerLoop() {
            foreach (WorkItem item in this._commands.GetConsumingEnumerable()) {
                try {
                    item.Action().GetAwaiter().GetResult();
                } catch (Exception ex) {
                    Logger.Warn(ex, "A browser command failed.");
                } finally {
                    item.Completion.TrySetResult(true);
                }
            }
        }

        #endregion

        #region Tabs

        private async Task<BrowserTab> CreateTabCoreAsync(string url, bool select, double zoomFactor = 1.0, string initialTitle = null) {
            if (this._browser == null) return null;

            IPage page = await this._browser.NewPageAsync().ConfigureAwait(false);
            await this.PreparePageAsync(page).ConfigureAwait(false);

            try {
                // Avoid an extra about:blank entry so Back is disabled on a freshly opened tab.
                await page.Client.SendAsync("Page.resetNavigationHistory").ConfigureAwait(false);
            } catch (Exception ex) {
                Logger.Debug(ex, "Resetting navigation history on a new tab failed.");
            }

            var tab = this.RegisterTab(page);
            if (!string.IsNullOrWhiteSpace(initialTitle)) {
                tab.Title = initialTitle;
            }
            tab.ZoomFactor = zoomFactor;
            if (Math.Abs(zoomFactor - 1.0) > 0.001) {
                tab.ZoomNeedsApply = true;
            }

            if (select) {
                await this.SelectTabCoreAsync(tab).ConfigureAwait(false);
            }

            if (!string.IsNullOrWhiteSpace(url)) {
                await this.NavigateTabCoreAsync(tab, url).ConfigureAwait(false);
            } else {
                await this.RefreshTabStateAsync(tab).ConfigureAwait(false);
            }

            return tab;
        }

        private BrowserTab RegisterTab(IPage page) {
            var tab = new BrowserTab(page, page.Client);

            page.Popup          += this.OnPagePopup;
            page.Close          += (sender, args) => this.OnPageClosed(tab);
            page.Load           += (sender, args) => this.OnPageLoad(tab);
            page.FrameNavigated += (sender, args) => this.OnPageFrameNavigated(tab, args);
            page.Dialog         += this.OnPageDialog;

            lock (this._tabsLock) {
                this._tabs.Add(tab);
            }

            return tab;
        }

        private async Task PreparePageAsync(IPage page) {
            try {
                await page.SetViewportAsync(CreateViewportOptions(this.ViewportWidth, this.ViewportHeight)).ConfigureAwait(false);
            } catch (Exception ex) {
                Logger.Debug(ex, "Setting the page viewport failed.");
            }

            try {
                // Headless Chrome/Edge advertises "HeadlessChrome" in its user agent, which causes many
                // public sites to serve bot challenges. Present the regular browser identity instead.
                string userAgent = await page.EvaluateExpressionAsync<string>("navigator.userAgent").ConfigureAwait(false);
                if (!string.IsNullOrEmpty(userAgent) && userAgent.IndexOf("Headless", StringComparison.OrdinalIgnoreCase) >= 0) {
                    string sanitized = userAgent.Replace("HeadlessChrome", "Chrome").Replace("HeadlessEdg", "Edg");
                    try {
                        await this.ApplyUserAgentOverrideAsync(page, sanitized).ConfigureAwait(false);
                    } catch (Exception ex) {
                        Logger.Debug(ex, "Applying user agent metadata failed; using basic override.");
                        await page.SetUserAgentAsync(sanitized).ConfigureAwait(false);
                    }
                }
            } catch (Exception ex) {
                Logger.Debug(ex, "Adjusting the page user agent failed.");
            }
        }

        private async Task ApplyUserAgentOverrideAsync(IPage page, string sanitizedUserAgent) {
            string product = string.Empty;
            try {
                product = await this._browser.GetVersionAsync().ConfigureAwait(false) ?? string.Empty;
            } catch {
                // Fall back to parsing the user agent below.
            }

            string productName = string.Empty;
            string fullVersion = string.Empty;
            int slash = product.IndexOf('/');
            if (slash > 0) {
                productName = product.Substring(0, slash);
                fullVersion = product.Substring(slash + 1).Trim();
            }

            if (string.IsNullOrWhiteSpace(fullVersion)) {
                int chromeSlash = sanitizedUserAgent.IndexOf("Chrome/", StringComparison.OrdinalIgnoreCase);
                if (chromeSlash >= 0) {
                    int start = chromeSlash + "Chrome/".Length;
                    int end = sanitizedUserAgent.IndexOf(' ', start);
                    fullVersion = end > start
                        ? sanitizedUserAgent.Substring(start, end - start)
                        : sanitizedUserAgent.Substring(start);
                }
            }

            if (string.IsNullOrWhiteSpace(fullVersion)) {
                fullVersion = "0.0.0.0";
            }

            int dot = fullVersion.IndexOf('.');
            string majorVersion = dot > 0 ? fullVersion.Substring(0, dot) : fullVersion;
            bool isEdge = productName.Equals("Edg", StringComparison.OrdinalIgnoreCase)
                          || sanitizedUserAgent.IndexOf("Edg/", StringComparison.OrdinalIgnoreCase) >= 0;
            string primaryBrand = isEdge ? "Microsoft Edge" : "Google Chrome";

            string platform = "Windows";
            string platformVersion = "10.0.0";
            if (sanitizedUserAgent.IndexOf("Windows", StringComparison.OrdinalIgnoreCase) < 0) {
                if (sanitizedUserAgent.IndexOf("Linux", StringComparison.OrdinalIgnoreCase) >= 0) {
                    platform = "Linux";
                    platformVersion = string.Empty;
                } else if (sanitizedUserAgent.IndexOf("Macintosh", StringComparison.OrdinalIgnoreCase) >= 0) {
                    platform = "macOS";
                    platformVersion = "14.0.0";
                }
            }

            string architecture = platform == "macOS" ? "arm" : "x86";
            string bitness = Environment.Is64BitOperatingSystem ? "64" : "32";

            var brands = new[] {
                new { brand = "Chromium", version = majorVersion },
                new { brand = primaryBrand, version = majorVersion },
                new { brand = "Not)A;Brand", version = "24" }
            };
            var fullVersionList = new[] {
                new { brand = "Chromium", version = fullVersion },
                new { brand = primaryBrand, version = fullVersion },
                new { brand = "Not)A;Brand", version = "24.0.0.0" }
            };

            await page.Client.SendAsync("Network.setUserAgentOverride", new {
                userAgent = sanitizedUserAgent,
                userAgentMetadata = new {
                    brands          = brands,
                    fullVersionList = fullVersionList,
                    fullVersion     = fullVersion,
                    platform        = platform,
                    platformVersion = platformVersion,
                    architecture    = architecture,
                    model           = string.Empty,
                    mobile          = false,
                    bitness         = bitness,
                    wow64           = false
                }
            }).ConfigureAwait(false);
        }

        private async Task SelectTabCoreAsync(BrowserTab tab) {
            if (tab == null || tab.IsClosed) return;

            BrowserTab previous = this._activeTab;
            if (ReferenceEquals(previous, tab)) {
                await this.RefreshTabStateAsync(tab).ConfigureAwait(false);
                return;
            }

            if (previous != null && !previous.IsClosed) {
                previous.Cdp.MessageReceived -= this.OnCdpMessageReceived;
                try {
                    await previous.Cdp.SendAsync("Page.stopScreencast").ConfigureAwait(false);
                } catch (Exception ex) {
                    Logger.Debug(ex, "Stopping screencast on previous tab failed.");
                }
            }

            this._activeTab = tab;
            this.ClearPendingFrames();

            try {
                await tab.Page.BringToFrontAsync().ConfigureAwait(false);
            } catch (Exception ex) {
                Logger.Debug(ex, "Bringing tab to front failed.");
            }

            try {
                await tab.Page.SetViewportAsync(CreateViewportOptions(this.ViewportWidth, this.ViewportHeight)).ConfigureAwait(false);
            } catch (Exception ex) {
                Logger.Debug(ex, "Setting viewport on selected tab failed.");
            }

            tab.Cdp.MessageReceived += this.OnCdpMessageReceived;
            await this.RestartScreencastAsync(tab).ConfigureAwait(false);
            await this.RefreshTabStateAsync(tab).ConfigureAwait(false);
            tab.Touch();
        }

        private void RememberClosedTab(BrowserTab tab) {
            if (tab == null) return;

            string url = tab.Url;
            if (string.IsNullOrWhiteSpace(url)) {
                url = this._settings.GetStartPage();
            }

            this._closedTabs.Add(new ClosedTabEntry(url, tab.Title, tab.ZoomFactor));
            if (this._closedTabs.Count > MaxClosedTabs) {
                this._closedTabs.RemoveAt(0);
            }
        }

        private void ClearAutoStartTab(BrowserTab tab) {
            if (ReferenceEquals(this._autoStartTab, tab)) {
                this._autoStartTab = null;
            }
        }

        private async Task ReopenClosedTabCoreAsync() {
            if (this._browser == null) return;
            if (this._closedTabs.Count == 0) return;

            if (this.TabCount >= MaxTabs) {
                Logger.Info("Maximum tab count ({count}) reached.", MaxTabs);
                return;
            }

            ClosedTabEntry entry = this._closedTabs[this._closedTabs.Count - 1];

            BrowserTab replacement = this._autoStartTab;
            if (replacement != null
                && !replacement.IsClosed
                && this.TabCount == 1
                && ReferenceEquals(this._activeTab, replacement)
                && string.Equals(replacement.Url, this._settings.GetStartPage(), StringComparison.OrdinalIgnoreCase)) {
                this._closedTabs.RemoveAt(this._closedTabs.Count - 1);
                this._autoStartTab = null;

                replacement.Title = !string.IsNullOrWhiteSpace(entry.Title) ? entry.Title : "New Tab";
                replacement.ZoomFactor = entry.ZoomFactor;
                replacement.ZoomNeedsApply = Math.Abs(entry.ZoomFactor - 1.0) > 0.001;
                replacement.Touch();

                await this.NavigateTabCoreAsync(replacement, entry.Url).ConfigureAwait(false);
                return;
            }

            this._autoStartTab = null;
            BrowserTab restored = await this.CreateTabCoreAsync(entry.Url, select: true, zoomFactor: entry.ZoomFactor, initialTitle: entry.Title).ConfigureAwait(false);
            if (restored != null) {
                this._closedTabs.RemoveAt(this._closedTabs.Count - 1);
            }
        }

        private async Task CloseTabCoreAsync(BrowserTab tab) {
            if (tab == null || tab.IsClosed) return;

            bool wasActive = ReferenceEquals(this._activeTab, tab);
            int index;

            lock (this._tabsLock) {
                index = this._tabs.IndexOf(tab);
            }

            this.RememberClosedTab(tab);
            this.ClearAutoStartTab(tab);
            tab.IsClosed = true;

            if (wasActive) {
                tab.Cdp.MessageReceived -= this.OnCdpMessageReceived;
                this._activeTab = null;
                this.ClearPendingFrames();

                try {
                    await tab.Cdp.SendAsync("Page.stopScreencast").ConfigureAwait(false);
                } catch { /* page may already be gone */ }
            }

            lock (this._tabsLock) {
                this._tabs.Remove(tab);
            }

            try {
                if (!tab.Page.IsClosed) {
                    await tab.Page.CloseAsync().ConfigureAwait(false);
                }
            } catch (Exception ex) {
                Logger.Debug(ex, "Closing tab page failed.");
            }

            if (this._browser == null) return;

            BrowserTab next = null;
            lock (this._tabsLock) {
                if (this._tabs.Count == 0) {
                    // Keep the browser usable: closing the last tab opens a fresh start page.
                    next = null;
                } else if (wasActive) {
                    next = this._tabs[Math.Min(Math.Max(index, 0), this._tabs.Count - 1)];
                }
            }

            if (wasActive) {
                if (next != null) {
                    await this.SelectTabCoreAsync(next).ConfigureAwait(false);
                } else {
                    this._autoStartTab = await this.CreateTabCoreAsync(this._settings.GetStartPage(), select: true).ConfigureAwait(false);
                }
            }
        }

        private void OnPageClosed(BrowserTab tab) {
            if (tab == null || tab.IsClosed) return;
            this.Enqueue(() => this.HandleExternalPageClosedAsync(tab));
        }

        private async Task HandleExternalPageClosedAsync(BrowserTab tab) {
            if (tab == null || tab.IsClosed) return;

            bool wasActive = ReferenceEquals(this._activeTab, tab);
            int index;

            lock (this._tabsLock) {
                index = this._tabs.IndexOf(tab);
            }

            this.ClearAutoStartTab(tab);
            tab.IsClosed = true;

            if (wasActive) {
                tab.Cdp.MessageReceived -= this.OnCdpMessageReceived;
                this._activeTab = null;
                this.ClearPendingFrames();
            }

            lock (this._tabsLock) {
                this._tabs.Remove(tab);
            }

            if (this._browser == null) return;

            BrowserTab next = null;
            lock (this._tabsLock) {
                if (this._tabs.Count > 0 && wasActive) {
                    next = this._tabs[Math.Min(Math.Max(index, 0), this._tabs.Count - 1)];
                }
            }

            if (wasActive) {
                if (next != null) {
                    await this.SelectTabCoreAsync(next).ConfigureAwait(false);
                } else {
                    this._autoStartTab = await this.CreateTabCoreAsync(this._settings.GetStartPage(), select: true).ConfigureAwait(false);
                }
            }
        }

        private void OnPagePopup(object sender, PopupEventArgs e) {
            IPage popup = e.PopupPage;
            if (popup == null) return;

            this.Enqueue(() => this.AdoptPopupAsync(popup));
        }

        private async Task AdoptPopupAsync(IPage popup) {
            if (this._browser == null || popup == null || popup.IsClosed) return;

            if (popup == null || popup.IsClosed) return;

            BrowserTab existing = null;
#pragma warning disable CS0618 // IPage.Target is obsolete but still exposes the target id needed to dedupe duplicate Popup events.
            string popupTargetId = popup.Target?.TargetId;

            lock (this._tabsLock) {
                existing = this._tabs.FirstOrDefault(t => string.Equals(t.Page?.Target?.TargetId, popupTargetId, StringComparison.Ordinal));
            }
#pragma warning restore CS0618

            if (existing != null) {
                await this.SelectTabCoreAsync(existing).ConfigureAwait(false);
                return;
            }

            if (this.TabCount >= MaxTabs) {
                Logger.Warn("Maximum tab count reached; closing popup.");
                try { await popup.CloseAsync().ConfigureAwait(false); } catch { /* ignore */ }
                return;
            }

            await this.PreparePageAsync(popup).ConfigureAwait(false);
            BrowserTab tab = this.RegisterTab(popup);

            await this.SelectTabCoreAsync(tab).ConfigureAwait(false);
            await this.RefreshTabStateAsync(tab).ConfigureAwait(false);
        }

        private void OnPageLoad(BrowserTab tab) {
            if (tab == null || tab.IsClosed) return;

            tab.IsLoading = false;
            tab.ZoomNeedsApply = true;
            tab.Touch();
            this.RequestStateRefresh();
        }

        private void OnPageFrameNavigated(BrowserTab tab, FrameNavigatedEventArgs args) {
            if (tab == null || tab.IsClosed) return;

            try {
                IFrame frame = args?.Frame;
                if (frame != null && ReferenceEquals(frame, tab.Page.MainFrame)) {
                    tab.ZoomNeedsApply = true;
                    string url = frame.Url;
                    if (!string.IsNullOrWhiteSpace(url) && url != tab.Url) {
                        tab.Url = url;
                        tab.Touch();
                    }
                }
            } catch {
                // Ignore transient frame state.
            }

            this.RequestStateRefresh();
        }

        private void OnPageDialog(object sender, DialogEventArgs e) {
            Dialog dialog = e.Dialog;
            if (dialog == null) return;

            // Run off the CDP message loop so the synchronous Accept/Dismiss call can receive its response.
            Task.Run(() => {
                try {
                    switch (dialog.DialogType) {
                        case DialogType.Alert:
                        case DialogType.BeforeUnload:
                            dialog.Accept();
                            break;
                        default:
                            dialog.Dismiss();
                            break;
                    }
                } catch (Exception ex) {
                    Logger.Debug(ex, "Failed to handle JavaScript dialog.");
                }
            });
        }

        #endregion

        #region Navigation & State

        public string NormalizeAddress(string input) {
            return AddressParser.Normalize(input, this._settings.GetSearchUrlTemplate());
        }

        public Task NavigateAsync(string input) {
            string url = this.NormalizeAddress(input);
            if (url == null) return Task.CompletedTask;

            this._lastUrl = url;

            return this.Enqueue(() => this.NavigateActiveTabToUrlAsync(url));
        }

        /// <summary>
        /// Opens a URL in a new tab (e.g. a favorite). Starts the browser session if needed;
        /// a freshly started session opens the URL as its first tab.
        /// </summary>
        public Task OpenUrlInNewTabAsync(string input) {
            string url = this.NormalizeAddress(input);
            if (url == null) return Task.CompletedTask;

            this._lastUrl = url;

            if (this._status == BrowserSessionStatus.Running) {
                return this.Enqueue(() => this.OpenUrlInNewTabCoreAsync(url));
            }

            return this.StartAsync().ContinueWith(startTask => {
                if (startTask.Status != TaskStatus.RanToCompletion || this._status != BrowserSessionStatus.Running) {
                    return Task.CompletedTask;
                }

                BrowserTab active = this._activeTab;
                if (active != null
                    && !active.IsClosed
                    && string.Equals(active.Url, url, StringComparison.OrdinalIgnoreCase)) {
                    return Task.CompletedTask;
                }

                return this.Enqueue(() => this.OpenUrlInNewTabCoreAsync(url));
            }, TaskScheduler.Default).Unwrap();
        }

        private async Task OpenUrlInNewTabCoreAsync(string url) {
            if (this._browser == null) return;

            if (this.TabCount >= MaxTabs) {
                Logger.Info("Maximum tab count ({count}) reached.", MaxTabs);
                return;
            }

            await this.CreateTabCoreAsync(url, select: true).ConfigureAwait(false);
        }

        private async Task NavigateActiveTabToUrlAsync(string url) {
            if (this._browser == null) return;

            BrowserTab tab = this._activeTab;
            if (tab == null || tab.IsClosed) {
                await this.CreateTabCoreAsync(url, select: true).ConfigureAwait(false);
            } else {
                this.ClearAutoStartTab(tab);
                await this.NavigateTabCoreAsync(tab, url).ConfigureAwait(false);
            }
        }

        private async Task NavigateTabCoreAsync(BrowserTab tab, string url) {
            if (tab == null || tab.IsClosed) return;

            tab.IsLoading = true;
            tab.Url = url;
            tab.Touch();

            try {
                JObject result = await tab.Cdp.SendAsync<JObject>("Page.navigate", new { url }).ConfigureAwait(false);
                string errorText = result?.Value<string>("errorText");
                if (!string.IsNullOrEmpty(errorText)) {
                    tab.IsLoading = false;
                    tab.Touch();
                    Logger.Debug("Navigation to {url} reported: {error}", url, errorText);
                }
            } catch (Exception ex) {
                tab.IsLoading = false;
                tab.Touch();
                Logger.Warn(ex, "Navigation to {url} failed.", url);
            }
        }

        public Task GoBackAsync() {
            return this.Enqueue(async () => {
                BrowserTab tab = this._activeTab;
                if (tab == null || tab.IsClosed) return;

                this.ClearAutoStartTab(tab);

                try {
                    JObject history = await tab.Cdp.SendAsync<JObject>("Page.getNavigationHistory").ConfigureAwait(false);
                    int index = history.Value<int?>("currentIndex") ?? 0;
                    JArray entries = history["entries"] as JArray;
                    if (entries == null) return;

                    int targetIndex = GetEffectiveBackIndex(entries, index);
                    if (targetIndex < 0) return;

                    long entryId = entries[targetIndex].Value<long>("id");
                    tab.IsLoading = true;
                    tab.Touch();
                    await tab.Cdp.SendAsync("Page.navigateToHistoryEntry", new { entryId }).ConfigureAwait(false);
                } catch (Exception ex) {
                    Logger.Debug(ex, "Going back failed.");
                }
            });
        }

        public Task GoForwardAsync() {
            return this.Enqueue(async () => {
                BrowserTab tab = this._activeTab;
                if (tab == null || tab.IsClosed) return;

                this.ClearAutoStartTab(tab);

                try {
                    JObject history = await tab.Cdp.SendAsync<JObject>("Page.getNavigationHistory").ConfigureAwait(false);
                    int index = history.Value<int?>("currentIndex") ?? 0;
                    JArray entries = history["entries"] as JArray;
                    if (entries == null || index + 1 >= entries.Count) return;

                    long entryId = entries[index + 1].Value<long>("id");
                    tab.IsLoading = true;
                    tab.Touch();
                    await tab.Cdp.SendAsync("Page.navigateToHistoryEntry", new { entryId }).ConfigureAwait(false);
                } catch (Exception ex) {
                    Logger.Debug(ex, "Going forward failed.");
                }
            });
        }

        /// <summary>
        /// Reloads the active tab, or stops the current load if one is in progress.
        /// </summary>
        public Task ReloadOrStopAsync() {
            return this.Enqueue(async () => {
                BrowserTab tab = this._activeTab;
                if (tab == null || tab.IsClosed) return;

                try {
                    if (tab.IsLoading) {
                        await tab.Cdp.SendAsync("Page.stopLoading").ConfigureAwait(false);
                        tab.IsLoading = false;
                        tab.Touch();
                    } else {
                        tab.IsLoading = true;
                        tab.Touch();
                        await tab.Cdp.SendAsync("Page.reload", new { ignoreCache = false }).ConfigureAwait(false);
                    }
                } catch (Exception ex) {
                    Logger.Debug(ex, "Reload/stop failed.");
                }
            });
        }

        public Task NewTabAsync() {
            if (this._status != BrowserSessionStatus.Running) {
                return this.StartAsync();
            }

            return this.Enqueue(() => this.OpenUrlInNewTabCoreAsync(this._settings.GetStartPage()));
        }

        public Task SelectTabAsync(BrowserTab tab) {
            return this.Enqueue(() => this.SelectTabCoreAsync(tab));
        }

        public Task SelectRelativeTabAsync(int delta) {
            return this.Enqueue(async () => {
                BrowserTab[] tabs = this.GetTabs();
                if (tabs.Length <= 1) return;

                int current = Array.IndexOf(tabs, this._activeTab);
                int next = ((current + delta) % tabs.Length + tabs.Length) % tabs.Length;
                await this.SelectTabCoreAsync(tabs[next]).ConfigureAwait(false);
            });
        }

        public Task CloseTabAsync(BrowserTab tab) {
            return this.Enqueue(() => this.CloseTabCoreAsync(tab));
        }

        public Task ReopenClosedTabAsync() {
            if (this._status == BrowserSessionStatus.Running || this._status == BrowserSessionStatus.Starting) {
                return this.Enqueue(() => this.ReopenClosedTabCoreAsync());
            }

            return Task.CompletedTask;
        }

        /// <summary>
        /// Queues a throttled refresh of the active tab's URL/title/history state.
        /// Call from the UI update loop; duplicate requests are coalesced.
        /// </summary>
        public void RequestStateRefresh() {
            if (this._status != BrowserSessionStatus.Running) return;
            if (Interlocked.Exchange(ref this._refreshQueued, 1) == 1) return;

            this.Enqueue(async () => {
                try {
                    if (this._status == BrowserSessionStatus.Running) {
                        await this.RefreshTabStateAsync(this._activeTab).ConfigureAwait(false);
                    }
                } finally {
                    Interlocked.Exchange(ref this._refreshQueued, 0);
                }
            });
        }

        private async Task RefreshTabStateAsync(BrowserTab tab) {
            if (tab == null || tab.IsClosed || this._browser == null) return;

            try {
                JObject history = await tab.Cdp.SendAsync<JObject>("Page.getNavigationHistory").ConfigureAwait(false);
                int index = history.Value<int?>("currentIndex") ?? 0;
                JArray entries = history["entries"] as JArray;

                string url = tab.Url;
                string title = null;
                bool canGoBack = false;
                bool canGoForward = false;

                if (entries != null && entries.Count > 0) {
                    int clampedIndex = Math.Max(0, Math.Min(index, entries.Count - 1));
                    JToken entry = entries[clampedIndex];
                    url = entry.Value<string>("url") ?? url;
                    title = entry.Value<string>("title");
                    canGoBack = GetEffectiveBackIndex(entries, clampedIndex) >= 0;
                    canGoForward = clampedIndex < entries.Count - 1;
                }

                try {
                    string documentTitle = await tab.Page.EvaluateExpressionAsync<string>("document.title").ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(documentTitle)) {
                        title = documentTitle;
                    }
                } catch {
                    // Evaluation can fail during navigation; history title is still usable.
                }

                if (tab.ZoomNeedsApply) {
                    tab.ZoomNeedsApply = false;
                    if (Math.Abs(tab.ZoomFactor - 1.0) > 0.001) {
                        try {
                            await ApplyTabZoomAsync(tab, tab.ZoomFactor).ConfigureAwait(false);
                        } catch (Exception ex) {
                            Logger.Debug(ex, "Reapplying page zoom failed.");
                        }
                    }
                }

                bool changed = false;

                if (!string.IsNullOrEmpty(url) && url != tab.Url) {
                    tab.Url = url;
                    changed = true;
                }

                if (!string.IsNullOrWhiteSpace(title) && title != tab.Title) {
                    tab.Title = title;
                    changed = true;
                }

                if (canGoBack != tab.CanGoBack) {
                    tab.CanGoBack = canGoBack;
                    changed = true;
                }

                if (canGoForward != tab.CanGoForward) {
                    tab.CanGoForward = canGoForward;
                    changed = true;
                }

                if (changed) tab.Touch();
            } catch (Exception ex) {
                Logger.Debug(ex, "Refreshing tab state failed.");
            }
        }

        /// <summary>
        /// Finds the previous meaningful history entry, skipping the about:blank entry that new
        /// tabs start with so Back is disabled until the user has actually navigated somewhere.
        /// </summary>
        private static int GetEffectiveBackIndex(JArray entries, int currentIndex) {
            if (entries == null) return -1;

            for (int i = currentIndex - 1; i >= 0 && i < entries.Count; i--) {
                string entryUrl = entries[i]?.Value<string>("url");
                if (!string.IsNullOrEmpty(entryUrl)
                    && !string.Equals(entryUrl, "about:blank", StringComparison.OrdinalIgnoreCase)) {
                    return i;
                }
            }

            return -1;
        }

        #endregion

        #region Viewport

        public void SetDesiredViewport(int width, int height) {
            Volatile.Write(ref this._desiredViewportWidth, ClampDimension(width));
            Volatile.Write(ref this._desiredViewportHeight, ClampDimension(height));
        }

        public Task ApplyViewportAsync() {
            return this.Enqueue(this.ApplyViewportCoreAsync);
        }

        private async Task ApplyViewportCoreAsync() {
            if (this._browser == null || this._status != BrowserSessionStatus.Running) return;

            BrowserTab tab = this._activeTab;
            if (tab == null || tab.IsClosed) return;

            int width  = Volatile.Read(ref this._desiredViewportWidth);
            int height = Volatile.Read(ref this._desiredViewportHeight);

            if (width == this.ViewportWidth && height == this.ViewportHeight) return;

            try {
                await tab.Page.SetViewportAsync(CreateViewportOptions(width, height)).ConfigureAwait(false);
                Volatile.Write(ref this._viewportWidth, width);
                Volatile.Write(ref this._viewportHeight, height);
                this.ClearPendingFrames();
                await this.RestartScreencastAsync(tab).ConfigureAwait(false);
            } catch (Exception ex) {
                Logger.Debug(ex, "Resizing the active tab failed.");
            }
        }

        #endregion

        #region Zoom

        private static readonly double[] ZoomLevels = {
            0.25, 0.33, 0.5, 0.67, 0.75, 0.8, 0.9, 1.0, 1.1, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0, 4.0, 5.0
        };

        private const string ZoomScript = @"(() => {
  const zoom = __ZOOM__;
  const root = document.documentElement;
  if (!root) return 1;
  root.style.zoom = zoom === 1 ? '' : String(zoom);
  return zoom;
})()";

        public double ActiveZoomFactor {
            get {
                BrowserTab tab = this._activeTab;
                return tab == null ? 1.0 : tab.ZoomFactor;
            }
        }

        public Task AdjustZoomAsync(int direction) {
            if (direction == 0) return this.ResetZoomAsync();

            return this.Enqueue(async () => {
                BrowserTab tab = this._activeTab;
                if (tab == null || tab.IsClosed) return;

                int currentIndex = GetNearestZoomIndex(tab.ZoomFactor);
                int nextIndex = Math.Max(0, Math.Min(ZoomLevels.Length - 1, currentIndex + Math.Sign(direction)));
                double nextZoom = ZoomLevels[nextIndex];
                tab.ZoomFactor = nextZoom;

                try {
                    await ApplyTabZoomAsync(tab, nextZoom).ConfigureAwait(false);
                } catch (Exception ex) {
                    Logger.Debug(ex, "Applying page zoom failed.");
                }
            });
        }

        public Task ResetZoomAsync() {
            return this.Enqueue(async () => {
                BrowserTab tab = this._activeTab;
                if (tab == null || tab.IsClosed) return;

                tab.ZoomFactor = 1.0;

                try {
                    await ApplyTabZoomAsync(tab, 1.0).ConfigureAwait(false);
                } catch (Exception ex) {
                    Logger.Debug(ex, "Resetting page zoom failed.");
                }
            });
        }

        private static int GetNearestZoomIndex(double zoom) {
            int bestIndex = Array.IndexOf(ZoomLevels, 1.0);
            double bestDistance = double.MaxValue;

            for (int i = 0; i < ZoomLevels.Length; i++) {
                double distance = Math.Abs(ZoomLevels[i] - zoom);
                if (distance < bestDistance) {
                    bestDistance = distance;
                    bestIndex = i;
                }
            }

            return bestIndex;
        }

        private static async Task ApplyTabZoomAsync(BrowserTab tab, double zoom) {
            if (tab == null || tab.IsClosed) return;

            string expression = ZoomScript.Replace(
                "__ZOOM__",
                zoom.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));

            await tab.Cdp.SendAsync("Runtime.evaluate", new {
                expression    = expression,
                returnByValue = true
            }).ConfigureAwait(false);
        }

        #endregion

        #region Input Commands

        /// <summary>
        /// Enqueues an input command targeting the currently active tab. The closure should
        /// check the tab and page state itself; input commands are fire-and-forget.
        /// </summary>
        public void EnqueueInput(Func<BrowserTab, Task> command) {
            if (command == null || this._disposed) return;

            BrowserTab tab = this._activeTab;
            if (tab == null) return;

            this.Enqueue(async () => {
                if (tab.IsClosed || this._browser == null) return;
                await command(tab).ConfigureAwait(false);
            });
        }

        public Task SendCdpInputAsync(BrowserTab tab, string method, object parameters) {
            if (tab == null || tab.IsClosed) return Task.CompletedTask;
            return tab.Cdp.SendAsync(method, parameters);
        }

        private const string FindInPageScript = @"(() => {
  const query = __QUERY__;
  const direction = __DIRECTION__;
  const restart = __RESTART__;
  const state = window.__magitechFind || (window.__magitechFind = { ranges: [], index: -1, query: null });
  try {
    if (!query) {
      if (window.CSS && CSS.highlights) {
        CSS.highlights.delete('magitech-find-all');
        CSS.highlights.delete('magitech-find-current');
      }
      state.ranges = [];
      state.index = -1;
      state.query = '';
      return { count: 0, index: -1 };
    }

    if (restart || state.query !== query || !state.ranges || state.ranges.length === 0) {
      if (!document.getElementById('magitech-find-style')) {
        const style = document.createElement('style');
        style.id = 'magitech-find-style';
        style.textContent = '::highlight(magitech-find-all){background-color:#ffd76a;color:#111;}::highlight(magitech-find-current){background-color:#ff9d2e;color:#111;}';
        (document.head || document.documentElement).appendChild(style);
      }

      const ranges = [];
      const needle = query.toLowerCase();
      const maxMatches = 2000;
      const root = document.body || document.documentElement;
      if (root) {
        const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT, {
          acceptNode(node) {
            if (!node.nodeValue || !node.nodeValue.trim()) return NodeFilter.FILTER_REJECT;
            const parent = node.parentElement;
            if (!parent) return NodeFilter.FILTER_REJECT;
            if (parent.getClientRects().length === 0) return NodeFilter.FILTER_REJECT;
            const tag = parent.tagName;
            if (tag === 'SCRIPT' || tag === 'STYLE' || tag === 'NOSCRIPT' || tag === 'TEXTAREA') return NodeFilter.FILTER_REJECT;
            return NodeFilter.FILTER_ACCEPT;
          }
        });

        let node;
        while ((node = walker.nextNode()) && ranges.length < maxMatches) {
          const haystack = node.nodeValue.toLowerCase();
          let offset = 0;
          while (ranges.length < maxMatches) {
            const at = haystack.indexOf(needle, offset);
            if (at < 0) break;
            const range = document.createRange();
            range.setStart(node, at);
            range.setEnd(node, at + query.length);
            ranges.push(range);
            offset = at + Math.max(1, needle.length);
          }
        }
      }

      state.ranges = ranges;
      state.query = query;
      state.index = ranges.length > 0 ? (direction >= 0 ? 0 : ranges.length - 1) : -1;

      if (window.CSS && CSS.highlights && typeof Highlight !== 'undefined') {
        CSS.highlights.set('magitech-find-all', new Highlight(...ranges));
      }
    } else {
      const total = state.ranges.length;
      state.index = total > 0 ? (state.index + direction + total) % total : -1;
    }

    const count = state.ranges.length;
    if (count > 0 && state.index >= 0) {
      const range = state.ranges[state.index];
      if (window.CSS && CSS.highlights && typeof Highlight !== 'undefined') {
        CSS.highlights.set('magitech-find-current', new Highlight(range));
      }

      const container = range.startContainer;
      const element = container.nodeType === Node.ELEMENT_NODE ? container : container.parentElement;
      if (element && element.scrollIntoView) {
        element.scrollIntoView({ block: 'center', inline: 'nearest' });
      }
    } else if (window.CSS && CSS.highlights) {
      CSS.highlights.delete('magitech-find-current');
    }

    return { count: count, index: state.index };
  } catch (error) {
    return { count: 0, index: -1, error: String(error) };
  }
})()";

        /// <summary>
        /// Highlights and navigates text matches in the active tab using CSS Custom Highlight API.
        /// The callback receives the total match count and the zero-based current match index.
        /// </summary>
        public void FindInPageAsync(string query, bool forward, bool restart, Action<int, int> completed) {
            if (this._disposed) {
                completed?.Invoke(0, -1);
                return;
            }

            BrowserTab tab = this._activeTab;
            if (tab == null) {
                completed?.Invoke(0, -1);
                return;
            }

            this.Enqueue(async () => {
                int count = 0;
                int index = -1;

                if (!tab.IsClosed && this._browser != null) {
                    try {
                        string expression = FindInPageScript
                            .Replace("__QUERY__", JsonConvert.SerializeObject(query ?? string.Empty))
                            .Replace("__DIRECTION__", forward ? "1" : "-1")
                            .Replace("__RESTART__", restart ? "true" : "false");

                        JObject response = await tab.Cdp.SendAsync<JObject>("Runtime.evaluate", new {
                            expression    = expression,
                            returnByValue = true
                        }).ConfigureAwait(false);

                        JObject value = response?["result"]?["value"] as JObject;
                        if (value != null) {
                            count = value.Value<int?>("count") ?? 0;
                            index = value.Value<int?>("index") ?? -1;
                        }
                    } catch (Exception ex) {
                        Logger.Debug(ex, "Find in page failed.");
                    }
                }

                completed?.Invoke(count, index);
            });
        }

        #endregion

        #region Screencast & Frames

        private async Task RestartScreencastAsync(BrowserTab tab) {
            if (tab == null || tab.IsClosed) return;

            try {
                await tab.Cdp.SendAsync("Page.stopScreencast").ConfigureAwait(false);
            } catch {
                // No screencast running yet.
            }

            try {
                await tab.Cdp.SendAsync("Page.startScreencast", new {
                    format        = "jpeg",
                    quality       = this._settings.GetFrameQuality(),
                    maxWidth      = Math.Max(1, this.ViewportWidth),
                    maxHeight     = Math.Max(1, this.ViewportHeight),
                    everyNthFrame = 1
                }).ConfigureAwait(false);
            } catch (Exception ex) {
                Logger.Debug(ex, "Starting screencast failed.");
            }
        }

        private void OnCdpMessageReceived(object sender, MessageEventArgs e) {
            if (e == null || e.MessageID != "Page.screencastFrame") return;

            BrowserTab active = this._activeTab;
            if (active == null || active.IsClosed || !ReferenceEquals(sender, active.Cdp)) return;

            try {
                JObject payload = e.MessageData as JObject;
                if (payload == null) return;

                int sessionId = payload.Value<int?>("sessionId") ?? 0;
                string data = payload.Value<string>("data");

                this.AcknowledgeFrame(active, sessionId);

                if (string.IsNullOrEmpty(data)) return;

                byte[] bytes = Convert.FromBase64String(data);
                Interlocked.Exchange(ref this._pendingJpeg, bytes);
                this._frameSignal.Set();
            } catch (Exception ex) {
                Logger.Debug(ex, "Failed to process a screencast frame.");
            }
        }

        private void AcknowledgeFrame(BrowserTab tab, int sessionId) {
            try {
                Task ack = tab.Cdp.SendAsync("Page.screencastFrameAck", new { sessionId });
                _ = ack.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
            } catch {
                // Session closed while acknowledging.
            }
        }

        private void StartDecodeLoop() {
            this.StopDecodeLoopSynchronously();

            this.ClearPendingFrames();
            this._frameSignal.Reset();

            this._decodeCts = new CancellationTokenSource();
            CancellationToken token = this._decodeCts.Token;
            this._decodeTask = Task.Factory.StartNew(() => this.DecodeLoop(token),
                                                     token,
                                                     TaskCreationOptions.LongRunning,
                                                     TaskScheduler.Default);
        }

        private async Task StopDecodeLoopAsync() {
            CancellationTokenSource cts = this._decodeCts;
            Task decodeTask = this._decodeTask;
            this._decodeCts = null;
            this._decodeTask = null;

            if (cts != null) {
                try { cts.Cancel(); } catch { /* ignore */ }
                this._frameSignal.Set();
            }

            if (decodeTask != null) {
                try { await decodeTask.ConfigureAwait(false); } catch { /* ignore */ }
            }

            cts?.Dispose();
            this.ClearPendingFrames();
        }

        private void StopDecodeLoopSynchronously() {
            CancellationTokenSource cts = this._decodeCts;
            Task decodeTask = this._decodeTask;
            this._decodeCts = null;
            this._decodeTask = null;

            if (cts != null) {
                try { cts.Cancel(); } catch { /* ignore */ }
                this._frameSignal.Set();
            }

            if (decodeTask != null) {
                try { decodeTask.Wait(2000); } catch { /* ignore */ }
            }

            cts?.Dispose();
            this.ClearPendingFrames();
        }

        private void DecodeLoop(CancellationToken token) {
            int lastDecodedTick = 0;

            // Keep WIC alive entirely on the decode worker thread.
            using (var frameDecoder = new FrameDecoder()) {
                while (!token.IsCancellationRequested) {
                    try {
                        this._frameSignal.Wait(token);
                    } catch (OperationCanceledException) {
                        break;
                    }

                    while (!token.IsCancellationRequested) {
                        byte[] jpeg = Interlocked.Exchange(ref this._pendingJpeg, null);
                        if (jpeg == null) break;

                        int minIntervalMs = 1000 / Math.Max(1, this._settings.GetMaxFrameRate());
                        int now = Environment.TickCount;
                        int elapsed = unchecked(now - lastDecodedTick);

                        if (lastDecodedTick != 0 && elapsed >= 0 && elapsed < minIntervalMs) {
                            int delay = minIntervalMs - elapsed;
                            if (token.WaitHandle.WaitOne(delay)) break;

                            byte[] newer = Interlocked.Exchange(ref this._pendingJpeg, null);
                            if (newer != null) jpeg = newer;
                        }

                        FrameBuffer buffer = this.RentFrameBuffer();
                        if (!frameDecoder.TryDecode(jpeg, buffer)) {
                            this.ReturnFrameBuffer(buffer);
                            continue;
                        }

                        lastDecodedTick = Environment.TickCount;

                        FrameBuffer previous = Interlocked.Exchange(ref this._latestFrame, buffer);
                        if (previous != null) {
                            this.ReturnFrameBuffer(previous);
                        }
                    }

                    this._frameSignal.Reset();

                    if (Volatile.Read(ref this._pendingJpeg) != null) {
                        this._frameSignal.Set();
                    }
                }
            }
        }

        private FrameBuffer RentFrameBuffer() {
            lock (this._framePoolLock) {
                if (this._framePool.Count > 0) return this._framePool.Pop();
            }

            return new FrameBuffer();
        }

        private void ReturnFrameBuffer(FrameBuffer buffer) {
            if (buffer == null) return;

            lock (this._framePoolLock) {
                if (this._framePool.Count < 4) {
                    this._framePool.Push(buffer);
                }
            }
        }

        private void ClearPendingFrames() {
            Interlocked.Exchange(ref this._pendingJpeg, null);

            FrameBuffer latest = Interlocked.Exchange(ref this._latestFrame, null);
            if (latest != null) {
                this.ReturnFrameBuffer(latest);
            }
        }

        /// <summary>
        /// Takes the newest decoded frame, if one is available. The caller must pass it
        /// back via <see cref="ReturnFrame"/> once uploaded to a texture.
        /// </summary>
        public bool TryTakeLatestFrame(out FrameBuffer frame) {
            frame = Interlocked.Exchange(ref this._latestFrame, null);
            return frame != null;
        }

        public void ReturnFrame(FrameBuffer frame) {
            this.ReturnFrameBuffer(frame);
        }

        #endregion

        #region IDisposable

        public void Dispose() {
            if (this._disposed) return;

            Task stopTask = null;
            lock (this._lifecycleLock) {
                this._disposed = true;

                if (!(this._status == BrowserSessionStatus.NotStarted && this._browser == null)) {
                    this._status = BrowserSessionStatus.Stopping;
                    stopTask = this.Enqueue(this.StopCoreAsync);
                }
            }

            try {
                stopTask?.Wait(4000);
            } catch (Exception ex) {
                Logger.Debug(ex, "Timed out waiting for the browser to stop.");
            }

            try {
                this._commands.CompleteAdding();
            } catch { /* ignore */ }

            try {
                this._commandWorker.Wait(3000);
            } catch { /* ignore */ }

            this.StopDecodeLoopSynchronously();

            IBrowser browser = this._browser;
            this._browser = null;
            if (browser != null) {
                browser.Disconnected -= this.OnBrowserDisconnected;
                try { browser.CloseAsync().Wait(1500); } catch { /* ignore */ }
                try { browser.Dispose(); } catch { /* ignore */ }
            }

            this.ClearPendingFrames();
            this._frameSignal.Dispose();
            this._commands.Dispose();
        }

        #endregion

    }

}
