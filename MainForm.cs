using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsagePeek
{
    internal sealed class MainForm : DpiAwareForm
    {
        internal const string OfficialUsageUrl = "https://chatgpt.com/codex/settings/usage";
        internal const int DashboardWidth = 448;
        internal const int DashboardHeight = 636;
        private const int ContentInset = 14;
        private const int ContentWidth = DashboardWidth - ContentInset * 2;
        private const int BentoGap = 10;
        private const int WmNclButtonDown = 0xA1;
        private const int HtCaption = 0x2;

        private readonly PillLabelControl planPill;
        private readonly StatusBannerControl statusBanner;
        private readonly UsageDetailsControl totalsPanel;
        private readonly UsageDetailsControl detailsPanel;
        private readonly Label statusLabel;
        private readonly GlyphButtonControl refreshButton;
        private readonly GlyphButtonControl currencyButton;
        private readonly GlyphButtonControl repairButton;
        private readonly GlyphButtonControl modelUsageButton;
        private readonly GlyphButtonControl settingsButton;
        private readonly GlyphButtonControl historyButton;
        private readonly UsageCardControl primaryCard;
        private readonly UsageCardControl secondaryCard;
        private readonly Timer countdownTimer;
        private readonly Panel sidebar;
        private readonly Panel codexPanel;
        private readonly Panel pageHeader;
        private readonly Panel trendPage;
        private readonly Panel ledgerPage;
        private readonly SurfacePanel chartCard;
        private readonly Label chartTitleLabel;
        private readonly Label sourceTitle;
        private readonly Label sourceSubtitle;
        private readonly GlyphButtonControl closeButton;
        private readonly GlyphButtonControl statusButton;
        private readonly GlyphButtonControl dashboardButton;
        private readonly GlyphButtonControl trendTab;
        private readonly GlyphButtonControl ledgerTab;
        private readonly GlyphButtonControl tokenRange;
        private readonly GlyphButtonControl tpsRange;
        private readonly GlyphButtonControl sessionRange;
        private readonly GlyphButtonControl weeklyRange;
        private readonly GlyphButtonControl[] liveStyleTabs = new GlyphButtonControl[3];
        private readonly SurfacePanel quotaPanel;
        private readonly UsageActivityControl activity;
        private readonly AdditionalUsagePanel additionalUsagePanel;
        private readonly UsageSourceButton[] sourceButtons = new UsageSourceButton[4];
        private readonly ToolTip sourceToolTip = new ToolTip();
        private readonly QuotaHistory quotaHistory;
        private readonly AnimatedSegmentChrome pageTabChrome;
        private readonly AnimatedSegmentChrome chartRangeChrome;
        private readonly AnimatedSegmentChrome liveStyleChrome;
        private readonly AnimatedSegmentChrome dockThumbChrome;
        private readonly SpringFloat[] dockWidths = new SpringFloat[4];
        private bool dockAnimating;
        private UsageSource currentSource;
        private UsageSnapshot currentSnapshot;
        private bool systemRoundedCorners;
        private bool ledgerSelected;
        private bool quotaChartDirty = true;
        private bool readingQuotaChart;
        private DateTime quotaChartReadAtUtc;

        public event EventHandler RefreshRequested;
        public event EventHandler CurrencyToggleRequested;
        public event EventHandler RepairRequested;
        public event EventHandler ModelUsageRequested;
        public event EventHandler UsageHistoryRequested;
        public event EventHandler EstimateAuditRequested;
        public event EventHandler SettingsRequested;
        public event EventHandler LiveChartVisibilityChanged;

        public UsageSource CurrentSource { get { return currentSource; } }

        public bool IsLiveChartVisible
        {
            get
            {
                return Visible && currentSource == UsageSource.Codex && !ledgerSelected &&
                    activity.Period == UsageChartPeriod.LiveTps;
            }
        }

        public bool IsAntigravityLiveChartVisible
        {
            get
            {
                return Visible && currentSource == UsageSource.Antigravity &&
                    additionalUsagePanel != null && additionalUsagePanel.IsAntigravityLiveChartVisible;
            }
        }

        public bool IsClaudeCodeLiveChartVisible
        {
            get
            {
                return Visible && currentSource == UsageSource.ClaudeCode &&
                    additionalUsagePanel != null && additionalUsagePanel.IsClaudeCodeLiveChartVisible;
            }
        }

        public SourceQuotaSnapshot CurrentAntigravityQuota
        {
            get { return additionalUsagePanel == null ? null : additionalUsagePanel.CurrentAntigravityQuota; }
        }

        public SourceQuotaSnapshot CurrentClaudeCodeQuota
        {
            get { return additionalUsagePanel == null ? null : additionalUsagePanel.CurrentClaudeCodeQuota; }
        }

        public AdditionalUsageTotals CurrentAntigravityTotals
        {
            get { return additionalUsagePanel == null ? null : additionalUsagePanel.CurrentAntigravityTotals; }
        }

        public AdditionalUsageTotals CurrentClaudeCodeTotals
        {
            get { return additionalUsagePanel == null ? null : additionalUsagePanel.CurrentClaudeCodeTotals; }
        }

        public AntigravityQuotaGroup SelectedAntigravityGroup
        {
            get { return additionalUsagePanel == null ? AntigravityQuotaGroup.Gemini : additionalUsagePanel.SelectedAntigravityGroup; }
        }

        public UsageSnapshot BuildAntigravityUsageSnapshot()
        {
            return additionalUsagePanel == null ? null : additionalUsagePanel.BuildAntigravityUsageSnapshot();
        }

        public UsageSnapshot BuildClaudeCodeUsageSnapshot()
        {
            return additionalUsagePanel == null ? null : additionalUsagePanel.BuildClaudeCodeUsageSnapshot();
        }

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(
            IntPtr handle, int message, IntPtr wParam, IntPtr lParam);

        public MainForm(QuotaHistory quotaHistory = null)
        {
            this.quotaHistory = quotaHistory;
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.UserPaint, true);

            Text = "UsagePeek";
            ClientSize = new Size(DashboardWidth, DashboardHeight);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = UiColors.Background;
            ForeColor = UiColors.Text;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            AutoScroll = true;
            Padding = new Padding(0);

            sidebar = new SurfacePanel { ShowTopRule = false, BackColor = UiColors.Background };
            sidebar.Paint += PaintProviderDock;
            Controls.Add(sidebar);
            dockThumbChrome = new AnimatedSegmentChrome(sidebar, delegate
            {
                sidebar.Invalidate();
                if (!dockAnimating)
                {
                    foreach (UsageSourceButton b in sourceButtons) if (b != null) b.Invalidate();
                }
            }, 280f, 28f);
            for (int i = 0; i < dockWidths.Length; i++)
                dockWidths[i] = new SpringFloat(i == 0 ? 112f : 38f, 280f, 28f);
            AddSourceButton(sidebar, UsageSource.Codex, "Codex", "ProviderCodex.png", new Rectangle(6, 6, 91, 92));
            AddSourceButton(sidebar, UsageSource.Antigravity, "Antigravity", "ProviderAntigravity.png", new Rectangle(67, 84, 404, 372));
            AddSourceButton(sidebar, UsageSource.ClaudeCode, "Claude Code", "ProviderClaude.png", new Rectangle(4, 2, 933, 935));
            AddSourceButton(sidebar, UsageSource.UstcDeepSeek, "中科大 DeepSeek", "ProviderUstc.jpg", new Rectangle(14, 32, 624, 624));
            sourceButtons[(int)UsageSource.Codex].Selected = true;

            historyButton = new GlyphButtonControl("用量历史", false)
            {
                VisualStyle = GlyphButtonStyle.Subtle,
                AccessibleDescription = "打开每日用量、会话排行与额度趋势"
            };
            historyButton.Click += delegate
            {
                EventHandler handler = UsageHistoryRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            Controls.Add(historyButton);

            settingsButton = new GlyphButtonControl("设置", false);
            settingsButton.VisualStyle = GlyphButtonStyle.Subtle;
            settingsButton.Click += delegate { RequestSettings(); };
            Controls.Add(settingsButton);

            closeButton = new GlyphButtonControl("×", false);
            closeButton.VisualStyle = GlyphButtonStyle.Ghost;
            closeButton.Font = new Font("Segoe UI", 13f, FontStyle.Regular);
            closeButton.ForeColor = UiColors.Muted;
            closeButton.Click += delegate { Hide(); };
            closeButton.AccessibleName = "关闭用量面板";
            Controls.Add(closeButton);

            pageHeader = new SurfacePanel { ShowTopRule = false, BackColor = UiColors.Background };
            pageHeader.Paint += PaintPageHeaderChrome;
            Controls.Add(pageHeader);
            pageTabChrome = new AnimatedSegmentChrome(pageHeader, delegate
            {
                pageHeader.Invalidate();
                if (trendTab != null) trendTab.Invalidate();
                if (ledgerTab != null) ledgerTab.Invalidate();
            });
            sourceTitle = CreateLabel(pageHeader, "Codex", Rectangle.Empty, 17.8f, true, "Segoe UI");
            sourceTitle.AccessibleName = "当前用量来源 · Codex";
            sourceSubtitle = CreateLabel(pageHeader, "本机会话统计", Rectangle.Empty, 8.8f, false);
            sourceSubtitle.ForeColor = UiColors.Muted;
            sourceSubtitle.TextAlign = ContentAlignment.MiddleRight;
            sourceSubtitle.Visible = false;

            planPill = new PillLabelControl();
            pageHeader.Controls.Add(planPill);

            trendTab = CreatePageTab("用量走势", delegate { SelectCodexPage(false); });
            ledgerTab = CreatePageTab("累计与估值", delegate { SelectCodexPage(true); });
            trendTab.Selected = true;
            trendTab.TabIndex = 0;
            ledgerTab.TabIndex = 1;

            codexPanel = new Panel { BackColor = UiColors.Background };
            codexPanel.Paint += PaintCodexFooterRule;
            Controls.Add(codexPanel);
            trendPage = new Panel { BackColor = UiColors.Background };
            ledgerPage = new Panel { BackColor = UiColors.Background, Visible = false };
            codexPanel.Controls.AddRange(new Control[] { trendPage, ledgerPage });

            quotaPanel = new SurfacePanel { ShowTopRule = false };
            trendPage.Controls.Add(quotaPanel);
            primaryCard = new UsageCardControl("5 小时窗口");
            secondaryCard = new UsageCardControl("7 天窗口");
            quotaPanel.Controls.Add(primaryCard);
            quotaPanel.Controls.Add(secondaryCard);

            chartCard = new SurfacePanel { ShowTopRule = false, ShowSoftCard = true, CardRadius = 15 };
            chartCard.Paint += PaintChartCardChrome;
            trendPage.Controls.Add(chartCard);
            chartRangeChrome = new AnimatedSegmentChrome(chartCard, delegate
            {
                chartCard.Invalidate();
                if (tpsRange != null) tpsRange.Invalidate();
                if (tokenRange != null) tokenRange.Invalidate();
                if (sessionRange != null) sessionRange.Invalidate();
                if (weeklyRange != null) weeklyRange.Invalidate();
            });
            liveStyleChrome = new AnimatedSegmentChrome(chartCard, delegate
            {
                chartCard.Invalidate();
                foreach (GlyphButtonControl tab in liveStyleTabs) if (tab != null) tab.Invalidate();
            });

            chartTitleLabel = CreateLabel(chartCard, "实时输出速度 · TPS", Rectangle.Empty, 9.5f, true);
            chartTitleLabel.ForeColor = UiColors.Secondary;

            tpsRange = CreateRangeTab("TPS", "近 " + UsageActivityControl.LiveChartSeconds + " 秒 Codex 实时输出速度（近 5 秒输出均速）", UsageChartPeriod.LiveTps);
            tokenRange = CreateRangeTab("Token", "近 7 天每日 Token", UsageChartPeriod.Tokens);
            sessionRange = CreateRangeTab("5h", "近 5 小时剩余额度", UsageChartPeriod.SessionQuota);
            weeklyRange = CreateRangeTab("7d", "近 7 天剩余额度", UsageChartPeriod.WeeklyQuota);
            liveStyleTabs[0] = CreateLiveStyleTab("K 线", "每秒一根 K 线，展示近 5 秒输出均速的开/高/低/收", LiveChartStyle.Candlesticks);
            liveStyleTabs[1] = CreateLiveStyleTab("柱形", "每秒一根柱形，展示近 5 秒输出均速", LiveChartStyle.Bars);
            liveStyleTabs[2] = CreateLiveStyleTab("折线", "每秒一个采样点，展示近 5 秒输出均速", LiveChartStyle.Line);
            for (int index = 0; index < liveStyleTabs.Length; index++)
                liveStyleTabs[index].TabIndex = 7 + index;

            activity = new UsageActivityControl { CompactHeader = true };
            chartCard.Controls.Add(activity);

            SelectLiveStyle(LiveChartStyle.Candlesticks);
            SelectChartPeriod(UsageChartPeriod.LiveTps);

            statusBanner = new StatusBannerControl();
            trendPage.Controls.Add(statusBanner);

            trendPage.TabIndex = ledgerPage.TabIndex = 10;
            historyButton.TabIndex = 6;

            totalsPanel = new UsageDetailsControl(true);
            totalsPanel.EstimateAuditRequested += delegate
            {
                EventHandler handler = EstimateAuditRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            ledgerPage.Controls.Add(totalsPanel);
            detailsPanel = new UsageDetailsControl(false);
            ledgerPage.Controls.Add(detailsPanel);

            statusLabel = CreateLabel(codexPanel, "正在准备读取…", Rectangle.Empty, 8.8f, false);
            statusLabel.ForeColor = UiColors.Muted;

            statusButton = new GlyphButtonControl("系统状态 ↗", false);
            statusButton.VisualStyle = GlyphButtonStyle.Subtle;
            statusButton.Click += delegate { OpenUrl("https://status.openai.com/"); };

            dashboardButton = new GlyphButtonControl("官方用量 ↗", false);
            dashboardButton.VisualStyle = GlyphButtonStyle.Subtle;
            dashboardButton.Click += delegate { OpenUrl(OfficialUsageUrl); };

            currencyButton = new GlyphButtonControl("$ USD  ·  换算", false);
            currencyButton.VisualStyle = GlyphButtonStyle.Subtle;
            currencyButton.Click += delegate
            {
                EventHandler handler = CurrencyToggleRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };

            refreshButton = new GlyphButtonControl("↻  刷新", true);
            refreshButton.Click += delegate
            {
                EventHandler handler = RefreshRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };

            modelUsageButton = new GlyphButtonControl("模型占比", false);
            modelUsageButton.VisualStyle = GlyphButtonStyle.Subtle;
            modelUsageButton.Enabled = false;
            modelUsageButton.Click += delegate
            {
                EventHandler handler = ModelUsageRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };

            repairButton = new GlyphButtonControl("连接帮助", false);
            repairButton.VisualStyle = GlyphButtonStyle.Subtle;
            repairButton.Visible = false;
            repairButton.Click += delegate
            {
                EventHandler handler = RepairRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };

            codexPanel.Controls.AddRange(new Control[]
            {
                statusButton, dashboardButton, modelUsageButton, repairButton, refreshButton
            });
            detailsPanel.Controls.Add(currencyButton);
            additionalUsagePanel = new AdditionalUsagePanel();
            additionalUsagePanel.AntigravityPlanChanged += delegate { UpdateHeaderPlanPill(); };
            additionalUsagePanel.CurrencyToggleRequested += delegate
            {
                EventHandler handler = CurrencyToggleRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            additionalUsagePanel.EstimateAuditRequested += delegate
            {
                EventHandler handler = EstimateAuditRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            additionalUsagePanel.ModelUsageRequested += delegate
            {
                EventHandler handler = ModelUsageRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            additionalUsagePanel.LiveChartVisibilityChanged += delegate { OnLiveChartVisibilityChanged(); };
            Controls.Add(additionalUsagePanel);

            MouseDown += DragWindow;
            sidebar.MouseDown += HandleSidebarMouseDown;
            codexPanel.MouseDown += DragWindow;
            trendPage.MouseDown += DragWindow;
            ledgerPage.MouseDown += DragWindow;
            quotaPanel.MouseDown += DragWindow;
            chartCard.MouseDown += DragWindow;
            additionalUsagePanel.MouseDown += DragWindow;
            pageHeader.MouseDown += DragWindow;
            sourceTitle.MouseDown += DragWindow;
            sourceSubtitle.MouseDown += DragWindow;
            KeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (args.KeyCode == Keys.Escape)
                {
                    args.SuppressKeyPress = true;
                    Hide();
                }
            };

            countdownTimer = new Timer();
            countdownTimer.Interval = 1000;
            countdownTimer.Tick += delegate
            {
                if (!Visible || currentSource != UsageSource.Codex) return;
                if (!ledgerSelected)
                {
                    primaryCard.Invalidate();
                    secondaryCard.Invalidate();
                }
                else
                {
                    detailsPanel.Invalidate();
                }
            };
            countdownTimer.Start();

            Resize += delegate { UpdateRoundedRegion(); };
            VisibleChanged += delegate
            {
                if (!Visible) FinishDockAnimation();
                if (quotaChartReadAtUtc < DateTime.UtcNow.AddMinutes(-1)) quotaChartDirty = true;
                LoadQuotaChart();
                OnLiveChartVisibilityChanged();
            };
            Deactivate += delegate
            {
                if (Visible && !refreshButton.Focused) Hide();
            };
            LayoutDashboard();
            UpdateRoundedRegion();
            InitializeDpiLayout();
        }

        private void AddSourceButton(Panel container, UsageSource source, string title, string resource, Rectangle artwork)
        {
            UsageSourceButton button = new UsageSourceButton(title, resource, artwork, source == UsageSource.UstcDeepSeek)
            {
                DockMode = true,
                ExternalDockThumb = true,
                AccessibleDescription = source == UsageSource.UstcDeepSeek ? "中科大 DeepSeek 待接入" : "查看" + title + "用量"
            };
            button.Click += delegate { ShowSource(source); };
            sourceButtons[(int)source] = button;
            sourceToolTip.SetToolTip(button, title);
            container.Controls.Add(button);
        }

        public void ShowSource(UsageSource source)
        {
            if (currentSource == source) return;
            currentSource = source;
            bool showCodex = source == UsageSource.Codex;
            bool showAntigravity = source == UsageSource.Antigravity;
            bool showClaudeCode = source == UsageSource.ClaudeCode;
            bool showTabs = showCodex || showAntigravity || showClaudeCode;

            SuspendLayout();
            try
            {
                AutoScrollPosition = Point.Empty;
                foreach (UsageSourceButton button in sourceButtons)
                    button.Selected = button == sourceButtons[(int)source];
                sourceTitle.Text = sourceButtons[(int)source].Text;
                sourceTitle.AccessibleName = "当前用量来源 · " + sourceTitle.Text;
                codexPanel.Visible = showCodex;
                trendTab.Visible = showTabs;
                ledgerTab.Visible = showTabs;
                sourceSubtitle.Visible = !showTabs;
                sourceSubtitle.Text = source == UsageSource.UstcDeepSeek ? "待接入" : "本机会话统计";
                additionalUsagePanel.SetSource(source);
                if (showAntigravity) additionalUsagePanel.SetAntigravityPage(ledgerSelected);
                if (showClaudeCode) additionalUsagePanel.SetClaudeCodePage(ledgerSelected);
                UpdateHeaderPlanPill();
                UpdateSourceHeaderAndBody();
                SyncPageTabThumb(false);
                pageHeader.Invalidate();
            }
            finally { ResumeLayout(true); }
            AnimateDockToCurrentSource(UiMotion.ShouldAnimate(sidebar));
            if (showCodex)
            {
                primaryCard.ReplayEntrance(45);
                secondaryCard.ReplayEntrance(95);
                LoadQuotaChart();
            }
            else if (showAntigravity || showClaudeCode)
            {
                additionalUsagePanel.ReplayRingsEntrance(45);
            }
            OnLiveChartVisibilityChanged();
        }

        private static Label CreateLabel(Control parent, string text, Rectangle bounds, float size, bool bold,
            string family = "Microsoft YaHei UI")
        {
            Label label = new Label
            {
                Bounds = bounds,
                Text = text,
                BackColor = Color.Transparent,
                ForeColor = UiColors.Text,
                Font = UiFonts.Create(family, size, bold ? FontStyle.Bold : FontStyle.Regular),
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                UseMnemonic = false
            };
            parent.Controls.Add(label);
            return label;
        }

        private GlyphButtonControl CreatePageTab(string name, EventHandler select)
        {
            GlyphButtonControl tab = new GlyphButtonControl(name, false)
            {
                VisualStyle = GlyphButtonStyle.Segment,
                ExternalSegmentThumb = true,
                Font = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Regular),
                AccessibleRole = AccessibleRole.PageTab
            };
            tab.Click += select;
            pageHeader.Controls.Add(tab);
            return tab;
        }

        private void SelectCodexPage(bool showLedger)
        {
            if (ledgerSelected == showLedger) return;
            ledgerSelected = showLedger;
            codexPanel.SuspendLayout();
            trendPage.Visible = !showLedger;
            ledgerPage.Visible = showLedger;
            trendTab.Selected = !showLedger;
            ledgerTab.Selected = showLedger;
            ApplyQuotaCardLayout();
            codexPanel.ResumeLayout(false);
            if (additionalUsagePanel != null)
            {
                additionalUsagePanel.SetAntigravityPage(showLedger);
                additionalUsagePanel.SetClaudeCodePage(showLedger);
            }
            SyncPageTabThumb(true);
            pageHeader.Invalidate();
            AutoScrollPosition = Point.Empty;
            if (!showLedger)
            {
                LoadQuotaChart();
                if (currentSource == UsageSource.Codex) ReplayCodexEntrance();
            }
            OnLiveChartVisibilityChanged();
        }

        private GlyphButtonControl CreateRangeTab(string text, string label, UsageChartPeriod period)
        {
            GlyphButtonControl tab = new GlyphButtonControl(text, false)
            {
                VisualStyle = GlyphButtonStyle.Segment,
                ExternalSegmentThumb = true,
                Font = new Font("Segoe UI", 9.0f, FontStyle.Regular),
                AccessibleRole = AccessibleRole.PageTab,
                AccessibleDescription = label
            };
            tab.Click += delegate { SelectChartPeriod(period); };
            tab.TabIndex = period == UsageChartPeriod.LiveTps ? 2 : (int)period + 3;
            chartCard.Controls.Add(tab);
            return tab;
        }

        private GlyphButtonControl CreateLiveStyleTab(string text, string label, LiveChartStyle style)
        {
            GlyphButtonControl tab = new GlyphButtonControl(text, false)
            {
                VisualStyle = GlyphButtonStyle.Segment,
                ExternalSegmentThumb = true,
                Font = new Font("Microsoft YaHei UI", 8.6f, FontStyle.Regular),
                AccessibleRole = AccessibleRole.PageTab,
                AccessibleDescription = label
            };
            tab.Click += delegate { SelectLiveStyle(style); };
            chartCard.Controls.Add(tab);
            return tab;
        }

        private void SelectLiveStyle(LiveChartStyle style)
        {
            activity.SetLiveStyle(style);
            liveStyleTabs[0].Selected = style == LiveChartStyle.Candlesticks;
            liveStyleTabs[1].Selected = style == LiveChartStyle.Bars;
            liveStyleTabs[2].Selected = style == LiveChartStyle.Line;
            SyncLiveStyleThumb(true);
        }

        private void SelectChartPeriod(UsageChartPeriod period)
        {
            activity.SetPeriod(period);
            tpsRange.Selected = period == UsageChartPeriod.LiveTps;
            tokenRange.Selected = period == UsageChartPeriod.Tokens;
            sessionRange.Selected = period == UsageChartPeriod.SessionQuota;
            weeklyRange.Selected = period == UsageChartPeriod.WeeklyQuota;
            if (chartTitleLabel != null)
            {
                chartTitleLabel.Text = period == UsageChartPeriod.Tokens ? "近 7 天 Token"
                    : period == UsageChartPeriod.SessionQuota ? "5 小时额度 · 剩余"
                    : period == UsageChartPeriod.WeeklyQuota ? "7 天额度 · 剩余"
                    : "实时输出速度 · TPS";
            }
            UpdateLiveStyleVisibility();
            SyncChartRangeThumb(true);
            SyncLiveStyleThumb(false);
            LoadQuotaChart();
            OnLiveChartVisibilityChanged();
        }

        private void SyncPageTabThumb(bool allowAnimate)
        {
            if (pageTabChrome == null || pageHeader == null) return;
            int w = UiDrawing.LogicalWidth(pageHeader);
            if (w < 180) w = ContentWidth;
            float x = ledgerSelected ? w - 91 : w - 174;
            float width = ledgerSelected ? 89f : 83f;
            pageTabChrome.SetTarget(x, width, allowAnimate);
        }

        private void SyncChartRangeThumb(bool allowAnimate)
        {
            if (chartRangeChrome == null || chartCard == null) return;
            int cardWidth = UiDrawing.LogicalWidth(chartCard);
            if (cardWidth < 40) cardWidth = ContentWidth;
            bool weeklyOnly = IsWeeklyOnly();
            int segInnerWidth = cardWidth - 28;
            int segCount = weeklyOnly ? 3 : 4;
            int segW = segInnerWidth / segCount;
            int index = activity.Period == UsageChartPeriod.LiveTps ? 0
                : activity.Period == UsageChartPeriod.Tokens ? 1
                : weeklyOnly ? 2
                : activity.Period == UsageChartPeriod.SessionQuota ? 2 : 3;
            int x = 14 + segW * index;
            int width = index == segCount - 1 ? segInnerWidth - segW * (segCount - 1) : segW;
            chartRangeChrome.SetTarget(x, width, allowAnimate);
        }

        private void SyncLiveStyleThumb(bool allowAnimate)
        {
            if (liveStyleChrome == null || chartCard == null) return;
            int cardWidth = UiDrawing.LogicalWidth(chartCard);
            if (cardWidth < 180) cardWidth = ContentWidth;
            int index = activity.LiveStyle == LiveChartStyle.Candlesticks ? 0
                : activity.LiveStyle == LiveChartStyle.Bars ? 1 : 2;
            liveStyleChrome.SetTarget(cardWidth - 14 - 144 + index * 48, 48f, allowAnimate);
        }

        private void HandleSidebarMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (dockAnimating)
            {
                float scale = Math.Max(1f, DpiScaleFactor);
                float lx = e.X / scale;
                float[] widths = ComputeCurrentDockWidths();
                float cursorX = 3f;
                for (int i = 0; i < widths.Length; i++)
                {
                    if (lx >= cursorX && lx <= cursorX + widths[i])
                    {
                        ShowSource((UsageSource)i);
                        return;
                    }
                    cursorX += widths[i] + 2f;
                }
            }
            DragWindow(sender, e);
        }

        private float[] ComputeCurrentDockWidths()
        {
            const float dockTotalButtonsWidth = 226f; // 112 + 38 * 3
            float[] result = new float[sourceButtons.Length];
            float sum = 0f;
            for (int i = 0; i < dockWidths.Length; i++) sum += dockWidths[i].Value;
            float norm = sum > 1f ? dockTotalButtonsWidth / sum : 1f;
            float remaining = dockTotalButtonsWidth;
            for (int i = 0; i < sourceButtons.Length; i++)
            {
                float w = i == sourceButtons.Length - 1
                    ? Math.Max(30f, remaining)
                    : Math.Max(30f, dockWidths[i].Value * norm);
                remaining -= w;
                result[i] = w;
            }
            return result;
        }

        private void ApplySettledDockButtonBounds()
        {
            int active = (int)currentSource;
            int cursorX = 3;
            sidebar.SuspendLayout();
            try
            {
                for (int i = 0; i < sourceButtons.Length; i++)
                {
                    int w = i == active ? 112 : 38;
                    Rectangle target = new Rectangle(ScaleLogical(cursorX), ScaleLogical(3), ScaleLogical(w), ScaleLogical(30));
                    if (sourceButtons[i].Bounds != target) sourceButtons[i].Bounds = target;
                    cursorX += w + 2;
                }
            }
            finally { sidebar.ResumeLayout(false); }
        }

        private void AnimateDockToCurrentSource(bool allowAnimate)
        {
            int active = (int)currentSource;
            float targetX = 3f;
            for (int i = 0; i < active; i++) targetX += 38f + 2f;
            ApplySettledDockButtonBounds();
            if (!allowAnimate)
            {
                FinishDockAnimation();
                return;
            }
            for (int i = 0; i < dockWidths.Length; i++)
                dockWidths[i].Target = i == active ? 112f : 38f;
            dockThumbChrome.SetTargetExternal(targetX, 112f, false);
            dockAnimating = true;
            for (int i = 0; i < sourceButtons.Length; i++)
                if (sourceButtons[i] != null && sourceButtons[i].Visible) sourceButtons[i].Visible = false;
            UiMotionHub.Register(dockWidths, sidebar, StepDockMorph);
            sidebar.Invalidate();
        }

        private void FinishDockAnimation()
        {
            UiMotionHub.Unregister(dockWidths);
            dockAnimating = false;
            int active = (int)currentSource;
            float targetX = 3f;
            for (int i = 0; i < active; i++) targetX += 38f + 2f;
            for (int i = 0; i < dockWidths.Length; i++)
                dockWidths[i].Snap(i == active ? 112f : 38f);
            dockThumbChrome.SetTargetExternal(targetX, 112f, true);
            ApplySettledDockButtonBounds();
            for (int i = 0; i < sourceButtons.Length; i++)
                if (sourceButtons[i] != null && !sourceButtons[i].Visible) sourceButtons[i].Visible = true;
            sidebar.Invalidate();
        }

        private bool StepDockMorph(float dt)
        {
            if (IsDisposed || Disposing || sidebar.IsDisposed || !UiMotion.ShouldAnimate(sidebar))
            {
                FinishDockAnimation();
                return false;
            }
            bool moving = false;
            for (int i = 0; i < dockWidths.Length; i++)
                moving |= dockWidths[i].Step(dt);
            moving |= dockThumbChrome.StepExternal(dt);
            if (!moving)
            {
                FinishDockAnimation();
                return false;
            }
            sidebar.Invalidate();
            return true;
        }

        private void SyncDockThumb(bool allowAnimate)
        {
            if (dockThumbChrome == null) return;
            int active = (int)currentSource;
            float targetX = 3f;
            for (int i = 0; i < active; i++) targetX += 38f + 2f;
            dockThumbChrome.SetTargetExternal(targetX, 112f, !allowAnimate);
        }

        private void ReplayCodexEntrance()
        {
            if (!UiMotion.ShouldAnimate(this)) return;
            primaryCard.ReplayEntrance(0);
            secondaryCard.ReplayEntrance(55);
            activity.ReplayReveal();
        }

        private void UpdateLiveStyleVisibility()
        {
            bool show = !ledgerSelected && activity.Period == UsageChartPeriod.LiveTps;
            foreach (GlyphButtonControl tab in liveStyleTabs) tab.Visible = show;
            if (chartTitleLabel != null) chartTitleLabel.Visible = true;
            if (chartCard != null) chartCard.Invalidate();
        }

        private void PaintProviderDock(object sender, PaintEventArgs e)
        {
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(sidebar, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int w = UiDrawing.LogicalWidth(sidebar);
            int h = UiDrawing.LogicalHeight(sidebar);
            dockThumbChrome.Paint(e.Graphics, new Rectangle(0, 0, w - 1, h - 1), 11, 9);
            if (dockAnimating)
            {
                float[] widths = ComputeCurrentDockWidths();
                int active = (int)currentSource;
                float cursorX = 3f;
                for (int i = 0; i < sourceButtons.Length; i++)
                {
                    if (sourceButtons[i] != null)
                    {
                        sourceButtons[i].PaintDockContent(
                            e.Graphics, sidebar, new RectangleF(cursorX, 3f, widths[i], 30f),
                            i == active, false, false, false, true);
                    }
                    cursorX += widths[i] + 2f;
                }
            }
            e.Graphics.Restore(state);
        }

        private void PaintPageHeaderChrome(object sender, PaintEventArgs e)
        {
            if (currentSource != UsageSource.Codex &&
                currentSource != UsageSource.Antigravity &&
                currentSource != UsageSource.ClaudeCode) return;
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(pageHeader, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int w = UiDrawing.LogicalWidth(pageHeader);
            pageTabChrome.Paint(e.Graphics, new Rectangle(w - 176, 3, 176, 32), 9, 7);
            e.Graphics.Restore(state);
        }

        private void PaintChartCardChrome(object sender, PaintEventArgs e)
        {
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(chartCard, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int w = UiDrawing.LogicalWidth(chartCard);
            int h = UiDrawing.LogicalHeight(chartCard);
            if (!ledgerSelected && activity.Period == UsageChartPeriod.LiveTps && w > 180)
            {
                liveStyleChrome.Paint(e.Graphics, new Rectangle(w - 14 - 146, 10, 146, 26), 8, 6);
            }
            chartRangeChrome.Paint(e.Graphics, new Rectangle(12, h - 40, Math.Max(1, w - 24), 30), 9, 7);
            e.Graphics.Restore(state);
        }

        private void PaintCodexFooterRule(object sender, PaintEventArgs e)
        {
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(codexPanel, e.Graphics);
            int w = UiDrawing.LogicalWidth(codexPanel);
            using (Pen divider = new Pen(UiDrawing.WithAlpha(UiColors.Border, UiTheme.IsDark ? 110 : 145)))
                e.Graphics.DrawLine(divider, 0, 452, w, 452);
            e.Graphics.Restore(state);
        }

        public void SetLiveTps(DateTime atUtc, double? speed)
        {
            activity.AddLiveTps(atUtc, speed);
        }

        public void SetAntigravityLiveTps(DateTime atUtc, double? speed)
        {
            if (additionalUsagePanel != null) additionalUsagePanel.SetAntigravityLiveTps(atUtc, speed);
        }

        public void SetClaudeCodeLiveTps(DateTime atUtc, double? speed)
        {
            if (additionalUsagePanel != null) additionalUsagePanel.SetClaudeCodeLiveTps(atUtc, speed);
        }

        public void ReceiveAntigravityQuota(SourceQuotaSnapshot snapshot)
        {
            if (additionalUsagePanel != null) additionalUsagePanel.ReceiveAntigravityQuotaSnapshot(snapshot);
            if (currentSource == UsageSource.Antigravity) UpdateHeaderPlanPill();
        }

        private void UpdateHeaderPlanPill()
        {
            if (currentSource == UsageSource.Codex)
            {
                planPill.Visible = true;
                if (currentSnapshot != null)
                    planPill.SetValue(currentSnapshot.PlanType, UiDrawing.UsageColor(HighestUsage(currentSnapshot)));
                return;
            }
            if (currentSource == UsageSource.Antigravity)
            {
                SourceQuotaSnapshot ag = additionalUsagePanel == null ? null : additionalUsagePanel.CurrentAntigravityQuota;
                if (ag != null && !string.IsNullOrWhiteSpace(ag.PlanType))
                {
                    planPill.Visible = true;
                    planPill.SetValue(ag.PlanType, ResolveAntigravityPlanAccent(ag));
                }
                else
                {
                    planPill.Visible = false;
                }
                return;
            }
            if (currentSource == UsageSource.ClaudeCode)
            {
                UsageSnapshot cc = BuildClaudeCodeUsageSnapshot();
                if (cc != null && !string.IsNullOrWhiteSpace(cc.PlanType))
                {
                    planPill.Visible = true;
                    Color accent = cc.Primary == null && cc.Secondary == null
                        ? UiColors.Accent : UiDrawing.UsageColor(HighestUsage(cc));
                    planPill.SetValue(cc.PlanType, accent);
                }
                else
                {
                    planPill.Visible = false;
                }
                UpdateSourceHeaderAndBody();
                return;
            }
            planPill.Visible = false;
        }

        private static Color ResolveAntigravityPlanAccent(SourceQuotaSnapshot snapshot)
        {
            decimal? lowest = null;
            if (snapshot != null && snapshot.Windows != null)
            {
                foreach (SourceQuotaWindow window in snapshot.Windows)
                {
                    if (window != null && window.RemainingPercent.HasValue &&
                        (!lowest.HasValue || window.RemainingPercent.Value < lowest.Value))
                        lowest = window.RemainingPercent.Value;
                }
            }
            if (!lowest.HasValue) return UiColors.Accent;
            if (lowest.Value <= 10m) return UiColors.Danger;
            if (lowest.Value <= 25m) return UiColors.Warning;
            return UiColors.Success;
        }

        private void OnLiveChartVisibilityChanged()
        {
            EventHandler handler = LiveChartVisibilityChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private async void LoadQuotaChart()
        {
            if (quotaHistory == null || !quotaChartDirty || readingQuotaChart || ledgerSelected ||
                !Visible || currentSource != UsageSource.Codex ||
                (activity.Period != UsageChartPeriod.SessionQuota && activity.Period != UsageChartPeriod.WeeklyQuota))
                return;
            readingQuotaChart = true;
            quotaChartDirty = false;
            activity.SetQuotaLoading();
            try
            {
                DateTime untilUtc = DateTime.UtcNow;
                List<QuotaHistorySample> samples = await Task.Run(delegate
                {
                    return quotaHistory.Read(untilUtc.AddDays(-7).AddMinutes(-15), untilUtc.AddTicks(1));
                });
                quotaChartReadAtUtc = untilUtc;
                if (!IsDisposed && !Disposing) activity.SetQuotaHistory(samples, untilUtc);
            }
            finally { readingQuotaChart = false; }
            if (!IsDisposed && !Disposing) LoadQuotaChart();
        }

        internal void SetQuotaChartHistory(IList<QuotaHistorySample> samples, DateTime untilUtc)
        {
            activity.SetQuotaHistory(samples, untilUtc);
        }

        internal void SetAntigravityPreviewForTesting(
            SourceQuotaSnapshot quota,
            AdditionalUsageTotals totals,
            AntigravityCreditsSnapshot credits = null,
            IList<QuotaHistorySample> quotaHistorySamples = null,
            DateTime? quotaHistoryUntilUtc = null)
        {
            additionalUsagePanel.SetAntigravityPreviewForTesting(quota, totals, credits, quotaHistorySamples, quotaHistoryUntilUtc);
            UpdateHeaderPlanPill();
        }

        internal void SetClaudeCodePreviewForTesting(
            SourceQuotaSnapshot quota,
            AdditionalUsageTotals totals,
            IList<QuotaHistorySample> quotaHistorySamples = null,
            DateTime? quotaHistoryUntilUtc = null,
            UsageSnapshot accountExtras = null)
        {
            additionalUsagePanel.SetClaudeCodePreviewForTesting(quota, totals, quotaHistorySamples, quotaHistoryUntilUtc, accountExtras);
            UpdateHeaderPlanPill();
        }

        protected override void OnWorkingAreaFitted()
        {
            LayoutDashboard();
        }

        private bool IsWeeklyOnly()
        {
            return currentSnapshot != null &&
                currentSnapshot.Primary == null &&
                (currentSnapshot.Secondary != null || currentSnapshot.IsProPlan());
        }

        private void UpdateSourceHeaderAndBody()
        {
            bool isCodex = currentSource == UsageSource.Codex;
            bool isAntigravity = currentSource == UsageSource.Antigravity;
            bool isClaudeCode = currentSource == UsageSource.ClaudeCode;
            int titleW = isCodex ? 92
                : isAntigravity ? 156
                : isClaudeCode ? (planPill.Visible ? 176 : 238)
                : ContentWidth - 140;
            int pillX = isClaudeCode ? 180 : isAntigravity ? 160 : 94;
            int pillW = isClaudeCode ? 60 : 80;
            SetBounds(sourceTitle, 2, 0, titleW, 38);
            SetBounds(planPill, pillX, 6, pillW, 26);
            int sourceHeight = currentSource == UsageSource.UstcDeepSeek ? 112 : 520;
            Rectangle targetPanel = new Rectangle(ScaleLogical(ContentInset), ScaleLogical(102),
                ScaleLogical(ContentWidth), ScaleLogical(sourceHeight));
            if (additionalUsagePanel.Bounds != targetPanel)
            {
                additionalUsagePanel.Bounds = targetPanel;
                additionalUsagePanel.Arrange(DpiScaleFactor);
            }
        }

        private void LayoutDashboard(bool snapDock = true)
        {
            if (additionalUsagePanel == null) return;
            const int dockWidth = 238;
            SetBounds(sidebar, ContentInset, 14, dockWidth, 36);
            if (snapDock && !dockAnimating)
            {
                FinishDockAnimation();
            }

            SetBounds(historyButton, DashboardWidth - ContentInset - 156, 16, 72, 32);
            SetBounds(settingsButton, DashboardWidth - ContentInset - 80, 16, 48, 32);
            SetBounds(closeButton, DashboardWidth - ContentInset - 28, 16, 28, 32);

            SetBounds(pageHeader, ContentInset, 58, ContentWidth, 38);
            bool isCodex = currentSource == UsageSource.Codex;
            bool isAntigravity = currentSource == UsageSource.Antigravity;
            bool isClaudeCode = currentSource == UsageSource.ClaudeCode;
            int titleW = isCodex ? 92
                : isAntigravity ? 156
                : isClaudeCode ? (planPill.Visible ? 176 : 238)
                : ContentWidth - 140;
            int pillX = isClaudeCode ? 180 : isAntigravity ? 160 : 94;
            int pillW = isClaudeCode ? 60 : 80;
            SetBounds(sourceTitle, 2, 0, titleW, 38);
            SetBounds(planPill, pillX, 6, pillW, 26);
            SetBounds(trendTab, ContentWidth - 175, 3, 84, 32);
            SetBounds(ledgerTab, ContentWidth - 91, 3, 90, 32);
            SetBounds(sourceSubtitle, ContentWidth - 138, 5, 136, 28);

            SetBounds(codexPanel, ContentInset, 102, ContentWidth, 520);
            SetBounds(trendPage, 0, 0, ContentWidth, 448);
            SetBounds(ledgerPage, 0, 0, ContentWidth, 448);

            SetBounds(quotaPanel, 0, 0, ContentWidth, UsageCardControl.RowHeight + 2);
            SetBounds(chartCard, 0, 132, ContentWidth, 276);
            SetBounds(chartTitleLabel, 14, 11, 200, 24);
            SetBounds(activity, 14, 38, ContentWidth - 28, 194);
            SetBounds(statusBanner, 0, 415, ContentWidth, 32);

            SetBounds(totalsPanel, 0, 0, ContentWidth, 98);
            SetBounds(detailsPanel, 0, 108, ContentWidth, 336);
            SetBounds(currencyButton, ContentWidth - 142, 12, 126, 30);

            SetBounds(statusLabel, 2, 457, ContentWidth - 4, 21);
            const int actionsY = 483;
            SetBounds(statusButton, 0, actionsY, 86, 34);
            SetBounds(dashboardButton, 92, actionsY, 86, 34);
            SetBounds(modelUsageButton, 184, actionsY, 82, 34);
            SetBounds(repairButton, 184, actionsY, 82, 34);
            SetBounds(refreshButton, ContentWidth - 88, actionsY, 88, 34);

            int sourceHeight = currentSource == UsageSource.UstcDeepSeek ? 112 : 520;
            SetBounds(additionalUsagePanel, ContentInset, 102, ContentWidth, sourceHeight);
            additionalUsagePanel.Arrange(DpiScaleFactor);
            ApplyQuotaCardLayout();
            SyncPageTabThumb(false);
            SyncChartRangeThumb(false);
            SyncLiveStyleThumb(false);
        }

        private void SetBounds(Control control, int x, int y, int width, int height)
        {
            control.Bounds = new Rectangle(ScaleLogical(x), ScaleLogical(y), ScaleLogical(width), ScaleLogical(height));
        }

        internal void RequestSettingsForTesting()
        {
            RequestSettings();
        }

        private void RequestSettings()
        {
            EventHandler handler = SettingsRequested;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                const int CsDropShadow = 0x00020000;
                CreateParams parameters = base.CreateParams;
                parameters.ClassStyle |= CsDropShadow;
                return parameters;
            }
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
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int logicalWidth = UiDrawing.LogicalWidth(this);
            int logicalHeight = UiDrawing.LogicalHeight(this);
            Rectangle borderBounds = new Rectangle(0, 0, logicalWidth - 1, logicalHeight - 1);
            using (GraphicsPath borderPath = UiDrawing.RoundedRectangle(
                borderBounds, systemRoundedCorners ? 8 : 22))
            using (Pen border = new Pen(UiColors.Border))
            {
                e.Graphics.DrawPath(border, borderPath);
            }
        }

        public void ShowNearTray()
        {
            Screen screen = Screen.FromPoint(Cursor.Position);
            PrepareForScreen(screen);
            Rectangle workArea = screen.WorkingArea;
            Location = new Point(
                Math.Max(workArea.Left + 8, workArea.Right - Width - 12),
                Math.Max(workArea.Top + 8, workArea.Bottom - Height - 12));

            bool wasVisible = Visible;
            if (!wasVisible) ShowWithPopoverEntrance(8);
            WindowState = FormWindowState.Normal;
            BringToFront();
            Activate();
            if (!wasVisible)
            {
                if (currentSource == UsageSource.Codex) ReplayCodexEntrance();
                else if (currentSource == UsageSource.Antigravity || currentSource == UsageSource.ClaudeCode)
                    additionalUsagePanel.ReplayEntrance();
            }
        }

        public void ShowNearAnchor(Rectangle anchor)
        {
            Screen screen = Screen.FromRectangle(anchor);
            PrepareForScreen(screen);
            Rectangle workArea = screen.WorkingArea;
            int left = anchor.Left - Width - 14;
            if (left < workArea.Left + 8) left = anchor.Right + 14;
            left = Math.Max(workArea.Left + 8, Math.Min(left, workArea.Right - Width - 8));
            int top = Math.Max(workArea.Top + 8, Math.Min(anchor.Bottom - Height, workArea.Bottom - Height - 8));
            Location = new Point(left, top);

            bool wasVisible = Visible;
            if (!wasVisible) ShowWithPopoverEntrance(8);
            WindowState = FormWindowState.Normal;
            BringToFront();
            Activate();
            if (!wasVisible)
            {
                if (currentSource == UsageSource.Codex) ReplayCodexEntrance();
                else if (currentSource == UsageSource.Antigravity || currentSource == UsageSource.ClaudeCode)
                    additionalUsagePanel.ReplayEntrance();
            }
        }

        public void ToggleNearTray()
        {
            if (Visible) Hide();
            else ShowNearTray();
        }

        public void SetLoading(bool loading)
        {
            refreshButton.Enabled = !loading;
            if (repairButton.Visible) repairButton.Enabled = !loading;
            refreshButton.DisplayText = loading ? "同步中…" : "↻  刷新";
            if (loading && currentSnapshot == null)
            {
                statusBanner.SetLoading();
                statusLabel.ForeColor = UiColors.Muted;
                statusLabel.Text = "正在通过 Codex 本地接口读取额度…";
            }
        }

        public void SetRepairing(bool repairing)
        {
            if (repairing) repairButton.Visible = true;
            repairButton.Enabled = !repairing;
            repairButton.DisplayText = repairing ? "检测中…" : "连接帮助";
            refreshButton.Enabled = !repairing;
        }

        public void SetCurrencyLoading(bool loading)
        {
            currencyButton.Enabled = !loading;
            if (loading) currencyButton.DisplayText = "正在读取汇率…";
            if (additionalUsagePanel != null) additionalUsagePanel.SetCurrencyLoading(loading);
        }

        public void SetCurrencyState(CurrencyDisplayState state)
        {
            CurrencyDisplayState safe = state ?? new CurrencyDisplayState();
            totalsPanel.SetCurrency(safe);
            detailsPanel.SetCurrency(safe);
            currencyButton.Enabled = true;
            currencyButton.DisplayText = safe.ShowCny && safe.UsdToCnyRate.HasValue
                ? "¥ CNY  ·  " + safe.UsdToCnyRate.Value.ToString("0.00")
                : "$ USD  ·  换算";
            if (additionalUsagePanel != null) additionalUsagePanel.SetCurrencyState(safe);
        }

        public void ShowTransientStatus(string message, bool isError)
        {
            statusLabel.ForeColor = isError ? UiColors.Warning : UiColors.Success;
            statusLabel.Text = Shorten(message, 64);
        }

        public void ShowSnapshot(UsageSnapshot snapshot, string refreshError)
        {
            if (snapshot == null)
            {
                ShowError(refreshError);
                return;
            }

            snapshot.NormalizeQuotaWindows();
            currentSnapshot = snapshot;
            ApplyQuotaCardLayout();
            primaryCard.SetWindow(snapshot.Primary);
            secondaryCard.SetWindow(snapshot.Secondary);
            if (currentSource == UsageSource.Codex) UpdateHeaderPlanPill();
            totalsPanel.SetSnapshot(snapshot);
            detailsPanel.SetSnapshot(snapshot);
            activity.SetSnapshot(snapshot);
            modelUsageButton.Enabled = HasModelUsage(snapshot);

            bool stale = snapshot.IsStale || !string.IsNullOrWhiteSpace(refreshError);
            if (!stale)
            {
                quotaChartDirty = true;
                LoadQuotaChart();
            }
            SetRepairVisibility(NeedsRepair(refreshError));
            statusBanner.SetSnapshot(snapshot, stale);
            bool hasFetched = snapshot.FetchedAtUtc != default(DateTime);
            if (stale)
            {
                statusLabel.ForeColor = UiColors.Warning;
                statusLabel.Text = string.IsNullOrWhiteSpace(refreshError)
                    ? (hasFetched ? DisplayFormatting.FormatFetched(snapshot.FetchedAtUtc) : "等待连接到 Codex 桌面版")
                    : "刷新失败 · " + Shorten(refreshError, 46);
            }
            else
            {
                statusLabel.ForeColor = UiColors.Muted;
                statusLabel.Text = hasFetched
                    ? DisplayFormatting.FormatFetched(snapshot.FetchedAtUtc)
                    : "等待连接到 Codex 桌面版";
            }
        }

        public void ShowError(string message)
        {
            statusBanner.SetError(message);
            statusLabel.ForeColor = UiColors.Danger;
            statusLabel.Text = string.IsNullOrWhiteSpace(message)
                ? "暂时无法读取用量。"
                : Shorten(message, 64);
            if (currentSource == UsageSource.Codex) planPill.SetValue("--", Color.FromArgb(100, 116, 139));
            SetRepairVisibility(NeedsRepair(message));
            if (currentSnapshot == null)
            {
                primaryCard.SetWindow(null);
                secondaryCard.SetWindow(null);
                totalsPanel.SetSnapshot(null);
                detailsPanel.SetSnapshot(null);
                activity.SetSnapshot(null);
                modelUsageButton.Enabled = false;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (countdownTimer != null) countdownTimer.Dispose();
                UiMotionHub.Unregister(dockWidths);
                if (dockThumbChrome != null) dockThumbChrome.Dispose();
                if (pageTabChrome != null) pageTabChrome.Dispose();
                if (chartRangeChrome != null) chartRangeChrome.Dispose();
                if (liveStyleChrome != null) liveStyleChrome.Dispose();
                sourceToolTip.Dispose();
            }
            base.Dispose(disposing);
        }

        private void ApplyQuotaCardLayout()
        {
            if (primaryCard == null || secondaryCard == null) return;
            bool weeklyOnly = IsWeeklyOnly();
            primaryCard.Visible = !weeklyOnly;
            tpsRange.Visible = tokenRange.Visible = weeklyRange.Visible = !ledgerSelected;
            sessionRange.Visible = !ledgerSelected && !weeklyOnly;
            UpdateLiveStyleVisibility();
            if (weeklyOnly && activity.Period == UsageChartPeriod.SessionQuota)
            {
                SelectChartPeriod(UsageChartPeriod.WeeklyQuota);
            }

            int width = UiDrawing.LogicalWidth(quotaPanel);
            int half = (width - BentoGap) / 2;
            SetBounds(primaryCard, 0, 0, half, UsageCardControl.RowHeight);
            SetBounds(secondaryCard, weeklyOnly ? 0 : half + BentoGap, 0,
                weeklyOnly ? width : width - half - BentoGap, UsageCardControl.RowHeight);

            int cardWidth = UiDrawing.LogicalWidth(chartCard);
            int cardHeight = UiDrawing.LogicalHeight(chartCard);
            int segY = cardHeight - 39;
            int segInnerWidth = cardWidth - 28;
            int segCount = weeklyOnly ? 3 : 4;
            int segW = segInnerWidth / segCount;
            SetBounds(tpsRange, 14, segY, segW, 28);
            SetBounds(tokenRange, 14 + segW, segY, segW, 28);
            if (weeklyOnly)
            {
                SetBounds(weeklyRange, 14 + segW * 2, segY, segInnerWidth - segW * 2, 28);
            }
            else
            {
                SetBounds(sessionRange, 14 + segW * 2, segY, segW, 28);
                SetBounds(weeklyRange, 14 + segW * 3, segY, segInnerWidth - segW * 3, 28);
            }

            for (int index = 0; index < liveStyleTabs.Length; index++)
            {
                liveStyleTabs[index].VisualStyle = GlyphButtonStyle.Segment;
                SetBounds(liveStyleTabs[index], cardWidth - 14 - 144 + index * 48, 11, 48, 24);
            }

            chartCard.Invalidate();
        }

        private static int HighestUsage(UsageSnapshot snapshot)
        {
            int highest = 0;
            if (snapshot.Primary != null) highest = Math.Max(highest, snapshot.Primary.UsedPercent);
            if (snapshot.Secondary != null) highest = Math.Max(highest, snapshot.Secondary.UsedPercent);
            return highest;
        }

        private static string Shorten(string value, int maximumLength)
        {
            string normalized = value.Replace("\r", " ").Replace("\n", " ").Trim();
            return normalized.Length > maximumLength
                ? normalized.Substring(0, maximumLength) + "…"
                : normalized;
        }

        private static bool NeedsRepair(string message)
        {
            if (string.IsNullOrWhiteSpace(message)) return false;
            return message.IndexOf("Windows 桌面版", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("未找到 Codex", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("Windows 保护", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("无法启动", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("尚未登录", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("过旧", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void SetRepairVisibility(bool visible)
        {
            repairButton.Visible = visible;
            repairButton.Enabled = visible;
            repairButton.DisplayText = "连接帮助";
            modelUsageButton.Visible = !visible;
        }

        private static bool HasModelUsage(UsageSnapshot snapshot)
        {
            return snapshot != null &&
                snapshot.LocalTokenUsage != null &&
                snapshot.LocalTokenUsage.ModelUsage != null &&
                snapshot.LocalTokenUsage.ModelUsage.Count > 0;
        }

        private void DragWindow(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            ReleaseCapture();
            SendMessage(Handle, WmNclButtonDown, new IntPtr(HtCaption), IntPtr.Zero);
        }

        private void OpenUrl(string url)
        {
            if (TryOpenUrl(url)) return;
            statusLabel.ForeColor = UiColors.Warning;
            statusLabel.Text = "无法打开链接，请检查默认浏览器设置。";
        }

        internal static bool TryOpenUrl(string url)
        {
            try
            {
                ProcessStartInfo info = new ProcessStartInfo();
                info.FileName = url;
                info.UseShellExecute = true;
                Process.Start(info);
                return true;
            }
            catch { return false; }
        }

        private void UpdateRoundedRegion()
        {
            if (Width <= 0 || Height <= 0) return;

            if (systemRoundedCorners)
            {
                Region previousRegion = Region;
                if (previousRegion != null)
                {
                    Region = null;
                    previousRegion.Dispose();
                }
                return;
            }

            using (GraphicsPath path = UiDrawing.RoundedRectangle(
                new Rectangle(0, 0, Width, Height), ScaleLogical(22)))
            {
                Region oldRegion = Region;
                Region = new Region(path);
                if (oldRegion != null) oldRegion.Dispose();
            }
        }

        protected override void OnDpiScaleChanged()
        {
            FinishDockAnimation();
            LayoutDashboard();
            UpdateRoundedRegion();
            base.OnDpiScaleChanged();
        }
    }
}
