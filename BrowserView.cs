using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Blish_HUD;
using Blish_HUD.Controls;
using Blish_HUD.Input;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using MouseEventArgs = Blish_HUD.Input.MouseEventArgs;

namespace Browser {

    /// <summary>
    /// Renders the active browser tab's screencast frames and forwards mouse/keyboard input.
    /// </summary>
    public sealed class BrowserView : Control {

        private static readonly Logger Logger = Logger.GetLogger<BrowserView>();

        private const int StaleTextThresholdMs = 150;
        private const int ResizeDebounceMs = 120;
        private const int KeyRepeatDelayMs = 450;
        private const int KeyRepeatIntervalMs = 35;

        private readonly struct PendingText {

            public readonly string Text;
            public readonly int Timestamp;

            public PendingText(string text, int timestamp) {
                this.Text      = text;
                this.Timestamp = timestamp;
            }

        }

        private readonly BrowserSession _session;
        private readonly ConcurrentQueue<PendingText> _pendingTexts = new ConcurrentQueue<PendingText>();
        private readonly Dictionary<Keys, KeyDescriptor> _pressedKeys = new Dictionary<Keys, KeyDescriptor>();
        private readonly HashSet<Keys> _heldKeys = new HashSet<Keys>();
        private readonly Dictionary<Keys, int> _keyRepeatStart = new Dictionary<Keys, int>();
        private readonly Dictionary<Keys, int> _keyRepeatLast = new Dictionary<Keys, int>();

        private Texture2D _texture;
        private int _sessionGeneration;

        private volatile bool _keyboardCaptured;

        private bool _leftDown;
        private bool _rightDown;
        private string _lastClickButton = "none";
        private Point _lastClickPosition;
        private int _lastClickTimestamp;
        private int _leftClickCount;
        private int _rightClickCount;

        private bool _resizePending;
        private int _lastResizeTimestamp;

        public event EventHandler FocusAddressBarRequested;
        public event EventHandler FindRequested;
        public event EventHandler<ValueEventArgs<int>> ZoomRequested;
        public event EventHandler BackRequested;
        public event EventHandler ForwardRequested;
        public event EventHandler ReloadRequested;
        public event EventHandler NewTabRequested;
        public event EventHandler ReopenClosedTabRequested;
        public event EventHandler CloseTabRequested;
        public event EventHandler CloseWindowRequested;
        public event EventHandler<ValueEventArgs<int>> SwitchTabRequested;

        public bool IsKeyboardCaptured => this._keyboardCaptured;

        public BrowserView(BrowserSession session) {
            this._session = session ?? throw new ArgumentNullException(nameof(session));
            this._sessionGeneration = session.Generation;

            this.Size = new Point(800, 500);

            GameService.Input.Mouse.MouseMoved             += this.OnGlobalMouseMoved;
            GameService.Input.Mouse.LeftMouseButtonPressed += this.OnGlobalLeftMouseButtonPressed;
            GameService.Input.Mouse.LeftMouseButtonReleased += this.OnGlobalLeftMouseButtonReleased;
            GameService.Input.Mouse.RightMouseButtonPressed += this.OnGlobalRightMouseButtonPressed;
            GameService.Input.Mouse.RightMouseButtonReleased += this.OnGlobalRightMouseButtonReleased;
            GameService.Input.Mouse.MouseWheelScrolled     += this.OnGlobalMouseWheelScrolled;
            GameService.Input.Keyboard.KeyPressed          += this.OnGlobalKeyPressed;
            GameService.Input.Keyboard.KeyReleased         += this.OnGlobalKeyReleased;
        }

        protected override CaptureType CapturesInput() {
            return CaptureType.Mouse | CaptureType.MouseWheel;
        }

        public override bool GetFocusState() {
            return this._keyboardCaptured;
        }

        public override void UnsetFocus() {
            this.ReleaseKeyboardCapture();
            if (ReferenceEquals(GameService.Input.Keyboard.FocusedControl, this)) {
                GameService.Input.Keyboard.FocusedControl = null;
            }

            base.UnsetFocus();
        }

        #region Keyboard Focus

