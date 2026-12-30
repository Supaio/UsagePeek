using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using UsagePeek;

internal static class DpiLayoutQa
{
    private static int failures;

    [STAThread]
    private static int Main()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        VerifyMainForm();
        VerifyPlanAtPetOpen();
        VerifyActivityOverview();
        VerifyMarketChartPeriods();
        VerifyRealtimeTpsChart();
        VerifyMarketChartStyles();
        VerifyWeeklyOnlyMainForm();
        VerifyModelForm();
        VerifyUsageHistoryForm();
        VerifyAnnualReport();
        VerifyHistoryReopens();
        VerifyGeminiWebHistorySource();
        VerifyConversationRankingForm();
        VerifyUsageBreakdowns();
        VerifyUsageSourceSidebar();
        VerifyQuotaOverview();
        VerifyRememberedDashboardPage();
        VerifyGeminiWebMainPanel();
        VerifyClaudeCodeFirstClass();
        VerifyAboutForm();
        VerifySettingsForm();
        VerifyPetSizeDialog();
        VerifyPetForm();
        VerifySharedFonts();
        VerifyAccessibleButtons();
        VerifyThemeChanges();
        VerifyRoundedRepaint();
        VerifySpringMotion();
        VerifyGdiPathSafety();

        if (failures > 0)
        {
            Console.Error.WriteLine("DPI layout QA failed: " + failures);
            return 1;
        }

