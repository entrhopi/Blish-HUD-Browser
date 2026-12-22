using System;
using Blish_HUD;
using Blish_HUD.Controls;
using Blish_HUD.Graphics.UI;
using Blish_HUD.Settings;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Browser {

    /// <summary>
    /// Sidebar tab view with the module's settings laid out in aligned label/control columns.
    /// </summary>
    public sealed class SettingsTabView : View {

        private readonly BrowserSettings _settings;
        private SettingsFormPanel _panel;

        public SettingsTabView(BrowserSettings settings) {
            this._settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        protected override void Build(Container buildPanel) {
            int topInset = (buildPanel as BrowserWindow)?.ContentTopInset ?? 0;
            Point contentSize = buildPanel.ContentRegion.Size;

            this._panel = new SettingsFormPanel(this._settings) {
                Parent           = buildPanel,
                Location         = new Point(0, topInset),
                Size             = new Point(Math.Max(1, contentSize.X), Math.Max(1, contentSize.Y - topInset)),
                WidthSizingMode  = SizingMode.Fill,
                HeightSizingMode = SizingMode.Fill
            };
        }

        protected override void Unload() {
            this._panel?.Dispose();
            this._panel = null;
        }

        private sealed class SettingsFormPanel : Panel {

            private const int PadX             = 24;
            private const int PadTop           = 14;
            private const int PadBottom        = 20;
            private const int LabelColumnWidth = 230;
            private const int ColumnGap        = 18;
            private const int RowHeight        = 27;
            private const int RowSpacing       = 7;
            private const int HintGap          = 2;
            private const int HintHeight       = 16;
            private const int SectionHeight    = 26;
            private const int SectionGap       = 4;
            private const int SectionSpacing   = 14;
            private const int TextBoxHeight    = 27;
            private const int TrackBarHeight   = 20;
            private const int KeybindHeight    = 20;
            private const int ValueLabelWidth  = 56;
            private const int KeybindHintWidth = 150;
            private const int CheckboxHintX    = 84;
            private const int ResetButtonWidth = 160;
            private const int ResetButtonHeight = 26;
            private const int ResetTopSpacing  = 10;

            private static readonly Color PanelColor   = Color.FromNonPremultiplied(17, 19, 25, 238);
            private static readonly Color LabelColor   = Color.FromNonPremultiplied(244, 242, 234, 255);
            private static readonly Color HintColor    = Color.FromNonPremultiplied(186, 192, 204, 255);
            private static readonly Color AccentColor  = Color.FromNonPremultiplied(255, 221, 160, 255);
            private static readonly Color SectionColor = Color.FromNonPremultiplied(255, 225, 172, 255);
            private static readonly Color LineColor    = Color.FromNonPremultiplied(255, 255, 255, 32);
            private static readonly Color SectionLine  = Color.FromNonPremultiplied(255, 198, 112, 210);

            private readonly BrowserSettings _settings;

            private readonly SettingsSectionHeader _generalHeader;
            private readonly SettingsSectionHeader _browserHeader;
            private readonly SettingsSectionHeader _performanceHeader;

            private readonly Label _startPageLabel;
            private readonly Label _searchUrlLabel;
            private readonly Label _executableLabel;
            private readonly Label _keybindLabel;
            private readonly Label _qualityLabel;
            private readonly Label _frameRateLabel;
            private readonly Label _keepRunningLabel;

            private readonly TextBox _startPageBox;
            private readonly TextBox _searchUrlBox;
            private readonly TextBox _executableBox;
            private readonly KeybindingAssigner _keybindAssigner;
            private readonly TrackBar _qualityTrackBar;
            private readonly TrackBar _frameRateTrackBar;
            private readonly Checkbox _keepRunningCheckbox;
            private readonly StandardButton _resetButton;

            private readonly Label _searchUrlHint;
            private readonly Label _executableHint;
            private readonly Label _keybindHint;
            private readonly Label _keepRunningHint;
            private readonly Label _qualityValueLabel;
            private readonly Label _frameRateValueLabel;

            private Point _lastLayoutSize;

            public SettingsFormPanel(BrowserSettings settings) {
                this._settings = settings ?? throw new ArgumentNullException(nameof(settings));

                this.Title           = "Browser Settings";
                this.ShowBorder      = true;
                this.ClipsBounds     = true;
                this.BackgroundColor = PanelColor;

                this._generalHeader     = new SettingsSectionHeader("General", SectionColor, SectionLine, LineColor) { Parent = this };
                this._browserHeader     = new SettingsSectionHeader("Browser", SectionColor, SectionLine, LineColor) { Parent = this };
                this._performanceHeader = new SettingsSectionHeader("Performance", SectionColor, SectionLine, LineColor) { Parent = this };

                // General
                this._startPageLabel = this.CreateLabel("Start page", settings.StartPage.Description);
                this._startPageBox = this.CreateTextBox(settings.StartPage.Value,
                                                        BrowserSettings.DefaultStartPage,
                                                        settings.StartPage.Description);
                this._startPageBox.InputFocusChanged += (sender, args) => {
                    if (!args.Value) this.SetStringSetting(settings.StartPage, this._startPageBox.Text);
                };

                this._searchUrlLabel = this.CreateLabel("Search URL", settings.SearchUrl.Description);
                this._searchUrlBox = this.CreateTextBox(settings.SearchUrl.Value,
                                                        BrowserSettings.DefaultSearchUrl,
                                                        settings.SearchUrl.Description);
                this._searchUrlBox.InputFocusChanged += (sender, args) => {
                    if (!args.Value) this.SetStringSetting(settings.SearchUrl, this._searchUrlBox.Text);
                };
                this._searchUrlHint = this.CreateHint("Use {0} where the search query should be inserted.");

                // Browser
                this._executableLabel = this.CreateLabel("Browser executable path", settings.BrowserExecutablePath.Description);
                this._executableBox = this.CreateTextBox(settings.BrowserExecutablePath.Value,
                                                         "Auto-detect browser",
                                                         settings.BrowserExecutablePath.Description);
                this._executableBox.InputFocusChanged += (sender, args) => {
                    if (!args.Value) this.SetStringSetting(settings.BrowserExecutablePath, this._executableBox.Text);
                };
                this._executableHint = this.CreateHint("Leave empty to auto-detect Edge, Chrome, Brave or Chromium.");

                this._keybindLabel = this.CreateLabel("Toggle window keybind", settings.ToggleWindowKeybind.Description);
                this._keybindAssigner = new KeybindingAssigner(settings.ToggleWindowKeybind.Value) {
                    Parent           = this,
                    NameWidth        = 0,
                    KeyBindingName   = string.Empty,
                    BasicTooltipText = settings.ToggleWindowKeybind.Description
                };
                this._keybindAssigner.BindingChanged += (sender, args) => {
                    settings.ToggleWindowKeybind.Value = this._keybindAssigner.KeyBinding;
                    GameService.Settings.Save();
                };
                this._keybindHint = this.CreateHint("Double-click to rebind");

                // Performance
                this._qualityLabel = this.CreateLabel("JPEG frame quality", settings.FrameQuality.Description);
                this._qualityTrackBar = new TrackBar {
                    Parent           = this,
                    MinValue         = 30,
                    MaxValue         = 95,
                    SmallStep        = false,
                    Value            = settings.FrameQuality.Value,
                    BasicTooltipText = settings.FrameQuality.Description
                };
                this._qualityTrackBar.ValueChanged += (sender, args) => {
                    int value = (int)Math.Round(args.Value);
                    if (settings.FrameQuality.Value != value) {
                        settings.FrameQuality.Value = value;
                    }

                    this.UpdateValueLabels();
                };
                this._qualityValueLabel = this.CreateValueLabel();

                this._frameRateLabel = this.CreateLabel("Max frame rate", settings.MaxFrameRate.Description);
                this._frameRateTrackBar = new TrackBar {
                    Parent           = this,
                    MinValue         = 5,
                    MaxValue         = 60,
                    SmallStep        = false,
                    Value            = settings.MaxFrameRate.Value,
                    BasicTooltipText = settings.MaxFrameRate.Description
                };
                this._frameRateTrackBar.ValueChanged += (sender, args) => {
                    int value = (int)Math.Round(args.Value);
                    if (settings.MaxFrameRate.Value != value) {
                        settings.MaxFrameRate.Value = value;
                    }

                    this.UpdateValueLabels();
                };
                this._frameRateValueLabel = this.CreateValueLabel();

                this._keepRunningLabel = this.CreateLabel("Keep browser running", settings.KeepBrowserRunning.Description);
                this._keepRunningCheckbox = new Checkbox {
                    Parent           = this,
                    Text             = "Enabled",
                    Checked          = settings.KeepBrowserRunning.Value,
                    BasicTooltipText = settings.KeepBrowserRunning.Description
                };
                this._keepRunningCheckbox.CheckedChanged += (sender, args) => {
                    if (settings.KeepBrowserRunning.Value != args.Checked) {
                        settings.KeepBrowserRunning.Value = args.Checked;
                    }
                };
                this._keepRunningHint = this.CreateHint("Stay loaded while the window is hidden.");

                this._resetButton = new StandardButton {
                    Parent           = this,
                    Text             = "Reset to Defaults",
                    Size             = new Point(ResetButtonWidth, ResetButtonHeight),
                    BasicTooltipText = "Restore the settings on this tab to their default values. Favorites are kept."
                };
                this._resetButton.Click += (sender, args) => this.ResetSettingsToDefaults();

                this.UpdateValueLabels();
            }

            private void ResetSettingsToDefaults() {
                this._settings.ResetToDefaults();

                this._startPageBox.Text        = this._settings.StartPage.Value;
                this._searchUrlBox.Text        = this._settings.SearchUrl.Value;
                this._executableBox.Text       = this._settings.BrowserExecutablePath.Value;
                this._keybindAssigner.KeyBinding = this._settings.ToggleWindowKeybind.Value;
                this._keybindAssigner.Invalidate();
                this._qualityTrackBar.Value    = this._settings.FrameQuality.Value;
                this._frameRateTrackBar.Value  = this._settings.MaxFrameRate.Value;
                this._keepRunningCheckbox.Checked = this._settings.KeepBrowserRunning.Value;

                this.UpdateValueLabels();
            }

            private Label CreateLabel(string text, string tooltip) {
                return new Label {
                    Parent           = this,
                    Text             = text,
                    Font             = Content.DefaultFont14,
                    TextColor        = LabelColor,
                    VerticalAlignment = VerticalAlignment.Middle,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    BasicTooltipText = tooltip
                };
            }

            private Label CreateHint(string text) {
                return new Label {
                    Parent           = this,
                    Text             = text,
                    Font             = Content.DefaultFont12,
                    TextColor        = HintColor,
                    VerticalAlignment = VerticalAlignment.Middle,
                    HorizontalAlignment = HorizontalAlignment.Left
                };
            }

            private Label CreateValueLabel() {
                return new Label {
                    Parent           = this,
                    Font             = Content.DefaultFont14,
                    TextColor        = AccentColor,
                    VerticalAlignment = VerticalAlignment.Middle,
                    HorizontalAlignment = HorizontalAlignment.Left
                };
            }

            private TextBox CreateTextBox(string value, string placeholder, string tooltip) {
                return new TextBox {
                    Parent           = this,
                    Text             = value ?? string.Empty,
                    PlaceholderText  = placeholder,
                    MaxLength        = 4096,
                    BasicTooltipText = tooltip
                };
            }

            private void SetStringSetting(SettingEntry<string> entry, string value) {
                string normalized = value?.Trim() ?? string.Empty;
                if (!string.Equals(entry.Value ?? string.Empty, normalized, StringComparison.Ordinal)) {
                    entry.Value = normalized;
                }
            }

            private void UpdateValueLabels() {
                this._qualityValueLabel.Text   = this._settings.FrameQuality.Value.ToString();
                this._frameRateValueLabel.Text = this._settings.MaxFrameRate.Value + " fps";
            }

            public override void UpdateContainer(GameTime gameTime) {
                Point size = this.ContentRegion.Size;
                if (size == this._lastLayoutSize) return;

                this._lastLayoutSize = size;
                this.LayoutChildren();
            }

            private void LayoutChildren() {
                int innerWidth  = Math.Max(1, this.ContentRegion.Width);
                int innerHeight = Math.Max(1, this.ContentRegion.Height);

                int labelX        = PadX;
                int controlX      = PadX + LabelColumnWidth + ColumnGap;
                int available     = Math.Max(140, innerWidth - controlX - PadX);
                int textBoxWidth  = Math.Min(500, available);
                int trackBarWidth = Math.Min(320, Math.Max(120, available - ValueLabelWidth - 12));
                int keybindWidth  = Math.Min(210, Math.Max(120, available - KeybindHintWidth - 12));

                int y = PadTop;

                // General
                this.PlaceSection(this._generalHeader, labelX, y, innerWidth);
                y += SectionHeight + SectionGap;

                this.PlaceRow(this._startPageLabel, this._startPageBox, labelX, controlX, y, LabelColumnWidth, textBoxWidth, TextBoxHeight);
                y += RowHeight + RowSpacing;

                this.PlaceRow(this._searchUrlLabel, this._searchUrlBox, labelX, controlX, y, LabelColumnWidth, textBoxWidth, TextBoxHeight);
                this.PlaceHint(this._searchUrlHint, controlX, y + RowHeight + HintGap, textBoxWidth);
                y += RowHeight + HintGap + HintHeight + RowSpacing + SectionSpacing;

                // Browser
                this.PlaceSection(this._browserHeader, labelX, y, innerWidth);
                y += SectionHeight + SectionGap;

                this.PlaceRow(this._executableLabel, this._executableBox, labelX, controlX, y, LabelColumnWidth, textBoxWidth, TextBoxHeight);
                this.PlaceHint(this._executableHint, controlX, y + RowHeight + HintGap, textBoxWidth);
                y += RowHeight + HintGap + HintHeight + RowSpacing;

                this.PlaceLabel(this._keybindLabel, labelX, y, LabelColumnWidth, RowHeight);
                this._keybindAssigner.Location = new Point(controlX, y + (RowHeight - KeybindHeight) / 2);
                this._keybindAssigner.Size     = new Point(keybindWidth, KeybindHeight);
                this._keybindHint.Location     = new Point(controlX + keybindWidth + 12, y);
                this._keybindHint.Size         = new Point(Math.Max(1, innerWidth - PadX - (controlX + keybindWidth + 12)), RowHeight);
                y += RowHeight + RowSpacing + SectionSpacing;

                // Performance
                this.PlaceSection(this._performanceHeader, labelX, y, innerWidth);
                y += SectionHeight + SectionGap;

                this.PlaceTrackBarRow(this._qualityLabel, this._qualityTrackBar, this._qualityValueLabel,
                                      labelX, controlX, y, trackBarWidth);
                y += RowHeight + RowSpacing;

                this.PlaceTrackBarRow(this._frameRateLabel, this._frameRateTrackBar, this._frameRateValueLabel,
                                      labelX, controlX, y, trackBarWidth);
                y += RowHeight + RowSpacing;

                this.PlaceLabel(this._keepRunningLabel, labelX, y, LabelColumnWidth, RowHeight);
                this._keepRunningCheckbox.Location = new Point(controlX, y + (RowHeight - 16) / 2);
                this._keepRunningHint.Location     = new Point(controlX + CheckboxHintX, y);
                this._keepRunningHint.Size         = new Point(Math.Max(1, innerWidth - PadX - (controlX + CheckboxHintX)), RowHeight);
                y += RowHeight + RowSpacing;

                this._resetButton.Location = new Point(controlX, y + ResetTopSpacing);
                this._resetButton.Size     = new Point(ResetButtonWidth, ResetButtonHeight);
                y += ResetTopSpacing + ResetButtonHeight;

                int contentHeight = y + PadBottom;
                bool needScroll   = contentHeight > innerHeight;

                if (this.CanScroll != needScroll) {
                    this.CanScroll = needScroll;
                    if (!needScroll) {
                        this.VerticalScrollOffset = 0;
                    }
                }
            }

            private void PlaceSection(SettingsSectionHeader header, int x, int y, int innerWidth) {
                header.Location = new Point(x, y);
                header.Size     = new Point(Math.Max(1, innerWidth - PadX * 2), SectionHeight);
            }

            private void PlaceLabel(Label label, int x, int y, int width, int height) {
                label.Location = new Point(x, y);
                label.Size     = new Point(width, height);
            }

            private void PlaceRow(Label label, Control control, int labelX, int controlX, int y,
                                  int labelWidth, int controlWidth, int controlHeight) {
                this.PlaceLabel(label, labelX, y, labelWidth, RowHeight);
                control.Location = new Point(controlX, y + (RowHeight - controlHeight) / 2);
                control.Size     = new Point(controlWidth, controlHeight);
            }

            private void PlaceHint(Label hint, int x, int y, int width) {
                hint.Location = new Point(x, y);
                hint.Size     = new Point(Math.Max(1, width), HintHeight);
            }

            private void PlaceTrackBarRow(Label label, TrackBar trackBar, Label valueLabel,
                                          int labelX, int controlX, int y, int trackBarWidth) {
                this.PlaceLabel(label, labelX, y, LabelColumnWidth, RowHeight);
                trackBar.Location   = new Point(controlX, y + (RowHeight - TrackBarHeight) / 2);
                trackBar.Size       = new Point(trackBarWidth, TrackBarHeight);
                valueLabel.Location = new Point(controlX + trackBarWidth + 12, y);
                valueLabel.Size     = new Point(ValueLabelWidth, RowHeight);
            }

        }

        private sealed class SettingsSectionHeader : Control {

            private readonly string _title;
            private readonly Color _titleColor;
            private readonly Color _accentColor;
            private readonly Color _lineColor;

            public SettingsSectionHeader(string title, Color titleColor, Color accentColor, Color lineColor) {
                this._title       = title;
                this._titleColor  = titleColor;
                this._accentColor = accentColor;
                this._lineColor   = lineColor;
            }

            protected override void Paint(SpriteBatch spriteBatch, Rectangle bounds) {
                int lineY = bounds.Height - 5;

                spriteBatch.DrawStringOnCtrl(this,
                                             this._title,
                                             Content.DefaultFont16,
                                             new Rectangle(0, 0, bounds.Width, bounds.Height - 6),
                                             this._titleColor,
                                             false,
                                             false,
                                             1,
                                             HorizontalAlignment.Left,
                                             VerticalAlignment.Middle);

                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel,
                                       new Rectangle(0, lineY, bounds.Width, 1),
                                       this._lineColor);

                spriteBatch.DrawOnCtrl(this, ContentService.Textures.Pixel,
                                       new Rectangle(0, lineY - 1, Math.Min(84, bounds.Width), 2),
                                       this._accentColor);
            }

        }

    }

}
