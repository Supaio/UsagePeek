using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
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
        private readonly LinkLabel hashLabel;
        private bool systemRoundedCorners;

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(
            IntPtr handle, int message, IntPtr wParam, IntPtr lParam);

        public AboutForm()
        {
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
            EnableModalEntrance = true;
            UseGlassBackdrop = true;

            BrandMarkControl brandMark = new BrandMarkControl();
            brandMark.Location = new Point(20, 21);

            Label titleLabel = CreateLabel(
                "UsagePeek", new Point(72, 18), new Size(240, 30),
                14.2f, FontStyle.Bold, ForeColor);
            Label subtitleLabel = CreateLabel(
                "ChatGPT / Codex 用量监控", new Point(74, 47),
                new Size(250, 20), 8f, FontStyle.Regular,
                UiColors.Muted);

            GlyphButtonControl closeButton =
                new GlyphButtonControl("×", false);
            closeButton.VisualStyle = GlyphButtonStyle.CircleIcon;
            closeButton.IconKind = "close";
            closeButton.Size = new Size(30, 30);
            closeButton.Location = new Point(342, 25);
            closeButton.Font = new Font("Segoe UI", 12.5f, FontStyle.Regular);
            closeButton.ForeColor = UiColors.Muted;
            closeButton.Click += delegate { Close(); };

            Label versionLabel = CreateLabel(
                "版本 " + ReadVersion(), new Point(16, 8),
                new Size(170, 24), 9.3f, FontStyle.Bold,
                UiColors.Text);
            try
            {
                ExecutableSha256 = ExecutableIntegrity.ComputeSha256(
                    Application.ExecutablePath);
            }
            catch
            {
                ExecutableSha256 = null;
            }
            hashLabel = new GlassLinkLabel();
            hashLabel.AutoSize = false;
            hashLabel.BackColor = Color.Transparent;
            hashLabel.Font = new Font("Microsoft YaHei UI", 8f, FontStyle.Regular);
            hashLabel.LinkBehavior = LinkBehavior.HoverUnderline;
            hashLabel.LinkColor = UiColors.Accent;
            hashLabel.ActiveLinkColor = Color.FromArgb(0, 98, 204);
            hashLabel.Location = new Point(190, 9);
            hashLabel.Size = new Size(144, 22);
            hashLabel.Text = ExecutableSha256 == null ? "校验值不可用" : "复制 SHA-256";
            hashLabel.TextAlign = ContentAlignment.MiddleRight;
            hashLabel.Enabled = ExecutableSha256 != null;
            hashLabel.LinkClicked += delegate
            {
                CopySha256();
            };
            GlassLabel descriptionLabel = (GlassLabel)CreateLabel(
                "轻量、只读的 Windows 用量查看器。不会上传本机会话内容。",
                new Point(16, 36), new Size(318, 36),
                8.1f, FontStyle.Regular, UiColors.Secondary);
            descriptionLabel.Multiline = true;
            SurfacePanel appInfoCard = new SurfacePanel();
            appInfoCard.ShowTopRule = false;
            appInfoCard.ShowSoftCard = true;
            appInfoCard.CardRadius = 14;
            appInfoCard.Location = new Point(20, 80);
            appInfoCard.Size = new Size(350, 80);
            appInfoCard.Controls.Add(versionLabel);
            appInfoCard.Controls.Add(hashLabel);
            appInfoCard.Controls.Add(descriptionLabel);

            Label creditsLabel = CreateLabel(
                "特别鸣谢", new Point(20, 165), new Size(350, 24),
                9.5f, FontStyle.Bold, ForeColor);

            Panel openUsageCard = CreateCreditCard(new Point(20, 196));
            LinkLabel openUsageName = new GlassLinkLabel();
            openUsageName.AutoSize = false;
            openUsageName.BackColor = Color.Transparent;
            openUsageName.Font = new Font("Microsoft YaHei UI", 9.2f,
                FontStyle.Bold);
            openUsageName.LinkBehavior = LinkBehavior.HoverUnderline;
            openUsageName.LinkColor = UiColors.Accent;
            openUsageName.ActiveLinkColor = Color.FromArgb(0, 98, 204);
            openUsageName.Location = new Point(16, 8);
            openUsageName.Size = new Size(320, 24);
            openUsageName.Text = "OpenUsage";
            openUsageName.LinkClicked += delegate
            {
                OpenWebPage("https://github.com/robinebers/openusage");
            };
            Label openUsageDescription = CreateLabel(
                OpenUsageCredit, new Point(16, 31), new Size(320, 22),
                7.9f, FontStyle.Regular, UiColors.Muted);
            openUsageCard.Controls.Add(openUsageName);
            openUsageCard.Controls.Add(openUsageDescription);

            Panel characterCard = CreateCreditCard(new Point(20, 262));
            Label characterName = CreateLabel(
                "ZipZipPipe", new Point(16, 8), new Size(320, 24),
                9.2f, FontStyle.Bold, UiColors.Text);
            Label characterDescription = CreateLabel(
                "鲸鱼娘形象", new Point(16, 31), new Size(320, 22),
                7.9f, FontStyle.Regular, UiColors.Muted);
            characterCard.Controls.Add(characterName);
            characterCard.Controls.Add(characterDescription);

            LinkLabel clawdCredit = new GlassLinkLabel
            {
                Text = "Clawd 动画 · Clawd Tank",
                Location = new Point(20, 333),
                Size = new Size(350, 24),
                Font = new Font("Microsoft YaHei UI", 8.1f),
                TextAlign = ContentAlignment.MiddleCenter,
                LinkBehavior = LinkBehavior.HoverUnderline,
                LinkColor = UiColors.Accent
            };
            clawdCredit.LinkClicked += delegate
            {
                OpenWebPage("https://github.com/marciogranzotto/clawd-tank");
            };
            Label footerLabel = CreateLabel(
                "独立社区实现 · 感谢每一位测试和反馈的朋友",
                new Point(20, 362), new Size(350, 20),
                7.4f, FontStyle.Regular, UiColors.Muted);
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

        protected override void OnDpiScaleChanged()
        {
            base.OnDpiScaleChanged();
            UpdateRoundedRegion();
        }

        private static Label CreateLabel(
            string text,
            Point location,
            Size size,
            float fontSize,
            FontStyle fontStyle,
            Color color)
        {
            GlassLabel label = new GlassLabel();
            label.AutoSize = false;
            label.BackColor = Color.Transparent;
            label.Font = new Font("Microsoft YaHei UI", fontSize, fontStyle);
            label.ForeColor = color;
            label.Location = location;
            label.Size = size;
            label.Text = text;
            label.TextAlign = ContentAlignment.MiddleLeft;
            return label;
        }

        private static Panel CreateCreditCard(Point location)
        {
            SurfacePanel panel = new SurfacePanel();
            panel.ShowTopRule = false;
            panel.ShowSoftCard = true;
            panel.CardRadius = 14;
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
            if (ExecutableSha256 == null)
            {
                return;
            }

            try
            {
                Clipboard.SetText(ExecutableSha256);
                hashLabel.Text = "校验值已复制";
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

        private void UpdateRoundedRegion()
        {
            if (Width <= 0 || Height <= 0)
            {
                return;
            }
            if (systemRoundedCorners)
            {
                Region previousRegion = Region;
                if (previousRegion != null)
                {
                    Region = null;
                    previousRegion.Dispose();
                }
                Invalidate();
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
            Invalidate();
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