        /// <summary>
        /// Captures keyboard input for the browser page. While captured, all printable keys are
        /// routed into the page and blocked from reaching Guild Wars 2.
        /// </summary>
        public void CaptureKeyboard() {
            if (this._keyboardCaptured) return;

            this.DrainPendingTexts();
            this._heldKeys.Clear();
            this._pressedKeys.Clear();
            this._keyRepeatStart.Clear();
            this._keyRepeatLast.Clear();

            this._keyboardCaptured = true;
            GameService.Input.Keyboard.FocusedControl = this;
            GameService.Input.Keyboard.SetTextInputListner(this.OnTextInput);
        }

        /// <summary>
        /// Releases keyboard capture and releases any keys still held in the page.
        /// </summary>
        public void ReleaseKeyboardCapture() {
            if (!this._keyboardCaptured) return;

            this._keyboardCaptured = false;
            this.DrainPendingTexts();

            int modifiers = KeyMap.GetModifierMask(this._heldKeys);
            foreach (KeyValuePair<Keys, KeyDescriptor> pair in this._pressedKeys) {
                KeyDescriptor descriptor = pair.Value;
                this._session.EnqueueInput(tab => CdpInput.DispatchKeyEventAsync(tab, "keyUp", descriptor, modifiers, null, false));
            }

            this._pressedKeys.Clear();
            this._heldKeys.Clear();
            this._keyRepeatStart.Clear();
            this._keyRepeatLast.Clear();

            GameService.Input.Keyboard.UnsetTextInputListner(this.OnTextInput);
            if (ReferenceEquals(GameService.Input.Keyboard.FocusedControl, this)) {
                GameService.Input.Keyboard.FocusedControl = null;
            }
        }

        /// <summary>
        /// Called on the keyboard hook thread. Only enqueue lightweight data here; all browser
        /// interaction happens later on the session command worker.
        /// </summary>
        private void OnTextInput(string input) {
            if (!this._keyboardCaptured || string.IsNullOrEmpty(input)) return;

            char[] buffer = null;
            int count = 0;

            for (int i = 0; i < input.Length; i++) {
                char c = input[i];
                if (c >= 0x20 && c != 0x7f) {
                    if (buffer == null) buffer = new char[input.Length];
                    buffer[count++] = c;
                }
            }

            if (count == 0) return;

            this._pendingTexts.Enqueue(new PendingText(new string(buffer, 0, count), Environment.TickCount));

            while (this._pendingTexts.Count > 32 && this._pendingTexts.TryDequeue(out _)) {
                // Never let a stuck queue grow without bound.
            }
        }

