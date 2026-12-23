using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsagePeek
{
    internal sealed class SettingsSelection
    {
        public UsageDisplayMode DisplayMode { get; set; }
        public PetAppearance PetAppearance { get; set; }
        public PetUsageDisplayMode PetUsageDisplayMode { get; set; }
        public int PetScalePercent { get; set; }
        public bool PetAlwaysOnTop { get; set; }
        public bool StartupEnabled { get; set; }
        public UsageThemeMode ThemeMode { get; set; }
    }

    internal sealed class SettingsForm : DpiAwareForm
    {
        private const int WmNclButtonDown = 0xA1;
        private const int HtCaption = 0x2;
        private const int WsClipChildren = 0x02000000;
#if USAGEPEEK_QA
        private const int WsExComposited = 0x02000000;
#endif

        private const TextFormatFlags LeftTextFlags =
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
            TextFormatFlags.NoPadding;

        private const TextFormatFlags RightTextFlags =
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
            TextFormatFlags.NoPadding;

        private enum UiTextTone
        {
            Text,
            Secondary,
            Muted,
            Accent,
            Success,
            Warning,
            Danger
        }

        private readonly ModernSelectControl themeInput;
        private readonly ModernSelectControl displayModeInput;
        private readonly ModernSelectControl appearanceInput;
        private readonly ModernSelectControl usageModeInput;
        private readonly ModernNumberControl scaleInput;
        private readonly CheckBox petAlwaysOnTopInput;
        private readonly CheckBox startupInput;
        private readonly SettingsCanvasPanel sidebarPanel;
        private readonly Button settingsNavButton;
        private readonly Button diagnosticsNavButton;
        private readonly SettingsCanvasPanel settingsPage;
        private readonly SettingsCardPanel appearanceGroup;
        private readonly SettingsCardPanel petGroup;
        private readonly SettingsCardPanel systemGroup;
        private readonly SettingsCanvasPanel diagnosticsPage;
        private readonly SettingsCardPanel diagnosticsReportCard;
        private readonly TextBox diagnosticsText;
        private readonly Button diagnosticsDetailsButton;
        private readonly Button testConnectionButton;
        private readonly Button refreshDiagnosticsButton;
        private readonly Button copyButton;
        private readonly Func<CancellationToken, Task<DiagnosticsSnapshot>> diagnosticsProvider;

        private string autoSaveStatusText = "●  更改会自动保存";
        private UiTextTone autoSaveStatusTone = UiTextTone.Success;

        private UiTextTone diagnosticsAccentTone = UiTextTone.Accent;
        private string diagnosticsHeadlineText = "准备检查运行状态";
        private UiTextTone diagnosticsHeadlineTone = UiTextTone.Text;
        private string diagnosticsSubtitleText = "打开诊断后读取本机状态。";
        private string diagnosticsStatusText = "等待检测";
        private UiTextTone diagnosticsStatusTone = UiTextTone.Muted;
        private string connectionValueText = "等待检测";
        private UiTextTone connectionValueTone = UiTextTone.Muted;
        private string connectionDetailText = "读取后显示检查结果。";
        private string priceValueText = "等待检测";
        private UiTextTone priceValueTone = UiTextTone.Muted;
        private string priceDetailText = "读取后显示检查结果。";
        private string displayValueText = "等待检测";
        private UiTextTone displayValueTone = UiTextTone.Muted;
        private string displayDetailText = "读取后显示检查结果。";

        private bool diagnosticsPageSelected;
        private bool pageInitialized;
        private bool suppressSettingsChanged;
        private bool displayPrepared;
        private bool visualStatePrepared;
        private IntPtr preparedVisualHandle;
        private int preparedVisualDpi;
        private bool preparedVisualDark;
        private Size preparedVisualSize;
        private bool preparedVisualSystemRounded;
        private bool diagnosticsDetailsExpanded;
        private bool systemRoundedCorners;
        private Size lastRoundedSize;
        private bool lastRoundedSystem;
        private DiagnosticsSnapshot lastDiagnosticsSnapshot;
        private string lastDiagnosticsReport;
        private CancellationTokenSource diagnosticsCts;
        private Task activeDiagnosticsTask;
        private int diagnosticsRequestVersion;
        private bool diagnosticsLoading;
        private bool diagnosticsPrefetchInFlight;
        private bool diagnosticsPrefetchFresh;
        private bool diagnosticsPrefetchQueued;
        private bool diagnosticsLastFailed;
        private bool diagnosticsInterrupted;
        private bool connectionTestBusy;
#if USAGEPEEK_QA
        private int visualPrepareCount;
#endif

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(
            IntPtr handle, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool RedrawWindow(
            IntPtr handle, IntPtr updateRect, IntPtr updateRegion, uint flags);

        [DllImport("gdi32.dll")]
        private static extern bool GdiFlush();

        private const uint RdwInvalidate = 0x0001u;
        private const uint RdwErase = 0x0004u;
        private const uint RdwAllChildren = 0x0080u;
        private const uint RdwUpdateNow = 0x0100u;

        public event EventHandler ConnectionTestRequested;
        public event EventHandler SettingsChanged;

        public SettingsForm(
            SettingsSelection initial,
            Func<CancellationToken, Task<DiagnosticsSnapshot>> reportProvider)
        {
            SettingsSelection safe = initial ?? new SettingsSelection
            {
                DisplayMode = UsageDisplayMode.Pet,
                PetAppearance = PetAppearance.WhaleMaid,
                PetUsageDisplayMode = PetUsageDisplayMode.Remaining,
                PetScalePercent = 100,
                PetAlwaysOnTop = false
            };
            diagnosticsProvider = reportProvider;

            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint, true);
            Text = "UsagePeek 设置与诊断";
            ClientSize = new Size(560, 530);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = UiColors.Background;
            ForeColor = UiColors.Text;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            AutoScroll = true;
            UseGlassBackdrop = false;
            AtomicFirstPaint = true;

            sidebarPanel = new SettingsCanvasPanel(PaintSidebarCanvas);
            sidebarPanel.BackColor = UiColors.Sidebar;
            sidebarPanel.Location = new Point(0, 0);
            sidebarPanel.Size = new Size(154, 530);

            BrandMarkControl brandMark = new BrandMarkControl();
            brandMark.Location = new Point(16, 18);
            brandMark.Size = new Size(34, 34);

            settingsNavButton = CreateNavButton("常规设置",
                new Point(12, 74), Color.FromArgb(0, 122, 255), "◐");
            diagnosticsNavButton = CreateNavButton("诊断信息",
                new Point(12, 114), Color.FromArgb(40, 190, 82), "✓");
            settingsNavButton.Click += delegate { ShowPage(false); };
            diagnosticsNavButton.Click += delegate { ShowPage(true); };

            sidebarPanel.Controls.Add(brandMark);
            sidebarPanel.Controls.Add(settingsNavButton);
            sidebarPanel.Controls.Add(diagnosticsNavButton);

            GlyphButtonControl closeButton =
                new GlyphButtonControl("×", false);
            closeButton.VisualStyle = GlyphButtonStyle.CircleIcon;
            closeButton.IconKind = "close";
            closeButton.Size = new Size(28, 28);
            closeButton.Location = new Point(518, 16);
            closeButton.Font = new Font("Segoe UI", 12.5f, FontStyle.Regular);
            closeButton.ForeColor = UiColors.Muted;
            closeButton.Click += delegate { Dismiss(); };

            settingsPage = new SettingsCanvasPanel(PaintSettingsPageCanvas);
            settingsPage.BackColor = UiColors.Background;
            settingsPage.Location = new Point(170, 46);
            settingsPage.Size = new Size(374, 468);

            // Group 1: Appearance & Display
            appearanceGroup = CreateCard(new Point(0, 26), new Size(374, 96));
            themeInput = CreateComboBox();
            themeInput.Items.AddRange(new object[] { "跟随系统", "浅色模式", "深色模式" });
            themeInput.SelectedIndex = (int)safe.ThemeMode;
            AddGroupedSettingRow(appearanceGroup, 2, "主题",
                "浅色、深色或跟随 Windows", themeInput, false);

            displayModeInput = CreateComboBox();
            displayModeInput.Items.AddRange(new object[]
            {
                "经典面板",
                "桌宠模式"
            });
            displayModeInput.SelectedIndex = safe.DisplayMode ==
                UsageDisplayMode.Pet ? 1 : 0;
            AddGroupedSettingRow(appearanceGroup, 49, "显示模式",
                "桌宠点击后打开用量详情", displayModeInput, true);
            settingsPage.Controls.Add(appearanceGroup);

            // Group 2: Desktop Pet
            petGroup = CreateCard(new Point(0, 152), new Size(374, 188));
            appearanceInput = CreateComboBox();
            appearanceInput.Items.AddRange(new object[]
            {
                "鲸鱼娘趴趴",
                "菲比啾比",
                "ChatGPT 娘",
                "Claude 娘",
                "奶蛙",
                "Clawd"
            });
            appearanceInput.SelectedIndex = Math.Max(0,
                Math.Min(appearanceInput.Items.Count - 1, (int)safe.PetAppearance));
            AddGroupedSettingRow(petGroup, 2, "桌宠外形",
                "六种外形，支持散步、摸头", appearanceInput, false);

            usageModeInput = CreateComboBox();
            usageModeInput.Items.AddRange(new object[]
            {
                "已用百分比",
                "剩余百分比"
            });
            usageModeInput.SelectedIndex = safe.PetUsageDisplayMode ==
                PetUsageDisplayMode.Remaining ? 1 : 0;
            AddGroupedSettingRow(petGroup, 49, "气泡数字",
                "预警按实际已用比例判断", usageModeInput, true);

            scaleInput = new ModernNumberControl();
            scaleInput.Minimum = DisplayModePreference.MinimumPetScalePercent;
            scaleInput.Maximum = DisplayModePreference.MaximumPetScalePercent;
            scaleInput.Increment = 5;
            scaleInput.Value = Math.Max((int)scaleInput.Minimum,
                Math.Min((int)scaleInput.Maximum, safe.PetScalePercent));
            scaleInput.TextAlign = HorizontalAlignment.Center;
            scaleInput.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            scaleInput.BackColor = UiColors.Surface;
            scaleInput.ForeColor = ForeColor;
            AddGroupedSettingRow(petGroup, 96, "桌宠大小",
                "50%–200%，随显示器缩放适配", scaleInput, true);

            petGroup.AddDivider(143);
            petAlwaysOnTopInput = new SwitchCheckBox();
            petAlwaysOnTopInput.AutoSize = false;
            petAlwaysOnTopInput.Location = new Point(14, 150);
            petAlwaysOnTopInput.Size = new Size(346, 30);
            petAlwaysOnTopInput.Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
            petAlwaysOnTopInput.ForeColor = ForeColor;
            petAlwaysOnTopInput.BackColor = UiColors.Surface;
            petAlwaysOnTopInput.Text = "桌宠保持置顶";
            petAlwaysOnTopInput.Checked = safe.PetAlwaysOnTop;
            petAlwaysOnTopInput.UseVisualStyleBackColor = false;
            petGroup.Controls.Add(petAlwaysOnTopInput);
            settingsPage.Controls.Add(petGroup);

            // Group 3: System
            systemGroup = CreateCard(new Point(0, 370), new Size(374, 46));
            startupInput = new SwitchCheckBox();
            startupInput.AutoSize = false;
            startupInput.Location = new Point(14, 8);
            startupInput.Size = new Size(346, 30);
            startupInput.Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Regular);
            startupInput.ForeColor = ForeColor;
            startupInput.BackColor = UiColors.Surface;
            startupInput.Text = "登录 Windows 后自动启动 UsagePeek";
            startupInput.Checked = safe.StartupEnabled;
            startupInput.UseVisualStyleBackColor = false;
            systemGroup.Controls.Add(startupInput);
            settingsPage.Controls.Add(systemGroup);

            // Diagnostics Page: all status and overview cards/text paint atomically in one
            // double-buffered pass so loading states and completed results swap in a single frame.
            diagnosticsPage = new SettingsCanvasPanel(PaintDiagnosticsPageCanvas);
            diagnosticsPage.BackColor = UiColors.Background;
            diagnosticsPage.Location = new Point(170, 46);
            diagnosticsPage.Size = new Size(374, 468);
            diagnosticsPage.AccessibleName = "诊断信息";

            diagnosticsText = new TextBox();
            diagnosticsText.Location = new Point(14, 12);
            diagnosticsText.Size = new Size(346, 150);
            diagnosticsText.Multiline = true;
            diagnosticsText.ReadOnly = true;
            diagnosticsText.ScrollBars = ScrollBars.Vertical;
            diagnosticsText.WordWrap = true;
            diagnosticsText.BorderStyle = BorderStyle.None;
            diagnosticsText.BackColor = UiColors.Surface;
            diagnosticsText.ForeColor = UiColors.Secondary;
            diagnosticsText.Font = new Font("Consolas", 8.4f, FontStyle.Regular);
            diagnosticsText.Text = "打开诊断后读取本机状态。";
            diagnosticsReportCard = CreateCard(new Point(0, 126), new Size(374, 174));
            diagnosticsReportCard.Controls.Add(diagnosticsText);
            diagnosticsReportCard.Visible = false;
            diagnosticsPage.Controls.Add(diagnosticsReportCard);

            diagnosticsDetailsButton = CreateActionButton("查看技术详情  ›", false);
            ((RoundedButton)diagnosticsDetailsButton).ShowBorder = false;
            diagnosticsDetailsButton.Location = new Point(0, 308);
            diagnosticsDetailsButton.Size = new Size(374, 30);
            diagnosticsDetailsButton.TextAlign = ContentAlignment.MiddleLeft;
            diagnosticsDetailsButton.Padding = new Padding(10, 0, 0, 0);
            diagnosticsDetailsButton.BackColor = UiColors.Background;
            diagnosticsDetailsButton.ForeColor = UiColors.Accent;
            diagnosticsDetailsButton.Click += delegate
            {
                ShowDiagnosticsDetails(!diagnosticsDetailsExpanded);
            };
            diagnosticsPage.Controls.Add(diagnosticsDetailsButton);

            testConnectionButton = CreateActionButton("测试连接", true);
            testConnectionButton.Location = new Point(0, 348);
            testConnectionButton.Size = new Size(118, 34);
            testConnectionButton.Click += delegate
            {
                EventHandler handler = ConnectionTestRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            refreshDiagnosticsButton = CreateActionButton("重新检测", false);
            refreshDiagnosticsButton.Location = new Point(126, 348);
            refreshDiagnosticsButton.Size = new Size(118, 34);
            refreshDiagnosticsButton.Click += delegate { RefreshDiagnosticsAsync(); };
            copyButton = CreateActionButton("复制报告", false);
            copyButton.Location = new Point(252, 348);
            copyButton.Size = new Size(122, 34);
            copyButton.Enabled = false;
            copyButton.Click += delegate { CopyDiagnostics(); };
            diagnosticsPage.Controls.Add(testConnectionButton);
            diagnosticsPage.Controls.Add(refreshDiagnosticsButton);
            diagnosticsPage.Controls.Add(copyButton);

            Controls.Add(sidebarPanel);
            Controls.Add(closeButton);
            Controls.Add(settingsPage);
            Controls.Add(diagnosticsPage);

            MouseDown += DragWindow;
            sidebarPanel.MouseDown += DragWindow;
            brandMark.MouseDown += DragWindow;
            settingsPage.MouseDown += DragWindow;
            appearanceGroup.MouseDown += DragWindow;
            petGroup.MouseDown += DragWindow;
            systemGroup.MouseDown += DragWindow;
            diagnosticsPage.MouseDown += DragWindow;
            Resize += delegate { UpdateRoundedRegion(); };
            KeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (args.KeyCode == Keys.Escape)
                {
                    args.SuppressKeyPress = true;
                    Dismiss();
                }
            };
            displayModeInput.SelectedIndexChanged += delegate { RaiseSettingsChanged(); };
            themeInput.SelectedIndexChanged += delegate { RaiseSettingsChanged(); };
            appearanceInput.SelectedIndexChanged += delegate { RaiseSettingsChanged(); };
            usageModeInput.SelectedIndexChanged += delegate { RaiseSettingsChanged(); };
            scaleInput.ValueChanged += delegate { RaiseSettingsChanged(); };
            petAlwaysOnTopInput.CheckedChanged += delegate { RaiseSettingsChanged(); };
            startupInput.CheckedChanged += delegate { RaiseSettingsChanged(); };
            ShowPage(false);
            UpdateRoundedRegion();
            InitializeDpiLayout();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                // Clip child control rectangles so form/panel redraws never erase child controls
                // before they paint (Style flag, keeping ExStyle free of WS_EX_COMPOSITED).
                parameters.Style |= WsClipChildren;
                return parameters;
            }
        }

        public SettingsSelection Selection
        {
            get
            {
                return new SettingsSelection
                {
                    DisplayMode = displayModeInput.SelectedIndex == 1
                        ? UsageDisplayMode.Pet
                        : UsageDisplayMode.Classic,
                    PetAppearance = (PetAppearance)Math.Max(0,
                        appearanceInput.SelectedIndex),
                    PetUsageDisplayMode = usageModeInput.SelectedIndex == 1
                        ? PetUsageDisplayMode.Remaining
                        : PetUsageDisplayMode.Used,
                    PetScalePercent = Decimal.ToInt32(scaleInput.Value),
                    PetAlwaysOnTop = petAlwaysOnTopInput.Checked,
                    StartupEnabled = startupInput.Checked,
                    ThemeMode = (UsageThemeMode)Math.Max(0, themeInput.SelectedIndex)
                };
            }
        }

        private bool AreControlsReady()
        {
            return IsHandleCreated &&
                settingsPage.IsHandleCreated &&
                themeInput.IsHandleCreated &&
                displayModeInput.IsHandleCreated &&
                appearanceInput.IsHandleCreated &&
                usageModeInput.IsHandleCreated &&
                scaleInput.IsHandleCreated &&
                petAlwaysOnTopInput.IsHandleCreated &&
                startupInput.IsHandleCreated;
        }

        public void ShowGeneralSettings()
        {
            ShowPage(false);
        }

        public void SetPetAlwaysOnTopState(bool enabled)
        {
            if (petAlwaysOnTopInput.Checked == enabled) return;
            suppressSettingsChanged = true;
            try
            {
                petAlwaysOnTopInput.Checked = enabled;
                InvalidateDiagnosticsPrefetch();
            }
            finally { suppressSettingsChanged = false; }
        }

