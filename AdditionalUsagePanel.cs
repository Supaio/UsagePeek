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

        private readonly RoundedButton refresh;
        private readonly GlyphButtonControl antigravityStatusButton;
        private readonly GlyphButtonControl antigravityUsageButton;
        private readonly GlyphButtonControl antigravityModelButton;
        private readonly Label antigravitySyncLabel;
        private readonly ToolTip footerToolTip = new ToolTip();

        // Antigravity two-tab Bento pages (matching Codex UX)
        private readonly Panel agTrendPage;
        private readonly Panel agLedgerPage;
        private readonly AntigravityQuotaGroupCard geminiGroupCard;
        private readonly AntigravityQuotaGroupCard claudeGptGroupCard;
        private readonly SurfacePanel agChartCard;
        private readonly Label agChartTitleLabel;
        private readonly UsageActivityControl agActivity;
        private readonly GlyphButtonControl agTpsRange;
        private readonly GlyphButtonControl agTokenRange;
        private readonly GlyphButtonControl agSessionRange;
        private readonly GlyphButtonControl agWeeklyRange;
        private readonly GlyphButtonControl[] agLiveStyleTabs = new GlyphButtonControl[3];
        private readonly GlyphButtonControl[] agGroupTabs = new GlyphButtonControl[2];
        private readonly AnimatedSegmentChrome agRangeChrome;
        private readonly AnimatedSegmentChrome agLiveStyleChrome;
        private readonly AnimatedSegmentChrome agGroupChrome;
        private readonly StatusBannerControl agStatusBanner;
        private readonly UsageDetailsControl agTotalsPanel;
        private readonly UsageDetailsControl agDetailsPanel;
        private readonly GlyphButtonControl agCurrencyButton;

        // Claude Code two-tab Bento pages (first-class source matching Codex UX)
        private readonly Panel ccTrendPage;
        private readonly Panel ccLedgerPage;
        private readonly UsageCardControl ccPrimaryCard;
        private readonly UsageCardControl ccSecondaryCard;
        private readonly SurfacePanel ccChartCard;
        private readonly Label ccChartTitleLabel;
        private readonly UsageActivityControl ccActivity;
        private readonly GlyphButtonControl ccTpsRange;
        private readonly GlyphButtonControl ccTokenRange;
        private readonly GlyphButtonControl ccSessionRange;
        private readonly GlyphButtonControl ccWeeklyRange;
        private readonly GlyphButtonControl[] ccLiveStyleTabs = new GlyphButtonControl[3];
        private readonly AnimatedSegmentChrome ccRangeChrome;
        private readonly AnimatedSegmentChrome ccLiveStyleChrome;
        private readonly StatusBannerControl ccStatusBanner;
        private readonly UsageDetailsControl ccTotalsPanel;
        private readonly UsageDetailsControl ccDetailsPanel;
        private readonly GlyphButtonControl ccCurrencyButton;
        private readonly RoundedButton copySetupButton;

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
        private SourceQuotaSnapshot lastAntigravityQuota;
        private SourceQuotaSnapshot lastClaudeCodeQuota;
        private UsageSnapshot claudeCodeAccountExtras;
        private AntigravityCreditsSnapshot lastAntigravityCredits;
        private DateTime? lastAntigravityLedgerAtUtc;
        private DateTime? lastClaudeCodeLedgerAtUtc;
        private CurrencyDisplayState currentCurrency = new CurrencyDisplayState();
        private AntigravityQuotaGroup selectedQuotaGroup = AntigravityQuotaGroup.Gemini;
        private bool agLedgerSelected;
        private bool ccLedgerSelected;
        private bool antigravityQuotaRendered;
        private bool claudeCodeQuotaRendered;
        private bool antigravityQuotaLoading;
        private bool antigravityCreditsLoading;
        private bool claudeCodeTotalsLoading;
        private bool antigravityHistoryLoading;
        private bool antigravityHistoryDirty = true;
        private bool claudeCodeHistoryLoading;
        private bool claudeCodeHistoryDirty = true;
        private bool antigravityPreviewPinned;
        private bool claudeCodePreviewPinned;
        private int refreshGeneration;
        private string lastObservedAgPlanType;
        private DateTime? lastObservedAgPlanAtUtc;
        private string lastObservedCcPlanType;

        public event EventHandler AntigravityPlanChanged;
        public event EventHandler CurrencyToggleRequested;
        public event EventHandler EstimateAuditRequested;
        public event EventHandler ModelUsageRequested;
        public event EventHandler LiveChartVisibilityChanged;

        public bool IsAntigravityLiveChartVisible
        {
            get
            {
                return Visible && selectedSource == UsageSource.Antigravity && !agLedgerSelected &&
                    agActivity.Period == UsageChartPeriod.LiveTps;
            }
        }

        public bool IsClaudeCodeLiveChartVisible
        {
            get
            {
                return Visible && selectedSource == UsageSource.ClaudeCode && !ccLedgerSelected &&
                    ccActivity.Period == UsageChartPeriod.LiveTps;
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

        public AdditionalUsagePanel()
        {
            SuspendLayout();
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor |
                ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
            Size = new Size(460, 520);
            Visible = false;
            Paint += PaintFooterRule;

            // --- Antigravity two-tab pages ---
            agTrendPage = new Panel { BackColor = Color.Transparent, Visible = false };
            agLedgerPage = new Panel { BackColor = Color.Transparent, Visible = false };
            Controls.Add(agTrendPage);
            Controls.Add(agLedgerPage);

            geminiGroupCard = new AntigravityQuotaGroupCard("Gemini", "Gemini 模型组", true) { Selected = true };
            claudeGptGroupCard = new AntigravityQuotaGroupCard("Claude / GPT", "Claude／GPT 模型组", false);
            geminiGroupCard.Click += delegate { SelectAntigravityQuotaGroup(AntigravityQuotaGroup.Gemini); };
            claudeGptGroupCard.Click += delegate { SelectAntigravityQuotaGroup(AntigravityQuotaGroup.ClaudeGpt); };
            agTrendPage.Controls.Add(geminiGroupCard);
            agTrendPage.Controls.Add(claudeGptGroupCard);

            agChartCard = new SurfacePanel { ShowTopRule = false, ShowSoftCard = true, CardRadius = 15 };
            agChartCard.Paint += PaintAgChartCardChrome;
            agTrendPage.Controls.Add(agChartCard);
            agRangeChrome = new AnimatedSegmentChrome(agChartCard, delegate
            {
                agChartCard.Invalidate();
                if (agTpsRange != null) agTpsRange.Invalidate();
                if (agTokenRange != null) agTokenRange.Invalidate();
                if (agSessionRange != null) agSessionRange.Invalidate();
                if (agWeeklyRange != null) agWeeklyRange.Invalidate();
            });
            agLiveStyleChrome = new AnimatedSegmentChrome(agChartCard, delegate
            {
                agChartCard.Invalidate();
                foreach (GlyphButtonControl tab in agLiveStyleTabs) if (tab != null) tab.Invalidate();
            });
            agGroupChrome = new AnimatedSegmentChrome(agChartCard, delegate
            {
                agChartCard.Invalidate();
                foreach (GlyphButtonControl tab in agGroupTabs) if (tab != null) tab.Invalidate();
            });

            agChartTitleLabel = AddLabel(agChartCard, "实时输出速度 · TPS", Rectangle.Empty, 9.5f, UiColors.Secondary, true);
            agTpsRange = CreateAgRangeTab("TPS", "近 " + UsageActivityControl.LiveChartSeconds + " 秒 Antigravity 实时输出速度（近 5 秒输出均速）", UsageChartPeriod.LiveTps);
            agTokenRange = CreateAgRangeTab("Token", "近 7 天本机每日 Token", UsageChartPeriod.Tokens);
            agSessionRange = CreateAgRangeTab("5h", "近 5 小时分组剩余额度", UsageChartPeriod.SessionQuota);
            agWeeklyRange = CreateAgRangeTab("7d", "近 7 天分组剩余额度", UsageChartPeriod.WeeklyQuota);

            agLiveStyleTabs[0] = CreateAgLiveStyleTab("K 线", "每秒一根 K 线，展示近 5 秒输出均速", LiveChartStyle.Candlesticks);
            agLiveStyleTabs[1] = CreateAgLiveStyleTab("柱形", "每秒一根柱形，展示近 5 秒输出均速", LiveChartStyle.Bars);
            agLiveStyleTabs[2] = CreateAgLiveStyleTab("折线", "每秒一个采样点，展示近 5 秒输出均速", LiveChartStyle.Line);

            agGroupTabs[0] = CreateAgGroupTab("Gemini", AntigravityQuotaGroup.Gemini);
            agGroupTabs[1] = CreateAgGroupTab("CG", AntigravityQuotaGroup.ClaudeGpt);

            agActivity = new UsageActivityControl
            {
                CompactHeader = true,
                SourceLabel = "Antigravity",
                LiveEstimated = true
            };
            agChartCard.Controls.Add(agActivity);
            SelectAgLiveStyle(LiveChartStyle.Candlesticks);
            SelectAgChartPeriod(UsageChartPeriod.LiveTps);

            agStatusBanner = new StatusBannerControl();
            agTrendPage.Controls.Add(agStatusBanner);

            agTotalsPanel = new UsageDetailsControl(true) { AntigravityMode = true };
            agTotalsPanel.EstimateAuditRequested += delegate
            {
                EventHandler handler = EstimateAuditRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            agLedgerPage.Controls.Add(agTotalsPanel);

            agDetailsPanel = new UsageDetailsControl(false) { AntigravityMode = true };
            agCurrencyButton = new GlyphButtonControl("$ USD  ·  换算", false)
            {
                VisualStyle = GlyphButtonStyle.Subtle
            };
            agCurrencyButton.Click += delegate
            {
                EventHandler handler = CurrencyToggleRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            agDetailsPanel.Controls.Add(agCurrencyButton);
            agLedgerPage.Controls.Add(agDetailsPanel);

            antigravitySyncLabel = AddLabel(this, "正在读取 Antigravity 订阅额度…", Rectangle.Empty, 8.8f, UiColors.Muted);
            footerToolTip.AutoPopDelay = 12000;
            footerToolTip.InitialDelay = 250;
            footerToolTip.ReshowDelay = 100;
            footerToolTip.ShowAlways = true;

            antigravityStatusButton = new GlyphButtonControl("系统状态 ↗", false)
            {
                VisualStyle = GlyphButtonStyle.Subtle,
                Visible = false,
                AccessibleDescription = AntigravityStatusTooltip
            };
            antigravityStatusButton.Click += delegate { OpenExternalUrl(AntigravityStatusUrl); };
            footerToolTip.SetToolTip(antigravityStatusButton, AntigravityStatusTooltip);
            Controls.Add(antigravityStatusButton);

            antigravityUsageButton = new GlyphButtonControl("官方用量 ↗", false)
            {
                VisualStyle = GlyphButtonStyle.Subtle,
                Visible = false,
                AccessibleDescription = AntigravityOfficialUsageTooltip
            };
            antigravityUsageButton.Click += delegate { OpenExternalUrl(AntigravityOfficialUsageUrl); };
            footerToolTip.SetToolTip(antigravityUsageButton, AntigravityOfficialUsageTooltip);
            Controls.Add(antigravityUsageButton);

            antigravityModelButton = new GlyphButtonControl("模型占比", false)
            {
                VisualStyle = GlyphButtonStyle.Subtle,
                Enabled = false,
                Visible = false
            };
            antigravityModelButton.Click += delegate
            {
                EventHandler handler = ModelUsageRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            Controls.Add(antigravityModelButton);

            refresh = AddButton(this, "↻  刷新", new Rectangle(360, 483, 88, 34),
                async delegate { await RefreshAllAsync(); });
            UiDrawing.StyleButton(refresh, true);

            // --- Claude Code two-tab Bento pages ---
            ccTrendPage = new Panel { BackColor = Color.Transparent, Visible = false };
            ccLedgerPage = new Panel { BackColor = Color.Transparent, Visible = false };
            Controls.Add(ccTrendPage);
            Controls.Add(ccLedgerPage);

            ccPrimaryCard = new UsageCardControl("5 小时窗口") { ShowPendingSyncOnExpiry = true };
            ccSecondaryCard = new UsageCardControl("7 天窗口") { ShowPendingSyncOnExpiry = true };
            ccTrendPage.Controls.Add(ccPrimaryCard);
            ccTrendPage.Controls.Add(ccSecondaryCard);

            ccChartCard = new SurfacePanel { ShowTopRule = false, ShowSoftCard = true, CardRadius = 15 };
            ccChartCard.Paint += PaintCcChartCardChrome;
            ccTrendPage.Controls.Add(ccChartCard);
            ccRangeChrome = new AnimatedSegmentChrome(ccChartCard, delegate
            {
                ccChartCard.Invalidate();
                if (ccTpsRange != null) ccTpsRange.Invalidate();
                if (ccTokenRange != null) ccTokenRange.Invalidate();
                if (ccSessionRange != null) ccSessionRange.Invalidate();
                if (ccWeeklyRange != null) ccWeeklyRange.Invalidate();
            });
            ccLiveStyleChrome = new AnimatedSegmentChrome(ccChartCard, delegate
            {
                ccChartCard.Invalidate();
                foreach (GlyphButtonControl tab in ccLiveStyleTabs) if (tab != null) tab.Invalidate();
            });

            ccChartTitleLabel = AddLabel(ccChartCard, "实时输出速度 · TPS", Rectangle.Empty, 9.5f, UiColors.Secondary, true);
            ccTpsRange = CreateCcRangeTab("TPS", "近 " + UsageActivityControl.LiveChartSeconds + " 秒 Claude Code 实时输出速度（近 5 秒输出均速）", UsageChartPeriod.LiveTps);
            ccTokenRange = CreateCcRangeTab("Token", "近 7 天 Claude Code 本机每日 Token", UsageChartPeriod.Tokens);
            ccSessionRange = CreateCcRangeTab("5h", "近 5 小时 Claude Code 剩余额度", UsageChartPeriod.SessionQuota);
            ccWeeklyRange = CreateCcRangeTab("7d", "近 7 天 Claude Code 剩余额度", UsageChartPeriod.WeeklyQuota);

            ccLiveStyleTabs[0] = CreateCcLiveStyleTab("K 线", "每秒一根 K 线，展示近 5 秒输出均速", LiveChartStyle.Candlesticks);
            ccLiveStyleTabs[1] = CreateCcLiveStyleTab("柱形", "每秒一根柱形，展示近 5 秒输出均速", LiveChartStyle.Bars);
            ccLiveStyleTabs[2] = CreateCcLiveStyleTab("折线", "每秒一个采样点，展示近 5 秒输出均速", LiveChartStyle.Line);

            ccActivity = new UsageActivityControl
            {
                CompactHeader = true,
                SourceLabel = "Claude Code",
                LiveEstimated = false
            };
            ccChartCard.Controls.Add(ccActivity);
            SelectCcLiveStyle(LiveChartStyle.Candlesticks);
            SelectCcChartPeriod(UsageChartPeriod.LiveTps);

            ccStatusBanner = new StatusBannerControl();
            ccTrendPage.Controls.Add(ccStatusBanner);

            ccTotalsPanel = new UsageDetailsControl(true) { ClaudeCodeMode = true };
            ccTotalsPanel.EstimateAuditRequested += delegate
            {
                EventHandler handler = EstimateAuditRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            ccLedgerPage.Controls.Add(ccTotalsPanel);

            ccDetailsPanel = new UsageDetailsControl(false) { ClaudeCodeMode = true };
            ccCurrencyButton = new GlyphButtonControl("$ USD  ·  换算", false)
            {
                VisualStyle = GlyphButtonStyle.Subtle
            };
            ccCurrencyButton.Click += delegate
            {
                EventHandler handler = CurrencyToggleRequested;
                if (handler != null) handler(this, EventArgs.Empty);
            };
            ccDetailsPanel.Controls.Add(ccCurrencyButton);
            ccLedgerPage.Controls.Add(ccDetailsPanel);

            copySetupButton = AddButton(this, "复制连接设置", new Rectangle(92, 483, 114, 34), CopySetup);
            copySetupButton.BackColor = UiColors.Surface;
            copySetupButton.ShowBorder = true;
            copySetupButton.Visible = false;

            // --- USTC pending card ---
            pendingCard = new SurfacePanel { ShowTopRule = false, ShowSoftCard = true, Bounds = new Rectangle(0, 0, 400, 96) };
            AddLabel(pendingCard, "待接入", new Rectangle(16, 12, 340, 32), 14f, UiColors.Text, true);
            AddLabel(pendingCard, "科大 DeepSeek 用量接入后会显示在这里。",
                new Rectangle(16, 46, 340, 28), 8.8f, UiColors.Secondary);
            Controls.Add(pendingCard);

            quotaTimer = new System.Windows.Forms.Timer { Interval = 2000 };
            quotaTimer.Tick += delegate { UpdateQuota(false); };

            countdownTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            countdownTimer.Tick += delegate
            {
                if (!Visible) return;
                if (selectedSource == UsageSource.Antigravity && !agLedgerSelected)
                {
                    geminiGroupCard.Invalidate();
                    claudeGptGroupCard.Invalidate();
                    UpdateAntigravityStatusBanner();
                }
                else if (selectedSource == UsageSource.ClaudeCode && !ccLedgerSelected)
                {
                    ccPrimaryCard.RefreshCountdown();
                    ccSecondaryCard.RefreshCountdown();
                    UpdateClaudeCodeStatusBanner();
                }
            };

            deferredReadTimer = new System.Windows.Forms.Timer { Interval = 180 };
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

        private bool IsSelectedSourcePreviewPinned()
        {
            return (selectedSource == UsageSource.Antigravity && antigravityPreviewPinned) ||
                (selectedSource == UsageSource.ClaudeCode && claudeCodePreviewPinned);
        }

        private GlyphButtonControl CreateAgRangeTab(string text, string description, UsageChartPeriod period)
        {
            GlyphButtonControl tab = new GlyphButtonControl(text, false)
            {
                VisualStyle = GlyphButtonStyle.Segment,
                ExternalSegmentThumb = true,
                Font = new Font("Segoe UI", 9.0f, FontStyle.Regular),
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
                Font = new Font("Microsoft YaHei UI", 8.6f, FontStyle.Regular),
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
                Font = new Font("Segoe UI", 8.6f, FontStyle.Regular),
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

        public void SelectAgChartPeriod(UsageChartPeriod period)
        {
            agActivity.SetPeriod(period);
            agTpsRange.Selected = period == UsageChartPeriod.LiveTps;
            agTokenRange.Selected = period == UsageChartPeriod.Tokens;
            agSessionRange.Selected = period == UsageChartPeriod.SessionQuota;
            agWeeklyRange.Selected = period == UsageChartPeriod.WeeklyQuota;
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
            geminiGroupCard.Selected = group == AntigravityQuotaGroup.Gemini;
            claudeGptGroupCard.Selected = group == AntigravityQuotaGroup.ClaudeGpt;
            agGroupTabs[0].Selected = group == AntigravityQuotaGroup.Gemini;
            agGroupTabs[1].Selected = group == AntigravityQuotaGroup.ClaudeGpt;
            UpdateAgChartHeader();
            SyncAgGroupThumb(true);
            SyncAntigravityActivitySnapshot();
            if (changed)
            {
                if (agActivity.Period == UsageChartPeriod.SessionQuota || agActivity.Period == UsageChartPeriod.WeeklyQuota)
                    agActivity.ReplayReveal();
                antigravityHistoryDirty = true;
                LoadAntigravityQuotaHistory();
            }
        }

        private GlyphButtonControl CreateCcRangeTab(string text, string description, UsageChartPeriod period)
        {
            GlyphButtonControl tab = new GlyphButtonControl(text, false)
            {
                VisualStyle = GlyphButtonStyle.Segment,
                ExternalSegmentThumb = true,
                Font = new Font("Segoe UI", 9.0f, FontStyle.Regular),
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
                Font = new Font("Microsoft YaHei UI", 8.6f, FontStyle.Regular),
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

        public void SelectCcChartPeriod(UsageChartPeriod period)
        {
            ccActivity.SetPeriod(period);
            ccTpsRange.Selected = period == UsageChartPeriod.LiveTps;
            ccTokenRange.Selected = period == UsageChartPeriod.Tokens;
            ccSessionRange.Selected = period == UsageChartPeriod.SessionQuota;
            ccWeeklyRange.Selected = period == UsageChartPeriod.WeeklyQuota;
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
                geminiGroupCard.ReplayEntrance(0);
                claudeGptGroupCard.ReplayEntrance(60);
                agActivity.ReplayReveal();
            }
            else if (selectedSource == UsageSource.ClaudeCode && !ccLedgerSelected)
            {
                ccPrimaryCard.ReplayEntrance(0);
                ccSecondaryCard.ReplayEntrance(55);
                ccActivity.ReplayReveal();
            }
        }

        public void ReplayRingsEntrance(int baseDelayMs)
        {
            if (!UiMotion.ShouldAnimate(this)) return;
            if (selectedSource == UsageSource.Antigravity && !agLedgerSelected)
            {
                geminiGroupCard.ReplayEntrance(baseDelayMs);
                claudeGptGroupCard.ReplayEntrance(baseDelayMs + 55);
            }
            else if (selectedSource == UsageSource.ClaudeCode && !ccLedgerSelected)
            {
                ccPrimaryCard.ReplayEntrance(baseDelayMs);
                ccSecondaryCard.ReplayEntrance(baseDelayMs + 55);
            }
        }

        private int CcChartLogicalWidth()
        {
            int w = UiDrawing.LogicalWidth(ccChartCard);
            if (w < 60) w = UiDrawing.LogicalWidth(this);
            return w < 60 ? 420 : w;
        }

        private void SyncCcRangeThumb(bool allowAnimate)
        {
            if (ccRangeChrome == null) return;
            int w = CcChartLogicalWidth();
            int segInnerWidth = Math.Max(4, w - 28);
            int segW = segInnerWidth / 4;
            int idx = ccActivity.Period == UsageChartPeriod.LiveTps ? 0
                : ccActivity.Period == UsageChartPeriod.Tokens ? 1
                : ccActivity.Period == UsageChartPeriod.SessionQuota ? 2 : 3;
            int x = 14 + segW * idx;
            int width = idx == 3 ? segInnerWidth - segW * 3 : segW;
            ccRangeChrome.SetTarget(x, width, allowAnimate);
        }

        private void SyncCcLiveStyleThumb(bool allowAnimate)
        {
            if (ccLiveStyleChrome == null) return;
            int w = CcChartLogicalWidth();
            int idx = ccActivity.LiveStyle == LiveChartStyle.Candlesticks ? 0
                : ccActivity.LiveStyle == LiveChartStyle.Bars ? 1 : 2;
            ccLiveStyleChrome.SetTarget(w - 14 - 144 + idx * 48, 48f, allowAnimate);
        }

        private void UpdateCcChartHeader()
        {
            bool isLive = ccActivity.Period == UsageChartPeriod.LiveTps;
            ccChartTitleLabel.Text = ccActivity.Period == UsageChartPeriod.Tokens ? "近 7 天本机 Token"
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
            int h = UiDrawing.LogicalHeight(ccChartCard);
            if (ccActivity.Period == UsageChartPeriod.LiveTps && w > 180)
            {
                ccLiveStyleChrome.Paint(e.Graphics, new Rectangle(w - 14 - 146, 10, 146, 26), 8, 6);
            }
            ccRangeChrome.Paint(e.Graphics, new Rectangle(12, h - 40, Math.Max(1, w - 24), 30), 9, 7);
            e.Graphics.Restore(state);
        }

        private int AgChartLogicalWidth()
        {
            int w = UiDrawing.LogicalWidth(agChartCard);
            if (w < 60) w = UiDrawing.LogicalWidth(this);
            return w < 60 ? 420 : w;
        }

        private void SyncAgRangeThumb(bool allowAnimate)
        {
            if (agRangeChrome == null) return;
            int w = AgChartLogicalWidth();
            int segInnerWidth = Math.Max(4, w - 28);
            int segW = segInnerWidth / 4;
            int idx = agActivity.Period == UsageChartPeriod.LiveTps ? 0
                : agActivity.Period == UsageChartPeriod.Tokens ? 1
                : agActivity.Period == UsageChartPeriod.SessionQuota ? 2 : 3;
            int x = 14 + segW * idx;
            int width = idx == 3 ? segInnerWidth - segW * 3 : segW;
            agRangeChrome.SetTarget(x, width, allowAnimate);
        }

        private void SyncAgLiveStyleThumb(bool allowAnimate)
        {
            if (agLiveStyleChrome == null) return;
            int w = AgChartLogicalWidth();
            int idx = agActivity.LiveStyle == LiveChartStyle.Candlesticks ? 0
                : agActivity.LiveStyle == LiveChartStyle.Bars ? 1 : 2;
            agLiveStyleChrome.SetTarget(w - 14 - 144 + idx * 48, 48f, allowAnimate);
        }

        private void SyncAgGroupThumb(bool allowAnimate)
        {
            if (agGroupChrome == null) return;
            int w = AgChartLogicalWidth();
            bool gemini = selectedQuotaGroup == AntigravityQuotaGroup.Gemini;
            agGroupChrome.SetTarget(gemini ? w - 14 - 102 : w - 14 - 44, gemini ? 58f : 44f, allowAnimate);
        }

        private void UpdateAgChartHeader()
        {
            bool isLive = agActivity.Period == UsageChartPeriod.LiveTps;
            bool isQuota = agActivity.Period == UsageChartPeriod.SessionQuota ||
                agActivity.Period == UsageChartPeriod.WeeklyQuota;
            string groupLabel = selectedQuotaGroup == AntigravityQuotaGroup.Gemini ? "Gemini" : "Claude / GPT";
            agChartTitleLabel.Text = agActivity.Period == UsageChartPeriod.Tokens ? "近 7 天本机 Token"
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
            int h = UiDrawing.LogicalHeight(agChartCard);
            if (agActivity.Period == UsageChartPeriod.LiveTps && w > 180)
            {
                agLiveStyleChrome.Paint(e.Graphics, new Rectangle(w - 14 - 146, 10, 146, 26), 8, 6);
            }
            else if ((agActivity.Period == UsageChartPeriod.SessionQuota ||
                agActivity.Period == UsageChartPeriod.WeeklyQuota) && w > 160)
            {
                agGroupChrome.Paint(e.Graphics, new Rectangle(w - 14 - 104, 10, 104, 26), 8, 6);
            }
            agRangeChrome.Paint(e.Graphics, new Rectangle(12, h - 40, Math.Max(1, w - 24), 30), 9, 7);
            e.Graphics.Restore(state);
        }

        private void PaintFooterRule(object sender, PaintEventArgs e)
        {
            if (selectedSource != UsageSource.Antigravity && selectedSource != UsageSource.ClaudeCode) return;
            GraphicsState state = e.Graphics.Save();
            UiDrawing.BeginLogicalPaint(this, e.Graphics);
            int width = UiDrawing.LogicalWidth(this);
            using (Pen divider = new Pen(UiDrawing.WithAlpha(UiColors.Border, UiTheme.IsDark ? 110 : 145)))
                e.Graphics.DrawLine(divider, 0, 452, width, 452);
            e.Graphics.Restore(state);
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

        public void SetCurrencyState(CurrencyDisplayState state)
        {
            currentCurrency = state ?? new CurrencyDisplayState();
            agTotalsPanel.SetCurrency(currentCurrency);
            agDetailsPanel.SetCurrency(currentCurrency);
            ccTotalsPanel.SetCurrency(currentCurrency);
            ccDetailsPanel.SetCurrency(currentCurrency);
            string currencyText = currentCurrency.ShowCny && currentCurrency.UsdToCnyRate.HasValue
                ? "¥ CNY  ·  " + currentCurrency.UsdToCnyRate.Value.ToString("0.00")
                : "$ USD  ·  换算";
            agCurrencyButton.Enabled = true;
            agCurrencyButton.DisplayText = currencyText;
            ccCurrencyButton.Enabled = true;
            ccCurrencyButton.DisplayText = currencyText;
            UpdateClaudeCodeStatusBanner();
        }

        public void SetCurrencyLoading(bool loading)
        {
            agCurrencyButton.Enabled = !loading;
            ccCurrencyButton.Enabled = !loading;
            if (loading)
            {
                agCurrencyButton.DisplayText = "正在读取汇率…";
                ccCurrencyButton.DisplayText = "正在读取汇率…";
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
            const int bentoGap = 10;
            int half = (width - bentoGap) / 2;

            if (isAntigravity)
            {
                SetBounds(agTrendPage, scale, new Rectangle(0, 0, width, 448));
                SetBounds(agLedgerPage, scale, new Rectangle(0, 0, width, 448));

                const int groupHeight = 162;
                SetBounds(geminiGroupCard, scale, new Rectangle(0, 0, half, groupHeight));
                SetBounds(claudeGptGroupCard, scale, new Rectangle(half + bentoGap, 0, width - half - bentoGap, groupHeight));

                const int chartTop = groupHeight + 8;
                const int chartHeight = 238;
                SetBounds(agChartCard, scale, new Rectangle(0, chartTop, width, chartHeight));
                SetBounds(agChartTitleLabel, scale, new Rectangle(14, 10, 218, 24));
                SetBounds(agActivity, scale, new Rectangle(14, 36, Math.Max(1, width - 28), 160));

                int segY = chartHeight - 39;
                int segInnerWidth = Math.Max(4, width - 28);
                int segW = segInnerWidth / 4;
                SetBounds(agTpsRange, scale, new Rectangle(14, segY, segW, 28));
                SetBounds(agTokenRange, scale, new Rectangle(14 + segW, segY, segW, 28));
                SetBounds(agSessionRange, scale, new Rectangle(14 + segW * 2, segY, segW, 28));
                SetBounds(agWeeklyRange, scale, new Rectangle(14 + segW * 3, segY, segInnerWidth - segW * 3, 28));

                for (int index = 0; index < agLiveStyleTabs.Length; index++)
                    SetBounds(agLiveStyleTabs[index], scale, new Rectangle(width - 14 - 144 + index * 48, 11, 48, 24));
                SetBounds(agGroupTabs[0], scale, new Rectangle(width - 14 - 102, 11, 58, 24));
                SetBounds(agGroupTabs[1], scale, new Rectangle(width - 14 - 44, 11, 44, 24));

                SetBounds(agStatusBanner, scale, new Rectangle(0, 415, width, 32));

                SetBounds(agTotalsPanel, scale, new Rectangle(0, 0, width, 98));
                SetBounds(agDetailsPanel, scale, new Rectangle(0, 108, width, 336));
                SetBounds(agCurrencyButton, scale, new Rectangle(width - 142, 12, 126, 30));

                SetBounds(antigravitySyncLabel, scale, new Rectangle(2, 457, width - 4, 21));
                SetBounds(antigravityStatusButton, scale, new Rectangle(0, 483, 86, 34));
                SetBounds(antigravityUsageButton, scale, new Rectangle(92, 483, 86, 34));
                SetBounds(antigravityModelButton, scale, new Rectangle(184, 483, 82, 34));
                SetBounds(refresh, scale, new Rectangle(width - 88, 483, 88, 34));
                SyncAgRangeThumb(false);
                SyncAgLiveStyleThumb(false);
                SyncAgGroupThumb(false);
            }
            else if (isClaudeCode)
            {
                SetBounds(ccTrendPage, scale, new Rectangle(0, 0, width, 448));
                SetBounds(ccLedgerPage, scale, new Rectangle(0, 0, width, 448));

                SetBounds(ccPrimaryCard, scale, new Rectangle(0, 0, half, UsageCardControl.RowHeight));
                SetBounds(ccSecondaryCard, scale, new Rectangle(half + bentoGap, 0, width - half - bentoGap, UsageCardControl.RowHeight));

                const int chartTop = 132;
                const int chartHeight = 276;
                SetBounds(ccChartCard, scale, new Rectangle(0, chartTop, width, chartHeight));
                SetBounds(ccChartTitleLabel, scale, new Rectangle(14, 11, 218, 24));
                SetBounds(ccActivity, scale, new Rectangle(14, 38, Math.Max(1, width - 28), 194));

                int segY = chartHeight - 39;
                int segInnerWidth = Math.Max(4, width - 28);
                int segW = segInnerWidth / 4;
                SetBounds(ccTpsRange, scale, new Rectangle(14, segY, segW, 28));
                SetBounds(ccTokenRange, scale, new Rectangle(14 + segW, segY, segW, 28));
                SetBounds(ccSessionRange, scale, new Rectangle(14 + segW * 2, segY, segW, 28));
                SetBounds(ccWeeklyRange, scale, new Rectangle(14 + segW * 3, segY, segInnerWidth - segW * 3, 28));

                for (int index = 0; index < ccLiveStyleTabs.Length; index++)
                    SetBounds(ccLiveStyleTabs[index], scale, new Rectangle(width - 14 - 144 + index * 48, 11, 48, 24));

                SetBounds(ccStatusBanner, scale, new Rectangle(0, 415, width, 32));

                SetBounds(ccTotalsPanel, scale, new Rectangle(0, 0, width, 98));
                SetBounds(ccDetailsPanel, scale, new Rectangle(0, 108, width, 336));
                SetBounds(ccCurrencyButton, scale, new Rectangle(width - 142, 12, 126, 30));

                SetBounds(antigravitySyncLabel, scale, new Rectangle(2, 457, width - 4, 21));
                SetBounds(antigravityModelButton, scale, new Rectangle(0, 483, 84, 34));
                SetBounds(copySetupButton, scale, new Rectangle(92, 483, 114, 34));
                SetBounds(refresh, scale, new Rectangle(width - 88, 483, 88, 34));
                SyncCcRangeThumb(false);
                SyncCcLiveStyleThumb(false);
            }

            SetBounds(pendingCard, scale, new Rectangle(0, 0, width, 100));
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
            agTrendPage.Visible = isAntigravity && !agLedgerSelected;
            agLedgerPage.Visible = isAntigravity && agLedgerSelected;
            ccTrendPage.Visible = isClaudeCode && !ccLedgerSelected;
            ccLedgerPage.Visible = isClaudeCode && ccLedgerSelected;
            antigravitySyncLabel.Visible = isAntigravity || isClaudeCode;
            antigravityStatusButton.Visible = isAntigravity;
            antigravityUsageButton.Visible = isAntigravity;
            antigravityModelButton.Visible = isAntigravity || isClaudeCode;
            copySetupButton.Visible = isClaudeCode;
            refresh.Visible = connectedSource;
            pendingCard.Visible = !connectedSource;

            if (connectedSource)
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
            CancelSilently(pending);
            pending = null;
            CancelSilently(antigravityQuotaPending);
            antigravityQuotaPending = null;
            CancelSilently(antigravityCreditsPending);
            antigravityCreditsPending = null;
            antigravityQuotaLoading = false;
            antigravityCreditsLoading = false;
            claudeCodeTotalsLoading = false;
            if (!IsDisposed && !Disposing && !InvokeRequired &&
                refresh != null && !refresh.IsDisposed && !refresh.Disposing)
            {
                refresh.Text = "↻  刷新";
                refresh.Enabled = true;
            }
        }

        private async void ReadSelectedSource()
        {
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
                            agDetailsPanel.SetAntigravityCredits(lastAntigravityCredits, false, lastAntigravityLedgerAtUtc);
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
        }

        private void SyncClaudeCodeActivitySnapshot()
        {
            UsageSnapshot ccSnap = BuildClaudeCodeUsageSnapshot();
            ccActivity.SetSnapshot(ccSnap);
            AdditionalUsageTotals totals = CurrentClaudeCodeTotals;
            if ((ccSnap.LocalTokenUsage == null || ccSnap.LocalTokenUsage.DailyHistory == null) &&
                totals != null && totals.RecentDays != null && totals.RecentDays.Count > 0)
            {
                ccActivity.SetLocalDays(totals.RecentDays);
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
            UsageSnapshot geminiGroup = snapshot == null ? null : snapshot.GetAntigravityGroup(AntigravityQuotaGroup.Gemini);
            UsageSnapshot claudeGroup = snapshot == null ? null : snapshot.GetAntigravityGroup(AntigravityQuotaGroup.ClaudeGpt);

            geminiGroupCard.SetWindows(gemini5h, gemini7d, geminiGroup);
            claudeGptGroupCard.SetWindows(claudeGpt5h, claudeGpt7d, claudeGroup);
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
            UsageSnapshot quota = snapshot == null ? null : snapshot.GetClaudeCodeQuota();
            if (quota != null && quota.Primary != null && string.IsNullOrEmpty(quota.Primary.Key))
                quota.Primary.Key = "primary";
            if (quota != null && quota.Secondary != null && string.IsNullOrEmpty(quota.Secondary.Key))
                quota.Secondary.Key = "secondary";
            ccPrimaryCard.SetWindow(quota == null ? null : quota.Primary);
            ccSecondaryCard.SetWindow(quota == null ? null : quota.Secondary);
            UsageSnapshot combined = BuildClaudeCodeUsageSnapshot();
            ccTotalsPanel.SetSnapshot(combined);
            ccDetailsPanel.SetSnapshot(combined);
            ccDetailsPanel.SetClaudeCodeQuota(snapshot, lastClaudeCodeLedgerAtUtc);
            SyncClaudeCodeActivitySnapshot();
            UpdateClaudeCodeStatusBanner();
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

        private void UpdateAntigravityStatusBanner()
        {
            if (agStatusBanner == null) return;
            if (lastAntigravityQuota == null || lastAntigravityQuota.Windows == null || lastAntigravityQuota.Windows.Count == 0)
            {
                agStatusBanner.SetCustom("等待桌面版同步", "请打开并登录 Antigravity 桌面版后刷新", UiColors.Muted);
                return;
            }
            DateTime nowUtc = DateTime.UtcNow;
            SourceQuotaWindow[] all =
            {
                lastAntigravityQuota.FindWindow(AntigravityQuotaBuckets.GeminiFiveHours),
                lastAntigravityQuota.FindWindow(AntigravityQuotaBuckets.GeminiWeekly),
                lastAntigravityQuota.FindWindow(AntigravityQuotaBuckets.ClaudeGptFiveHours),
                lastAntigravityQuota.FindWindow(AntigravityQuotaBuckets.ClaudeGptWeekly)
            };
            string[] names = { "Gemini 5h", "Gemini 7d", "Claude / GPT 5h", "Claude / GPT 7d" };
            decimal? lowest = null;
            string lowestName = null;
            bool anyExpired = false;
            int validCount = 0;
            for (int index = 0; index < all.Length; index++)
            {
                SourceQuotaWindow w = all[index];
                if (w == null) continue;
                TimeSpan? countdown = w.GetResetCountdown(nowUtc);
                bool expired = countdown.HasValue && countdown.Value <= TimeSpan.Zero;
                if (expired) anyExpired = true;
                if (w.RemainingPercent.HasValue)
                {
                    validCount++;
                    if (!expired && (!lowest.HasValue || w.RemainingPercent.Value < lowest.Value))
                    {
                        lowest = w.RemainingPercent.Value;
                        lowestName = names[index];
                    }
                }
            }
            if (validCount == 0 && !anyExpired)
            {
                agStatusBanner.SetCustom("暂无额度数据", "请打开并登录 Antigravity 桌面版后刷新", UiColors.Muted);
                return;
            }
            if (lowest.HasValue && lowest.Value <= 0m)
            {
                agStatusBanner.SetCustom("额度已耗尽", lowestName + " 窗口已耗尽，请查看重置时间", UiColors.Danger);
                return;
            }
            if (lowest.HasValue && lowest.Value <= 10m)
            {
                agStatusBanner.SetCustom("剩余额度较低", lowestName + " 余量较低，建议留意重置时间", UiColors.Danger);
                return;
            }
            if (lowest.HasValue && lowest.Value <= 25m)
            {
                agStatusBanner.SetCustom("剩余额度偏紧", "仍可继续使用，注意 " + lowestName + " 余量", UiColors.Warning);
                return;
            }
            if (anyExpired)
            {
                agStatusBanner.SetCustom("待同步", "部分窗口已到点，等待桌面版同步", UiColors.Warning);
                return;
            }
            agStatusBanner.SetCustom("剩余额度充足",
                validCount < 4 ? "已同步分组均可正常使用" : "Gemini 与 Claude / GPT 分组均可正常使用",
                UiColors.Success);
        }

        private void UpdateClaudeCodeStatusBanner()
        {
            DateTime nowUtc = DateTime.UtcNow;
            ClaudeCodeSpendLimit spend = lastClaudeCodeQuota == null ? null : lastClaudeCodeQuota.ClaudeSpendLimit;
            if (spend != null)
            {
                decimal? pct = UsageDetailsControl.ResolveSpendPercent(spend);
                Color accent = !pct.HasValue ? UiColors.Accent
                    : pct.Value >= 90m ? UiColors.Danger
                    : pct.Value >= 75m ? UiColors.Warning : UiColors.Accent;
                ccStatusBanner.SetCustom("网关支出上限",
                    UsageDetailsControl.FormatClaudeSpendLimit(spend, currentCurrency, nowUtc), accent);
                return;
            }

            UsageSnapshot quota = lastClaudeCodeQuota == null ? null : lastClaudeCodeQuota.GetClaudeCodeQuota();
            if (quota == null || (quota.Primary == null && quota.Secondary == null))
            {
                ccStatusBanner.SetCustom("等待 CLI 状态栏同步", "点击下方「复制连接设置」接入额度", UiColors.Muted);
                return;
            }

            bool pExpired = quota.Primary != null && quota.Primary.ResetsAtUtc.HasValue && quota.Primary.ResetsAtUtc.Value <= nowUtc;
            bool sExpired = quota.Secondary != null && quota.Secondary.ResetsAtUtc.HasValue && quota.Secondary.ResetsAtUtc.Value <= nowUtc;
            if (pExpired || sExpired)
            {
                string detail = pExpired && sExpired ? "5 小时与 7 天窗口已到点，等待状态栏同步"
                    : pExpired ? "5 小时窗口已到点，等待状态栏同步"
                    : "7 天窗口已到点，等待状态栏同步";
                ccStatusBanner.SetCustom("待同步", detail, UiColors.Warning);
                return;
            }

            int highest = 0;
            if (quota.Primary != null) highest = Math.Max(highest, quota.Primary.UsedPercent);
            if (quota.Secondary != null) highest = Math.Max(highest, quota.Secondary.UsedPercent);
            if (highest >= 100)
                ccStatusBanner.SetCustom("额度已耗尽", "请查看对应窗口的重置时间", UiColors.Danger);
            else if (highest >= 90)
                ccStatusBanner.SetCustom("剩余额度较低", "建议留意最近的额度重置时间", UiColors.Danger);
            else if (highest >= 75)
                ccStatusBanner.SetCustom("剩余额度偏紧", "仍可继续使用，注意窗口余量", UiColors.Warning);
            else if (quota.Primary == null)
                ccStatusBanner.SetCustom("剩余额度充足", "7 天窗口可用 · 5 小时窗口暂无数据", UiColors.Success);
            else if (quota.Secondary == null)
                ccStatusBanner.SetCustom("剩余额度充足", "5 小时窗口可用 · 7 天窗口暂无数据", UiColors.Success);
            else
                ccStatusBanner.SetCustom("剩余额度充足", "5 小时与 7 天窗口均可正常使用", UiColors.Success);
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
            Label label = new Label
            {
                Text = text,
                Bounds = bounds,
                Font = UiFonts.Create("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
                ForeColor = color,
                BackColor = Color.Transparent,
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
        private SpringFloat fiveHourSpring = new SpringFloat(0f, 220f, 25f);
        private SpringFloat weeklySpring = new SpringFloat(0f, 220f, 25f);
        private SpringFloat highlightSpring = new SpringFloat(0f, 380f, 34f);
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

        private bool StepAnimation(float dt)
        {
            if (IsDisposed || Disposing || !UiMotion.ShouldAnimate(this)) return false;
            double elapsedMs = staggerWatch.Elapsed.TotalMilliseconds;

            bool moving = highlightSpring.Step(dt);
            if (fiveHourDelayMs > 0 && elapsedMs < fiveHourDelayMs)
            {
                moving = true;
            }
            else
            {
                fiveHourDelayMs = 0;
                moving |= fiveHourSpring.Step(dt);
            }
            if (weeklyDelayMs > 0 && elapsedMs < weeklyDelayMs)
            {
                moving = true;
            }
            else
            {
                weeklyDelayMs = 0;
                moving |= weeklySpring.Step(dt);
            }
            Invalidate();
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

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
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
            float highlight = animate ? highlightSpring.Value : (hovered || selected ? 1f : 0f);
            UiDrawing.DrawAppleCard(graphics, new Rectangle(0, 0, width - 1, height - 2), 15, highlight);

            Color badgeColor = isGemini ? UiColors.Accent : UiColors.WeeklyQuota;
            using (SolidBrush dot = new SolidBrush(badgeColor))
                graphics.FillEllipse(dot, 14, 15, 7, 7);
            using (Pen divider = new Pen(UiDrawing.WithAlpha(UiColors.Border, UiTheme.IsDark ? 95 : 130)))
                graphics.DrawLine(divider, 14, 31, width - 14, 31);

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
