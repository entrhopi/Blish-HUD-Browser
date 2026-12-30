using System.Threading;
using PuppeteerSharp;

namespace Browser {

    /// <summary>
    /// State for a single browser tab (one Puppeteer page).
    /// </summary>
    public sealed class BrowserTab {

        private static int _nextId;

        private long _version;

        public int Id { get; }

        public IPage Page { get; }

        public ICDPSession Cdp { get; }

        public volatile string Url = string.Empty;

        public volatile string Title = "New Tab";

        public volatile bool IsLoading;

        public volatile bool CanGoBack;

        public volatile bool CanGoForward;

        public volatile bool IsClosed;

        public volatile bool ZoomNeedsApply;

        private double _zoomFactor = 1.0;

        public double ZoomFactor {
            get => Volatile.Read(ref this._zoomFactor);
            set => Volatile.Write(ref this._zoomFactor, value);
        }

        /// <summary>
        /// Incremented whenever any UI-visible property changes. The window polls this
        /// to avoid redrawing or rebuilding controls every frame.
        /// </summary>
        public long Version => Interlocked.Read(ref this._version);

        public BrowserTab(IPage page, ICDPSession cdp) {
            this.Id  = Interlocked.Increment(ref _nextId);
            this.Page = page;
            this.Cdp  = cdp;
        }

        public void Touch() {
            Interlocked.Increment(ref this._version);
        }

        public override string ToString() {
            return string.IsNullOrWhiteSpace(this.Title) ? "New Tab" : this.Title;
        }

    }

}