#if USAGEPEEK_QA
        internal string DiagnosticsTextForTesting
        {
            get { return diagnosticsText.Text; }
        }

        internal bool DiagnosticsPageVisibleForTesting
        {
            get { return diagnosticsPageSelected; }
        }

        internal bool DiagnosticsDetailsExpandedForTesting
        {
            get { return diagnosticsDetailsExpanded; }
        }

        internal string DiagnosticsOverviewForTesting
        {
            get
            {
                return diagnosticsHeadlineText + "\n" + diagnosticsSubtitleText +
                    "\n" + connectionValueText + "\n" + connectionDetailText +
                    "\n" + priceValueText + "\n" + priceDetailText +
                    "\n" + displayValueText;
            }
        }

        internal void ShowDiagnosticsDetailsForTesting(bool expanded)
        {
            ShowDiagnosticsDetails(expanded);
        }

        internal bool VisibleControlsReadyForTesting
        {
            get { return AreControlsReady(); }
        }

        internal bool UsesCompositedPaintingForTesting
        {
            get { return (CreateParams.ExStyle & WsExComposited) != 0; }
        }

        internal void ShowDiagnosticsForTesting()
        {
            ShowPageCore(true);
        }

        internal Task ShowDiagnosticsForTestingAsync()
        {
            return ShowPageCore(true);
        }

        internal bool CopyDiagnosticsEnabledForTesting
        {
            get { return copyButton.Enabled; }
        }

        internal bool DiagnosticsLoadingForTesting
        {
            get { return diagnosticsLoading; }
        }

        internal string DiagnosticsStatusForTesting
        {
            get { return diagnosticsStatusText; }
        }

        internal Task CurrentDiagnosticsTaskForTesting
        {
            get { return activeDiagnosticsTask ?? Task.FromResult(0); }
        }

        internal int VisualPrepareCountForTesting
        {
            get { return visualPrepareCount; }
        }

        internal void StartDiagnosticsPrefetchForTesting()
        {
            StartDiagnosticsPrefetch();
        }

        internal void SelectDisplayModeForTesting(UsageDisplayMode mode)
        {
            displayModeInput.SelectedIndex = mode == UsageDisplayMode.Pet ? 1 : 0;
        }

        internal void SelectThemeForTesting(UsageThemeMode mode)
        {
            themeInput.SelectedIndex = (int)mode;
        }

        internal void SetPetAlwaysOnTopForTesting(bool enabled)
        {
            petAlwaysOnTopInput.Checked = enabled;
        }

        internal void DismissForTesting()
        {
            Dismiss();
        }
