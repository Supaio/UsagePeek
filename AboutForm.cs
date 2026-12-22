using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsagePeek
{
    internal sealed class AboutForm : DpiAwareForm
    {
        private const int WmNclButtonDown = 0xA1;
        private const int HtCaption = 0x2;
        internal const string OpenUsageCredit =
            "产品构思、用量展示与交互思路";
        internal const string CharacterCredit =
            "鲸鱼娘形象 · ZipZipPipe";

        internal string ExecutableSha256 { get; private set; }
        private readonly BrandMarkControl brandMark;
        private readonly GlassLabel titleLabel;
        private readonly GlassLabel subtitleLabel;
        private readonly GlyphButtonControl closeButton;
        private readonly SurfacePanel appInfoCard;
        private readonly GlassLabel versionLabel;
        private readonly GlassLinkLabel hashLabel;
        private readonly GlassLabel descriptionLabel;
        private readonly GlassLabel creditsLabel;
        private readonly SurfacePanel openUsageCard;
        private readonly GlassLinkLabel openUsageName;
        private readonly GlassLabel openUsageDescription;
        private readonly SurfacePanel characterCard;
        private readonly GlassLabel characterName;
        private readonly GlassLabel characterDescription;
        private readonly GlassLinkLabel clawdCredit;
        private readonly GlassLabel footerLabel;
        private readonly Func<string, CancellationToken, Task<string>> sha256Provider;
        private CancellationTokenSource sha256Cts;
        private Task sha256LoadTask;
        private bool systemRoundedCorners;
        private Size lastRoundedSize;
        private bool lastRoundedSystem;

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(
            IntPtr handle, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool RedrawWindow(
            IntPtr handle, IntPtr updateRect, IntPtr updateRegion, uint flags);

        private const uint RdwInvalidate = 0x0001u;
        private const uint RdwAllChildren = 0x0080u;
        private const uint RdwUpdateNow = 0x0100u;

        public AboutForm()
            : this(null)
        {
        }

        internal AboutForm(Func<string, CancellationToken, Task<string>> hashProvider)
        {
            sha256Provider = hashProvider;
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint, true);

            Text = "关于 UsagePeek";
            ClientSize = new Size(390, 396);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = UiColors.Background;
            ForeColor = UiColors.Text;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            AutoScroll = true;
            EnableModalEntrance = false;
            DisablePopoverEntrance = true;
            UseGlassBackdrop = false;
            AtomicFirstPaint = true;

            brandMark = new BrandMarkControl();
            brandMark.BackColor = UiColors.Background;
            brandMark.Location = new Point(20, 21);

            titleLabel = CreateLabel(
                "UsagePeek", new Point(72, 18), new Size(240, 30),
                14.2f, FontStyle.Bold, ForeColor, false);
            subtitleLabel = CreateLabel(
                "ChatGPT / Codex 用量监控", new Point(74, 47),
                new Size(250, 20), 8f, FontStyle.Regular,
                UiColors.Muted, false);

            closeButton = new GlyphButtonControl("×", false);
            closeButton.VisualStyle = GlyphButtonStyle.CircleIcon;
            closeButton.IconKind = "close";
            closeButton.BackColor = UiColors.Background;
            closeButton.Size = new Size(30, 30);
            closeButton.Location = new Point(342, 25);
            closeButton.Font = new Font("Segoe UI", 12.5f, FontStyle.Regular);
            closeButton.ForeColor = UiColors.Muted;
            closeButton.Click += delegate { Close(); };

            versionLabel = CreateLabel(
                "版本 " + ReadVersion(), new Point(16, 8),
                new Size(170, 24), 9.3f, FontStyle.Bold,
                UiColors.Text, true);
            hashLabel = new GlassLinkLabel();
            hashLabel.CardSurface = true;
            hashLabel.AutoSize = false;
            hashLabel.BackColor = UiColors.Surface;
            hashLabel.ForeColor = UiColors.Muted;
            hashLabel.Font = new Font("Microsoft YaHei UI", 8f, FontStyle.Regular);
            hashLabel.LinkBehavior = LinkBehavior.HoverUnderline;
            hashLabel.LinkColor = UiColors.Accent;
            hashLabel.ActiveLinkColor = UiColors.Accent;
            hashLabel.Location = new Point(190, 9);
            hashLabel.Size = new Size(144, 22);
            hashLabel.Text = "正在校验…";
            hashLabel.TextAlign = ContentAlignment.MiddleRight;
            hashLabel.LinkArea = new LinkArea(0, 0);
            hashLabel.Enabled = false;
            hashLabel.LinkClicked += delegate
            {
                CopySha256();
            };
            descriptionLabel = CreateLabel(
                "轻量、只读的 Windows 用量查看器。不会上传本机会话内容。",
                new Point(16, 36), new Size(318, 36),
                8.1f, FontStyle.Regular, UiColors.Secondary, true);
            descriptionLabel.Multiline = true;
            appInfoCard = new SurfacePanel();
            appInfoCard.ShowTopRule = false;
            appInfoCard.ShowSoftCard = true;
            appInfoCard.CardRadius = 14;
            appInfoCard.BackColor = UiColors.Background;
            appInfoCard.Location = new Point(20, 80);
            appInfoCard.Size = new Size(350, 80);
            appInfoCard.Controls.Add(versionLabel);
            appInfoCard.Controls.Add(hashLabel);
            appInfoCard.Controls.Add(descriptionLabel);

            creditsLabel = CreateLabel(
                "特别鸣谢", new Point(20, 165), new Size(350, 24),
                9.5f, FontStyle.Bold, ForeColor, false);

            openUsageCard = CreateCreditCard(new Point(20, 196));
            openUsageName = new GlassLinkLabel();
            openUsageName.CardSurface = true;
            openUsageName.AutoSize = false;
            openUsageName.BackColor = UiColors.Surface;
            openUsageName.ForeColor = UiColors.Accent;
            openUsageName.Font = new Font("Microsoft YaHei UI", 9.2f,
                FontStyle.Bold);
            openUsageName.LinkBehavior = LinkBehavior.HoverUnderline;
            openUsageName.LinkColor = UiColors.Accent;
            openUsageName.ActiveLinkColor = UiColors.Accent;
            openUsageName.Location = new Point(16, 8);
            openUsageName.Size = new Size(320, 24);
            openUsageName.Text = "OpenUsage";
            openUsageName.LinkClicked += delegate
            {
                OpenWebPage("https://github.com/robinebers/openusage");
            };
            openUsageDescription = CreateLabel(
                OpenUsageCredit, new Point(16, 31), new Size(320, 22),
                7.9f, FontStyle.Regular, UiColors.Muted, true);
            openUsageCard.Controls.Add(openUsageName);
            openUsageCard.Controls.Add(openUsageDescription);

            characterCard = CreateCreditCard(new Point(20, 262));
            characterName = CreateLabel(
                "ZipZipPipe", new Point(16, 8), new Size(320, 24),
                9.2f, FontStyle.Bold, UiColors.Text, true);
            characterDescription = CreateLabel(
                "鲸鱼娘形象", new Point(16, 31), new Size(320, 22),
                7.9f, FontStyle.Regular, UiColors.Muted, true);
            characterCard.Controls.Add(characterName);
            characterCard.Controls.Add(characterDescription);

            clawdCredit = new GlassLinkLabel
            {
                CardSurface = false,
                BackColor = UiColors.Background,
                ForeColor = UiColors.Accent,
                Text = "Clawd 动画 · Clawd Tank",
                Location = new Point(20, 333),
                Size = new Size(350, 24),
                Font = new Font("Microsoft YaHei UI", 8.1f),
                TextAlign = ContentAlignment.MiddleCenter,
                LinkBehavior = LinkBehavior.HoverUnderline,
                LinkColor = UiColors.Accent,
                ActiveLinkColor = UiColors.Accent
            };
            clawdCredit.LinkClicked += delegate
            {
                OpenWebPage("https://github.com/marciogranzotto/clawd-tank");
            };
            footerLabel = CreateLabel(
                "独立社区实现 · 感谢每一位测试和反馈的朋友",
                new Point(20, 362), new Size(350, 20),
                7.4f, FontStyle.Regular, UiColors.Muted, false);
            footerLabel.TextAlign = ContentAlignment.MiddleCenter;

            Controls.Add(brandMark);
            Controls.Add(titleLabel);
            Controls.Add(subtitleLabel);
            Controls.Add(closeButton);
            Controls.Add(appInfoCard);
            Controls.Add(creditsLabel);
            Controls.Add(openUsageCard);
            Controls.Add(characterCard);
            Controls.Add(clawdCredit);
            Controls.Add(footerLabel);

            MouseDown += DragWindow;
            brandMark.MouseDown += DragWindow;
            titleLabel.MouseDown += DragWindow;
            subtitleLabel.MouseDown += DragWindow;
            KeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (args.KeyCode == Keys.Escape)
                {
                    args.SuppressKeyPress = true;
                    Close();
                }
            };
            Resize += delegate { UpdateRoundedRegion(); };
            UpdateRoundedRegion();
            InitializeDpiLayout();
        }

        public void PlaceNearCursor()
        {
            Screen screen = Screen.FromPoint(Cursor.Position);
            PrepareForScreen(screen);
            Rectangle area = screen.WorkingArea;
            Location = new Point(
                area.Left + Math.Max(8, (area.Width - Width) / 2),
                area.Top + Math.Max(8, (area.Height - Height) / 2));
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            systemRoundedCorners = UiTheme.TryApplyRoundedCorners(this);
            UpdateRoundedRegion();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (IsGlassBackdropActive) return;
            GraphicsState state = e.Graphics.Save();
            try
            {
                UiDrawing.BeginLogicalPaint(this, e.Graphics);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                int logicalWidth = UiDrawing.LogicalWidth(this);
                int logicalHeight = UiDrawing.LogicalHeight(this);
                using (GraphicsPath path = UiDrawing.RoundedRectangle(
                    new Rectangle(0, 0, logicalWidth - 1, logicalHeight - 1),
                    systemRoundedCorners ? 8 : 18))
                using (Pen border = new Pen(UiColors.Border))
                {
                    e.Graphics.DrawPath(border, path);
                }
            }
            finally
            {
                e.Graphics.Restore(state);
            }
        }

        protected override void OnBeforeAtomicShow()
        {
            CreateChildHandles(this);
            UiTheme.ApplyTitleBar(this);
            SyncThemeColors();
            UpdateRoundedRegion(false);
            PerformLayout();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible && IsHandleCreated && !IsAtomicPresenting)
            {
                UiTheme.ApplyTitleBar(this);
                SyncThemeColors();
                UpdateRoundedRegion();
                FlushRepaint();
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            EnsureSha256LoadStarted();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (!e.Cancel)
            {
                CancelSha256Computation();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                CancelSha256Computation();
            }
            base.Dispose(disposing);
        }

#if USAGEPEEK_QA
        internal string HashLabelTextForTesting
        {
            get { return hashLabel.Text; }
        }

        internal bool HashCopyEnabledForTesting
        {
            get { return hashLabel.Enabled; }
        }

        internal Task LoadSha256ForTestingAsync()
        {
            return EnsureSha256LoadStarted();
        }
#endif

        private Task EnsureSha256LoadStarted()
        {
            if (sha256LoadTask != null) return sha256LoadTask;
            if (IsDisposed || Disposing) return Task.FromResult(0);
            sha256LoadTask = LoadSha256Async();
            return sha256LoadTask;
        }

        private async Task LoadSha256Async()
        {
            if (IsDisposed || Disposing) return;
            CancellationTokenSource cts = new CancellationTokenSource();
            sha256Cts = cts;
            CancellationToken token = cts.Token;
            try
            {
                string path = Application.ExecutablePath;
                Task<string> task = sha256Provider == null
                    ? ExecutableIntegrity.ComputeSha256Async(path, token)
                    : sha256Provider(path, token);
                string hash = task == null ? null : await task;
                if (IsDisposed || Disposing || token.IsCancellationRequested)
                {
                    return;
                }
                if (!string.IsNullOrWhiteSpace(hash))
                {
                    ExecutableSha256 = hash;
                    hashLabel.Text = "复制 SHA-256";
                    hashLabel.LinkArea = new LinkArea(0, hashLabel.Text.Length);
                    hashLabel.Enabled = true;
                    hashLabel.Invalidate();
                }
                else
                {
                    ApplySha256Unavailable();
                }
            }
            catch (OperationCanceledException)
            {
                if (IsDisposed || Disposing || token.IsCancellationRequested)
                {
                    return;
                }
                ApplySha256Unavailable();
            }
            catch
            {
                if (IsDisposed || Disposing || token.IsCancellationRequested)
                {
                    return;
                }
                ApplySha256Unavailable();
            }
            finally
            {
                if (ReferenceEquals(sha256Cts, cts))
                {
                    sha256Cts = null;
                }
                try { cts.Dispose(); }
                catch { }
            }
        }

        private void ApplySha256Unavailable()
        {
            ExecutableSha256 = null;
            hashLabel.Text = "校验值不可用";
            hashLabel.LinkArea = new LinkArea(0, 0);
            hashLabel.Enabled = false;
            hashLabel.Invalidate();
        }

        private void CancelSha256Computation()
        {
            CancellationTokenSource cts = sha256Cts;
            sha256Cts = null;
            if (cts != null)
            {
                try { cts.Cancel(); }
                catch { }
            }
        }

        protected override void OnThemeChanged(bool wasDark)
        {
            base.OnThemeChanged(wasDark);
            SyncThemeColors();
            UpdateRoundedRegion();
            FlushRepaint();
        }

        protected override void OnDpiScaleChanged()
        {
            base.OnDpiScaleChanged();
            UpdateRoundedRegion(!IsAtomicPresenting);
            if (!IsAtomicPresenting) FlushRepaint();
        }

        private void SyncThemeColors()
        {
            BackColor = UiColors.Background;
            ForeColor = UiColors.Text;
            if (brandMark != null) brandMark.BackColor = UiColors.Background;
            if (titleLabel != null)
            {
                titleLabel.BackColor = UiColors.Background;
                titleLabel.ForeColor = UiColors.Text;
            }
            if (subtitleLabel != null)
            {
                subtitleLabel.BackColor = UiColors.Background;
                subtitleLabel.ForeColor = UiColors.Muted;
            }
            if (closeButton != null)
            {
                closeButton.BackColor = UiColors.Background;
                closeButton.ForeColor = UiColors.Muted;
            }
            if (appInfoCard != null) appInfoCard.BackColor = UiColors.Background;
            if (versionLabel != null)
            {
                versionLabel.BackColor = UiColors.Surface;
                versionLabel.ForeColor = UiColors.Text;
            }
            if (hashLabel != null)
            {
                hashLabel.BackColor = UiColors.Surface;
                hashLabel.ForeColor = UiColors.Muted;
                hashLabel.LinkColor = UiColors.Accent;
                hashLabel.ActiveLinkColor = UiColors.Accent;
            }
            if (descriptionLabel != null)
            {
                descriptionLabel.BackColor = UiColors.Surface;
                descriptionLabel.ForeColor = UiColors.Secondary;
            }
            if (creditsLabel != null)
            {
                creditsLabel.BackColor = UiColors.Background;
                creditsLabel.ForeColor = UiColors.Text;
            }
            if (openUsageCard != null) openUsageCard.BackColor = UiColors.Background;
            if (openUsageName != null)
            {
                openUsageName.BackColor = UiColors.Surface;
                openUsageName.ForeColor = UiColors.Accent;
                openUsageName.LinkColor = UiColors.Accent;
                openUsageName.ActiveLinkColor = UiColors.Accent;
            }
            if (openUsageDescription != null)
            {
                openUsageDescription.BackColor = UiColors.Surface;
                openUsageDescription.ForeColor = UiColors.Muted;
            }
            if (characterCard != null) characterCard.BackColor = UiColors.Background;
            if (characterName != null)
            {
                characterName.BackColor = UiColors.Surface;
                characterName.ForeColor = UiColors.Text;
            }
            if (characterDescription != null)
            {
                characterDescription.BackColor = UiColors.Surface;
                characterDescription.ForeColor = UiColors.Muted;
            }
            if (clawdCredit != null)
            {
                clawdCredit.BackColor = UiColors.Background;
                clawdCredit.ForeColor = UiColors.Accent;
                clawdCredit.LinkColor = UiColors.Accent;
                clawdCredit.ActiveLinkColor = UiColors.Accent;
            }
            if (footerLabel != null)
            {
                footerLabel.BackColor = UiColors.Background;
                footerLabel.ForeColor = UiColors.Muted;
            }
        }

        private void FlushRepaint()
        {
            if (IsDisposed || Disposing || !IsHandleCreated || !Visible) return;
            RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, RdwInvalidate | RdwAllChildren | RdwUpdateNow);
        }

        private static GlassLabel CreateLabel(
            string text,
            Point location,
            Size size,
            float fontSize,
            FontStyle fontStyle,
            Color color,
            bool cardSurface)
        {
            GlassLabel label = new GlassLabel();
            label.CardSurface = cardSurface;
            label.AutoSize = false;
            label.BackColor = cardSurface ? UiColors.Surface : UiColors.Background;
            label.Font = new Font("Microsoft YaHei UI", fontSize, fontStyle);
            label.ForeColor = color;
            label.Location = location;
            label.Size = size;
            label.Text = text;
            label.TextAlign = ContentAlignment.MiddleLeft;
            return label;
        }

        private static SurfacePanel CreateCreditCard(Point location)
        {
            SurfacePanel panel = new SurfacePanel();
            panel.ShowTopRule = false;
            panel.ShowSoftCard = true;
            panel.CardRadius = 14;
            panel.BackColor = UiColors.Background;
            panel.Location = location;
            panel.Size = new Size(350, 58);
            return panel;
        }

        private static string ReadVersion()
        {
            Assembly assembly = Assembly.GetExecutingAssembly();
            AssemblyInformationalVersionAttribute displayVersion = (AssemblyInformationalVersionAttribute)
                Attribute.GetCustomAttribute(assembly, typeof(AssemblyInformationalVersionAttribute));
            if (displayVersion != null && !string.IsNullOrWhiteSpace(displayVersion.InformationalVersion))
                return "v" + displayVersion.InformationalVersion;
            Version version = assembly.GetName().Version;
            return string.Format("v{0}.{1}.{2}",
                version.Major, version.Minor, version.Build);
        }

        private static void OpenWebPage(string url)
        {
            try
            {
                Process.Start(url);
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法打开链接：" + ex.Message,
                    "UsagePeek", MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void CopySha256()
        {
            if (!hashLabel.Enabled || string.IsNullOrWhiteSpace(ExecutableSha256))
            {
                return;
            }

            try
            {
                Clipboard.SetText(ExecutableSha256);
                hashLabel.Text = "校验值已复制";
                hashLabel.LinkArea = new LinkArea(0, hashLabel.Text.Length);
                hashLabel.Invalidate();
            }
            catch (Exception ex)
            {
                MessageBox.Show("无法复制 SHA-256：" + ex.Message,
                    "UsagePeek", MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
        }

        private void DragWindow(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left)
            {
                return;
            }

            ReleaseCapture();
            SendMessage(Handle, WmNclButtonDown,
                new IntPtr(HtCaption), IntPtr.Zero);
        }

        private void UpdateRoundedRegion(bool invalidate = true)
        {
            if (Width <= 0 || Height <= 0)
            {
                return;
            }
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

            using (GraphicsPath path = RoundedRectangle(
                new Rectangle(0, 0, Width, Height), ScaleLogical(18)))
            {
                Region previous = Region;
                Region = new Region(path);
                if (previous != null)
                {
                    previous.Dispose();
                }
            }
            lastRoundedSize = Size;
            lastRoundedSystem = false;
            if (invalidate && Visible) Invalidate();
        }

        private static GraphicsPath RoundedRectangle(
            Rectangle bounds, int radius)
        {
            int diameter = Math.Max(2, radius * 2);
            GraphicsPath path = new GraphicsPath();
            path.AddArc(bounds.Left, bounds.Top,
                diameter, diameter, 180, 90);
            path.AddArc(bounds.Right - diameter, bounds.Top,
                diameter, diameter, 270, 90);
            path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter,
                diameter, diameter, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - diameter,
                diameter, diameter, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
