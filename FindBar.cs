using System;
using Blish_HUD;
using Blish_HUD.Controls;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Browser {

    /// <summary>
    /// Floating find-in-page bar shown over the browser viewport.
    /// </summary>
    public sealed class FindBar : Container {

        public const int BarWidth  = 392;
        public const int BarHeight = 38;

        private readonly TextBox _queryBox;
        private readonly Label _matchLabel;
        private readonly StandardButton _previousButton;
        private readonly StandardButton _nextButton;
        private readonly StandardButton _closeButton;

        public event EventHandler QueryChanged;
        public event EventHandler NextRequested;
        public event EventHandler PreviousRequested;
        public event EventHandler CloseRequested;

        public string Query => this._queryBox.Text ?? string.Empty;

        public bool IsInputFocused => this._queryBox.Focused;

        public FindBar() {
            this.Size        = new Point(BarWidth, BarHeight);
            this.Visible     = false;
            this.ZIndex      = 20;
            this.ClipsBounds = true;

            this._queryBox = new TextBox {
                Parent          = this,
                Location        = new Point(8, 5),
                Size            = new Point(180, 27),
                PlaceholderText = "Find in page",
                MaxLength       = 512
            };

            this._matchLabel = new Label {
                Parent              = this,
                Location            = new Point(192, 6),
                Size                = new Point(60, 26),
                Font                = Content.DefaultFont14,
                TextColor           = Color.FromNonPremultiplied(238, 226, 200, 255),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment   = VerticalAlignment.Middle,
                Text                = string.Empty
            };

            this._previousButton = new StandardButton {
                Parent  = this,
                Location = new Point(256, 6),
                Size    = new Point(44, 26),
                Text    = "Prev",
                Enabled = false
            };

            this._nextButton = new StandardButton {
                Parent  = this,
                Location = new Point(303, 6),
                Size    = new Point(44, 26),
                Text    = "Next",
                Enabled = false
            };

            this._closeButton = new StandardButton {
                Parent  = this,
                Location = new Point(350, 5),
                Size    = new Point(26, 26),
                Text    = "X"
            };

            this._queryBox.TextChanged += (sender, args) => this.QueryChanged?.Invoke(this, EventArgs.Empty);
            this._queryBox.EnterPressed += this.OnQueryEnterPressed;

            this._previousButton.Click += (sender, args) => {
                this._queryBox.Focused = true;
                this.PreviousRequested?.Invoke(this, EventArgs.Empty);
            };

            this._nextButton.Click += (sender, args) => {
                this._queryBox.Focused = true;
                this.NextRequested?.Invoke(this, EventArgs.Empty);
            };

            this._closeButton.Click += (sender, args) => this.CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        public void ShowBar() {
            this.Visible = true;
        }

        public void HideBar() {
            if (this._queryBox.Focused) {
                this._queryBox.Focused = false;
            }
            this.Visible = false;
        }

        public void FocusInput(bool selectAll) {
            if (!this._queryBox.Focused) {
                this._queryBox.Focused = true;
            }

            if (selectAll) {
                this._queryBox.SelectionStart = 0;
                this._queryBox.SelectionEnd   = this._queryBox.Length;
                this._queryBox.CursorIndex    = this._queryBox.Length;
            } else {
                this._queryBox.SelectionStart = this._queryBox.Length;
                this._queryBox.SelectionEnd   = this._queryBox.Length;
                this._queryBox.CursorIndex    = this._queryBox.Length;
            }
        }

        public void SetStatus(string text, bool enableNavigation) {
            if (!string.Equals(this._matchLabel.Text, text, StringComparison.Ordinal)) {
                this._matchLabel.Text = text;
            }

            if (this._previousButton.Enabled != enableNavigation) {
                this._previousButton.Enabled = enableNavigation;
            }

            if (this._nextButton.Enabled != enableNavigation) {
                this._nextButton.Enabled = enableNavigation;
            }
        }

        private void OnQueryEnterPressed(object sender, EventArgs e) {
            // TextBox clears focus before raising EnterPressed.
            this._queryBox.Focused = true;

            KeyboardState keyboardState = GameService.Input.Keyboard.State;
            bool backwards = keyboardState.IsKeyDown(Keys.LeftShift) || keyboardState.IsKeyDown(Keys.RightShift);

            if (backwards) {
                this.PreviousRequested?.Invoke(this, EventArgs.Empty);
            } else {
                this.NextRequested?.Invoke(this, EventArgs.Empty);
            }
        }

        public override void PaintBeforeChildren(SpriteBatch spriteBatch, Rectangle bounds) {
            Color background = Color.FromNonPremultiplied(20, 16, 12, 242);
            Color border     = Color.FromNonPremultiplied(126, 101, 62, 235);
            Color accent     = Color.FromNonPremultiplied(235, 176, 92, 255);

            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, bounds, background);
            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(bounds.Left, bounds.Top, bounds.Width, 2), accent);
            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(bounds.Left, bounds.Bottom - 1, bounds.Width, 1), border);
            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(bounds.Left, bounds.Top, 1, bounds.Height), border);
            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(bounds.Right - 1, bounds.Top, 1, bounds.Height), border);

            base.PaintBeforeChildren(spriteBatch, bounds);
        }

        protected override void DisposeControl() {
            if (this._queryBox.Focused) {
                this._queryBox.Focused = false;
            }
            base.DisposeControl();
        }

    }

}
