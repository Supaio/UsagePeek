using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsagePeek
{
    internal sealed class AdditionalUsagePanel : Panel
    {
        internal const string AntigravityStatusUrl = "https://statusgator.com/services/google-antigravity";
        internal const string AntigravityOfficialUsageUrl = "https://one.google.com/ai/activity";
        internal const string AntigravityStatusTooltip = "第三方故障监测（StatusGator）";
        internal const string AntigravityOfficialUsageTooltip = "查看 Google One AI 积分明细；5 小时和 7 天订阅额度可在 Antigravity 桌面版的『设置 → 模型』查看";
        internal const string GeminiWebOfficialUsageTooltip = "打开 Gemini 官方用量页（gemini.google.com/usage），保持页面打开后点击刷新读取额度";

        private readonly GlyphButtonControl refresh;
        private readonly GlyphButtonControl antigravityStatusButton;
        private readonly GlyphButtonControl antigravityUsageButton;
        private readonly GlyphButtonControl geminiWebUsageButton;
        private readonly GlyphButtonControl antigravityModelButton;
        private readonly Label antigravitySyncLabel;
        private readonly ToolTip footerToolTip = new ToolTip();

        // Antigravity 3-tier Liquid Glass Bento pages (matching Codex UX)
        private readonly Panel agTrendPage;
        private readonly Panel agLedgerPage;
        private readonly GlassAntigravityHeroCard agHeroCard;
        private readonly GlassAccountCard agAccountCard;
        private readonly GlassCostSparklineCard agCostCard;
        private readonly SurfacePanel agChartCard;
        private readonly Label agChartTitleLabel;
        private readonly GlassHeatmapControl agHeatmap;
        private readonly UsageActivityControl agActivity;
        private readonly GlyphButtonControl agHeatmapRange;
        private readonly GlyphButtonControl agTpsRange;
        private readonly GlyphButtonControl agSessionRange;
        private readonly GlyphButtonControl agWeeklyRange;
        private readonly GlyphButtonControl[] agLiveStyleTabs = new GlyphButtonControl[3];
        private readonly GlyphButtonControl[] agGroupTabs = new GlyphButtonControl[2];
        private readonly AnimatedSegmentChrome agRangeChrome;
        private readonly AnimatedSegmentChrome agLiveStyleChrome;
        private readonly AnimatedSegmentChrome agGroupChrome;
        private const string GeminiWebSyncHint = "受 Google 同步限制，请打开 Gemini 并进入官方用量页后刷新";
        private const string AntigravitySyncHint = "受 Google 同步限制，请打开并登录 Antigravity 桌面版后刷新";

        private readonly StatusBannerControl agStatusBanner;
        private readonly UsageDetailsControl agTotalsPanel;
        private readonly UsageDetailsControl agDetailsPanel;
        private readonly GlyphButtonControl agCurrencyButton;
        private bool agHeatmapSelected = true;

        // Claude Code 3-tier Liquid Glass Bento pages (matching Codex UX)
        private readonly Panel ccTrendPage;
        private readonly Panel ccLedgerPage;
        private readonly GlassQuotaHeroCard ccHeroCard;
        private readonly GlassAccountCard ccAccountCard;
        private readonly GlassCostSparklineCard ccCostCard;
        private readonly SurfacePanel ccChartCard;
        private readonly Label ccChartTitleLabel;
        private readonly GlassHeatmapControl ccHeatmap;
        private readonly UsageActivityControl ccActivity;
        private readonly GlyphButtonControl ccHeatmapRange;
        private readonly GlyphButtonControl ccTpsRange;
        private readonly GlyphButtonControl ccSessionRange;
        private readonly GlyphButtonControl ccWeeklyRange;
        private readonly GlyphButtonControl[] ccLiveStyleTabs = new GlyphButtonControl[3];
        private readonly AnimatedSegmentChrome ccRangeChrome;
        private readonly AnimatedSegmentChrome ccLiveStyleChrome;
        private readonly UsageDetailsControl ccTotalsPanel;
        private readonly UsageDetailsControl ccDetailsPanel;
        private readonly GlyphButtonControl ccCurrencyButton;
        private readonly RoundedButton copySetupButton;
        private bool ccHeatmapSelected = true;

        // Gemini Web Liquid Glass Bento pages (main dashboard only)
        private readonly Panel gwPage;
        private readonly Panel gwLedgerPage;
        private readonly GlassWindowQuotaCard gwPrimaryCard;
        private readonly GlassWindowQuotaCard gwSecondaryCard;
        private readonly SurfacePanel gwChartCard;
        private readonly Label gwChartTitleLabel;
        private readonly UsageActivityControl gwActivity;
        private readonly GlyphButtonControl gwSessionRange;
        private readonly GlyphButtonControl gwWeeklyRange;
        private readonly AnimatedSegmentChrome gwRangeChrome;
        private readonly StatusBannerControl gwStatusBanner;
        private readonly UsageDetailsControl gwTotalsPanel;
        private readonly UsageDetailsControl gwDetailsPanel;
        private readonly GlyphButtonControl gwCurrencyButton;
        private readonly SurfacePanel gwLedgerEmptyCard;

        // Pending / USTC card
        private readonly SurfacePanel pendingCard;

        private readonly System.Windows.Forms.Timer quotaTimer;
        private readonly System.Windows.Forms.Timer countdownTimer;
        private readonly System.Windows.Forms.Timer deferredReadTimer;
        private readonly AdditionalUsageTotals[] previousTotals = new AdditionalUsageTotals[2];
        private bool suppressVisibleRead;
        private UsageSource selectedSource;
        private AdditionalUsageSource source;
        private CancellationTokenSource pending;
        private CancellationTokenSource antigravityQuotaPending;
        private CancellationTokenSource antigravityCreditsPending;
        private CancellationTokenSource geminiWebQuotaPending;
        private SourceQuotaSnapshot lastAntigravityQuota;
        private SourceQuotaSnapshot lastClaudeCodeQuota;
        private UsageSnapshot lastGeminiWebQuota;
        private UsageSnapshot claudeCodeAccountExtras;
        private AntigravityCreditsSnapshot lastAntigravityCredits;
        private DateTime? lastAntigravityLedgerAtUtc;
        private DateTime? lastClaudeCodeLedgerAtUtc;
        private CurrencyDisplayState currentCurrency = new CurrencyDisplayState();
        private AntigravityQuotaGroup selectedQuotaGroup = AntigravityQuotaGroup.Gemini;
        private bool agLedgerSelected;
        private bool ccLedgerSelected;
        private bool gwLedgerSelected;
        private bool antigravityQuotaRendered;
        private bool claudeCodeQuotaRendered;
        private bool antigravityQuotaLoading;
        private bool antigravityCreditsLoading;
        private bool claudeCodeTotalsLoading;
        private bool geminiWebQuotaLoading;
        private bool antigravityHistoryLoading;
        private bool antigravityHistoryDirty = true;
        private bool claudeCodeHistoryLoading;
        private bool claudeCodeHistoryDirty = true;
        private bool geminiWebHistoryLoading;
        private bool geminiWebHistoryDirty = true;
        private int geminiWebHistoryGeneration;
        private bool antigravityPreviewPinned;
        private bool claudeCodePreviewPinned;
        private bool geminiWebPreviewPinned;
        private Func<UsageSnapshot> geminiWebLoadOverride;
        private Func<CancellationToken, Task<UsageSnapshot>> geminiWebRefreshOverride;
        private Func<DateTime, DateTime, List<QuotaHistorySample>> geminiWebHistoryOverride;
        private int refreshGeneration;
        private string lastObservedAgPlanType;
        private DateTime? lastObservedAgPlanAtUtc;
        private string lastObservedCcPlanType;

        public event EventHandler AntigravityPlanChanged;
        public event EventHandler CurrencyToggleRequested;
        public event EventHandler RefreshAllModelsRequested;
        public event EventHandler EstimateAuditRequested;
        public event EventHandler ModelUsageRequested;
        public event EventHandler LiveChartVisibilityChanged;

        public bool IsAntigravityLiveChartVisible
        {
            get
            {
                return Visible && selectedSource == UsageSource.Antigravity && !agLedgerSelected &&
                    !agHeatmapSelected && agActivity.Period == UsageChartPeriod.LiveTps;
            }
        }

        public bool IsClaudeCodeLiveChartVisible
        {
            get
            {
                return Visible && selectedSource == UsageSource.ClaudeCode && !ccLedgerSelected &&
                    !ccHeatmapSelected && ccActivity.Period == UsageChartPeriod.LiveTps;
            }
        }

        public SourceQuotaSnapshot CurrentAntigravityQuota { get { return lastAntigravityQuota; } }
        public SourceQuotaSnapshot CurrentClaudeCodeQuota { get { return lastClaudeCodeQuota; } }
        public AntigravityQuotaGroup SelectedAntigravityGroup { get { return selectedQuotaGroup; } }

        public AdditionalUsageTotals CurrentAntigravityTotals
        {
            get { return previousTotals[(int)AdditionalUsageSource.Antigravity]; }
        }

        public AdditionalUsageTotals CurrentClaudeCodeTotals
        {
            get { return previousTotals[(int)AdditionalUsageSource.ClaudeCode]; }
        }

        public UsageSnapshot CurrentGeminiWebQuota { get { return lastGeminiWebQuota; } }

        public AdditionalUsagePanel()
        {
            SuspendLayout();
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = UiColors.Background;
            Size = new Size(460, 520);
            Visible = false;
            Paint += PaintFooterRule;

            // --- Antigravity 3-tier Liquid Glass Bento ---
            agTrendPage = new SurfacePanel { ShowTopRule = false, BackColor = UiColors.Background, Visible = false };
            agLedgerPage = new SurfacePanel { ShowTopRule = false, BackColor = UiColors.Background, Visible = false };
            Controls.Add(agTrendPage);
            Controls.Add(agLedgerPage);

            agHeroCard = new GlassAntigravityHeroCard();
            agHeroCard.GroupSelected += delegate(object s, AntigravityQuotaGroup grp) { SelectAntigravityQuotaGroup(grp); };
            agAccountCard = new GlassAccountCard();
            agCostCard = new GlassCostSparklineCard();
            agCostCard.EstimateAuditRequested += delegate
            {
                EventHandler handler = EstimateAuditRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            agCostCard.CurrencyToggleRequested += delegate
            {
                EventHandler handler = CurrencyToggleRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            agTrendPage.Controls.Add(agHeroCard);
            agTrendPage.Controls.Add(agAccountCard);
            agTrendPage.Controls.Add(agCostCard);

            agChartCard = new SurfacePanel { ShowTopRule = false, ShowSoftCard = true, CardRadius = 16 };
            agChartCard.Paint += PaintAgChartCardChrome;
            agTrendPage.Controls.Add(agChartCard);
            agRangeChrome = new AnimatedSegmentChrome(agChartCard, delegate
            {
                InvalidateTopStrip(agChartCard, 44);
                if (agHeatmapRange != null) agHeatmapRange.Invalidate();
                if (agTpsRange != null) agTpsRange.Invalidate();
                if (agSessionRange != null) agSessionRange.Invalidate();
                if (agWeeklyRange != null) agWeeklyRange.Invalidate();
            });
            agLiveStyleChrome = new AnimatedSegmentChrome(agChartCard, delegate
            {
                InvalidateTopStrip(agChartCard, 44);
                foreach (GlyphButtonControl tab in agLiveStyleTabs) if (tab != null) tab.Invalidate();
            });
            agGroupChrome = new AnimatedSegmentChrome(agChartCard, delegate
            {
                InvalidateTopStrip(agChartCard, 44);
                foreach (GlyphButtonControl tab in agGroupTabs) if (tab != null) tab.Invalidate();
            });

            agChartTitleLabel = AddLabel(agChartCard, "Token 活动", Rectangle.Empty, 10.8f, UiColors.Text, true);
            agHeatmapRange = CreateAgHeatmapTab("Token", "热力", "近 28 周本机每日 Token 活动热力图");
            agTpsRange = CreateAgRangeTab("TPS", "近 " + UsageActivityControl.LiveChartSeconds + " 秒 Antigravity 实时输出速度（近 5 秒输出均速）", UsageChartPeriod.LiveTps);
            agSessionRange = CreateAgRangeTab("5h", "近 5 小时分组剩余额度", UsageChartPeriod.SessionQuota);
            agWeeklyRange = CreateAgRangeTab("7d", "近 7 天分组剩余额度", UsageChartPeriod.WeeklyQuota);

            agLiveStyleTabs[0] = CreateAgLiveStyleTab("K 线", "每秒一根 K 线，展示近 5 秒输出均速", LiveChartStyle.Candlesticks);
            agLiveStyleTabs[1] = CreateAgLiveStyleTab("柱形", "每秒一根柱形，展示近 5 秒输出均速", LiveChartStyle.Bars);
            agLiveStyleTabs[2] = CreateAgLiveStyleTab("折线", "每秒一个采样点，展示近 5 秒输出均速", LiveChartStyle.Line);

            agGroupTabs[0] = CreateAgGroupTab("Gemini", AntigravityQuotaGroup.Gemini);
            agGroupTabs[1] = CreateAgGroupTab("CG", AntigravityQuotaGroup.ClaudeGpt);

            agHeatmap = new GlassHeatmapControl();
            agChartCard.Controls.Add(agHeatmap);

            agActivity = new UsageActivityControl
            {
                CompactHeader = true,
                SourceLabel = "Antigravity",
                LiveEstimated = true,
                Visible = false
            };
            agChartCard.Controls.Add(agActivity);
            SelectAgLiveStyle(LiveChartStyle.Candlesticks);
            SelectAgHeatmapMode();

            agStatusBanner = new StatusBannerControl { Visible = false };
            agTrendPage.Controls.Add(agStatusBanner);

            agTotalsPanel = new UsageDetailsControl(true) { AntigravityMode = true };
            agTotalsPanel.EstimateAuditRequested += delegate
            {
                EventHandler handler = EstimateAuditRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            agLedgerPage.Controls.Add(agTotalsPanel);

            agDetailsPanel = new UsageDetailsControl(false) { AntigravityMode = true };
            agCurrencyButton = new GlyphButtonControl("USD  ·  换算", false)
            {
                VisualStyle = GlyphButtonStyle.GlassPill,
                Font = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Regular)
            };
            agCurrencyButton.Click += delegate
            {
                EventHandler handler = CurrencyToggleRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            agDetailsPanel.Controls.Add(agCurrencyButton);
            agLedgerPage.Controls.Add(agDetailsPanel);

            antigravitySyncLabel = AddLabel(this, "正在读取 Antigravity 订阅额度…", Rectangle.Empty, 9.2f, UiColors.Muted);
            footerToolTip.AutoPopDelay = 12000;
            footerToolTip.InitialDelay = 250;
            footerToolTip.ReshowDelay = 100;
            footerToolTip.ShowAlways = true;

            antigravityStatusButton = new GlyphButtonControl("系统状态 ↗", false)
            {
                VisualStyle = GlyphButtonStyle.GlassPill,
                Font = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Regular),
                Visible = false,
                AccessibleDescription = AntigravityStatusTooltip
            };
            antigravityStatusButton.Click += delegate { OpenExternalUrl(AntigravityStatusUrl); };
            footerToolTip.SetToolTip(antigravityStatusButton, AntigravityStatusTooltip);
            Controls.Add(antigravityStatusButton);

            antigravityUsageButton = new GlyphButtonControl("官方用量 ↗", false)
            {
                VisualStyle = GlyphButtonStyle.GlassPill,
                Font = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Regular),
                Visible = false,
                AccessibleDescription = AntigravityOfficialUsageTooltip
            };
            antigravityUsageButton.Click += delegate { OpenExternalUrl(AntigravityOfficialUsageUrl); };
            footerToolTip.SetToolTip(antigravityUsageButton, AntigravityOfficialUsageTooltip);
            Controls.Add(antigravityUsageButton);

            geminiWebUsageButton = new GlyphButtonControl("官方用量 ↗", false)
            {
                VisualStyle = GlyphButtonStyle.GlassPill,
                Font = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Regular),
                Visible = false,
                AccessibleDescription = GeminiWebOfficialUsageTooltip
            };
            geminiWebUsageButton.Click += delegate { OpenExternalUrl(GeminiWebQuota.UsagePageUrl); };
            footerToolTip.SetToolTip(geminiWebUsageButton, GeminiWebOfficialUsageTooltip);
            Controls.Add(geminiWebUsageButton);

            antigravityModelButton = new GlyphButtonControl("模型占比", false)
            {
                VisualStyle = GlyphButtonStyle.GlassPill,
                Font = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Regular),
                Enabled = false,
                Visible = false
            };
            antigravityModelButton.Click += delegate
            {
                EventHandler handler = ModelUsageRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            Controls.Add(antigravityModelButton);

            refresh = new GlyphButtonControl("↻  刷新", false)
            {
                VisualStyle = GlyphButtonStyle.CircleIcon,
                IconKind = "refresh",
                AccessibleName = "刷新全部来源用量"
            };
            refresh.Click += async delegate
            {
                EventHandler allHandler = RefreshAllModelsRequested;
                if (allHandler != null)
                {
                    allHandler(this, EventArgs.Empty);
                    return;
                }
                await RefreshAllAsync();
            };
            footerToolTip.SetToolTip(refresh, "刷新全部模型用量");
            Controls.Add(refresh);

            // --- Claude Code 3-tier Liquid Glass Bento ---
            ccTrendPage = new SurfacePanel { ShowTopRule = false, BackColor = UiColors.Background, Visible = false };
            ccLedgerPage = new SurfacePanel { ShowTopRule = false, BackColor = UiColors.Background, Visible = false };
            Controls.Add(ccTrendPage);
            Controls.Add(ccLedgerPage);

            ccHeroCard = new GlassQuotaHeroCard { ShowPendingSyncOnExpiry = true };
            ccAccountCard = new GlassAccountCard();
            ccCostCard = new GlassCostSparklineCard();
            ccCostCard.EstimateAuditRequested += delegate
            {
                EventHandler handler = EstimateAuditRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            ccCostCard.CurrencyToggleRequested += delegate
            {
                EventHandler handler = CurrencyToggleRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            ccTrendPage.Controls.Add(ccHeroCard);
            ccTrendPage.Controls.Add(ccAccountCard);
            ccTrendPage.Controls.Add(ccCostCard);

            ccChartCard = new SurfacePanel { ShowTopRule = false, ShowSoftCard = true, CardRadius = 16 };
            ccChartCard.Paint += PaintCcChartCardChrome;
            ccTrendPage.Controls.Add(ccChartCard);
            ccRangeChrome = new AnimatedSegmentChrome(ccChartCard, delegate
            {
                InvalidateTopStrip(ccChartCard, 44);
                if (ccHeatmapRange != null) ccHeatmapRange.Invalidate();
                if (ccTpsRange != null) ccTpsRange.Invalidate();
                if (ccSessionRange != null) ccSessionRange.Invalidate();
                if (ccWeeklyRange != null) ccWeeklyRange.Invalidate();
            });
            ccLiveStyleChrome = new AnimatedSegmentChrome(ccChartCard, delegate
            {
                InvalidateTopStrip(ccChartCard, 44);
                foreach (GlyphButtonControl tab in ccLiveStyleTabs) if (tab != null) tab.Invalidate();
            });

            ccChartTitleLabel = AddLabel(ccChartCard, "Token 活动", Rectangle.Empty, 10.8f, UiColors.Text, true);
            ccHeatmapRange = CreateCcHeatmapTab("Token", "热力", "近 28 周 Claude Code 本机每日 Token 活动热力图");
            ccTpsRange = CreateCcRangeTab("TPS", "近 " + UsageActivityControl.LiveChartSeconds + " 秒 Claude Code 实时输出速度（近 5 秒输出均速）", UsageChartPeriod.LiveTps);
            ccSessionRange = CreateCcRangeTab("5h", "近 5 小时 Claude Code 剩余额度", UsageChartPeriod.SessionQuota);
            ccWeeklyRange = CreateCcRangeTab("7d", "近 7 天 Claude Code 剩余额度", UsageChartPeriod.WeeklyQuota);

            ccLiveStyleTabs[0] = CreateCcLiveStyleTab("K 线", "每秒一根 K 线，展示近 5 秒输出均速", LiveChartStyle.Candlesticks);
            ccLiveStyleTabs[1] = CreateCcLiveStyleTab("柱形", "每秒一根柱形，展示近 5 秒输出均速", LiveChartStyle.Bars);
            ccLiveStyleTabs[2] = CreateCcLiveStyleTab("折线", "每秒一个采样点，展示近 5 秒输出均速", LiveChartStyle.Line);

            ccHeatmap = new GlassHeatmapControl();
            ccChartCard.Controls.Add(ccHeatmap);

            ccActivity = new UsageActivityControl
            {
                CompactHeader = true,
                SourceLabel = "Claude Code",
                LiveEstimated = false,
                Visible = false
            };
            ccChartCard.Controls.Add(ccActivity);
            SelectCcLiveStyle(LiveChartStyle.Candlesticks);
            SelectCcHeatmapMode();

            ccTotalsPanel = new UsageDetailsControl(true) { ClaudeCodeMode = true };
            ccTotalsPanel.EstimateAuditRequested += delegate
            {
                EventHandler handler = EstimateAuditRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            ccLedgerPage.Controls.Add(ccTotalsPanel);

            ccDetailsPanel = new UsageDetailsControl(false) { ClaudeCodeMode = true };
            ccCurrencyButton = new GlyphButtonControl("USD  ·  换算", false)
            {
                VisualStyle = GlyphButtonStyle.GlassPill,
                Font = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Regular)
            };
            ccCurrencyButton.Click += delegate
            {
                EventHandler handler = CurrencyToggleRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            ccDetailsPanel.Controls.Add(ccCurrencyButton);
            ccLedgerPage.Controls.Add(ccDetailsPanel);

            copySetupButton = AddButton(this, "复制连接设置", new Rectangle(292, 553, 114, 32), CopySetup);
            copySetupButton.Font = UiFonts.Create("Microsoft YaHei UI", 9.0f, FontStyle.Regular);
            copySetupButton.BackColor = UiColors.Surface;
            copySetupButton.ShowBorder = true;
            copySetupButton.Visible = false;

            // --- Gemini Web Liquid Glass Bento pages (main dashboard only) ---
            gwPage = new SurfacePanel { ShowTopRule = false, BackColor = UiColors.Background, Visible = false };
            gwLedgerPage = new SurfacePanel { ShowTopRule = false, BackColor = UiColors.Background, Visible = false };
            Controls.Add(gwPage);
            Controls.Add(gwLedgerPage);

            gwPrimaryCard = new GlassWindowQuotaCard("5 小时额度", false)
            {
                ShowPendingSyncOnExpiry = true,
                ExpiredSyncHint = "等待网页刷新同步"
            };
            gwSecondaryCard = new GlassWindowQuotaCard("每周额度", true)
            {
                ShowPendingSyncOnExpiry = true,
                ExpiredSyncHint = "等待网页刷新同步"
            };
            gwPage.Controls.Add(gwPrimaryCard);
            gwPage.Controls.Add(gwSecondaryCard);

            gwChartCard = new SurfacePanel { ShowTopRule = false, ShowSoftCard = true, CardRadius = 16 };
            gwChartCard.Paint += PaintGwChartCardChrome;
            gwPage.Controls.Add(gwChartCard);
            gwRangeChrome = new AnimatedSegmentChrome(gwChartCard, delegate
            {
                InvalidateTopStrip(gwChartCard, 44);
                if (gwSessionRange != null) gwSessionRange.Invalidate();
                if (gwWeeklyRange != null) gwWeeklyRange.Invalidate();
            });

            gwChartTitleLabel = AddLabel(gwChartCard, "5 小时额度 · 剩余", Rectangle.Empty, 10.8f, UiColors.Text, true);
            gwSessionRange = CreateGwRangeTab("5h", "近 5 小时 Gemini Web 剩余额度", UsageChartPeriod.SessionQuota);
            gwWeeklyRange = CreateGwRangeTab("7d", "近 7 天 Gemini Web 剩余额度", UsageChartPeriod.WeeklyQuota);

            gwActivity = new UsageActivityControl
            {
                CompactHeader = true,
                SourceLabel = "Gemini Web"
            };
            gwChartCard.Controls.Add(gwActivity);
            SelectGwChartPeriod(UsageChartPeriod.SessionQuota);

            gwStatusBanner = new StatusBannerControl();
            gwPage.Controls.Add(gwStatusBanner);

            gwTotalsPanel = new UsageDetailsControl(true) { Visible = false };
            gwDetailsPanel = new UsageDetailsControl(false) { Visible = false };
            gwCurrencyButton = new GlyphButtonControl("USD  ·  换算", false)
            {
                VisualStyle = GlyphButtonStyle.GlassPill,
                Font = new Font("Microsoft YaHei UI", 9.0f, FontStyle.Regular),
                AccessibleDescription = "在美元和人民币参考估值之间切换"
            };
            gwCurrencyButton.Click += delegate
            {
                EventHandler handler = CurrencyToggleRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            gwLedgerEmptyCard = new SurfacePanel
            {
                ShowTopRule = false,
                ShowSoftCard = true,
                CardRadius = 16,
                Visible = true
            };
            AddLabel(gwLedgerEmptyCard, "暂无可用统计", new Rectangle(20, 22, 492, 32), 14.5f, UiColors.Text, true);
            AddLabel(gwLedgerEmptyCard, "当前仅同步网页额度与会员状态，暂不提供本地 Token 与成本估值。",
                new Rectangle(20, 62, 492, 26), 9.6f, UiColors.Secondary);
            gwDetailsPanel.Controls.Add(gwCurrencyButton);
            gwLedgerPage.Controls.Add(gwLedgerEmptyCard);
            gwLedgerPage.Controls.Add(gwTotalsPanel);
            gwLedgerPage.Controls.Add(gwDetailsPanel);
            gwCurrencyButton.BringToFront();

            // --- USTC pending card ---
            pendingCard = new SurfacePanel { ShowTopRule = false, ShowSoftCard = true, CardRadius = 16, Bounds = new Rectangle(0, 0, 532, 120) };
            AddLabel(pendingCard, "待接入", new Rectangle(18, 18, 460, 34), 15.5f, UiColors.Text, true);
            AddLabel(pendingCard, "科大 DeepSeek 用量接入后会显示在这里。",
                new Rectangle(18, 58, 460, 30), 10.0f, UiColors.Secondary);
            Controls.Add(pendingCard);

            quotaTimer = new System.Windows.Forms.Timer { Interval = 2000 };
            quotaTimer.Tick += delegate { UpdateQuota(false); };

            countdownTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            countdownTimer.Tick += delegate
            {
                if (!Visible) return;
                if (selectedSource == UsageSource.Antigravity && !agLedgerSelected)
                {
                    agHeroCard.Invalidate();
                    UpdateAntigravityStatusBanner();
                }
                else if (selectedSource == UsageSource.ClaudeCode && !ccLedgerSelected)
                {
                    ccHeroCard.Invalidate();
                }
                else if (selectedSource == UsageSource.GeminiWeb)
                {
                    gwPrimaryCard.RefreshCountdown();
                    gwSecondaryCard.RefreshCountdown();
                    UpdateGeminiWebStatusBanner();
                }
            };

            deferredReadTimer = new System.Windows.Forms.Timer { Interval = 280 };
            deferredReadTimer.Tick += delegate
            {
                deferredReadTimer.Stop();
                if (!IsDisposed && !Disposing && Visible &&
                    selectedSource != UsageSource.Codex && selectedSource != UsageSource.UstcDeepSeek &&
                    !IsSelectedSourcePreviewPinned())
                {
                    ReadSelectedSource();
                }
            };
            ResumeLayout(false);
        }

        private void InvalidateTopStrip(Control card, int logicalHeight)
        {
            if (card == null || card.IsDisposed) return;
            DpiAwareForm form = FindForm() as DpiAwareForm;
            float scale = form == null ? 1f : Math.Max(1f, form.DpiScaleFactor);
            int h = Math.Max(1, (int)Math.Ceiling(logicalHeight * scale));
            card.Invalidate(new Rectangle(0, 0, card.Width, h));
        }

        private bool IsSelectedSourcePreviewPinned()
        {
            return (selectedSource == UsageSource.Antigravity && antigravityPreviewPinned) ||
                (selectedSource == UsageSource.ClaudeCode && claudeCodePreviewPinned) ||
                (selectedSource == UsageSource.GeminiWeb && geminiWebPreviewPinned);
        }

        private GlyphButtonControl CreateAgHeatmapTab(string text, string caption, string description)
        {
            GlyphButtonControl tab = new GlyphButtonControl(text, false)
            {
                VisualCaption = caption,
                VisualStyle = GlyphButtonStyle.Segment,
                ExternalSegmentThumb = true,
                Font = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold),
                AccessibleRole = AccessibleRole.PageTab,
                AccessibleDescription = description
            };
            tab.Click += delegate { SelectAgHeatmapMode(); };
            agChartCard.Controls.Add(tab);
            return tab;
        }

        private GlyphButtonControl CreateAgRangeTab(string text, string description, UsageChartPeriod period)
        {
            GlyphButtonControl tab = new GlyphButtonControl(text, false)
            {
                VisualStyle = GlyphButtonStyle.Segment,
                ExternalSegmentThumb = true,
                Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
                AccessibleRole = AccessibleRole.PageTab,
                AccessibleDescription = description
            };
            tab.Click += delegate { SelectAgChartPeriod(period); };
            agChartCard.Controls.Add(tab);
            return tab;
        }

        private GlyphButtonControl CreateAgLiveStyleTab(string text, string description, LiveChartStyle style)
        {
            GlyphButtonControl tab = new GlyphButtonControl(text, false)
            {
                VisualStyle = GlyphButtonStyle.Segment,
                ExternalSegmentThumb = true,
                Font = new Font("Microsoft YaHei UI", 8.8f, FontStyle.Bold),
                AccessibleRole = AccessibleRole.PageTab,
                AccessibleDescription = description
            };
            tab.Click += delegate { SelectAgLiveStyle(style); };
            agChartCard.Controls.Add(tab);
            return tab;
        }

        private GlyphButtonControl CreateAgGroupTab(string text, AntigravityQuotaGroup group)
        {
            GlyphButtonControl tab = new GlyphButtonControl(text, false)
            {
                VisualStyle = GlyphButtonStyle.Segment,
                ExternalSegmentThumb = true,
                Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
                AccessibleRole = AccessibleRole.PageTab,
                AccessibleDescription = "切换至 " + text + " 分组额度趋势"
            };
            tab.Click += delegate { SelectAntigravityQuotaGroup(group); };
            agChartCard.Controls.Add(tab);
            return tab;
        }

        private void SelectAgLiveStyle(LiveChartStyle style)
        {
            agActivity.SetLiveStyle(style);
            agLiveStyleTabs[0].Selected = style == LiveChartStyle.Candlesticks;
            agLiveStyleTabs[1].Selected = style == LiveChartStyle.Bars;
            agLiveStyleTabs[2].Selected = style == LiveChartStyle.Line;
            SyncAgLiveStyleThumb(true);
        }

        public void SelectAgHeatmapMode()
        {
            agHeatmapSelected = true;
            agActivity.SetPeriod(UsageChartPeriod.Tokens);
            agHeatmapRange.Selected = true;
            agTpsRange.Selected = false;
            agSessionRange.Selected = false;
            agWeeklyRange.Selected = false;
            agHeatmap.Visible = true;
            agActivity.Visible = false;
            UpdateAgChartHeader();
            SyncAgRangeThumb(true);
            NotifyLiveChartVisibilityChanged();
        }

        public void SelectAgChartPeriod(UsageChartPeriod period)
        {
            if (period == UsageChartPeriod.Tokens)
            {
                SelectAgHeatmapMode();
                return;
            }
            agHeatmapSelected = false;
            agActivity.SetPeriod(period);
            agHeatmapRange.Selected = false;
            agTpsRange.Selected = period == UsageChartPeriod.LiveTps;
            agSessionRange.Selected = period == UsageChartPeriod.SessionQuota;
            agWeeklyRange.Selected = period == UsageChartPeriod.WeeklyQuota;
            agHeatmap.Visible = false;
            agActivity.Visible = true;
            UpdateAgChartHeader();
            SyncAgRangeThumb(true);
            SyncAgLiveStyleThumb(false);
            SyncAgGroupThumb(false);
            LoadAntigravityQuotaHistory();
            NotifyLiveChartVisibilityChanged();
        }

        public void SelectAntigravityQuotaGroup(AntigravityQuotaGroup group)
        {
            bool changed = selectedQuotaGroup != group;
            selectedQuotaGroup = group;
            agHeroCard.SelectedGroup = group;
            agAccountCard.SetAntigravityData(lastAntigravityQuota == null ? null : lastAntigravityQuota.PlanType,
                lastAntigravityCredits, antigravityCreditsLoading, selectedQuotaGroup);
            agGroupTabs[0].Selected = group == AntigravityQuotaGroup.Gemini;
            agGroupTabs[1].Selected = group == AntigravityQuotaGroup.ClaudeGpt;
            UpdateAgChartHeader();
            SyncAgGroupThumb(true);
            SyncAntigravityActivitySnapshot();
            if (changed)
            {
                if (!agHeatmapSelected && (agActivity.Period == UsageChartPeriod.SessionQuota || agActivity.Period == UsageChartPeriod.WeeklyQuota))
                    agActivity.ReplayReveal();
                antigravityHistoryDirty = true;
                LoadAntigravityQuotaHistory();
            }
        }

        private GlyphButtonControl CreateCcHeatmapTab(string text, string caption, string description)
        {
            GlyphButtonControl tab = new GlyphButtonControl(text, false)
            {
                VisualCaption = caption,
                VisualStyle = GlyphButtonStyle.Segment,
                ExternalSegmentThumb = true,
                Font = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold),
                AccessibleRole = AccessibleRole.PageTab,
                AccessibleDescription = description
            };
            tab.Click += delegate { SelectCcHeatmapMode(); };
            ccChartCard.Controls.Add(tab);
            return tab;
        }

        private GlyphButtonControl CreateCcRangeTab(string text, string description, UsageChartPeriod period)
        {
            GlyphButtonControl tab = new GlyphButtonControl(text, false)
            {
                VisualStyle = GlyphButtonStyle.Segment,
                ExternalSegmentThumb = true,
                Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
                AccessibleRole = AccessibleRole.PageTab,
                AccessibleDescription = description
            };
            tab.Click += delegate { SelectCcChartPeriod(period); };
            ccChartCard.Controls.Add(tab);
            return tab;
        }

        private GlyphButtonControl CreateCcLiveStyleTab(string text, string description, LiveChartStyle style)
        {
            GlyphButtonControl tab = new GlyphButtonControl(text, false)
            {
                VisualStyle = GlyphButtonStyle.Segment,
                ExternalSegmentThumb = true,
                Font = new Font("Microsoft YaHei UI", 8.8f, FontStyle.Bold),
                AccessibleRole = AccessibleRole.PageTab,
                AccessibleDescription = description
            };
            tab.Click += delegate { SelectCcLiveStyle(style); };
            ccChartCard.Controls.Add(tab);
            return tab;
        }

        public void SelectCcLiveStyle(LiveChartStyle style)
        {
            ccActivity.SetLiveStyle(style);
            ccLiveStyleTabs[0].Selected = style == LiveChartStyle.Candlesticks;
            ccLiveStyleTabs[1].Selected = style == LiveChartStyle.Bars;
            ccLiveStyleTabs[2].Selected = style == LiveChartStyle.Line;
            SyncCcLiveStyleThumb(true);
        }

        public void SelectCcHeatmapMode()
        {
            ccHeatmapSelected = true;
            ccActivity.SetPeriod(UsageChartPeriod.Tokens);
            ccHeatmapRange.Selected = true;
            ccTpsRange.Selected = false;
            ccSessionRange.Selected = false;
            ccWeeklyRange.Selected = false;
            ccHeatmap.Visible = true;
            ccActivity.Visible = false;
            UpdateCcChartHeader();
            SyncCcRangeThumb(true);
            NotifyLiveChartVisibilityChanged();
        }

        public void SelectCcChartPeriod(UsageChartPeriod period)
        {
            if (period == UsageChartPeriod.Tokens)
            {
                SelectCcHeatmapMode();
                return;
            }
            ccHeatmapSelected = false;
            ccActivity.SetPeriod(period);
            ccHeatmapRange.Selected = false;
            ccTpsRange.Selected = period == UsageChartPeriod.LiveTps;
            ccSessionRange.Selected = period == UsageChartPeriod.SessionQuota;
            ccWeeklyRange.Selected = period == UsageChartPeriod.WeeklyQuota;
            ccHeatmap.Visible = false;
            ccActivity.Visible = true;
            UpdateCcChartHeader();
            SyncCcRangeThumb(true);
            SyncCcLiveStyleThumb(false);
            LoadClaudeCodeQuotaHistory();
            NotifyLiveChartVisibilityChanged();
        }

        public void ReplayEntrance()
        {
            if (!UiMotion.ShouldAnimate(this)) return;
            if (selectedSource == UsageSource.Antigravity && !agLedgerSelected)
            {
                agHeroCard.Invalidate();
                if (!agHeatmapSelected) agActivity.ReplayReveal();
            }
            else if (selectedSource == UsageSource.ClaudeCode && !ccLedgerSelected)
            {
                ccHeroCard.ReplayEntrance();
                if (!ccHeatmapSelected) ccActivity.ReplayReveal();
            }
            else if (selectedSource == UsageSource.GeminiWeb)
            {
                gwPrimaryCard.ReplayEntrance();
                gwSecondaryCard.ReplayEntrance();
                gwActivity.ReplayReveal();
            }
        }

        public void ReplayRingsEntrance(int baseDelayMs)
        {
            if (!UiMotion.ShouldAnimate(this)) return;
            if (selectedSource == UsageSource.Antigravity && !agLedgerSelected)
            {
                agHeroCard.Invalidate();
            }
            else if (selectedSource == UsageSource.ClaudeCode && !ccLedgerSelected)
            {
                ccHeroCard.ReplayEntrance();
            }
            else if (selectedSource == UsageSource.GeminiWeb)
            {
                gwPrimaryCard.ReplayEntrance();
                gwSecondaryCard.ReplayEntrance();
            }
        }

        private GlyphButtonControl CreateGwRangeTab(string text, string description, UsageChartPeriod period)
        {
            GlyphButtonControl tab = new GlyphButtonControl(text, false)
            {
                VisualStyle = GlyphButtonStyle.Segment,
                ExternalSegmentThumb = true,
                Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
                AccessibleRole = AccessibleRole.PageTab,
                AccessibleDescription = description
            };
            tab.Click += delegate { SelectGwChartPeriod(period); };
            gwChartCard.Controls.Add(tab);
            return tab;
        }

        public void SelectGwChartPeriod(UsageChartPeriod period)
        {
            UsageChartPeriod normalized = period == UsageChartPeriod.WeeklyQuota
                ? UsageChartPeriod.WeeklyQuota : UsageChartPeriod.SessionQuota;
            gwActivity.SetPeriod(normalized);
            gwSessionRange.Selected = normalized == UsageChartPeriod.SessionQuota;
            gwWeeklyRange.Selected = normalized == UsageChartPeriod.WeeklyQuota;
            gwChartTitleLabel.Text = normalized == UsageChartPeriod.WeeklyQuota
                ? "7 天额度 · 剩余" : "5 小时额度 · 剩余";
            SyncGwRangeThumb(true);
            gwChartCard.Invalidate();
            LoadGeminiWebQuotaHistory();
        }

        private static void GetTopFourRangeLayout(int cardWidth, out int trackX, out int trackW, out int[] xs, out int[] ws)
        {
            ws = new[] { 48, 48, 42, 42 };
            trackW = 48 + 48 + 42 + 42 + 4;
            trackX = Math.Max(190, cardWidth - 16 - trackW);
            xs = new int[4];
            int cursor = trackX + 2;
            for (int i = 0; i < 4; i++)
            {
                xs[i] = cursor;
                cursor += ws[i];
            }
        }

        private int GwChartLogicalWidth()
        {
            int w = UiDrawing.LogicalWidth(gwChartCard);
            if (w < 60) w = UiDrawing.LogicalWidth(this);
            return w < 60 ? 532 : w;
        }

        private void SyncGwRangeThumb(bool allowAnimate)
        {
            if (gwRangeChrome == null) return;
            int w = GwChartLogicalWidth();
            int trackW = 104;
            int trackX = Math.Max(180, w - 16 - trackW);
            bool weekly = gwActivity.Period == UsageChartPeriod.WeeklyQuota;
            gwRangeChrome.SetTarget(weekly ? trackX + 52 : trackX + 2, 50f, allowAnimate);
        }

        private void PaintGwChartCardChrome(object sender, PaintEventArgs e)
        {
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(gwChartCard, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int w = UiDrawing.LogicalWidth(gwChartCard);
            int trackW = 104;
            int trackX = Math.Max(180, w - 16 - trackW);
            gwRangeChrome.Paint(e.Graphics, new Rectangle(trackX, 11, trackW, 28), 14, 12);
            e.Graphics.Restore(state);
        }

        private int CcChartLogicalWidth()
        {
            int w = UiDrawing.LogicalWidth(ccChartCard);
            if (w < 60) w = UiDrawing.LogicalWidth(this);
            return w < 60 ? 532 : w;
        }

        private void SyncCcRangeThumb(bool allowAnimate)
        {
            if (ccRangeChrome == null) return;
            int w = CcChartLogicalWidth();
            int trackX, trackW;
            int[] xs, ws;
            GetTopFourRangeLayout(w, out trackX, out trackW, out xs, out ws);
            int idx = ccHeatmapSelected ? 0
                : ccActivity.Period == UsageChartPeriod.LiveTps ? 1
                : ccActivity.Period == UsageChartPeriod.SessionQuota ? 2 : 3;
            ccRangeChrome.SetTarget(xs[idx], ws[idx], allowAnimate);
        }

        private void SyncCcLiveStyleThumb(bool allowAnimate)
        {
            if (ccLiveStyleChrome == null) return;
            int w = CcChartLogicalWidth();
            int trackX, trackW;
            int[] xs, ws;
            GetTopFourRangeLayout(w, out trackX, out trackW, out xs, out ws);
            int styleTrackX = Math.Max(164, trackX - 8 - 142);
            int idx = ccActivity.LiveStyle == LiveChartStyle.Candlesticks ? 0
                : ccActivity.LiveStyle == LiveChartStyle.Bars ? 1 : 2;
            ccLiveStyleChrome.SetTarget(styleTrackX + 2 + idx * 46, 46f, allowAnimate);
        }

        private void UpdateCcChartHeader()
        {
            bool isLive = !ccHeatmapSelected && ccActivity.Period == UsageChartPeriod.LiveTps;
            ccChartTitleLabel.Text = ccHeatmapSelected ? "Token 活动"
                : ccActivity.Period == UsageChartPeriod.SessionQuota ? "5 小时额度 · 剩余"
                : ccActivity.Period == UsageChartPeriod.WeeklyQuota ? "7 天额度 · 剩余"
                : "实时输出速度 · TPS";
            foreach (GlyphButtonControl tab in ccLiveStyleTabs) tab.Visible = isLive;
            ccChartCard.Invalidate();
        }

        private void PaintCcChartCardChrome(object sender, PaintEventArgs e)
        {
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(ccChartCard, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int w = UiDrawing.LogicalWidth(ccChartCard);
            int trackX, trackW;
            int[] xs, ws;
            GetTopFourRangeLayout(w, out trackX, out trackW, out xs, out ws);
            ccRangeChrome.Paint(e.Graphics, new Rectangle(trackX, 11, trackW, 28), 14, 12);
            if (!ccHeatmapSelected && ccActivity.Period == UsageChartPeriod.LiveTps && w > 240)
            {
                int styleTrackX = Math.Max(164, trackX - 8 - 142);
                ccLiveStyleChrome.Paint(e.Graphics, new Rectangle(styleTrackX, 11, 142, 28), 14, 12);
            }
            e.Graphics.Restore(state);
        }

        private int AgChartLogicalWidth()
        {
            int w = UiDrawing.LogicalWidth(agChartCard);
            if (w < 60) w = UiDrawing.LogicalWidth(this);
            return w < 60 ? 532 : w;
        }

        private void SyncAgRangeThumb(bool allowAnimate)
        {
            if (agRangeChrome == null) return;
            int w = AgChartLogicalWidth();
            int trackX, trackW;
            int[] xs, ws;
            GetTopFourRangeLayout(w, out trackX, out trackW, out xs, out ws);
            int idx = agHeatmapSelected ? 0
                : agActivity.Period == UsageChartPeriod.LiveTps ? 1
                : agActivity.Period == UsageChartPeriod.SessionQuota ? 2 : 3;
            agRangeChrome.SetTarget(xs[idx], ws[idx], allowAnimate);
        }

        private void SyncAgLiveStyleThumb(bool allowAnimate)
        {
            if (agLiveStyleChrome == null) return;
            int w = AgChartLogicalWidth();
            int trackX, trackW;
            int[] xs, ws;
            GetTopFourRangeLayout(w, out trackX, out trackW, out xs, out ws);
            int styleTrackX = Math.Max(164, trackX - 8 - 142);
            int idx = agActivity.LiveStyle == LiveChartStyle.Candlesticks ? 0
                : agActivity.LiveStyle == LiveChartStyle.Bars ? 1 : 2;
            agLiveStyleChrome.SetTarget(styleTrackX + 2 + idx * 46, 46f, allowAnimate);
        }

        private void SyncAgGroupThumb(bool allowAnimate)
        {
            if (agGroupChrome == null) return;
            int w = AgChartLogicalWidth();
            int trackX, trackW;
            int[] xs, ws;
            GetTopFourRangeLayout(w, out trackX, out trackW, out xs, out ws);
            int grpTrackX = Math.Max(176, trackX - 8 - 108);
            bool gemini = selectedQuotaGroup == AntigravityQuotaGroup.Gemini;
            agGroupChrome.SetTarget(gemini ? grpTrackX + 2 : grpTrackX + 62, gemini ? 60f : 44f, allowAnimate);
        }

        private void UpdateAgChartHeader()
        {
            bool isLive = !agHeatmapSelected && agActivity.Period == UsageChartPeriod.LiveTps;
            bool isQuota = !agHeatmapSelected && (agActivity.Period == UsageChartPeriod.SessionQuota ||
                agActivity.Period == UsageChartPeriod.WeeklyQuota);
            string groupLabel = selectedQuotaGroup == AntigravityQuotaGroup.Gemini ? "Gemini" : "Claude / GPT";
            agChartTitleLabel.Text = agHeatmapSelected ? "Token 活动"
                : agActivity.Period == UsageChartPeriod.SessionQuota ? groupLabel + " · 5 小时剩余"
                : agActivity.Period == UsageChartPeriod.WeeklyQuota ? groupLabel + " · 7 天剩余"
                : "实时输出速度 · TPS";
            foreach (GlyphButtonControl tab in agLiveStyleTabs) tab.Visible = isLive;
            foreach (GlyphButtonControl tab in agGroupTabs) tab.Visible = isQuota;
            agGroupTabs[0].Selected = selectedQuotaGroup == AntigravityQuotaGroup.Gemini;
            agGroupTabs[1].Selected = selectedQuotaGroup == AntigravityQuotaGroup.ClaudeGpt;
            agChartCard.Invalidate();
        }

        private void PaintAgChartCardChrome(object sender, PaintEventArgs e)
        {
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(agChartCard, e.Graphics);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int w = UiDrawing.LogicalWidth(agChartCard);
            int trackX, trackW;
            int[] xs, ws;
            GetTopFourRangeLayout(w, out trackX, out trackW, out xs, out ws);
            agRangeChrome.Paint(e.Graphics, new Rectangle(trackX, 11, trackW, 28), 14, 12);
            if (!agHeatmapSelected && agActivity.Period == UsageChartPeriod.LiveTps && w > 240)
            {
                int styleTrackX = Math.Max(164, trackX - 8 - 142);
                agLiveStyleChrome.Paint(e.Graphics, new Rectangle(styleTrackX, 11, 142, 28), 14, 12);
            }
            else if (!agHeatmapSelected && (agActivity.Period == UsageChartPeriod.SessionQuota ||
                agActivity.Period == UsageChartPeriod.WeeklyQuota) && w > 240)
            {
                int grpTrackX = Math.Max(176, trackX - 8 - 108);
                agGroupChrome.Paint(e.Graphics, new Rectangle(grpTrackX, 11, 108, 28), 14, 12);
            }
            e.Graphics.Restore(state);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            UiDrawing.FillControlBackdrop(this, e.Graphics, e.ClipRectangle);
        }

        private void PaintFooterRule(object sender, PaintEventArgs e)
        {
            // Clean floating glass footer matching Codex Bento
        }

        public void SetAntigravityPage(bool showLedger)
        {
            if (agLedgerSelected == showLedger) return;
            agLedgerSelected = showLedger;
            if (selectedSource == UsageSource.Antigravity)
            {
                agTrendPage.Visible = !showLedger;
                agLedgerPage.Visible = showLedger;
                if (!showLedger)
                {
                    LoadAntigravityQuotaHistory();
                    ReplayEntrance();
                }
                else if (!antigravityPreviewPinned && lastAntigravityCredits == null && !antigravityCreditsLoading)
                {
                    Task unused = RefreshAntigravityCreditsAsync();
                }
            }
            NotifyLiveChartVisibilityChanged();
        }

        public void SetClaudeCodePage(bool showLedger)
        {
            if (ccLedgerSelected == showLedger) return;
            ccLedgerSelected = showLedger;
            if (selectedSource == UsageSource.ClaudeCode)
            {
                ccTrendPage.Visible = !showLedger;
                ccLedgerPage.Visible = showLedger;
                if (!showLedger)
                {
                    LoadClaudeCodeQuotaHistory();
                    ReplayEntrance();
                }
            }
            NotifyLiveChartVisibilityChanged();
        }

        public void SetGeminiWebPage(bool showLedger)
        {
            if (gwLedgerSelected == showLedger) return;
            gwLedgerSelected = showLedger;
            if (selectedSource == UsageSource.GeminiWeb)
            {
                gwPage.Visible = !showLedger;
                gwLedgerPage.Visible = showLedger;
                if (!showLedger)
                {
                    LoadGeminiWebQuotaHistory();
                    ReplayEntrance();
                }
            }
            NotifyLiveChartVisibilityChanged();
        }

        public void SetCurrencyState(CurrencyDisplayState state)
        {
            currentCurrency = state ?? new CurrencyDisplayState();
            agAccountCard.SetCurrency(currentCurrency);
            agCostCard.SetCurrency(currentCurrency);
            ccAccountCard.SetCurrency(currentCurrency);
            ccCostCard.SetCurrency(currentCurrency);
            agTotalsPanel.SetCurrency(currentCurrency);
            agDetailsPanel.SetCurrency(currentCurrency);
            ccTotalsPanel.SetCurrency(currentCurrency);
            ccDetailsPanel.SetCurrency(currentCurrency);
            gwTotalsPanel.SetCurrency(currentCurrency);
            gwDetailsPanel.SetCurrency(currentCurrency);
            string currencyText = currentCurrency.ShowCny && currentCurrency.UsdToCnyRate.HasValue
                ? "CNY  ·  " + currentCurrency.UsdToCnyRate.Value.ToString("0.00")
                : "USD  ·  换算";
            agCurrencyButton.Enabled = true;
            agCurrencyButton.DisplayText = currencyText;
            ccCurrencyButton.Enabled = true;
            ccCurrencyButton.DisplayText = currencyText;
            gwCurrencyButton.Enabled = true;
            gwCurrencyButton.DisplayText = currencyText;
        }

        public void SetCurrencyLoading(bool loading)
        {
            agCurrencyButton.Enabled = !loading;
            ccCurrencyButton.Enabled = !loading;
            gwCurrencyButton.Enabled = !loading;
            if (loading)
            {
                agCurrencyButton.DisplayText = "正在读取汇率…";
                ccCurrencyButton.DisplayText = "正在读取汇率…";
                gwCurrencyButton.DisplayText = "正在读取汇率…";
            }
        }

        public void SetAntigravityLiveTps(DateTime atUtc, double? speed)
        {
            agActivity.AddLiveTps(atUtc, speed);
        }

        public void SetClaudeCodeLiveTps(DateTime atUtc, double? speed)
        {
            ccActivity.AddLiveTps(atUtc, speed);
        }

        public void ReceiveAntigravityQuotaSnapshot(SourceQuotaSnapshot snapshot)
        {
            if (antigravityPreviewPinned || snapshot == null) return;
            bool newer = lastAntigravityQuota == null ||
                snapshot.ObservedAtUtc > lastAntigravityQuota.ObservedAtUtc ||
                snapshot.PlanObservedAtUtc != lastObservedAgPlanAtUtc ||
                !string.Equals(snapshot.PlanType, lastObservedAgPlanType, StringComparison.Ordinal);
            if (!newer) return;
            ApplyAntigravityQuota(snapshot);
            antigravityHistoryDirty = true;
            if (Visible && selectedSource == UsageSource.Antigravity) LoadAntigravityQuotaHistory();
        }

        public UsageSnapshot BuildAntigravityUsageSnapshot()
        {
            AdditionalUsageTotals totals = CurrentAntigravityTotals;
            UsageSnapshot groupSnap = lastAntigravityQuota == null
                ? null : lastAntigravityQuota.GetAntigravityGroup(selectedQuotaGroup);
            UsageSnapshot combined = groupSnap ?? new UsageSnapshot
            {
                ProviderId = "antigravity",
                ProviderName = "Antigravity"
            };
            combined.PlanType = lastAntigravityQuota == null ? null : lastAntigravityQuota.PlanType;
            combined.LocalTokenUsage = totals == null ? null : totals.LocalUsage;
            combined.EstimateAudit = totals == null ? null : totals.EstimateAudit;
            if (lastAntigravityQuota != null && lastAntigravityQuota.ObservedAtUtc != default(DateTime))
                combined.FetchedAtUtc = lastAntigravityQuota.ObservedAtUtc;
            return combined;
        }

        public UsageSnapshot BuildClaudeCodeUsageSnapshot()
        {
            AdditionalUsageTotals totals = CurrentClaudeCodeTotals;
            UsageSnapshot quotaSnap = lastClaudeCodeQuota == null
                ? null : lastClaudeCodeQuota.GetClaudeCodeQuota();
            UsageSnapshot combined = quotaSnap ?? new UsageSnapshot
            {
                ProviderId = "claude-code",
                ProviderName = "Claude Code"
            };
            if (string.IsNullOrEmpty(combined.ProviderId)) combined.ProviderId = "claude-code";
            if (string.IsNullOrEmpty(combined.ProviderName)) combined.ProviderName = "Claude Code";
            combined.PlanType = lastClaudeCodeQuota != null && !string.IsNullOrWhiteSpace(lastClaudeCodeQuota.PlanType)
                ? lastClaudeCodeQuota.PlanType
                : claudeCodeAccountExtras == null ? null : claudeCodeAccountExtras.PlanType;
            if (claudeCodeAccountExtras != null)
            {
                combined.HasCredits = claudeCodeAccountExtras.HasCredits;
                combined.UnlimitedCredits = claudeCodeAccountExtras.UnlimitedCredits;
                combined.CreditBalance = claudeCodeAccountExtras.CreditBalance;
                combined.RateLimitResetCreditsAvailable = claudeCodeAccountExtras.RateLimitResetCreditsAvailable;
                combined.ResetCredits = claudeCodeAccountExtras.ResetCredits;
            }
            combined.LocalTokenUsage = totals == null ? null : totals.LocalUsage;
            combined.EstimateAudit = totals == null ? null : totals.EstimateAudit;
            if (lastClaudeCodeQuota != null && lastClaudeCodeQuota.ObservedAtUtc != default(DateTime))
                combined.FetchedAtUtc = lastClaudeCodeQuota.ObservedAtUtc;
            return combined;
        }

        public void Arrange(float scale)
        {
            int width = (int)Math.Round(ClientSize.Width / scale, MidpointRounding.AwayFromZero);
            if (width < 1) return;

            bool isAntigravity = selectedSource == UsageSource.Antigravity;
            bool isClaudeCode = selectedSource == UsageSource.ClaudeCode;
            bool isGeminiWeb = selectedSource == UsageSource.GeminiWeb;
            const int bentoGap = 10;
            const int heroW = 352;
            const int heroH = 180;
            const int costH = 110;
            const int chartTop = heroH + bentoGap + costH + bentoGap; // 310
            const int chartH = 232;
            const int footerY = 554;
            int half = (width - bentoGap) / 2;

            if (isAntigravity)
            {
                SetBounds(agTrendPage, scale, new Rectangle(0, 0, width, 544));
                SetBounds(agLedgerPage, scale, new Rectangle(0, 0, width, 544));

                SetBounds(agHeroCard, scale, new Rectangle(0, 0, Math.Min(heroW, width - 140), heroH));
                int agAccX = Math.Min(heroW, width - 140) + bentoGap;
                SetBounds(agAccountCard, scale, new Rectangle(agAccX, 0, Math.Max(100, width - agAccX), heroH));
                SetBounds(agCostCard, scale, new Rectangle(0, heroH + bentoGap, width, costH));

                LayoutAntigravityChartAndBanner(scale, width);

                int trackX, trackW;
                int[] xs, ws;
                GetTopFourRangeLayout(width, out trackX, out trackW, out xs, out ws);
                SetBounds(agHeatmapRange, scale, new Rectangle(xs[0], 12, ws[0], 26));
                SetBounds(agTpsRange, scale, new Rectangle(xs[1], 12, ws[1], 26));
                SetBounds(agSessionRange, scale, new Rectangle(xs[2], 12, ws[2], 26));
                SetBounds(agWeeklyRange, scale, new Rectangle(xs[3], 12, ws[3], 26));

                int styleTrackX = Math.Max(164, trackX - 8 - 142);
                for (int index = 0; index < agLiveStyleTabs.Length; index++)
                    SetBounds(agLiveStyleTabs[index], scale, new Rectangle(styleTrackX + 2 + index * 46, 12, 46, 26));
                int grpTrackX = Math.Max(176, trackX - 8 - 108);
                SetBounds(agGroupTabs[0], scale, new Rectangle(grpTrackX + 2, 12, 60, 26));
                SetBounds(agGroupTabs[1], scale, new Rectangle(grpTrackX + 62, 12, 44, 26));

                SetBounds(agTotalsPanel, scale, new Rectangle(0, 0, width, 98));
                SetBounds(agDetailsPanel, scale, new Rectangle(0, 108, width, 426));
                SetBounds(agCurrencyButton, scale, new Rectangle(width - 148, 12, 132, 32));

                SetBounds(antigravitySyncLabel, scale, new Rectangle(2, footerY, 144, 30));
                SetBounds(antigravityStatusButton, scale, new Rectangle(150, footerY, 88, 30));
                SetBounds(antigravityUsageButton, scale, new Rectangle(244, footerY, 88, 30));
                SetBounds(antigravityModelButton, scale, new Rectangle(338, footerY, 84, 30));
                SetBounds(refresh, scale, new Rectangle(width - 78, footerY - 2, 34, 34));
                SyncAgRangeThumb(false);
                SyncAgLiveStyleThumb(false);
                SyncAgGroupThumb(false);
            }
            else if (isClaudeCode)
            {
                SetBounds(ccTrendPage, scale, new Rectangle(0, 0, width, 544));
                SetBounds(ccLedgerPage, scale, new Rectangle(0, 0, width, 544));

                SetBounds(ccHeroCard, scale, new Rectangle(0, 0, Math.Min(heroW, width - 140), heroH));
                int ccAccX = Math.Min(heroW, width - 140) + bentoGap;
                SetBounds(ccAccountCard, scale, new Rectangle(ccAccX, 0, Math.Max(100, width - ccAccX), heroH));
                SetBounds(ccCostCard, scale, new Rectangle(0, heroH + bentoGap, width, costH));

                SetBounds(ccChartCard, scale, new Rectangle(0, chartTop, width, chartH));
                SetBounds(ccChartTitleLabel, scale, new Rectangle(16, 12, 166, 26));
                SetBounds(ccHeatmap, scale, new Rectangle(16, 46, Math.Max(1, width - 32), chartH - 56));
                SetBounds(ccActivity, scale, new Rectangle(16, 44, Math.Max(1, width - 32), chartH - 50));

                int trackX, trackW;
                int[] xs, ws;
                GetTopFourRangeLayout(width, out trackX, out trackW, out xs, out ws);
                SetBounds(ccHeatmapRange, scale, new Rectangle(xs[0], 12, ws[0], 26));
                SetBounds(ccTpsRange, scale, new Rectangle(xs[1], 12, ws[1], 26));
                SetBounds(ccSessionRange, scale, new Rectangle(xs[2], 12, ws[2], 26));
                SetBounds(ccWeeklyRange, scale, new Rectangle(xs[3], 12, ws[3], 26));

                int styleTrackX = Math.Max(164, trackX - 8 - 142);
                for (int index = 0; index < ccLiveStyleTabs.Length; index++)
                    SetBounds(ccLiveStyleTabs[index], scale, new Rectangle(styleTrackX + 2 + index * 46, 12, 46, 26));

                SetBounds(ccTotalsPanel, scale, new Rectangle(0, 0, width, 98));
                SetBounds(ccDetailsPanel, scale, new Rectangle(0, 108, width, 426));
                SetBounds(ccCurrencyButton, scale, new Rectangle(width - 148, 12, 132, 32));

                SetBounds(antigravitySyncLabel, scale, new Rectangle(2, footerY, 212, 30));
                SetBounds(antigravityModelButton, scale, new Rectangle(220, footerY, 84, 30));
                SetBounds(copySetupButton, scale, new Rectangle(310, footerY - 1, 114, 32));
                SetBounds(refresh, scale, new Rectangle(width - 78, footerY - 2, 34, 34));
                SyncCcRangeThumb(false);
                SyncCcLiveStyleThumb(false);
            }
            else if (isGeminiWeb)
            {
                SetBounds(gwPage, scale, new Rectangle(0, 0, width, 544));
                SetBounds(gwLedgerPage, scale, new Rectangle(0, 0, width, 544));

                const int gwCardH = 172;
                SetBounds(gwPrimaryCard, scale, new Rectangle(0, 0, half, gwCardH));
                SetBounds(gwSecondaryCard, scale, new Rectangle(half + bentoGap, 0, width - half - bentoGap, gwCardH));

                const int gwChartTop = gwCardH + bentoGap; // 182
                const int gwChartH = 318;
                SetBounds(gwChartCard, scale, new Rectangle(0, gwChartTop, width, gwChartH));
                SetBounds(gwChartTitleLabel, scale, new Rectangle(16, 12, 220, 26));
                SetBounds(gwActivity, scale, new Rectangle(16, 44, Math.Max(1, width - 32), gwChartH - 52));

                int gwTrackW = 104;
                int gwTrackX = Math.Max(180, width - 16 - gwTrackW);
                SetBounds(gwSessionRange, scale, new Rectangle(gwTrackX + 2, 12, 50, 26));
                SetBounds(gwWeeklyRange, scale, new Rectangle(gwTrackX + 52, 12, 50, 26));

                SetBounds(gwStatusBanner, scale, new Rectangle(0, gwChartTop + gwChartH + 10, width, 32));

                SetBounds(gwLedgerEmptyCard, scale, new Rectangle(0, 0, width, 114));
                SetBounds(gwTotalsPanel, scale, new Rectangle(0, 0, width, 98));
                SetBounds(gwDetailsPanel, scale, new Rectangle(0, 108, width, 426));
                SetBounds(gwCurrencyButton, scale, new Rectangle(width - 148, 12, 132, 32));

                SetBounds(antigravitySyncLabel, scale, new Rectangle(2, footerY, 336, 30));
                SetBounds(geminiWebUsageButton, scale, new Rectangle(346, footerY, 96, 30));
                SetBounds(refresh, scale, new Rectangle(width - 78, footerY - 2, 34, 34));
                SyncGwRangeThumb(false);
            }

            SetBounds(pendingCard, scale, new Rectangle(0, 0, width, 122));
        }

        private void LayoutAntigravityChartAndBanner(float scale, int width)
        {
            const int chartTop = 310;
            bool showBanner = agStatusBanner != null && agStatusBanner.Visible;
            int agChartH = showBanner ? 190 : 232;
            SetBounds(agChartCard, scale, new Rectangle(0, chartTop, width, agChartH));
            SetBounds(agChartTitleLabel, scale, new Rectangle(16, 12, 166, 26));
            SetBounds(agHeatmap, scale, new Rectangle(16, 46, Math.Max(1, width - 32), agChartH - 56));
            SetBounds(agActivity, scale, new Rectangle(16, 44, Math.Max(1, width - 32), agChartH - 50));
            if (agStatusBanner != null)
                SetBounds(agStatusBanner, scale, new Rectangle(0, chartTop + agChartH + 10, width, 32));
        }

        private static bool NeedsAntigravitySyncBanner(SourceQuotaSnapshot quota, DateTime nowUtc)
        {
            if (quota == null || quota.Windows == null || quota.Windows.Count == 0) return true;
            bool hasAnyPercent = false;
            for (int index = 0; index < quota.Windows.Count; index++)
            {
                SourceQuotaWindow window = quota.Windows[index];
                if (window == null) continue;
                if (window.RemainingPercent.HasValue) hasAnyPercent = true;
                if (window.ResetsAtUtc.HasValue && window.ResetsAtUtc.Value <= nowUtc) return true;
            }
            return !hasAnyPercent;
        }

        private void UpdateAntigravityStatusBanner()
        {
            if (agStatusBanner == null) return;
            bool show = NeedsAntigravitySyncBanner(lastAntigravityQuota, DateTime.UtcNow);
            if (show)
                agStatusBanner.SetCustom("待同步", AntigravitySyncHint, UiColors.Warning);
            if (agStatusBanner.Visible != show)
            {
                agStatusBanner.Visible = show;
                DpiAwareForm form = FindForm() as DpiAwareForm;
                float scale = form == null ? 1f : Math.Max(1f, form.DpiScaleFactor);
                int width = Math.Max(320, UiDrawing.LogicalWidth(this));
                LayoutAntigravityChartAndBanner(scale, width);
            }
        }

        private static void SetBounds(Control control, float scale, Rectangle logical)
        {
            control.Bounds = new Rectangle(
                (int)Math.Round(logical.X * scale, MidpointRounding.AwayFromZero),
                (int)Math.Round(logical.Y * scale, MidpointRounding.AwayFromZero),
                (int)Math.Round(logical.Width * scale, MidpointRounding.AwayFromZero),
                (int)Math.Round(logical.Height * scale, MidpointRounding.AwayFromZero));
        }

        public void SetSource(UsageSource selected)
        {
            if (selectedSource == selected) return;
            selectedSource = selected;
            antigravityPreviewPinned = false;
            claudeCodePreviewPinned = false;
            geminiWebPreviewPinned = false;
            quotaTimer.Stop();
            countdownTimer.Stop();
            CancelPendingRequests();
            if (selected == UsageSource.Codex)
            {
                Hide();
                NotifyLiveChartVisibilityChanged();
                return;
            }

            bool connectedSource = selected != UsageSource.UstcDeepSeek;
            bool isAntigravity = selected == UsageSource.Antigravity;
            bool isClaudeCode = selected == UsageSource.ClaudeCode;
            bool isGeminiWeb = selected == UsageSource.GeminiWeb;
            agTrendPage.Visible = isAntigravity && !agLedgerSelected;
            agLedgerPage.Visible = isAntigravity && agLedgerSelected;
            ccTrendPage.Visible = isClaudeCode && !ccLedgerSelected;
            ccLedgerPage.Visible = isClaudeCode && ccLedgerSelected;
            gwPage.Visible = isGeminiWeb && !gwLedgerSelected;
            gwLedgerPage.Visible = isGeminiWeb && gwLedgerSelected;
            antigravitySyncLabel.Visible = isGeminiWeb || isAntigravity || isClaudeCode;
            antigravityStatusButton.Visible = isAntigravity;
            antigravityUsageButton.Visible = isAntigravity;
            geminiWebUsageButton.Visible = isGeminiWeb;
            antigravityModelButton.Visible = isAntigravity || isClaudeCode;
            copySetupButton.Visible = isClaudeCode;
            refresh.Visible = connectedSource;
            pendingCard.Visible = !connectedSource;

            if (connectedSource)
            {
                if (isGeminiWeb)
                {
                    UsageSnapshot cached = LoadGeminiWebQuota();
                    if (cached != null) ApplyGeminiWebQuota(cached);
                    else if (lastGeminiWebQuota != null) ApplyGeminiWebQuota(lastGeminiWebQuota);
                    else ApplyGeminiWebQuota(null);
                    geminiWebHistoryDirty = true;
                }
                else
                {
                    source = isAntigravity ? AdditionalUsageSource.Antigravity : AdditionalUsageSource.ClaudeCode;
                    if (isAntigravity)
                    {
                        antigravityQuotaRendered = false;
                        if (lastAntigravityQuota == null)
                        {
                            SourceQuotaSnapshot cached = SourceQuotaStatusLine.Load(AdditionalUsageSource.Antigravity);
                            ApplyAntigravityQuota(cached);
                        }
                        else
                        {
                            ApplyAntigravityQuota(lastAntigravityQuota);
                        }
                        ShowTotals(previousTotals[(int)source]);
                        agDetailsPanel.SetAntigravityCredits(lastAntigravityCredits, antigravityCreditsLoading, lastAntigravityLedgerAtUtc);
                    }
                    else if (isClaudeCode)
                    {
                        claudeCodeQuotaRendered = false;
                        if (lastClaudeCodeQuota == null)
                        {
                            SourceQuotaSnapshot cached = SourceQuotaStatusLine.Load(AdditionalUsageSource.ClaudeCode);
                            ApplyClaudeCodeQuota(cached);
                        }
                        else
                        {
                            ApplyClaudeCodeQuota(lastClaudeCodeQuota);
                        }
                        ShowTotals(previousTotals[(int)source]);
                    }
                }
            }

            DpiAwareForm form = FindForm() as DpiAwareForm;
            Arrange(form == null ? 1f : form.DpiScaleFactor);
            suppressVisibleRead = true;
            try { Visible = true; }
            finally { suppressVisibleRead = false; }
            if (connectedSource) ScheduleReadSelectedSource();
            Invalidate();
            NotifyLiveChartVisibilityChanged();
        }

        private void ScheduleReadSelectedSource()
        {
            if (IsSelectedSourcePreviewPinned()) return;
            deferredReadTimer.Stop();
            if (UiMotion.ShouldAnimate(this))
            {
                // Let the dock glide & entrance animation complete smoothly before disk/IPC refresh begins.
                deferredReadTimer.Start();
            }
            else
            {
                ReadSelectedSource();
            }
        }

        internal void SetAntigravityPreviewForTesting(
            SourceQuotaSnapshot quota,
            AdditionalUsageTotals totals,
            AntigravityCreditsSnapshot credits = null,
            IList<QuotaHistorySample> quotaHistorySamples = null,
            DateTime? quotaHistoryUntilUtc = null)
        {
            antigravityPreviewPinned = true;
            quotaTimer.Stop();
            CancelPendingRequests();
            if (totals != null)
            {
                previousTotals[(int)AdditionalUsageSource.Antigravity] = totals;
                lastAntigravityLedgerAtUtc = DateTime.UtcNow;
                ShowTotals(totals);
            }
            if (credits != null) lastAntigravityCredits = credits;
            antigravityQuotaLoading = false;
            antigravityCreditsLoading = false;
            ApplyAntigravityQuota(quota);
            agDetailsPanel.SetAntigravityCredits(lastAntigravityCredits, false, lastAntigravityLedgerAtUtc);
            if (quotaHistorySamples != null)
                agActivity.SetQuotaHistory(quotaHistorySamples, quotaHistoryUntilUtc ?? DateTime.UtcNow);
        }

        internal void SetClaudeCodePreviewForTesting(
            SourceQuotaSnapshot quota,
            AdditionalUsageTotals totals,
            IList<QuotaHistorySample> quotaHistorySamples = null,
            DateTime? quotaHistoryUntilUtc = null,
            UsageSnapshot accountExtras = null)
        {
            claudeCodePreviewPinned = true;
            quotaTimer.Stop();
            CancelPendingRequests();
            claudeCodeAccountExtras = accountExtras;
            previousTotals[(int)AdditionalUsageSource.ClaudeCode] = totals;
            lastClaudeCodeLedgerAtUtc = DateTime.UtcNow;
            claudeCodeTotalsLoading = false;
            ApplyClaudeCodeQuota(quota);
            ShowTotals(totals);
            if (quotaHistorySamples != null)
                ccActivity.SetQuotaHistory(quotaHistorySamples, quotaHistoryUntilUtc ?? DateTime.UtcNow);
        }

        internal void ConfigureGeminiWebForTesting(
            Func<UsageSnapshot> loadOverride,
            Func<CancellationToken, Task<UsageSnapshot>> refreshOverride,
            Func<DateTime, DateTime, List<QuotaHistorySample>> historyOverride)
        {
            geminiWebLoadOverride = loadOverride;
            geminiWebRefreshOverride = refreshOverride;
            geminiWebHistoryOverride = historyOverride;
        }

        internal void SetGeminiWebPreviewForTesting(
            UsageSnapshot quota,
            IList<QuotaHistorySample> quotaHistorySamples = null,
            DateTime? quotaHistoryUntilUtc = null,
            Func<CancellationToken, Task<UsageSnapshot>> refreshOverride = null,
            Func<UsageSnapshot> loadOverride = null,
            Func<DateTime, DateTime, List<QuotaHistorySample>> historyOverride = null)
        {
            geminiWebPreviewPinned = true;
            geminiWebHistoryGeneration++;
            geminiWebLoadOverride = loadOverride;
            geminiWebRefreshOverride = refreshOverride;
            geminiWebHistoryOverride = historyOverride;
            quotaTimer.Stop();
            CancelPendingRequests();
            geminiWebQuotaLoading = false;
            ApplyGeminiWebQuota(quota);
            if (quotaHistorySamples != null)
                gwActivity.SetQuotaHistory(quotaHistorySamples, quotaHistoryUntilUtc ?? DateTime.UtcNow);
        }

        internal Task TriggerRefreshForTestingAsync()
        {
            return RefreshAllAsync();
        }

        public async Task RefreshAllModelsAsync()
        {
            if (IsDisposed || Disposing) return;
            int generation = ++refreshGeneration;
            RunOnUi(delegate
            {
                if (!IsDisposed && !Disposing && refresh != null && !refresh.IsDisposed)
                {
                    refresh.Enabled = false;
                    refresh.DisplayText = "同步中…";
                    refresh.Text = "同步中…";
                }
            });
            try
            {
                List<Task> jobs = new List<Task>();
                if (!geminiWebPreviewPinned)
                {
                    jobs.Add(RefreshGeminiWebBackgroundAsync());
                }
                if (!antigravityPreviewPinned)
                {
                    jobs.Add(RefreshAntigravityBackgroundAsync());
                    jobs.Add(RefreshAntigravityCreditsAsync());
                }
                if (!claudeCodePreviewPinned)
                {
                    jobs.Add(RefreshClaudeCodeBackgroundAsync());
                }
                if (jobs.Count > 0) await Task.WhenAll(jobs.ToArray());
            }
            catch { }
            finally
            {
                RunOnUi(delegate
                {
                    if (generation == refreshGeneration && !IsDisposed && !Disposing &&
                        refresh != null && !refresh.IsDisposed && !refresh.Disposing)
                    {
                        refresh.DisplayText = "↻  刷新";
                        refresh.Text = "↻  刷新";
                        refresh.Enabled = true;
                    }
                });
            }
        }

        private async Task RefreshGeminiWebBackgroundAsync()
        {
            try
            {
                using (CancellationTokenSource cts = new CancellationTokenSource())
                {
                    UsageSnapshot fresh = await RefreshGeminiWebAsync(cts.Token);
                    if (fresh != null && !IsDisposed && !Disposing && !geminiWebPreviewPinned)
                    {
                        RunOnUi(delegate
                        {
                            if (IsDisposed || Disposing || geminiWebPreviewPinned) return;
                            if (lastGeminiWebQuota != null && fresh.FetchedAtUtc < lastGeminiWebQuota.FetchedAtUtc) return;
                            ApplyGeminiWebQuota(fresh);
                            geminiWebHistoryDirty = true;
                            if (Visible && selectedSource == UsageSource.GeminiWeb) LoadGeminiWebQuotaHistory();
                        });
                    }
                }
            }
            catch { }
        }

        private async Task RefreshAntigravityBackgroundAsync()
        {
            try
            {
                using (CancellationTokenSource cts = new CancellationTokenSource())
                {
                    SourceQuotaSnapshot fresh = await SourceQuotaStatusLine.RefreshAntigravityAsync(cts.Token);
                    SourceQuotaSnapshot resolved = fresh ?? SourceQuotaStatusLine.Load(AdditionalUsageSource.Antigravity);
                    AdditionalUsageTotals totals = await Task.Run(delegate
                    {
                        return AdditionalUsageReader.Read(AdditionalUsageSource.Antigravity, cts.Token);
                    });
                    if (IsDisposed || Disposing || antigravityPreviewPinned) return;
                    RunOnUi(delegate
                    {
                        if (IsDisposed || Disposing || antigravityPreviewPinned) return;
                        if (totals != null)
                        {
                            previousTotals[(int)AdditionalUsageSource.Antigravity] = totals;
                            lastAntigravityLedgerAtUtc = DateTime.UtcNow;
                        }
                        if (resolved != null)
                        {
                            ApplyAntigravityQuota(resolved);
                            antigravityHistoryDirty = true;
                            if (Visible && selectedSource == UsageSource.Antigravity) LoadAntigravityQuotaHistory();
                        }
                        if (selectedSource == UsageSource.Antigravity && totals != null) ShowTotals(totals);
                    });
                }
            }
            catch { }
        }

        private async Task RefreshClaudeCodeBackgroundAsync()
        {
            try
            {
                using (CancellationTokenSource cts = new CancellationTokenSource())
                {
                    SourceQuotaSnapshot fresh = null;
                    AdditionalUsageTotals totals = await Task.Run(delegate
                    {
                        fresh = SourceQuotaStatusLine.Load(AdditionalUsageSource.ClaudeCode);
                        return AdditionalUsageReader.Read(AdditionalUsageSource.ClaudeCode, cts.Token);
                    });
                    if (IsDisposed || Disposing || claudeCodePreviewPinned) return;
                    RunOnUi(delegate
                    {
                        if (IsDisposed || Disposing || claudeCodePreviewPinned) return;
                        if (totals != null)
                        {
                            previousTotals[(int)AdditionalUsageSource.ClaudeCode] = totals;
                            lastClaudeCodeLedgerAtUtc = DateTime.UtcNow;
                        }
                        if (fresh != null)
                        {
                            ApplyClaudeCodeQuota(fresh);
                            claudeCodeHistoryDirty = true;
                            if (Visible && selectedSource == UsageSource.ClaudeCode) LoadClaudeCodeQuotaHistory();
                        }
                        if (selectedSource == UsageSource.ClaudeCode && totals != null) ShowTotals(totals);
                    });
                }
            }
            catch { }
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (quotaTimer == null || Disposing || IsDisposed) return;
            if (!Visible)
            {
                quotaTimer.Stop();
                countdownTimer.Stop();
                CancelPendingRequests();
            }
            else if (!suppressVisibleRead && selectedSource != UsageSource.Codex && selectedSource != UsageSource.UstcDeepSeek)
            {
                ScheduleReadSelectedSource();
            }
            NotifyLiveChartVisibilityChanged();
        }

        private void NotifyLiveChartVisibilityChanged()
        {
            EventHandler handler = LiveChartVisibilityChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private static void CancelSilently(CancellationTokenSource cts)
        {
            if (cts == null) return;
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        private void RunOnUi(Action action)
        {
            if (action == null || IsDisposed || Disposing || !IsHandleCreated) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(action); }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
                return;
            }
            action();
        }

        private void CancelPendingRequests()
        {
            // Only signal cancellation here; each async request owns and disposes its own CTS in finally.
            if (deferredReadTimer != null) deferredReadTimer.Stop();
            refreshGeneration++;
            geminiWebHistoryGeneration++;
            CancelSilently(pending);
            pending = null;
            CancelSilently(antigravityQuotaPending);
            antigravityQuotaPending = null;
            CancelSilently(antigravityCreditsPending);
            antigravityCreditsPending = null;
            CancelSilently(geminiWebQuotaPending);
            geminiWebQuotaPending = null;
            antigravityQuotaLoading = false;
            antigravityCreditsLoading = false;
            claudeCodeTotalsLoading = false;
            geminiWebQuotaLoading = false;
            if (!IsDisposed && !Disposing && !InvokeRequired &&
                refresh != null && !refresh.IsDisposed && !refresh.Disposing)
            {
                refresh.Text = "↻  刷新";
                refresh.Enabled = true;
            }
        }

        private async void ReadSelectedSource()
        {
            if (selectedSource == UsageSource.GeminiWeb)
            {
                quotaTimer.Start();
                countdownTimer.Start();
                UsageSnapshot cached = LoadGeminiWebQuota();
                if (cached != null && (lastGeminiWebQuota == null || cached.FetchedAtUtc > lastGeminiWebQuota.FetchedAtUtc))
                    ApplyGeminiWebQuota(cached);
                else if (lastGeminiWebQuota == null)
                    ApplyGeminiWebQuota(null);
                geminiWebHistoryDirty = true;
                LoadGeminiWebQuotaHistory();
                await RefreshAllAsync();
                return;
            }
            UpdateQuota(true);
            quotaTimer.Start();
            countdownTimer.Start();
            if (selectedSource == UsageSource.Antigravity)
            {
                LoadAntigravityQuotaHistory();
                await RefreshAllAsync();
                return;
            }
            if (selectedSource == UsageSource.ClaudeCode)
            {
                LoadClaudeCodeQuotaHistory();
                await RefreshAllAsync();
                return;
            }
            await RefreshTotalsAsync();
        }

        private async Task RefreshAllAsync()
        {
            if (selectedSource == UsageSource.GeminiWeb)
            {
                geminiWebPreviewPinned = false;
                int generation = ++refreshGeneration;
                refresh.Enabled = false;
                refresh.Text = "同步中…";
                try
                {
                    UsageSnapshot cached = LoadGeminiWebQuota();
                    if (cached != null && (lastGeminiWebQuota == null || cached.FetchedAtUtc > lastGeminiWebQuota.FetchedAtUtc))
                        ApplyGeminiWebQuota(cached);
                    await RefreshGeminiWebQuotaAsync();
                }
                finally
                {
                    RunOnUi(delegate
                    {
                        if (generation == refreshGeneration && !IsDisposed && !Disposing &&
                            refresh != null && !refresh.IsDisposed && !refresh.Disposing)
                        {
                            refresh.Text = "↻  刷新";
                            refresh.Enabled = true;
                        }
                    });
                }
                return;
            }

            if (selectedSource == UsageSource.Antigravity)
            {
                antigravityPreviewPinned = false;
                int generation = ++refreshGeneration;
                refresh.Enabled = false;
                refresh.Text = "同步中…";
                try
                {
                    Task quotaTask = RefreshAntigravityQuotaAsync();
                    Task creditsTask = RefreshAntigravityCreditsAsync();
                    Task totalsTask = RefreshTotalsAsync();
                    await Task.WhenAll(quotaTask, creditsTask, totalsTask);
                }
                finally
                {
                    RunOnUi(delegate
                    {
                        if (generation == refreshGeneration && !IsDisposed && !Disposing &&
                            refresh != null && !refresh.IsDisposed && !refresh.Disposing)
                        {
                            refresh.Text = "↻  刷新";
                            refresh.Enabled = true;
                        }
                    });
                }
                return;
            }

            if (selectedSource == UsageSource.ClaudeCode)
            {
                claudeCodePreviewPinned = false;
                int generation = ++refreshGeneration;
                refresh.Enabled = false;
                refresh.Text = "同步中…";
                try
                {
                    UpdateQuota(true);
                    claudeCodeHistoryDirty = true;
                    LoadClaudeCodeQuotaHistory();
                    await RefreshTotalsAsync();
                }
                finally
                {
                    RunOnUi(delegate
                    {
                        if (generation == refreshGeneration && !IsDisposed && !Disposing &&
                            refresh != null && !refresh.IsDisposed && !refresh.Disposing)
                        {
                            refresh.Text = "↻  刷新";
                            refresh.Enabled = true;
                        }
                    });
                }
                return;
            }

            UpdateQuota(false);
            await RefreshTotalsAsync();
        }

        private async Task RefreshAntigravityQuotaAsync()
        {
            CancelSilently(antigravityQuotaPending);
            CancellationTokenSource request = new CancellationTokenSource();
            CancellationToken token = request.Token;
            int reqGen = refreshGeneration;
            antigravityQuotaPending = request;
            antigravityQuotaLoading = true;
            UpdateAntigravitySyncStatus();
            try
            {
                SourceQuotaSnapshot fresh = await SourceQuotaStatusLine.RefreshAntigravityAsync(token);
                if (antigravityQuotaPending != request || token.IsCancellationRequested ||
                    IsDisposed || Disposing || selectedSource != UsageSource.Antigravity)
                    return;

                SourceQuotaSnapshot fallback = fresh == null
                    ? SourceQuotaStatusLine.Load(AdditionalUsageSource.Antigravity)
                    : null;
                RunOnUi(delegate
                {
                    if (reqGen != refreshGeneration || IsDisposed || Disposing ||
                        selectedSource != UsageSource.Antigravity)
                        return;
                    if (fresh != null)
                    {
                        ApplyAntigravityQuota(fresh);
                        antigravityHistoryDirty = true;
                        LoadAntigravityQuotaHistory();
                    }
                    else if (fallback != null)
                    {
                        ApplyAntigravityQuota(fallback);
                    }
                });
            }
            catch (OperationCanceledException) { }
            finally
            {
                if (antigravityQuotaPending == request)
                {
                    antigravityQuotaPending = null;
                    antigravityQuotaLoading = false;
                    RunOnUi(delegate
                    {
                        if (reqGen == refreshGeneration && !IsDisposed && !Disposing &&
                            selectedSource == UsageSource.Antigravity)
                            UpdateAntigravitySyncStatus();
                    });
                }
                request.Dispose();
            }
        }

        private async Task RefreshAntigravityCreditsAsync()
        {
            CancelSilently(antigravityCreditsPending);
            CancellationTokenSource request = new CancellationTokenSource();
            CancellationToken token = request.Token;
            int reqGen = refreshGeneration;
            antigravityCreditsPending = request;
            antigravityCreditsLoading = true;
            agDetailsPanel.SetAntigravityCredits(lastAntigravityCredits, true, lastAntigravityLedgerAtUtc);
            agAccountCard.SetAntigravityData(lastAntigravityQuota == null ? null : lastAntigravityQuota.PlanType,
                lastAntigravityCredits, true, selectedQuotaGroup);
            try
            {
                AntigravityCreditsSnapshot credits = await SourceQuotaStatusLine.RefreshAntigravityCreditsAsync(token);
                if (antigravityCreditsPending != request || token.IsCancellationRequested ||
                    IsDisposed || Disposing)
                    return;
                if (credits != null) lastAntigravityCredits = credits;
            }
            catch (OperationCanceledException) { }
            finally
            {
                if (antigravityCreditsPending == request)
                {
                    antigravityCreditsPending = null;
                    antigravityCreditsLoading = false;
                    RunOnUi(delegate
                    {
                        if (reqGen == refreshGeneration && !IsDisposed && !Disposing)
                        {
                            agDetailsPanel.SetAntigravityCredits(lastAntigravityCredits, false, lastAntigravityLedgerAtUtc);
                            agAccountCard.SetAntigravityData(lastAntigravityQuota == null ? null : lastAntigravityQuota.PlanType,
                                lastAntigravityCredits, false, selectedQuotaGroup);
                        }
                    });
                }
                request.Dispose();
            }
        }

        private async void LoadAntigravityQuotaHistory()
        {
            if (antigravityPreviewPinned || antigravityHistoryLoading || !antigravityHistoryDirty ||
                selectedSource != UsageSource.Antigravity || agLedgerSelected ||
                (agActivity.Period != UsageChartPeriod.SessionQuota && agActivity.Period != UsageChartPeriod.WeeklyQuota))
                return;
            antigravityHistoryLoading = true;
            antigravityHistoryDirty = false;
            AntigravityQuotaGroup group = selectedQuotaGroup;
            agActivity.SetQuotaLoading();
            try
            {
                DateTime untilUtc = DateTime.UtcNow;
                List<QuotaHistorySample> samples = await Task.Run(delegate
                {
                    return SourceQuotaStatusLine.ReadAntigravityHistory(group, untilUtc.AddDays(-7).AddMinutes(-15), untilUtc.AddTicks(1));
                });
                RunOnUi(delegate
                {
                    if (!IsDisposed && !Disposing && selectedQuotaGroup == group)
                        agActivity.SetQuotaHistory(samples, untilUtc);
                });
            }
            finally { antigravityHistoryLoading = false; }
            if (antigravityHistoryDirty)
                RunOnUi(delegate { if (!IsDisposed && !Disposing && antigravityHistoryDirty) LoadAntigravityQuotaHistory(); });
        }

        private async void LoadClaudeCodeQuotaHistory()
        {
            if (claudeCodePreviewPinned || claudeCodeHistoryLoading || !claudeCodeHistoryDirty ||
                selectedSource != UsageSource.ClaudeCode || ccLedgerSelected ||
                (ccActivity.Period != UsageChartPeriod.SessionQuota && ccActivity.Period != UsageChartPeriod.WeeklyQuota))
                return;
            claudeCodeHistoryLoading = true;
            claudeCodeHistoryDirty = false;
            ccActivity.SetQuotaLoading();
            try
            {
                DateTime untilUtc = DateTime.UtcNow;
                List<QuotaHistorySample> samples = await Task.Run(delegate
                {
                    return SourceQuotaStatusLine.ReadClaudeCodeHistory(untilUtc.AddDays(-7).AddMinutes(-15), untilUtc.AddTicks(1));
                });
                RunOnUi(delegate
                {
                    if (!IsDisposed && !Disposing && selectedSource == UsageSource.ClaudeCode)
                        ccActivity.SetQuotaHistory(samples, untilUtc);
                });
            }
            finally { claudeCodeHistoryLoading = false; }
            if (claudeCodeHistoryDirty)
                RunOnUi(delegate { if (!IsDisposed && !Disposing && claudeCodeHistoryDirty) LoadClaudeCodeQuotaHistory(); });
        }

        private UsageSnapshot LoadGeminiWebQuota()
        {
            return geminiWebLoadOverride != null ? geminiWebLoadOverride() : GeminiWebQuota.Default.Load();
        }

        private Task<UsageSnapshot> RefreshGeminiWebAsync(CancellationToken token)
        {
            return geminiWebRefreshOverride != null
                ? geminiWebRefreshOverride(token)
                : GeminiWebQuota.Default.RefreshAsync(token);
        }

        private List<QuotaHistorySample> ReadGeminiWebHistory(DateTime fromUtc, DateTime untilUtc)
        {
            return geminiWebHistoryOverride != null
                ? geminiWebHistoryOverride(fromUtc, untilUtc)
                : GeminiWebQuota.Default.ReadHistory(fromUtc, untilUtc);
        }

        private async Task RefreshGeminiWebQuotaAsync()
        {
            CancelSilently(geminiWebQuotaPending);
            CancellationTokenSource request = new CancellationTokenSource();
            CancellationToken token = request.Token;
            int reqGen = refreshGeneration;
            geminiWebQuotaPending = request;
            geminiWebQuotaLoading = true;
            UpdateGeminiWebSyncStatus();
            try
            {
                UsageSnapshot fresh = await RefreshGeminiWebAsync(token);
                if (geminiWebQuotaPending != request || token.IsCancellationRequested ||
                    IsDisposed || Disposing || selectedSource != UsageSource.GeminiWeb)
                    return;
                if (fresh != null)
                {
                    RunOnUi(delegate
                    {
                        if (reqGen != refreshGeneration || IsDisposed || Disposing ||
                            selectedSource != UsageSource.GeminiWeb)
                            return;
                        if (lastGeminiWebQuota != null && fresh.FetchedAtUtc < lastGeminiWebQuota.FetchedAtUtc)
                            return;
                        ApplyGeminiWebQuota(fresh);
                        geminiWebHistoryDirty = true;
                        LoadGeminiWebQuotaHistory();
                    });
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                if (geminiWebQuotaPending == request)
                {
                    geminiWebQuotaPending = null;
                    geminiWebQuotaLoading = false;
                    RunOnUi(delegate
                    {
                        if (reqGen == refreshGeneration && !IsDisposed && !Disposing &&
                            selectedSource == UsageSource.GeminiWeb)
                            UpdateGeminiWebSyncStatus();
                    });
                }
                request.Dispose();
            }
        }

        private async void LoadGeminiWebQuotaHistory()
        {
            if (geminiWebPreviewPinned || geminiWebHistoryLoading || !geminiWebHistoryDirty ||
                selectedSource != UsageSource.GeminiWeb)
                return;
            geminiWebHistoryLoading = true;
            geminiWebHistoryDirty = false;
            int histGen = ++geminiWebHistoryGeneration;
            gwActivity.SetQuotaLoading();
            try
            {
                DateTime untilUtc = DateTime.UtcNow;
                List<QuotaHistorySample> samples = await Task.Run(delegate
                {
                    return ReadGeminiWebHistory(untilUtc.AddDays(-7).AddMinutes(-15), untilUtc.AddTicks(1));
                });
                RunOnUi(delegate
                {
                    if (!geminiWebPreviewPinned && histGen == geminiWebHistoryGeneration &&
                        !IsDisposed && !Disposing && selectedSource == UsageSource.GeminiWeb)
                        gwActivity.SetQuotaHistory(samples, untilUtc);
                });
            }
            finally { geminiWebHistoryLoading = false; }
            if (geminiWebHistoryDirty && !geminiWebPreviewPinned)
                RunOnUi(delegate { if (!IsDisposed && !Disposing && geminiWebHistoryDirty && !geminiWebPreviewPinned) LoadGeminiWebQuotaHistory(); });
        }

        private void ApplyGeminiWebQuota(UsageSnapshot snapshot)
        {
            lastGeminiWebQuota = snapshot;
            UsageWindowSnapshot primary = snapshot == null ? null : snapshot.Primary;
            UsageWindowSnapshot secondary = snapshot == null ? null : snapshot.Secondary;
            if (primary != null && string.IsNullOrEmpty(primary.Key)) primary.Key = "primary";
            if (secondary != null && string.IsNullOrEmpty(secondary.Key)) secondary.Key = "secondary";
            gwPrimaryCard.SetWindow(primary);
            gwSecondaryCard.SetWindow(secondary);
            gwActivity.SetSnapshot(snapshot);
            gwTotalsPanel.SetSnapshot(snapshot);
            gwDetailsPanel.SetSnapshot(snapshot);
            bool hasLocalStats = snapshot != null && snapshot.LocalTokenUsage != null;
            gwLedgerEmptyCard.Visible = !hasLocalStats;
            gwTotalsPanel.Visible = hasLocalStats;
            gwDetailsPanel.Visible = hasLocalStats;
            UpdateGeminiWebStatusBanner();
            if (selectedSource == UsageSource.GeminiWeb) UpdateGeminiWebSyncStatus();
            EventHandler planHandler = AntigravityPlanChanged;
            if (planHandler != null) planHandler(this, EventArgs.Empty);
        }

        internal void PollGeminiWebCacheForTesting()
        {
            UpdateQuota(false);
        }

        private void UpdateGeminiWebStatusBanner()
        {
            if (gwStatusBanner == null) return;
            UsageSnapshot quota = lastGeminiWebQuota;
            if (quota == null || (quota.Primary == null && quota.Secondary == null))
            {
                gwStatusBanner.SetCustom("待同步", GeminiWebSyncHint, UiColors.Warning);
                return;
            }
            DateTime nowUtc = DateTime.UtcNow;
            bool pExpired = quota.Primary != null && quota.Primary.ResetsAtUtc.HasValue && quota.Primary.ResetsAtUtc.Value <= nowUtc;
            bool sExpired = quota.Secondary != null && quota.Secondary.ResetsAtUtc.HasValue && quota.Secondary.ResetsAtUtc.Value <= nowUtc;
            if (pExpired || sExpired)
            {
                gwStatusBanner.SetCustom("待同步", GeminiWebSyncHint, UiColors.Warning);
                return;
            }
            decimal? lowest = null;
            if (quota.Primary != null)
                lowest = UsageCardControl.ResolveRemainingExact(quota.Primary);
            if (quota.Secondary != null)
            {
                decimal sec = UsageCardControl.ResolveRemainingExact(quota.Secondary);
                lowest = lowest.HasValue ? Math.Min(lowest.Value, sec) : sec;
            }
            if (lowest.HasValue && lowest.Value <= 0m)
                gwStatusBanner.SetCustom("额度已耗尽", "请查看对应窗口的重置时间", UiColors.Danger);
            else if (lowest.HasValue && lowest.Value <= 10m)
                gwStatusBanner.SetCustom("剩余额度较低", "建议留意最近的额度重置时间", UiColors.Danger);
            else if (lowest.HasValue && lowest.Value <= 25m)
                gwStatusBanner.SetCustom("剩余额度偏紧", "仍可继续使用，注意窗口余量", UiColors.Warning);
            else
                gwStatusBanner.SetCustom("剩余额度充足", "5 小时与 7 天窗口均可正常使用", UiColors.Success);
        }

        private void UpdateGeminiWebSyncStatus()
        {
            antigravitySyncLabel.ForeColor = UiColors.Muted;
            bool hasFetched = lastGeminiWebQuota != null && lastGeminiWebQuota.FetchedAtUtc != default(DateTime);
            if (hasFetched)
            {
                antigravitySyncLabel.Text = DisplayFormatting.FormatFetched(lastGeminiWebQuota.FetchedAtUtc);
                return;
            }
            antigravitySyncLabel.Text = geminiWebQuotaLoading
                ? "正在读取 Gemini Web 额度…"
                : "请先在 Chrome 或 Edge 打开官方用量页后刷新";
        }

        private async Task RefreshTotalsAsync()
        {
            CancelSilently(pending);
            CancellationTokenSource request = new CancellationTokenSource();
            CancellationToken token = request.Token;
            int reqGen = refreshGeneration;
            pending = request;
            AdditionalUsageSource selected = source;
            if (selected == AdditionalUsageSource.ClaudeCode)
            {
                claudeCodeTotalsLoading = true;
                UpdateClaudeCodeSyncStatus();
            }
            ShowTotals(previousTotals[(int)selected]);
            try
            {
                CurrencyDisplayState currencySnapshot = new CurrencyDisplayState
                {
                    ShowCny = currentCurrency.ShowCny,
                    UsdToCnyRate = currentCurrency.UsdToCnyRate,
                    RateDateUtc = currentCurrency.RateDateUtc
                };
                AdditionalUsageTotals totals = await Task.Run(delegate
                {
                    AdditionalUsageTotals read = AdditionalUsageReader.Read(selected, token);
                    if (read != null && read.LocalUsage != null)
                    {
                        if (selected == AdditionalUsageSource.Antigravity)
                            read.EstimateAudit = AdditionalUsageReader.UpdateAntigravityEstimateAudit(read.LocalUsage, currencySnapshot);
                        else if (selected == AdditionalUsageSource.ClaudeCode)
                            read.EstimateAudit = AdditionalUsageReader.UpdateClaudeCodeEstimateAudit(read.LocalUsage, currencySnapshot);
                    }
                    return read;
                }, token);
                if (pending != request || token.IsCancellationRequested || IsDisposed || Disposing) return;
                previousTotals[(int)selected] = totals;
                if (selected == AdditionalUsageSource.Antigravity)
                    lastAntigravityLedgerAtUtc = DateTime.UtcNow;
                else if (selected == AdditionalUsageSource.ClaudeCode)
                    lastClaudeCodeLedgerAtUtc = DateTime.UtcNow;
                RunOnUi(delegate
                {
                    if (reqGen == refreshGeneration && !IsDisposed && !Disposing)
                        ShowTotals(totals);
                });
            }
            catch (OperationCanceledException) { }
            catch (ArgumentException)
            {
                RunOnUi(delegate
                {
                    if (reqGen == refreshGeneration && !IsDisposed && !Disposing && selectedSource == UsageSource.ClaudeCode)
                    {
                        antigravitySyncLabel.ForeColor = UiColors.Warning;
                        antigravitySyncLabel.Text = "暂时无法读取 Claude Code 本机记录";
                    }
                });
            }
            finally
            {
                if (pending == request)
                {
                    pending = null;
                    if (selected == AdditionalUsageSource.ClaudeCode)
                    {
                        claudeCodeTotalsLoading = false;
                        RunOnUi(delegate
                        {
                            if (reqGen == refreshGeneration && !IsDisposed && !Disposing &&
                                selectedSource == UsageSource.ClaudeCode)
                                UpdateClaudeCodeSyncStatus();
                        });
                    }
                }
                request.Dispose();
            }
        }

        private void ShowTotals(AdditionalUsageTotals totals)
        {
            if (selectedSource == UsageSource.Antigravity)
            {
                UsageSnapshot agSnap = BuildAntigravityUsageSnapshot();
                agHeroCard.SetLocalUsage(agSnap.LocalTokenUsage);
                agAccountCard.SetAntigravityData(lastAntigravityQuota == null ? null : lastAntigravityQuota.PlanType,
                    lastAntigravityCredits, antigravityCreditsLoading, selectedQuotaGroup);
                agCostCard.SetSnapshot(agSnap);
                agHeatmap.SetSnapshot(agSnap);
                agTotalsPanel.SetSnapshot(agSnap);
                agDetailsPanel.SetSnapshot(agSnap);
                agDetailsPanel.SetAntigravityCredits(lastAntigravityCredits, antigravityCreditsLoading, lastAntigravityLedgerAtUtc);
                SyncAntigravityActivitySnapshot();
                antigravityModelButton.Enabled = agSnap.LocalTokenUsage != null &&
                    agSnap.LocalTokenUsage.ModelUsage != null && agSnap.LocalTokenUsage.ModelUsage.Count > 0;
            }
            else if (selectedSource == UsageSource.ClaudeCode)
            {
                UsageSnapshot ccSnap = BuildClaudeCodeUsageSnapshot();
                ccHeroCard.SetSnapshot(ccSnap);
                ccAccountCard.SetClaudeCodeData(ccSnap, lastClaudeCodeQuota);
                ccCostCard.SetSnapshot(ccSnap);
                ccHeatmap.SetSnapshot(ccSnap);
                if ((ccSnap.LocalTokenUsage == null || ccSnap.LocalTokenUsage.DailyHistory == null) &&
                    totals != null && totals.RecentDays != null && totals.RecentDays.Count > 0)
                    ccHeatmap.SetLocalDays(totals.RecentDays);
                ccTotalsPanel.SetSnapshot(ccSnap);
                ccDetailsPanel.SetSnapshot(ccSnap);
                ccDetailsPanel.SetClaudeCodeQuota(lastClaudeCodeQuota, lastClaudeCodeLedgerAtUtc);
                SyncClaudeCodeActivitySnapshot();
                antigravityModelButton.Enabled = ccSnap.LocalTokenUsage != null &&
                    ccSnap.LocalTokenUsage.ModelUsage != null && ccSnap.LocalTokenUsage.ModelUsage.Count > 0;
                UpdateClaudeCodeSyncStatus();
            }
        }

        private void SyncAntigravityActivitySnapshot()
        {
            UsageSnapshot agSnap = BuildAntigravityUsageSnapshot();
            agActivity.SetSnapshot(agSnap);
            agHeatmap.SetSnapshot(agSnap);
        }

        private void SyncClaudeCodeActivitySnapshot()
        {
            UsageSnapshot ccSnap = BuildClaudeCodeUsageSnapshot();
            ccActivity.SetSnapshot(ccSnap);
            ccHeatmap.SetSnapshot(ccSnap);
            AdditionalUsageTotals totals = CurrentClaudeCodeTotals;
            if ((ccSnap.LocalTokenUsage == null || ccSnap.LocalTokenUsage.DailyHistory == null) &&
                totals != null && totals.RecentDays != null && totals.RecentDays.Count > 0)
            {
                ccActivity.SetLocalDays(totals.RecentDays);
                ccHeatmap.SetLocalDays(totals.RecentDays);
            }
        }

        private void ApplyAntigravityQuota(SourceQuotaSnapshot snapshot)
        {
            antigravityQuotaRendered = true;
            lastAntigravityQuota = snapshot;
            SourceQuotaWindow gemini5h = snapshot == null ? null : snapshot.FindWindow(AntigravityQuotaBuckets.GeminiFiveHours);
            SourceQuotaWindow gemini7d = snapshot == null ? null : snapshot.FindWindow(AntigravityQuotaBuckets.GeminiWeekly);
            SourceQuotaWindow claudeGpt5h = snapshot == null ? null : snapshot.FindWindow(AntigravityQuotaBuckets.ClaudeGptFiveHours);
            SourceQuotaWindow claudeGpt7d = snapshot == null ? null : snapshot.FindWindow(AntigravityQuotaBuckets.ClaudeGptWeekly);

            AdditionalUsageTotals agTotals = CurrentAntigravityTotals;
            agHeroCard.SetData(gemini5h, gemini7d, claudeGpt5h, claudeGpt7d, agTotals == null ? null : agTotals.LocalUsage);
            agAccountCard.SetAntigravityData(snapshot == null ? null : snapshot.PlanType,
                lastAntigravityCredits, antigravityCreditsLoading, selectedQuotaGroup);
            UsageSnapshot agSnap = BuildAntigravityUsageSnapshot();
            agCostCard.SetSnapshot(agSnap);
            SyncAntigravityActivitySnapshot();
            UpdateAntigravityStatusBanner();
            if (selectedSource == UsageSource.Antigravity) UpdateAntigravitySyncStatus();

            string planType = snapshot == null ? null : snapshot.PlanType;
            DateTime? planAt = snapshot == null ? (DateTime?)null : snapshot.PlanObservedAtUtc;
            if (!string.Equals(planType, lastObservedAgPlanType, StringComparison.Ordinal) || planAt != lastObservedAgPlanAtUtc)
            {
                lastObservedAgPlanType = planType;
                lastObservedAgPlanAtUtc = planAt;
                EventHandler handler = AntigravityPlanChanged;
                if (handler != null) handler(this, EventArgs.Empty);
            }
            else if (selectedSource == UsageSource.Antigravity)
            {
                EventHandler handler = AntigravityPlanChanged;
                if (handler != null) handler(this, EventArgs.Empty);
            }
        }

        private void ApplyClaudeCodeQuota(SourceQuotaSnapshot snapshot)
        {
            claudeCodeQuotaRendered = true;
            lastClaudeCodeQuota = snapshot;
            UsageSnapshot combined = BuildClaudeCodeUsageSnapshot();
            if (combined.Primary != null && string.IsNullOrEmpty(combined.Primary.Key))
                combined.Primary.Key = "primary";
            if (combined.Secondary != null && string.IsNullOrEmpty(combined.Secondary.Key))
                combined.Secondary.Key = "secondary";
            ccHeroCard.SetSnapshot(combined);
            ccAccountCard.SetClaudeCodeData(combined, snapshot);
            ccCostCard.SetSnapshot(combined);
            ccTotalsPanel.SetSnapshot(combined);
            ccDetailsPanel.SetSnapshot(combined);
            ccDetailsPanel.SetClaudeCodeQuota(snapshot, lastClaudeCodeLedgerAtUtc);
            SyncClaudeCodeActivitySnapshot();
            if (selectedSource == UsageSource.ClaudeCode) UpdateClaudeCodeSyncStatus();

            string planType = combined.PlanType;
            if (!string.Equals(planType, lastObservedCcPlanType, StringComparison.Ordinal) ||
                selectedSource == UsageSource.ClaudeCode)
            {
                lastObservedCcPlanType = planType;
                EventHandler handler = AntigravityPlanChanged;
                if (handler != null) handler(this, EventArgs.Empty);
            }
        }

        private void UpdateAntigravitySyncStatus()
        {
            bool hasObserved = lastAntigravityQuota != null && lastAntigravityQuota.ObservedAtUtc != default(DateTime);
            antigravitySyncLabel.ForeColor = UiColors.Muted;
            if (hasObserved)
            {
                antigravitySyncLabel.Text = DisplayFormatting.FormatFetched(lastAntigravityQuota.ObservedAtUtc);
                return;
            }
            antigravitySyncLabel.Text = antigravityQuotaLoading
                ? "正在读取 Antigravity 订阅额度…"
                : "暂未连接到 Antigravity 桌面版，请打开并登录后刷新";
        }

        private void UpdateClaudeCodeSyncStatus()
        {
            antigravitySyncLabel.ForeColor = UiColors.Muted;
            bool hasObserved = lastClaudeCodeQuota != null && lastClaudeCodeQuota.ObservedAtUtc != default(DateTime);
            if (hasObserved)
            {
                antigravitySyncLabel.Text = DisplayFormatting.FormatFetched(lastClaudeCodeQuota.ObservedAtUtc);
                return;
            }
            if (claudeCodeTotalsLoading)
            {
                antigravitySyncLabel.Text = "正在读取 Claude Code 本机记录…";
                return;
            }
            AdditionalUsageTotals totals = CurrentClaudeCodeTotals;
            bool hasLocal = totals != null && totals.LocalTotal > 0;
            antigravitySyncLabel.Text = hasLocal
                ? "等待 Claude Code 状态栏同步"
                : "等待 Claude Code 状态栏同步，可点击「复制连接设置」接入";
        }

        private void OpenExternalUrl(string url)
        {
            if (MainForm.TryOpenUrl(url)) return;
            antigravitySyncLabel.ForeColor = UiColors.Warning;
            antigravitySyncLabel.Text = "无法打开链接，请检查默认浏览器设置。";
        }

        internal string GetFooterToolTipForTesting(Control control)
        {
            return control == null ? string.Empty : (footerToolTip.GetToolTip(control) ?? string.Empty);
        }

        private void UpdateQuota(bool force)
        {
            if (IsSelectedSourcePreviewPinned()) return;
            if (selectedSource == UsageSource.GeminiWeb)
            {
                if (!Visible) return;
                UsageSnapshot cached = LoadGeminiWebQuota();
                if (cached == null) return;
                if (!force && lastGeminiWebQuota != null && cached.FetchedAtUtc <= lastGeminiWebQuota.FetchedAtUtc)
                    return;
                ApplyGeminiWebQuota(cached);
                geminiWebHistoryDirty = true;
                LoadGeminiWebQuotaHistory();
                return;
            }
            SourceQuotaSnapshot snapshot = SourceQuotaStatusLine.Load(source);
            if (selectedSource == UsageSource.Antigravity)
            {
                bool planChanged = snapshot != null &&
                    (!string.Equals(snapshot.PlanType, lastObservedAgPlanType, StringComparison.Ordinal) ||
                     snapshot.PlanObservedAtUtc != lastObservedAgPlanAtUtc);
                if (!force && !planChanged && lastAntigravityQuota != null && snapshot != null &&
                    snapshot.ObservedAtUtc <= lastAntigravityQuota.ObservedAtUtc)
                    return;
                if (!force && snapshot == null && lastAntigravityQuota != null)
                    return;
                if (antigravityQuotaRendered && snapshot == null && lastAntigravityQuota == null)
                    return;
                ApplyAntigravityQuota(snapshot);
                antigravityHistoryDirty = true;
                LoadAntigravityQuotaHistory();
                return;
            }

            if (selectedSource == UsageSource.ClaudeCode)
            {
                bool planChanged = snapshot != null &&
                    !string.Equals(snapshot.PlanType, lastObservedCcPlanType, StringComparison.Ordinal);
                if (!force && !planChanged && claudeCodeQuotaRendered &&
                    ((snapshot == null && lastClaudeCodeQuota == null) ||
                     (snapshot != null && lastClaudeCodeQuota != null && snapshot.ObservedAtUtc == lastClaudeCodeQuota.ObservedAtUtc)))
                    return;
                ApplyClaudeCodeQuota(snapshot);
                claudeCodeHistoryDirty = true;
                LoadClaudeCodeQuotaHistory();
            }
        }

        private void CopySetup()
        {
            string configuration = SourceQuotaStatusLine.BuildConfiguration(source, Application.ExecutablePath);
            if (configuration == null)
            {
                MessageBox.Show(this, "请把 UsagePeek 放在路径不含特殊符号的文件夹，再复制连接设置。",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string configDir = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
            string settingsPath = source == AdditionalUsageSource.ClaudeCode
                ? string.IsNullOrWhiteSpace(configDir) ? @"%USERPROFILE%\.claude\settings.json" : Path.Combine(configDir, "settings.json")
                : @"%USERPROFILE%\.gemini\antigravity-cli\settings.json";
            try { Clipboard.SetText(configuration); }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                MessageBox.Show(this, "剪贴板暂不可用，请重试。", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            MessageBox.Show(this, "已复制 statusLine 设置。把它合并到以下文件，然后重新打开 CLI。\r\n\r\n" +
                settingsPath + "\r\n\r\n如果已有 statusLine，请先备份原设置。",
                Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                CancelPendingRequests();
                if (quotaTimer != null) quotaTimer.Dispose();
                if (countdownTimer != null) countdownTimer.Dispose();
                if (deferredReadTimer != null) deferredReadTimer.Dispose();
                if (agRangeChrome != null) agRangeChrome.Dispose();
                if (agLiveStyleChrome != null) agLiveStyleChrome.Dispose();
                if (agGroupChrome != null) agGroupChrome.Dispose();
                if (ccRangeChrome != null) ccRangeChrome.Dispose();
                if (ccLiveStyleChrome != null) ccLiveStyleChrome.Dispose();
                if (gwRangeChrome != null) gwRangeChrome.Dispose();
                footerToolTip.Dispose();
            }
            base.Dispose(disposing);
        }

        private static RoundedButton AddButton(Control parent, string text, Rectangle bounds, Action click)
        {
            RoundedButton button = new RoundedButton
            {
                Text = text,
                Bounds = bounds,
                Font = UiFonts.Create("Microsoft YaHei UI", 9f)
            };
            UiDrawing.StyleButton(button, false);
            button.Click += delegate { click(); };
            parent.Controls.Add(button);
            return button;
        }

        private static Label AddLabel(Control parent, string text, Rectangle bounds, float size, Color color, bool bold = false)
        {
            SurfacePanel surface = parent as SurfacePanel;
            GlassLabel label = new GlassLabel
            {
                Text = text,
                Bounds = bounds,
                Font = UiFonts.Create("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
                ForeColor = color,
                BackColor = Color.Transparent,
                CardSurface = surface != null && surface.ShowSoftCard,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                UseMnemonic = false
            };
            parent.Controls.Add(label);
            return label;
        }
    }

    internal sealed class AntigravityQuotaGroupCard : Control
    {
        private readonly string groupTitle;
        private readonly string accessibleGroupName;
        private readonly bool isGemini;
        private readonly Stopwatch staggerWatch = new Stopwatch();
        private SpringFloat fiveHourSpring = new SpringFloat(0f, 300f, 30f, 0.08f);
        private SpringFloat weeklySpring = new SpringFloat(0f, 300f, 30f, 0.08f);
        private SpringFloat highlightSpring = new SpringFloat(0f, 380f, 34f, 0.01f);
        private int fiveHourDelayMs;
        private int weeklyDelayMs;
        private bool hasInitialValues;
        private SourceQuotaWindow fiveHourWindow;
        private SourceQuotaWindow weeklyWindow;
        private UsageSnapshot groupProjection;
        private bool hovered;
        private bool selected;

        public bool Selected
        {
            get { return selected; }
            set
            {
                if (selected == value) return;
                selected = value;
                UpdateHighlightTarget();
            }
        }

        public AntigravityQuotaGroupCard(string title, string accessibleTitle, bool gemini)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw |
                ControlStyles.SupportsTransparentBackColor |
                ControlStyles.UserPaint, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            groupTitle = title;
            accessibleGroupName = accessibleTitle;
            isGemini = gemini;
            AccessibleRole = AccessibleRole.Grouping;
            AccessibleName = accessibleGroupName;
            UpdateAccessibility();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && Enabled)
            {
                OnClick(EventArgs.Empty);
                return;
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            hovered = true;
            UpdateHighlightTarget();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hovered = false;
            UpdateHighlightTarget();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible)
            {
                UiMotionHub.Unregister(this);
                fiveHourDelayMs = 0;
                weeklyDelayMs = 0;
                fiveHourSpring.Snap(WindowRemainingValue(fiveHourWindow));
                weeklySpring.Snap(WindowRemainingValue(weeklyWindow));
                hovered = false;
                highlightSpring.Snap(selected ? 1f : 0f);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) UiMotionHub.Unregister(this);
            base.Dispose(disposing);
        }

        private void UpdateHighlightTarget()
        {
            float target = hovered || selected ? 1f : 0f;
            if (UiMotion.ShouldAnimate(this))
            {
                highlightSpring.Target = target;
                StartAnimClock();
            }
            else
            {
                highlightSpring.Snap(target);
                Invalidate();
            }
        }

        private static float WindowRemainingValue(SourceQuotaWindow window)
        {
            if (window == null || !window.RemainingPercent.HasValue) return 0f;
            return (float)Math.Max(0m, Math.Min(100m, window.RemainingPercent.Value));
        }

        public void SetWindows(SourceQuotaWindow fiveHour, SourceQuotaWindow weekly, UsageSnapshot projection = null)
        {
            fiveHourWindow = fiveHour;
            weeklyWindow = weekly;
            groupProjection = projection;
            UpdateAccessibility();
            float target5h = WindowRemainingValue(fiveHour);
            float target7d = WindowRemainingValue(weekly);
            bool hasData = (fiveHour != null && fiveHour.RemainingPercent.HasValue) ||
                (weekly != null && weekly.RemainingPercent.HasValue);
            if (UiMotion.ShouldAnimate(this) && hasData)
            {
                if (!hasInitialValues)
                {
                    hasInitialValues = true;
                    fiveHourSpring.Snap(0f);
                    weeklySpring.Snap(0f);
                }
                fiveHourSpring.Target = target5h;
                weeklySpring.Target = target7d;
                fiveHourDelayMs = 0;
                weeklyDelayMs = 0;
                StartAnimClock();
            }
            else
            {
                hasInitialValues = hasData;
                fiveHourSpring.Snap(target5h);
                weeklySpring.Snap(target7d);
                fiveHourDelayMs = 0;
                weeklyDelayMs = 0;
            }
            Invalidate();
        }

        public void ReplayEntrance(int delayMs)
        {
            float target5h = WindowRemainingValue(fiveHourWindow);
            float target7d = WindowRemainingValue(weeklyWindow);
            bool hasData = (fiveHourWindow != null && fiveHourWindow.RemainingPercent.HasValue) ||
                (weeklyWindow != null && weeklyWindow.RemainingPercent.HasValue);
            if (!UiMotion.ShouldAnimate(this) || !hasData)
            {
                fiveHourSpring.Snap(target5h);
                weeklySpring.Snap(target7d);
                fiveHourDelayMs = 0;
                weeklyDelayMs = 0;
                Invalidate();
                return;
            }
            hasInitialValues = true;
            fiveHourSpring.Snap(0f);
            weeklySpring.Snap(0f);
            fiveHourSpring.Target = target5h;
            weeklySpring.Target = target7d;
            fiveHourDelayMs = Math.Max(0, delayMs);
            weeklyDelayMs = fiveHourDelayMs + 55;
            staggerWatch.Restart();
            StartAnimClock();
            Invalidate();
        }

        private void StartAnimClock()
        {
            if (IsDisposed || Disposing) return;
            UiMotionHub.Register(this, this, StepAnimation);
        }

        private Rectangle RingsClipPhysicalRect()
        {
            if (Width < 20 || Height < 20) return Rectangle.Empty;
            DpiAwareForm form = FindForm() as DpiAwareForm;
            float scale = form == null ? 1f : Math.Max(1f, form.DpiScaleFactor);
            int x = Math.Max(0, (int)Math.Floor(7f * scale));
            int y = Math.Max(0, (int)Math.Floor(37f * scale));
            int right = Math.Min(Width, (int)Math.Ceiling(57f * scale));
            int bottom = Math.Min(Height, (int)Math.Ceiling(150f * scale));
            return Rectangle.FromLTRB(x, y, Math.Max(x, right), Math.Max(y, bottom));
        }

        private bool IsRingsOnlyClip(Rectangle clip)
        {
            if (clip.IsEmpty || clip.Width >= Width || clip.Height >= Height) return false;
            Rectangle ringsRect = RingsClipPhysicalRect();
            return !ringsRect.IsEmpty && ringsRect.Contains(clip);
        }

        private bool StepAnimation(float dt)
        {
            if (IsDisposed || Disposing || !UiMotion.ShouldAnimate(this)) return false;
            double elapsedMs = staggerWatch.Elapsed.TotalMilliseconds;

            bool highlightMoving = highlightSpring.Step(dt);
            bool ringsMoving = false;
            if (fiveHourDelayMs > 0 && elapsedMs < fiveHourDelayMs)
            {
                ringsMoving = true;
            }
            else
            {
                fiveHourDelayMs = 0;
                ringsMoving |= fiveHourSpring.Step(dt);
            }
            if (weeklyDelayMs > 0 && elapsedMs < weeklyDelayMs)
            {
                ringsMoving = true;
            }
            else
            {
                weeklyDelayMs = 0;
                ringsMoving |= weeklySpring.Step(dt);
            }
            bool moving = highlightMoving || ringsMoving;
            if (!highlightMoving && ringsMoving)
            {
                Rectangle ringsRect = RingsClipPhysicalRect();
                if (!ringsRect.IsEmpty) Invalidate(ringsRect);
                else Invalidate();
            }
            else
            {
                Invalidate();
            }
            return moving;
        }

        private void UpdateAccessibility()
        {
            DateTime nowUtc = DateTime.UtcNow;
            string pace5h = FormatPaceSummary(groupProjection == null ? null : groupProjection.Primary);
            string pace7d = FormatPaceSummary(groupProjection == null ? null : groupProjection.Secondary);
            AccessibleDescription = "5 小时剩余 " + FormatPercent(fiveHourWindow) + "，" +
                FormatCountdown(fiveHourWindow, nowUtc) + (string.IsNullOrEmpty(pace5h) ? "" : "，" + pace5h) +
                "；7 天剩余 " + FormatPercent(weeklyWindow) + "，" +
                FormatCountdown(weeklyWindow, nowUtc) + (string.IsNullOrEmpty(pace7d) ? "" : "，" + pace7d);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            UiDrawing.FillControlBackdrop(this, e.Graphics, e.ClipRectangle, IsRingsOnlyClip(e.ClipRectangle));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            bool ringsOnly = IsRingsOnlyClip(e.ClipRectangle);
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            Graphics graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;

            int width = UiDrawing.LogicalWidth(this);
            int height = UiDrawing.LogicalHeight(this);
            if (width < 20 || height < 20)
            {
                graphics.Restore(state);
                return;
            }

            bool animate = UiMotion.ShouldAnimate(this);
            if (!ringsOnly)
            {
                float highlight = animate ? highlightSpring.Value : (hovered || selected ? 1f : 0f);
                UiDrawing.DrawAppleCard(graphics, new Rectangle(0, 0, width - 1, height - 2), 15, highlight);

                Color badgeColor = isGemini ? UiColors.Accent : UiColors.WeeklyQuota;
                using (SolidBrush dot = new SolidBrush(badgeColor))
                    graphics.FillEllipse(dot, 14, 15, 7, 7);
                using (Pen divider = new Pen(UiDrawing.WithAlpha(UiColors.Border, UiTheme.IsDark ? 95 : 130)))
                    graphics.DrawLine(divider, 14, 31, width - 14, 31);
            }

            float shown5h = animate ? Math.Max(0f, Math.Min(100f, fiveHourSpring.Value)) : WindowRemainingValue(fiveHourWindow);
            float shown7d = animate ? Math.Max(0f, Math.Min(100f, weeklySpring.Value)) : WindowRemainingValue(weeklyWindow);
            bool animating5h = animate && (!fiveHourSpring.IsSettled || fiveHourDelayMs > 0);
            bool animating7d = animate && (!weeklySpring.IsSettled || weeklyDelayMs > 0);

            const int ringSize = 46;
            const int ringX = 9;
            const int row1Y = 39;
            const int row2Y = 102;
            DrawRemainingRingArc(graphics, new RectangleF(ringX, row1Y, ringSize, ringSize), fiveHourWindow, shown5h, false);
            DrawRemainingRingArc(graphics, new RectangleF(ringX, row2Y, ringSize, ringSize), weeklyWindow, shown7d, true);
            graphics.Restore(state);

            if (ringsOnly)
            {
                DrawBucketRingPercent(graphics, ringX, row1Y, ringSize, fiveHourWindow, animating5h ? (float?)shown5h : null);
                DrawBucketRingPercent(graphics, ringX, row2Y, ringSize, weeklyWindow, animating7d ? (float?)shown7d : null);
                return;
            }

            TextFormatFlags leftFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            UiDrawing.DrawCrispText(this, graphics, groupTitle, "Segoe UI", 10.4f, FontStyle.Bold,
                UiColors.Text, new Rectangle(26, 7, Math.Max(1, width - 38), 22), leftFlags);

            DateTime nowUtc = DateTime.UtcNow;
            DrawBucketLabels(graphics, ringX, row1Y, ringSize, width, "5 小时剩余", fiveHourWindow,
                groupProjection == null ? null : groupProjection.Primary, nowUtc,
                animating5h ? (float?)shown5h : null);
            DrawBucketLabels(graphics, ringX, row2Y, ringSize, width, "7 天剩余", weeklyWindow,
                groupProjection == null ? null : groupProjection.Secondary, nowUtc,
                animating7d ? (float?)shown7d : null);
        }

        private static void DrawRemainingRingArc(
            Graphics graphics,
            RectangleF bounds,
            SourceQuotaWindow window,
            float displayedPercent,
            bool weekly)
        {
            const float stroke = 5.4f;
            RectangleF arcBounds = RectangleF.Inflate(bounds, -stroke / 2f - 1f, -stroke / 2f - 1f);
            using (Pen track = new Pen(UiColors.Track, stroke))
                graphics.DrawEllipse(track, arcBounds);

            if (window == null || !window.RemainingPercent.HasValue) return;
            decimal clampedActual = Math.Max(0m, Math.Min(100m, window.RemainingPercent.Value));
            if (clampedActual <= 0m || displayedPercent <= 0.25f) return;

            Color startColor;
            Color endColor;
            ResolveRemainingGradient(clampedActual, weekly, out startColor, out endColor);
            float sweep = Math.Max(4f, 360f * Math.Min(100f, displayedPercent) / 100f);
            using (LinearGradientBrush gradient = new LinearGradientBrush(bounds, startColor, endColor, 45f))
            using (Pen arcPen = new Pen(gradient, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                graphics.DrawArc(arcPen, arcBounds, -90f, sweep);
        }

        private static void ResolveRemainingGradient(decimal remainingPercent, bool weekly, out Color start, out Color end)
        {
            if (remainingPercent <= 10m)
            {
                start = UiColors.Warning;
                end = UiColors.Danger;
                return;
            }
            if (remainingPercent <= 25m)
            {
                start = UiColors.Warning;
                end = Color.FromArgb(245, 118, 28);
                return;
            }
            if (weekly)
            {
                start = UiColors.WeeklyIndigo;
                end = UiColors.WeeklyQuota;
                return;
            }
            start = UiColors.AccentCyan;
            end = UiColors.Accent;
        }

        private void DrawBucketRingPercent(
            Graphics graphics,
            int ringX,
            int ringY,
            int ringSize,
            SourceQuotaWindow window,
            float? animatedPercent)
        {
            bool hasPercent = window != null && window.RemainingPercent.HasValue;
            string percentText = !hasPercent ? "—"
                : animatedPercent.HasValue
                    ? Math.Max(0, Math.Min(100, (int)Math.Round(animatedPercent.Value))).ToString("0", CultureInfo.InvariantCulture) + "%"
                    : FormatPercent(window);
            Color numberColor = !hasPercent ? UiColors.Muted
                : window.RemainingPercent.Value <= 10m ? UiColors.Danger
                : UiColors.Text;
            float numberSize = percentText.Length >= 4 ? 9.2f : 10.8f;
            UiDrawing.DrawCrispText(this, graphics, percentText, "Segoe UI", numberSize, FontStyle.Bold,
                numberColor, new Rectangle(ringX, ringY, ringSize, ringSize),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }

        private void DrawBucketLabels(
            Graphics graphics,
            int ringX,
            int ringY,
            int ringSize,
            int cardWidth,
            string title,
            SourceQuotaWindow window,
            UsageWindowSnapshot usageWindow,
            DateTime nowUtc,
            float? animatedPercent)
        {
            bool hasPercent = window != null && window.RemainingPercent.HasValue;
            string percentText = !hasPercent ? "—"
                : animatedPercent.HasValue
                    ? Math.Max(0, Math.Min(100, (int)Math.Round(animatedPercent.Value))).ToString("0", CultureInfo.InvariantCulture) + "%"
                    : FormatPercent(window);
            Color numberColor = !hasPercent ? UiColors.Muted
                : window.RemainingPercent.Value <= 10m ? UiColors.Danger
                : UiColors.Text;
            float numberSize = percentText.Length >= 4 ? 9.2f : 10.8f;
            UiDrawing.DrawCrispText(this, graphics, percentText, "Segoe UI", numberSize, FontStyle.Bold,
                numberColor, new Rectangle(ringX, ringY, ringSize, ringSize),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);

            int textX = ringX + ringSize + 7;
            int textW = Math.Max(1, cardWidth - textX - 5);
            TextFormatFlags leftFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

            UiDrawing.DrawCrispText(this, graphics, title, "Microsoft YaHei UI", 9.2f, FontStyle.Bold,
                UiColors.Text, new Rectangle(textX, ringY - 5, textW, 20), leftFlags);

            TimeSpan? countdown = window == null ? null : window.GetResetCountdown(nowUtc);
            string countdownText = FormatCountdown(window, nowUtc);
            Color countdownColor = !countdown.HasValue ? UiColors.Muted
                : countdown.Value <= TimeSpan.Zero ? UiColors.Muted
                : hasPercent && window.RemainingPercent.Value <= 25m ? UiColors.Warning
                : UiColors.Secondary;
            UiDrawing.DrawCrispText(this, graphics, countdownText, "Microsoft YaHei UI", 8.5f, FontStyle.Regular,
                countdownColor, new Rectangle(textX, ringY + 15, textW, 19), leftFlags);

            string paceText = FormatPaceSummary(usageWindow);
            if (!string.IsNullOrEmpty(paceText))
            {
                bool exhausting = paceText.IndexOf("耗尽", StringComparison.Ordinal) >= 0;
                bool faster = paceText.IndexOf("快", StringComparison.Ordinal) >= 0;
                bool slower = paceText.IndexOf("慢", StringComparison.Ordinal) >= 0;
                Color paceColor = usageWindow != null && usageWindow.UsedPercent >= 90 ? UiColors.Danger
                    : exhausting || faster ? UiColors.Warning
                    : slower ? UiColors.Success : UiColors.Muted;
                UiDrawing.DrawCrispText(this, graphics, paceText, "Microsoft YaHei UI", 8.4f,
                    exhausting || faster || slower ? FontStyle.Bold : FontStyle.Regular,
                    paceColor, new Rectangle(textX, ringY + 34, textW, 19), leftFlags);
            }
        }

        internal static string FormatPaceSummary(UsageWindowSnapshot window)
        {
            if (window == null) return string.Empty;
            if (window.UsedPercent >= 100) return "额度已耗尽";
            if (window.UsedPercent <= 0) return "尚未产生用量";
            UsageProjectionSnapshot projection = DisplayFormatting.ProjectUsage(window, DateTime.UtcNow);
            if (!projection.CanProject) return "正在积累节奏";
            if (projection.PredictedRunoutUtc.HasValue)
                return DisplayFormatting.FormatRunout(window);
            return DisplayFormatting.FormatPace(window);
        }

        internal static string FormatPercent(SourceQuotaWindow window)
        {
            if (window == null || !window.RemainingPercent.HasValue) return "—";
            decimal value = Math.Max(0m, Math.Min(100m, window.RemainingPercent.Value));
            if (value > 0m && value < 1m) return "<1%";
            return Math.Round(value, 0, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "%";
        }

        internal static string FormatCountdown(SourceQuotaWindow window, DateTime nowUtc)
        {
            if (window == null) return "—";
            TimeSpan? remaining = window.GetResetCountdown(nowUtc);
            if (!remaining.HasValue) return "—";
            if (remaining.Value <= TimeSpan.Zero) return "已到点 · 待同步";
            TimeSpan span = remaining.Value;
            int totalDays = (int)span.TotalDays;
            if (totalDays > 0)
            {
                return string.Format(CultureInfo.InvariantCulture,
                    "{0}天 {1:D2}:{2:D2}:{3:D2} 后重置", totalDays, span.Hours, span.Minutes, span.Seconds);
            }
            return string.Format(CultureInfo.InvariantCulture,
                "{0:D2}:{1:D2}:{2:D2} 后重置", span.Hours, span.Minutes, span.Seconds);
        }
    }
}
