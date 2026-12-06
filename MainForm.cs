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
        internal const int DashboardWidth = 560;
        internal const int DashboardHeight = 696;
        internal const int DockExpandedWidth = 106;
        internal const int DockCollapsedWidth = 34;
        private const int DockGap = 4;
        private const int DockInset = 0;
        private const int DockSourceCount = 5;
        private const int ContentInset = 14;
        private const int ContentWidth = DashboardWidth - ContentInset * 2;
        private const int BentoGap = 10;
        private const int BodyTop = 94;
        private const int BodyHeight = 590;
        private const int WmNclButtonDown = 0xA1;
        private const int HtCaption = 0x2;

        // Fixed capsule widths for the 5-provider row (sum + 4*4px gaps = 532px = ContentWidth)
        private static readonly int[] DockPillWidths = { 84, 90, 114, 120, 108 };

        private readonly PillLabelControl planPill;
        private readonly UsageDetailsControl totalsPanel;
        private readonly UsageDetailsControl detailsPanel;
        private readonly GlassLabel statusLabel;
        private readonly GlyphButtonControl refreshButton;
        private readonly GlyphButtonControl currencyButton;
        private readonly GlyphButtonControl repairButton;
        private readonly GlyphButtonControl modelUsageButton;
        private readonly GlyphButtonControl settingsButton;
        private readonly GlyphButtonControl historyButton;
        private readonly GlyphButtonControl pinButton;
        private readonly GlyphButtonControl closeButton;
        private readonly GlassQuotaHeroCard quotaHeroCard;
        private readonly GlassAccountCard accountCard;
        private readonly GlassCostSparklineCard costSparklineCard;
        private readonly GlassHeatmapControl heatmapControl;
        private readonly Timer countdownTimer;
        private readonly Panel sidebar;
        private readonly Panel codexPanel;
        private readonly Panel pageHeader;
        private readonly Panel trendPage;
        private readonly Panel ledgerPage;
        private readonly SurfacePanel chartCard;
        private readonly GlassLabel chartTitleLabel;
        private readonly GlassLabel sourceTitle;
        private readonly GlyphButtonControl statusButton;
        private readonly GlyphButtonControl dashboardButton;
        private readonly GlyphButtonControl trendTab;
        private readonly GlyphButtonControl ledgerTab;
        private readonly GlyphButtonControl heatmapRange;
        private readonly GlyphButtonControl tpsRange;
        private readonly GlyphButtonControl sessionRange;
        private readonly GlyphButtonControl weeklyRange;
        private readonly GlyphButtonControl[] liveStyleTabs = new GlyphButtonControl[3];
        private readonly UsageActivityControl activity;
        private readonly AdditionalUsagePanel additionalUsagePanel;
        private readonly UsageSourceButton[] sourceButtons = new UsageSourceButton[DockSourceCount];
        private readonly ToolTip sourceToolTip = new ToolTip();
        private readonly QuotaHistory quotaHistory;
        private readonly AnimatedSegmentChrome pageTabChrome;
        private readonly AnimatedSegmentChrome chartRangeChrome;
        private readonly AnimatedSegmentChrome liveStyleChrome;
        private readonly AnimatedSegmentChrome dockThumbChrome;
        private bool dockAnimating;
        private bool additionalHandlesWarmed;
        private int suppressDeactivateUntilTick;
        private UsageSource currentSource;
        private UsageSnapshot currentSnapshot;
        private bool systemRoundedCorners;
        private bool ledgerSelected;
        private bool heatmapSelected = true;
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
                    !heatmapSelected && activity.Period == UsageChartPeriod.LiveTps;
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

        public UsageSnapshot BuildGeminiWebUsageSnapshot()
        {
            UsageSnapshot cached = GeminiWebQuota.Default.Load();
            UsageSnapshot panel = additionalUsagePanel == null ? null : additionalUsagePanel.CurrentGeminiWebQuota;
            if (cached != null && (panel == null || cached.FetchedAtUtc >= panel.FetchedAtUtc))
                return cached;
            return panel;
        }

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(
            IntPtr handle, int message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool RedrawWindow(
            IntPtr handle, IntPtr updateRect, IntPtr updateRegion, uint flags);

        private const uint RdwUpdateNow = 0x0100u;
        private const uint RdwAllChildren = 0x0080u;

        protected override bool DrawGlassOuterRim { get { return false; } }

        public MainForm(QuotaHistory quotaHistory = null)
        {
            this.quotaHistory = quotaHistory;
            UseGlassBackdrop = true;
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

            // --- Row 1: Top Utility Bar ---
            historyButton = new GlyphButtonControl("用量历史", false)
            {
                IconKind = "menu",
                VisualStyle = GlyphButtonStyle.GlassPill,
                Font = new Font("Microsoft YaHei UI", 9.4f, FontStyle.Regular),
                AccessibleDescription = "打开每日用量、会话排行与额度趋势"
            };
            historyButton.Click += delegate
            {
                EventHandler handler = UsageHistoryRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            Controls.Add(historyButton);

            sourceTitle = CreateLabel(this, "Codex", Rectangle.Empty, 11.8f, true);
            sourceTitle.AccessibleName = "当前用量来源 · Codex";

            planPill = new PillLabelControl { Visible = false };
            Controls.Add(planPill);

            pageHeader = new SurfacePanel { ShowTopRule = false, BackColor = UiColors.Background };
            pageHeader.Paint += PaintPageHeaderChrome;
            Controls.Add(pageHeader);
            pageTabChrome = new AnimatedSegmentChrome(pageHeader, delegate
            {
                pageHeader.Invalidate();
                if (trendTab != null) trendTab.Invalidate();
                if (ledgerTab != null) ledgerTab.Invalidate();
            });

            trendTab = CreatePageTab("用量走势", delegate { SelectCodexPage(false); });
            ledgerTab = CreatePageTab("累计与估值", delegate { SelectCodexPage(true); });
            trendTab.Selected = true;
            trendTab.TabIndex = 0;
            ledgerTab.TabIndex = 1;

            pinButton = new GlyphButtonControl("置顶", false)
            {
                VisualStyle = GlyphButtonStyle.CircleIcon,
                IconKind = "pin",
                AccessibleName = "窗口置顶",
                AccessibleDescription = "切换面板是否始终置顶显示"
            };
            pinButton.Click += delegate
            {
                TopMost = !TopMost;
                pinButton.Selected = TopMost;
                sourceToolTip.SetToolTip(pinButton, TopMost ? "已置顶（点击取消）" : "置顶窗口");
            };
            sourceToolTip.SetToolTip(pinButton, "置顶窗口");
            Controls.Add(pinButton);

            closeButton = new GlyphButtonControl("×", false)
            {
                VisualStyle = GlyphButtonStyle.CircleIcon,
                IconKind = "collapse",
                AccessibleName = "关闭用量面板"
            };
            closeButton.Click += delegate { Hide(); };
            sourceToolTip.SetToolTip(closeButton, "收起面板");
            Controls.Add(closeButton);

            // --- Row 2: 5-Provider Liquid Glass Capsule Dock ---
            sidebar = new SurfacePanel { ShowTopRule = false, BackColor = UiColors.Background };
            sidebar.Paint += PaintProviderDock;
            Controls.Add(sidebar);
            dockThumbChrome = new AnimatedSegmentChrome(sidebar, delegate
            {
                sidebar.Invalidate();
            }, 380f, 34f);

            AddSourceButton(sidebar, UsageSource.Codex, "Codex", "ProviderCodex.png", new Rectangle(6, 6, 91, 92));
            AddSourceButton(sidebar, UsageSource.GeminiWeb, "Gemini Web", "GeminiSparkle", new Rectangle(0, 0, 64, 64));
            AddSourceButton(sidebar, UsageSource.Antigravity, "Antigravity", "ProviderAntigravity.png", new Rectangle(67, 84, 404, 372));
            AddSourceButton(sidebar, UsageSource.ClaudeCode, "Claude Code", "ProviderClaude.png", new Rectangle(4, 2, 933, 935));
            AddSourceButton(sidebar, UsageSource.UstcDeepSeek, "中科大 DeepSeek", "ProviderUstc.jpg", new Rectangle(14, 32, 624, 624));
            sourceButtons[(int)UsageSource.Codex].Selected = true;

            // --- Row 3: Codex 3-Tier Liquid Glass Bento ---
            codexPanel = new SurfacePanel { ShowTopRule = false, BackColor = UiColors.Background };
            Controls.Add(codexPanel);
            trendPage = new SurfacePanel { ShowTopRule = false, BackColor = UiColors.Background };
            ledgerPage = new SurfacePanel { ShowTopRule = false, BackColor = UiColors.Background, Visible = false };
            codexPanel.Controls.AddRange(new Control[] { trendPage, ledgerPage });

            // Tier 1: Wide Quota + Token KPI Card (left) & Account + Reset Credit Card (right)
            quotaHeroCard = new GlassQuotaHeroCard();
            accountCard = new GlassAccountCard();
            trendPage.Controls.Add(quotaHeroCard);
            trendPage.Controls.Add(accountCard);

            // Tier 2: Full-width Cost Estimate + 18-Bar Monochrome Sparkline
            costSparklineCard = new GlassCostSparklineCard();
            costSparklineCard.EstimateAuditRequested += delegate
            {
                EventHandler handler = EstimateAuditRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            costSparklineCard.CurrencyToggleRequested += delegate
            {
                EventHandler handler = CurrencyToggleRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            sourceToolTip.SetToolTip(costSparklineCard, "点击左侧查看估值对账 · 点击右侧切换 USD / CNY");
            trendPage.Controls.Add(costSparklineCard);

            // Tier 3: Full-width Token Activity Heatmap / Live TPS / 5h / 7d Glass Card
            chartCard = new SurfacePanel { ShowTopRule = false, ShowSoftCard = true, CardRadius = 16 };
            chartCard.Paint += PaintChartCardChrome;
            trendPage.Controls.Add(chartCard);

            chartRangeChrome = new AnimatedSegmentChrome(chartCard, delegate
            {
                int stripH = ScaleLogical(42);
                chartCard.Invalidate(new Rectangle(0, 0, chartCard.Width, stripH));
                if (heatmapRange != null) heatmapRange.Invalidate();
                if (tpsRange != null) tpsRange.Invalidate();
                if (sessionRange != null) sessionRange.Invalidate();
                if (weeklyRange != null) weeklyRange.Invalidate();
            });
            liveStyleChrome = new AnimatedSegmentChrome(chartCard, delegate
            {
                int stripH = ScaleLogical(42);
                chartCard.Invalidate(new Rectangle(0, 0, chartCard.Width, stripH));
                foreach (GlyphButtonControl tab in liveStyleTabs) if (tab != null) tab.Invalidate();
            });

            chartTitleLabel = CreateLabel(chartCard, "Token 活动", Rectangle.Empty, 10.8f, true);
            chartTitleLabel.CardSurface = true;
            chartTitleLabel.ForeColor = UiColors.Text;

            heatmapRange = CreateHeatmapTab("Token", "热力", "近 28 周每日 Token 活动热力图");
            tpsRange = CreateRangeTab("TPS", "近 " + UsageActivityControl.LiveChartSeconds + " 秒 Codex 实时输出速度（近 5 秒输出均速）", UsageChartPeriod.LiveTps);
            sessionRange = CreateRangeTab("5h", "近 5 小时剩余额度", UsageChartPeriod.SessionQuota);
            weeklyRange = CreateRangeTab("7d", "近 7 天剩余额度", UsageChartPeriod.WeeklyQuota);

            liveStyleTabs[0] = CreateLiveStyleTab("K 线", "每秒一根 K 线，展示近 5 秒输出均速的开/高/低/收", LiveChartStyle.Candlesticks);
            liveStyleTabs[1] = CreateLiveStyleTab("柱形", "每秒一根柱形，展示近 5 秒输出均速", LiveChartStyle.Bars);
            liveStyleTabs[2] = CreateLiveStyleTab("折线", "每秒一个采样点，展示近 5 秒输出均速", LiveChartStyle.Line);
            for (int index = 0; index < liveStyleTabs.Length; index++)
                liveStyleTabs[index].TabIndex = 7 + index;

            heatmapControl = new GlassHeatmapControl();
            chartCard.Controls.Add(heatmapControl);

            activity = new UsageActivityControl { CompactHeader = true, Visible = false };
            chartCard.Controls.Add(activity);

            SelectLiveStyle(LiveChartStyle.Candlesticks);
            SelectHeatmapMode();

            trendPage.TabIndex = ledgerPage.TabIndex = 10;
            historyButton.TabIndex = 6;

            // --- Ledger Page (Cumulative Valuation & Detailed Credits) ---
            totalsPanel = new UsageDetailsControl(true);
            totalsPanel.EstimateAuditRequested += delegate
            {
                EventHandler handler = EstimateAuditRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            ledgerPage.Controls.Add(totalsPanel);
            detailsPanel = new UsageDetailsControl(false);
            ledgerPage.Controls.Add(detailsPanel);

            currencyButton = new GlyphButtonControl("USD  ·  换算", false)
            {
                VisualStyle = GlyphButtonStyle.GlassPill,
                Font = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Regular)
            };
            currencyButton.Click += delegate
            {
                EventHandler handler = CurrencyToggleRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            detailsPanel.Controls.Add(currencyButton);

            // --- Codex Footer Bar ---
            statusLabel = CreateLabel(codexPanel, "正在准备读取…", Rectangle.Empty, 9.2f, false);
            statusLabel.ForeColor = UiColors.Muted;

            statusButton = new GlyphButtonControl("系统状态 ↗", false)
            {
                VisualStyle = GlyphButtonStyle.GlassPill,
                Font = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Regular)
            };
            statusButton.Click += delegate { OpenUrl("https://status.openai.com/"); };

            dashboardButton = new GlyphButtonControl("官方用量 ↗", false)
            {
                VisualStyle = GlyphButtonStyle.GlassPill,
                Font = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Regular)
            };
            dashboardButton.Click += delegate { OpenUrl(OfficialUsageUrl); };

            modelUsageButton = new GlyphButtonControl("模型占比", false)
            {
                VisualStyle = GlyphButtonStyle.GlassPill,
                Font = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Regular),
                Enabled = false
            };
            modelUsageButton.Click += delegate
            {
                EventHandler handler = ModelUsageRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };

            repairButton = new GlyphButtonControl("连接帮助", false)
            {
                VisualStyle = GlyphButtonStyle.GlassPill,
                Font = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Regular),
                Visible = false
            };
            repairButton.Click += delegate
            {
                EventHandler handler = RepairRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };

            refreshButton = new GlyphButtonControl("↻  刷新", false)
            {
                VisualStyle = GlyphButtonStyle.CircleIcon,
                IconKind = "refresh",
                AccessibleName = "刷新额度"
            };
            refreshButton.Click += delegate
            {
                EventHandler handler = RefreshRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            sourceToolTip.SetToolTip(refreshButton, "刷新全部模型用量");

            codexPanel.Controls.AddRange(new Control[]
            {
                statusButton, dashboardButton, modelUsageButton, repairButton, refreshButton
            });

            // --- Additional Sources Panel (Gemini Web / Antigravity / Claude Code / USTC) ---
            additionalUsagePanel = new AdditionalUsagePanel();
            additionalUsagePanel.AntigravityPlanChanged += delegate { UpdateHeaderPlanPill(); };
            additionalUsagePanel.RefreshAllModelsRequested += delegate
            {
                EventHandler handler = RefreshRequested;
                if (handler != null) handler(this, EventArgs.Empty);
                else { Task unused = additionalUsagePanel.RefreshAllModelsAsync(); }
            };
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

            // Persistent bottom-right circular glass Settings button across all 5 sources
            settingsButton = new GlyphButtonControl("设置", false)
            {
                VisualStyle = GlyphButtonStyle.CircleIcon,
                IconKind = "settings",
                AccessibleName = "设置"
            };
            settingsButton.Click += delegate { RequestSettings(); };
            sourceToolTip.SetToolTip(settingsButton, "打开设置");
            Controls.Add(settingsButton);
            settingsButton.BringToFront();

            // Drag & keyboard handling
            MouseDown += DragWindow;
            sidebar.MouseDown += HandleSidebarMouseDown;
            codexPanel.MouseDown += DragWindow;
            trendPage.MouseDown += DragWindow;
            ledgerPage.MouseDown += DragWindow;
            chartCard.MouseDown += DragWindow;
            additionalUsagePanel.MouseDown += DragWindow;
            pageHeader.MouseDown += DragWindow;
            sourceTitle.MouseDown += DragWindow;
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
                if (!ledgerSelected) quotaHeroCard.Invalidate();
                else detailsPanel.Invalidate();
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
                if (unchecked(Environment.TickCount - suppressDeactivateUntilTick) < 0) return;
                if (Visible && !TopMost && !refreshButton.Focused) Hide();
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
                ExternalDockThumb = false,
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
            bool showGeminiWeb = source == UsageSource.GeminiWeb;
            bool showAntigravity = source == UsageSource.Antigravity;
            bool showClaudeCode = source == UsageSource.ClaudeCode;
            bool showTabs = showCodex || showGeminiWeb || showAntigravity || showClaudeCode;

            SuspendLayout();
            try
            {
                AutoScrollPosition = Point.Empty;
                foreach (UsageSourceButton button in sourceButtons)
                    button.Selected = button == sourceButtons[(int)source];
                sourceTitle.Text = sourceButtons[(int)source].Text;
                sourceTitle.AccessibleName = "当前用量来源 · " + sourceButtons[(int)source].Text;
                codexPanel.Visible = showCodex;
                pageHeader.Visible = showTabs;
                trendTab.Visible = showTabs;
                ledgerTab.Visible = showTabs;
                additionalUsagePanel.SetSource(source);
                if (showGeminiWeb) additionalUsagePanel.SetGeminiWebPage(ledgerSelected);
                if (showAntigravity) additionalUsagePanel.SetAntigravityPage(ledgerSelected);
                if (showClaudeCode) additionalUsagePanel.SetClaudeCodePage(ledgerSelected);
                UpdateHeaderPlanPill();
                UpdateSourceHeaderAndBody();
                SyncPageTabThumb(false);
                pageHeader.Invalidate();
                settingsButton.BringToFront();
            }
            finally { ResumeLayout(true); }
            AnimateDockToCurrentSource(UiMotion.ShouldAnimate(sidebar));
            if (showCodex)
            {
                quotaHeroCard.ReplayEntrance();
                LoadQuotaChart();
            }
            else if (showGeminiWeb || showAntigravity || showClaudeCode)
            {
                additionalUsagePanel.ReplayRingsEntrance(45);
            }
            OnLiveChartVisibilityChanged();
        }

        private static GlassLabel CreateLabel(Control parent, string text, Rectangle bounds, float size, bool bold,
            string family = "Microsoft YaHei UI")
        {
            GlassLabel label = new GlassLabel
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
                Font = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold),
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
            ApplyChartSwitcherLayout();
            codexPanel.ResumeLayout(false);
            if (additionalUsagePanel != null)
            {
                additionalUsagePanel.SetGeminiWebPage(showLedger);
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

        private GlyphButtonControl CreateHeatmapTab(string text, string displayText, string description)
        {
            GlyphButtonControl tab = new GlyphButtonControl(text, false)
            {
                VisualCaption = displayText,
                VisualStyle = GlyphButtonStyle.Segment,
                ExternalSegmentThumb = true,
                Font = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold),
                AccessibleRole = AccessibleRole.PageTab,
                AccessibleDescription = description,
                TabIndex = 2
            };
            tab.Click += delegate { SelectHeatmapMode(); };
            chartCard.Controls.Add(tab);
            return tab;
        }

        private GlyphButtonControl CreateRangeTab(string text, string label, UsageChartPeriod period)
        {
            GlyphButtonControl tab = new GlyphButtonControl(text, false)
            {
                VisualStyle = GlyphButtonStyle.Segment,
                ExternalSegmentThumb = true,
                Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
                AccessibleRole = AccessibleRole.PageTab,
                AccessibleDescription = label
            };
            tab.Click += delegate { SelectChartPeriod(period); };
            tab.TabIndex = period == UsageChartPeriod.LiveTps ? 3 : (int)period + 4;
            chartCard.Controls.Add(tab);
            return tab;
        }

        private GlyphButtonControl CreateLiveStyleTab(string text, string label, LiveChartStyle style)
        {
            GlyphButtonControl tab = new GlyphButtonControl(text, false)
            {
                VisualStyle = GlyphButtonStyle.Segment,
                ExternalSegmentThumb = true,
                Font = new Font("Microsoft YaHei UI", 8.8f, FontStyle.Bold),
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

        private void SelectHeatmapMode()
        {
            heatmapSelected = true;
            activity.SetPeriod(UsageChartPeriod.Tokens);
            heatmapRange.Selected = true;
            tpsRange.Selected = false;
            sessionRange.Selected = false;
            weeklyRange.Selected = false;
            heatmapControl.Visible = true;
            activity.Visible = false;
            if (chartTitleLabel != null) chartTitleLabel.Text = "Token 活动";
            UpdateLiveStyleVisibility();
            SyncChartRangeThumb(true);
            chartCard.Invalidate();
            OnLiveChartVisibilityChanged();
        }

        private void SelectChartPeriod(UsageChartPeriod period)
        {
            if (period == UsageChartPeriod.Tokens)
            {
                SelectHeatmapMode();
                return;
            }
            heatmapSelected = false;
            activity.SetPeriod(period);
            heatmapRange.Selected = false;
            tpsRange.Selected = period == UsageChartPeriod.LiveTps;
            sessionRange.Selected = period == UsageChartPeriod.SessionQuota;
            weeklyRange.Selected = period == UsageChartPeriod.WeeklyQuota;
            heatmapControl.Visible = false;
            activity.Visible = true;
            if (chartTitleLabel != null)
            {
                chartTitleLabel.Text = period == UsageChartPeriod.SessionQuota ? "5 小时额度 · 剩余"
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
            float x = ledgerSelected ? 79f : 2f;
            float width = ledgerSelected ? 81f : 75f;
            pageTabChrome.SetTarget(x, width, allowAnimate);
        }

        private void GetChartRangeLayout(int cardWidth, bool weeklyOnly, out int trackX, out int trackW, out int[] xs, out int[] ws)
        {
            if (weeklyOnly)
            {
                ws = new[] { 50, 50, 44 };
                trackW = 50 + 50 + 44 + 4;
            }
            else
            {
                ws = new[] { 48, 48, 42, 42 };
                trackW = 48 + 48 + 42 + 42 + 4;
            }
            trackX = Math.Max(190, cardWidth - 16 - trackW);
            xs = new int[ws.Length];
            int cursor = trackX + 2;
            for (int i = 0; i < ws.Length; i++)
            {
                xs[i] = cursor;
                cursor += ws[i];
            }
        }

        private void SyncChartRangeThumb(bool allowAnimate)
        {
            if (chartRangeChrome == null || chartCard == null) return;
            int cardWidth = UiDrawing.LogicalWidth(chartCard);
            if (cardWidth < 200) cardWidth = ContentWidth;
            bool weeklyOnly = IsWeeklyOnly();
            int trackX, trackW;
            int[] xs, ws;
            GetChartRangeLayout(cardWidth, weeklyOnly, out trackX, out trackW, out xs, out ws);
            int index = heatmapSelected ? 0
                : activity.Period == UsageChartPeriod.LiveTps ? 1
                : weeklyOnly ? 2
                : activity.Period == UsageChartPeriod.SessionQuota ? 2 : 3;
            chartRangeChrome.SetTarget(xs[index], ws[index], allowAnimate);
        }

        private void SyncLiveStyleThumb(bool allowAnimate)
        {
            if (liveStyleChrome == null || chartCard == null) return;
            int cardWidth = UiDrawing.LogicalWidth(chartCard);
            if (cardWidth < 200) cardWidth = ContentWidth;
            int trackX, trackW;
            int[] xs, ws;
            GetChartRangeLayout(cardWidth, IsWeeklyOnly(), out trackX, out trackW, out xs, out ws);
            int styleTrackX = Math.Max(164, trackX - 8 - 142);
            int index = activity.LiveStyle == LiveChartStyle.Candlesticks ? 0
                : activity.LiveStyle == LiveChartStyle.Bars ? 1 : 2;
            liveStyleChrome.SetTarget(styleTrackX + 2 + index * 46, 46f, allowAnimate);
        }

        private static float DockPillX(int index)
        {
            float x = DockInset;
            for (int i = 0; i < index && i < DockPillWidths.Length; i++)
                x += DockPillWidths[i] + DockGap;
            return x;
        }

        private void HandleSidebarMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            float scale = Math.Max(1f, DpiScaleFactor);
            float lx = e.X / scale;
            for (int i = 0; i < DockPillWidths.Length; i++)
            {
                float px = DockPillX(i);
                if (lx >= px && lx <= px + DockPillWidths[i])
                {
                    ShowSource((UsageSource)i);
                    return;
                }
            }
            DragWindow(sender, e);
        }

        private void ApplySettledDockButtonBounds()
        {
            sidebar.SuspendLayout();
            try
            {
                for (int i = 0; i < sourceButtons.Length; i++)
                {
                    int x = (int)Math.Round(DockPillX(i));
                    int w = DockPillWidths[i];
                    Rectangle target = new Rectangle(ScaleLogical(x), ScaleLogical(1), ScaleLogical(w), ScaleLogical(34));
                    if (sourceButtons[i].Bounds != target) sourceButtons[i].Bounds = target;
                }
            }
            finally { sidebar.ResumeLayout(false); }
        }

        private void AnimateDockToCurrentSource(bool allowAnimate)
        {
            int active = (int)currentSource;
            float targetX = DockPillX(active);
            float targetW = DockPillWidths[active];
            if (!allowAnimate)
            {
                FinishDockAnimation();
                return;
            }
            dockThumbChrome.SetTargetExternal(targetX, targetW, false);
            dockAnimating = true;
            sidebar.SuspendLayout();
            try
            {
                for (int i = 0; i < sourceButtons.Length; i++)
                    if (sourceButtons[i] != null && sourceButtons[i].Visible) sourceButtons[i].Visible = false;
            }
            finally { sidebar.ResumeLayout(false); }
            UiMotionHub.Register(dockThumbChrome, sidebar, StepDockGlide);
            sidebar.Invalidate();
        }

        private void FinishDockAnimation()
        {
            UiMotionHub.Unregister(dockThumbChrome);
            dockAnimating = false;
            int active = (int)currentSource;
            dockThumbChrome.SetTargetExternal(DockPillX(active), DockPillWidths[active], true);
            ApplySettledDockButtonBounds();
            for (int i = 0; i < sourceButtons.Length; i++)
                if (sourceButtons[i] != null && !sourceButtons[i].Visible) sourceButtons[i].Visible = true;
            sidebar.Invalidate();
        }

        private bool StepDockGlide(float dt)
        {
            if (IsDisposed || Disposing || sidebar.IsDisposed || !UiMotion.ShouldAnimate(sidebar))
            {
                FinishDockAnimation();
                return false;
            }
            bool moving = dockThumbChrome.StepExternal(dt);
            if (!moving)
            {
                FinishDockAnimation();
                return false;
            }
            sidebar.Invalidate();
            return true;
        }

        private void ReplayCodexEntrance()
        {
            if (!UiMotion.ShouldAnimate(this)) return;
            quotaHeroCard.ReplayEntrance();
            if (!heatmapSelected) activity.ReplayReveal();
        }

        private void UpdateLiveStyleVisibility()
        {
            bool show = !ledgerSelected && !heatmapSelected && activity.Period == UsageChartPeriod.LiveTps;
            foreach (GlyphButtonControl tab in liveStyleTabs)
            {
                tab.Visible = show;
                if (show) tab.BringToFront();
            }
            if (chartTitleLabel != null) chartTitleLabel.Visible = true;
            if (chartCard != null) chartCard.Invalidate();
        }

        private void PaintProviderDock(object sender, PaintEventArgs e)
        {
            if (!dockAnimating) return;
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(sidebar, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int h = UiDrawing.LogicalHeight(sidebar);
            int active = (int)currentSource;

            // Compute gliding active capsule first and clip it out of inactive slots so glass alpha never doubles
            RectangleF thumb = dockThumbChrome.CurrentThumb(1, h - 2);
            RectangleF thumbPill = new RectangleF(thumb.X + 1f, thumb.Y + 1f, Math.Max(4f, thumb.Width - 2f), Math.Max(4f, thumb.Height - 2f));
            float thumbRadius = Math.Min(thumbPill.Width, thumbPill.Height) * 0.5f;
            using (GraphicsPath thumbPath = UiDrawing.RoundedRectangleF(thumbPill, thumbRadius))
            {
                GraphicsState slotState = e.Graphics.Save();
                e.Graphics.SetClip(thumbPath, CombineMode.Exclude);
                for (int i = 0; i < sourceButtons.Length; i++)
                {
                    RectangleF slot = new RectangleF(DockPillX(i) + 1f, 2f, DockPillWidths[i] - 2f, h - 4f);
                    UiDrawing.DrawGlassCapsule(e.Graphics, slot, false, false, false);
                }
                e.Graphics.Restore(slotState);
            }

            // Paint the gliding luminous active Liquid Glass capsule once over clean backdrop
            UiDrawing.DrawGlassCapsule(e.Graphics, thumbPill, true, false, false);

            // Paint icons + labels cleanly on top (drawOwnPill=false so capsules are never double-painted)
            for (int i = 0; i < sourceButtons.Length; i++)
            {
                if (sourceButtons[i] != null)
                {
                    sourceButtons[i].PaintDockContent(
                        e.Graphics, sidebar, new RectangleF(DockPillX(i), 1f, DockPillWidths[i], h - 2f),
                        i == active, false, false, false, true);
                }
            }
            e.Graphics.Restore(state);
        }

        private void PaintPageHeaderChrome(object sender, PaintEventArgs e)
        {
            if (!pageHeader.Visible) return;
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(pageHeader, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int w = UiDrawing.LogicalWidth(pageHeader);
            int h = UiDrawing.LogicalHeight(pageHeader);
            pageTabChrome.Paint(e.Graphics, new Rectangle(0, 1, Math.Max(4, w - 1), Math.Max(4, h - 2)), 13, 11);
            e.Graphics.Restore(state);
        }

        private void PaintChartCardChrome(object sender, PaintEventArgs e)
        {
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(chartCard, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int w = UiDrawing.LogicalWidth(chartCard);
            bool weeklyOnly = IsWeeklyOnly();
            int trackX, trackW;
            int[] xs, ws;
            GetChartRangeLayout(w, weeklyOnly, out trackX, out trackW, out xs, out ws);
            chartRangeChrome.Paint(e.Graphics, new Rectangle(trackX, 11, trackW, 28), 14, 12);

            if (!ledgerSelected && !heatmapSelected && activity.Period == UsageChartPeriod.LiveTps && w > 240)
            {
                int styleTrackX = Math.Max(164, trackX - 8 - 142);
                liveStyleChrome.Paint(e.Graphics, new Rectangle(styleTrackX, 11, 142, 28), 14, 12);
            }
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

        public Task RefreshAdditionalSourcesAsync()
        {
            return additionalUsagePanel == null
                ? Task.FromResult(0)
                : additionalUsagePanel.RefreshAllModelsAsync();
        }

        internal void WarmForInstantOpen(Screen screen)
        {
            if (IsDisposed || Disposing) return;
            PrepareForScreen(screen ?? Screen.PrimaryScreen);
            if (!additionalHandlesWarmed)
            {
                CreateChildHandles(this);
                additionalHandlesWarmed = true;
                for (int i = 0; i < sourceButtons.Length; i++)
                    if (sourceButtons[i] != null) sourceButtons[i].WarmDockIcon(sidebar);
                WarmPaintPipeline();
            }
        }

        private void WarmPaintPipeline()
        {
            try
            {
                WarmControlPaint(historyButton);
                WarmControlPaint(planPill);
                if (sourceButtons.Length > 0) WarmControlPaint(sourceButtons[0]);
                WarmControlPaint(quotaHeroCard);
                WarmControlPaint(accountCard);
                WarmControlPaint(costSparklineCard);
                WarmControlPaint(heatmapControl);
            }
            catch { }
        }

        private static void WarmControlPaint(Control control)
        {
            if (control == null || control.IsDisposed || !control.IsHandleCreated) return;
            int w = Math.Max(4, Math.Min(64, control.Width));
            int h = Math.Max(4, Math.Min(64, control.Height));
            using (Bitmap scratch = new Bitmap(w, h))
            using (Graphics g = Graphics.FromImage(scratch))
            {
                System.Reflection.MethodInfo onPaint = typeof(Control).GetMethod(
                    "OnPaint",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (onPaint != null)
                {
                    using (PaintEventArgs args = new PaintEventArgs(g, new Rectangle(0, 0, w, h)))
                        onPaint.Invoke(control, new object[] { args });
                }
            }
        }

        private void FlushInitialPaint()
        {
            if (IsDisposed || Disposing || !IsHandleCreated || !Visible) return;
            RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, RdwUpdateNow | RdwAllChildren);
        }

        private void UpdateHeaderPlanPill()
        {
            if (currentSource == UsageSource.Codex)
            {
                if (currentSnapshot != null && !string.IsNullOrWhiteSpace(currentSnapshot.PlanType))
                {
                    planPill.Visible = true;
                    Color accent = currentSnapshot.Primary == null && currentSnapshot.Secondary == null
                        ? UiColors.Accent : UiDrawing.UsageColor(HighestUsage(currentSnapshot));
                    planPill.SetValue(currentSnapshot.PlanType, accent);
                }
                else
                {
                    planPill.Visible = false;
                }
                PositionHeaderTitleAndPlanPill();
                return;
            }
            if (currentSource == UsageSource.GeminiWeb)
            {
                UsageSnapshot gw = additionalUsagePanel == null ? null : additionalUsagePanel.CurrentGeminiWebQuota;
                if (gw != null && !string.IsNullOrWhiteSpace(gw.PlanType))
                {
                    planPill.Visible = true;
                    Color accent = gw.Primary == null && gw.Secondary == null
                        ? UiColors.Accent : UiDrawing.UsageColor(HighestUsage(gw));
                    planPill.SetValue(gw.PlanType, accent);
                }
                else
                {
                    planPill.Visible = false;
                }
                PositionHeaderTitleAndPlanPill();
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
                PositionHeaderTitleAndPlanPill();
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
                PositionHeaderTitleAndPlanPill();
                return;
            }
            if (currentSource == UsageSource.UstcDeepSeek)
            {
                planPill.Visible = true;
                planPill.SetValue("待接入", UiColors.Muted);
                PositionHeaderTitleAndPlanPill();
                return;
            }
            planPill.Visible = false;
            PositionHeaderTitleAndPlanPill();
        }

        private void PositionHeaderTitleAndPlanPill()
        {
            if (sourceTitle == null || planPill == null) return;
            bool hasTabs = currentSource != UsageSource.UstcDeepSeek;
            int maxRight = hasTabs ? 308 : (DashboardWidth - ContentInset - 72);
            int startX = 108;
            int measuredTitleW = UiDrawing.MeasureCrispText(sourceTitle.Text ?? string.Empty, "Microsoft YaHei UI", 11.8f, FontStyle.Bold).Width + 4;
            int desiredPillW = planPill.Visible ? Math.Min(122, planPill.MeasureRequiredWidth()) : 0;
            int minPillRoom = planPill.Visible ? Math.Min(desiredPillW, 88) + 6 : 0;
            int maxTitleW = Math.Max(60, maxRight - startX - minPillRoom);
            int titleW = Math.Max(46, Math.Min(maxTitleW, measuredTitleW));
            int pillW = planPill.Visible ? Math.Max(50, Math.Min(desiredPillW, maxRight - startX - titleW - 6)) : 0;
            SetBounds(sourceTitle, startX, 12, titleW, 30);
            if (planPill.Visible)
                SetBounds(planPill, startX + titleW + 6, 14, pillW, 26);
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
                heatmapSelected || !Visible || currentSource != UsageSource.Codex ||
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

        internal void ConfigureGeminiWebForTesting(
            Func<UsageSnapshot> loadOverride,
            Func<System.Threading.CancellationToken, Task<UsageSnapshot>> refreshOverride,
            Func<DateTime, DateTime, List<QuotaHistorySample>> historyOverride)
        {
            additionalUsagePanel.ConfigureGeminiWebForTesting(loadOverride, refreshOverride, historyOverride);
        }

        internal void SetGeminiWebPreviewForTesting(
            UsageSnapshot quota,
            IList<QuotaHistorySample> quotaHistorySamples = null,
            DateTime? quotaHistoryUntilUtc = null,
            Func<System.Threading.CancellationToken, Task<UsageSnapshot>> refreshOverride = null,
            Func<UsageSnapshot> loadOverride = null,
            Func<DateTime, DateTime, List<QuotaHistorySample>> historyOverride = null)
        {
            additionalUsagePanel.SetGeminiWebPreviewForTesting(
                quota, quotaHistorySamples, quotaHistoryUntilUtc, refreshOverride, loadOverride, historyOverride);
            UpdateHeaderPlanPill();
        }

        internal Task TriggerAdditionalRefreshForTestingAsync()
        {
            return additionalUsagePanel.TriggerRefreshForTestingAsync();
        }

        internal void PollGeminiWebCacheForTesting()
        {
            additionalUsagePanel.PollGeminiWebCacheForTesting();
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
            PositionHeaderTitleAndPlanPill();
            int sourceHeight = currentSource == UsageSource.UstcDeepSeek ? 128 : BodyHeight;
            Rectangle targetPanel = new Rectangle(ScaleLogical(ContentInset), ScaleLogical(BodyTop),
                ScaleLogical(ContentWidth), ScaleLogical(sourceHeight));
            if (additionalUsagePanel.Bounds != targetPanel)
            {
                additionalUsagePanel.Bounds = targetPanel;
                additionalUsagePanel.Arrange(DpiScaleFactor);
            }
            settingsButton.BringToFront();
        }

        private void LayoutDashboard(bool snapDock = true)
        {
            if (additionalUsagePanel == null) return;

            // Row 1: Top bar
            SetBounds(historyButton, ContentInset, 12, 88, 30);
            PositionHeaderTitleAndPlanPill();
            SetBounds(pageHeader, 312, 12, 162, 30);
            SetBounds(trendTab, 2, 2, 75, 26);
            SetBounds(ledgerTab, 79, 2, 81, 26);
            SetBounds(pinButton, DashboardWidth - ContentInset - 66, 12, 30, 30);
            SetBounds(closeButton, DashboardWidth - ContentInset - 30, 12, 30, 30);

            // Row 2: 5-provider glass capsule dock
            SetBounds(sidebar, ContentInset, 50, ContentWidth, 36);
            if (snapDock && !dockAnimating)
            {
                FinishDockAnimation();
            }

            // Row 3: Codex 3-tier Liquid Glass Bento
            SetBounds(codexPanel, ContentInset, BodyTop, ContentWidth, BodyHeight);
            SetBounds(trendPage, 0, 0, ContentWidth, 544);
            SetBounds(ledgerPage, 0, 0, ContentWidth, 544);

            const int heroW = 352;
            const int heroH = 180;
            SetBounds(quotaHeroCard, 0, 0, heroW, heroH);
            SetBounds(accountCard, heroW + BentoGap, 0, ContentWidth - heroW - BentoGap, heroH);

            SetBounds(costSparklineCard, 0, heroH + BentoGap, ContentWidth, 110);

            const int chartTop = heroH + BentoGap + 110 + BentoGap; // 310
            const int chartH = 232;
            SetBounds(chartCard, 0, chartTop, ContentWidth, chartH);
            SetBounds(chartTitleLabel, 16, 12, 166, 26);
            SetBounds(heatmapControl, 16, 46, ContentWidth - 32, chartH - 56);
            SetBounds(activity, 16, 44, ContentWidth - 32, chartH - 50);

            // Ledger page
            SetBounds(totalsPanel, 0, 0, ContentWidth, 98);
            SetBounds(detailsPanel, 0, 108, ContentWidth, 426);
            SetBounds(currencyButton, ContentWidth - 148, 12, 132, 32);

            // Codex footer row (aligned cleanly with persistent settingsButton at bottom-right)
            const int footerY = 554;
            SetBounds(statusLabel, 2, footerY, 144, 30);
            SetBounds(statusButton, 150, footerY, 88, 30);
            SetBounds(dashboardButton, 244, footerY, 88, 30);
            SetBounds(modelUsageButton, 338, footerY, 84, 30);
            SetBounds(repairButton, 338, footerY, 84, 30);
            SetBounds(refreshButton, ContentWidth - 78, footerY - 2, 34, 34);

            // Persistent circular glass Settings icon button (bottom-right of MainForm)
            SetBounds(settingsButton, DashboardWidth - ContentInset - 34, BodyTop + footerY - 2, 34, 34);

            int sourceHeight = currentSource == UsageSource.UstcDeepSeek ? 128 : BodyHeight;
            SetBounds(additionalUsagePanel, ContentInset, BodyTop, ContentWidth, sourceHeight);
            additionalUsagePanel.Arrange(DpiScaleFactor);

            ApplyChartSwitcherLayout();
            SyncPageTabThumb(false);
            SyncChartRangeThumb(false);
            SyncLiveStyleThumb(false);
            settingsButton.BringToFront();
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

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            systemRoundedCorners = IsGlassBackdropActive || UiTheme.TryApplyRoundedCorners(this);
            UpdateRoundedRegion();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!additionalHandlesWarmed && Opacity > 0.01d)
            {
                additionalHandlesWarmed = true;
                for (int i = 0; i < sourceButtons.Length; i++)
                    if (sourceButtons[i] != null) sourceButtons[i].WarmDockIcon(sidebar);
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (IsGlassBackdropActive)
            {
                CompositingMode prev = e.Graphics.CompositingMode;
                e.Graphics.CompositingMode = CompositingMode.SourceCopy;
                using (SolidBrush tint = new SolidBrush(UiColors.GlassShellTint))
                    e.Graphics.FillRectangle(tint, e.ClipRectangle);
                e.Graphics.CompositingMode = prev;
                return;
            }
            Rectangle rect = ClientRectangle;
            if (rect.Width > 0 && rect.Height > 0)
            {
                using (LinearGradientBrush bg = new LinearGradientBrush(
                    rect,
                    UiTheme.IsDark ? Color.FromArgb(14, 17, 26) : Color.FromArgb(234, 239, 248),
                    UiTheme.IsDark ? Color.FromArgb(22, 27, 40) : Color.FromArgb(245, 247, 252),
                    130f))
                {
                    e.Graphics.FillRectangle(bg, e.ClipRectangle);
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int logicalWidth = UiDrawing.LogicalWidth(this);
            int logicalHeight = UiDrawing.LogicalHeight(this);
            RectangleF borderBounds = new RectangleF(0.5f, 0.5f, logicalWidth - 1.5f, logicalHeight - 1.5f);
            float radius = systemRoundedCorners ? 9f : 22f;
            using (GraphicsPath borderPath = UiDrawing.RoundedRectangleF(borderBounds, radius))
            using (LinearGradientBrush rim = new LinearGradientBrush(
                new RectangleF(0f, 0f, Math.Max(2f, logicalWidth), Math.Max(2f, logicalHeight)),
                UiTheme.IsDark ? Color.FromArgb(120, 255, 255, 255) : Color.FromArgb(225, 255, 255, 255),
                UiTheme.IsDark ? Color.FromArgb(80, 255, 255, 255) : Color.FromArgb(135, 255, 255, 255),
                48f))
            {
                ColorBlend blend = new ColorBlend
                {
                    Colors = UiTheme.IsDark
                        ? new[] { Color.FromArgb(128, 255, 255, 255), Color.FromArgb(30, 255, 255, 255), Color.FromArgb(84, 255, 255, 255) }
                        : new[] { Color.FromArgb(235, 255, 255, 255), Color.FromArgb(52, 15, 23, 42), Color.FromArgb(165, 255, 255, 255) },
                    Positions = new[] { 0f, 0.5f, 1f }
                };
                rim.InterpolationColors = blend;
                using (Pen pen = new Pen(rim, 1.25f))
                    e.Graphics.DrawPath(pen, borderPath);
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

            suppressDeactivateUntilTick = Environment.TickCount + 260;
            bool wasVisible = Visible;
            if (!wasVisible) ShowWithPopoverEntrance(8);
            if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
            BringToFront();
            Activate();
            DpiNative.ActivateWindow(Handle);
            if (!wasVisible)
            {
                FlushInitialPaint();
                if (currentSource == UsageSource.Codex) ReplayCodexEntrance();
                else if (currentSource == UsageSource.GeminiWeb ||
                    currentSource == UsageSource.Antigravity ||
                    currentSource == UsageSource.ClaudeCode)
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

            suppressDeactivateUntilTick = Environment.TickCount + 260;
            bool wasVisible = Visible;
            if (!wasVisible) ShowWithPopoverEntrance(8);
            if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
            BringToFront();
            Activate();
            DpiNative.ActivateWindow(Handle);
            if (!wasVisible)
            {
                FlushInitialPaint();
                if (currentSource == UsageSource.Codex) ReplayCodexEntrance();
                else if (currentSource == UsageSource.GeminiWeb ||
                    currentSource == UsageSource.Antigravity ||
                    currentSource == UsageSource.ClaudeCode)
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
                statusLabel.ForeColor = UiColors.Muted;
                statusLabel.Text = "正在读取 Codex 额度…";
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
            accountCard.SetCurrency(safe);
            costSparklineCard.SetCurrency(safe);
            totalsPanel.SetCurrency(safe);
            detailsPanel.SetCurrency(safe);
            currencyButton.Enabled = true;
            currencyButton.DisplayText = safe.ShowCny && safe.UsdToCnyRate.HasValue
                ? "CNY  ·  " + safe.UsdToCnyRate.Value.ToString("0.00")
                : "USD  ·  换算";
            if (additionalUsagePanel != null) additionalUsagePanel.SetCurrencyState(safe);
        }

        public void ShowTransientStatus(string message, bool isError)
        {
            statusLabel.ForeColor = isError ? UiColors.Warning : UiColors.Success;
            statusLabel.Text = Shorten(message, 42);
            sourceToolTip.SetToolTip(statusLabel, message ?? string.Empty);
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
            if (currentSource == UsageSource.Codex) UpdateHeaderPlanPill();
            ApplyChartSwitcherLayout();
            quotaHeroCard.SetSnapshot(snapshot);
            accountCard.SetSnapshot(snapshot);
            costSparklineCard.SetSnapshot(snapshot);
            heatmapControl.SetSnapshot(snapshot);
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
            bool hasFetched = snapshot.FetchedAtUtc != default(DateTime);
            if (stale)
            {
                statusLabel.ForeColor = UiColors.Warning;
                string txt = string.IsNullOrWhiteSpace(refreshError)
                    ? (hasFetched ? DisplayFormatting.FormatFetched(snapshot.FetchedAtUtc) : "等待连接到 Codex 桌面版")
                    : "刷新失败 · " + Shorten(refreshError, 32);
                statusLabel.Text = txt;
                sourceToolTip.SetToolTip(statusLabel, refreshError ?? txt);
            }
            else
            {
                statusLabel.ForeColor = UiColors.Muted;
                string txt = hasFetched
                    ? DisplayFormatting.FormatFetched(snapshot.FetchedAtUtc)
                    : "等待连接到 Codex 桌面版";
                statusLabel.Text = txt;
                sourceToolTip.SetToolTip(statusLabel, txt);
            }
        }

        public void ShowError(string message)
        {
            statusLabel.ForeColor = UiColors.Danger;
            string txt = string.IsNullOrWhiteSpace(message)
                ? "暂时无法读取用量。"
                : Shorten(message, 42);
            statusLabel.Text = txt;
            sourceToolTip.SetToolTip(statusLabel, message ?? txt);
            SetRepairVisibility(NeedsRepair(message));
            if (currentSnapshot == null)
            {
                quotaHeroCard.SetSnapshot(null);
                accountCard.SetSnapshot(null);
                costSparklineCard.SetSnapshot(null);
                heatmapControl.SetSnapshot(null);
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
                UiMotionHub.Unregister(dockThumbChrome);
                if (dockThumbChrome != null) dockThumbChrome.Dispose();
                if (pageTabChrome != null) pageTabChrome.Dispose();
                if (chartRangeChrome != null) chartRangeChrome.Dispose();
                if (liveStyleChrome != null) liveStyleChrome.Dispose();
                sourceToolTip.Dispose();
            }
            base.Dispose(disposing);
        }

        private void ApplyChartSwitcherLayout()
        {
            if (chartCard == null || heatmapRange == null) return;
            bool weeklyOnly = IsWeeklyOnly();
            heatmapRange.Visible = tpsRange.Visible = weeklyRange.Visible = !ledgerSelected;
            sessionRange.Visible = !ledgerSelected && !weeklyOnly;
            UpdateLiveStyleVisibility();
            if (weeklyOnly && !heatmapSelected && activity.Period == UsageChartPeriod.SessionQuota)
            {
                SelectChartPeriod(UsageChartPeriod.WeeklyQuota);
            }

            int cardWidth = UiDrawing.LogicalWidth(chartCard);
            if (cardWidth < 200) cardWidth = ContentWidth;
            int trackX, trackW;
            int[] xs, ws;
            GetChartRangeLayout(cardWidth, weeklyOnly, out trackX, out trackW, out xs, out ws);
            SetBounds(heatmapRange, xs[0], 12, ws[0], 26);
            SetBounds(tpsRange, xs[1], 12, ws[1], 26);
            if (weeklyOnly)
            {
                SetBounds(weeklyRange, xs[2], 12, ws[2], 26);
            }
            else
            {
                SetBounds(sessionRange, xs[2], 12, ws[2], 26);
                SetBounds(weeklyRange, xs[3], 12, ws[3], 26);
            }

            int styleTrackX = Math.Max(164, trackX - 8 - 142);
            for (int index = 0; index < liveStyleTabs.Length; index++)
            {
                liveStyleTabs[index].VisualStyle = GlyphButtonStyle.Segment;
                SetBounds(liveStyleTabs[index], styleTrackX + 2 + index * 46, 12, 46, 26);
            }

            SyncChartRangeThumb(false);
            SyncLiveStyleThumb(false);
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
            statusLabel.Text = "无法打开链接";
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