        private void OnGlobalKeyPressed(object sender, KeyboardEventArgs e) {
            if (!this._keyboardCaptured) return;

            Keys key = e.Key;
            KeyDescriptor descriptor = KeyMap.Describe(key);
            if (descriptor == null) return;

            if (descriptor.IsModifier) {
                this._heldKeys.Add(key);
            }

            int modifiers = KeyMap.GetModifierMask(this._heldKeys);
            bool ctrl  = (modifiers & 2) != 0;
            bool alt   = (modifiers & 1) != 0;
            bool shift = (modifiers & 8) != 0;

            // Browser-level shortcuts (not forwarded to the page).
            if (ctrl && !alt) {
                switch (key) {
                    case Keys.L:
                        this.FocusAddressBarRequested?.Invoke(this, EventArgs.Empty);
                        return;
                    case Keys.T:
                        if (shift) {
                            this.ReopenClosedTabRequested?.Invoke(this, EventArgs.Empty);
                        } else {
                            this.NewTabRequested?.Invoke(this, EventArgs.Empty);
                        }
                        return;
                    case Keys.W:
                        if (shift) {
                            this.CloseWindowRequested?.Invoke(this, EventArgs.Empty);
                        } else {
                            this.CloseTabRequested?.Invoke(this, EventArgs.Empty);
                        }
                        return;
                    case Keys.Tab:
                        this.SwitchTabRequested?.Invoke(this, new ValueEventArgs<int>(shift ? -1 : 1));
                        return;
                    case Keys.R:
                        this.ReloadRequested?.Invoke(this, EventArgs.Empty);
                        return;
                    case Keys.F:
                        this.FindRequested?.Invoke(this, EventArgs.Empty);
                        return;
                    case Keys.OemPlus:
                    case Keys.Add:
                        this.ZoomRequested?.Invoke(this, new ValueEventArgs<int>(1));
                        return;
                    case Keys.OemMinus:
                    case Keys.Subtract:
                        this.ZoomRequested?.Invoke(this, new ValueEventArgs<int>(-1));
                        return;
                    case Keys.D0:
                    case Keys.NumPad0:
                        this.ZoomRequested?.Invoke(this, new ValueEventArgs<int>(0));
                        return;
                }
            }

            if (alt && !ctrl) {
                if (key == Keys.Left) {
                    this.BackRequested?.Invoke(this, EventArgs.Empty);
                    return;
                }

                if (key == Keys.Right) {
                    this.ForwardRequested?.Invoke(this, EventArgs.Empty);
                    return;
                }
            }

            if (key == Keys.F5) {
                this.ReloadRequested?.Invoke(this, EventArgs.Empty);
                return;
            }

            if (key == Keys.F6) {
                this.FocusAddressBarRequested?.Invoke(this, EventArgs.Empty);
                return;
            }

            string text = null;

            if (descriptor.IsPrintable && !ctrl && !alt) {
                if (this._pendingTexts.TryDequeue(out PendingText pending)) {
                    text = pending.Text;
                    if (text.Length == 1) {
                        // Use the shifted/typed character as DOM key (e.g. "A" or "!") while keeping the physical code.
                        descriptor = descriptor.WithDomKey(text);
                    }
                }
            } else if (!ctrl && !alt) {
                text = descriptor.DefaultText;
            }

            this._pressedKeys[key] = descriptor;

            if (descriptor.IsRepeatable) {
                int now = Environment.TickCount;
                this._keyRepeatStart[key] = now;
                this._keyRepeatLast[key]  = now;
            }

            KeyDescriptor keyDownDescriptor = descriptor;
            string keyDownText = text;
            int keyDownModifiers = modifiers;

            this._session.EnqueueInput(tab => CdpInput.DispatchKeyEventAsync(tab, "keyDown", keyDownDescriptor, keyDownModifiers, keyDownText, false));
        }

        private void OnGlobalKeyReleased(object sender, KeyboardEventArgs e) {
            if (!this._keyboardCaptured) return;

            Keys key = e.Key;
            this._heldKeys.Remove(key);

            if (this._pressedKeys.TryGetValue(key, out KeyDescriptor descriptor)) {
                this._pressedKeys.Remove(key);
                int modifiers = KeyMap.GetModifierMask(this._heldKeys);
                this._session.EnqueueInput(tab => CdpInput.DispatchKeyEventAsync(tab, "keyUp", descriptor, modifiers, null, false));
            }

            this._keyRepeatStart.Remove(key);
            this._keyRepeatLast.Remove(key);
        }

        private void DrainPendingTexts() {
            while (this._pendingTexts.TryDequeue(out _)) {
                // discard
            }
        }

        #endregion

        #region Mouse Input

        private bool IsBrowserClickTarget(Point position) {
            if (!this.Visible || !this.AbsoluteBounds.Contains(position)) return false;

            Control active = GameService.Input.Mouse.ActiveControl;
            return active == null || ReferenceEquals(active, this);
        }

        private void OnGlobalLeftMouseButtonPressed(object sender, MouseEventArgs e) {
            if (!this.Visible) return;

            Point position = GameService.Input.Mouse.Position;

            if (!this.IsBrowserClickTarget(position)) {
                if (this._keyboardCaptured) {
                    this.ReleaseKeyboardCapture();
                }
                return;
            }

            this.CaptureKeyboard();
            this._leftDown = true;
            this._leftClickCount = this.NextClickCount("left", position);

            if (!this.TryGetViewportPoint(position, out float x, out float y, clamp: false)) return;

            int buttons = (this._leftDown ? 1 : 0) | (this._rightDown ? 2 : 0);
            int modifiers = KeyMap.GetModifierMask(GameService.Input.Keyboard.KeysDown);
            int clickCount = this._leftClickCount;

            this._session.EnqueueInput(tab => CdpInput.MouseDownAsync(tab, x, y, "left", buttons, clickCount, modifiers));
        }

