using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using CancellationToken = System.Threading.CancellationToken;

namespace UsagePeek
{
    internal sealed class TrayApplicationContext : ApplicationContext
    {
        private readonly IUsageProvider provider;
        private readonly UsageCache cache;
        private readonly EstimateAudit estimateAudit;
        private readonly QuotaHistory quotaHistory = new QuotaHistory();
        private readonly CodexTpsMonitor tpsMonitor = new CodexTpsMonitor(LocalUsageScanner.ResolveCodexHome());
        private readonly AntigravityTpsMonitor antigravityTpsMonitor = new AntigravityTpsMonitor(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini"));
        private readonly ClaudeCodeTpsMonitor claudeCodeTpsMonitor = new ClaudeCodeTpsMonitor();
        private System.Threading.CancellationTokenSource antigravityRequest;
        private readonly ResetCreditNotificationTracker resetCreditNotificationTracker;
        private readonly ExchangeRateService exchangeRateService;
        private readonly CurrencyDisplayState currencyState;
        private readonly StartupManager startupManager;
        private readonly UpdateService updateService;
        private readonly DisplayModeSettings displayModeSettings;
        private readonly DisplayModePreference displayPreference;
        private readonly MainForm form;
        private readonly PetForm petForm;
        private readonly ContextMenuStrip menu;
        private readonly ToolStripMenuItem petAlwaysOnTopMenuItem;
        private readonly ToolStripMenuItem petAutoMoveMenuItem;
        private readonly NotifyIcon trayIcon;
        private readonly TaskbarCreatedListener taskbarCreatedListener;
        private readonly Timer refreshTimer;
        private readonly Timer tpsTimer;
        private readonly Timer initialRefreshTimer;
        private readonly Timer activationTimer;
        private readonly Timer secondaryWarmTimer;
        private int secondaryWarmStage;
        private readonly System.Threading.EventWaitHandle activationEvent;
        private readonly Icon icon;
        private SettingsForm settingsDialog;
        private UsageHistoryForm historyDialog;
        private UsageBreakdownForm estimateDialog;
        private UsageSnapshot lastSnapshot;
        private SourceQuotaSnapshot lastAntigravityPetQuota;
        private bool refreshing;
        private bool pollingTps;
        private bool checkingNetwork;
        private bool refreshingAllSources;
        private bool exiting;
        private bool checkingUpdate;
        private DateTime? lastRefreshAttemptUtc;
        private DateTime? lastRefreshSuccessUtc;
        private string lastRefreshErrorCode;

        public TrayApplicationContext(
            bool startHidden,
            System.Threading.EventWaitHandle instanceActivationEvent)
        {
            activationEvent = instanceActivationEvent;
            provider = new CodexUsageProvider();
            cache = new UsageCache();
            resetCreditNotificationTracker = new ResetCreditNotificationTracker();
            exchangeRateService = new ExchangeRateService();
            currencyState = new CurrencyDisplayState();
            startupManager = new StartupManager();
            updateService = new UpdateService();
            displayModeSettings = new DisplayModeSettings();
            displayPreference = displayModeSettings.Load();
            UiTheme.SetMode(displayPreference.GetThemeMode());
            form = new MainForm(quotaHistory);
            form.SetInitialDashboardPage(displayPreference.GetDashboardPage());
            petForm = new PetForm();
            petForm.SetAppearance(displayPreference.GetPetAppearance());
            petForm.SetUsageDisplayMode(
                displayPreference.GetPetUsageDisplayMode());
            petForm.SetScalePercent(
                displayPreference.GetPetScalePercent());
            petForm.SetAlwaysOnTop(
                displayPreference.GetPetAlwaysOnTop());
            petForm.SetAutoMoveEnabled(
                displayPreference.GetPetAutoMoveEnabled());
            form.RefreshRequested += async delegate { await RefreshAllSourcesAsync(); };
            form.DashboardPageChanged += delegate
            {
                DashboardPage page = form.CurrentDashboardPage;
                if (displayPreference.GetDashboardPage() == page) return;
                displayPreference.SetDashboardPage(page);
                displayModeSettings.Save(displayPreference);
            };
            form.CurrencyToggleRequested += async delegate { await ToggleCurrencyAsync(); };
            form.RepairRequested += delegate { ShowCodexConnectionHelp(); };
            form.ModelUsageRequested += delegate { ShowModelUsage(); };
            form.UsageHistoryRequested += delegate { ShowUsageHistory(); };
            form.EstimateAuditRequested += delegate { ShowEstimateAudit(); };
            form.SettingsRequested += delegate { ShowSettings(); };
            form.SetCurrencyState(currencyState);
            form.FormClosed += delegate { ExitApplication(); };
            petForm.DetailsRequested += delegate { ShowDetails(); };
            petForm.RefreshRequested += async delegate { await RefreshAllSourcesAsync(); };
            petForm.AntigravityRefreshRequested += async delegate { await RefreshAntigravityQuotaAsync(); };
            petForm.LocationCommitted += delegate
            {
                displayPreference.SetPetLocation(petForm.Location);
                displayModeSettings.Save(displayPreference);
            };

            menu = new ContextMenuStrip();
            menu.ShowImageMargin = false;
            menu.ShowCheckMargin = true;
            menu.DropShadowEnabled = true;
            menu.Renderer = new GlassMenuRenderer(false);
            menu.BackColor = GlassMenuRenderer.SurfaceColor;
            menu.ForeColor = UiColors.Text;
            menu.Font = UiFonts.Create("Microsoft YaHei UI", 9f, FontStyle.Regular);
            menu.Padding = new Padding(5);
            menu.HandleCreated += delegate { UiTheme.TryApplyPopupChrome(menu); };
            menu.Opening += delegate
            {
                ApplyMenuTheme();
                UiTheme.TryApplyPopupChrome(menu);
            };
            UiTheme.Changed += HandleThemeChanged;
            ToolStripMenuItem openItem = new ToolStripMenuItem("打开用量详情");
            openItem.Click += delegate { ShowDetails(); };
            ToolStripMenuItem refreshItem = new ToolStripMenuItem("立即刷新");
            refreshItem.Click += async delegate { await RefreshAllSourcesAsync(); };
            ToolStripMenuItem modelUsageItem =
                new ToolStripMenuItem("查看模型用量占比");
            modelUsageItem.Click += delegate { ShowModelUsage(); };
            ToolStripMenuItem sourcesItem = new ToolStripMenuItem("更多用量…");
            sourcesItem.Click += delegate
            {
                if (menu.Visible) menu.Close();
                IntPtr unused = form.Handle;
                form.BeginInvoke(new MethodInvoker(delegate
                {
                    if (exiting || (historyDialog != null && historyDialog.Visible) || estimateDialog != null) return;
                    form.ShowSource(UsageSource.ClaudeCode);
                    ShowDetails();
                }));
            };
            petAlwaysOnTopMenuItem =
                new ToolStripMenuItem("桌宠保持置顶");
            petAlwaysOnTopMenuItem.Checked =
                displayPreference.GetPetAlwaysOnTop();
            petAlwaysOnTopMenuItem.Click += delegate
            {
                TogglePetAlwaysOnTopFromMenu();
            };
            petAutoMoveMenuItem = new ToolStripMenuItem("桌宠自动移动");
            petAutoMoveMenuItem.Checked =
                displayPreference.GetPetAutoMoveEnabled();
            petAutoMoveMenuItem.Click += delegate
            {
                TogglePetAutoMoveFromMenu();
            };
            ToolStripMenuItem settingsItem =
                new ToolStripMenuItem("设置与诊断…");
            settingsItem.Click += delegate { ShowSettings(); };
            ToolStripMenuItem updateItem = new ToolStripMenuItem("联网检查更新");
            updateItem.Click += async delegate { await CheckForUpdatesAsync(false); };
            ToolStripMenuItem aboutItem = new ToolStripMenuItem("关于 UsagePeek");
            aboutItem.Click += delegate { ShowAbout(); };
            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出");
            exitItem.Click += delegate { ExitApplication(); };
            menu.Items.Add(openItem);
            menu.Items.Add(refreshItem);
            menu.Items.Add(modelUsageItem);
            menu.Items.Add(sourcesItem);
            menu.Items.Add(petAlwaysOnTopMenuItem);
            menu.Items.Add(petAutoMoveMenuItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(settingsItem);
            menu.Items.Add(updateItem);
            menu.Items.Add(aboutItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);
            foreach (ToolStripItem menuEntry in menu.Items)
            {
                if (menuEntry is ToolStripMenuItem)
                    menuEntry.Padding = new Padding(0, 4, 0, 4);
            }

            icon = IconFactory.Create();
            trayIcon = new NotifyIcon();
            trayIcon.Icon = icon;
            trayIcon.Text = "UsagePeek · 等待读取";
            trayIcon.Visible = true;
            trayIcon.ContextMenuStrip = menu;
            AttachContextMenu(form, menu);
            petForm.ContextMenuStrip = menu;
            trayIcon.MouseUp += delegate(object sender, MouseEventArgs args)
            {
                if (args.Button == MouseButtons.Left)
                {
                    if ((historyDialog != null && historyDialog.Visible) || displayPreference.GetDisplayMode() ==
                        UsageDisplayMode.Pet)
                    {
                        ShowDetails();
                    }
                    else
                    {
                        form.ToggleNearTray();
                    }
                }
            };
            taskbarCreatedListener =
                new TaskbarCreatedListener(ReRegisterTrayIcon);

            // Only check Windows connectivity between deadlines, including when both windows are hidden.
            refreshTimer = new Timer { Interval = UsageRefreshSchedule.NetworkCheckMilliseconds };
            refreshTimer.Tick += async delegate { await CheckUsageScheduleAsync(); };
            refreshTimer.Start();
            try { NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged; }
            catch (NetworkInformationException) { } // Local connectivity checks still run.

            tpsTimer = new Timer { Interval = 1000 };
            tpsTimer.Tick += async delegate
            {
                if (petForm.Visible) petForm.UpdateHoliday(DateTime.Today);
                await PollCodexTpsAsync();
            };
            petForm.VisibleChanged += delegate
            {
                if (petForm.Visible) petForm.UpdateHoliday(DateTime.Today);
                UpdateTpsPolling();
            };
            form.LiveChartVisibilityChanged += delegate { UpdateTpsPolling(); };

            initialRefreshTimer = new Timer();
            initialRefreshTimer.Interval = 300;
            initialRefreshTimer.Tick += async delegate
            {
                initialRefreshTimer.Stop();
                await CheckUsageScheduleAsync();
                if (!exiting && updateService.IsConfigured)
                {
                    await CheckForUpdatesAsync(true);
                }
            };
            initialRefreshTimer.Start();

            activationTimer = new Timer();
            activationTimer.Interval = 150;
            activationTimer.Tick += delegate
            {
                if (!exiting && activationEvent.WaitOne(0))
                {
                    ShowDetails();
                }
            };
            activationTimer.Start();

            lastSnapshot = cache.Load();
            estimateAudit = lastSnapshot == null ? new EstimateAudit() : lastSnapshot.EstimateAudit ?? new EstimateAudit();
            if (estimateAudit.Current != null && estimateAudit.Current.IsValid)
            {
                currencyState.UsdToCnyRate = estimateAudit.Current.CnyRate;
                currencyState.RateDateUtc = estimateAudit.Current.RateDateUtc;
            }
            if (lastSnapshot != null)
            {
                form.ShowSnapshot(lastSnapshot, null);
                petForm.SetUsage(lastSnapshot);
                UpdateTrayText(lastSnapshot, true);
            }

            if (displayPreference.GetDisplayMode() == UsageDisplayMode.Pet)
            {
                petForm.ShowAtPreferredLocation(
                    displayPreference.GetPetLocation());
            }
            else if (!startHidden)
            {
                form.ShowNearTray();
            }

            if (updateService.TryConsumeRollbackNotice())
            {
                trayIcon.ShowBalloonTip(8000, "UsagePeek · 更新已回滚",
                    "新版本未能正常启动，已自动恢复旧版本。",
                    ToolTipIcon.Warning);
            }

            secondaryWarmTimer = new Timer();
            secondaryWarmTimer.Interval = 1800;
            secondaryWarmTimer.Tick += OnSecondaryWarmTick;

            Application.Idle += WarmMainWindowOnIdle;
        }

        private async Task RefreshAllSourcesAsync(bool automatic = false)
        {
            if (exiting || refreshingAllSources) return;
            refreshingAllSources = true;
            try
            {
                if (!automatic) SourceQuotaStatusLine.RefreshSchedule.RecordAttempt();
                // The panel refresh includes AGY. The pet reads the result from the same cache.
                await Task.WhenAll(RefreshAsync(), form.RefreshAdditionalSourcesAsync());
                if (!exiting && historyDialog != null && historyDialog.Visible &&
                    historyDialog.CurrentSource == UsageSource.GeminiWeb)
                {
                    historyDialog.SetUsage(form.BuildGeminiWebUsageSnapshot());
                    await historyDialog.LoadHistoryAsync();
                }
            }
            finally { refreshingAllSources = false; }
        }

        private async Task RefreshAsync()
        {
            if (exiting || refreshing)
            {
                return;
            }

            refreshing = true;
            lastRefreshAttemptUtc = DateTime.UtcNow;
            form.SetLoading(true);
            petForm.SetRefreshing(true);

            Task historyWrite = null;
            try
            {
                UsageSnapshot snapshot = await provider.FetchAsync(delegate(UsageSnapshot quota)
                {
                    if (exiting) return;
                    ShowLiveQuota(quota);
                    historyWrite = Task.Run(delegate { quotaHistory.Record(quota); });
                });
                if (exiting) return;
                if (snapshot.LocalTokenUsage == null && lastSnapshot != null)
                    snapshot.LocalTokenUsage = lastSnapshot.LocalTokenUsage;
                estimateAudit.RecordLedger(snapshot.LocalTokenUsage, currencyState, DateTime.UtcNow);
                snapshot.EstimateAudit = estimateAudit;
                lastSnapshot = snapshot;
                cache.Save(snapshot);
                if (historyWrite != null) await historyWrite;
                if (exiting) return;
                form.ShowSnapshot(snapshot, null);
                if (historyDialog != null && historyDialog.CurrentSource == UsageSource.Codex)
                {
                    historyDialog.SetUsage(snapshot);
                    await historyDialog.LoadHistoryAsync();
                }
            }
            catch (Exception ex)
            {
                if (exiting) return;
                lastRefreshErrorCode = ClassifyRefreshError(ex.Message);
                if (lastSnapshot != null)
                {
                    lastSnapshot.IsStale = true;
                    form.ShowSnapshot(lastSnapshot, ex.Message);
                    petForm.SetUsage(lastSnapshot);
                    if (historyDialog != null && historyDialog.CurrentSource == UsageSource.Codex) historyDialog.SetUsage(lastSnapshot);
                    UpdateTrayText(lastSnapshot, true);
                }
                else
                {
                    form.ShowError(ex.Message);
                    trayIcon.Text = "UsagePeek · 读取失败";
                }
            }
            finally
            {
                refreshing = false;
                if (!exiting)
                {
                    form.SetLoading(false);
                    petForm.SetRefreshing(false);
                    if (settingsDialog != null && !settingsDialog.IsDisposed)
                        settingsDialog.RefreshDiagnosticsIfVisible();
                }
            }
        }

        private void ShowLiveQuota(UsageSnapshot quota)
        {
            UsageSnapshot previous = lastSnapshot;
            // Keep the last totals on screen while the account and local ledger catch up.
            lastSnapshot = quota.WithTokenUsage(
                previous != null && previous.PlanType == quota.PlanType ? previous.AccountTokenUsage : null,
                previous == null ? null : previous.LocalTokenUsage);
            lastSnapshot.EstimateAudit = estimateAudit;
            lastRefreshSuccessUtc = DateTime.UtcNow;
            lastRefreshErrorCode = null;
            form.ShowSnapshot(lastSnapshot, null);
            petForm.SetRefreshing(false);
            petForm.SetLiveUsage(lastSnapshot);
            UpdateTrayText(lastSnapshot, false);

            ResetCreditGrantNotification grant = resetCreditNotificationTracker.Observe(quota);
            ResetCreditExpiryNotification expiry = resetCreditNotificationTracker.ObserveExpiry(quota, DateTime.UtcNow);
            if (expiry != null) ShowResetCreditExpiry(expiry, grant);
            else ShowResetCreditGrant(grant);
        }

        private void UpdateTpsPolling()
        {
            tpsTimer.Enabled = !exiting && (petForm.Visible || form.IsLiveChartVisible ||
                form.IsAntigravityLiveChartVisible || form.IsClaudeCodeLiveChartVisible);
        }

        private async Task PollCodexTpsAsync()
        {
            if (exiting || pollingTps || (!petForm.Visible && !form.IsLiveChartVisible &&
                !form.IsAntigravityLiveChartVisible && !form.IsClaudeCodeLiveChartVisible)) return;
            pollingTps = true;
            try
            {
                DateTime observedAtUtc = DateTime.UtcNow;
                bool sampleCodex = petForm.Visible || form.IsLiveChartVisible;
                bool sampleAntigravity = petForm.Visible || form.IsAntigravityLiveChartVisible;
                bool sampleClaudeCode = form.IsClaudeCodeLiveChartVisible;
                double? antigravityRate = null;
                double? claudeCodeRate = null;
                SourceQuotaSnapshot antigravityQuota = null;
                CodexTpsReading reading = await Task.Run(delegate
                {
                    CodexTpsReading codex = sampleCodex ? tpsMonitor.Poll(observedAtUtc) : null;
                    if (sampleAntigravity)
                    {
                        antigravityRate = antigravityTpsMonitor.Poll(observedAtUtc);
                        antigravityQuota = SourceQuotaStatusLine.Load(AdditionalUsageSource.Antigravity);
                    }
                    if (sampleClaudeCode)
                    {
                        claudeCodeRate = claudeCodeTpsMonitor.Poll(observedAtUtc);
                    }
                    return codex;
                });
                if (exiting) return;
                if (sampleCodex) form.SetLiveTps(observedAtUtc, tpsMonitor.LiveTokensPerSecond);
                if (sampleAntigravity)
                {
                    form.SetAntigravityLiveTps(observedAtUtc, antigravityRate);
                    ApplyAntigravityPetQuota(antigravityQuota);
                }
                if (sampleClaudeCode)
                {
                    form.SetClaudeCodeLiveTps(observedAtUtc, claudeCodeRate);
                }
                if (petForm.Visible && sampleCodex && sampleAntigravity)
                {
                    bool codexActive = reading != null;
                    bool antigravityActive = antigravityRate.GetValueOrDefault() > 0;
                    petForm.SetTotalTps(codexActive || antigravityActive,
                        codexActive ? tpsMonitor.LiveTokensPerSecond : null,
                        antigravityActive ? antigravityRate : null);
                }
            }
            finally { pollingTps = false; }
        }

        private void OnNetworkAvailabilityChanged(object sender, NetworkAvailabilityEventArgs args)
        {
            if (!args.IsAvailable) SourceQuotaStatusLine.MarkAntigravityOffline();
            if (!form.IsHandleCreated) return;
            try
            {
                form.BeginInvoke(new MethodInvoker(async delegate
                {
                    if (exiting) return;
                    if (!args.IsAvailable) PauseUsageRefresh();
                    else await CheckUsageScheduleAsync();
                }));
            }
            catch (InvalidOperationException) { } // The form may be closing.
        }

        private void PauseUsageRefresh()
        {
            SourceQuotaStatusLine.MarkAntigravityOffline();
            GeminiWebQuota.Default.MarkOffline();
            if (antigravityRequest != null) antigravityRequest.Cancel();
            ApplyAntigravityPetQuota(null);
            form.MarkGoogleQuotaOffline();
            if (historyDialog != null && historyDialog.Visible) historyDialog.UpdateGeminiWebPlan();
            if (lastSnapshot == null || lastSnapshot.IsStale) return;
            lastSnapshot.IsStale = true;
            form.ShowSnapshot(lastSnapshot, null);
            petForm.SetUsage(lastSnapshot);
            UpdateTrayText(lastSnapshot, true);
            if (settingsDialog != null && !settingsDialog.IsDisposed)
                settingsDialog.RefreshDiagnosticsIfVisible();
        }

        private async Task CheckUsageScheduleAsync()
        {
            if (exiting || checkingNetwork) return;
            checkingNetwork = true;
            bool online;
            try { online = await Task.Run(() => SourceQuotaStatusLine.HasInternetConnection(false)); }
            finally { checkingNetwork = false; }
            if (exiting) return;
            if (!online) PauseUsageRefresh();
            else if (!refreshingAllSources && SourceQuotaStatusLine.RefreshSchedule.TryBeginPoll(online))
                await RefreshAllSourcesAsync(true);
            if (!exiting) refreshTimer.Interval = SourceQuotaStatusLine.RefreshSchedule.NextCheckMilliseconds;
        }

        private async Task RefreshAntigravityQuotaAsync()
        {
            if (exiting || antigravityRequest != null) return;
            petForm.SetAntigravityRefreshInProgress(true);
            antigravityRequest = new System.Threading.CancellationTokenSource();
            try
            {
                SourceQuotaSnapshot quota = await SourceQuotaStatusLine.RefreshAntigravityAsync(antigravityRequest.Token);
                if (!exiting && !antigravityRequest.IsCancellationRequested) ApplyAntigravityPetQuota(quota);
            }
            catch (OperationCanceledException) { }
            finally
            {
                antigravityRequest.Dispose();
                antigravityRequest = null;
                if (!exiting) petForm.SetAntigravityRefreshInProgress(false);
            }
        }

        private void ApplyAntigravityPetQuota(SourceQuotaSnapshot quota)
        {
            if (quota != null)
            {
                form.ReceiveAntigravityQuota(quota);
                if (quota.IsNewerThan(lastAntigravityPetQuota))
                    lastAntigravityPetQuota = quota;
            }
            if (lastAntigravityPetQuota == null) return;
            bool stale = SourceQuotaStatusLine.IsAntigravityQuotaStale(lastAntigravityPetQuota.ObservedAtUtc);
            petForm.SetAntigravityQuotas(
                lastAntigravityPetQuota.GetAntigravityGroup(AntigravityQuotaGroup.Gemini, stale, includePending: true),
                lastAntigravityPetQuota.GetAntigravityGroup(AntigravityQuotaGroup.ClaudeGpt, stale, includePending: true));
        }

        private async Task ToggleCurrencyAsync()
        {
            if (currencyState.ShowCny)
            {
                currencyState.ShowCny = false;
                form.SetCurrencyState(currencyState);
                form.ShowTransientStatus("已切换为美元显示。", false);
                return;
            }

            form.SetCurrencyLoading(true);
            try
            {
                ExchangeRateSnapshot rate =
                    await exchangeRateService.FetchUsdToCnyAsync();
                currencyState.UsdToCnyRate = rate.UsdToCnyRate;
                currencyState.RateDateUtc = rate.RateDateUtc;
                currencyState.ShowCny = true;
                if (estimateAudit.RecordRate(currencyState, DateTime.UtcNow) && lastSnapshot != null)
                {
                    lastSnapshot.EstimateAudit = estimateAudit;
                    cache.Save(lastSnapshot);
                }
                AdditionalUsageTotals agTotals = form.CurrentAntigravityTotals;
                if (agTotals != null && agTotals.LocalUsage != null)
                {
                    LocalTokenUsageSnapshot agLocal = agTotals.LocalUsage;
                    CurrencyDisplayState rateCopy = new CurrencyDisplayState
                    {
                        ShowCny = currencyState.ShowCny,
                        UsdToCnyRate = currencyState.UsdToCnyRate,
                        RateDateUtc = currencyState.RateDateUtc
                    };
                    agTotals.EstimateAudit = await Task.Run(delegate
                    {
                        return AdditionalUsageReader.UpdateAntigravityEstimateAudit(agLocal, rateCopy);
                    });
                }
                AdditionalUsageTotals ccTotals = form.CurrentClaudeCodeTotals;
                if (ccTotals != null && ccTotals.LocalUsage != null)
                {
                    LocalTokenUsageSnapshot ccLocal = ccTotals.LocalUsage;
                    CurrencyDisplayState rateCopy = new CurrencyDisplayState
                    {
                        ShowCny = currencyState.ShowCny,
                        UsdToCnyRate = currencyState.UsdToCnyRate,
                        RateDateUtc = currencyState.RateDateUtc
                    };
                    ccTotals.EstimateAudit = await Task.Run(delegate
                    {
                        return AdditionalUsageReader.UpdateClaudeCodeEstimateAudit(ccLocal, rateCopy);
                    });
                }
                form.SetCurrencyState(currencyState);
                string date = rate.RateDateUtc.HasValue
                    ? rate.RateDateUtc.Value.ToLocalTime().ToString("yyyy-MM-dd")
                    : "最新工作日";
                form.ShowTransientStatus("人民币参考汇率已更新 · " + date, false);
            }
            catch (Exception ex)
            {
                currencyState.ShowCny = false;
                form.SetCurrencyState(currencyState);
                form.ShowTransientStatus("汇率获取失败 · " + ex.Message, true);
            }
            finally
            {
                form.SetCurrencyLoading(false);
                form.SetCurrencyState(currencyState);
                if (historyDialog != null && historyDialog.Visible)
                {
                    UsageSnapshot historySnapshot;
                    if (historyDialog.CurrentSource == UsageSource.Antigravity)
                        historySnapshot = form.BuildAntigravityUsageSnapshot();
                    else if (historyDialog.CurrentSource == UsageSource.ClaudeCode)
                        historySnapshot = form.BuildClaudeCodeUsageSnapshot();
                    else if (historyDialog.CurrentSource == UsageSource.GeminiWeb)
                        historySnapshot = form.BuildGeminiWebUsageSnapshot();
                    else
                        historySnapshot = lastSnapshot;
                    historyDialog.SetUsage(historySnapshot);
                }
            }
        }

        private async Task CheckForUpdatesAsync(bool silent)
        {
            if (checkingUpdate || exiting)
            {
                return;
            }

            if (!updateService.IsConfigured)
            {
                if (!silent)
                {
                    MessageBox.Show(updateService.ConfigurationHint,
                        "UsagePeek 更新", MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
                return;
            }

            checkingUpdate = true;
            if (!silent)
            {
                form.ShowTransientStatus("正在联网检查更新…", false);
            }
            try
            {
                UpdateCheckResult update = await updateService.CheckAsync();
                if (!update.IsUpdateAvailable)
                {
                    if (!silent)
                    {
                        form.ShowTransientStatus("当前已是最新版本 · " +
                            update.CurrentVersion, false);
                        trayIcon.ShowBalloonTip(2200, "UsagePeek",
                            "当前已是最新版本。", ToolTipIcon.Info);
                    }
                    return;
                }

                string notes = string.IsNullOrWhiteSpace(update.Notes)
                    ? string.Empty
                    : "\r\n\r\n" + update.Notes;
                DialogResult choice = MessageBox.Show(
                    "发现 UsagePeek " + update.LatestVersion +
                    "。是否下载、校验并安装？" + notes,
                    "UsagePeek 更新", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information);
                if (choice != DialogResult.Yes)
                {
                    return;
                }

                form.ShowTransientStatus("正在下载并校验更新…", false);
                PreparedUpdate prepared = await updateService.DownloadAsync(update);
                updateService.LaunchUpdater(prepared);
                ExitApplication();
            }
            catch (Exception ex)
            {
                if (!silent)
                {
                    form.ShowTransientStatus("检查更新失败 · " + ex.Message, true);
                    MessageBox.Show("更新失败：" + ex.Message,
                        "UsagePeek 更新", MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            }
            finally
            {
                checkingUpdate = false;
            }
        }

        private void ShowCodexConnectionHelp()
        {
            if (exiting) return;
            MessageBox.Show(
                "UsagePeek 通过本机 Codex 桌面版内置组件读取额度。\r\n\r\n" +
                "请按以下步骤处理：\r\n" +
                "1. 打开或更新 Codex 桌面版到最新版本；\r\n" +
                "2. 在 Codex 桌面版中完成账号登录；\r\n" +
                "3. 返回 UsagePeek 点击「↻ 刷新」。",
                "UsagePeek · Codex 连接帮助",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            if (!exiting) ShowDetails();
        }

        private void UpdateTrayText(UsageSnapshot snapshot, bool stale)
        {
            snapshot.NormalizeQuotaWindows();
            string primary = snapshot.Primary == null
                ? "--"
                : "剩余 " + snapshot.Primary.RemainingPercent + "%";
            string secondary = snapshot.Secondary == null
                ? "--"
                : "剩余 " + snapshot.Secondary.RemainingPercent + "%";
            string suffix = stale ? " · 缓存" : string.Empty;
            bool weeklyOnly = snapshot.Primary == null &&
                (snapshot.Secondary != null || snapshot.IsProPlan());
            string primaryLabel = snapshot.Primary == null ? "5h" :
                snapshot.Primary.GetCompactLabel("5h");
            string secondaryLabel = snapshot.Secondary == null ? "7d" :
                snapshot.Secondary.GetCompactLabel("7d");
            string text = weeklyOnly ? "UsagePeek · " + secondaryLabel + " " + secondary + suffix :
                "UsagePeek · " + primaryLabel + " " + primary + " · " +
                secondaryLabel + " " + secondary + suffix;
            trayIcon.Text = text.Length > 63 ? text.Substring(0, 63) : text;
        }

        private void ShowResetCreditExpiry(ResetCreditExpiryNotification notification,
            ResetCreditGrantNotification grant)
        {
            string message = "有 " + notification.ExpiringCreditCount +
                " 张重置卡将在 24 小时内到期。\n最近到期：" +
                notification.EarliestExpiryUtc.ToLocalTime().ToString("M月d日 HH:mm") +
                "\n请在到期前按需使用。";
            if (grant != null && grant.NewCreditCount > 0)
            {
                message += "\n同时检测到 " + grant.NewCreditCount + " 张新的重置卡。";
            }
            trayIcon.ShowBalloonTip(8000, "UsagePeek · 重置卡即将到期",
                message, ToolTipIcon.Warning);
        }

        private void ShowResetCreditGrant(
            ResetCreditGrantNotification notification)
        {
            if (notification == null || notification.NewCreditCount <= 0)
            {
                return;
            }

            string message = notification.NewCreditCount == 1
                ? "检测到 1 张新的重置卡。"
                : "检测到 " + notification.NewCreditCount + " 张新的重置卡。";
            if (notification.AvailableCount.HasValue)
            {
                message += "\n当前可用 " + notification.AvailableCount.Value + " 张。";
            }
            if (notification.EarliestExpiryUtc.HasValue)
            {
                message += "\n最近到期：" +
                    notification.EarliestExpiryUtc.Value.ToLocalTime()
                        .ToString("M月d日 HH:mm");
            }

            trayIcon.ShowBalloonTip(8000, "UsagePeek · 收到重置卡",
                message, ToolTipIcon.Info);
        }

        private void ShowModelUsage()
        {
            if (historyDialog != null && historyDialog.Visible) return;
            bool isAntigravity = form.CurrentSource == UsageSource.Antigravity;
            bool isClaudeCode = form.CurrentSource == UsageSource.ClaudeCode;
            UsageSnapshot target = isAntigravity
                ? form.BuildAntigravityUsageSnapshot()
                : isClaudeCode
                    ? form.BuildClaudeCodeUsageSnapshot()
                    : lastSnapshot;
            if (target == null || target.LocalTokenUsage == null ||
                target.LocalTokenUsage.ModelUsage == null ||
                target.LocalTokenUsage.ModelUsage.Count == 0)
            {
                if (!isAntigravity && !isClaudeCode) form.ShowSource(UsageSource.Codex);
                ShowDetails();
                form.ShowTransientStatus("暂无模型分组数据，请先刷新。", true);
                return;
            }

            bool returnToDetails = form.Visible ||
                displayPreference.GetDisplayMode() == UsageDisplayMode.Classic;
            form.Hide();
            DialogResult result;
            using (ModelUsageForm dialog = new ModelUsageForm(target))
            {
                dialog.PlaceNearTray();
                result = dialog.ShowDialog();
            }
            if (!exiting && (returnToDetails || result == DialogResult.OK))
            {
                ShowDetails();
            }
        }

        private bool returningFromHistory;

        private void ShowDetails(bool allowWhileHistoryVisible = false)
        {
            if (estimateDialog != null)
            {
                if (estimateDialog.Visible) estimateDialog.BringToForeground();
                return;
            }
            if (!allowWhileHistoryVisible && historyDialog != null && historyDialog.Visible)
            {
                historyDialog.BringToForeground();
                return;
            }

            if (displayPreference.GetDisplayMode() == UsageDisplayMode.Pet)
            {
                if (!petForm.Visible)
                {
                    petForm.ShowAtPreferredLocation(
                        displayPreference.GetPetLocation());
                }
                else
                {
                    petForm.EnsureVisibleOnAvailableScreen();
                }
                if (petForm.WindowState != FormWindowState.Normal)
                    petForm.WindowState = FormWindowState.Normal;
                // Raise the pet without activation BEFORE showing MainForm so MainForm lands
                // cleanly on top with foreground focus in a single activation pass.
                petForm.BringToFrontWithoutActivation();
                form.ShowNearAnchor(petForm.Bounds);
                return;
            }

            form.ShowNearTray();
        }

        private async void ShowUsageHistory()
        {
            if (exiting || estimateDialog != null) return;
            if (historyDialog != null && historyDialog.Visible)
            {
                historyDialog.BringToForeground();
                return;
            }
            UsageHistoryForm dialog = EnsureHistoryWindow(Screen.FromControl(form));
            if (form.CurrentSource == UsageSource.Antigravity)
            {
                dialog.SetSource(UsageSource.Antigravity, form.SelectedAntigravityGroup);
                dialog.SetUsage(form.BuildAntigravityUsageSnapshot(), true);
            }
            else if (form.CurrentSource == UsageSource.ClaudeCode)
            {
                dialog.SetSource(UsageSource.ClaudeCode);
                dialog.SetUsage(form.BuildClaudeCodeUsageSnapshot(), true);
            }
            else if (form.CurrentSource == UsageSource.GeminiWeb)
            {
                dialog.SetSource(UsageSource.GeminiWeb);
                dialog.SetUsage(form.BuildGeminiWebUsageSnapshot(), true);
            }
            else
            {
                dialog.SetSource(UsageSource.Codex);
                dialog.SetUsage(lastSnapshot, true);
            }
            dialog.BringToForeground();
            form.Hide();
            await dialog.LoadHistoryAsync();
        }

        private void WarmMainWindowOnIdle(object sender, EventArgs e)
        {
            Application.Idle -= WarmMainWindowOnIdle;
            if (exiting) return;
            try
            {
                Screen screen = petForm != null && petForm.Visible
                    ? Screen.FromControl(petForm)
                    : form.Visible ? Screen.FromControl(form) : Screen.FromPoint(Cursor.Position);
                form.WarmForInstantOpen(screen);
            }
            catch { }
            if (!exiting && secondaryWarmTimer != null)
            {
                secondaryWarmStage = 0;
                secondaryWarmTimer.Interval = 1800;
                secondaryWarmTimer.Start();
            }
        }

        private async void OnSecondaryWarmTick(object sender, EventArgs e)
        {
            secondaryWarmTimer.Stop();
            if (exiting) return;
            bool mainVisible = form != null && !form.IsDisposed && form.Visible;
            if (secondaryWarmStage == 0)
            {
                bool userBusy = refreshing ||
                    Control.MouseButtons != MouseButtons.None ||
                    (menu != null && menu.Visible) ||
                    estimateDialog != null ||
                    (historyDialog != null && historyDialog.Visible) ||
                    (settingsDialog != null && !settingsDialog.IsDisposed && settingsDialog.Visible);
                if (userBusy)
                {
                    secondaryWarmTimer.Interval = 1500;
                    secondaryWarmTimer.Start();
                    return;
                }
                secondaryWarmStage = 1;
                Screen settingsScreen = mainVisible
                    ? Screen.FromControl(form)
                    : petForm != null && !petForm.IsDisposed && petForm.Visible
                        ? Screen.FromControl(petForm)
                        : Screen.FromPoint(Cursor.Position);
                try
                {
                    if (settingsDialog == null || settingsDialog.IsDisposed)
                        EnsureSettingsDialog(settingsScreen);
                }
                catch
                {
                    if (settingsDialog != null)
                    {
                        settingsDialog.Dispose();
                        settingsDialog = null;
                    }
                }
                if (!exiting)
                {
                    secondaryWarmTimer.Interval = 1600;
                    secondaryWarmTimer.Start();
                }
                return;
            }
            if (mainVisible || (secondaryWarmStage == 1 && refreshing))
            {
                // Wait for the first scan's daily summary instead of loading a second copy of the ledger.
                secondaryWarmTimer.Interval = 2500;
                secondaryWarmTimer.Start();
                return;
            }
            Screen screen = petForm != null && !petForm.IsDisposed && petForm.Visible
                ? Screen.FromControl(petForm)
                : Screen.FromPoint(Cursor.Position);
            if (secondaryWarmStage == 1)
            {
                secondaryWarmStage = 2;
                try
                {
                    if (historyDialog != null) return;
                    UsageHistoryForm dialog = EnsureHistoryWindow(screen);
                    dialog.SetUsage(lastSnapshot);
                    await dialog.LoadHistoryAsync();
                }
                catch
                {
                    if (historyDialog != null && !historyDialog.Visible)
                    {
                        historyDialog.Dispose();
                        historyDialog = null;
                    }
                }
            }
        }

        private UsageHistoryForm EnsureHistoryWindow(Screen screen)
        {
            if (historyDialog == null || historyDialog.IsDisposed)
            {
                historyDialog = new UsageHistoryForm(quotaHistory, currencyState);
                historyDialog.ReturnToDetailsRequested += delegate
                {
                    if (exiting) return;
                    returningFromHistory = true;
                    try
                    {
                        // Activate MainForm while this process still owns Windows foreground focus,
                        // then hide UsageHistoryForm so OS focus never falls to a background app.
                        ShowDetails(true);
                        if (historyDialog != null && !historyDialog.IsDisposed && historyDialog.Visible)
                            historyDialog.Hide();
                    }
                    finally { returningFromHistory = false; }
                };
                historyDialog.VisibleChanged += delegate(object sender, EventArgs args)
                {
                    UsageHistoryForm window = (UsageHistoryForm)sender;
                    if (!exiting && !returningFromHistory && !window.Visible && !window.IsDisposed && !window.Disposing)
                    {
                        if (form != null && !form.IsDisposed && form.IsHandleCreated)
                        {
                            form.BeginInvoke(new MethodInvoker(delegate
                            {
                                if (!exiting && !returningFromHistory && (historyDialog == null || !historyDialog.Visible))
                                    ShowDetails();
                            }));
                        }
                        else
                        {
                            ShowDetails();
                        }
                    }
                };
            }
            historyDialog.PrepareForDisplay(screen);
            return historyDialog;
        }

        private void ShowEstimateAudit()
        {
            if (exiting || estimateDialog != null || (historyDialog != null && historyDialog.Visible)) return;
            Screen screen = Screen.FromControl(form);
            EstimateAudit auditToShow = estimateAudit;
            LocalTokenUsageSnapshot local = lastSnapshot == null ? null : lastSnapshot.LocalTokenUsage;
            if (form.CurrentSource == UsageSource.Antigravity)
            {
                AdditionalUsageTotals agTotals = form.CurrentAntigravityTotals;
                local = agTotals == null ? null : agTotals.LocalUsage;
                auditToShow = (agTotals == null ? null : agTotals.EstimateAudit)
                    ?? AdditionalUsageReader.UpdateAntigravityEstimateAudit(local, currencyState);
            }
            else if (form.CurrentSource == UsageSource.ClaudeCode)
            {
                AdditionalUsageTotals ccTotals = form.CurrentClaudeCodeTotals;
                local = ccTotals == null ? null : ccTotals.LocalUsage;
                auditToShow = (ccTotals == null ? null : ccTotals.EstimateAudit)
                    ?? AdditionalUsageReader.UpdateClaudeCodeEstimateAudit(local, currencyState);
            }
            using (UsageBreakdownForm dialog = UsageBreakdownForm.ForEstimate(auditToShow, local))
            {
                dialog.PlaceOnScreen(screen);
                form.Hide();
                estimateDialog = dialog;
                try { dialog.ShowDialog(); }
                finally { estimateDialog = null; }
            }
            if (!exiting) ShowDetails();
        }

        private void ShowSettings()
        {
            // Run after the tray/pet menu has finished restoring its previous focus.
            if (menu.Visible) menu.Close();
            IntPtr unused = form.Handle;
            form.BeginInvoke(new MethodInvoker(delegate
            {
                if (!exiting) ShowSettingsDialog();
            }));
        }

        private void ShowSettingsDialog()
        {
            if (settingsDialog != null && !settingsDialog.IsDisposed && settingsDialog.Visible)
            {
                settingsDialog.BringToForeground();
                return;
            }

            Screen targetScreen = Screen.FromPoint(Cursor.Position);
            SettingsSelection selection = ReadSettingsSelection();
            bool created;
            SettingsForm dialog = EnsureSettingsDialog(targetScreen, selection, out created);
            if (!created)
            {
                dialog.SetSelection(selection);
            }
            dialog.ShowGeneralSettings();
            dialog.PlaceOnScreen(targetScreen, false);
            dialog.BringToForeground();
            dialog.ScheduleDiagnosticsPrefetch();
        }

        private SettingsForm EnsureSettingsDialog(Screen screen = null)
        {
            bool created;
            return EnsureSettingsDialog(screen, null, out created);
        }

        private SettingsForm EnsureSettingsDialog(
            Screen screen, SettingsSelection initialSelection, out bool created)
        {
            if (settingsDialog != null && !settingsDialog.IsDisposed)
            {
                created = false;
                settingsDialog.PrepareForDisplayOnScreen(screen);
                return settingsDialog;
            }

            created = true;
            settingsDialog = new SettingsForm(
                initialSelection ?? ReadSettingsSelection(), BuildDiagnosticsSnapshotAsync);
            settingsDialog.SettingsChanged += delegate
            {
                ApplySettingsChange(settingsDialog);
            };
            settingsDialog.ConnectionTestRequested += async delegate
            {
                SettingsForm dialog = settingsDialog;
                if (dialog == null || dialog.IsDisposed)
                {
                    return;
                }

                dialog.SetConnectionTestBusy(true);
                try
                {
                    await RefreshAsync();
                }
                finally
                {
                    if (!dialog.IsDisposed)
                    {
                        dialog.SetConnectionTestBusy(false);
                    }
                }
            };
            settingsDialog.PrepareForDisplayOnScreen(screen);
            return settingsDialog;
        }

        private SettingsSelection ReadSettingsSelection()
        {
            return new SettingsSelection
            {
                DisplayMode = displayPreference.GetDisplayMode(),
                PetAppearance = displayPreference.GetPetAppearance(),
                PetUsageDisplayMode =
                    displayPreference.GetPetUsageDisplayMode(),
                PetScalePercent = displayPreference.GetPetScalePercent(),
                PetAlwaysOnTop =
                    displayPreference.GetPetAlwaysOnTop(),
                StartupEnabled = startupManager.IsEnabled(),
                ThemeMode = displayPreference.GetThemeMode()
            };
        }

        private void ApplySettingsChange(SettingsForm dialog)
        {
            SettingsSelection previous = ReadSettingsSelection();
            SettingsSelection selected = dialog.Selection;
            bool modeChanged = selected.DisplayMode != previous.DisplayMode;
            bool appearanceChanged =
                selected.PetAppearance != previous.PetAppearance;
            bool usageModeChanged = selected.PetUsageDisplayMode !=
                previous.PetUsageDisplayMode;
            bool scaleChanged = selected.PetScalePercent !=
                previous.PetScalePercent;
            bool alwaysOnTopChanged = selected.PetAlwaysOnTop !=
                previous.PetAlwaysOnTop;
            bool startupChanged = selected.StartupEnabled !=
                previous.StartupEnabled;
            bool themeChanged = selected.ThemeMode != previous.ThemeMode;
            bool displayChanged = modeChanged || appearanceChanged ||
                usageModeChanged || scaleChanged || alwaysOnTopChanged || themeChanged;

            if (!displayChanged && !startupChanged)
            {
                dialog.SetApplyResult(true);
                return;
            }

            if (displayChanged)
            {
                displayPreference.SetDisplayMode(selected.DisplayMode);
                displayPreference.SetPetAppearance(selected.PetAppearance);
                displayPreference.SetPetUsageDisplayMode(
                    selected.PetUsageDisplayMode);
                displayPreference.SetPetScalePercent(
                    selected.PetScalePercent);
                displayPreference.SetPetAlwaysOnTop(
                    selected.PetAlwaysOnTop);
                displayPreference.SetThemeMode(selected.ThemeMode);
                if (!displayModeSettings.TrySave(displayPreference))
                {
                    RestoreDisplayPreference(previous);
                    dialog.SetSelection(previous);
                    dialog.SetApplyResult(false);
                    MessageBox.Show(
                        "无法自动保存设置，请检查本机数据目录的写入权限。",
                        "UsagePeek", MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }
            }

            try
            {
                if (startupChanged)
                {
                    startupManager.SetEnabled(selected.StartupEnabled);
                    if (startupManager.IsEnabled() !=
                        selected.StartupEnabled)
                    {
                        throw new InvalidOperationException(
                            "启动项状态未能更新。");
                    }
                }
            }
            catch (Exception ex)
            {
                if (displayChanged)
                {
                    RestoreDisplayPreference(previous);
                    displayModeSettings.Save(displayPreference);
                }
                try
                {
                    startupManager.SetEnabled(previous.StartupEnabled);
                }
                catch
                {
                }
                dialog.SetSelection(previous);
                dialog.SetApplyResult(false);
                MessageBox.Show("无法修改开机自启：" + ex.Message,
                    "UsagePeek", MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            if (themeChanged) UiTheme.SetMode(selected.ThemeMode);
            if (appearanceChanged)
            {
                SetPetAppearance(selected.PetAppearance);
            }
            if (usageModeChanged)
            {
                SetPetUsageDisplayMode(selected.PetUsageDisplayMode);
            }
            if (scaleChanged)
            {
                SetPetScalePercent(selected.PetScalePercent);
            }
            if (alwaysOnTopChanged)
            {
                ApplyPetAlwaysOnTop(selected.PetAlwaysOnTop);
            }
            if (modeChanged)
            {
                SetDisplayMode(selected.DisplayMode);
            }
            dialog.SetApplyResult(true);
        }

        private void RestoreDisplayPreference(SettingsSelection previous)
        {
            displayPreference.SetDisplayMode(previous.DisplayMode);
            displayPreference.SetPetAppearance(previous.PetAppearance);
            displayPreference.SetPetUsageDisplayMode(
                previous.PetUsageDisplayMode);
            displayPreference.SetPetScalePercent(previous.PetScalePercent);
            displayPreference.SetPetAlwaysOnTop(
                previous.PetAlwaysOnTop);
            displayPreference.SetThemeMode(previous.ThemeMode);
        }

        private void ApplyMenuTheme()
        {
            menu.BackColor = GlassMenuRenderer.SurfaceColor;
            menu.ForeColor = UiColors.Text;
            foreach (ToolStripItem item in menu.Items) item.ForeColor = UiColors.Text;
            menu.Invalidate();
        }

        private void HandleThemeChanged(object sender, ThemeChangedEventArgs args)
        {
            ApplyMenuTheme();
            UiTheme.TryApplyPopupChrome(menu);
        }

        private Task<DiagnosticsSnapshot> BuildDiagnosticsSnapshotAsync(CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            DiagnosticsSnapshot diagnostics = CaptureDiagnosticsSnapshot();
            return Task.Run(delegate
            {
                return CompleteDiagnosticsSnapshot(diagnostics, cancellation);
            }, cancellation);
        }

        // Capture WinForms state and the current usage snapshot on the UI thread.
        private DiagnosticsSnapshot CaptureDiagnosticsSnapshot()
        {
            DiagnosticsSnapshot diagnostics = new DiagnosticsSnapshot();
            diagnostics.GeneratedAtUtc = DateTime.UtcNow;
            Version version = Assembly.GetExecutingAssembly()
                .GetName().Version;
            diagnostics.AppVersion = string.Format("v{0}.{1}.{2}",
                version.Major, version.Minor, version.Build);
            diagnostics.OperatingSystem = Environment.OSVersion.VersionString;
            diagnostics.ProcessArchitecture = Environment.Is64BitProcess
                ? "64 位"
                : "32 位";
            diagnostics.ExecutablePath = Application.ExecutablePath;
            diagnostics.DisplayCount = Screen.AllScreens.Length;
            diagnostics.CurrentDpi = settingsDialog != null && settingsDialog.Visible
                ? settingsDialog.CurrentDpi : petForm.Visible
                ? petForm.CurrentDpi
                : form.Visible
                    ? form.CurrentDpi
                    : DpiNative.GetSystemDpi();
            diagnostics.DisplayMode = displayPreference.GetDisplayMode() ==
                UsageDisplayMode.Pet ? "桌宠模式" : "经典面板";
            PetAppearance appearance = displayPreference.GetPetAppearance();
            diagnostics.PetAppearance = appearance ==
                PetAppearance.Clawd ? "Clawd" :
                appearance ==
                PetAppearance.ClaudeGirl ? "Claude 娘" :
                appearance ==
                PetAppearance.MilkFrog ? "奶蛙" :
                appearance ==
                PetAppearance.ChatGptGirl ? "ChatGPT 娘" :
                appearance ==
                PetAppearance.PhoebeChibi ? "菲比啾比" : "鲸鱼娘趴趴";
            diagnostics.PetUsageMode =
                displayPreference.GetPetUsageDisplayMode() ==
                    PetUsageDisplayMode.Remaining
                    ? "显示剩余百分比"
                    : "显示已用百分比";
            diagnostics.PetScalePercent =
                displayPreference.GetPetScalePercent();
            diagnostics.PetAlwaysOnTop =
                displayPreference.GetPetAlwaysOnTop();
            diagnostics.UpdateConfigured = updateService.IsConfigured;
            diagnostics.LastRefreshAttemptUtc = lastRefreshAttemptUtc;
            diagnostics.LastRefreshSuccessUtc = lastRefreshSuccessUtc;
            diagnostics.LastRefreshError = lastRefreshErrorCode;

            UsageSnapshot snapshot = lastSnapshot;
            if (snapshot == null)
            {
                diagnostics.HasLocalUsage = false;
                diagnostics.UsageStatus = lastRefreshErrorCode == null
                    ? "尚未读取"
                    : "离线";
                diagnostics.PriceCoverage = "尚无本地统计";
                return diagnostics;
            }

            diagnostics.UsageStatus = snapshot.IsStale
                ? "缓存数据"
                : "实时数据";
            diagnostics.ProviderName = snapshot.ProviderName;
            diagnostics.SnapshotFetchedAtUtc = snapshot.FetchedAtUtc;
            if (snapshot.LocalTokenUsage != null)
            {
                diagnostics.LocalFilesScanned =
                    snapshot.LocalTokenUsage.FilesScanned;
                TokenPeriodSnapshot lifetime = snapshot.LocalTokenUsage.Lifetime;
                bool hasData = lifetime != null && lifetime.HasData && lifetime.TotalTokens > 0;
                diagnostics.HasLocalUsage = hasData;
                if (hasData)
                {
                    diagnostics.HasCompletePriceCoverage = lifetime.HasCompleteCostEstimate;
                    diagnostics.PriceCoveragePercent = lifetime.HasCompleteCostEstimate ? 100 :
                        Math.Max(0, Math.Min(100, (int)Math.Round(
                            lifetime.PricedTokens * 100d / lifetime.TotalTokens,
                            MidpointRounding.AwayFromZero)));
                    int unknown = 0;
                    if (snapshot.LocalTokenUsage.ModelUsage != null)
                        foreach (ModelTokenUsageSnapshot model in snapshot.LocalTokenUsage.ModelUsage)
                            if (model != null && model.HasPriceEstimate == false) unknown++;
                    diagnostics.UnpricedModelCount = unknown;
                }
            }
            else diagnostics.HasLocalUsage = false;
            diagnostics.PriceCoverage = DescribePriceCoverage(snapshot);
            return diagnostics;
        }

        private DiagnosticsSnapshot CompleteDiagnosticsSnapshot(
            DiagnosticsSnapshot diagnostics, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                diagnostics.ExecutableSha256 =
                    ExecutableIntegrity.ComputeSha256(diagnostics.ExecutablePath);
            }
            catch
            {
                diagnostics.ExecutableSha256 = null;
            }

            cancellation.ThrowIfCancellationRequested();
            diagnostics.StartupEnabled = startupManager.IsEnabled();
            try
            {
                List<CodexLaunchSpec> candidates = CodexExecutableLocator.FindAll();
                diagnostics.CodexCandidateCount = candidates.Count;
                if (candidates.Count > 0)
                {
                    diagnostics.CodexStatus = "已找到本地组件";
                    diagnostics.CodexSource = candidates[0].SourceName;
                    diagnostics.CodexPath = candidates[0].FilePath;
                }
                else
                {
                    diagnostics.CodexStatus = "未找到本地组件";
                }
            }
            catch
            {
                diagnostics.CodexStatus = "桌面组件检测失败";
            }
            cancellation.ThrowIfCancellationRequested();
            return diagnostics;
        }

        private static string DescribePriceCoverage(UsageSnapshot snapshot)
        {
            LocalTokenUsageSnapshot local = snapshot == null
                ? null
                : snapshot.LocalTokenUsage;
            TokenPeriodSnapshot lifetime = local == null
                ? null
                : local.Lifetime;
            if (lifetime == null || !lifetime.HasData ||
                lifetime.TotalTokens <= 0)
            {
                return "尚无本地统计";
            }
            if (lifetime.HasCompleteCostEstimate)
            {
                return "完整（已扫描模型均可计价）";
            }

            int unknownModels = 0;
            if (local.ModelUsage != null)
            {
                foreach (ModelTokenUsageSnapshot model in local.ModelUsage)
                {
                    if (model != null && model.HasPriceEstimate == false)
                    {
                        unknownModels++;
                    }
                }
            }
            string suffix = unknownModels > 0
                ? "，" + unknownModels + " 个模型暂无公开价格"
                : string.Empty;
            if (lifetime.PricedTokens <= 0)
            {
                return "暂不可计价" + suffix;
            }

            int percent = (int)Math.Round(
                lifetime.PricedTokens * 100d / lifetime.TotalTokens,
                MidpointRounding.AwayFromZero);
            return "部分可计价（覆盖 " + percent + "%）" + suffix;
        }

        private static string ClassifyRefreshError(string message)
        {
            string value = message ?? string.Empty;
            if (Contains(value, "未找到 Codex"))
            {
                return "UP-CX-001 未找到 Codex 本地组件";
            }
            if (Contains(value, "登录") || Contains(value, "401") ||
                Contains(value, "403") || Contains(value, "auth"))
            {
                return "UP-CX-004 Codex 登录状态不可用";
            }
            if (Contains(value, "超时") || Contains(value, "timeout"))
            {
                return "UP-CX-006 连接 Codex 超时";
            }
            if (Contains(value, "解析") || Contains(value, "JSON") ||
                Contains(value, "响应"))
            {
                return "UP-CX-007 Codex 返回的数据无法解析";
            }
            if (Contains(value, "启动") || Contains(value, "start"))
            {
                return "UP-CX-005 Codex 本地组件无法启动";
            }
            return "UP-CX-999 读取失败（详细信息已隐藏）";
        }

        private static bool Contains(string value, string fragment)
        {
            return value.IndexOf(fragment,
                StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void ReRegisterTrayIcon()
        {
            if (exiting)
            {
                return;
            }

            trayIcon.Visible = false;
            trayIcon.Visible = true;
        }

        private void SetDisplayMode(UsageDisplayMode mode)
        {
            displayPreference.SetDisplayMode(mode);
            displayModeSettings.Save(displayPreference);

            if (mode == UsageDisplayMode.Pet)
            {
                form.Hide();
                petForm.ShowAtPreferredLocation(
                    displayPreference.GetPetLocation());
            }
            else
            {
                petForm.Hide();
                form.ShowNearTray();
            }
        }

        private void SetPetAppearance(PetAppearance appearance)
        {
            displayPreference.SetPetAppearance(appearance);
            displayModeSettings.Save(displayPreference);
            petForm.SetAppearance(appearance);
        }

        private void SetPetUsageDisplayMode(PetUsageDisplayMode mode)
        {
            displayPreference.SetPetUsageDisplayMode(mode);
            displayModeSettings.Save(displayPreference);
            petForm.SetUsageDisplayMode(mode);
        }

        private void SetPetScalePercent(int percent)
        {
            displayPreference.SetPetScalePercent(percent);
            petForm.SetScalePercent(displayPreference.GetPetScalePercent());
            if (petForm.Visible)
            {
                displayPreference.SetPetLocation(petForm.Location);
            }
            displayModeSettings.Save(displayPreference);
        }

        private void TogglePetAlwaysOnTopFromMenu()
        {
            bool previous = displayPreference.GetPetAlwaysOnTop();
            bool enabled = !previous;
            displayPreference.SetPetAlwaysOnTop(enabled);
            if (!displayModeSettings.TrySave(displayPreference))
            {
                displayPreference.SetPetAlwaysOnTop(previous);
                petAlwaysOnTopMenuItem.Checked = previous;
                MessageBox.Show(
                    "无法保存桌宠置顶设置，请检查本机数据目录的写入权限。",
                    "UsagePeek", MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            ApplyPetAlwaysOnTop(enabled);
        }

        private void TogglePetAutoMoveFromMenu()
        {
            bool previous = displayPreference.GetPetAutoMoveEnabled();
            bool enabled = !previous;
            displayPreference.SetPetAutoMoveEnabled(enabled);
            if (!displayModeSettings.TrySave(displayPreference))
            {
                displayPreference.SetPetAutoMoveEnabled(previous);
                petAutoMoveMenuItem.Checked = previous;
                MessageBox.Show(
                    "无法保存桌宠自动移动设置，请检查本机数据目录的写入权限。",
                    "UsagePeek", MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            petForm.SetAutoMoveEnabled(enabled);
            petAutoMoveMenuItem.Checked = enabled;
        }

        private void ApplyPetAlwaysOnTop(bool enabled)
        {
            displayPreference.SetPetAlwaysOnTop(enabled);
            petForm.SetAlwaysOnTop(enabled);
            petAlwaysOnTopMenuItem.Checked = enabled;
            if (settingsDialog != null && !settingsDialog.IsDisposed)
            {
                settingsDialog.SetPetAlwaysOnTopState(enabled);
            }
        }

        private static void ShowAbout()
        {
            using (AboutForm dialog = new AboutForm())
            {
                dialog.PlaceNearCursor();
                dialog.ShowDialog();
            }
        }

        private static void AttachContextMenu(
            Control root,
            ContextMenuStrip contextMenu)
        {
            root.ContextMenuStrip = contextMenu;
            foreach (Control child in root.Controls)
            {
                AttachContextMenu(child, contextMenu);
            }
        }

        private void ExitApplication()
        {
            if (exiting)
            {
                return;
            }

            exiting = true;
            Application.Idle -= WarmMainWindowOnIdle;
            UiTheme.Changed -= HandleThemeChanged;
            refreshTimer.Stop();
            refreshTimer.Dispose();
            tpsTimer.Stop();
            NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
            SourceQuotaStatusLine.MarkAntigravityOffline();
            if (antigravityRequest != null) antigravityRequest.Cancel();
            initialRefreshTimer.Stop();
            initialRefreshTimer.Dispose();
            secondaryWarmTimer.Stop();
            secondaryWarmTimer.Dispose();
            activationTimer.Stop();
            activationTimer.Dispose();
            taskbarCreatedListener.Dispose();
            trayIcon.Visible = false;
            trayIcon.Dispose();
            icon.Dispose();
            if (historyDialog != null) historyDialog.Dispose();
            if (estimateDialog != null) estimateDialog.Close();
            if (settingsDialog != null)
            {
                settingsDialog.Dispose();
                settingsDialog = null;
            }
            petForm.Dispose();
            tpsTimer.Dispose();
            form.Dispose();
            menu.Dispose();
            ExitThread();
        }
    }
}