#endif

        public void SetSelection(SettingsSelection value)
        {
            if (value == null) return;

            suppressSettingsChanged = true;
            try
            {
                bool changed = false;
                int nextTheme = (int)value.ThemeMode;
                if (themeInput.SelectedIndex != nextTheme)
                {
                    themeInput.SelectedIndex = nextTheme;
                    changed = true;
                }
                int nextDisplay = value.DisplayMode == UsageDisplayMode.Pet ? 1 : 0;
                if (displayModeInput.SelectedIndex != nextDisplay)
                {
                    displayModeInput.SelectedIndex = nextDisplay;
                    changed = true;
                }
                int nextAppearance = Math.Max(0,
                    Math.Min(appearanceInput.Items.Count - 1, (int)value.PetAppearance));
                if (appearanceInput.SelectedIndex != nextAppearance)
                {
                    appearanceInput.SelectedIndex = nextAppearance;
                    changed = true;
                }
                int nextUsage = value.PetUsageDisplayMode == PetUsageDisplayMode.Remaining ? 1 : 0;
                if (usageModeInput.SelectedIndex != nextUsage)
                {
                    usageModeInput.SelectedIndex = nextUsage;
                    changed = true;
                }
                decimal nextScale = Math.Max((int)scaleInput.Minimum,
                    Math.Min((int)scaleInput.Maximum, value.PetScalePercent));
                if (scaleInput.Value != nextScale)
                {
                    scaleInput.Value = nextScale;
                    changed = true;
                }
                if (petAlwaysOnTopInput.Checked != value.PetAlwaysOnTop)
                {
                    petAlwaysOnTopInput.Checked = value.PetAlwaysOnTop;
                    changed = true;
                }
                if (startupInput.Checked != value.StartupEnabled)
                {
                    startupInput.Checked = value.StartupEnabled;
                    changed = true;
                }
                if (changed)
                {
                    InvalidateDiagnosticsPrefetch();
                }
            }
            finally { suppressSettingsChanged = false; }
        }

        public void SetApplyResult(bool success)
        {
            autoSaveStatusText = success ? "●  已自动保存" : "●  保存失败，已恢复";
            autoSaveStatusTone = success ? UiTextTone.Success : UiTextTone.Danger;
            InvalidateHeaderBand();
        }

        public void PlaceNearCursor()
        {
            PlaceOnScreen(Screen.FromPoint(Cursor.Position), true);
        }

        internal void PlaceOnScreen(Screen screen, bool prepareScreen = true)
        {
            Screen target = screen ?? Screen.FromPoint(Cursor.Position);
            if (prepareScreen)
            {
                PrepareForScreen(target);
            }
            Rectangle area = target.WorkingArea;
            int left = Width >= area.Width ? area.Left : area.Left + (area.Width - Width) / 2;
            int top = Height >= area.Height ? area.Top : area.Top + (area.Height - Height) / 2;
            Point nextLocation = new Point(
                Math.Max(area.Left, Math.Min(left, area.Right - Width)),
                Math.Max(area.Top, Math.Min(top, area.Bottom - Height)));
            if (Location != nextLocation)
            {
                Location = nextLocation;
            }
        }

        public void PrepareForDisplay()
        {
            PrepareForDisplayOnScreen(null);
        }

        internal void PrepareForDisplayOnScreen(Screen screen)
        {
            if (IsDisposed || Disposing || Visible) return;
            if (screen != null)
            {
                PrepareForScreen(screen);
            }
            if (!displayPrepared || !AreControlsReady())
            {
                CreateChildHandles(this);
                displayPrepared = true;
            }
            PrepareVisualState();
        }

        private void PrepareVisualState()
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            IntPtr handle = Handle;
            int dpi = CurrentDpi;
            bool dark = UiTheme.IsDark;
            Size size = Size;
            if (visualStatePrepared &&
                preparedVisualHandle == handle &&
                preparedVisualDpi == dpi &&
                preparedVisualDark == dark &&
                preparedVisualSize == size &&
                preparedVisualSystemRounded == systemRoundedCorners)
            {
                return;
            }
            SuspendLayout();
            try
            {
                UiTheme.ApplyTitleBar(this);
                SyncThemeColors();
                if (scaleInput != null) scaleInput.PerformLayout();
                UpdateRoundedRegion(false);
            }
            finally
            {
                ResumeLayout(false);
            }
            visualStatePrepared = true;
            preparedVisualHandle = handle;
            preparedVisualDpi = dpi;
            preparedVisualDark = dark;
            preparedVisualSize = size;
            preparedVisualSystemRounded = systemRoundedCorners;
#if USAGEPEEK_QA
            visualPrepareCount++;