        private void OnGlobalLeftMouseButtonReleased(object sender, MouseEventArgs e) {
            if (!this._leftDown) return;
            this._leftDown = false;

            Point position = GameService.Input.Mouse.Position;
            if (!this.TryGetViewportPoint(position, out float x, out float y, clamp: true)) return;

            int buttons = (this._leftDown ? 1 : 0) | (this._rightDown ? 2 : 0);
            int modifiers = KeyMap.GetModifierMask(GameService.Input.Keyboard.KeysDown);
            int clickCount = this._leftClickCount;

            this._session.EnqueueInput(tab => CdpInput.MouseUpAsync(tab, x, y, "left", buttons, clickCount, modifiers));
        }

        private void OnGlobalRightMouseButtonPressed(object sender, MouseEventArgs e) {
            if (!this.Visible) return;

            Point position = GameService.Input.Mouse.Position;
            if (!this.IsBrowserClickTarget(position)) return;

            this.CaptureKeyboard();
            this._rightDown = true;
            this._rightClickCount = this.NextClickCount("right", position);

            if (!this.TryGetViewportPoint(position, out float x, out float y, clamp: false)) return;

            int buttons = (this._leftDown ? 1 : 0) | (this._rightDown ? 2 : 0);
            int modifiers = KeyMap.GetModifierMask(GameService.Input.Keyboard.KeysDown);
            int clickCount = this._rightClickCount;

            this._session.EnqueueInput(tab => CdpInput.MouseDownAsync(tab, x, y, "right", buttons, clickCount, modifiers));
        }

        private void OnGlobalRightMouseButtonReleased(object sender, MouseEventArgs e) {
            if (!this._rightDown) return;
            this._rightDown = false;

            Point position = GameService.Input.Mouse.Position;
            if (!this.TryGetViewportPoint(position, out float x, out float y, clamp: true)) return;

            int buttons = (this._leftDown ? 1 : 0) | (this._rightDown ? 2 : 0);
            int modifiers = KeyMap.GetModifierMask(GameService.Input.Keyboard.KeysDown);
            int clickCount = this._rightClickCount;

            this._session.EnqueueInput(tab => CdpInput.MouseUpAsync(tab, x, y, "right", buttons, clickCount, modifiers));
        }

        private void OnGlobalMouseMoved(object sender, MouseEventArgs e) {
            if (!this.Visible) return;

            Point position = GameService.Input.Mouse.Position;
            bool isActive = ReferenceEquals(GameService.Input.Mouse.ActiveControl, this);
            bool dragging = this._leftDown || this._rightDown;

            if (!isActive && !dragging) return;

            bool inside = this.AbsoluteBounds.Contains(position);
            if (!inside && !dragging) return;

            if (!this.TryGetViewportPoint(position, out float x, out float y, clamp: !inside)) return;

            string button = this._leftDown ? "left" : this._rightDown ? "right" : "none";
            int buttons = (this._leftDown ? 1 : 0) | (this._rightDown ? 2 : 0);
            int modifiers = KeyMap.GetModifierMask(GameService.Input.Keyboard.KeysDown);

            this._session.EnqueueInput(tab => CdpInput.MouseMoveAsync(tab, x, y, button, buttons, modifiers));
        }

        private void OnGlobalMouseWheelScrolled(object sender, MouseEventArgs e) {
            if (!this.Visible) return;

            Point position = GameService.Input.Mouse.Position;
            if (!this.IsBrowserClickTarget(position)) return;

            if (!this.TryGetViewportPoint(position, out float x, out float y, clamp: false)) return;

            int wheelDelta = GameService.Input.Mouse.State.ScrollWheelValue;
            if (wheelDelta == 0) wheelDelta = 120;

            // Windows wheel delta is positive when scrolling up; CDP deltaY is positive when scrolling down.
            float deltaY = -wheelDelta;
            int modifiers = KeyMap.GetModifierMask(GameService.Input.Keyboard.KeysDown);

            this._session.EnqueueInput(tab => CdpInput.MouseWheelAsync(tab, x, y, 0, deltaY, modifiers));
        }

