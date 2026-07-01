using System;
using System.Collections.Generic;
using Blish_HUD;
using Blish_HUD.Controls;
using Blish_HUD.Input;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MonoGame.Extended.BitmapFonts;

namespace Browser {

    /// <summary>
    /// Custom-drawn tab strip shown above the browser toolbar.
    /// </summary>
    public sealed class TabStrip : Control {

        private const int StripHeight = 26;
        private const int PlusButtonWidth = 28;
        private const int MinTabWidth = 64;
        private const int MaxTabWidth = 190;
        private const int CloseButtonSize = 18;

        private readonly BrowserSession _session;

        private int _hoverTabIndex = -1;
        private bool _hoverClose;
        private bool _hoverPlus;

        public event EventHandler<ValueEventArgs<BrowserTab>> TabSelected;
        public event EventHandler<ValueEventArgs<BrowserTab>> TabClosed;
        public event EventHandler NewTabRequested;

        public TabStrip(BrowserSession session) {
            this._session = session ?? throw new ArgumentNullException(nameof(session));
            this.Size = new Point(600, StripHeight);
        }

        private readonly struct TabLayout {

            public readonly Rectangle Bounds;
            public readonly Rectangle CloseBounds;
            public readonly BrowserTab Tab;

            public TabLayout(Rectangle bounds, Rectangle closeBounds, BrowserTab tab) {
                this.Bounds      = bounds;
                this.CloseBounds = closeBounds;
                this.Tab         = tab;
            }

        }

        private void ComputeLayout(out List<TabLayout> tabs, out Rectangle plusBounds) {
            tabs = new List<TabLayout>();
            plusBounds = Rectangle.Empty;

            BrowserTab[] snapshot = this._session.GetTabs();
            int count = snapshot.Length;
            int width = Math.Max(1, this.Width);
            int available = Math.Max(0, width - PlusButtonWidth);
            int tabWidth = count > 0 ? Math.Max(MinTabWidth, Math.Min(MaxTabWidth, available / count)) : 0;

            // If there are so many tabs that min width overflows, shrink them to fit.
            if (count > 0 && tabWidth * count > available) {
                tabWidth = Math.Max(24, available / count);
            }

            for (int i = 0; i < count; i++) {
                Rectangle bounds = new Rectangle(i * tabWidth, 0, tabWidth, StripHeight);
                int closeX = bounds.Right - CloseButtonSize - 4;
                int closeY = (StripHeight - CloseButtonSize) / 2;
                Rectangle closeBounds = new Rectangle(closeX, closeY, CloseButtonSize, CloseButtonSize);
                tabs.Add(new TabLayout(bounds, closeBounds, snapshot[i]));
            }

            int plusX = Math.Min(width - PlusButtonWidth, count * tabWidth);
            if (plusX >= 0 && width >= PlusButtonWidth) {
                plusBounds = new Rectangle(plusX, 0, PlusButtonWidth, StripHeight);
            }
        }

        protected override void OnClick(MouseEventArgs e) {
            base.OnClick(e);

            Point position = this.RelativeMousePosition;
            this.ComputeLayout(out List<TabLayout> tabs, out Rectangle plusBounds);

            if (plusBounds.Contains(position)) {
                if (this._session.TabCount < BrowserSession.MaxTabs) {
                    this.NewTabRequested?.Invoke(this, EventArgs.Empty);
                }
                return;
            }

            foreach (TabLayout layout in tabs) {
                if (layout.CloseBounds.Contains(position)) {
                    this.TabClosed?.Invoke(this, new ValueEventArgs<BrowserTab>(layout.Tab));
                    return;
                }

                if (layout.Bounds.Contains(position)) {
                    this.TabSelected?.Invoke(this, new ValueEventArgs<BrowserTab>(layout.Tab));
                    return;
                }
            }
        }

        protected override void OnMouseMoved(MouseEventArgs e) {
            base.OnMouseMoved(e);
            this.UpdateHoverState();
        }

        protected override void OnMouseLeft(MouseEventArgs e) {
            this._hoverTabIndex = -1;
            this._hoverClose = false;
            this._hoverPlus = false;
            base.OnMouseLeft(e);
        }

        private void UpdateHoverState() {
            Point position = this.RelativeMousePosition;
            this.ComputeLayout(out List<TabLayout> tabs, out Rectangle plusBounds);

            int hoverTab = -1;
            bool hoverClose = false;

            for (int i = 0; i < tabs.Count; i++) {
                if (!tabs[i].Bounds.Contains(position)) continue;
                hoverTab = i;
                hoverClose = tabs[i].CloseBounds.Contains(position);
                break;
            }

            this._hoverTabIndex = hoverTab;
            this._hoverClose = hoverClose;
            this._hoverPlus = plusBounds.Contains(position);
        }