#endif
        }

        protected override void OnBeforeAtomicShow()
        {
            if (!displayPrepared || !AreControlsReady())
            {
                CreateChildHandles(this);
                displayPrepared = true;
            }
            PrepareVisualState();
        }

        internal void ScheduleDiagnosticsPrefetch()
        {
            if (IsDisposed || Disposing || !Visible || diagnosticsPageSelected ||
                diagnosticsProvider == null || diagnosticsPrefetchQueued ||
                diagnosticsPrefetchInFlight || diagnosticsPrefetchFresh ||
                diagnosticsLoading || connectionTestBusy)
            {
                return;
            }
            if (!IsHandleCreated) return;
            diagnosticsPrefetchQueued = true;
            try
            {
                BeginInvoke(new MethodInvoker(delegate
                {
                    diagnosticsPrefetchQueued = false;
                    StartDiagnosticsPrefetch();
                }));
            }
            catch
            {
                diagnosticsPrefetchQueued = false;
            }
        }

        private void StartDiagnosticsPrefetch()
        {
            if (IsDisposed || Disposing || !Visible || diagnosticsPageSelected ||
                diagnosticsProvider == null || diagnosticsPrefetchInFlight ||
                diagnosticsPrefetchFresh || diagnosticsLoading || connectionTestBusy)
            {
                return;
            }
            StartDiagnosticsRefreshAsync(true, true);
        }

        private void InvalidateDiagnosticsPrefetch()
        {
            diagnosticsPrefetchFresh = false;
            if (diagnosticsPrefetchInFlight)
            {
                CancelDiagnosticsRefresh(false);
            }
        }

        public Task RefreshDiagnosticsAsync()
        {
            diagnosticsPrefetchFresh = false;
            return StartDiagnosticsRefreshAsync(false, false);
        }

        private Task StartDiagnosticsRefreshAsync(bool loadingAlreadyApplied, bool isPrefetch)
        {
            Task task = RunDiagnosticsRefreshAsync(loadingAlreadyApplied, isPrefetch);
            activeDiagnosticsTask = task;
            return task;
        }

        public void RefreshDiagnosticsIfVisible()
        {
            if (IsDisposed || Disposing) return;
            if (Visible && diagnosticsPageSelected)
            {
                RefreshDiagnosticsAsync();
            }
            else
            {
                InvalidateDiagnosticsPrefetch();
            }
        }

        public void SetConnectionTestBusy(bool busy)
        {
            if (IsDisposed || Disposing) return;
            connectionTestBusy = busy;
            diagnosticsPrefetchFresh = false;
            diagnosticsPage.SuspendLayout();
            try
            {
                testConnectionButton.Enabled = !busy;
                testConnectionButton.Text = busy ? "测试中…" : "测试连接";
                if (busy)
                {
                    CancelDiagnosticsRefresh(false);
                    ApplyConnectionTestHeadline();
                }
                else
                {
                    RestoreDiagnosticsAfterConnectionTest();
                }
                SyncDiagnosticsAccessibility();
            }
            finally
            {
                diagnosticsPage.ResumeLayout(false);
            }
            if (ShouldAtomicRedrawDiagnostics())
            {
                FlushControlTree(diagnosticsPage);
            }
            else
            {
                diagnosticsPage.Invalidate();
            }
        }

        private async Task RunDiagnosticsRefreshAsync(bool loadingAlreadyApplied, bool isPrefetch)
        {
            if (IsDisposed || Disposing) return;
            diagnosticsInterrupted = false;
            CancelDiagnosticsRefresh(false);
            int requestVersion = ++diagnosticsRequestVersion;
            CancellationTokenSource cts = new CancellationTokenSource();
            diagnosticsCts = cts;
            CancellationToken token = cts.Token;
            diagnosticsPrefetchInFlight = isPrefetch;
            diagnosticsPrefetchFresh = false;
            diagnosticsLoading = !isPrefetch;
            if (!isPrefetch && !loadingAlreadyApplied)
            {
                CommitDiagnosticsState(delegate { ApplyDiagnosticsLoadingState(); });
            }

            try
            {
                Task<DiagnosticsSnapshot> task = diagnosticsProvider == null
                    ? Task.FromResult<DiagnosticsSnapshot>(null)
                    : diagnosticsProvider(token);
                DiagnosticsSnapshot snapshot = task == null ? null : await task;
                if (IsDisposed || Disposing || requestVersion != diagnosticsRequestVersion || token.IsCancellationRequested)
                {
                    return;
                }
                string report = snapshot == null ? null : snapshot.BuildReport();
                bool silentPrefetch = diagnosticsPrefetchInFlight && !diagnosticsPageSelected;
                diagnosticsPrefetchInFlight = false;
                diagnosticsLoading = false;
                if (silentPrefetch)
                {
                    bool validReport = snapshot != null && !string.IsNullOrWhiteSpace(report);
                    if (validReport)
                    {
                        lastDiagnosticsSnapshot = snapshot;
                        lastDiagnosticsReport = report;
                        diagnosticsLastFailed = false;
                        diagnosticsPrefetchFresh = true;
                    }
                    return;
                }
                CommitDiagnosticsState(delegate { ApplyDiagnosticsResult(snapshot, report); });
            }
            catch (OperationCanceledException)
            {
                if (IsDisposed || Disposing || requestVersion != diagnosticsRequestVersion || token.IsCancellationRequested)
                {
                    return;
                }
                bool silentPrefetch = diagnosticsPrefetchInFlight && !diagnosticsPageSelected;
                diagnosticsPrefetchInFlight = false;
                diagnosticsLoading = false;
                if (silentPrefetch) return;
                CommitDiagnosticsState(delegate { ApplyDiagnosticsFailure(); });
            }
            catch
            {
                if (IsDisposed || Disposing || requestVersion != diagnosticsRequestVersion || token.IsCancellationRequested)
                {
                    return;
                }
                bool silentPrefetch = diagnosticsPrefetchInFlight && !diagnosticsPageSelected;
                diagnosticsPrefetchInFlight = false;
                diagnosticsLoading = false;
                if (silentPrefetch) return;
                CommitDiagnosticsState(delegate { ApplyDiagnosticsFailure(); });
            }
            finally
            {
                if (ReferenceEquals(diagnosticsCts, cts))
                {
                    diagnosticsCts = null;
                    diagnosticsPrefetchInFlight = false;
                }
                try { cts.Dispose(); }
                catch { }
            }
        }

        private void CommitDiagnosticsState(MethodInvoker applyState)
        {
            diagnosticsPage.SuspendLayout();
            try
            {
                applyState();
                SyncDiagnosticsAccessibility();
            }
            finally
            {
                diagnosticsPage.ResumeLayout(false);
            }
            if (ShouldAtomicRedrawDiagnostics())
            {
                FlushControlTree(diagnosticsPage);
            }
            else
            {
                diagnosticsPage.Invalidate();
            }
        }

        private void CancelDiagnosticsRefresh(bool markInterrupted)
        {
            if (markInterrupted && diagnosticsLoading && diagnosticsPageSelected)
            {
                diagnosticsInterrupted = true;
            }
            diagnosticsRequestVersion++;
            diagnosticsLoading = false;
            diagnosticsPrefetchInFlight = false;
            CancellationTokenSource cts = diagnosticsCts;
            diagnosticsCts = null;
            if (cts != null)
            {
                try { cts.Cancel(); }
                catch { }
            }
        }

        private void ApplyDiagnosticsLoadingState()
        {
            diagnosticsStatusText = "正在检测…";
            diagnosticsStatusTone = UiTextTone.Warning;
            if (lastDiagnosticsSnapshot != null && !string.IsNullOrWhiteSpace(lastDiagnosticsReport))
            {
                copyButton.Enabled = true;
                diagnosticsText.Text = lastDiagnosticsReport;
                UpdateDiagnosticsOverview(lastDiagnosticsSnapshot);
                if (connectionTestBusy) ApplyConnectionTestHeadline();
                return;
            }
            copyButton.Enabled = false;
            diagnosticsText.Text = "正在生成诊断报告…";
            ApplyDiagnosticsLoadingOverview();
            if (connectionTestBusy) ApplyConnectionTestHeadline();
        }

        private void ApplyDiagnosticsLoadingOverview()
        {
            diagnosticsAccentTone = UiTextTone.Accent;
            diagnosticsHeadlineText = "正在检查运行状态";
            diagnosticsHeadlineTone = UiTextTone.Text;
            diagnosticsSubtitleText = "正在读取本机组件、校验值与显示环境…";
            connectionValueText = priceValueText = displayValueText = "检测中…";
            connectionValueTone = priceValueTone = displayValueTone = UiTextTone.Muted;
            connectionDetailText = "正在检查本地 Codex 组件和连接状态…";
            priceDetailText = "正在读取价格覆盖与本机统计…";
            displayDetailText = "正在读取屏幕与缩放信息…";
        }

        private void ApplyDiagnosticsIdleOverview()
        {
            diagnosticsAccentTone = UiTextTone.Accent;
            diagnosticsHeadlineText = "准备检查运行状态";
            diagnosticsHeadlineTone = UiTextTone.Text;
            diagnosticsSubtitleText = "打开诊断后读取本机状态。";
            diagnosticsStatusText = "等待检测";
            diagnosticsStatusTone = UiTextTone.Muted;
            connectionValueText = priceValueText = displayValueText = "等待检测";
            connectionValueTone = priceValueTone = displayValueTone = UiTextTone.Muted;
            connectionDetailText = "读取后显示检查结果。";
            priceDetailText = "读取后显示检查结果。";
            displayDetailText = "读取后显示检查结果。";
        }

        private void ApplyConnectionTestHeadline()
        {
            diagnosticsAccentTone = UiTextTone.Accent;
            diagnosticsHeadlineText = "正在测试连接";
            diagnosticsHeadlineTone = UiTextTone.Text;
            diagnosticsSubtitleText = "正在读取 Codex 的最新用量。";
        }

        private void RestoreDiagnosticsAfterConnectionTest()
        {
            if (diagnosticsLoading)
            {
                if (lastDiagnosticsSnapshot != null && !string.IsNullOrWhiteSpace(lastDiagnosticsReport))
                {
                    UpdateDiagnosticsOverview(lastDiagnosticsSnapshot);
                }
                else
                {
                    ApplyDiagnosticsLoadingOverview();
                }
                diagnosticsStatusText = "正在检测…";
                diagnosticsStatusTone = UiTextTone.Warning;
                return;
            }
            if (lastDiagnosticsSnapshot != null)
            {
                UpdateDiagnosticsOverview(lastDiagnosticsSnapshot);
                diagnosticsStatusText = "检查于 " +
                    lastDiagnosticsSnapshot.GeneratedAtUtc.ToLocalTime().ToString("HH:mm:ss");
                diagnosticsStatusTone = UiTextTone.Muted;
                return;
            }
            if (diagnosticsLastFailed)
            {
                UpdateDiagnosticsOverview(null);
                return;
            }
            ApplyDiagnosticsIdleOverview();
        }

        private void ApplyDiagnosticsResult(DiagnosticsSnapshot snapshot, string report)
        {
            bool validReport = snapshot != null && !string.IsNullOrWhiteSpace(report);
            lastDiagnosticsSnapshot = snapshot;
            lastDiagnosticsReport = validReport ? report : null;
            diagnosticsLastFailed = snapshot == null;
            diagnosticsText.Text = validReport ? report : "暂时无法生成诊断信息。";
            copyButton.Enabled = validReport;
            diagnosticsStatusText = snapshot == null
                ? "检测不可用"
                : "检查于 " + snapshot.GeneratedAtUtc.ToLocalTime().ToString("HH:mm:ss");
            diagnosticsStatusTone = snapshot == null ? UiTextTone.Danger : UiTextTone.Muted;
            UpdateDiagnosticsOverview(snapshot);
            if (connectionTestBusy) ApplyConnectionTestHeadline();
        }

        private void ApplyDiagnosticsFailure()
        {
            lastDiagnosticsSnapshot = null;
            lastDiagnosticsReport = null;
            diagnosticsLastFailed = true;
            diagnosticsText.Text = "诊断生成失败，请稍后重新检测。";
            copyButton.Enabled = false;
            diagnosticsStatusText = "检测失败";
            diagnosticsStatusTone = UiTextTone.Danger;
            UpdateDiagnosticsOverview(null);
            if (connectionTestBusy) ApplyConnectionTestHeadline();
        }

        private void SyncDiagnosticsAccessibility()
        {
            diagnosticsPage.AccessibleDescription =
                diagnosticsHeadlineText + "，" + diagnosticsSubtitleText + "，" + diagnosticsStatusText;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            visualStatePrepared = false;
            systemRoundedCorners = UiTheme.TryApplyRoundedCorners(this);
            UpdateRoundedRegion();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // Painted atomically inside OnPaint using OptimizedDoubleBuffer.
        }

        protected override void OnScroll(ScrollEventArgs se)
        {
            base.OnScroll(se);
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (VerticalScroll.Visible || HorizontalScroll.Visible)
            {
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (SolidBrush background = new SolidBrush(UiColors.Background))
            {
                e.Graphics.FillRectangle(background, ClientRectangle);
            }

            Point scroll = AutoScrollPosition;
            GraphicsState state = e.Graphics.Save();
            try
            {
                UiDrawing.BeginLogicalPaint(this, e.Graphics);
                int logicalWidth = UiDrawing.LogicalWidth(this);
                int logicalHeight = UiDrawing.LogicalHeight(this);
                float scale = Math.Max(1f, DpiScaleFactor);
                float dividerX = 154f + scroll.X / scale;
                using (SolidBrush dividerBrush = new SolidBrush(UiColors.Border))
                {
                    e.Graphics.FillRectangle(dividerBrush, dividerX, 0f, 1f, logicalHeight);
                }
                if (!IsGlassBackdropActive)
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    using (GraphicsPath path = UiDrawing.RoundedRectangle(
                        new Rectangle(0, 0, logicalWidth - 1, logicalHeight - 1),
                        systemRoundedCorners ? 8 : 18))
                    using (Pen border = new Pen(UiColors.Border))
                    {
                        e.Graphics.DrawPath(border, path);
                    }
                }
            }
            finally
            {
                e.Graphics.Restore(state);
            }

            string headerText = diagnosticsPageSelected ? "诊断信息" : "常规设置";
            DrawHeaderText(e.Graphics, headerText, 13.5f, FontStyle.Bold,
                UiColors.Text, new Rectangle(172, 16, 160, 28), LeftTextFlags, scroll);
            if (!diagnosticsPageSelected)
            {
                DrawHeaderText(e.Graphics, autoSaveStatusText, 7.5f, FontStyle.Regular,
                    ResolveTone(autoSaveStatusTone), new Rectangle(352, 20, 156, 22), RightTextFlags, scroll);
            }
        }

        private void DrawHeaderText(
            Graphics graphics,
            string text,
            float pointSize,
            FontStyle style,
            Color color,
            Rectangle logicalBounds,
            TextFormatFlags flags,
            Point scrollOffset)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (scrollOffset.IsEmpty)
            {
                UiDrawing.DrawCrispText(this, graphics, text,
                    "Microsoft YaHei UI", pointSize, style, color, logicalBounds, flags);
                return;
            }
            float scale = Math.Max(1f, DpiScaleFactor);
            Rectangle physical = new Rectangle(
                (int)Math.Round(logicalBounds.X * scale, MidpointRounding.AwayFromZero) + scrollOffset.X,
                (int)Math.Round(logicalBounds.Y * scale, MidpointRounding.AwayFromZero) + scrollOffset.Y,
                Math.Max(1, (int)Math.Round(logicalBounds.Width * scale, MidpointRounding.AwayFromZero)),
                Math.Max(1, (int)Math.Round(logicalBounds.Height * scale, MidpointRounding.AwayFromZero)));
            Font font = UiDrawing.CachedCrispFont("Microsoft YaHei UI", pointSize, scale, style);
            TextRenderer.DrawText(graphics, text, font, physical, color, flags | TextFormatFlags.NoPrefix);
        }

        private void PaintSidebarCanvas(Control control, Graphics graphics)
        {
            using (SolidBrush bg = new SolidBrush(UiColors.Sidebar))
            {
                graphics.FillRectangle(bg, control.ClientRectangle);
            }
            UiDrawing.DrawCrispText(control, graphics, "UsagePeek",
                "Microsoft YaHei UI", 10.5f, FontStyle.Bold,
                UiColors.Text, new Rectangle(58, 16, 88, 22), LeftTextFlags);
            UiDrawing.DrawCrispText(control, graphics, "设置与诊断",
                "Microsoft YaHei UI", 7.6f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(58, 37, 88, 16), LeftTextFlags);
        }

        private void PaintSettingsPageCanvas(Control control, Graphics graphics)
        {
            using (SolidBrush bg = new SolidBrush(UiColors.Background))
            {
                graphics.FillRectangle(bg, control.ClientRectangle);
            }
            UiDrawing.DrawCrispText(control, graphics, "外观与显示",
                "Microsoft YaHei UI", 7.6f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(10, 6, 200, 16), LeftTextFlags);
            UiDrawing.DrawCrispText(control, graphics, "桌面宠物",
                "Microsoft YaHei UI", 7.6f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(10, 132, 200, 16), LeftTextFlags);
            UiDrawing.DrawCrispText(control, graphics, "系统",
                "Microsoft YaHei UI", 7.6f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(10, 350, 200, 16), LeftTextFlags);
        }

        private void PaintDiagnosticsPageCanvas(Control control, Graphics graphics)
        {
            using (SolidBrush bg = new SolidBrush(UiColors.Background))
            {
                graphics.FillRectangle(bg, control.ClientRectangle);
            }

            GraphicsState state = graphics.Save();
            try
            {
                UiDrawing.BeginLogicalPaint(control, graphics);
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                DrawSoftCardShape(graphics, new Rectangle(0, 26, 374, 90), 13, ResolveTone(diagnosticsAccentTone));
                if (!diagnosticsDetailsExpanded)
                {
                    DrawSoftCardShape(graphics, new Rectangle(0, 126, 374, 174), 13, Color.Empty);
                    using (SolidBrush divider = new SolidBrush(UiColors.Border))
                    {
                        graphics.FillRectangle(divider, 14, 126 + 58, 346, 1);
                        graphics.FillRectangle(divider, 14, 126 + 116, 346, 1);
                    }
                }
            }
            finally
            {
                graphics.Restore(state);
            }

            UiDrawing.DrawCrispText(control, graphics, "查看连接、价格覆盖和显示环境。",
                "Microsoft YaHei UI", 7.8f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(2, 0, 368, 20), LeftTextFlags);

            // Status card text
            UiDrawing.DrawCrispText(control, graphics, diagnosticsHeadlineText,
                "Microsoft YaHei UI", 11.2f, FontStyle.Bold,
                ResolveTone(diagnosticsHeadlineTone), new Rectangle(18, 36, 340, 28), LeftTextFlags);
            UiDrawing.DrawCrispText(control, graphics, diagnosticsSubtitleText,
                "Microsoft YaHei UI", 8f, FontStyle.Regular,
                UiColors.Secondary, new Rectangle(18, 64, 340, 22), LeftTextFlags);
            UiDrawing.DrawCrispText(control, graphics, diagnosticsStatusText,
                "Microsoft YaHei UI", 7.4f, FontStyle.Regular,
                ResolveTone(diagnosticsStatusTone), new Rectangle(18, 89, 340, 18), LeftTextFlags);

            if (!diagnosticsDetailsExpanded)
            {
                DrawDiagnosticsRow(control, graphics, 126, "Codex 连接",
                    connectionValueText, ResolveTone(connectionValueTone), connectionDetailText);
                DrawDiagnosticsRow(control, graphics, 184, "价格覆盖",
                    priceValueText, ResolveTone(priceValueTone), priceDetailText);
                DrawDiagnosticsRow(control, graphics, 242, "显示环境",
                    displayValueText, ResolveTone(displayValueTone), displayDetailText);
            }

            UiDrawing.DrawCrispText(control, graphics, "复制报告已隐藏私人路径和登录信息。",
                "Microsoft YaHei UI", 7.4f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(4, 388, 368, 20), LeftTextFlags);
        }

        private static void DrawDiagnosticsRow(
            Control control, Graphics graphics, int top,
            string title, string value, Color valueColor, string detail)
        {
            UiDrawing.DrawCrispText(control, graphics, title,
                "Microsoft YaHei UI", 8.5f, FontStyle.Regular,
                UiColors.Text, new Rectangle(16, top + 7, 146, 24), LeftTextFlags);
            UiDrawing.DrawCrispText(control, graphics, value,
                "Microsoft YaHei UI", 8.5f, FontStyle.Bold,
                valueColor, new Rectangle(168, top + 7, 190, 24), RightTextFlags);
            UiDrawing.DrawCrispText(control, graphics, detail,
                "Microsoft YaHei UI", 7.5f, FontStyle.Regular,
                UiColors.Muted, new Rectangle(16, top + 31, 342, 20), LeftTextFlags);
        }

        private static void DrawSoftCardShape(Graphics graphics, Rectangle logicalBounds, int radius, Color accentStripe)
        {
            if (logicalBounds.Width <= 4 || logicalBounds.Height <= 4) return;
            Rectangle card = new Rectangle(
                logicalBounds.X, logicalBounds.Y, logicalBounds.Width - 1, logicalBounds.Height - 2);
            using (GraphicsPath path = UiDrawing.RoundedRectangle(card, radius))
            {
                if (!UiTheme.IsDark)
                {
                    Rectangle shadow = new Rectangle(card.X, card.Y + 1, card.Width, card.Height);
                    using (GraphicsPath shadowPath = UiDrawing.RoundedRectangle(shadow, radius))
                    using (SolidBrush shadowBrush = new SolidBrush(Color.FromArgb(14, 15, 23, 42)))
                        graphics.FillPath(shadowBrush, shadowPath);
                }
                using (SolidBrush fill = new SolidBrush(UiColors.Surface))
                using (Pen border = new Pen(UiColors.Border, 1f))
                {
                    graphics.FillPath(fill, path);
                    graphics.DrawPath(border, path);
                }
            }
            if (!accentStripe.IsEmpty)
            {
                Color stripe = UiColors.Normalize(accentStripe);
                using (GraphicsPath bar = UiDrawing.RoundedRectangle(
                    new Rectangle(logicalBounds.X + 5, logicalBounds.Y + 12,
                        3, Math.Max(8, logicalBounds.Height - 25)), 2))
                using (SolidBrush brush = new SolidBrush(stripe))
                    graphics.FillPath(brush, bar);
            }
        }

        private static Color ResolveTone(UiTextTone tone)
        {
            switch (tone)
            {
                case UiTextTone.Secondary: return UiColors.Secondary;
                case UiTextTone.Muted: return UiColors.Muted;
                case UiTextTone.Accent: return UiColors.Accent;
                case UiTextTone.Success: return UiColors.Success;
                case UiTextTone.Warning: return UiColors.Warning;
                case UiTextTone.Danger: return UiColors.Danger;
                default: return UiColors.Text;
            }
        }

        private void InvalidateHeaderBand()
        {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            Point scroll = AutoScrollPosition;
            Rectangle header = new Rectangle(
                ScaleLogical(168) + scroll.X, ScaleLogical(12) + scroll.Y,
                ScaleLogical(344), ScaleLogical(34));
            Invalidate(header);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible)
            {
                diagnosticsPrefetchFresh = false;
                CancelDiagnosticsRefresh(true);
                return;
            }
            if (IsHandleCreated && !IsAtomicPresenting)
            {
                PrepareVisualState();
                FlushControlTree(this);
            }
            if (diagnosticsPageSelected && diagnosticsInterrupted && !diagnosticsLoading)
            {
                diagnosticsInterrupted = false;
                RefreshDiagnosticsAsync();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Dismiss();
                return;
            }
            CancelDiagnosticsRefresh(false);
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                CancelDiagnosticsRefresh(false);
            }
            base.Dispose(disposing);
        }

        protected override void OnThemeChanged(bool wasDark)
        {
            base.OnThemeChanged(wasDark);
            visualStatePrepared = false;
            InvalidateDiagnosticsPrefetch();
            SyncThemeColors();
            if (diagnosticsPageSelected)
            {
                RefreshDiagnosticsThemeVisuals();
            }
            UpdateRoundedRegion();
        }

        private void RefreshDiagnosticsThemeVisuals()
        {
            if (lastDiagnosticsSnapshot != null)
            {
                UpdateDiagnosticsOverview(lastDiagnosticsSnapshot);
            }
            else if (diagnosticsLoading)
            {
                ApplyDiagnosticsLoadingOverview();
            }
            else if (diagnosticsLastFailed)
            {
                UpdateDiagnosticsOverview(null);
            }
            else
            {
                ApplyDiagnosticsIdleOverview();
            }
            if (connectionTestBusy) ApplyConnectionTestHeadline();
            if (diagnosticsLoading)
            {
                diagnosticsStatusTone = UiTextTone.Warning;
            }
            else if (diagnosticsLastFailed || string.Equals(diagnosticsStatusText, "复制失败", StringComparison.Ordinal))
            {
                diagnosticsStatusTone = UiTextTone.Danger;
            }
            else if (string.Equals(diagnosticsStatusText, "已复制到剪贴板", StringComparison.Ordinal))
            {
                diagnosticsStatusTone = UiTextTone.Success;
            }
            else
            {
                diagnosticsStatusTone = UiTextTone.Muted;
            }
            diagnosticsPage.Invalidate();
        }

        private void SyncThemeColors()
        {
            BackColor = UiColors.Background;
            ForeColor = UiColors.Text;
            if (sidebarPanel != null) sidebarPanel.BackColor = UiColors.Sidebar;
            if (settingsPage != null) settingsPage.BackColor = UiColors.Background;
            if (appearanceGroup != null) appearanceGroup.BackColor = UiColors.Surface;
            if (petGroup != null) petGroup.BackColor = UiColors.Surface;
            if (systemGroup != null) systemGroup.BackColor = UiColors.Surface;
            if (diagnosticsPage != null) diagnosticsPage.BackColor = UiColors.Background;
            if (diagnosticsReportCard != null) diagnosticsReportCard.BackColor = UiColors.Surface;
            if (settingsNavButton != null) StyleNavButton(settingsNavButton, !diagnosticsPageSelected);
            if (diagnosticsNavButton != null) StyleNavButton(diagnosticsNavButton, diagnosticsPageSelected);
            if (scaleInput != null) scaleInput.SyncThemeColors();
            if (petAlwaysOnTopInput != null)
            {
                petAlwaysOnTopInput.BackColor = UiColors.Surface;
                petAlwaysOnTopInput.ForeColor = UiColors.Text;
            }
            if (startupInput != null)
            {
                startupInput.BackColor = UiColors.Surface;
                startupInput.ForeColor = UiColors.Text;
            }
            if (diagnosticsText != null)
            {
                diagnosticsText.BackColor = UiColors.Surface;
                diagnosticsText.ForeColor = UiColors.Secondary;
            }
            if (diagnosticsDetailsButton != null)
            {
                diagnosticsDetailsButton.BackColor = UiColors.Background;
                diagnosticsDetailsButton.ForeColor = UiColors.Accent;
            }
            if (testConnectionButton != null) StyleActionButton(testConnectionButton, true);
            if (refreshDiagnosticsButton != null) StyleActionButton(refreshDiagnosticsButton, false);
            if (copyButton != null) StyleActionButton(copyButton, false);
        }

        protected override void OnDpiScaleChanged()
        {
            base.OnDpiScaleChanged();
            visualStatePrepared = false;
            InvalidateDiagnosticsPrefetch();
            if (scaleInput != null) scaleInput.PerformLayout();
            UpdateRoundedRegion(!IsAtomicPresenting);
            if (!IsAtomicPresenting) FlushControlTree(this);
        }

        private bool ShouldAtomicRedrawDiagnostics()
        {
            return Visible && diagnosticsPageSelected && !IsAtomicPresenting &&
                diagnosticsPage != null && diagnosticsPage.IsHandleCreated;
        }

        private static void FlushControlTree(Control control)
        {
            if (control == null || control.IsDisposed || !control.IsHandleCreated || !control.Visible) return;
            RedrawWindow(control.Handle, IntPtr.Zero, IntPtr.Zero,
                RdwInvalidate | RdwErase | RdwAllChildren | RdwUpdateNow);
            GdiFlush();
        }

        private void ShowPage(bool diagnostics)
        {
            ShowPageCore(diagnostics);
        }

        private Task ShowPageCore(bool diagnostics)
        {
            if (!diagnostics)
            {
                diagnosticsInterrupted = false;
                if (diagnosticsPageSelected || !diagnosticsPrefetchInFlight)
                {
                    CancelDiagnosticsRefresh(false);
                }
                if (pageInitialized && !diagnosticsPageSelected)
                {
                    return Task.FromResult(0);
                }
            }

            bool adoptPrefetch = false;
            bool useFreshPrefetch = false;
            if (diagnostics)
            {
                if (diagnosticsPrefetchInFlight && diagnosticsCts != null &&
                    activeDiagnosticsTask != null && !activeDiagnosticsTask.IsCompleted)
                {
                    adoptPrefetch = true;
                }
                else if (diagnosticsPrefetchFresh && lastDiagnosticsSnapshot != null &&
                    !string.IsNullOrWhiteSpace(lastDiagnosticsReport))
                {
                    useFreshPrefetch = true;
                }
            }

            if (!Visible && pageInitialized && diagnosticsPageSelected == diagnostics)
            {
                if (!diagnostics) return Task.FromResult(0);
                if (adoptPrefetch)
                {
                    diagnosticsPrefetchInFlight = false;
                    diagnosticsLoading = true;
                    return activeDiagnosticsTask ?? Task.FromResult(0);
                }
                if (useFreshPrefetch)
                {
                    diagnosticsPrefetchFresh = false;
                    ApplyDiagnosticsResult(lastDiagnosticsSnapshot, lastDiagnosticsReport);
                    SyncDiagnosticsAccessibility();
                    diagnosticsPage.Invalidate();
                    return Task.FromResult(0);
                }
                return RefreshDiagnosticsAsync();
            }

            Control outgoingPage = diagnostics ? (Control)settingsPage : diagnosticsPage;
            Control incomingPage = diagnostics ? (Control)diagnosticsPage : settingsPage;
            bool switchingPage = !pageInitialized || diagnosticsPageSelected != diagnostics;

            SuspendLayout();
            sidebarPanel.SuspendLayout();
            incomingPage.SuspendLayout();
            try
            {
                // Always write local visibility explicitly because Control.Visible reflects
                // ancestor visibility while the form is hidden; hide outgoing before showing incoming.
                outgoingPage.Visible = false;

                if (diagnostics && switchingPage)
                {
                    ApplyDiagnosticsDetailsVisibility(false);
                }

                diagnosticsPageSelected = diagnostics;
                pageInitialized = true;
                StyleNavButton(settingsNavButton, !diagnostics);
                StyleNavButton(diagnosticsNavButton, diagnostics);

                if (diagnostics)
                {
                    if (useFreshPrefetch)
                    {
                        diagnosticsPrefetchFresh = false;
                        diagnosticsLoading = false;
                        ApplyDiagnosticsResult(lastDiagnosticsSnapshot, lastDiagnosticsReport);
                    }
                    else if (adoptPrefetch)
                    {
                        diagnosticsPrefetchInFlight = false;
                        diagnosticsLoading = true;
                        ApplyDiagnosticsLoadingState();
                    }
                    else
                    {
                        ApplyDiagnosticsLoadingState();
                    }
                    SyncDiagnosticsAccessibility();
                }

                incomingPage.Visible = true;
            }
            finally
            {
                incomingPage.ResumeLayout(false);
                sidebarPanel.ResumeLayout(false);
                ResumeLayout(false);
            }
            if (Visible && IsHandleCreated && !IsAtomicPresenting)
            {
                FlushControlTree(this);
            }

            if (!diagnostics || useFreshPrefetch)
            {
                return Task.FromResult(0);
            }
            if (adoptPrefetch)
            {
                return activeDiagnosticsTask ?? Task.FromResult(0);
            }
            return StartDiagnosticsRefreshAsync(true, false);
        }

        private void RaiseSettingsChanged()
        {
            if (suppressSettingsChanged) return;
            InvalidateDiagnosticsPrefetch();
            autoSaveStatusText = "●  正在应用…";
            autoSaveStatusTone = UiTextTone.Warning;
            InvalidateHeaderBand();
            EventHandler handler = SettingsChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private void CopyDiagnostics()
        {
            if (!copyButton.Enabled || string.IsNullOrWhiteSpace(lastDiagnosticsReport))
            {
                return;
            }

            try
            {
                Clipboard.SetText(lastDiagnosticsReport);
                CommitDiagnosticsState(delegate
                {
                    diagnosticsStatusText = "已复制到剪贴板";
                    diagnosticsStatusTone = UiTextTone.Success;
                });
            }
            catch (Exception ex)
            {
                CommitDiagnosticsState(delegate
                {
                    diagnosticsStatusText = "复制失败";
                    diagnosticsStatusTone = UiTextTone.Danger;
                });
                MessageBox.Show(this, "无法复制诊断信息：" + ex.Message,
                    "UsagePeek", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ShowDiagnosticsDetails(bool expanded)
        {
            diagnosticsPage.SuspendLayout();
            try
            {
                ApplyDiagnosticsDetailsVisibility(expanded);
            }
            finally
            {
                diagnosticsPage.ResumeLayout(false);
            }
            if (ShouldAtomicRedrawDiagnostics())
            {
                FlushControlTree(diagnosticsPage);
            }
            else
            {
                diagnosticsPage.Invalidate();
            }
        }

        private void ApplyDiagnosticsDetailsVisibility(bool expanded)
        {
            diagnosticsDetailsExpanded = expanded;
            if (expanded && diagnosticsText != null)
            {
                diagnosticsText.BackColor = UiColors.Surface;
                diagnosticsText.ForeColor = UiColors.Secondary;
            }
            diagnosticsReportCard.Visible = expanded;
            diagnosticsDetailsButton.Text = expanded ? "‹  返回状态概览" : "查看技术详情  ›";
        }

        private void UpdateDiagnosticsOverview(DiagnosticsSnapshot snapshot)
        {
            if (snapshot == null)
            {
                diagnosticsAccentTone = UiTextTone.Danger;
                diagnosticsHeadlineText = "暂时无法检查运行状态";
                diagnosticsHeadlineTone = UiTextTone.Danger;
                diagnosticsSubtitleText = "可重新检测，或测试 Codex 连接。";
                connectionValueText = priceValueText = displayValueText = "未读取";
                connectionValueTone = priceValueTone = displayValueTone = UiTextTone.Muted;
                connectionDetailText = "重新检测后显示本地组件和连接状态。";
                priceDetailText = "读取本机记录后显示价格覆盖情况。";
                displayDetailText = "重新检测后显示屏幕与缩放信息。";
                return;
            }

            bool live = string.Equals(snapshot.UsageStatus, "实时数据", StringComparison.Ordinal);
            bool cached = string.Equals(snapshot.UsageStatus, "缓存数据", StringComparison.Ordinal);
            diagnosticsAccentTone = live ? UiTextTone.Success :
                cached ? UiTextTone.Warning : UiTextTone.Danger;
            diagnosticsHeadlineText = live ? "实时用量已同步" :
                cached ? "当前使用最近记录" : "连接需要检查";
            diagnosticsHeadlineTone = live ? UiTextTone.Text :
                cached ? UiTextTone.Warning : UiTextTone.Danger;
            diagnosticsSubtitleText = live ? "连接已就绪，" + snapshot.AutoRefreshIntervalText + "自动刷新。" :
                cached ? "实时刷新暂时不可用，当前显示缓存数据。" : snapshot.ConnectionGuidance;

            connectionValueText = live ? "已连接" : cached ? "缓存数据" : "未连接";
            connectionValueTone = live ? UiTextTone.Success :
                cached ? UiTextTone.Warning : UiTextTone.Danger;
            string source = snapshot.CodexSourceDisplay;
            connectionDetailText = snapshot.CodexCandidateCount > 0
                ? source + " · 找到 " + snapshot.CodexCandidateCount + " 个组件"
                : "尚未找到本地组件，可在技术详情中检查路径。";

            if (snapshot.HasLocalUsage == false || !snapshot.HasCompletePriceCoverage.HasValue)
            {
                priceValueText = "尚无统计";
                priceValueTone = UiTextTone.Muted;
                priceDetailText = "产生本机用量记录后，显示价格覆盖情况。";
            }
            else
            {
                bool complete = snapshot.HasCompletePriceCoverage.Value;
                priceValueText = complete ? "完整覆盖" : snapshot.PriceCoveragePercent.HasValue
                    ? snapshot.PriceCoveragePercent.Value >= 100 ? "接近完整" :
                        "已覆盖 " + Math.Max(0, snapshot.PriceCoveragePercent.Value) + "%"
                    : "部分待补价";
                priceValueTone = complete ? UiTextTone.Success : UiTextTone.Warning;
                string scanned = snapshot.LocalFilesScanned.HasValue
                    ? "已扫描 " + snapshot.LocalFilesScanned.Value + " 份记录" : "本机累计 API 等价估值";
                priceDetailText = snapshot.UnpricedModelCount.GetValueOrDefault() > 0
                    ? scanned + " · " + snapshot.UnpricedModelCount.Value + " 个模型待补价"
                    : scanned + " · " + (complete ? "模型均可估算" : "部分用量价格尚不完整");
            }

            displayValueText = snapshot.CurrentDpi > 0 && snapshot.DisplayCount > 0
                ? snapshot.DisplayCount + " 块屏幕 · " +
                    (int)Math.Round(snapshot.CurrentDpi * 100d / 96d) + "% 缩放"
                : "尚未读取";
            displayValueTone = snapshot.CurrentDpi > 0 && snapshot.DisplayCount > 0
                ? UiTextTone.Text : UiTextTone.Muted;
            string appearance = string.Equals(snapshot.DisplayMode, "桌宠模式", StringComparison.Ordinal)
                ? snapshot.PetAppearance + " " + snapshot.PetScalePercent + "%" : "经典面板";
            string theme = UiTheme.Mode == UsageThemeMode.System ? "跟随系统" :
                UiTheme.Mode == UsageThemeMode.Dark ? "深色模式" : "浅色模式";
            displayDetailText = appearance + " · " + theme;
        }

        private static void AddGroupedSettingRow(
            SettingsCardPanel parent, int top, string title, string hint,
            Control input, bool withDivider)
        {
            if (withDivider) parent.AddDivider(top - 1);
            parent.AddRowText(top, title, hint);
            input.Location = new Point(214, top + 7);
            input.Size = new Size(146, 30);
            input.AccessibleName = title;
            input.AccessibleDescription = hint;
            parent.Controls.Add(input);
        }

        private static SettingsCardPanel CreateCard(Point location, Size size)
        {
            SettingsCardPanel panel = new SettingsCardPanel();
            panel.Location = location;
            panel.Size = size;
            panel.BackColor = UiColors.Surface;
            return panel;
        }

        private static ModernSelectControl CreateComboBox()
        {
            ModernSelectControl input = new ModernSelectControl();
            input.BackColor = UiColors.Surface;
            input.ForeColor = UiColors.Text;
            input.Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Regular);
            return input;
        }

        private static Button CreateNavButton(string text, Point location, Color badgeColor, string glyph)
        {
            RoundedButton button = new RoundedButton();
            button.Location = location;
            button.Size = new Size(130, 34);
            UiDrawing.StyleButton(button, false);
            button.NavBadgeColor = badgeColor;
            button.NavBadgeGlyph = glyph;
            button.Font = new Font("Microsoft YaHei UI", 8.4f, FontStyle.Regular);
            button.TextAlign = ContentAlignment.MiddleLeft;
            button.Padding = new Padding(36, 0, 0, 0);
            button.Text = text;
            return button;
        }

        private static void StyleNavButton(Button button, bool selected)
        {
            RoundedButton rounded = button as RoundedButton;
            if (rounded != null) rounded.ShowActiveIndicator = selected;
            button.BackColor = selected ? UiColors.Selection : UiColors.Sidebar;
            button.ForeColor = selected
                ? (UiTheme.IsDark && UiDrawing.IsGlassHost(button) ? UiColors.Text : UiColors.Accent)
                : UiColors.Text;
            button.Invalidate();
        }

        private static Button CreateActionButton(string text, bool accent)
        {
            RoundedButton button = new RoundedButton();
            button.Size = new Size(100, 34);
            StyleActionButton(button, accent);
            button.Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Regular);
            button.Text = text;
            return button;
        }

        private static void StyleActionButton(Button button, bool accent)
        {
            RoundedButton rounded = button as RoundedButton;
            UiDrawing.StyleButton(button, accent);
            if (!accent)
            {
                button.BackColor = UiColors.Surface;
                button.ForeColor = UiColors.Text;
                if (rounded != null) rounded.ShowBorder = true;
            }
            button.Invalidate();
        }

        private void DragWindow(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            ReleaseCapture();
            SendMessage(Handle, WmNclButtonDown, new IntPtr(HtCaption), IntPtr.Zero);
        }

        private void Dismiss()
        {
            diagnosticsPrefetchFresh = false;
            CancelDiagnosticsRefresh(true);
            Hide();
        }

        private void UpdateRoundedRegion(bool invalidate = true)
        {
            if (Width <= 0 || Height <= 0) return;
            if (systemRoundedCorners)
            {
                bool hadRegion = Region != null;
                if (hadRegion)
                {
                    Region previousRegion = Region;
                    Region = null;
                    previousRegion.Dispose();
                }
                lastRoundedSize = Size;
                lastRoundedSystem = true;
                if (invalidate && Visible && hadRegion) Invalidate();
                return;
            }
            if (Region != null && !lastRoundedSystem && lastRoundedSize == Size)
            {
                return;
            }
            using (GraphicsPath path = UiDrawing.RoundedRectangle(
                new Rectangle(0, 0, Width, Height), ScaleLogical(18)))
            {
                Region previous = Region;
                Region = new Region(path);
                if (previous != null) previous.Dispose();
            }
            lastRoundedSize = Size;
            lastRoundedSystem = false;
            if (invalidate && Visible) Invalidate();
        }

        private sealed class SettingsCanvasPanel : Panel
        {
            private readonly Action<Control, Graphics> painter;

            public SettingsCanvasPanel(Action<Control, Graphics> paintCallback)
            {
                painter = paintCallback;
                SetStyle(ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.OptimizedDoubleBuffer |
                    ControlStyles.ResizeRedraw |
                    ControlStyles.UserPaint, true);
            }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams parameters = base.CreateParams;
                    parameters.Style |= WsClipChildren;
                    return parameters;
                }
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                // Painted atomically inside OnPaint using OptimizedDoubleBuffer.
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (painter != null) painter(this, e.Graphics);
            }
        }

        private sealed class SettingsCardPanel : Panel
        {
            private struct RowTextItem
            {
                public int Top;
                public string Title;
                public string Hint;
            }

            private readonly List<int> dividers = new List<int>();
            private readonly List<RowTextItem> rows = new List<RowTextItem>();

            public SettingsCardPanel()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.OptimizedDoubleBuffer |
                    ControlStyles.ResizeRedraw |
                    ControlStyles.UserPaint, true);
                BackColor = UiColors.Surface;
            }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams parameters = base.CreateParams;
                    parameters.Style |= WsClipChildren;
                    return parameters;
                }
            }

            public void AddDivider(int top)
            {
                dividers.Add(top);
            }

            public void AddRowText(int top, string title, string hint)
            {
                RowTextItem item = new RowTextItem();
                item.Top = top;
                item.Title = title;
                item.Hint = hint;
                rows.Add(item);
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                // Painted atomically inside OnPaint using OptimizedDoubleBuffer.
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                using (SolidBrush outer = new SolidBrush(UiColors.Background))
                {
                    e.Graphics.FillRectangle(outer, ClientRectangle);
                }

                int logicalWidth = UiDrawing.LogicalWidth(this);
                int logicalHeight = UiDrawing.LogicalHeight(this);
                GraphicsState state = e.Graphics.Save();
                try
                {
                    UiDrawing.BeginLogicalPaint(this, e.Graphics);
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    DrawSoftCardShape(e.Graphics, new Rectangle(0, 0, logicalWidth, logicalHeight), 13, Color.Empty);
                    if (dividers.Count > 0 && logicalWidth > 28)
                    {
                        using (SolidBrush dividerBrush = new SolidBrush(UiColors.Border))
                        {
                            for (int index = 0; index < dividers.Count; index++)
                            {
                                e.Graphics.FillRectangle(dividerBrush, 14, dividers[index], logicalWidth - 28, 1);
                            }
                        }
                    }
                }
                finally
                {
                    e.Graphics.Restore(state);
                }

                for (int index = 0; index < rows.Count; index++)
                {
                    RowTextItem row = rows[index];
                    UiDrawing.DrawCrispText(this, e.Graphics, row.Title,
                        "Microsoft YaHei UI", 8.3f, FontStyle.Regular,
                        UiColors.Text, new Rectangle(14, row.Top + 4, 192, 20), LeftTextFlags);
                    UiDrawing.DrawCrispText(this, e.Graphics, row.Hint,
                        "Microsoft YaHei UI", 7.2f, FontStyle.Regular,
                        UiColors.Muted, new Rectangle(14, row.Top + 24, 196, 17), LeftTextFlags);
                }
            }
        }
    }
}