        private int NextClickCount(string button, Point position) {
            int now = Environment.TickCount;
            int doubleClickTime = System.Windows.Forms.SystemInformation.DoubleClickTime;
            System.Drawing.Size doubleClickSize = System.Windows.Forms.SystemInformation.DoubleClickSize;

            bool sameButton = this._lastClickButton == button;
            bool withinTime = unchecked(now - this._lastClickTimestamp) <= doubleClickTime;
            bool withinDistance = Math.Abs(position.X - this._lastClickPosition.X) <= doubleClickSize.Width / 2
                                  && Math.Abs(position.Y - this._lastClickPosition.Y) <= doubleClickSize.Height / 2;

            int count = sameButton && withinTime && withinDistance ? Math.Min(this._lastClickButton == "left" ? this._leftClickCount : this._rightClickCount, 2) + 1 : 1;

            this._lastClickButton    = button;
            this._lastClickPosition  = position;
            this._lastClickTimestamp = now;

            return count;
        }

        private bool TryGetViewportPoint(Point screenPosition, out float x, out float y, bool clamp) {
            x = 0;
            y = 0;

            Rectangle bounds = this.AbsoluteBounds;
            if (bounds.Width <= 0 || bounds.Height <= 0) return false;

            int viewportWidth  = Math.Max(1, this._session.ViewportWidth);
            int viewportHeight = Math.Max(1, this._session.ViewportHeight);

            float localX = screenPosition.X - bounds.X;
            float localY = screenPosition.Y - bounds.Y;

            x = localX * viewportWidth / bounds.Width;
            y = localY * viewportHeight / bounds.Height;

            if (clamp) {
                x = Math.Max(0f, Math.Min(viewportWidth - 1f, x));
                y = Math.Max(0f, Math.Min(viewportHeight - 1f, y));
            }

            return true;
        }

        #endregion

        #region Update & Rendering

        protected override void OnResized(ResizedEventArgs e) {
            if (this.Width >= 64 && this.Height >= 64) {
                this._session.SetDesiredViewport(this.Width, this.Height);
                this._lastResizeTimestamp = Environment.TickCount;
                this._resizePending = true;
            }

            base.OnResized(e);
        }

        protected override void OnShown(EventArgs e) {
            if (this.Width >= 64 && this.Height >= 64) {
                this._session.SetDesiredViewport(this.Width, this.Height);
            }

            base.OnShown(e);
        }

        protected override void OnHidden(EventArgs e) {
            this.ReleaseKeyboardCapture();
            this._leftDown = false;
            this._rightDown = false;
            base.OnHidden(e);
        }

        public override void DoUpdate(GameTime gameTime) {
            int now = Environment.TickCount;

            if (this._sessionGeneration != this._session.Generation) {
                this._sessionGeneration = this._session.Generation;
                this.DisposeTexture();
                this.ReleaseKeyboardCapture();
                this._leftDown = false;
                this._rightDown = false;
            }

            if (this._session.TryTakeLatestFrame(out FrameBuffer frame)) {
                this.UploadFrame(frame);
                this._session.ReturnFrame(frame);
            }

            if (this._resizePending && unchecked(now - this._lastResizeTimestamp) >= ResizeDebounceMs) {
                this._resizePending = false;
                this._session.ApplyViewportAsync();
            }

            if (this._keyboardCaptured) {
                this.ProcessStaleTextRepeats(now);
                this.ProcessKeyRepeats(now);
            }
        }

        private void ProcessStaleTextRepeats(int now) {
            while (this._pendingTexts.TryPeek(out PendingText pending) && unchecked(now - pending.Timestamp) >= StaleTextThresholdMs) {
                if (!this._pendingTexts.TryDequeue(out pending)) break;

                string text = pending.Text;
                this._session.EnqueueInput(tab => CdpInput.InsertTextAsync(tab, text));
            }
        }

        private void ProcessKeyRepeats(int now) {
            IReadOnlyList<Keys> downKeys = GameService.Input.Keyboard.KeysDown;

            for (int i = 0; i < downKeys.Count; i++) {
                Keys key = downKeys[i];

                if (!this._pressedKeys.TryGetValue(key, out KeyDescriptor descriptor) || !descriptor.IsRepeatable) continue;
                if (!this._keyRepeatStart.TryGetValue(key, out int start)) continue;
                if (unchecked(now - start) < KeyRepeatDelayMs) continue;

                if (!this._keyRepeatLast.TryGetValue(key, out int last)) last = start;
                if (unchecked(now - last) < KeyRepeatIntervalMs) continue;

                this._keyRepeatLast[key] = now;

                int modifiers = KeyMap.GetModifierMask(this._heldKeys);
                string text = descriptor.DefaultText;
                KeyDescriptor repeatDescriptor = descriptor;

                this._session.EnqueueInput(tab => CdpInput.DispatchKeyEventAsync(tab, "keyDown", repeatDescriptor, modifiers, text, true));
            }
        }