        protected override void Paint(SpriteBatch spriteBatch, Rectangle bounds) {
            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, bounds, Color.FromNonPremultiplied(22, 24, 30, 255));

            this.ComputeLayout(out List<TabLayout> tabs, out Rectangle plusBounds);
            BrowserTab active = this._session.ActiveTab;

            for (int i = 0; i < tabs.Count; i++) {
                TabLayout layout = tabs[i];
                bool isActive = ReferenceEquals(layout.Tab, active);
                bool isHovered = i == this._hoverTabIndex;

                Color tabColor = isActive
                    ? Color.FromNonPremultiplied(54, 61, 76, 255)
                    : isHovered
                        ? Color.FromNonPremultiplied(42, 47, 58, 255)
                        : Color.FromNonPremultiplied(31, 34, 42, 255);

                Rectangle tabRect = new Rectangle(layout.Bounds.X + 1, isActive ? 1 : 3, Math.Max(1, layout.Bounds.Width - 2), StripHeight - (isActive ? 1 : 3));
                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, tabRect, tabColor);

                if (isActive) {
                    spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(tabRect.X, 0, tabRect.Width, 2), Color.FromNonPremultiplied(86, 180, 255, 255));
                }

                string title = GetTabTitle(layout.Tab);
                Rectangle titleRect = new Rectangle(layout.Bounds.X + 8, 0, Math.Max(1, layout.Bounds.Width - CloseButtonSize - 14), StripHeight);
                Color titleColor = isActive ? Color.White : Color.FromNonPremultiplied(196, 203, 214, 255);

                spriteBatch.DrawStringOnCtrl(this,
                                             TruncateText(title, Content.DefaultFont14, titleRect.Width),
                                             Content.DefaultFont14,
                                             titleRect,
                                             titleColor,
                                             wrap: false,
                                             stroke: false,
                                             strokeDistance: 1,
                                             horizontalAlignment: HorizontalAlignment.Left,
                                             verticalAlignment: VerticalAlignment.Middle);

                bool closeHovered = isHovered && this._hoverClose;
                Color closeColor = closeHovered
                    ? Color.White
                    : isActive || isHovered
                        ? Color.FromNonPremultiplied(186, 194, 206, 255)
                        : Color.FromNonPremultiplied(128, 136, 148, 255);

                if (closeHovered) {
                    spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, layout.CloseBounds, Color.FromNonPremultiplied(170, 58, 58, 255));
                }

                spriteBatch.DrawStringOnCtrl(this,
                                             "x",
                                             Content.DefaultFont14,
                                             layout.CloseBounds,
                                             closeColor,
                                             horizontalAlignment: HorizontalAlignment.Center,
                                             verticalAlignment: VerticalAlignment.Middle);
            }

            if (!plusBounds.IsEmpty) {
                bool canAdd = this._session.TabCount < BrowserSession.MaxTabs;
                Color plusColor = !canAdd
                    ? Color.FromNonPremultiplied(88, 94, 104, 255)
                    : this._hoverPlus
                        ? Color.White
                        : Color.FromNonPremultiplied(178, 186, 198, 255);

                if (this._hoverPlus && canAdd) {
                    spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(plusBounds.X + 2, 3, plusBounds.Width - 4, plusBounds.Height - 4), Color.FromNonPremultiplied(42, 47, 58, 255));
                }

                spriteBatch.DrawStringOnCtrl(this,
                                             "+",
                                             Content.DefaultFont16,
                                             plusBounds,
                                             plusColor,
                                             horizontalAlignment: HorizontalAlignment.Center,
                                             verticalAlignment: VerticalAlignment.Middle);
            }
        }

        private static string TruncateText(string text, BitmapFont font, int maxWidth) {
            if (string.IsNullOrEmpty(text) || maxWidth <= 0) return string.Empty;
            if (font.MeasureString(text).Width <= maxWidth) return text;

            const string ellipsis = "...";
            for (int length = text.Length - 1; length > 0; length--) {
                string candidate = text.Substring(0, length).TrimEnd() + ellipsis;
                if (font.MeasureString(candidate).Width <= maxWidth) {
                    return candidate;
                }
            }

            return ellipsis;
        }

        private static string GetTabTitle(BrowserTab tab) {
            string title = tab?.Title;
            if (string.IsNullOrWhiteSpace(title)) {
                string url = tab?.Url;
                if (!string.IsNullOrWhiteSpace(url) && !string.Equals(url, "about:blank", StringComparison.OrdinalIgnoreCase)) {
                    title = url;
                } else {
                    title = "New Tab";
                }
            }

            title = title.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (title.Length > 80) {
                title = title.Substring(0, 79) + "...";
            }

            return title;
        }

    }

}