        Console.WriteLine("DPI layout QA passed.");
        return 0;
    }

    private static void VerifyPlanAtPetOpen()
    {
        Rectangle area = Screen.PrimaryScreen.WorkingArea;
        Rectangle anchor = new Rectangle(area.Right - 120, area.Bottom - 140, 96, 120);
        foreach (int dpi in new[] { 96, 120, 144, 192 })
        {
            using (MainForm form = new MainForm())
            {
                form.Opacity = 0d;
                form.SetInitialDashboardPage(DashboardPage.Codex);
                PillLabelControl pill = FindControl<PillLabelControl>(form);
                Label title = FindControl<Label>(form, "Codex");
                GlyphButtonControl history = FindControl<GlyphButtonControl>(form, "用量历史");
                GlyphButtonControl pin = FindControl<GlyphButtonControl>(form, "置顶");
                bool firstFrameValid = false;
                string expectedPlan = null;
                form.VisibleChanged += delegate
                {
                    if (!form.Visible) return;
                    firstFrameValid = expectedPlan == null ? !pill.Visible :
                        pill.Visible && pill.Text == expectedPlan &&
                        pill.Left >= title.Right && pill.Left >= history.Right &&
                        pill.Right <= FormBounds(pin).Left;
                };

                foreach (string plan in new[] { "Plus", "Pro", null, "Plus" })
                {
                    expectedPlan = plan;
                    firstFrameValid = false;
                    form.ApplyDpiForTesting(dpi);
                    form.ShowSnapshot(new UsageSnapshot { PlanType = plan, FetchedAtUtc = DateTime.UtcNow }, null);
                    if (plan != null)
                    {
                        AssertEqual(true, pill.Left >= title.Right && pill.Left >= history.Right &&
                            pill.Right <= FormBounds(pin).Left,
                            "the hidden panel positions " + plan + " within the header at " + dpi + " DPI");
                    }
                    form.ShowNearAnchor(anchor);
                    AssertEqual(true, firstFrameValid,
                        "pet opens the panel with correct first-frame membership after " + dpi + " DPI preparation: " + (plan ?? "none"));
                    form.Hide();
                }
            }
        }
    }

    private static void VerifyMainForm()
    {
        using (MainForm form = new MainForm())
        {
            AssertEqual(false, form.TopMost,
                "main form is not forced above other apps");

            // Windows can clamp a native window to the host display's bounds.
            form.ApplyDpiForTesting(144);
            AssertEqual(new Size(840, 1044), form.ClientSize,
                "main form requests the design size at 150 percent");
            form.ApplyDpiForTesting(192);
            AssertEqual(new Size(1120, 1392), form.ClientSize,
                "main form requests the design size at 200 percent");
            form.ApplyDpiForTesting(96);

            GlyphButtonControl pin = FindControl<GlyphButtonControl>(form, "置顶");
            pin.PerformClick();
            AssertEqual(true, form.TopMost && pin.Selected, "pin button toggles always-on-top mode");
            pin.PerformClick();
            AssertEqual(false, form.TopMost || pin.Selected, "clicking pin button again restores normal z-order");

            int settingsRequests = 0;
            form.SettingsRequested += delegate { settingsRequests++; };
            form.RequestSettingsForTesting();
            AssertEqual(1, settingsRequests,
                "main form exposes the centralized settings action");
            int historyRequests = 0;
            form.UsageHistoryRequested += delegate { historyRequests++; };
            GlyphButtonControl histBtn = FindControl<GlyphButtonControl>(form, "用量历史");
            AssertEqual("menu", histBtn.IconKind, "usage history button displays the crisp three-bar menu icon");
            AssertEqual(true, FindControl<Label>(form, "Codex") != null,
                "main form header title consistently displays current provider name Codex");
            histBtn.PerformClick();
            AssertEqual(1, historyRequests, "main form opens usage history without requiring a live snapshot");
            form.Opacity = 0d;
            form.Show();
            GlassQuotaHeroCard hero = FindControl<GlassQuotaHeroCard>(form);
            GlassAccountCard account = FindControl<GlassAccountCard>(form);
            GlassCostSparklineCard sparkline = FindControl<GlassCostSparklineCard>(form);
            GlassHeatmapControl heatmap = FindControl<GlassHeatmapControl>(form);
            UsageActivityControl activity = FindControl<UsageActivityControl>(form);
            AssertEqual(true, hero.Visible && account.Visible && sparkline.Visible && heatmap.Visible &&
                !sparkline.DetailsExpanded && FindControl<GlyphButtonControl>(form, "累计与估值") == null &&
                FindControl<GlyphButtonControl>(form, "用量走势") == null,
                "the main dashboard opens with a compact cost card and no redundant page tabs");
            FindControl<GlyphButtonControl>(form, "TPS").PerformClick();
            AssertEqual(true, form.IsLiveChartVisible && activity.Visible && !heatmap.Visible &&
                FindControl<GlyphButtonControl>(form, "TPS").Selected,
                "switching to TPS reveals live throughput even without the desktop pet");

            int refreshRequests = 0;
            int currencyRequests = 0;
            int estimateRequests = 0;
            form.RefreshRequested += delegate { refreshRequests++; };
            form.CurrencyToggleRequested += delegate { currencyRequests++; };
            form.EstimateAuditRequested += delegate { estimateRequests++; };
            int collapsedHeight = sparkline.Height;
            ClickCostHeader(sparkline, sparkline.DetailsButtonBoundsForTesting);
            AssertEqual(true, sparkline.DetailsExpanded && sparkline.Height > collapsedHeight &&
                form.IsLiveChartVisible && activity.Visible &&
                FormBounds(sparkline).Bottom <= FormBounds(activity.Parent).Top,
                "opening cost details gives the table room and leaves live TPS on-screen");
            ClickCostHeader(sparkline, sparkline.CurrencyButtonBoundsForTesting);
            ClickCostHeader(sparkline, sparkline.DetailsButtonBoundsForTesting);
            AssertEqual(true, !sparkline.DetailsExpanded && sparkline.Height == collapsedHeight &&
                activity.Visible && refreshRequests == 0 && estimateRequests == 0 && currencyRequests == 1,
                "the details and currency hit targets stay separate and do not start a refresh");
            FindControl<GlyphButtonControl>(form, "Token").PerformClick();
            AssertEqual(true, heatmap.Visible && !activity.Visible, "selecting Token restores the glowing activity heatmap");
            DateTime creditExpiry = DateTime.UtcNow.AddDays(2);
            form.ShowSnapshot(new UsageSnapshot
            {
                PlanType = "Plus",
                FetchedAtUtc = DateTime.UtcNow,
                RateLimitResetCreditsAvailable = 1,
                ResetCredits = new List<RateLimitResetCreditSnapshot>
                {
                    new RateLimitResetCreditSnapshot { ExpiresAtUtc = creditExpiry.AddDays(-3) },
                    new RateLimitResetCreditSnapshot { ExpiresAtUtc = creditExpiry }
                },
                LocalTokenUsage = new LocalTokenUsageSnapshot
                {
                    Today = new TokenPeriodSnapshot { TotalTokens = 1000000, EstimatedCostUsd = 8.45m, HasData = true, HasCompleteCostEstimate = true },
                    Yesterday = new TokenPeriodSnapshot { TotalTokens = 2000000, PricedTokens = 1000000, EstimatedCostUsd = 3.10m, HasData = true },
                    Last30Days = new TokenPeriodSnapshot { TotalTokens = 100000000, EstimatedCostUsd = 525.19m, HasData = true, HasCompleteCostEstimate = true },
                    Lifetime = new TokenPeriodSnapshot { TotalTokens = 500000000, EstimatedCostUsd = 1420.50m, HasData = true, HasCompleteCostEstimate = true }
                }
            }, null);
            AssertEqual(creditExpiry.ToLocalTime().ToString("MM/dd", CultureInfo.InvariantCulture),
                account.ExpiryDisplayTextForTesting, "the account card shows the nearest valid reset date first");
            account.ToggleExpiryDetailForTesting();
            AssertEqual(creditExpiry.ToLocalTime().ToString("yyyy年M月d日 HH:mm", CultureInfo.CurrentCulture),
                account.ExpiryDisplayTextForTesting, "opening the reset detail exposes the full local expiry timestamp");
            account.ToggleExpiryDetailForTesting();
            AssertEqual(true, sparkline.AccessibleDescription.Contains("累计总估算 USD 1,420.50") &&
                sparkline.AccessibleDescription.Contains("最近一天 USD 8.45"),
                "cost sparkline displays lifetime total on the left with unambiguous USD alphabetic code");
            form.SetCurrencyState(new CurrencyDisplayState { ShowCny = true, UsdToCnyRate = 7.00m, RateDateUtc = DateTime.UtcNow.Date });
            AssertEqual(true, sparkline.AccessibleDescription.Contains("累计总估算 CNY 9,943.50") &&
                sparkline.AccessibleDescription.Contains("最近一天 CNY 59.15"),
                "cost sparkline displays lifetime total with unambiguous CNY alphabetic code when switched");
            sparkline.ToggleDetailsForTesting();
            string cnyDetails = sparkline.DescribeDetailsForTesting();
            AssertEqual(true, cnyDetails.Contains("currency:CNY 7.00") && cnyDetails.Contains("today:1M|≈¥59.15") &&
                cnyDetails.Contains("yesterday:2M|≥¥21.70") && cnyDetails.Contains("last30:100M|≈¥3676.33"),
                "all three detail rows use ledger periods and preserve incomplete price coverage");
            sparkline.ToggleDetailsForTesting();
            form.SetCurrencyState(new CurrencyDisplayState { ShowCny = false });

            // Verify both bottom scrubbers (cost sparkline + heatmap) are interactively draggable
            MethodInfo sparkDown = typeof(GlassCostSparklineCard).GetMethod("OnMouseDown", BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo sparkMove = typeof(GlassCostSparklineCard).GetMethod("OnMouseMove", BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo sparkUp = typeof(GlassCostSparklineCard).GetMethod("OnMouseUp", BindingFlags.Instance | BindingFlags.NonPublic);
            int unexpectedClicks = 0;
            EventHandler countAudit = delegate { unexpectedClicks++; };
            EventHandler countCur = delegate { unexpectedClicks++; };
            sparkline.EstimateAuditRequested += countAudit;
            sparkline.CurrencyToggleRequested += countCur;
            sparkDown.Invoke(sparkline, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 310, sparkline.Height - 14, 0) });
            sparkMove.Invoke(sparkline, new object[] { new MouseEventArgs(MouseButtons.Left, 0, 200, sparkline.Height - 14, 0) });
            sparkUp.Invoke(sparkline, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 200, sparkline.Height - 14, 0) });
            AssertEqual(true, sparkline.EndOffsetDaysForTesting > 0 && unexpectedClicks == 0,
                "dragging cost sparkline scrubber scrolls historical days without triggering audit or currency toggle");
            sparkDown.Invoke(sparkline, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 360, sparkline.Height - 14, 0) });
            sparkUp.Invoke(sparkline, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 360, sparkline.Height - 14, 0) });
            AssertEqual(0, sparkline.EndOffsetDaysForTesting, "dragging cost sparkline scrubber to right returns to latest day");
            sparkline.EstimateAuditRequested -= countAudit;
            sparkline.CurrencyToggleRequested -= countCur;

            MethodInfo heatDown = typeof(GlassHeatmapControl).GetMethod("OnMouseDown", BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo heatMove = typeof(GlassHeatmapControl).GetMethod("OnMouseMove", BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo heatUp = typeof(GlassHeatmapControl).GetMethod("OnMouseUp", BindingFlags.Instance | BindingFlags.NonPublic);
            heatDown.Invoke(heatmap, new object[] { new MouseEventArgs(MouseButtons.Left, 1, heatmap.Width - 30, heatmap.Height - 8, 0) });
            heatMove.Invoke(heatmap, new object[] { new MouseEventArgs(MouseButtons.Left, 0, 40, heatmap.Height - 8, 0) });
            heatUp.Invoke(heatmap, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 40, heatmap.Height - 8, 0) });
            AssertEqual(true, heatmap.EndWeekOffsetForTesting > 0,
                "dragging heatmap bottom scrubber scrolls backward across earlier months");
            heatDown.Invoke(heatmap, new object[] { new MouseEventArgs(MouseButtons.Left, 1, heatmap.Width - 10, heatmap.Height - 8, 0) });
            heatUp.Invoke(heatmap, new object[] { new MouseEventArgs(MouseButtons.Left, 1, heatmap.Width - 10, heatmap.Height - 8, 0) });
            AssertEqual(0, heatmap.EndWeekOffsetForTesting, "dragging heatmap scrubber back to right returns to current week");

            form.Hide();
            form.ApplyDpiForTesting(144);
            form.FitToWorkingAreaForTesting(new Rectangle(0, 0, 1200, 804));
            AssertEqual(true, form.Height <= 788 && form.AutoScrollMinSize.Height == 1044,
                "the 150 percent panel keeps its content scrollable within a 788 pixel window");

            ClickCostHeader(sparkline, new RectangleF(18f, 24f, 100f, 40f));
            ClickCostHeader(sparkline, sparkline.DetailsButtonBoundsForTesting);
            AssertEqual(true, estimateRequests == 1 && sparkline.DetailsExpanded,
                "the cumulative estimate and scaled details button keep independent actions at 150 percent DPI");
            sparkline.SetDetailsExpanded(false);

            AssertEqual(new Rectangle(21, 141, 528, 270), FormBounds(hero),
                "the Tier 1 quota hero card scales cleanly to 150 percent");
            AssertEqual(new Rectangle(564, 141, 255, 270), FormBounds(account),
                "the Tier 1 account card sits beside the quota hero card at 150 percent");

            form.ApplyDpiForTesting(96);
            AssertEqual(new Size(560, 696), form.ClientSize,
                "main form returns exactly to 100 percent");
            AssertEqual(new Rectangle(14, 94, 352, 180), FormBounds(hero),
                "the quota hero card returns without rounding drift");
            AssertEqual(new Rectangle(376, 94, 170, 180), FormBounds(account),
                "the account card returns without rounding drift");
            AssertEqual(true, FormBounds(hero).Bottom < FormBounds(sparkline).Top &&
                FormBounds(sparkline).Bottom < FormBounds(activity.Parent).Top &&
                FormBounds(activity.Parent).Bottom < FormBounds(FindControl<GlyphButtonControl>(form, "↻  刷新")).Top,
                "all three Bento tiers stack cleanly above the footer without clipping");

            IntPtr unused = form.Handle;
            form.ApplyDpiForTesting(192);
            form.FitToWorkingAreaForTesting(new Rectangle(-1200, 0, 1200, 800));
            AssertEqual(true, form.Width <= 1184 && form.Height <= 784,
                "large popup fits within a small monitor working area (window " +
                form.Size + ", client " + form.ClientSize + ")");
            AssertEqual(true, form.AutoScrollMinSize.Height >= 1392,
                "content below a scaled popup remains available by scrolling");
            AssertEqual(true, FormBounds(hero).Top == FormBounds(account).Top &&
                FormBounds(hero).Right < FormBounds(account).Left &&
                FormBounds(sparkline).Bottom < FormBounds(activity.Parent).Top,
                "Tier 1 and Tier 2 cards sit cleanly above the activity glass card");
            FindControl<GlyphButtonControl>(form, "TPS").PerformClick();
            AssertEqual(true, FormBounds(FindControl<GlyphButtonControl>(form, "TPS")).Top >= FormBounds(activity.Parent).Top,
                "the chart toolbar sits inside the top of the chart card");
            AssertEqual(true, FormBounds(FindControl<GlyphButtonControl>(form, "折线")).Right <
                FormBounds(FindControl<GlyphButtonControl>(form, "Token")).Left,
                "the TPS style pills stay cleanly beside the interval switcher without overlapping");
            AssertEqual(true, FormBounds(FindControl<GlyphButtonControl>(form, "7d")).Right <=
                FormBounds(activity.Parent).Right, "the last interval button fits within the chart card");
            AssertEqual(false, form.HorizontalScroll.Visible, "compact view fits without sideways scrolling");
            form.Show();
            Rectangle smallArea = new Rectangle(0, 0, 1200, 800);
            form.FitToWorkingAreaForTesting(smallArea);
            int collapsedExtent = form.AutoScrollMinSize.Height;
            sparkline.SetDetailsExpanded(true);
            form.FitToWorkingAreaForTesting(smallArea);
            AssertEqual(true, form.AutoScrollMinSize.Height > collapsedExtent &&
                FormBounds(sparkline).Bottom < FormBounds(activity.Parent).Top,
                "expanded cost details at 200 percent extend the scrollable area without covering the chart");
            GlyphButtonControl footerRefresh = FindControl<GlyphButtonControl>(form, "↻  刷新");
            form.ScrollControlIntoView(footerRefresh);
            Rectangle visibleRefresh = FormBounds(footerRefresh);
            AssertEqual(true, visibleRefresh.Top >= 0 && visibleRefresh.Bottom <= form.ClientSize.Height,
                "the footer stays reachable by scrolling when expanded details exceed the monitor height");
            form.AutoScrollPosition = Point.Empty;
            sparkline.SetDetailsExpanded(false);
            form.FitToWorkingAreaForTesting(new Rectangle(0, 0, 750, 700));
            AssertEqual(true, form.AutoScrollMinSize.Width >= 1120 && form.Width <= 734,
                "very narrow screens still allow reaching the full content");
            form.ApplyDpiForTesting(96);
            form.FitToWorkingAreaForTesting(new Rectangle(0, 0, 1920, 1080));
            AssertEqual(Size.Empty, form.AutoScrollMinSize,
                "normal DPI clears the temporary scroll extent");
        }
    }

    private static void VerifyActivityOverview()
    {
        using (UsageActivityControl chart = new UsageActivityControl())
        {
            DateTime today = DateTime.Today;
            DateTime yesterday = today.AddDays(-1);
            LocalUsageDay day = new LocalUsageDay();
            day.Add("preview-model", LocalUsageCategory.Conversation, 23);
            UsageSnapshot snapshot = new UsageSnapshot
            {
                AccountTokenUsage = new AccountTokenUsageSnapshot
                {
                    DailyTokens = new Dictionary<string, long> { { today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 0L } }
                },
                LocalTokenUsage = new LocalTokenUsageSnapshot
                {
                    DailyHistory = new Dictionary<DateTime, LocalUsageDay> { { yesterday, day } }
                }
            };
            chart.SetSnapshot(snapshot);
            AssertEqual(true, chart.AccessibleName.Contains("官方账号") && chart.AccessibleDescription.Contains("0 Token") &&
                !chart.AccessibleDescription.Contains("23 Token"), "overview preserves a recorded official zero without combining local totals");
            snapshot.AccountTokenUsage.DailyTokens.Clear();
            chart.SetSnapshot(snapshot);
            AssertEqual(true, chart.AccessibleName.Contains("本机记录") && chart.AccessibleDescription.Contains("23 Token") &&
                chart.AccessibleDescription.Contains("暂无记录"), "overview falls back to local daily data and distinguishes missing days");
            chart.SetLocalDays(new Dictionary<DateTime, long> { { today, 1700 } });
            AssertEqual(true, chart.AccessibleName.Contains("本机记录") && chart.AccessibleDescription.Contains(
                1700L.ToString("N0", CultureInfo.CurrentCulture) + " Token"), "provider trend charts use local totals and expose exact day values");
            MethodInfo chooseDay = typeof(UsageActivityControl).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic);
            chooseDay.Invoke(chart, new object[] { new KeyEventArgs(Keys.End) });
            AssertEqual(true, chart.AccessibilityObject.Value.StartsWith(today.ToString("MM/dd", CultureInfo.CurrentCulture)),
                "the last plotted day is reachable by keyboard and exposes its date");
            chooseDay.Invoke(chart, new object[] { new KeyEventArgs(Keys.Left) });
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("暂无记录"),
                "the missing day shows a distinct label when inspected");
            chooseDay.Invoke(chart, new object[] { new KeyEventArgs(Keys.Home) });
            AssertEqual(1700L.ToString("N0", CultureInfo.CurrentCulture) + " Token", chart.AccessibilityObject.Value,
                "Home restores the period total");
        }
    }

    private static void ClickCostHeader(GlassCostSparklineCard card, RectangleF bounds)
    {
        DpiAwareForm form = (DpiAwareForm)card.FindForm();
        float dpi = form.DpiScaleFactor;
        MouseEventArgs click = new MouseEventArgs(MouseButtons.Left, 1,
            Scale((int)(bounds.Left + bounds.Width / 2f), dpi),
            Scale((int)(bounds.Top + bounds.Height / 2f), dpi), 0);
        BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(GlassCostSparklineCard).GetMethod("OnMouseDown", flags).Invoke(card, new object[] { click });
        typeof(GlassCostSparklineCard).GetMethod("OnMouseUp", flags).Invoke(card, new object[] { click });
    }

    private static Rectangle FormBounds(Control control)
    {
        Rectangle bounds = control.Bounds;
        for (Control parent = control.Parent; parent != null && !(parent is Form); parent = parent.Parent)
            bounds.Offset(parent.Location);
        return bounds;
    }

    private static void VerifyMarketChartPeriods()
    {
        using (MainForm form = new MainForm())
        {
            DateTime now = DateTime.UtcNow;
            form.SetQuotaChartHistory(new List<QuotaHistorySample>
            {
                new QuotaHistorySample { AtUtc = now.AddDays(-3), WeeklyUsedPercent = 19 },
                new QuotaHistorySample { AtUtc = now.AddHours(-6), SessionUsedPercent = 84, WeeklyUsedPercent = 39 },
                new QuotaHistorySample { AtUtc = now.AddHours(-1), SessionUsedPercent = 55, WeeklyUsedPercent = 47 },
                new QuotaHistorySample { AtUtc = now.AddMinutes(-5), SessionUsedPercent = 63, WeeklyUsedPercent = 49 },
                new QuotaHistorySample { AtUtc = now.AddMinutes(1), SessionUsedPercent = 90, WeeklyUsedPercent = 90 }
            }, now);
            UsageActivityControl chart = FindControl<UsageActivityControl>(form);
            GlyphButtonControl shortRange = FindControl<GlyphButtonControl>(form, "5h");
            GlyphButtonControl longRange = FindControl<GlyphButtonControl>(form, "7d");
            GlyphButtonControl tokens = FindControl<GlyphButtonControl>(form, "Token");
            MethodInfo key = typeof(UsageActivityControl).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo hover = typeof(UsageActivityControl).GetMethod("OnMouseMove", BindingFlags.Instance | BindingFlags.NonPublic);

            shortRange.PerformClick();
            AssertEqual(true, shortRange.Selected && !tokens.Selected, "selecting 5h switches the main timeline");
            AssertEqual(true, chart.AccessibleDescription.Contains("近 5 小时"), "short chart uses its own time axis");
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.End) });
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("37%"), "the last real sample wins over a future sample");
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.Left) });
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("45%"), "arrow keys inspect historical quota values");
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.Left) });
            AssertEqual("剩余 37%", chart.AccessibilityObject.Value, "the five-hour view excludes timestamps outside its range");
            hover.Invoke(chart, new object[] { new MouseEventArgs(MouseButtons.None, 0, chart.Width / 2, 145, 0) });
            AssertEqual("此处暂无采样", chart.AccessibilityObject.Value, "crosshair over an unobserved interval reports missing data");

            longRange.PerformClick();
            AssertEqual(true, longRange.Selected && chart.AccessibleDescription.Contains("近 7 天"),
                "the weekly view uses its own time axis");
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.Right) });
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("81%"), "the weekly view includes older samples");

            shortRange.PerformClick();
            form.ShowSnapshot(new UsageSnapshot
            {
                PlanType = "Pro",
                Secondary = new UsageWindowSnapshot { WindowDurationMinutes = 10080, UsedPercent = 50 },
                FetchedAtUtc = now
            }, null);
            AssertEqual(true, longRange.Selected && chart.Period == UsageChartPeriod.WeeklyQuota,
                "Pro switches an active five-hour chart to weekly");
            AssertEqual("剩余 50%", chart.AccessibilityObject.Value, "the chart headline uses the current snapshot when available");
        }
    }

    private static void VerifyRealtimeTpsChart()
    {
        using (UsageActivityControl chart = new UsageActivityControl())
        {
            chart.SetPeriod(UsageChartPeriod.LiveTps);
            DateTime at = DateTime.UtcNow;
            AssertEqual("等待测速", chart.AccessibilityObject.Value, "live chart starts without fabricated samples");
            AssertEqual(true, chart.AccessibleDescription.Contains("近 30 秒") &&
                chart.AccessibleDescription.Contains("近 5 秒输出均速"),
                "the rolling chart exposes the thirty-second window and 5-second rolling speed scope");
            chart.AddLiveTps(at, 0);
            chart.AddLiveTps(at.AddSeconds(1), 18);
            chart.AddLiveTps(at.AddSeconds(2), 42);
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("42 TPS"), "a faster sample moves the latest quote up");
            chart.AddLiveTps(at.AddSeconds(3), 7);
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("7 TPS"), "a slower sample moves the latest quote down");
            chart.AddLiveTps(at.AddSeconds(4), 0);
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("0 TPS"), "idle speed returns to zero");
            chart.AddLiveTps(at.AddSeconds(5), null);
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("暂无采样"), "unreadable data is distinct from idle");
            MethodInfo key = typeof(UsageActivityControl).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic);
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.End) });
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.Left) });
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("0 TPS"), "historical zero remains inspectable");
            chart.AddLiveTps(at.AddSeconds(34), 21);
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.End) });
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.Left) });
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.Left) });
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("0 TPS"), "the sample exactly 30 seconds old remains in the chart");
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.Left) });
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("21 TPS"), "samples older than 30 seconds are removed from the chart");
        }
    }

    private static void VerifyMarketChartStyles()
    {
        using (MainForm form = new MainForm())
        {
            form.Opacity = 0d;
            form.Show();
            FindControl<GlyphButtonControl>(form, "TPS").PerformClick();
            UsageActivityControl chart = FindControl<UsageActivityControl>(form);
            GlyphButtonControl candles = FindControl<GlyphButtonControl>(form, "K 线");
            GlyphButtonControl bars = FindControl<GlyphButtonControl>(form, "柱形");
            GlyphButtonControl line = FindControl<GlyphButtonControl>(form, "折线");
            AssertEqual(true, candles.Selected && candles.Visible && bars.Visible && line.Visible,
                "the live chart opens in candle mode with all three styles available");
            AssertEqual(true, FindControl<GlyphButtonControl>(form, "TPS").AccessibleDescription.Contains("近 30 秒") &&
                candles.AccessibleDescription.Contains("每秒一根 K 线") &&
                bars.AccessibleDescription.Contains("每秒一根柱形"),
                "Codex chart hints match the 30-second 1-second-candle specification");

            MethodInfo key = typeof(UsageActivityControl).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic);
            DateTime now = DateTime.UtcNow;
            DateTime start = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
            // Acceptance sequence: 0 -> 18 -> 42 -> 7 -> 0
            form.SetLiveTps(start, 0);
            form.SetLiveTps(start.AddSeconds(1), 18);
            form.SetLiveTps(start.AddSeconds(2), 42);
            form.SetLiveTps(start.AddSeconds(3), 7);
            form.SetLiveTps(start.AddSeconds(4), 0);
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("开 7  高 7  低 0  收 0"),
                "final candle in 0->18->42->7->0 opens at previous second close (7) and closes at 0");
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.End) });
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.Left) });
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("开 42  高 42  低 7  收 7"),
                "falling candle in 0->18->42->7->0 captures 42->7 drop");
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.Left) });
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("开 18  高 42  低 18  收 42"),
                "rising candle in 0->18->42->7->0 captures 18->42 climb");
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.Left) });
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("开 0  高 18  低 0  收 18"),
                "first rising candle opens at previous zero close and climbs to 18");
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.Left) });
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("开 0  高 0  低 0  收 0"),
                "initial zero candle records open=0 and close=0");
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.Home) });

            using (Bitmap frame = new Bitmap(chart.Width, chart.Height))
            {
                chart.DrawToBitmap(frame, chart.ClientRectangle);
                RectangleF plot = (RectangleF)typeof(UsageActivityControl).GetMethod("PlotBounds",
                    BindingFlags.Instance | BindingFlags.NonPublic).Invoke(chart, null);
                int xRise1 = (int)Math.Round((plot.Right - plot.Width * 3 / 30) * form.DpiScaleFactor);
                int yRise1 = (int)Math.Round((plot.Bottom - plot.Height * 9 / 60) * form.DpiScaleFactor);
                int xRise2 = (int)Math.Round((plot.Right - plot.Width * 2 / 30) * form.DpiScaleFactor);
                int yRise2 = (int)Math.Round((plot.Bottom - plot.Height * 30 / 60) * form.DpiScaleFactor);
                int xFall1 = (int)Math.Round((plot.Right - plot.Width * 1 / 30) * form.DpiScaleFactor);
                int yFall1 = (int)Math.Round((plot.Bottom - plot.Height * 24 / 60) * form.DpiScaleFactor);
                int xZero = (int)Math.Round((plot.Right - plot.Width * 4 / 30) * form.DpiScaleFactor);
                int yZero = (int)Math.Round(plot.Bottom * form.DpiScaleFactor);
                AssertEqual(UiColors.Success.ToArgb(), frame.GetPixel(xRise1, yRise1).ToArgb(),
                    "0->18 candle renders a green rising body");
                AssertEqual(UiColors.Success.ToArgb(), frame.GetPixel(xRise2, yRise2).ToArgb(),
                    "18->42 candle renders a green rising body");
                AssertEqual(UiColors.Danger.ToArgb(), frame.GetPixel(xFall1, yFall1).ToArgb(),
                    "42->7 candle renders a red falling body");
                AssertEqual(UiColors.Muted.ToArgb(), frame.GetPixel(xZero, yZero).ToArgb(),
                    "0->0 candle renders a muted dash on the zero axis");
            }

            // Intra-second multiple samples compute high/low across open and all in-second readings.
            form.SetLiveTps(start.AddSeconds(5), 25);
            form.SetLiveTps(start.AddSeconds(5).AddMilliseconds(300), 40);
            form.SetLiveTps(start.AddSeconds(5).AddMilliseconds(700), 12);
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("开 0  高 40  低 0  收 12"),
                "intra-second samples compute high and low across open and observed samples");

            bars.PerformClick();
            AssertEqual(true, bars.Selected && !candles.Selected && chart.AccessibilityObject.Value.Contains("25.7 TPS"),
                "bars display each 1-second reading (or average of intra-second readings)");
            form.SetLiveTps(start.AddSeconds(6), 0);
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("0 TPS"),
                "a zero-speed second stays present on the bar chart");
            form.SetLiveTps(start.AddSeconds(7), null);
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("暂无采样"), "a missing second leaves a gap");
            form.SetLiveTps(start.AddSeconds(8), 30);
            candles.PerformClick();
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("开 30  高 30  低 30  收 30"),
                "a candle after a missing second does not inherit the earlier non-adjacent close");
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.End) });
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.Left) });
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("开 12  高 12  低 0  收 0"),
                "keyboard inspection skips the missing second and reaches the prior zero second");

            // Points older than 30 seconds age out of the view.
            form.SetLiveTps(start.AddSeconds(37), 20);
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.End) });
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.Left) });
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("开 30  高 30  低 30  收 30"),
                "seconds within the 30-second window stay inspectable");
            key.Invoke(chart, new object[] { new KeyEventArgs(Keys.Left) });
            AssertEqual(true, chart.AccessibilityObject.Value.Contains("开 20  高 20  低 20  收 20"),
                "seconds older than 30 seconds are evicted from candle history");

            line.PerformClick();
            AssertEqual(true, line.Selected && chart.AccessibilityObject.Value.Contains("20 TPS"),
                "the same live data is available in the per-second line");
            FindControl<GlyphButtonControl>(form, "Token").PerformClick();
            AssertEqual(false, line.Visible || bars.Visible || candles.Visible,
                "daily token chart hides TPS-only controls");
            FindControl<GlyphButtonControl>(form, "TPS").PerformClick();
            AssertEqual(true, line.Visible && line.Selected, "returning to TPS restores the last chart style");
        }
    }

    private static void VerifyRememberedDashboardPage()
    {
        Rectangle area = Screen.PrimaryScreen.WorkingArea;
        Rectangle anchor = new Rectangle(area.Right - 120, area.Bottom - 140, 96, 120);
        using (MainForm form = new MainForm())
        {
            form.Opacity = 0d;
            form.SetInitialDashboardPage(DashboardPage.Overview);
            var changes = new List<DashboardPage>();
            DashboardPage? firstPage = null;
            form.DashboardPageChanged += delegate { changes.Add(form.CurrentDashboardPage); };
            form.VisibleChanged += delegate
            {
                if (form.Visible && !firstPage.HasValue) firstPage = form.CurrentDashboardPage;
            };
            form.ShowNearAnchor(anchor);
            AssertEqual<DashboardPage?>(DashboardPage.Overview, firstPage,
                "the first visible pane opens on overview from the pet");
            AssertEqual(0, changes.Count, "the first overview does not rewrite the saved page");

            form.SetAntigravityPreviewForTesting(null, null);
            form.ShowSource(UsageSource.Antigravity);
            AdditionalUsagePanel additional = FindControl<AdditionalUsagePanel>(form);
            additional.SelectAntigravityQuotaGroup(AntigravityQuotaGroup.ClaudeGpt);
            AssertEqual(true, changes.SequenceEqual(new[]
                { DashboardPage.AntigravityGemini, DashboardPage.AntigravityClaudeGpt }),
                "navigation reports the last provider and subsequently selected Antigravity group");
            form.Hide();
            form.ShowNearTray();
            AssertEqual(DashboardPage.AntigravityClaudeGpt, form.CurrentDashboardPage,
                "hiding the panel and then opening from the tray keeps the current group");
            AssertEqual(2, changes.Count, "reopening the remembered page does not generate duplicate saves");
        }

        using (MainForm form = new MainForm())
        {
            form.Opacity = 0d;
            form.SetAntigravityPreviewForTesting(null, null);
            form.SetInitialDashboardPage(DashboardPage.AntigravityClaudeGpt);
            int changes = 0;
            form.DashboardPageChanged += delegate { changes++; };
            form.ShowNearTray();
            AssertEqual(DashboardPage.AntigravityClaudeGpt, form.CurrentDashboardPage,
                "a new window restores the previous Antigravity group from its saved preference");
            AssertEqual(0, changes, "restoring a saved provider does not change the preference");
        }

        using (MainForm form = new MainForm())
        {
            form.Opacity = 0d;
            form.SetInitialDashboardPage(DashboardPage.AntigravityClaudeGpt);
            form.ShowSource(UsageSource.Codex);
            form.ShowNearTray();
            AssertEqual(DashboardPage.Codex, form.CurrentDashboardPage,
                "an explicit provider selected before the first show overrides the remembered page");
        }
    }

    private static void VerifyQuotaOverview()
    {
        DateTime now = DateTime.UtcNow;
        var codex = new UsageSnapshot
        {
            PlanType = "Pro",
            FetchedAtUtc = now,
            Secondary = new UsageWindowSnapshot { WindowDurationMinutes = 10080, UsedPercent = 32, ResetsAtUtc = now.AddDays(4) }
        };
        var gemini = new UsageSnapshot
        {
            IsStale = true,
            FetchedAtUtc = now.AddMinutes(-5),
            Primary = new UsageWindowSnapshot { WindowDurationMinutes = 300, UsedPercent = 30, ResetsAtUtc = now.AddMinutes(1) }
        };
        var antigravity = new SourceQuotaSnapshot
        {
            ObservedAtUtc = now,
            Windows = new List<SourceQuotaWindow>
            {
                new SourceQuotaWindow { Name = AntigravityQuotaBuckets.GeminiFiveHours, RemainingPercent = 0.3m, ResetsAtUtc = now.AddHours(1) },
                new SourceQuotaWindow { Name = AntigravityQuotaBuckets.ClaudeGptWeekly, RemainingPercent = 0m, ResetsAtUtc = now.AddDays(3) }
            }
        };
        var claude = new SourceQuotaSnapshot
        {
            ObservedAtUtc = now,
            Windows = new List<SourceQuotaWindow>
            {
                new SourceQuotaWindow { Name = SourceQuotaSnapshot.ClaudeCodeWeeklyName, RemainingPercent = 50m }
            }
        };
        QuotaOverviewSnapshot overview = QuotaOverview.Build(codex, gemini, antigravity, claude);
        using (MainForm form = new MainForm())
        {
            form.Opacity = 0d;
            form.Show();
            form.SetAntigravityPreviewForTesting(antigravity, null);
            UsageSourceButton overviewButton = FindControl<UsageSourceButton>(form, "总览");
            overviewButton.PerformClick();
            form.SetOverviewSnapshotForTesting(overview);
            GlassQuotaOverviewControl view = form.OverviewControlForTesting;
            AssertEqual(true, form.IsOverviewSelected && view.Visible && view.EntryCount == 5,
                "the overview button opens the real five-row overview in the main window");
            AssertEqual(true, view.FormatEntrySummaryForTesting(1).Contains("待同步") &&
                view.FormatEntrySummaryForTesting(2).Contains("<1%") &&
                view.FormatEntrySummaryForTesting(3).Contains("0%") &&
                view.NextResetSummaryForTesting.Contains("AGY · Gemini"),
                "overview renders stale, fractional, and exhausted quotas with the correct next reset");
            foreach (int dpi in new[] { 96, 120, 144, 192 })
            {
                form.ApplyDpiForTesting(dpi);
                Rectangle content = view.RectangleToScreen(view.ClientRectangle);
                AccessibleObject lastRow = view.AccessibilityObject.GetChild(4);
                AssertEqual(true, lastRow != null && !lastRow.Bounds.IsEmpty && content.Contains(lastRow.Bounds),
                    "the last of five overview rows fits within the view at DPI " + dpi);
            }
            form.ActivateOverviewEntryForTesting(3);
            AssertEqual(true, !form.IsOverviewSelected && form.CurrentSource == UsageSource.Antigravity &&
                form.SelectedAntigravityGroup == AntigravityQuotaGroup.ClaudeGpt,
                "the Claude/GPT row opens the corresponding Antigravity group");
            overviewButton.PerformClick();
            form.SetOverviewSnapshotForTesting(overview);
            form.ActivateOverviewEntryForTesting(2);
            AssertEqual(true, !form.IsOverviewSelected && form.CurrentSource == UsageSource.Antigravity &&
                form.SelectedAntigravityGroup == AntigravityQuotaGroup.Gemini,
                "returning to overview and opening Gemini selects the other Antigravity group");
        }
    }

    private static void VerifyUsageSourceSidebar()
    {
        using (MainForm form = new MainForm())
        {
            UsageSourceButton overview = FindControl<UsageSourceButton>(form, "总览");
            UsageSourceButton codex = FindControl<UsageSourceButton>(form, "Codex");
            UsageSourceButton geminiWeb = FindControl<UsageSourceButton>(form, "Gemini Web");
            UsageSourceButton antigravity = FindControl<UsageSourceButton>(form, "Antigravity");
            UsageSourceButton claude = FindControl<UsageSourceButton>(form, "Claude Code");
            UsageSourceButton ustc = FindControl<UsageSourceButton>(form, "中科大 DeepSeek");
            GlyphButtonControl historyButton = FindControl<GlyphButtonControl>(form, "用量历史");
            AssertEqual(true, codex.Selected, "the initial page selects Codex");
            AssertEqual(true, overview.Left < codex.Left && codex.Left < geminiWeb.Left && geminiWeb.Left < antigravity.Left &&
                antigravity.Left < claude.Left && claude.Left < ustc.Left,
                "Overview leads Codex, Gemini Web, Antigravity, Claude Code and USTC without changing provider order");
            foreach (int dpi in new[] { 96, 120, 144, 192 })
            {
                form.ApplyDpiForTesting(dpi);
                float scale = dpi / 96f;
                AssertEqual(new Size(Scale(96, scale), Scale(34, scale)), ustc.Size,
                    "sidebar glass capsule hit targets scale at DPI " + dpi);
                AssertEqual(true, codex.Parent.Top > historyButton.Bottom && ustc.Right <= codex.Parent.ClientSize.Width,
                    "the six-tab dock stays below the utility row and inside the panel at DPI " + dpi);
            }

            form.ApplyDpiForTesting(96);
            form.Opacity = 0d;
            form.Show();
            GlassQuotaHeroCard codexCard = FindControl<GlassQuotaHeroCard>(form);
            AdditionalUsagePanel panel = FindControl<AdditionalUsagePanel>(form);
            antigravity.PerformClick();
            AssertEqual(true, antigravity.Selected && panel.Visible && !codexCard.Visible &&
                FindControl<Label>(form, "Antigravity").Visible, "Antigravity switches in place before Codex has loaded");
            DateTime previewNow = DateTime.UtcNow.AddSeconds(-4);
            var cachedPro = new SourceQuotaSnapshot
            {
                ObservedAtUtc = previewNow,
                PlanType = "Pro",
                PlanObservedAtUtc = previewNow,
                Windows = new List<SourceQuotaWindow>
                {
                    new SourceQuotaWindow { Name = AntigravityQuotaBuckets.GeminiFiveHours, RemainingPercent = 80m, ResetsAtUtc = previewNow.AddHours(1) },
                    new SourceQuotaWindow { Name = AntigravityQuotaBuckets.GeminiWeekly, RemainingPercent = 50m, ResetsAtUtc = previewNow.AddDays(2) },
                    new SourceQuotaWindow { Name = AntigravityQuotaBuckets.ClaudeGptFiveHours, RemainingPercent = null, ResetsAtUtc = null },
                    new SourceQuotaWindow { Name = AntigravityQuotaBuckets.ClaudeGptWeekly, RemainingPercent = 20m, ResetsAtUtc = previewNow.AddSeconds(-5) }
                }
            };
            form.SetAntigravityPreviewForTesting(cachedPro, null);
            PillLabelControl planBadge = FindControl<PillLabelControl>(form);
            AssertEqual(true, planBadge.Visible && planBadge.Text == "会员待验证" &&
                !form.ActiveAccountCardForTesting.AccessibleDescription.Contains("Pro") &&
                form.BuildAntigravityUsageSnapshot().PlanType == null && cachedPro.PlanType == "Pro",
                "Antigravity never calls a cached Pro plan current in the header, account or details");
            var livePro = ConfirmAntigravityPlan(cachedPro);
            form.SetAntigravityPreviewForTesting(livePro, null);
            AssertEqual(true, planBadge.Text == "Pro" && form.ActiveAccountCardForTesting.AccessibleDescription.Contains("Pro"),
                "Antigravity displays Pro after the desktop actually confirms the plan");
            SourceQuotaStatusLine.MarkAntigravityOffline();
            form.MarkGoogleQuotaOffline();
            AssertEqual(true, planBadge.Text == "会员待验证" &&
                !form.ActiveAccountCardForTesting.AccessibleDescription.Contains("Pro") && livePro.PlanType == "Pro",
                "Antigravity withdraws a previously verified Pro badge offline without erasing the cache");
            var weeklyFree = ConfirmAntigravityPlan(SourceQuotaStatusLine.ParseAntigravityDesktop(
                "{\"userStatus\":{\"userTier\":{\"id\":\"free-tier\"},\"planStatus\":{\"planInfo\":{\"planName\":\"Pro\"}}}}",
                "{\"response\":{\"groups\":[{\"buckets\":[{\"bucketId\":\"gemini-weekly\",\"remainingFraction\":0.9146}]}]}}",
                previewNow.AddMilliseconds(500)));
            form.SetAntigravityPreviewForTesting(weeklyFree, null);
            var weeklyBanner = AllControls(panel).OfType<StatusBannerControl>().Single(b => b.Visible);
            AssertEqual(true, planBadge.Text == "Free" && form.ActiveAccountCardForTesting.AccessibleDescription.Contains("Free") &&
                form.BuildAntigravityUsageSnapshot().PlanType == "Free" &&
                weeklyBanner.AccessibleName.Contains("本次仅返回 Gemini 每周额度") &&
                !weeklyBanner.AccessibleName.Contains("登录"),
                "Antigravity confirms Free in the header, account and details with a live weekly-only response");
            var cliQuota = SourceQuotaStatusLine.ParseAntigravityCli(
                "{\"status\":\"SUCCESS\",\"num_turns\":0,\"command\":{\"data\":{\"groups\":[{\"buckets\":[" +
                "{\"id\":\"gemini-weekly\",\"remaining_fraction\":0.6874}]}]}}}", previewNow.AddMilliseconds(750));
            weeklyFree.Windows[0].ResetsAtUtc = previewNow.AddDays(4);
            cliQuota.Windows[0].ResetsAtUtc = weeklyFree.Windows[0].ResetsAtUtc;
            cliQuota.ModelAccess = AntigravityModelAccess.Basic;
            cliQuota = ConfirmAntigravityPlan(cliQuota);
            cliQuota.LastAttributedQuota = weeklyFree;
            form.SetAntigravityPreviewForTesting(cliQuota, null);
            AssertEqual(true, weeklyBanner.AccessibleName.Contains("后台已同步") &&
                weeklyBanner.AccessibleName.Contains("上次核实 Free") && planBadge.Text == "Free · 推断" &&
                form.ActiveAccountCardForTesting.AccessibleDescription.Contains("Free · 推断") &&
                form.BuildAntigravityUsageSnapshot().PlanType == null &&
                form.BuildAntigravityUsageSnapshot().Secondary.RemainingPercentExact == 68.74m,
                "Background AGY quota and the last verified desktop tier remain separate");
            SourceQuotaStatusLine.MarkAntigravityOffline();
            form.MarkGoogleQuotaOffline();
            AssertEqual(true, planBadge.Text == "会员待验证" &&
                !form.ActiveAccountCardForTesting.AccessibleDescription.Contains("推断"),
                "Background AGY estimates disappear from the header and account on disconnect");
            form.SetAntigravityPreviewForTesting(new SourceQuotaSnapshot
            {
                QuotaRevision = livePro.QuotaRevision,
                ObservedAtUtc = previewNow.AddSeconds(1),
                PlanType = null,
                PlanObservedAtUtc = null,
                Windows = new List<SourceQuotaWindow>
                {
                    new SourceQuotaWindow { Name = AntigravityQuotaBuckets.GeminiFiveHours, RemainingPercent = 80m, ResetsAtUtc = previewNow.AddHours(1) },
                    new SourceQuotaWindow { Name = AntigravityQuotaBuckets.GeminiWeekly, RemainingPercent = 50m, ResetsAtUtc = previewNow.AddDays(2) },
                    new SourceQuotaWindow { Name = AntigravityQuotaBuckets.ClaudeGptFiveHours, RemainingPercent = null, ResetsAtUtc = null },
                    new SourceQuotaWindow { Name = AntigravityQuotaBuckets.ClaudeGptWeekly, RemainingPercent = 20m, ResetsAtUtc = previewNow.AddSeconds(-5) }
                }
            }, null);
            AssertEqual(true, planBadge.Visible && planBadge.Text == "会员待验证",
                "Antigravity shows an unverified plan when the tier is missing");
            GlassAntigravityHeroCard agHero = AllControls(panel).OfType<GlassAntigravityHeroCard>().Single();
            GlassAccountCard agAccount = AllControls(panel).OfType<GlassAccountCard>().First(c => c.Visible);
            GlassCostSparklineCard agSpark = AllControls(panel).OfType<GlassCostSparklineCard>().First(c => c.Visible);
            GlassHeatmapControl agHeatmap = AllControls(panel).OfType<GlassHeatmapControl>().First(c => c.Visible);
            AssertEqual(true, agHero.Visible && agAccount.Visible && agSpark.Visible && agHeatmap.Visible &&
                agHero.Right < agAccount.Left && agHero.Bottom < agSpark.Top,
                "Antigravity renders unified 3-tier Liquid Glass Bento with Token heatmap as default");
            FindControl<GlyphButtonControl>(panel, "TPS").PerformClick();
            AssertEqual(true, form.IsAntigravityLiveChartVisible && FindControl<GlyphButtonControl>(panel, "TPS").Selected &&
                FindControl<GlyphButtonControl>(panel, "TPS").AccessibleDescription.Contains("实时输出速度") &&
                FindControl<GlyphButtonControl>(panel, "TPS").AccessibleDescription.Contains("近 30 秒") &&
                FindControl<GlyphButtonControl>(panel, "K 线").AccessibleDescription.Contains("每秒一根 K 线") &&
                FindControl<GlyphButtonControl>(panel, "柱形").AccessibleDescription.Contains("每秒一根柱形") &&
                AllControls(panel).OfType<Label>().Any(l => l.Visible && l.Text == "实时输出速度 · TPS") &&
                !AllControls(panel).OfType<Label>().Any(l => l.Text.Contains("本机输出估算")),
                "Antigravity TPS tab opens live 30-second TPS chart with real-time speed labels");
            AssertEqual(true, agHero.AccessibleDescription.Contains("Gemini") &&
                agHero.AccessibleDescription.Contains("80%") && agHero.AccessibleDescription.Contains("50%"),
                "Antigravity hero card binds Gemini 5h and weekly remaining percentages");
            AssertEqual(true, agHero.AccessibleDescription.Contains("—") && agHero.AccessibleDescription.Contains("已到点 · 待同步"),
                "Antigravity hero card shows em-dash for missing values and waits for next sync when countdown hits zero");
            StatusBannerControl agBanner = AllControls(panel).OfType<StatusBannerControl>().FirstOrDefault(b => b.Visible);
            AssertEqual(true, agBanner != null && agBanner.AccessibleName.Contains("待同步") &&
                agBanner.AccessibleName.Contains("Antigravity 桌面版或官方 CLI"),
                "Antigravity displays bottom sync guidance banner when a window is expired");
            GlyphButtonControl agStatusBtn = FindControl<GlyphButtonControl>(panel, "系统状态 ↗");
            GlyphButtonControl agUsageBtn = FindControl<GlyphButtonControl>(panel, "官方用量 ↗");
            GlyphButtonControl agModelBtn = FindControl<GlyphButtonControl>(panel, "模型占比");
            GlyphButtonControl agRefreshBtn = AllControls(panel).OfType<GlyphButtonControl>()
                .First(b => b.VisualStyle == GlyphButtonStyle.CircleIcon && b.IconKind == "refresh");
            AssertEqual(true, agStatusBtn.Visible && agUsageBtn.Visible && agModelBtn.Visible && agRefreshBtn.Visible &&
                agStatusBtn.Right < agUsageBtn.Left && agUsageBtn.Right < agModelBtn.Left && agModelBtn.Right < agRefreshBtn.Left,
                "Antigravity footer places status, official usage, model breakdown on the left and circular refresh icon on the right");
            int unifiedRefreshClicks = 0;
            EventHandler countRefresh = delegate { unifiedRefreshClicks++; };
            form.RefreshRequested += countRefresh;
            agRefreshBtn.PerformClick();
            form.RefreshRequested -= countRefresh;
            AssertEqual(1, unifiedRefreshClicks,
                "clicking circular refresh on Antigravity raises unified MainForm.RefreshRequested for all models");
            AssertEqual("https://statusgator.com/services/google-antigravity", AdditionalUsagePanel.AntigravityStatusUrl,
                "Antigravity status button targets StatusGator Antigravity page");
            AssertEqual("https://one.google.com/ai/activity", AdditionalUsagePanel.AntigravityOfficialUsageUrl,
                "Antigravity official usage button targets Google One AI credit activity page");
            AssertEqual(true, panel.GetFooterToolTipForTesting(agStatusBtn).Contains("第三方故障监测"),
                "Antigravity status tooltip notes third-party outage monitoring");
            AssertEqual(true, panel.GetFooterToolTipForTesting(agUsageBtn).Contains("5 小时和 7 天订阅额度可在 Antigravity 桌面版的『设置 → 模型』查看"),
                "Antigravity official usage tooltip explains where to check 5h and 7d quotas in Desktop");
            string expectedAgFetched = DisplayFormatting.FormatFetched(previewNow.AddSeconds(1));
            AssertEqual(true, AllControls(panel).OfType<Label>().Any(l => l.Visible && l.Text == expectedAgFetched),
                "Antigravity footer timestamp uses FormatFetched without date or source suffix");
            ClickCostHeader(agSpark, agSpark.DetailsButtonBoundsForTesting);
            AssertEqual(true, agHero.Visible && agSpark.DetailsExpanded,
                "Antigravity cost details open below the main quota overview");
            agSpark.SetAntigravityContext(new AntigravityCreditsSnapshot { RemainingCredits = 0m, ObservedAtUtc = previewNow }, false, previewNow);
            AssertEqual(true, agSpark.DescribeDetailsForTesting().Contains("agyCredits:0 Credits"),
                "Antigravity displays zero Credits explicitly as 0 Credits");
            agSpark.SetAntigravityContext(null, false, previewNow);
            AssertEqual(true, agSpark.DescribeDetailsForTesting().Contains("agyCredits:请打开并登录桌面版后刷新"),
                "Antigravity guides users to open and sign in to Desktop when Credits are unavailable");
            form.Hide();
            DateTime verifiedAt = previewNow.AddSeconds(2);
            form.SetAntigravityPreviewForTesting(ConfirmAntigravityPlan(new SourceQuotaSnapshot
            {
                PlanType = "Free",
                PlanObservedAtUtc = verifiedAt,
                ObservedAtUtc = verifiedAt,
                Windows = new List<SourceQuotaWindow>
                {
                    new SourceQuotaWindow { Name = AntigravityQuotaBuckets.GeminiFiveHours, RemainingPercent = 35m },
                    new SourceQuotaWindow { Name = AntigravityQuotaBuckets.GeminiWeekly, RemainingPercent = 50m },
                    new SourceQuotaWindow { Name = AntigravityQuotaBuckets.ClaudeGptFiveHours, Disabled = true },
                    new SourceQuotaWindow { Name = AntigravityQuotaBuckets.ClaudeGptWeekly, RemainingPercent = 80m }
                }
            }), null);
            form.Show();
            AssertEqual(true, planBadge.Text == "Free" && !agBanner.Visible &&
                agHero.AccessibleDescription.Contains("不可用"),
                "Antigravity clears the pending banner on the first visible frame and announces a disabled window");
            AssertEqual(false, AllControls(panel).OfType<RoundedButton>().Any(b => b.Text == "复制连接设置" && b.Visible),
                "Antigravity removes the legacy copy-setup button");
            ClickCostHeader(agSpark, agSpark.DetailsButtonBoundsForTesting);
            AssertEqual(true, agHero.Visible && !agSpark.DetailsExpanded, "Antigravity collapses cost details in place");
            form.FitToWorkingAreaForTesting(new Rectangle(0, 0, 1920, 1080));
            AssertEqual(false, form.VerticalScroll.Visible, "wide mode has no empty provider scroll extent");
            AssertEqual(true, (antigravity.AccessibilityObject.State & AccessibleStates.Selected) != 0,
                "the active source is marked selected for assistive technology");

            claude.PerformClick();
            AssertEqual(true, claude.Selected && !antigravity.Selected && FindControl<Label>(form, "Claude Code").Visible &&
                AllControls(panel).OfType<GlassCostSparklineCard>().Any(c => c.Visible && !c.DetailsExpanded),
                "Claude Code replaces Antigravity with a separate compact cost card");
            AssertEqual(true, AllControls(panel).OfType<RoundedButton>().Any(b => b.Text == "复制连接设置" && b.Visible),
                "Claude Code retains its copy-setup button");
            AssertEqual(false, agStatusBtn.Visible || agUsageBtn.Visible,
                "Claude Code hides Antigravity status and official usage footer buttons");
            ustc.PerformClick();
            AssertEqual(true, ustc.Selected && FindControl<Label>(panel, "待接入").Visible &&
                planBadge.Visible && planBadge.Text == "待接入" &&
                !AllControls(panel).OfType<RoundedButton>().Any(b => b.Text == "复制连接设置" && b.Visible),
                "the USTC tab shows its connection state and header status pill without quota figures");
            codex.PerformClick();
            AssertEqual(true, codex.Selected && codexCard.Visible && !panel.Visible,
                "selecting Codex restores the usage details in the same window");
            DateTime codexFetchedAt = DateTime.UtcNow.AddSeconds(-9);
            form.ShowSnapshot(new UsageSnapshot
            {
                PlanType = "Plus",
                FetchedAtUtc = codexFetchedAt,
                Primary = new UsageWindowSnapshot { Key = "primary", Label = "5 小时窗口", UsedPercent = 20, WindowDurationMinutes = 300, ResetsAtUtc = DateTime.UtcNow.AddHours(3) }
            }, null);
            AssertEqual(true, planBadge.Visible && planBadge.Text == "Plus",
                "Codex shows its membership status pill beside the title");
            AssertEqual(true, codexCard.AccessibleDescription.Contains(":") && codexCard.AccessibleDescription.Contains("后重置"),
                "Codex formats reset countdown as hh:mm:ss后重置");
            string expectedCodexFetched = DisplayFormatting.FormatFetched(codexFetchedAt);
            AssertEqual(true, AllControls(form).OfType<Label>().Any(l => l.Visible && l.Text == expectedCodexFetched),
                "Codex footer timestamp uses FormatFetched without middle dot or source suffix");
            form.ShowSnapshot(new UsageSnapshot
            {
                PlanType = "Plus",
                FetchedAtUtc = default(DateTime),
                Primary = new UsageWindowSnapshot { Key = "primary", Label = "5 小时窗口", UsedPercent = 20, WindowDurationMinutes = 300 }
            }, null);
            AssertEqual(true, AllControls(form).OfType<Label>().Any(l => l.Visible && l.Text.Contains("等待连接")),
                "Codex shows connection hint when FetchedAtUtc is missing");

            // Stress rapid source switches and hide/reopen cycles during live async refresh without CTS disposal crash.
            for (int cycle = 0; cycle < 4; cycle++)
            {
                antigravity.PerformClick();
                Application.DoEvents();
                claude.PerformClick();
                Application.DoEvents();
                form.Hide();
                Application.DoEvents();
                form.Show();
                antigravity.PerformClick();
                Application.DoEvents();
                ustc.PerformClick();
                codex.PerformClick();
            }
            antigravity.PerformClick();
            Application.DoEvents();
            AssertEqual(true, antigravity.Selected && panel.Visible &&
                AllControls(panel).OfType<GlyphButtonControl>().Any(b => b.VisualStyle == GlyphButtonStyle.CircleIcon && b.IconKind == "refresh"),
                "rapid source switching and hide/reopen keeps Antigravity stable and refreshable");

            codex.PerformClick();
            form.ShowError("未找到 Codex 桌面版组件");
            AssertEqual(true, FindControl<GlyphButtonControl>(form, "连接帮助").Visible,
                "Codex connection error shows the updated Connection Help button");
            form.Hide();
            using (UsageHistoryForm agHistory = new UsageHistoryForm(null))
            {
                agHistory.Opacity = 0d;
                agHistory.Show();
                agHistory.SetSource(UsageSource.Antigravity, AntigravityQuotaGroup.Gemini);
                AssertEqual(true, FindControl<RoundedButton>(agHistory, "未知") != null &&
                    FindControl<GlyphButtonControl>(agHistory, "Gemini").Visible &&
                    !FindControl<GlyphButtonControl>(agHistory, "官方按功能 ↗").Visible,
                    "Antigravity usage history exposes group switches, unknown category label, and hides Codex official breakdown link");
                agHistory.Hide();
            }
        }
    }

    private static void VerifyClaudeCodeFirstClass()
    {
        using (MainForm form = new MainForm())
        {
            form.ApplyDpiForTesting(96);
            form.Opacity = 0d;
            form.Show();

            UsageSourceButton claudeButton = FindControl<UsageSourceButton>(form, "Claude Code");
            AdditionalUsagePanel panel = FindControl<AdditionalUsagePanel>(form);
            PillLabelControl planBadge = FindControl<PillLabelControl>(form);

            claudeButton.PerformClick();
            DateTime nowUtc = DateTime.UtcNow;
            DateTime today = DateTime.Today;

            // --- Scenario 1: Complete records (5h + 7d quotas, spend limit, local usage, models, optional account fields) ---
            SourceQuotaSnapshot fullQuota = new SourceQuotaSnapshot
            {
                ObservedAtUtc = nowUtc.AddSeconds(-15),
                PlanType = "Max",
                Windows = new List<SourceQuotaWindow>
                {
                    new SourceQuotaWindow
                    {
                        Name = SourceQuotaSnapshot.ClaudeCodeFiveHoursName,
                        RemainingPercent = 62m,
                        ResetsAtUtc = nowUtc.AddHours(2).AddMinutes(15)
                    },
                    new SourceQuotaWindow
                    {
                        Name = SourceQuotaSnapshot.ClaudeCodeWeeklyName,
                        RemainingPercent = 41m,
                        ResetsAtUtc = nowUtc.AddDays(4).AddHours(6)
                    }
                },
                ClaudeSpendLimit = new ClaudeCodeSpendLimit
                {
                    UsedPercent = 37m,
                    UsedUsd = 18.50m,
                    LimitUsd = 50.00m,
                    ResetsAtUtc = nowUtc.AddDays(2).AddHours(3)
                }
            };

            Dictionary<DateTime, LocalUsageDay> dailyHistory = new Dictionary<DateTime, LocalUsageDay>();
            LocalUsageDay todayDay = new LocalUsageDay();
            LocalConversationUsage mainConv = todayDay.Add("claude-opus-4-6", LocalUsageCategory.Conversation, 9200000,
                "cc-session-main", "重构 Claude Code 前端面板", nowUtc.AddHours(-2), 14.80m);
            todayDay.Add("claude-sonnet-4-6", LocalUsageCategory.Subagent, 3600000,
                "cc-session-main", "重构 Claude Code 前端面板", nowUtc.AddHours(-1), 4.20m);
            mainConv.AddSubagent("agent-research-01", "Explore Subagent", 3600000);
            mainConv.AddTokenBreakdown(9600000, 5200000, 3200000, 12800000);
            todayDay.Add("claude-sonnet-4-6", LocalUsageCategory.Conversation, 2400000,
                "cc-session-fix", "修复测试脚本", nowUtc.AddMinutes(-40), 2.10m);
            dailyHistory[today] = todayDay;
            LocalUsageDay yesterdayDay = new LocalUsageDay();
            yesterdayDay.Add("claude-sonnet-4-6", LocalUsageCategory.Conversation, 7400000,
                "cc-session-yest", "接口联调", nowUtc.AddDays(-1), 6.40m);
            dailyHistory[today.AddDays(-1)] = yesterdayDay;

            AdditionalUsageTotals fullTotals = new AdditionalUsageTotals();
            fullTotals.SetLocalUsage(new LocalTokenUsageSnapshot
            {
                FirstSeenAtUtc = nowUtc.AddMonths(-2),
                Today = new TokenPeriodSnapshot { TotalTokens = 15200000, PricedTokens = 15200000, EstimatedCostUsd = 21.10m, HasData = true, HasCompleteCostEstimate = true },
                Yesterday = new TokenPeriodSnapshot { TotalTokens = 7400000, PricedTokens = 7400000, EstimatedCostUsd = 6.40m, HasData = true, HasCompleteCostEstimate = true },
                Last30Days = new TokenPeriodSnapshot { TotalTokens = 148000000, PricedTokens = 148000000, EstimatedCostUsd = 168.40m, HasData = true, HasCompleteCostEstimate = true },
                Lifetime = new TokenPeriodSnapshot { TotalTokens = 312000000, PricedTokens = 312000000, EstimatedCostUsd = 342.85m, HasData = true, HasCompleteCostEstimate = true },
                DailyHistory = dailyHistory,
                ModelUsage = new List<ModelTokenUsageSnapshot>
                {
                    new ModelTokenUsageSnapshot { Model = "claude-opus-4-6", TotalTokens = 198000000, Percentage = 63.5d, HasPriceEstimate = true },
                    new ModelTokenUsageSnapshot { Model = "claude-sonnet-4-6", TotalTokens = 114000000, Percentage = 36.5d, HasPriceEstimate = true }
                }
            }, today);

            UsageSnapshot accountExtras = new UsageSnapshot
            {
                PlanType = "Max",
                HasCredits = true,
                CreditBalance = 25.00m,
                RateLimitResetCreditsAvailable = 1,
                ResetCredits = new List<RateLimitResetCreditSnapshot>
                {
                    new RateLimitResetCreditSnapshot { ExpiresAtUtc = nowUtc.AddDays(12) }
                }
            };

            List<QuotaHistorySample> fullHistory = new List<QuotaHistorySample>
            {
                new QuotaHistorySample { AtUtc = nowUtc.AddHours(-3), SessionUsedPercent = 18, WeeklyUsedPercent = 52 },
                new QuotaHistorySample { AtUtc = nowUtc.AddHours(-1), SessionUsedPercent = 31, WeeklyUsedPercent = 56 },
                new QuotaHistorySample { AtUtc = nowUtc.AddMinutes(-5), SessionUsedPercent = 38, WeeklyUsedPercent = 59 }
            };

            form.SetClaudeCodePreviewForTesting(fullQuota, fullTotals, fullHistory, nowUtc, accountExtras);

            GlassQuotaHeroCard ccHero = AllControls(panel).OfType<GlassQuotaHeroCard>().Single(c => c.Visible);
            GlassAccountCard ccAccount = AllControls(panel).OfType<GlassAccountCard>().Single(c => c.Visible);
            GlassCostSparklineCard ccSpark = AllControls(panel).OfType<GlassCostSparklineCard>().Single(c => c.Visible);
            GlassHeatmapControl ccHeatmap = AllControls(panel).OfType<GlassHeatmapControl>().Single(c => c.Visible);
            UsageActivityControl ccChart = AllControls(ccHeatmap.Parent).OfType<UsageActivityControl>().Single();
            GlyphButtonControl modelBtn = AllControls(panel).OfType<GlyphButtonControl>().First(b => b.Visible && b.Text == "模型占比");
            RoundedButton copyBtn = AllControls(panel).OfType<RoundedButton>().First(b => b.Text == "复制连接设置");

            AssertEqual(true, ccHero.Visible && ccAccount.Visible && ccSpark.Visible && ccHeatmap.Visible &&
                ccHero.Right < ccAccount.Left && ccHero.Bottom < ccSpark.Top,
                "Claude Code renders unified 3-tier Liquid Glass Bento with Token heatmap as default");
            AssertEqual(true, ccHero.AccessibleDescription.Contains("5 小时剩余 62%") && ccHero.AccessibleDescription.Contains("每周剩余 41%"),
                "Claude Code hero card displays 5h and 7d remaining percentages from GetClaudeCodeQuota");
            AssertEqual(true, planBadge.Visible && planBadge.Text == "Max",
                "Claude Code displays the plan pill when PlanType is present");
            AssertEqual(true, ccAccount.AccessibleDescription.Contains("支出余量 USD 31.50") && ccAccount.AccessibleDescription.Contains("本月已用 37%"),
                "Claude Code account card displays ClaudeSpendLimit separately in USD");
            AssertEqual(true, ccSpark.AccessibleDescription.Contains("累计总估算 USD 342.85"),
                "Claude Code cost sparkline displays lifetime total in USD");
            AssertEqual(true, modelBtn.Visible && modelBtn.Enabled && copyBtn.Visible && copyBtn.Enabled,
                "Claude Code keeps model breakdown and copy-setup buttons accessible");
            string expectedCcFetched = DisplayFormatting.FormatFetched(fullQuota.ObservedAtUtc);
            AssertEqual(true, AllControls(panel).OfType<Label>().Any(l => l.Visible && l.Text == expectedCcFetched),
                "Claude Code footer timestamp uses FormatFetched without date or source suffix");

            // Currency switch USD -> CNY updates account spend limit, cost sparkline, and ledger valuation
            form.SetCurrencyState(new CurrencyDisplayState { ShowCny = true, UsdToCnyRate = 7.00m, RateDateUtc = nowUtc.Date });
            AssertEqual(true, ccAccount.AccessibleDescription.Contains("支出余量 CNY 220.50") &&
                ccSpark.AccessibleDescription.Contains("累计总估算 CNY 2,399.95"),
                "Claude Code gateway spend limit and lifetime cost respect CNY currency conversion");
            ClickCostHeader(ccSpark, ccSpark.DetailsButtonBoundsForTesting);
            string fullDetailsCny = ccSpark.DescribeDetailsForTesting();
            AssertEqual(true, fullDetailsCny.Contains("≈¥2399.95") && fullDetailsCny.Contains("API 等价估值") &&
                fullDetailsCny.Contains("spend:") && fullDetailsCny.Contains("plan:Max") &&
                fullDetailsCny.Contains("credits:≈¥175.00") && fullDetailsCny.Contains("reset:1 张可用") &&
                ccSpark.DetailsExpanded && ccHero.Visible,
                "Claude Code cost details keep valuation, gateway spend, plan, credits, and reset cards accessible");
            form.SetCurrencyState(new CurrencyDisplayState { ShowCny = false });

            // DPI scaling check for Claude Code at 96 / 144 / 192
            foreach (int dpi in new[] { 96, 144, 192 })
            {
                form.ApplyDpiForTesting(dpi);
                float scale = dpi / 96f;
                AssertEqual(Scale(114, scale), copyBtn.Width, "Claude Code copy-setup button scales at DPI " + dpi);
            }
            form.ApplyDpiForTesting(96);

            // ModelUsageForm subtitle for Claude Code
            using (ModelUsageForm ccModels = new ModelUsageForm(form.BuildClaudeCodeUsageSnapshot()))
            {
                AssertEqual(true, AllControls(ccModels).OfType<Label>().Any(l => l.Text == "Claude Code 本机累计 · 按 Token 分组"),
                    "ModelUsageForm uses Claude Code subtitle");
            }

            // UsageHistoryForm for Claude Code: 5h + 7d quota charts, 对话 & 子智能体, model share, conversation ranking with subagent rollup
            using (UsageHistoryForm ccHistory = new UsageHistoryForm(null))
            {
                ccHistory.Opacity = 0d;
                ccHistory.Show();
                ccHistory.SetSource(UsageSource.ClaudeCode);
                ccHistory.SetUsage(form.BuildClaudeCodeUsageSnapshot(), true);
                ccHistory.SetHistory(dailyHistory, fullHistory);
                Control sessionChart = AllControls(ccHistory).First(c => c.Name == "SessionQuotaHistoryChart");
                Control weeklyChart = AllControls(ccHistory).First(c => c.Name == "WeeklyQuotaHistoryChart");
                AssertEqual(true, sessionChart.Parent.Visible && weeklyChart.Parent.Visible,
                    "Claude Code history shows both 5h and 7d quota charts separately");
                AssertEqual(true, !FindControl<GlyphButtonControl>(ccHistory, "官方按功能 ↗").Visible &&
                    !FindControl<GlyphButtonControl>(ccHistory, "Gemini").Visible,
                    "Claude Code history hides Codex official breakdown and Antigravity group tabs");
                LinkLabel topRank = AllControls(ccHistory).OfType<LinkLabel>().First(l => l.Text.Contains("重构 Claude Code 前端面板"));
                LocalConversationUsage rankedConv = topRank.Tag as LocalConversationUsage;
                AssertEqual(true, rankedConv != null && rankedConv.TotalTokens == 12800000 && rankedConv.Subagents.Count == 1,
                    "Claude Code history rolls subagent usage into its owning conversation");
                FindControl<RoundedButton>(ccHistory, "子智能体").PerformClick();
                AssertEqual(true, AllControls(ccHistory).OfType<Label>().Any(l => l.Text.Contains("子智能体（再点取消）")),
                    "Claude Code history supports filtering by subagent category");
                using (UsageBreakdownForm convDialog = UsageBreakdownForm.ForConversation(topRank.AccessibleName, "今日", rankedConv, new CurrencyDisplayState()))
                {
                    AssertEqual(true, AllControls(convDialog).OfType<Label>().Any(l => l.Text.Contains("Explore Subagent")),
                        "Conversation breakdown displays Claude Code subagent rolled into the parent conversation");
                }
                ccHistory.Hide();
            }

            // Re-show MainForm after modal/sibling history window took focus and deactivated the popup.
            form.Show();

            // --- Scenario 2: Single quota window missing (5h only, and 7d only) ---
            ccSpark.SetDetailsExpanded(false);
            SourceQuotaSnapshot fiveHourOnly = new SourceQuotaSnapshot
            {
                ObservedAtUtc = nowUtc,
                Windows = new List<SourceQuotaWindow>
                {
                    new SourceQuotaWindow
                    {
                        Name = SourceQuotaSnapshot.ClaudeCodeFiveHoursName,
                        RemainingPercent = 72m,
                        ResetsAtUtc = nowUtc.AddHours(3)
                    }
                }
            };
            form.SetClaudeCodePreviewForTesting(fiveHourOnly, fullTotals);
            AssertEqual(true, ccHero.Visible &&
                ccHero.AccessibleDescription.Contains("5 小时剩余 72%") && !ccHero.AccessibleDescription.Contains("每周剩余"),
                "Claude Code handles missing 7d window independently while keeping 5h active");

            SourceQuotaSnapshot weeklyOnly = new SourceQuotaSnapshot
            {
                ObservedAtUtc = nowUtc,
                Windows = new List<SourceQuotaWindow>
                {
                    new SourceQuotaWindow
                    {
                        Name = SourceQuotaSnapshot.ClaudeCodeWeeklyName,
                        RemainingPercent = 56m,
                        ResetsAtUtc = nowUtc.AddDays(5)
                    }
                }
            };
            form.SetClaudeCodePreviewForTesting(weeklyOnly, fullTotals);
            AssertEqual(true, !ccHero.AccessibleDescription.Contains("5 小时剩余") &&
                ccHero.AccessibleDescription.Contains("每周剩余 56%"),
                "Claude Code handles missing 5h window independently while keeping 7d active");

            using (UsageHistoryForm partialHistory = new UsageHistoryForm(null))
            {
                partialHistory.Opacity = 0d;
                partialHistory.Show();
                partialHistory.SetSource(UsageSource.ClaudeCode);
                partialHistory.SetHistory(dailyHistory, new List<QuotaHistorySample>
                {
                    new QuotaHistorySample { AtUtc = nowUtc.AddMinutes(-10), SessionUsedPercent = null, WeeklyUsedPercent = 44 }
                });
                Control sessionChart = AllControls(partialHistory).First(c => c.Name == "SessionQuotaHistoryChart");
                Control weeklyChart = AllControls(partialHistory).First(c => c.Name == "WeeklyQuotaHistoryChart");
                AssertEqual(true, sessionChart.Parent.Visible && weeklyChart.Parent.Visible &&
                    AllControls(sessionChart.Parent).OfType<Label>().Any(l => l.Text == "该范围暂无额度采样") &&
                    !AllControls(weeklyChart.Parent).OfType<Label>().Any(l => l.Text == "该范围暂无额度采样"),
                    "Claude Code history keeps 5h and 7d cards separate when one window has no samples");
                partialHistory.Hide();
            }
            form.Show();

            // --- Scenario 3: Quota countdown expired -> shows 待同步 ---
            SourceQuotaSnapshot expiredQuota = new SourceQuotaSnapshot
            {
                ObservedAtUtc = nowUtc.AddMinutes(-20),
                Windows = new List<SourceQuotaWindow>
                {
                    new SourceQuotaWindow
                    {
                        Name = SourceQuotaSnapshot.ClaudeCodeFiveHoursName,
                        RemainingPercent = 12m,
                        ResetsAtUtc = nowUtc.AddSeconds(-45)
                    },
                    new SourceQuotaWindow
                    {
                        Name = SourceQuotaSnapshot.ClaudeCodeWeeklyName,
                        RemainingPercent = 50m,
                        ResetsAtUtc = nowUtc.AddDays(3)
                    }
                },
                ClaudeSpendLimit = new ClaudeCodeSpendLimit
                {
                    UsedPercent = 82m,
                    UsedUsd = 41.00m,
                    LimitUsd = 50.00m,
                    ResetsAtUtc = nowUtc.AddSeconds(-15)
                }
            };
            form.SetClaudeCodePreviewForTesting(expiredQuota, fullTotals);
            AssertEqual(true, ccHero.AccessibleDescription.Contains("待同步"),
                "Claude Code shows 待同步 when quota countdown reaches zero");

            // Exact decimal RemainingPercentExact: <1% vs 0% vs fractional bar precision
            SourceQuotaSnapshot fractionalQuota = new SourceQuotaSnapshot
            {
                ObservedAtUtc = nowUtc,
                Windows = new List<SourceQuotaWindow>
                {
                    new SourceQuotaWindow
                    {
                        Name = SourceQuotaSnapshot.ClaudeCodeFiveHoursName,
                        RemainingPercent = 0.3m,
                        ResetsAtUtc = nowUtc.AddMinutes(30)
                    },
                    new SourceQuotaWindow
                    {
                        Name = SourceQuotaSnapshot.ClaudeCodeWeeklyName,
                        RemainingPercent = 0m,
                        ResetsAtUtc = nowUtc.AddDays(2)
                    }
                }
            };
            form.SetClaudeCodePreviewForTesting(fractionalQuota, fullTotals);
            AssertEqual(true, ccHero.AccessibleDescription.Contains("5 小时剩余 <1%") &&
                Math.Abs(ccHero.PrimaryPercentForTesting - 0.3f) < 0.001f,
                "Claude Code card displays <1% and fractional bar sweep for remaining between 0 and 1");
            AssertEqual(true, ccHero.AccessibleDescription.Contains("每周剩余 0%") &&
                ccHero.SecondaryPercentForTesting == 0f,
                "Claude Code card displays 0% with zero bar sweep when remaining is exactly 0");
            SourceQuotaSnapshot decimalQuota = new SourceQuotaSnapshot
            {
                ObservedAtUtc = nowUtc,
                Windows = new List<SourceQuotaWindow>
                {
                    new SourceQuotaWindow
                    {
                        Name = SourceQuotaSnapshot.ClaudeCodeFiveHoursName,
                        RemainingPercent = 28.5m,
                        ResetsAtUtc = nowUtc.AddHours(1)
                    }
                }
            };
            form.SetClaudeCodePreviewForTesting(decimalQuota, fullTotals);
            AssertEqual(true, ccHero.AccessibleDescription.Contains("5 小时剩余 29%") &&
                Math.Abs(ccHero.PrimaryPercentForTesting - 28.5f) < 0.001f,
                "Claude Code card drives bar sweep from exact decimal RemainingPercentExact");

            // --- Scenario 4: Partial models without price & no optional account data ---
            AdditionalUsageTotals partialTotals = new AdditionalUsageTotals();
            partialTotals.SetLocalUsage(new LocalTokenUsageSnapshot
            {
                FirstSeenAtUtc = nowUtc.AddDays(-14),
                Today = new TokenPeriodSnapshot { TotalTokens = 8400000, PricedTokens = 5200000, EstimatedCostUsd = 7.25m, HasData = true, HasCompleteCostEstimate = false },
                Yesterday = new TokenPeriodSnapshot { TotalTokens = 3100000, PricedTokens = 0, EstimatedCostUsd = 0m, HasData = true, HasCompleteCostEstimate = false },
                Last30Days = new TokenPeriodSnapshot { TotalTokens = 64000000, PricedTokens = 48000000, EstimatedCostUsd = 52.80m, HasData = true, HasCompleteCostEstimate = false },
                Lifetime = new TokenPeriodSnapshot { TotalTokens = 64000000, PricedTokens = 48000000, EstimatedCostUsd = 52.80m, HasData = true, HasCompleteCostEstimate = false },
                ModelUsage = new List<ModelTokenUsageSnapshot>
                {
                    new ModelTokenUsageSnapshot { Model = "claude-sonnet-4-6", TotalTokens = 48000000, Percentage = 75.0d, HasPriceEstimate = true },
                    new ModelTokenUsageSnapshot { Model = "claude-custom-preview", TotalTokens = 16000000, Percentage = 25.0d, HasPriceEstimate = false }
                }
            }, today);
            form.SetClaudeCodePreviewForTesting(fiveHourOnly, partialTotals, null, null, null);
            AssertEqual(false, planBadge.Visible, "Claude Code hides plan pill when PlanType is absent");
            ccSpark.SetDetailsExpanded(true);
            string partialDesc = ccSpark.DescribeDetailsForTesting();
            AssertEqual(true, partialDesc.Contains("≥$52.80|部分模型待补价") && partialDesc.Contains("unpriced:16000000") &&
                !partialDesc.Contains("spend:") && !partialDesc.Contains("plan:") &&
                !partialDesc.Contains("credits:") && !partialDesc.Contains("reset:"),
                "Claude Code flags incomplete price coverage and omits optional spend/plan/credits/reset rows when absent");

            AdditionalUsageTotals unpricedOnlyTotals = new AdditionalUsageTotals();
            unpricedOnlyTotals.SetLocalUsage(new LocalTokenUsageSnapshot
            {
                Today = new TokenPeriodSnapshot { TotalTokens = 2500000, PricedTokens = 0, EstimatedCostUsd = 0m, HasData = true, HasCompleteCostEstimate = false },
                Yesterday = new TokenPeriodSnapshot(),
                Last30Days = new TokenPeriodSnapshot { TotalTokens = 2500000, PricedTokens = 0, EstimatedCostUsd = 0m, HasData = true, HasCompleteCostEstimate = false },
                Lifetime = new TokenPeriodSnapshot { TotalTokens = 2500000, PricedTokens = 0, EstimatedCostUsd = 0m, HasData = true, HasCompleteCostEstimate = false }
            }, today);
            form.SetClaudeCodePreviewForTesting(fiveHourOnly, unpricedOnlyTotals);
            AssertEqual(true, ccSpark.DescribeDetailsForTesting().Contains("价格待补充|部分模型待补价"),
                "Claude Code displays 价格待补充 when none of the models have published pricing");

            // --- Scenario 5: TPS 30s/1s with null gaps, 0 sampled dashes, and 0 -> 18 -> 42 -> 7 -> 0 ---
            ccSpark.SetDetailsExpanded(false);
            AllControls(panel).OfType<GlyphButtonControl>().First(b => b.Visible && b.Text == "TPS").PerformClick();
            AssertEqual(true, form.IsClaudeCodeLiveChartVisible && ccChart.AccessibleName == "Claude Code 实时输出速度 · TPS",
                "Claude Code TPS tab opens live 30-second TPS chart with real-time speed title");
            DateTime t0 = new DateTime(2026, 4, 24, 10, 0, 0, DateTimeKind.Utc);
            form.SetClaudeCodeLiveTps(t0, 0);
            form.SetClaudeCodeLiveTps(t0.AddSeconds(1), 18);
            form.SetClaudeCodeLiveTps(t0.AddSeconds(2), 42);
            form.SetClaudeCodeLiveTps(t0.AddSeconds(3), 7);
            form.SetClaudeCodeLiveTps(t0.AddSeconds(4), 0);
            form.SetClaudeCodeLiveTps(t0.AddSeconds(5), null);
            AssertEqual(true, ccChart.AccessibilityObject.Value.Contains("暂无采样"),
                "Claude Code TPS null sample leaves an empty gap with 暂无采样");
            form.SetClaudeCodeLiveTps(t0.AddSeconds(6), 24);
            AssertEqual(true, ccChart.AccessibilityObject.Value.Contains("开 24  高 24  低 24  收 24"),
                "Claude Code TPS candle after a null gap does not inherit prior close");
            form.SetClaudeCodeLiveTps(t0.AddSeconds(7), 0);
            AssertEqual(true, ccChart.AccessibilityObject.Value.Contains("开 24  高 24  低 0  收 0"),
                "Claude Code TPS 0 sample stays present as sampled idle instead of missing");
            panel.SelectCcLiveStyle(LiveChartStyle.Bars);
            AssertEqual(true, ccChart.AccessibilityObject.Value.Contains("0 TPS"),
                "Claude Code TPS bars show sampled 0 TPS");
            panel.SelectCcLiveStyle(LiveChartStyle.Line);
            AssertEqual(true, ccChart.AccessibilityObject.Value.Contains("0 TPS"),
                "Claude Code TPS line shows sampled 0 TPS");
            panel.SelectCcLiveStyle(LiveChartStyle.Candlesticks);

            // --- Scenario 6: No Claude Code local records at all ---
            form.SetClaudeCodePreviewForTesting(null, new AdditionalUsageTotals(), new List<QuotaHistorySample>(), nowUtc, null);
            AssertEqual(true, ccHero.AccessibleDescription.Contains("暂无额度数据") &&
                !planBadge.Visible &&
                AllControls(panel).OfType<Label>().Any(l => l.Visible && l.Text.Contains("等待 Claude Code 状态栏同步") && !l.Text.Contains("·")) &&
                !modelBtn.Enabled && copyBtn.Visible && copyBtn.Enabled,
                "Claude Code empty state shows clean placeholders, sync hint without dot, disables model breakdown, and keeps copy-setup accessible");
            ccSpark.SetDetailsExpanded(true);
            string emptyDesc = ccSpark.DescribeDetailsForTesting();
            AssertEqual(true, emptyDesc.Contains("暂无数据|API 等价估值") && emptyDesc.Contains("unpriced:none") &&
                !emptyDesc.Contains("spend:") && !emptyDesc.Contains("plan:") &&
                !emptyDesc.Contains("credits:") && !emptyDesc.Contains("reset:"),
                "Claude Code cost details display clean no-data placeholders without fabricating account records");
            form.Hide();
        }
    }

    private static void VerifyGeminiWebMainPanel()
    {
        using (MainForm form = new MainForm())
        {
            form.ApplyDpiForTesting(96);
            form.Opacity = 0d;
            form.Show();

            UsageSourceButton geminiButton = FindControl<UsageSourceButton>(form, "Gemini Web");
            AdditionalUsagePanel panel = FindControl<AdditionalUsagePanel>(form);
            PillLabelControl planBadge = FindControl<PillLabelControl>(form);

            DateTime nowUtc = DateTime.UtcNow;
            DateTime cachedAt = nowUtc.AddMinutes(-3);
            UsageSnapshot cachedSnapshot = new UsageSnapshot
            {
                ProviderId = "gemini-web",
                ProviderName = "Gemini Web",
                FetchedAtUtc = cachedAt,
                Primary = new UsageWindowSnapshot
                {
                    Key = "primary",
                    Label = "5 小时窗口",
                    WindowDurationMinutes = 300,
                    UsedPercent = 24,
                    RemainingPercentExact = 76.5m,
                    ResetsAtUtc = nowUtc.AddHours(2).AddMinutes(15)
                },
                Secondary = new UsageWindowSnapshot
                {
                    Key = "secondary",
                    Label = "7 天窗口",
                    WindowDurationMinutes = 10080,
                    UsedPercent = 58,
                    RemainingPercentExact = 42.25m,
                    ResetsAtUtc = nowUtc.AddDays(4).AddHours(6)
                }
            };

            List<QuotaHistorySample> historySamples = new List<QuotaHistorySample>
            {
                new QuotaHistorySample { AtUtc = nowUtc.AddHours(-3), SessionUsedPercent = 12, WeeklyUsedPercent = 50 },
                new QuotaHistorySample { AtUtc = nowUtc.AddHours(-1), SessionUsedPercent = 20, WeeklyUsedPercent = 55 },
                new QuotaHistorySample { AtUtc = nowUtc.AddMinutes(-5), SessionUsedPercent = 24, WeeklyUsedPercent = 58 }
            };

            int loadCount = 0;
            int refreshCount = 0;
            int historyCount = 0;
            System.Threading.Tasks.TaskCompletionSource<UsageSnapshot> pendingRefresh =
                new System.Threading.Tasks.TaskCompletionSource<UsageSnapshot>();
            UsageSnapshot currentCache = cachedSnapshot;
            Func<System.Threading.CancellationToken, System.Threading.Tasks.Task<UsageSnapshot>> refreshImpl =
                delegate(System.Threading.CancellationToken token)
                {
                    refreshCount++;
                    return pendingRefresh.Task;
                };

            form.ConfigureGeminiWebForTesting(
                delegate { loadCount++; return currentCache; },
                delegate(System.Threading.CancellationToken token) { return refreshImpl(token); },
                delegate(DateTime fromUtc, DateTime untilUtc)
                {
                    historyCount++;
                    return new List<QuotaHistorySample>(historySamples);
                });

            // 1. Entering Gemini Web displays cached quota immediately before async refresh completes.
            geminiButton.PerformClick();
            AssertEqual(true, geminiButton.Selected && panel.Visible &&
                planBadge.Visible && planBadge.Text == "会员待验证" &&
                FindControl<Label>(form, "Gemini Web").Visible,
                "Gemini Web switches in place and labels an unknown tier as unverified");
            AssertEqual(true, loadCount >= 1, "entering Gemini Web calls Load() to display cached quota first");

            List<GlassWindowQuotaCard> gwCards = AllControls(panel).OfType<GlassWindowQuotaCard>().Where(c => c.Visible).ToList();
            StatusBannerControl gwBanner = AllControls(panel).OfType<StatusBannerControl>().Single(c => c.Visible);
            UsageActivityControl gwChart = AllControls(panel).OfType<UsageActivityControl>().Single(c => c.Visible);
            GlyphButtonControl gwUsageBtn = AllControls(panel).OfType<GlyphButtonControl>().Single(b => b.Visible && b.Text == "官方用量 ↗");
            GlyphButtonControl gwRefreshBtn = AllControls(panel).OfType<GlyphButtonControl>()
                .Single(b => b.Visible && b.VisualStyle == GlyphButtonStyle.CircleIcon && b.IconKind == "refresh");

            AssertEqual(2, gwCards.Count, "Gemini Web renders 5h and 7d GlassWindowQuotaCard cards");
            AssertEqual(true, gwCards[0].Right < gwCards[1].Left, "Gemini Web 5h and 7d cards sit side by side");
            AssertEqual(true, gwCards[0].AccessibleName.Contains("剩余 77%") &&
                Math.Abs(gwCards[0].DisplayedPercentForTesting - 76.5f) < 0.001f &&
                gwCards[1].AccessibleName.Contains("剩余 42%") &&
                Math.Abs(gwCards[1].DisplayedPercentForTesting - 42.25f) < 0.001f,
                "Gemini Web binds Primary (5h) and Secondary (7d) using exact RemainingPercentExact");
            AssertEqual(true, gwCards[0].AccessibleDescription.Contains(":") && gwCards[0].AccessibleDescription.Contains("后重置") &&
                gwCards[1].AccessibleDescription.Contains(":") && gwCards[1].AccessibleDescription.Contains("后重置"),
                "Gemini Web displays hh:mm:ss后重置 and dd:hh:mm:ss后重置 countdowns derived from ResetsAtUtc");
            AssertEqual("04:12:16后重置", GlassFormatting.FormatResetShort(nowUtc.AddHours(4).AddMinutes(12).AddSeconds(16), nowUtc, false),
                "countdown under 24h formats as hh:mm:ss后重置");
            AssertEqual("03天14:41:01后重置", GlassFormatting.FormatResetShort(nowUtc.AddHours(86).AddMinutes(41).AddSeconds(1), nowUtc, false),
                "countdown at or above 24h prepends dd天 as dd天hh:mm:ss后重置");
            AssertEqual(true, gwCards[0].Visible && gwCards[1].Visible &&
                !AllControls(panel).OfType<GlassCostSparklineCard>().Any(c => c.Visible),
                "Gemini Web shows quotas without empty cost details when local token usage is absent");
            string expectedCachedFetched = DisplayFormatting.FormatFetched(cachedAt);
            AssertEqual(true, AllControls(panel).OfType<Label>().Any(l => l.Visible && l.Text == expectedCachedFetched),
                "Gemini Web displays FetchedAtUtc using DisplayFormatting.FormatFetched");
            AssertEqual("https://gemini.google.com/usage", GeminiWebQuota.UsagePageUrl,
                "Gemini Web official usage button targets GeminiWebQuota.UsagePageUrl");
            AssertEqual(true, gwUsageBtn.Visible && gwUsageBtn.Enabled &&
                !AllControls(panel).OfType<GlyphButtonControl>().Any(b => b.Visible && (b.Text == "系统状态 ↗" || b.Text == "模型占比")) &&
                !AllControls(panel).OfType<RoundedButton>().Any(b => b.Visible && b.Text == "复制连接设置"),
                "Gemini Web footer shows only Official Usage and Refresh without unrelated buttons");

            // 2. Async refresh returning null preserves original snapshot and FetchedAtUtc and ends loading.
            pendingRefresh.TrySetResult(null);
            DateTime waitDeadline = DateTime.UtcNow.AddSeconds(2);
            while (DateTime.UtcNow < waitDeadline && (refreshCount == 0 || !gwRefreshBtn.Enabled))
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(10);
            }
            AssertEqual(true, gwRefreshBtn.Enabled && gwRefreshBtn.Text == "↻  刷新" &&
                gwCards[0].AccessibleName.Contains("剩余 77%") &&
                gwCards[1].AccessibleName.Contains("剩余 42%") &&
                AllControls(panel).OfType<Label>().Any(l => l.Visible && l.Text == expectedCachedFetched),
                "null result from initial RefreshAsync preserves cached snapshot and timestamp and finishes loading");

            // Manual refresh returning null also reuses the pipeline and preserves original data.
            refreshImpl = delegate(System.Threading.CancellationToken token)
            {
                refreshCount++;
                return System.Threading.Tasks.Task.FromResult<UsageSnapshot>(null);
            };
            System.Threading.Tasks.Task nullManualRefresh = form.TriggerAdditionalRefreshForTestingAsync();
            waitDeadline = DateTime.UtcNow.AddSeconds(2);
            while (!nullManualRefresh.IsCompleted && DateTime.UtcNow < waitDeadline)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(10);
            }
            Application.DoEvents();
            AssertEqual(true, nullManualRefresh.IsCompleted && gwRefreshBtn.Enabled && gwRefreshBtn.Text == "↻  刷新" &&
                gwCards[0].AccessibleName.Contains("剩余 77%") &&
                AllControls(panel).OfType<Label>().Any(l => l.Visible && l.Text == expectedCachedFetched),
                "manual refresh returning null preserves previous Gemini Web snapshot and FetchedAtUtc");

            // 3. Refresh returning a newer snapshot updates cards (<1% / 0%), FetchedAtUtc, banner, and history.
            DateTime freshAt = nowUtc.AddSeconds(-4);
            UsageSnapshot freshSnapshot = new UsageSnapshot
            {
                ProviderId = "gemini-web",
                ProviderName = "Gemini Web",
                FetchedAtUtc = freshAt,
                Primary = new UsageWindowSnapshot
                {
                    Key = "primary",
                    Label = "5 小时窗口",
                    WindowDurationMinutes = 300,
                    UsedPercent = 99,
                    RemainingPercentExact = 0.4m,
                    ResetsAtUtc = nowUtc.AddMinutes(25)
                },
                Secondary = new UsageWindowSnapshot
                {
                    Key = "secondary",
                    Label = "7 天窗口",
                    WindowDurationMinutes = 10080,
                    UsedPercent = 100,
                    RemainingPercentExact = 0m,
                    ResetsAtUtc = nowUtc.AddDays(2)
                }
            };
            currentCache = freshSnapshot;
            refreshImpl = delegate(System.Threading.CancellationToken token)
            {
                refreshCount++;
                return System.Threading.Tasks.Task.FromResult(freshSnapshot);
            };
            System.Threading.Tasks.Task liveManualRefresh = form.TriggerAdditionalRefreshForTestingAsync();
            waitDeadline = DateTime.UtcNow.AddSeconds(2);
            while (!liveManualRefresh.IsCompleted && DateTime.UtcNow < waitDeadline)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(10);
            }
            Application.DoEvents();
            string expectedFreshFetched = DisplayFormatting.FormatFetched(freshAt);
            AssertEqual(true, gwCards[0].AccessibleName.Contains("剩余 <1%") &&
                Math.Abs(gwCards[0].DisplayedPercentForTesting - 0.4f) < 0.001f &&
                gwCards[1].AccessibleName.Contains("剩余 0%") &&
                gwCards[1].DisplayedPercentForTesting == 0f,
                "Gemini Web renders <1% fractional bar and 0% depleted bar from RemainingPercentExact");
            AssertEqual(true, gwBanner.AccessibleName.Contains("额度已耗尽") &&
                AllControls(panel).OfType<Label>().Any(l => l.Visible && l.Text == expectedFreshFetched),
                "Gemini Web updates status banner and FetchedAtUtc after successful refresh");
            AssertEqual(true, historyCount >= 1 && gwChart.AccessibilityObject.Value == "剩余 <1%",
                "Gemini Web loads history via ReadHistory and keeps 5h headline aligned with RemainingPercentExact");

            GlyphButtonControl gw7dBtn = AllControls(panel).OfType<GlyphButtonControl>().Single(b => b.Visible && b.Text == "7d");
            gw7dBtn.PerformClick();
            AssertEqual(true, gw7dBtn.Selected && gwChart.AccessibilityObject.Value == "剩余 0%",
                "Gemini Web chart switches cleanly between 5h and 7d quota history views");

            // 3b. Periodic cache polling via Load() only refreshes quota, PlanType pill, and history when FetchedAtUtc advances.
            int historyBeforeSamePoll = historyCount;
            form.PollGeminiWebCacheForTesting();
            Application.DoEvents();
            AssertEqual(historyBeforeSamePoll, historyCount,
                "periodic Gemini Web Load() poll skips redraw and history reload when FetchedAtUtc is unchanged");

            DateTime polledAt = nowUtc.AddSeconds(-1);
            currentCache = new UsageSnapshot
            {
                ProviderId = "gemini-web",
                ProviderName = "Gemini Web",
                PlanType = "Google AI Pro",
                FetchedAtUtc = polledAt,
                Primary = new UsageWindowSnapshot
                {
                    Key = "primary",
                    Label = "5 小时窗口",
                    WindowDurationMinutes = 300,
                    UsedPercent = 12,
                    RemainingPercentExact = 88m,
                    ResetsAtUtc = nowUtc.AddHours(3)
                },
                Secondary = new UsageWindowSnapshot
                {
                    Key = "secondary",
                    Label = "7 天窗口",
                    WindowDurationMinutes = 10080,
                    UsedPercent = 30,
                    RemainingPercentExact = 70m,
                    ResetsAtUtc = nowUtc.AddDays(5)
                }
            };
            int historyBeforeNewPoll = historyCount;
            form.PollGeminiWebCacheForTesting();
            DateTime pollDeadline = DateTime.UtcNow.AddSeconds(2);
            while (DateTime.UtcNow < pollDeadline && historyCount == historyBeforeNewPoll)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(10);
            }
            AssertEqual(true, planBadge.Visible && planBadge.Text == "会员待验证" &&
                gwCards[0].AccessibleName.Contains("剩余 88%") &&
                currentCache.PlanType == "Google AI Pro" && historyCount > historyBeforeNewPoll,
                "Gemini Web cache polling preserves quota and history but does not promote a legacy Pro label");

            // 3c. Expired Gemini Web window shows bottom sync guidance banner beside 待同步.
            UsageSnapshot expiredGw = new UsageSnapshot
            {
                ProviderId = "gemini-web",
                ProviderName = "Gemini Web",
                PlanType = "Google AI Pro",
                FetchedAtUtc = nowUtc,
                Primary = new UsageWindowSnapshot
                {
                    Key = "primary",
                    Label = "5 小时窗口",
                    WindowDurationMinutes = 300,
                    UsedPercent = 80,
                    RemainingPercentExact = 20m,
                    ResetsAtUtc = nowUtc.AddSeconds(-30)
                },
                Secondary = new UsageWindowSnapshot
                {
                    Key = "secondary",
                    Label = "7 天窗口",
                    WindowDurationMinutes = 10080,
                    UsedPercent = 30,
                    RemainingPercentExact = 70m,
                    ResetsAtUtc = nowUtc.AddDays(3)
                }
            };
            form.SetGeminiWebPreviewForTesting(expiredGw, new List<QuotaHistorySample>(), nowUtc);
            AssertEqual(true, gwBanner.AccessibleName.Contains("待同步") &&
                gwBanner.AccessibleName.Contains("受 Google 同步限制，请打开 Gemini 并进入官方用量页后刷新"),
                "Gemini Web expired window displays Google sync limit guidance beside 待同步");

            // 4. Empty state displays clean guidance without crashing.
            form.SetGeminiWebPreviewForTesting(null, new List<QuotaHistorySample>(), nowUtc);
            AssertEqual(true, gwCards[0].AccessibleName.Contains("暂无额度数据") &&
                gwCards[1].AccessibleName.Contains("暂无额度数据") &&
                planBadge.Visible && planBadge.Text == "会员待验证" &&
                gwBanner.AccessibleName.Contains("待同步") &&
                gwBanner.AccessibleName.Contains("受 Google 同步限制，请打开 Gemini 并进入官方用量页后刷新"),
                "Gemini Web empty state shows unknown membership and Google sync guidance beside 待同步");

            // 5. DPI scaling check for Gemini Web at 96 / 144 / 192.
            foreach (int dpi in new[] { 96, 144, 192 })
            {
                form.ApplyDpiForTesting(dpi);
                float scale = dpi / 96f;
                AssertEqual(Scale(96, scale), gwUsageBtn.Width, "Gemini Web official usage button scales at DPI " + dpi);
                AssertEqual(true, gwCards[0].Right < gwCards[1].Left && gwCards[1].Bottom < gwChart.Parent.Top,
                    "Gemini Web cards stay above the history chart at DPI " + dpi);
            }
            form.ApplyDpiForTesting(96);
            form.Hide();
        }
    }

    private static SourceQuotaSnapshot ConfirmAntigravityPlan(SourceQuotaSnapshot reply)
    {
        return SourceQuotaStatusLine.RefreshAntigravityAsync(System.Threading.CancellationToken.None,
            token => reply, () => null, ignored => { }).GetAwaiter().GetResult();
    }

    private static void VerifyWeeklyOnlyMainForm()
    {
        using (MainForm form = new MainForm())
        {
            GlassQuotaHeroCard hero = FindControl<GlassQuotaHeroCard>(form);
            GlyphButtonControl sessionRange = FindControl<GlyphButtonControl>(form, "5h");
            GlyphButtonControl weeklyRange = FindControl<GlyphButtonControl>(form, "7d");
            form.Opacity = 0d;
            form.Show();
            form.ShowSnapshot(new UsageSnapshot
            {
                PlanType = "Pro",
                Primary = new UsageWindowSnapshot
                {
                    WindowDurationMinutes = 300, UsedPercent = 99
                },
                Secondary = new UsageWindowSnapshot
                {
                    WindowDurationMinutes = 10080, UsedPercent = 20
                }
            }, null);
            AssertEqual(false, sessionRange.Visible,
                "Pro hides the inactive five-hour tab rather than showing a read failure");
            AssertEqual(true, hero.Visible && weeklyRange.Visible && hero.AccessibleDescription.Contains("每周剩余 80%"),
                "Pro displays the single weekly hero bar with accurate accessibility description");
            foreach (int dpi in new[] { 96, 144, 192 })
            {
                form.ApplyDpiForTesting(dpi);
                float scale = dpi / 96f;
                AssertEqual(new Rectangle(0, 0, Scale(352, scale), Scale(180, scale)), hero.Bounds,
                    "Pro hero glass card scales cleanly at DPI " + dpi);
            }
            form.ApplyDpiForTesting(96);
            form.FitToWorkingAreaForTesting(new Rectangle(0, 0, 1920, 1080));
            form.ShowSnapshot(new UsageSnapshot
            {
                PlanType = "Plus",
                Primary = new UsageWindowSnapshot
                {
                    WindowDurationMinutes = 300, UsedPercent = 45
                },
                Secondary = new UsageWindowSnapshot
                {
                    WindowDurationMinutes = 10080, UsedPercent = 34
                }
            }, null);
            AssertEqual(true, sessionRange.Visible && hero.AccessibleDescription.Contains("5 小时剩余 55%") &&
                hero.AccessibleDescription.Contains("每周剩余 66%"),
                "returning from Pro to Plus restores both 5h and weekly windows");
            form.Hide();
        }
    }

    private static void VerifyModelForm()
    {
        UsageSnapshot snapshot = new UsageSnapshot();
        snapshot.LocalTokenUsage = new LocalTokenUsageSnapshot();
        snapshot.LocalTokenUsage.ModelUsage =
            new List<ModelTokenUsageSnapshot>
            {
                new ModelTokenUsageSnapshot
                {
                    Model = "gpt-6-astra",
                    TotalTokens = 75,
                    Percentage = 75d
                },
                new ModelTokenUsageSnapshot
                {
                    Model = "gpt-6-sol",
                    TotalTokens = 25,
                    Percentage = 25d
                }
            };

        using (ModelUsageForm form = new ModelUsageForm(snapshot))
        {
            AssertEqual(false, form.TopMost,
                "model usage form is not forced above other apps");
            Size designSize = form.ClientSize;
            form.ApplyDpiForTesting(144);
            AssertEqual(new Size(
                Scale(designSize.Width, 1.5f),
                Scale(designSize.Height, 1.5f)), form.ClientSize,
                "model form scales to 150 percent");

            form.ApplyDpiForTesting(96);
            AssertEqual(designSize, form.ClientSize,
                "model form returns exactly to 100 percent");
        }
    }

    private static void VerifyHistoryReopens()
    {
        using (UsageHistoryForm form = new UsageHistoryForm(null))
        {
            DateTime today = DateTime.Today;
            LocalUsageDay day = new LocalUsageDay();
            day.Add("test-model", LocalUsageCategory.Conversation, 200);
            UsageSnapshot snapshot = new UsageSnapshot
            {
                LocalTokenUsage = new LocalTokenUsageSnapshot
                {
                    DailyHistory = new Dictionary<DateTime, LocalUsageDay> { { today, day } }
                }
            };
            form.PrepareForDisplay(Screen.PrimaryScreen);
            form.SetUsage(snapshot);
            Control chart = form.Controls.Find("DailyTokenHistoryChart", true)[0];
            IntPtr window = form.Handle;
            IntPtr plot = chart.Handle;
            AssertEqual(true, !form.Visible && chart.IsHandleCreated, "history prepares its controls while hidden");
            form.Opacity = 0d;
            form.Show();
            FindControl<RoundedButton>(form, "30 天").PerformClick();
            FindControl<RoundedButton>(form, "对话").PerformClick();
            int returnEvents = 0;
            form.ReturnToDetailsRequested += delegate { returnEvents++; };
            FindControl<RoundedButton>(form, "← 返回详情").PerformClick();
            Application.DoEvents();
            AssertEqual(true, returnEvents == 1 && !form.Visible && !form.IsDisposed,
                "the return button notifies return-to-details before hiding and keeps the history window");
            form.PrepareForDisplay(Screen.PrimaryScreen);
            form.SetUsage(snapshot, true);
            form.Show();
            AssertEqual(true, form.Handle == window && chart.Handle == plot, "reopening reuses the native window and chart");
            AssertEqual(8, FindControl<ModernSelectControl>(form).Items.Count, "a reopened history starts with the seven-day period");
            AssertEqual(UiColors.Surface, FindControl<RoundedButton>(form, "对话").BackColor,
                "a reopened history clears the previous category filter");
            AssertEqual(true, FindControl<Label>(form, "test-model").Visible, "cached history is ready on reopening");
        }
    }

    private static void VerifyGeminiWebHistorySource()
    {
        DateTime at = DateTime.UtcNow;
        LocalUsageDay codexDay = new LocalUsageDay();
        codexDay.Add("codex-history-fixture", LocalUsageCategory.Conversation, 45000000);
        UsageSnapshot codex = new UsageSnapshot
        {
            ProviderId = "chatgpt-codex",
            LocalTokenUsage = new LocalTokenUsageSnapshot
            {
                DailyHistory = new Dictionary<DateTime, LocalUsageDay> { { DateTime.Today, codexDay } }
            }
        };
        UsageSnapshot gemini = GeminiWebQuota.ParsePage(
            "Usage limits PRO\nCurrent usage\n18% used\nWeekly limit\n34% used", at, TimeZoneInfo.Local);
        var quota = new List<QuotaHistorySample>
        {
            new QuotaHistorySample { AtUtc = at, SessionUsedPercent = 18, WeeklyUsedPercent = 34 }
        };
        using (var form = new UsageHistoryForm(null))
        {
            form.SetUsage(codex, true);
            form.Opacity = 0d;
            form.Show();
            Control tokenChart = form.Controls.Find("DailyTokenHistoryChart", true)[0];
            Control sessionChart = form.Controls.Find("SessionQuotaHistoryChart", true)[0];
            Control weeklyChart = form.Controls.Find("WeeklyQuotaHistoryChart", true)[0];
            AssertEqual(true, tokenChart.Visible && AllControls(form).OfType<Label>().Any(
                label => label.Visible && label.Text == "codex-history-fixture"),
                "Codex history starts with its Token chart and model history");

            form.SetSource(UsageSource.GeminiWeb);
            form.SetUsage(gemini, true);
            int reads = 0;
            form.SetGeminiWebHistoryReaderForTesting((from, until) =>
            {
                reads++;
                return from <= at && at < until ? quota : new List<QuotaHistorySample>();
            });
            System.Threading.Tasks.Task load = form.LoadHistoryAsync();
            for (int attempt = 0; !load.IsCompleted && attempt < 200; attempt++)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(5);
            }
            AssertEqual(true, load.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && reads == 1,
                "Gemini history loads its dedicated quota reader once without a Codex history store");
            var labels = AllControls(form).OfType<Label>().Where(label => label.Visible).ToArray();
            AssertEqual(true, labels.Any(label => label.Text == "会员待验证") &&
                !labels.Any(label => label.Text == "Google AI Pro"),
                "Gemini history keeps quota samples without presenting a cached Pro label as current");
            AssertEqual(true, labels.Any(label => label.Text.Contains("Gemini")) &&
                labels.All(label => !label.Text.Contains("OpenAI") && !label.Text.Contains("codex-history-fixture")),
                "Gemini history labels only its own source and clears the previous Codex usage");
            AssertEqual(true, sessionChart.Visible && weeklyChart.Visible &&
                sessionChart.AccessibleDescription == QuotaAxisRange(at, TimeSpan.FromHours(5)) &&
                weeklyChart.AccessibleDescription == QuotaAxisRange(at, TimeSpan.FromDays(7)),
                "Gemini history shows both distinct quota windows for its samples");

            form.SetHistory(null, new List<QuotaHistorySample>());
            AssertEqual(true, sessionChart.Visible && weeklyChart.Visible,
                "Gemini history keeps the quota charts available before the first sample");

            form.SetSource(UsageSource.Codex);
            form.SetUsage(codex, true);
            AssertEqual(true, tokenChart.Visible && AllControls(form).OfType<Label>().Any(
                label => label.Visible && label.Text.Contains("OpenAI")),
                "Switching the reused history window back to Codex restores its Token view");
        }
    }

    private static void VerifyAnnualReport()
    {
        string file = System.IO.Path.GetTempFileName();
        string second = file + ".agy", third = file + ".cc";
        UsageThemeMode original = UiTheme.Mode;
        try
        {
            var events = new[] { 2024, 2026, 2027 }.Select(year => new
            {
                Fingerprint = "annual-fixture-" + year,
                EventUtc = new DateTime(year, 2, 18, 12, 0, 0, DateTimeKind.Utc),
                TotalTokens = 46000, Model = "example-model-with-a-long-name-for-layout-testing"
            }).ToArray();
            var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
            System.IO.File.WriteAllText(file, serializer.Serialize(new { Version = 1, Events = events }));
            foreach (string source in new[] { second, third })
            {
                string label = source == second ? "second" : "third";
                var item = new { Fingerprint = "annual-" + label, EventUtc = events[2].EventUtc,
                    TotalTokens = 500, Model = label };
                System.IO.File.WriteAllText(source, serializer.Serialize(new { Version = 1, Events = new[] { item } }));
            }
            var reports = AnnualUsage.Read(new DateTime(2027, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                System.Threading.CancellationToken.None, file, second, third);
            using (var main = new MainForm())
            using (var history = new UsageHistoryForm(null))
            using (var form = new AnnualReportForm())
            {
                main.UseIsolatedQuotaPreviewForTesting();
                main.ShowOverview();
                var shortcut = FindControl<GlyphButtonControl>(main, "年度回顾");
                var pin = FindControl<GlyphButtonControl>(main, "置顶");
                var pill = FindControl<PillLabelControl>(main);
                history.SetSource(UsageSource.Antigravity);
                form.SetReports(reports);
                var page = FindControl<AnnualReportForm.ReportView>(form);
                var export = FindControl<RoundedButton>(form, "导出长图");
                var close = FindControl<RoundedButton>(form, "×");
                var previous = FindControl<RoundedButton>(form, "‹");
                var next = FindControl<RoundedButton>(form, "›");
                var years = FindControl<ModernSelectControl>(form);
                AssertEqual(true, years.Items.Cast<string>().SequenceEqual(new[] { "2027 年", "2026 年", "2024 年" }) &&
                    years.SelectedIndex == 0 && years.Text == "2027 年", "Annual review starts at latest recorded year and skips gaps");
                var entry = FindControl<RoundedButton>(history, "年度回顾");
                var tab = FindControl<GlyphButtonControl>(history, "Gemini");
                var title = FindControl<Label>(history, "用量历史");
                foreach (UsageThemeMode theme in new[] { UsageThemeMode.Light, UsageThemeMode.Dark })
                {
                    UiTheme.SetMode(theme);
                    foreach (int dpi in new[] { 96, 120, 144, 192 })
                    {
                        main.ApplyDpiForTesting(dpi);
                        history.ApplyDpiForTesting(dpi);
                        form.ApplyDpiForTesting(dpi);
                        form.FitToWorkingAreaForTesting(new Rectangle(0, 0, 1280, 720));
                        AssertEqual(true, shortcut.Enabled && shortcut.Parent == main && shortcut.Left >= pill.Right &&
                            shortcut.Right < pin.Left && shortcut.Top == pin.Top,
                            "Annual shortcut clears membership and pin at " + theme + " " + dpi);
                        AssertEqual(true, title.Right <= entry.Left && entry.Right <= tab.Left &&
                            entry.Bottom <= FindControl<Label>(history, "Antigravity 本机 · Token 与分组额度历史").Top,
                            "Annual report entry clears history title and AGY group tabs at " + theme + " " + dpi);
                        AssertEqual(true, previous.Right <= years.Left && years.Right <= next.Left && years.Enabled && years.UseCapsule &&
                            close.Enabled && close.Right <= form.ClientSize.Width &&
                            next.Right <= export.Left && export.Right <= close.Left && close.Bottom <= page.Top,
                            "Annual glass toolbar and close target at " + theme + " " + dpi);
                        AssertEqual(true, export.Enabled && export.Right <= form.ClientSize.Width &&
                            export.Bottom <= page.Top && page.Bottom == form.ClientSize.Height && page.Left == 0 &&
                            page.ContentHeight > page.Height && page.Width == form.ClientSize.Width && !form.VerticalScroll.Visible &&
                            page.Image.Size == new Size(1080, 2216),
                            "Annual poster fills the window without a scroll gutter at " + theme + " " + dpi);
                        using (var top = new Bitmap(form.Width, page.Top))
                        using (var g = Graphics.FromImage(top))
                        {
                            form.PaintBackdrop(g, Point.Empty);
                            AssertEqual(page.Image.GetPixel(page.Image.Width / 2, 0).ToArgb(),
                                top.GetPixel(top.Width / 2, top.Height - 1).ToArgb(),
                                "Annual toolbar matches the cover at " + theme + " " + dpi);
                        }
                        var wheel = new HandledMouseEventArgs(MouseButtons.None, 0, 40, 40, -120);
                        page.ScrollKey(Keys.Home);
                        bool wheelHandled = page.ScrollWheel(wheel) && wheel.Handled &&
                            (SystemInformation.MouseWheelScrollLines == 0 || page.Offset > 0);
                        page.ScrollKey(Keys.End);
                        AssertEqual(true, wheelHandled && page.Offset + page.Height == page.ContentHeight &&
                            page.ScrollKey(Keys.Home) && page.Offset == 0,
                            "Annual wheel and keys reach both edges at " + theme + " " + dpi);
                    }
                }
                var click = typeof(Button).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance);
                page.ScrollKey(Keys.End);
                click.Invoke(previous, new object[] { EventArgs.Empty });
                AssertEqual(true, previous.Enabled && next.Enabled && years.Text == "2026 年" && page.Offset == 0 &&
                    page.AccessibleDescription.Contains("2026 年，累计 46000 Token"), "Annual previous year selects 2026 separately");
                AssertEqual(new Size(1080, 1924), page.Image.Size, "Annual single-source report skips empty rows");
                years.SelectedIndex = 2;
                page.ScrollTo(85, false);
                UiTheme.SetMode(UsageThemeMode.Light);
                AssertEqual(true, !previous.Enabled && next.Enabled && years.Text == "2024 年" && page.Offset == 85 &&
                    page.AccessibleDescription.StartsWith("2024 年"), "Annual picker retains selected year across theme changes");
                years.SelectedIndex = 1;
                click.Invoke(next, new object[] { EventArgs.Empty });
                AssertEqual(true, previous.Enabled && !next.Enabled && years.Text == "2027 年" &&
                    page.AccessibleDescription.Contains("2027 年，累计 47000 Token"),
                    "Annual next year restores the latest report");
                AssertEqual(new Size(1080, 2216), page.Image.Size, "Annual multi-source report restores all rows");
                form.SetReports(AnnualUsage.Read(new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc),
                    System.Threading.CancellationToken.None, file, second, third));
                AssertEqual(true, years.Items.Count == 2 && years.Text == "2026 年" && !next.Enabled &&
                    !years.Items.Contains("2027 年"), "Annual picker omits future years and resets without duplicating options");
                form.SetReports(reports.Take(1).ToList());
                AssertEqual(true, years.Left == Scale(20, form.DpiScaleFactor) && years.Enabled &&
                    !previous.Enabled && !next.Enabled && export.Enabled,
                    "One recorded year starts at the leading margin without inactive navigation");
                form.SetReports(AnnualUsage.Read(DateTime.UtcNow, System.Threading.CancellationToken.None, file + ".absent"));
                AssertEqual(true, !years.Enabled && !previous.Enabled && !next.Enabled && !export.Enabled && page.Image == null,
                    "Empty annual reports have no actionable years or export");
            }
        }
        finally
        {
            UiTheme.SetMode(original);
            System.IO.File.Delete(file);
            System.IO.File.Delete(second);
            System.IO.File.Delete(third);
        }
    }

    private static void VerifyUsageHistoryForm()
    {
        DateTime today = DateTime.Today;
        using (UsageHistoryForm form = new UsageHistoryForm(new QuotaHistory()))
        {
            Size designSize = form.ClientSize;
            LocalUsageDay current = new LocalUsageDay();
            current.Add("gpt-6-sol", LocalUsageCategory.Conversation, 65000000);
            current.Add("gpt-6-sol", LocalUsageCategory.Subagent, 35000000);
            LocalUsageDay older = new LocalUsageDay();
            older.Add("gpt-6-luna", LocalUsageCategory.Review, 26000000);
            LocalUsageDay localOnly = new LocalUsageDay();
            localOnly.Add("gpt-6-sol", LocalUsageCategory.Unknown, 300);
            Dictionary<DateTime, LocalUsageDay> daily = new Dictionary<DateTime, LocalUsageDay>
            {
                { today, current },
                { today.AddDays(-8), older },
                { today.AddDays(-65), localOnly }
            };
            List<QuotaHistorySample> quota = new List<QuotaHistorySample>
            {
                new QuotaHistorySample { AtUtc = today.ToUniversalTime(), WeeklyUsedPercent = 32 }
            };
            form.SetHistory(null, quota);
            form.SetUsage(new UsageSnapshot { LocalTokenUsage = new LocalTokenUsageSnapshot { DailyHistory = daily } });
            AssertEqual(true, FindControl<Label>(form, "gpt-6-sol") != null,
                "history has its model breakdown before the first show when the scan already summarized the ledger");
            form.Opacity = 0d;
            form.Show();
            ModernSelectControl date = FindControl<ModernSelectControl>(form);
            AssertEqual(8, date.Items.Count, "usage history defaults to the seven-day range with a period total");
            AssertEqual(true, FindControl<Label>(form, "gpt-6-sol") != null,
                "selected day shows the matching model");
            Control sessionChart = form.Controls.Find("SessionQuotaHistoryChart", true)[0];
            Control weeklyChart = form.Controls.Find("WeeklyQuotaHistoryChart", true)[0];
            AssertEqual(true, !sessionChart.Visible && weeklyChart.Visible,
                "weekly-only history displays a single chart");
            AssertEqual(QuotaAxisRange(today.ToUniversalTime(), TimeSpan.FromDays(7)),
                weeklyChart.AccessibleDescription, "weekly-only chart covers exactly seven days");
            DateTime previousSample = today.AddDays(-1).AddHours(20).ToUniversalTime();
            quota.Insert(0, new QuotaHistorySample
            {
                AtUtc = previousSample, SessionUsedPercent = 42, WeeklyUsedPercent = 30
            });
            quota.Add(new QuotaHistorySample
            {
                AtUtc = today.AddHours(1).ToUniversalTime(), SessionUsedPercent = 81, WeeklyUsedPercent = 34
            });
            DateTime latestSample = today.AddHours(7).ToUniversalTime();
            DateTime resetAt = latestSample.AddMinutes(-3);
            quota.Add(new QuotaHistorySample
            {
                AtUtc = latestSample.AddMinutes(-10), SessionUsedPercent = 81,
                WeeklyUsedPercent = 34, SessionResetsAtUtc = resetAt
            });
            quota.Add(new QuotaHistorySample
            {
                AtUtc = latestSample, SessionUsedPercent = 3, WeeklyUsedPercent = 35,
                SessionResetsAtUtc = resetAt.AddHours(5)
            });
            form.SetHistory(daily, quota);
            AssertEqual(true, sessionChart.Visible && weeklyChart.Visible &&
                sessionChart.Parent.Bottom < weeklyChart.Parent.Top,
                "5h and 7d trends have separate full-width rows");
            AssertEqual(QuotaAxisRange(latestSample, TimeSpan.FromHours(5)),
                sessionChart.AccessibleDescription, "5h chart covers exactly five hours");
            AssertEqual(QuotaAxisRange(latestSample, TimeSpan.FromDays(7)),
                weeklyChart.AccessibleDescription, "7d chart covers exactly seven days");
            string sessionHover = HoverQuotaChart(form, sessionChart, latestSample, latestSample, TimeSpan.FromHours(5));
            AssertEqual(true, sessionHover != null && sessionHover.Contains("采样 " + latestSample.ToLocalTime().ToString("MM/dd HH:mm")) &&
                sessionHover.Contains("剩余 97%") && sessionHover.Contains("已用 3%") &&
                sessionHover.Contains("较上次 +78 个百分点"), "5h hover describes the actual sample and its remaining change");
            AssertEqual(null, HoverQuotaChart(form, sessionChart, latestSample.AddHours(-2), latestSample, TimeSpan.FromHours(5)),
                "hovering the middle of a gap leaves it blank");
            string weeklyHover = HoverQuotaChart(form, weeklyChart, latestSample, latestSample, TimeSpan.FromDays(7));
            AssertEqual(true, weeklyHover != null && weeklyHover.Contains("剩余 65%") &&
                weeklyHover.Contains("已用 35%") && weeklyHover.Contains("较上次 -1 个百分点"),
                "weekly hover reads the weekly sample and remaining percentage-point delta");
            typeof(Control).GetMethod("OnMouseLeave", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(weeklyChart, new object[] { EventArgs.Empty });
            AssertEqual(null, ReadHistoryField<string>(form, "quotaHoverText"), "leaving the chart clears its tooltip");
            string resetHover = HoverQuotaChart(form, sessionChart, resetAt, latestSample, TimeSpan.FromHours(5));
            AssertEqual(true, resetHover != null && resetHover.Contains("重置 " + resetAt.ToLocalTime().ToString("MM/dd HH:mm")) &&
                ReadHistoryField<DateTime>(form, "quotaHoverTime") == resetAt,
                "hovering the reset marker reports its time and anchors the guide there");
            date.SelectedIndex = 6;
            AssertEqual(null, ReadHistoryField<string>(form, "quotaHoverText"), "changing dates clears the old hover");
            AssertEqual(QuotaAxisRange(previousSample, TimeSpan.FromHours(5)),
                sessionChart.AccessibleDescription, "historical date uses its last sample as the 5h endpoint");
            AssertEqual(QuotaAxisRange(previousSample, TimeSpan.FromDays(7)),
                weeklyChart.AccessibleDescription, "historical date reanchors the seven-day chart");
            date.SelectedIndex = 0;
            FindControl<RoundedButton>(form, "30 天").PerformClick();
            AssertEqual(31, date.Items.Count, "usage history switches to thirty days");
            AssertEqual(QuotaAxisRange(latestSample, TimeSpan.FromHours(5)),
                sessionChart.AccessibleDescription, "30-day Token filter leaves the 5h axis length fixed");
            AssertEqual(QuotaAxisRange(latestSample, TimeSpan.FromDays(7)),
                weeklyChart.AccessibleDescription, "30-day Token filter leaves the 7d axis length fixed");
            date.SelectedIndex = 22;
            AssertEqual(true, FindControl<Label>(form, "gpt-6-luna") != null,
                "selecting an older day switches the model breakdown");

            form.SetUsage(new UsageSnapshot
            {
                IsStale = true,
                FetchedAtUtc = today.ToUniversalTime(),
                AccountTokenUsage = new AccountTokenUsageSnapshot
                {
                    LifetimeTokens = 3200000000L,
                    PeakDailyTokens = 21000000,
                    LongestRunningTurnSec = 540,
                    CurrentStreakDays = 0,
                    DailyTokens = new Dictionary<string, long>
                    {
                        { today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 50000000 },
                        { today.AddDays(-30).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), 0 }
                    }
                }
            });
            AssertEqual(true, FindControl<Label>(form, "官方账号概览").Visible,
                "combined history shows the account summary");
            AssertEqual(true, FindControl<Label>(form, "7d · 剩余趋势").Visible,
                "combined history retains the local quota chart on the same page");
            AssertEqual(true, FindControl<GlyphButtonControl>(FindControl<SurfacePanel>(form), "官方按功能 ↗").Visible,
                "the Token chart links directly to the official by-feature dashboard");
            date.SelectedIndex = 30;
            string pairedTotals = "官方 " + 50000000L.ToString("N0") + "   ·   本机 " + 100000000L.ToString("N0");
            AssertEqual(true, FindControl<Label>(form, pairedTotals).Visible,
                "daily selection compares the unmodified official and local totals");
            AssertEqual(true, FindControl<Label>(form, "35M · 35%").Visible &&
                FindControl<RoundedButton>(form, "子智能体").Visible,
                "source shares use local tokens even when they exceed the official total");
            VerifyTokenLegendFilter(form);
            RoundedButton previous = FindControl<RoundedButton>(form, "‹");
            RoundedButton next = FindControl<RoundedButton>(form, "›");
            AssertEqual(true, previous.Enabled && !next.Enabled,
                "official records enable paging only toward available history");
            previous.PerformClick();
            AssertEqual(true, FindControl<Label>(form, "官方 0   ·   本机 —").Visible,
                "paging distinguishes a recorded official zero from missing local data");
            AssertEqual(true, FindControl<Label>(weeklyChart.Parent, "该范围暂无额度采样").Visible,
                "an old page excludes quota samples from newer dates");
            previous.PerformClick();
            AssertEqual(true, !previous.Enabled && next.Enabled,
                "paging reaches the oldest record from either source");
            AssertEqual(true, FindControl<Label>(form, "官方 —   ·   本机 300").Visible,
                "an older local-only period retains its category total");
            next.PerformClick();
            next.PerformClick();
            AssertEqual(true, FindControl<Label>(form, "gpt-6-sol").Visible,
                "returning to the latest period displays its local model breakdown");

            form.ApplyDpiForTesting(144);
            AssertEqual(sessionHover, HoverQuotaChart(form, sessionChart, latestSample, latestSample, TimeSpan.FromHours(5)),
                "quota hover maps the same sample after DPI scaling");
            SurfacePanel usageCard = FindControl<SurfacePanel>(form);
            AssertEqual(new Rectangle(27, 177, 726, 494), usageCard.Bounds,
                "combined history card scales to 150 percent");
            form.FitToWorkingAreaForTesting(new Rectangle(-1000, 0, 1000, 800));
            AssertEqual(true, form.Height <= 784 &&
                form.AutoScrollMinSize.Height >= Scale(designSize.Height, 1.5f),
                "combined history stays within a small monitor while retaining scrollable content");
            form.ApplyDpiForTesting(96);
            form.FitToWorkingAreaForTesting(new Rectangle(-1000, 0, 1000, 728));
            AssertEqual(new Rectangle(18, 118, 484, 329), usageCard.Bounds,
                "usage history restores its chart geometry at 100 percent DPI");
            AssertEqual(true, form.Height <= 712 && form.AutoScrollMinSize.Height >= designSize.Height,
                "usage history scrolls on a short screen at 100 percent DPI");
            FindControl<RoundedButton>(form, "← 返回详情").PerformClick();
            AssertEqual(false, form.Visible, "usage history has a working return action");
        }
    }

    private static string QuotaAxisRange(DateTime endUtc, TimeSpan duration)
    {
        return (endUtc - duration).ToLocalTime().ToString("MM/dd HH:mm") + " – " +
            endUtc.ToLocalTime().ToString("MM/dd HH:mm");
    }

    private static void VerifyConversationRankingForm()
    {
        const string mainId = "10000000-0000-4000-8000-000000000001";
        const string partialId = "10000000-0000-4000-8000-000000000002";
        DateTime today = DateTime.Today;
        DateTime at = today.AddHours(8).ToUniversalTime();
        LocalUsageDay current = new LocalUsageDay();
        current.Add("gpt-6-sol", LocalUsageCategory.Conversation, 35000000, mainId, "示例主会话", at, 2m);
        current.Add("gpt-6-sol", LocalUsageCategory.Conversation, 10000000, partialId, "部分计价会话", at, 1.25m);
        current.Add("unknown", LocalUsageCategory.Subagent, 10000000, partialId, "部分计价会话", at);
        long[] other = { 15000000, 10000000, 5000000, 1000000 };
        for (int index = 0; index < other.Length; index++)
        {
            string id = "10000000-0000-4000-8000-" + (index + 3).ToString("D12", CultureInfo.InvariantCulture);
            current.Add("gpt-6-sol", LocalUsageCategory.Conversation, other[index], id, "示例会话 " + (index + 3), at);
        }
        current.Add("unknown", LocalUsageCategory.Unknown, 14000000);
        LocalUsageDay yesterday = new LocalUsageDay();
        yesterday.Add("gpt-6-sol", LocalUsageCategory.Conversation, 40000000, mainId, "示例主会话", at.AddDays(-1), 1m);
        using (UsageHistoryForm form = new UsageHistoryForm(new QuotaHistory(),
            new CurrencyDisplayState { ShowCny = true, UsdToCnyRate = 7m }))
        {
            form.SetHistory(new Dictionary<DateTime, LocalUsageDay> { { today, current }, { today.AddDays(-1), yesterday } },
                new List<QuotaHistorySample>());
            form.Opacity = 0d;
            form.Show();
            Control ranking = form.Controls.Find("ConversationUsageRanking", true)[0];
            string combinedShare = (7500d / 140d).ToString("0.#", CultureInfo.CurrentCulture) + "%";
            AssertEqual(true, FindControl<Label>(ranking, "75M · " + combinedShare) != null,
                "period conversation ranking combines the same session across days");
            FindControl<ModernSelectControl>(form).SelectedIndex = 7;
            AssertEqual(true, FindControl<Label>(ranking, "1  示例主会话") != null &&
                FindControl<Label>(ranking, "35M · 35%") != null &&
                FindControl<Label>(ranking, "5  示例会话 5") != null &&
                FindControl<Label>(ranking, "6  示例会话 6") == null,
                "a selected day ranks its five largest conversations by local tokens");
            LinkLabel detailLink = FindControl<LinkLabel>(ranking, "1  示例主会话");
            AssertEqual(true, detailLink.LinkArea.Length > 0 &&
                ReferenceEquals(current.Conversations[mainId], detailLink.Tag),
                "a ranking link selects the conversation from the chosen date");
            AssertEqual(true, FindControl<Label>(ranking, "≈¥14.00") != null &&
                FindControl<Label>(ranking, "≥¥8.75") != null &&
                FindControl<Label>(ranking, "未归属 14M · 14%（计入本机总量）") != null,
                "ranking uses the selected currency and separates partial prices and unattributed usage");

            form.ApplyDpiForTesting(96);
            form.FitToWorkingAreaForTesting(new Rectangle(0, 0, 820, 600));
            FindControl<GlyphButtonControl>(form, "会话排行 ↓").PerformClick();
            AssertEqual(true, form.AutoScrollPosition.Y < 0 && ranking.Top >= 0 && ranking.Bottom <= form.ClientSize.Height,
                "the ranking shortcut scrolls its full card into a small viewport");
        }
    }

    private static void VerifyUsageBreakdowns()
    {
        DateTime now = DateTime.UtcNow;
        LocalUsageDay day = new LocalUsageDay();
        LocalConversationUsage usage = day.Add("gpt-6-sol", LocalUsageCategory.Conversation,
            70, "example", "示例会话", now, 1.5m);
        day.Add("gpt-6-luna", LocalUsageCategory.Subagent, 30, "example", "示例会话", now);
        usage.AddTokenBreakdown(80, 40, 20, 100);
        usage.AddSubagent("example-agent", "调查助手", 30);
        using (UsageBreakdownForm dialog = UsageBreakdownForm.ForConversation("示例会话", "11/11", usage, null))
        {
            AssertEqual(true, FindControl<Label>(dialog, "其中缓存命中") != null &&
                FindControl<Label>(dialog, "40 · " + 0.5d.ToString("P1", CultureInfo.InvariantCulture)) != null &&
                FindControl<Label>(dialog, "调查助手") != null && FindControl<Label>(dialog, "gpt-6-luna") != null &&
                FindControl<Label>(dialog, "待补价 Token") != null && FindControl<Label>(dialog, "≥$1.50") != null,
                "conversation details show cache coverage, models, agents, and a partial estimate");
            Size before = dialog.ClientSize;
            dialog.ApplyDpiForTesting(144);
            AssertEqual(Scale(before.Width, 1.5f), dialog.ClientSize.Width,
                "the conversation details scale with Windows DPI");
        }

        const string ledgerId = "10000000000040008000000000000001";
        EstimateAudit audit = new EstimateAudit();
        CurrencyDisplayState rate = new CurrencyDisplayState { UsdToCnyRate = 6m };
        audit.RecordLedger(new LocalTokenUsageSnapshot
        {
            Lifetime = new TokenPeriodSnapshot { TotalTokens = 100, PricedTokens = 90, EstimatedCostUsd = 100m },
            EstimateTotals = new EstimateLedgerTotals { LedgerId = ledgerId }
        }, rate, now.AddMinutes(-1));
        LocalTokenUsageSnapshot latest = new LocalTokenUsageSnapshot
        {
            Lifetime = new TokenPeriodSnapshot { TotalTokens = 120, PricedTokens = 110, EstimatedCostUsd = 110m },
            EstimateTotals = new EstimateLedgerTotals
            {
                LedgerId = ledgerId, AddedTokens = 20, AddedUsd = 7m, BackfilledTokens = 5, BackfilledUsd = 3m
            }
        };
        rate.UsdToCnyRate = 7m;
        audit.RecordLedger(latest, rate, now);
        using (UsageBreakdownForm dialog = UsageBreakdownForm.ForEstimate(audit, latest))
        {
            AssertEqual(true, FindControl<Label>(dialog, "+$10.00   ·   +¥170.00") != null &&
                FindControl<Label>(dialog, "+¥100.00") != null &&
                FindControl<Label>(dialog, "新增入账 · 20 Token") != null &&
                FindControl<Label>(dialog, "历史补价 · 5 Token") != null,
                "the estimate dialog shows the reconciled amounts in both currencies");
        }
    }

    private static string HoverQuotaChart(UsageHistoryForm form, Control chart, DateTime at, DateTime end, TimeSpan duration)
    {
        RectangleF plot = (RectangleF)chart.GetType().GetProperty("Plot").GetValue(chart, null);
        double fraction = (at - (end - duration)).TotalSeconds / duration.TotalSeconds;
        int x = (int)Math.Floor((plot.Left + plot.Width * fraction) * form.DpiScaleFactor);
        int y = (int)Math.Round((plot.Top + plot.Height / 2f) * form.DpiScaleFactor);
        typeof(Control).GetMethod("OnMouseMove", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(chart, new object[] { new MouseEventArgs(MouseButtons.None, 0, x, y, 0) });
        return ReadHistoryField<string>(form, "quotaHoverText");
    }

    private static T ReadHistoryField<T>(UsageHistoryForm form, string name)
    {
        return (T)typeof(UsageHistoryForm).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
    }

    private static void VerifyTokenLegendFilter(UsageHistoryForm form)
    {
        Control chart = form.Controls.Find("DailyTokenHistoryChart", true)[0];
        RoundedButton subagent = FindControl<RoundedButton>(form, "子智能体");
        Color official = UiTheme.IsDark ? Color.FromArgb(148, 153, 166) : Color.FromArgb(157, 164, 178);
        Color conversation = Color.FromArgb(48, 126, 232);
        Color subagentColor = Color.FromArgb(241, 142, 64);
        using (Bitmap all = new Bitmap(chart.Width, chart.Height))
        using (Bitmap filtered = new Bitmap(chart.Width, chart.Height))
        {
            chart.DrawToBitmap(all, new Rectangle(Point.Empty, all.Size));
            subagent.PerformClick();
            chart.DrawToBitmap(filtered, new Rectangle(Point.Empty, filtered.Size));
            int officialPixels = CountChartColor(all, official);
            AssertEqual(true, officialPixels > 0 && officialPixels == CountChartColor(filtered, official),
                "category filtering keeps the official bars and their scale");
            AssertEqual(true, CountChartColor(all, conversation) > 0 && CountChartColor(filtered, conversation) == 0 &&
                CountChartColor(filtered, subagentColor) > 0, "only the selected local category is painted");
        }
        AssertEqual(true, FindControl<Label>(form, "官方 50M   ·   本机子智能体 35M").Visible &&
            subagent.BackColor == UiColors.Selection, "the filtered chart labels its subtotal and selected category");
        subagent.PerformClick();
        AssertEqual(true, FindControl<Label>(form, "官方 50M   ·   本机 126M").Visible &&
            subagent.BackColor == UiColors.Surface, "clicking the active category again restores the full chart");
    }

    private static int CountChartColor(Bitmap image, Color color)
    {
        int count = 0;
        int argb = color.ToArgb();
        for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
                if (image.GetPixel(x, y).ToArgb() == argb) count++;
        return count;
    }

    private static void VerifyPetForm()
    {
        using (PetForm form = new PetForm())
        {
            AssertEqual(false, form.TopMost,
                "pet form is not forced above other apps by default");
            form.SetAlwaysOnTop(true);
            AssertEqual(true, form.TopMost,
                "pet form honors the optional topmost setting");
            form.SetAlwaysOnTop(false);
            Size designSize = form.ClientSize;
            AssertEqual(new Size(220, 310), designSize,
                "compact pet form reserves space for the bubble and hint");

            form.ApplyDpiForTesting(144);
            AssertEqual(new Size(330, 465), form.ClientSize,
                "pet form scales to 150 percent");

            form.ApplyDpiForTesting(96);
            AssertEqual(designSize, form.ClientSize,
                "pet form returns exactly to 100 percent");

            form.SetScalePercent(75);
            AssertEqual(new Size(165, 233), form.ClientSize,
                "pet form supports a 75 percent custom size");
            form.ApplyDpiForTesting(144);
            AssertEqual(new Size(248, 349), form.ClientSize,
                "custom pet size combines with 150 percent display DPI");
            form.SetScalePercent(137);
            AssertEqual(new Size(452, 637), form.ClientSize,
                "arbitrary pet size remains correct at 150 percent DPI");
            form.ApplyDpiForTesting(96);
            AssertEqual(new Size(301, 425), form.ClientSize,
                "arbitrary pet size returns correctly to 100 percent DPI");
        }
    }

    private static void VerifyPetSizeDialog()
    {
        using (PetSizeDialog form = new PetSizeDialog(137))
        {
            AssertEqual(false, form.TopMost,
                "custom size dialog is not forced above other apps");
            AssertEqual(137, form.SelectedPercent,
                "custom size dialog keeps the requested percentage");
            form.ApplyDpiForTesting(144);
            AssertEqual(new Size(480, 264), form.ClientSize,
                "custom size dialog scales to 150 percent");
        }
    }

    private static void VerifyAboutForm()
    {
        using (AboutForm form = new AboutForm())
        {
            AssertEqual(false, form.TopMost,
                "about form is not forced above other apps");
            Size designSize = form.ClientSize;
            AssertEqual(new Size(390, 396), designSize,
                "about form uses the expected design size");
            AssertEqual("产品构思、用量展示与交互思路",
                AboutForm.OpenUsageCredit,
                "about form credits OpenUsage ideas");
            AssertEqual("鲸鱼娘形象 · ZipZipPipe",
                AboutForm.CharacterCredit,
                "about form credits the character artist");

            form.ApplyDpiForTesting(144);
            AssertEqual(new Size(585, 594), form.ClientSize,
                "about form scales to 150 percent");

            form.ApplyDpiForTesting(96);
            AssertEqual(designSize, form.ClientSize,
                "about form returns exactly to 100 percent");

            AssertEqual((string)null, form.ExecutableSha256,
                "constructing the about form does not read the executable");
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-10000, -10000);
            form.Opacity = 0d;
            form.Show();
            var checksumWait = System.Diagnostics.Stopwatch.StartNew();
            while (form.ExecutableSha256 == null && checksumWait.ElapsedMilliseconds < 3000)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(5);
            }
            AssertEqual(ExecutableIntegrity.ComputeSha256(Application.ExecutablePath), form.ExecutableSha256,
                "the about window shows the actual executable checksum after the asynchronous read");
            LinkLabel hash = FindControl<LinkLabel>(form, "复制 SHA-256");
            LinkLabel openUsage = FindControl<LinkLabel>(form, "OpenUsage");
            LinkLabel clawd = FindControl<LinkLabel>(form, "Clawd 动画 · Clawd Tank");
            AssertEqual(true, hash != null && hash.Enabled && openUsage != null && clawd != null,
                "about form enables its checksum link after loading and retains the credit links");
            form.Hide();

            UsageThemeMode original = UiTheme.Mode;
            try
            {
                foreach (int dpi in new[] { 96, 120, 144, 192 })
                {
                    form.Show();
                    form.ApplyDpiForTesting(dpi);
                    foreach (UsageThemeMode theme in new[] { UsageThemeMode.Light, UsageThemeMode.Dark })
                    {
                        UiTheme.SetMode(theme);
                        form.Hide();
                        form.Show();
                        AssertEqual(true, !form.IsGlassBackdropActive && hash.Visible && openUsage.Visible && clawd.Visible &&
                            CornersMatch(hash, UiColors.Surface) && CornersMatch(openUsage, UiColors.Surface) &&
                            CornersMatch(clawd, UiColors.Background),
                            "about form repaints the three link backgrounds after reopening in " + theme + " at " + dpi + " DPI");
                    }
                    form.Hide();
                }
            }
            finally { UiTheme.SetMode(original); }
        }

        var delayedHash = new System.Threading.Tasks.TaskCompletionSource<string>();
        System.Threading.CancellationToken cancellation = System.Threading.CancellationToken.None;
        using (AboutForm form = new AboutForm(delegate(string path, System.Threading.CancellationToken token)
        {
            cancellation = token;
            return delayedHash.Task;
        }))
        {
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-10000, -10000);
            form.Opacity = 0d;
            form.Show();
            var loading = form.LoadSha256ForTestingAsync();
            AssertEqual(true, form.Visible && !loading.IsCompleted && !form.HashCopyEnabledForTesting,
                "the about window is visible before its checksum can be copied");
            form.Dispose();
            delayedHash.SetResult(new string('A', 64));
            var closedWait = System.Diagnostics.Stopwatch.StartNew();
            while (!loading.IsCompleted && closedWait.ElapsedMilliseconds < 3000)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(5);
            }
            AssertEqual(true, cancellation.IsCancellationRequested && loading.Status ==
                System.Threading.Tasks.TaskStatus.RanToCompletion && form.ExecutableSha256 == null,
                "closing the about window cancels the read and discards its late checksum");
        }
    }

    private static void VerifySettingsForm()
    {
        SettingsSelection initial = new SettingsSelection
        {
            DisplayMode = UsageDisplayMode.Pet,
            PetAppearance = PetAppearance.WhaleMaid,
            PetUsageDisplayMode = PetUsageDisplayMode.Used,
            PetScalePercent = 100,
            PetAlwaysOnTop = false,
            StartupEnabled = false
        };
        using (SettingsForm form = new SettingsForm(initial, delegate
        {
            return System.Threading.Tasks.Task.FromResult(new DiagnosticsSnapshot
            {
                GeneratedAtUtc = DateTime.UtcNow,
                AppVersion = "v2.0.0",
                OperatingSystem = "Windows QA",
                ProcessArchitecture = "64 位",
                DisplayCount = 1,
                CurrentDpi = 96,
                DisplayMode = "桌宠模式",
                PetAppearance = "鲸鱼娘趴趴",
                PetUsageMode = "显示已用百分比",
                PetScalePercent = 100,
                CodexStatus = "未找到本地组件",
                UsageStatus = "尚未读取",
                PriceCoverage = "尚无本地统计"
            });
        }))
        {
            AssertEqual(false, form.TopMost,
                "settings form is not forced above other apps");
            AssertEqual(new Size(560, 530), form.ClientSize,
                "settings form uses the expected design size");
            form.ApplyDpiForTesting(144);
            AssertEqual(new Size(840, 795), form.ClientSize,
                "settings form scales to 150 percent");
            form.ApplyDpiForTesting(192);
            AssertEqual(new Size(1120, 1060), form.ClientSize,
                "settings form scales to 200 percent");
            form.ApplyDpiForTesting(96);
            AssertEqual(new Size(560, 530), form.ClientSize,
                "settings form returns exactly to 100 percent");

            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-10000, -10000);
            form.Opacity = 0d;
            form.PrepareForDisplay();
            ModernNumberControl scale = FindControl<ModernNumberControl>(form);
            Button testConnection = FindControl<Button>(form, "测试连接");
            UsageThemeMode original = UiTheme.Mode;
            try
            {
                foreach (UsageThemeMode theme in new[] { UsageThemeMode.Light, UsageThemeMode.Dark })
                {
                    foreach (int dpi in new[] { 96, 120, 144, 192 })
                    {
                        form.Show();
                        UiTheme.SetMode(theme);
                        form.ApplyDpiForTesting(dpi);
                        form.ShowDiagnosticsForTesting();
                        form.ShowDiagnosticsDetailsForTesting(true);
                        form.Hide();
                        form.ShowGeneralSettings();
                        form.Show();
                        form.ApplyDpiForTesting(dpi);
                        using (Bitmap frame = new Bitmap(form.Width, form.Height))
                            form.DrawToBitmap(frame, new Rectangle(Point.Empty, frame.Size));
                        AssertEqual(true, !form.DiagnosticsPageVisibleForTesting && !testConnection.Visible && scale.Visible &&
                            scale.Value == initial.PetScalePercent && form.VisibleControlsReadyForTesting,
                            "settings redraws the general page after reopening in " + theme + " at " + dpi + " DPI");
                        form.Hide();
                    }
                }
            }
            finally { UiTheme.SetMode(original); }
        }
    }

    private static void VerifySharedFonts()
    {
        using (Font shared = new Font("Segoe UI", 10f))
        using (NativeFontForm form = new NativeFontForm(shared))
        {
            IntPtr unused = form.Handle;
            for (int pass = 0; pass < 4; pass++)
            {
                foreach (int dpi in new[] { 96, 144, 192, 96 })
                {
                    form.ApplyDpiForTesting(dpi);
                    using (Bitmap bitmap = new Bitmap(form.Width, form.Height))
                    {
                        form.DrawToBitmap(bitmap,
                            new Rectangle(Point.Empty, bitmap.Size));
                    }
                }
            }
            AssertEqual(true, shared.GetHeight() > 0,
                "repeated DPI changes do not dispose a shared input font");
            form.ApplyDpiForTesting(144);
            AssertEqual(true, Math.Abs(form.Input.Font.SizeInPoints -
                10f * 144f / DpiNative.GetSystemDpi()) < 0.1f,
                "native dropdown font follows monitor DPI");
        }
    }

    private static void VerifyAccessibleButtons()
    {
        using (GlyphButtonControl button = new GlyphButtonControl("测试操作", false))
        {
            int clicks = 0;
            button.Click += delegate { clicks++; };
            button.AccessibilityObject.DoDefaultAction();
            Application.DoEvents();
            AssertEqual(1, clicks, "accessible button action invokes its command");
            button.Enabled = false;
            button.AccessibilityObject.DoDefaultAction();
            Application.DoEvents();
            AssertEqual(1, clicks, "disabled button ignores accessible invocation");
            AssertEqual(true, button.TabStop, "toolbar buttons support keyboard navigation");
        }
    }

    private static void VerifyThemeChanges()
    {
        UsageThemeMode original = UiTheme.Mode;
        try
        {
            UiTheme.SetMode(UsageThemeMode.Light);
            using (MainForm form = new MainForm())
            using (SettingsForm settings = new SettingsForm(null, null))
            {
                Color day = form.BackColor;
                for (int pass = 0; pass < 3; pass++)
                {
                    UiTheme.SetMode(UsageThemeMode.Dark);
                    AssertEqual(UiColors.Background, form.BackColor,
                        "existing main window follows dark theme");
                    AssertEqual(UiColors.Background, settings.BackColor,
                        "existing settings window follows dark theme");
                    GlassQuotaHeroCard heroCard = FindControl<GlassQuotaHeroCard>(form);
                    using (Bitmap bitmap = new Bitmap(heroCard.Width, heroCard.Height))
                    {
                        heroCard.DrawToBitmap(bitmap, heroCard.ClientRectangle);
                        Color darkSample = bitmap.GetPixel(heroCard.Width - Scale(12, form.DpiScaleFactor), Scale(12, form.DpiScaleFactor));
                        AssertEqual(true, darkSample.R < 55 && darkSample.G < 55 && darkSample.B < 65,
                            "quota glass bento card uses the dark smoked glass surface palette");
                    }
                    UiTheme.SetMode(UsageThemeMode.Light);
                    AssertEqual(day, form.BackColor,
                        "switching back restores the original light palette");
                }
            }
            UiTheme.SetMode(UsageThemeMode.Light);
            UiTheme.UpdateSystemTheme(true);
            AssertEqual(false, UiTheme.IsDark, "fixed light theme ignores a dark system");
            UiTheme.SetMode(UsageThemeMode.Dark);
            UiTheme.UpdateSystemTheme(false);
            AssertEqual(true, UiTheme.IsDark, "fixed dark theme ignores a light system");
            UiTheme.SetMode(UsageThemeMode.System);
            UiTheme.UpdateSystemTheme(true);
            AssertEqual(true, UiTheme.IsDark, "system theme tracks dark mode changes");
            UiTheme.UpdateSystemTheme(false);
            AssertEqual(false, UiTheme.IsDark, "system theme tracks light mode changes");
        }
        finally { UiTheme.SetMode(original); }
    }

    private static void VerifyRoundedRepaint()
    {
        UsageThemeMode previous = UiTheme.Mode;
        try
        {
            UiTheme.SetMode(UsageThemeMode.Dark);
            using (MainForm form = new MainForm())
            using (SettingsForm settings = new SettingsForm(null, null))
            {
                form.ShowInTaskbar = settings.ShowInTaskbar = false;
                form.Opacity = settings.Opacity = 0d;
                form.Show();
                settings.Show();
                UsageSourceButton source = FindControl<UsageSourceButton>(form, "Codex");
                RoundedButton settingsTab = FindControl<RoundedButton>(settings, "常规设置");
                ModernSelectControl selector = FindControl<ModernSelectControl>(settings);
                ModernNumberControl size = FindControl<ModernNumberControl>(settings);
                foreach (UsageThemeMode theme in new[] { UsageThemeMode.Dark, UsageThemeMode.Light })
                {
                    UiTheme.SetMode(theme);
                    UiColors.GlassShellTintOverrideForTesting = UiColors.Sidebar;
                    try
                    {
                        Color navBackdrop = settings.IsGlassBackdropActive ? UiColors.GlassShellTint : UiColors.Sidebar;
                        Color fieldBackdrop = settings.IsGlassBackdropActive ? UiDrawing.CompositeGlassCardFill() : UiColors.Surface;
                        foreach (int dpi in new[] { 96, 144, 192 })
                        {
                            form.ApplyDpiForTesting(dpi);
                            settings.ApplyDpiForTesting(dpi);
                            string context = " at DPI " + dpi + " in " + theme;
                            AssertEqual(true, BackgroundPaintingEnabled(source) && BackgroundPaintingEnabled(settingsTab),
                                "WinForms repaints the border outside rounded buttons" + context);
                            AssertEqual(true, CornersMatch(settingsTab, navBackdrop) &&
                                CornersMatch(selector, fieldBackdrop) && CornersMatch(size, fieldBackdrop),
                                "selected nav buttons and settings fields match their surrounding surfaces" + context);

                            source.Selected = false;
                            SetHovered(source, true);
                            SetHovered(settingsTab, true);
                            AssertEqual(true, CornersMatch(settingsTab, navBackdrop),
                                "hover tiles stay within their rounded outline" + context);
                            SetHovered(source, false);
                            SetHovered(settingsTab, false);
                            source.Selected = true;
                        }
                    }
                    finally { UiColors.GlassShellTintOverrideForTesting = null; }
                }
            }
        }
        finally { UiTheme.SetMode(previous); }
    }

    private static bool BackgroundPaintingEnabled(Control control)
    {
        MethodInfo getStyle = typeof(Control).GetMethod("GetStyle", BindingFlags.Instance | BindingFlags.NonPublic);
        return !(bool)getStyle.Invoke(control, new object[] { ControlStyles.Opaque });
    }

    private static void SetHovered(Control control, bool hovered)
    {
        MethodInfo handler = control.GetType().GetMethod(hovered ? "OnMouseEnter" : "OnMouseLeave",
            BindingFlags.Instance | BindingFlags.NonPublic);
        handler.Invoke(control, new object[] { EventArgs.Empty });
    }

    private static void VerifySpringMotion()
    {
        SpringFloat spring = new SpringFloat(0f, 320f, 30f);
        spring.Target = 100f;
        bool running = true;
        for (int frame = 0; frame < 120 && running; frame++)
            running = spring.Step(1f / 60f);
        AssertEqual(false, running, "spring physics settles cleanly within 2 seconds");
        AssertEqual(100f, spring.Value, "settled spring lands exactly on target");
        AssertEqual(0f, spring.Velocity, "settled spring clears velocity for zero idle drift");

        SpringFloat clamped = new SpringFloat(0f, 380f, 34f);
        clamped.Target = 50f;
        clamped.Step(0.5f);
        AssertEqual(true, !float.IsNaN(clamped.Value) && !float.IsInfinity(clamped.Value) &&
            clamped.Value > 0f && clamped.Value < 100f,
            "spring physics substeps large frame deltas without blowing up");

        using (Control dummy = new Control())
        using (AnimatedSegmentChrome dockChrome = new AnimatedSegmentChrome(dummy, null, 220f, 24f))
        {
            dockChrome.SetTargetExternal(3f, 112f, true);
            dockChrome.SetTargetExternal(83f, 112f, false);
            bool midMoving = dockChrome.StepExternal(0.08f);
            float midX = dockChrome.CurrentThumb(2, 30).X;
            AssertEqual(true, midMoving && midX > 8f && midX < 78f,
                "dock segment pill glides smoothly through intermediate positions");
            for (int f = 0; f < 180 && midMoving; f++) midMoving = dockChrome.StepExternal(1f / 60f);
            AssertEqual(false, midMoving, "dock segment pill settles cleanly");
            AssertEqual(83f, dockChrome.CurrentThumb(2, 30).X, "dock segment pill lands on exact target X");
        }

        using (UsageActivityControl live = new UsageActivityControl())
        {
            live.SetPeriod(UsageChartPeriod.LiveTps);
            DateTime t0 = new DateTime(2026, 12, 2, 6, 0, 0, DateTimeKind.Utc);
            live.AddLiveTps(t0, 12);
            DateTime prev = live.LiveDisplayUtcForTesting;
            bool monotonic = true;
            for (int f = 0; f < 60; f++)
            {
                live.AdvanceLiveClock(1f / 120f);
                DateTime cur = live.LiveDisplayUtcForTesting;
                if (cur < prev) monotonic = false;
                prev = cur;
            }
            AssertEqual(true, monotonic && prev > t0,
                "live TPS virtual clock glides monotonically forward across high-refresh frames");
            double advanced = (prev - t0).TotalSeconds;
            AssertEqual(true, advanced > 0.35 && advanced < 0.65,
                "live TPS virtual clock smoothly tracks wall-clock progression");
        }

        using (MainForm form = new MainForm())
        {
            form.Opacity = 0d;
            form.Show();
            AssertEqual(false, UiMotion.ShouldAnimate(form), "zero-opacity test forms stay deterministic");
            GlassQuotaHeroCard heroCard = FindControl<GlassQuotaHeroCard>(form);
            UsageActivityControl activity = FindControl<UsageActivityControl>(form);
            AdditionalUsagePanel panel = FindControl<AdditionalUsagePanel>(form);
            heroCard.ReplayEntrance();
            activity.ReplayReveal();
            panel.ReplayEntrance();
            form.Hide();
            form.Opacity = 1d;
            form.Location = new Point(-10000, -10000);
            form.Show();
            AssertEqual(false, UiMotion.ShouldAnimate(form), "off-screen render previews stay deterministic");
            form.Hide();
        }

        AssertEqual(true, UiMotionHub.QueryDisplayRefreshHz(null) >= 60,
            "motion hub queries uncapped native display refresh rate");
        SpringFloat highHz = new SpringFloat(0f, 380f, 34f, 0.12f);
        highHz.Target = 100f;
        bool highRunning = true;
        for (int f = 0; f < 300 && highRunning; f++) highRunning = highHz.Step(1f / 300f);
        AssertEqual(false, highRunning, "spring physics settles cleanly at 300Hz frame intervals");
        AssertEqual(100f, highHz.Value, "300Hz spring lands cleanly on target");
    }

    private static void VerifyGdiPathSafety()
    {
        DateTime endUtc = new DateTime(2026, 12, 2, 14, 30, 0, DateTimeKind.Utc);
        List<QuotaHistorySample> clustered = new List<QuotaHistorySample>
        {
            new QuotaHistorySample { AtUtc = endUtc.AddMinutes(-30), SessionUsedPercent = 24, WeeklyUsedPercent = 7 },
            new QuotaHistorySample { AtUtc = endUtc.AddMinutes(-20), SessionUsedPercent = 26, WeeklyUsedPercent = 7 },
            new QuotaHistorySample { AtUtc = endUtc.AddMinutes(-20).AddMilliseconds(200), SessionUsedPercent = 27, WeeklyUsedPercent = 7 },
            new QuotaHistorySample { AtUtc = endUtc.AddMinutes(-20).AddMilliseconds(500), SessionUsedPercent = 28, WeeklyUsedPercent = 7 },
            new QuotaHistorySample { AtUtc = endUtc.AddMinutes(-20).AddMilliseconds(900), SessionUsedPercent = 29, WeeklyUsedPercent = 7 },
            new QuotaHistorySample { AtUtc = endUtc.AddMinutes(-10), SessionUsedPercent = 0, WeeklyUsedPercent = 7 },
            new QuotaHistorySample { AtUtc = endUtc.AddMinutes(-10).AddMilliseconds(100), SessionUsedPercent = 0, WeeklyUsedPercent = 7 },
            new QuotaHistorySample { AtUtc = endUtc.AddMinutes(-10).AddMilliseconds(300), SessionUsedPercent = 0, WeeklyUsedPercent = 7 },
            new QuotaHistorySample { AtUtc = endUtc, SessionUsedPercent = 0, WeeklyUsedPercent = 7 }
        };

        using (MainForm form = new MainForm())
        {
            form.Opacity = 0d;
            form.Show();
            FindControl<GlyphButtonControl>(form, "TPS").PerformClick();
            UsageActivityControl chart = FindControl<UsageActivityControl>(form);
            bool renderedCleanly = true;
            try
            {
                foreach (int dpi in new[] { 96, 144, 192 })
                {
                    form.ApplyDpiForTesting(dpi);
                    foreach (UsageChartPeriod period in new[] { UsageChartPeriod.WeeklyQuota, UsageChartPeriod.SessionQuota })
                    {
                        chart.SetPeriod(period);
                        chart.SetQuotaHistory(clustered, endUtc);
                        using (Bitmap canvas = new Bitmap(Math.Max(1, chart.Width), Math.Max(1, chart.Height)))
                            chart.DrawToBitmap(canvas, chart.ClientRectangle);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("GDI spline paint failed: " + ex);
                renderedCleanly = false;
            }
            AssertEqual(true, renderedCleanly,
                "clustered sub-second quota samples render on 5h and 7d charts without GDI+ OutOfMemoryException");
            form.Hide();
        }

        bool roundedSafe = true;
        try
        {
            using (Bitmap bmp = new Bitmap(64, 64))
            using (Graphics g = Graphics.FromImage(bmp))
            using (SolidBrush brush = new SolidBrush(Color.SteelBlue))
            using (Pen pen = new Pen(Color.SteelBlue, 1.5f))
            {
                RectangleF[] floatCases =
                {
                    new RectangleF(10f, 10f, 0f, 10f),
                    new RectangleF(10f, 10f, 0.4f, 0.4f),
                    new RectangleF(10f, 10f, 0.8f, 12f),
                    new RectangleF(10f, 10f, 4.5f, 4.5f),
                    new RectangleF(float.NaN, 10f, 10f, 10f)
                };
                foreach (RectangleF rect in floatCases)
                {
                    using (System.Drawing.Drawing2D.GraphicsPath p = UiDrawing.RoundedRectangleF(rect, 6f))
                    {
                        if (p.PointCount >= 2)
                        {
                            g.FillPath(brush, p);
                            g.DrawPath(pen, p);
                        }
                    }
                }
                Rectangle[] intCases =
                {
                    new Rectangle(10, 10, 0, 10),
                    new Rectangle(10, 10, 1, 1),
                    new Rectangle(10, 10, 1, 12),
                    new Rectangle(10, 10, 2, 2)
                };
                foreach (Rectangle rect in intCases)
                {
                    using (System.Drawing.Drawing2D.GraphicsPath p = UiDrawing.RoundedRectangle(rect, 6))
                    {
                        if (p.PointCount >= 2)
                        {
                            g.FillPath(brush, p);
                            g.DrawPath(pen, p);
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("GDI rounded path failed: " + ex);
            roundedSafe = false;
        }
        AssertEqual(true, roundedSafe,
            "UiDrawing rounded paths handle sub-pixel, zero-size, and NaN bounds safely without GDI+ errors");
    }

    private static bool CornersMatch(Control control, Color backdrop)
    {
        using (Bitmap bitmap = new Bitmap(control.Width, control.Height))
        {
            control.DrawToBitmap(bitmap, control.ClientRectangle);
            Color topLeft = bitmap.GetPixel(0, 0);
            Color topRight = bitmap.GetPixel(bitmap.Width - 1, 0);
            Color bottomLeft = bitmap.GetPixel(0, bitmap.Height - 1);
            Color bottomRight = bitmap.GetPixel(bitmap.Width - 1, bitmap.Height - 1);
            bool matches = topLeft.ToArgb() == backdrop.ToArgb() && topRight.ToArgb() == backdrop.ToArgb() &&
                bottomLeft.ToArgb() == backdrop.ToArgb() && bottomRight.ToArgb() == backdrop.ToArgb();
            if (!matches) Console.WriteLine("Corners {0} {1}: {2:X8} {3:X8} {4:X8} {5:X8}; expected {6:X8}",
                control.GetType().Name, control.Size, topLeft.ToArgb(), topRight.ToArgb(), bottomLeft.ToArgb(), bottomRight.ToArgb(), backdrop.ToArgb());
            return matches;
        }
    }

    private sealed class NativeFontForm : DpiAwareForm
    {
        public readonly ComboBox Input;

        public NativeFontForm(Font shared)
        {
            ClientSize = new Size(400, 200);
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            Controls.Add(new Label { Font = shared, Text = "Shared A",
                Location = new Point(10, 10), Size = new Size(120, 24) });
            Controls.Add(new Label { Font = shared, Text = "Shared B",
                Location = new Point(150, 10), Size = new Size(120, 24) });
            Input = new ComboBox { Font = shared,
                Location = new Point(10, 50), Size = new Size(170, 28) };
            Input.Items.Add("Native dropdown");
            Input.SelectedIndex = 0;
            Controls.Add(Input);
            Controls.Add(new NumericUpDown { Font = shared,
                Location = new Point(200, 50), Size = new Size(100, 28) });
            Controls.Add(new Button { Font = shared, Text = "Native button",
                Location = new Point(10, 100), Size = new Size(160, 32) });
            InitializeDpiLayout();
        }
    }

    private static IEnumerable<Control> AllControls(Control root)
    {
        foreach (Control control in root.Controls)
        {
            yield return control;
            if (control.HasChildren)
            {
                foreach (Control child in AllControls(control))
                    yield return child;
            }
        }
    }

    private static T FindControl<T>(Control root, string text = null) where T : Control
    {
        foreach (Control control in root.Controls)
        {
            T match = control as T;
            if (match != null && (text == null || match.Text == text))
            {
                return match;
            }
            if (control.HasChildren)
            {
                match = FindControl<T>(control, text);
                if (match != null)
                {
                    return match;
                }
            }
        }
        return null;
    }

    private static int Scale(int value, float factor)
    {
        return (int)Math.Round(value * factor,
            MidpointRounding.AwayFromZero);
    }

    private static void AssertEqual<T>(T expected, T actual, string name)
    {
        if (object.Equals(expected, actual))
        {
            Console.WriteLine("PASS " + name);
            return;
        }

        failures++;
        Console.Error.WriteLine("FAIL " + name +
            " expected=" + expected + " actual=" + actual);
    }
}