        private void UploadFrame(FrameBuffer frame) {
            if (frame == null) return;

            try {
                using (var ctx = GameService.Graphics.LendGraphicsDeviceContext()) {
                    if (this._texture == null || this._texture.Width != frame.Width || this._texture.Height != frame.Height) {
                        this._texture?.Dispose();
                        this._texture = new Texture2D(ctx.GraphicsDevice, frame.Width, frame.Height, false, SurfaceFormat.Bgr32);
                    }

                    this._texture.SetData(frame.Pixels);
                }
            } catch (Exception ex) {
                Logger.Debug(ex, "Failed to upload a browser frame to a texture.");
            }
        }

        private void DisposeTexture() {
            this._texture?.Dispose();
            this._texture = null;
        }

        protected override void Paint(SpriteBatch spriteBatch, Rectangle bounds) {
            spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, bounds, Color.FromNonPremultiplied(14, 16, 20, 255));

            if (this._texture != null) {
                spriteBatch.DrawOnCtrl(this, this._texture, bounds);
            } else {
                string message = this.GetPlaceholderMessage();
                Rectangle textBounds = new Rectangle(40, 30, Math.Max(1, bounds.Width - 80), Math.Max(1, bounds.Height - 60));

                spriteBatch.DrawStringOnCtrl(this,
                                             message,
                                             Content.DefaultFont16,
                                             textBounds,
                                             Color.FromNonPremultiplied(226, 230, 238, 255),
                                             wrap: true,
                                             stroke: true,
                                             strokeDistance: 1,
                                             horizontalAlignment: HorizontalAlignment.Center,
                                             verticalAlignment: VerticalAlignment.Middle);
            }

            if (this._keyboardCaptured) {
                Color focusColor = Color.FromNonPremultiplied(86, 180, 255, 220);
                int w = bounds.Width;
                int h = bounds.Height;

                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(0, 0, w, 2), focusColor);
                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(0, h - 2, w, 2), focusColor);
                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(0, 2, 2, h - 4), focusColor);
                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel, new Rectangle(w - 2, 2, 2, h - 4), focusColor);
            }
        }

        private string GetPlaceholderMessage() {
            switch (this._session.Status) {
                case BrowserSessionStatus.Starting:
                    return "Starting browser...";
                case BrowserSessionStatus.Stopping:
                    return "Closing browser...";
                case BrowserSessionStatus.Failed:
                    return "Magitech Browser unavailable\n\n"
                           + this._session.ErrorMessage
                           + "\n\nClick Reload to try again, or set the browser executable path in the module settings.";
                case BrowserSessionStatus.Running:
                    return "Loading page...";
                default:
                    return "Click the globe icon or press the toggle hotkey to open Magitech Browser.";
            }
        }

        #endregion

        protected override void DisposeControl() {
            GameService.Input.Mouse.MouseMoved             -= this.OnGlobalMouseMoved;
            GameService.Input.Mouse.LeftMouseButtonPressed -= this.OnGlobalLeftMouseButtonPressed;
            GameService.Input.Mouse.LeftMouseButtonReleased -= this.OnGlobalLeftMouseButtonReleased;
            GameService.Input.Mouse.RightMouseButtonPressed -= this.OnGlobalRightMouseButtonPressed;
            GameService.Input.Mouse.RightMouseButtonReleased -= this.OnGlobalRightMouseButtonReleased;
            GameService.Input.Mouse.MouseWheelScrolled     -= this.OnGlobalMouseWheelScrolled;
            GameService.Input.Keyboard.KeyPressed          -= this.OnGlobalKeyPressed;
            GameService.Input.Keyboard.KeyReleased         -= this.OnGlobalKeyReleased;

            this.ReleaseKeyboardCapture();
            this.DisposeTexture();

            base.DisposeControl();
        }

    }

}
