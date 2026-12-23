using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using UsagePeek;

internal static class RenderQa
{
    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

    [DllImport("user32.dll")]
    private static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();
    [STAThread]
    private static void Main(string[] args)
    {
        string output = args.Length > 0 ? args[0] : "preview.png";
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        string mode = args.Length > 1 ? args[1] : string.Empty;
        bool dark = mode.EndsWith("-dark", StringComparison.OrdinalIgnoreCase);
        if (dark) mode = mode.Substring(0, mode.Length - 5);
        UiTheme.SetMode(dark ? UsageThemeMode.Dark : UsageThemeMode.Light);
        int dpi = args.Length > 2 ? int.Parse(args[2]) : 0;
        if (string.Equals(mode, "pet-clawd", StringComparison.OrdinalIgnoreCase))
        {
            RenderClawdPreview(output, dpi);
            return;
        }
        if (string.Equals(mode, "pet-clawd-nervous-directions", StringComparison.OrdinalIgnoreCase))
        {
            RenderClawdNervousDirections(output, dpi);
            return;
        }
        bool settings = string.Equals(mode, "settings",
            StringComparison.OrdinalIgnoreCase) ||
            mode.StartsWith("diagnostics", StringComparison.OrdinalIgnoreCase);
        if (settings)
        {
            SettingsSelection selection = new SettingsSelection
            {
                DisplayMode = UsageDisplayMode.Pet,
                PetAppearance = PetAppearance.WhaleMaid,
                PetUsageDisplayMode = PetUsageDisplayMode.Remaining,
                PetScalePercent = 110,
                PetAlwaysOnTop = false,
                StartupEnabled = true,
                ThemeMode = UiTheme.Mode
            };
            using (SettingsForm settingsForm = new SettingsForm(
                selection, delegate { return System.Threading.Tasks.Task.FromResult(CreateDiagnosticsPreview(mode)); }))
            {
                if (mode.StartsWith("diagnostics", StringComparison.OrdinalIgnoreCase))
                {
                    settingsForm.ShowDiagnosticsForTesting();
                    if (string.Equals(mode, "diagnostics-details", StringComparison.OrdinalIgnoreCase))
                        settingsForm.ShowDiagnosticsDetailsForTesting(true);
                }
                Render(settingsForm, output, dpi);
            }
            return;
        }

        bool quotaAnimation = mode.StartsWith("pet-quota-", StringComparison.OrdinalIgnoreCase) ||
            mode.StartsWith("pet-pro-quota-", StringComparison.OrdinalIgnoreCase);
        bool pet = quotaAnimation || string.Equals(mode, "pet", StringComparison.OrdinalIgnoreCase) ||
            mode.StartsWith("pet-chatgpt", StringComparison.OrdinalIgnoreCase) ||
            mode.StartsWith("pet-claude", StringComparison.OrdinalIgnoreCase) ||
            mode.StartsWith("pet-milk-frog", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(mode, "pet-phoebe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(mode, "pet-pro", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(mode, "pet-remaining", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(mode, "pet-small", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(mode, "pet-rua", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(mode, "pet-rua-whale", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(mode, "pet-nervous", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(mode, "pet-happy", StringComparison.OrdinalIgnoreCase);
        if (pet)
        {
            using (PetForm petForm = new PetForm())
            {
                if (string.Equals(mode, "pet-phoebe",
                    StringComparison.OrdinalIgnoreCase))
                {
                    petForm.SetAppearance(PetAppearance.PhoebeChibi);
                }
                if (string.Equals(mode, "pet-remaining",
                    StringComparison.OrdinalIgnoreCase))
                {
                    petForm.SetUsageDisplayMode(
                        PetUsageDisplayMode.Remaining);
                }
                if (string.Equals(mode, "pet-small",
                    StringComparison.OrdinalIgnoreCase))
                {
                    petForm.SetScalePercent(50);
                }
                if (string.Equals(mode, "pet-rua",
                    StringComparison.OrdinalIgnoreCase))
                {
                    petForm.SetAppearance(PetAppearance.PhoebeChibi);
                    petForm.SetPettingProgressForTesting(0.15f);
                }
                if (string.Equals(mode, "pet-rua-whale",
                    StringComparison.OrdinalIgnoreCase))
                {
                    petForm.SetAppearance(PetAppearance.WhaleMaid);
                    petForm.SetPettingProgressForTesting(0.15f);
                }
                if (string.Equals(mode, "pet-nervous",
                    StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(mode, "pet-happy",
                    StringComparison.OrdinalIgnoreCase))
                {
                    petForm.SetAppearance(PetAppearance.PhoebeChibi);
                }
                if (mode.StartsWith("pet-chatgpt", StringComparison.OrdinalIgnoreCase))
                {
                    petForm.SetAppearance(PetAppearance.ChatGptGirl);
                    if (string.Equals(mode, "pet-chatgpt-rua",
                        StringComparison.OrdinalIgnoreCase))
                    {
                        petForm.SetPettingProgressForTesting(0.15f);
                    }
                }
                if (mode.StartsWith("pet-claude", StringComparison.OrdinalIgnoreCase) ||
                    mode.StartsWith("pet-milk-frog", StringComparison.OrdinalIgnoreCase))
                {
                    petForm.SetAppearance(mode.StartsWith("pet-claude",
                        StringComparison.OrdinalIgnoreCase)
                        ? PetAppearance.ClaudeGirl
                        : PetAppearance.MilkFrog);
                    if (mode.EndsWith("-rua", StringComparison.OrdinalIgnoreCase))
                    {
                        petForm.SetPettingProgressForTesting(0.15f);
                    }
                }
                bool pro = string.Equals(mode, "pet-pro",
                    StringComparison.OrdinalIgnoreCase) ||
                    mode.StartsWith("pet-pro-quota-", StringComparison.OrdinalIgnoreCase);
                petForm.SetUsage(new UsageSnapshot
                {
                    PlanType = pro ? "Pro" : "Plus",
                    Primary = new UsageWindowSnapshot
                    {
                        UsedPercent = pro ? 34 : mode.EndsWith("-nervous",
                            StringComparison.OrdinalIgnoreCase) ? 88 : 45,
                        WindowDurationMinutes = pro ? 10080 : 300,
                        ResetsAtUtc = pro
                            ? DateTime.UtcNow.AddDays(3).AddHours(9)
                            : DateTime.UtcNow.AddHours(2).AddMinutes(14)
                    },
                    Secondary = pro ? null : new UsageWindowSnapshot
                    {
                        UsedPercent = 34,
                        WindowDurationMinutes = 10080,
                        ResetsAtUtc = DateTime.UtcNow.AddDays(3).AddHours(9)
                    }
                });
                if (quotaAnimation)
                {
                    if (mode.EndsWith("-remaining", StringComparison.OrdinalIgnoreCase))
                        petForm.SetUsageDisplayMode(PetUsageDisplayMode.Remaining);
                    DateTime reset = DateTime.UtcNow.Date.AddDays(3).AddHours(9);
                    UsageSnapshot previous = CreateQuotaAnimationSnapshot(pro, 60, reset);
                    petForm.SetUsage(previous);
                    petForm.SetLiveUsage(previous);
                    double elapsed = args.Length > 3 ? double.Parse(args[3],
                        System.Globalization.CultureInfo.InvariantCulture) : 0.5d;
                    if (elapsed >= 0d)
                    {
                        petForm.SetLiveUsage(CreateQuotaAnimationSnapshot(pro,
                            mode.IndexOf("-down", StringComparison.OrdinalIgnoreCase) >= 0
                                ? 55 : 65, reset));
                        petForm.AdvanceUsageTransitionForTesting(elapsed);
                    }
                }
                if (mode.EndsWith("-happy", StringComparison.OrdinalIgnoreCase))
                {
                    petForm.SetMoodForTesting(PetMood.Happy, 0.45f);
                }
                if (mode.EndsWith("-walking", StringComparison.OrdinalIgnoreCase))
                {
                    for (int frame = 0; frame < 6; frame++)
                    {
                        petForm.AdvanceDesktopMotionForTesting(true,
                            new Point(1500, 400), new Rectangle(0, 0, 1920, 1080),
                            0.1d, false);
                    }
                }
                if (mode.EndsWith("-looking-left", StringComparison.OrdinalIgnoreCase))
                {
                    petForm.AdvanceDesktopMotionForTesting(false,
                        new Point(-1000, 200), new Rectangle(0, 0, 1920, 1080),
                        0.1d, false);
                }
                using (Bitmap petImage = petForm.RenderImageForTesting())
                {
                    petImage.Save(output, ImageFormat.Png);
                    Console.WriteLine("Pet preview: {0}x{1}",
                        petImage.Width, petImage.Height);
                }
            }
            return;
        }

        bool about = string.Equals(mode, "about",
            StringComparison.OrdinalIgnoreCase);
        if (about)
        {
            using (AboutForm aboutForm = new AboutForm())
            {
                Render(aboutForm, output, dpi);
            }
            return;
        }

        bool petSize = string.Equals(mode, "pet-size",
            StringComparison.OrdinalIgnoreCase);
        if (petSize)
        {
            using (PetSizeDialog sizeForm = new PetSizeDialog(137))
            {
                Render(sizeForm, output, dpi);
            }
            return;
        }

        if (string.Equals(mode, "breakdown", StringComparison.OrdinalIgnoreCase))
        {
            LocalUsageDay day = new LocalUsageDay();
            LocalConversationUsage conv = day.Add("gpt-5.6-sol", LocalUsageCategory.Conversation,
                14800000, "conv-1", "UsagePeek Liquid Glass 重构", DateTime.UtcNow.AddHours(-2), 11.24m);
            conv.AddSubagent("sub-1", "Codebase Researcher", 3200000);
            using (UsageBreakdownForm bd = UsageBreakdownForm.ForConversation(
                "UsagePeek Liquid Glass 重构", "今日", conv, new CurrencyDisplayState()))
            {
                Render(bd, output, dpi);
            }
            return;
        }

        bool isProGlass = string.Equals(mode, "pro-glass", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(mode, "pro-glass-cny", StringComparison.OrdinalIgnoreCase);
        UsageSnapshot snapshot = new UsageSnapshot();
        snapshot.ProviderId = "chatgpt-codex";
        snapshot.ProviderName = "ChatGPT / Codex";
        snapshot.PlanType = isProGlass ? "Pro 5x"
            : string.Equals(mode, "pro", StringComparison.OrdinalIgnoreCase) ? "Pro" : "Plus";
        snapshot.FetchedAtUtc = DateTime.UtcNow;
        snapshot.Primary = new UsageWindowSnapshot
        {
            Key = "primary",
            Label = "5 小时窗口",
            UsedPercent = 33,
            WindowDurationMinutes = 300,
            ResetsAtUtc = DateTime.UtcNow.AddHours(2).AddMinutes(14)
        };
        snapshot.Secondary = new UsageWindowSnapshot
        {
            Key = "secondary",
            Label = "7 天窗口",
            UsedPercent = isProGlass ? 3 : 66,
            WindowDurationMinutes = 10080,
            ResetsAtUtc = isProGlass ? DateTime.UtcNow.AddDays(6).AddHours(23).AddMinutes(40) : DateTime.UtcNow.AddDays(3).AddHours(9)
        };
        snapshot.HasCredits = false;
        snapshot.UnlimitedCredits = false;
        snapshot.CreditBalance = 0m;
        snapshot.RateLimitResetCreditsAvailable = isProGlass ? 2 : 1;
        snapshot.ResetCredits = new List<RateLimitResetCreditSnapshot>
        {
            new RateLimitResetCreditSnapshot
            {
                GrantedAtUtc = DateTime.UtcNow.AddDays(-14),
                ExpiresAtUtc = DateTime.UtcNow.AddDays(15).AddHours(9),
                Title = "Full reset"
            }
        };
        snapshot.LocalTokenUsage = new LocalTokenUsageSnapshot
        {
            FirstSeenAtUtc = DateTime.UtcNow.AddMonths(-7),
            Today = isProGlass ? Period(16900000, 8.45m) : PartialPeriod(13200000, 10900000, 8.59m),
            Yesterday = Period(6100000, 4.65m),
            Last30Days = isProGlass ? Period(2600000000L, 1300.68m) : Period(142400000, 83.03m),
            Lifetime = isProGlass ? Period(14300000000L, 6420.50m) : PartialPeriod(684200000, 659568800, 392.41m),
            ModelUsage = new List<ModelTokenUsageSnapshot>
            {
                Model("gpt-5.6-sol", 372204800, 54.4d),
                Model("gpt-6-astra", 171050000, 25.0d),
                Model("codex-auto-review", 68420000, 10.0d),
                Model("gpt-5.6-luna", 47894000, 7.0d),
                Model("future-model-without-price", 24631200, 3.6d, false)
            }
        };
        snapshot.AccountTokenUsage = new AccountTokenUsageSnapshot
        {
            LifetimeTokens = isProGlass ? 14300000000L : 829400000L,
            DailyTokens = new Dictionary<string, long>()
        };
        Random heatRng = new Random(20261205);
        for (int back = 195; back >= 0; back--)
        {
            double wave = Math.Sin(back * 0.14d) * 0.35d + 0.55d;
            double ramp = Math.Min(1.0d, (196 - back) / 140.0d);
            double roll = heatRng.NextDouble();
            if (roll < 0.22d + (1.0d - ramp) * 0.45d) continue;
            double peakBoost = roll > 0.93d ? 2.4d : roll > 0.80d ? 1.55d : 0.75d;
            long dayTokens = (long)(8000000d * wave * ramp * peakBoost * (0.45d + heatRng.NextDouble()));
            snapshot.AccountTokenUsage.DailyTokens[DateTime.Today.AddDays(-back).ToString("yyyy-MM-dd")] = dayTokens;
        }
        long?[] sampleDays = { 15300000, 28600000, 0, 37200000, null, 6100000, isProGlass ? 16900000L : 13200000L };
        for (int index = 0; index < sampleDays.Length; index++)
        {
            if (sampleDays[index].HasValue)
                snapshot.AccountTokenUsage.DailyTokens[DateTime.Today.AddDays(index - 6).ToString("yyyy-MM-dd")] = sampleDays[index].Value;
        }

        if (string.Equals(mode, "warning", StringComparison.OrdinalIgnoreCase))
        {
            snapshot.Primary.UsedPercent = 92;
            snapshot.Secondary.UsedPercent = 78;
        }
        if (string.Equals(mode, "exhausted", StringComparison.OrdinalIgnoreCase))
        {
            snapshot.Primary.UsedPercent = 100;
            snapshot.Secondary.UsedPercent = 100;
        }
        if (string.Equals(mode, "large-values", StringComparison.OrdinalIgnoreCase))
        {
            snapshot.AccountTokenUsage.LifetimeTokens = 12345678901234;
            snapshot.LocalTokenUsage.Lifetime.EstimatedCostUsd = 1234567.89m;
        }

        if (string.Equals(mode, "history", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(mode, "antigravity-history", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(mode, "claude-code-history", StringComparison.OrdinalIgnoreCase))
        {
            bool agHistory = string.Equals(mode, "antigravity-history", StringComparison.OrdinalIgnoreCase);
            bool ccHistory = string.Equals(mode, "claude-code-history", StringComparison.OrdinalIgnoreCase);
            Dictionary<DateTime, LocalUsageDay> days = new Dictionary<DateTime, LocalUsageDay>();
            for (int index = 0; index < sampleDays.Length; index++)
            {
                if (sampleDays[index].GetValueOrDefault() <= 0) continue;
                LocalUsageDay day = new LocalUsageDay();
                if (agHistory)
                {
                    day.Add("gemini-3-pro", LocalUsageCategory.Unknown, sampleDays[index].Value * 3 / 5);
                    day.Add("claude-sonnet-4-6", LocalUsageCategory.Unknown, sampleDays[index].Value * 2 / 5);
                }
                else if (ccHistory)
                {
                    DateTime at = DateTime.UtcNow.AddDays(index - 6);
                    LocalConversationUsage conv = day.Add("claude-opus-4-6", LocalUsageCategory.Conversation,
                        sampleDays[index].Value * 3 / 5, "cc-main", "Claude Code 重构与联调", at, 18.40m);
                    day.Add("claude-sonnet-4-6", LocalUsageCategory.Subagent,
                        sampleDays[index].Value * 2 / 5, "cc-main", "Claude Code 重构与联调", at.AddMinutes(10), 6.20m);
                    conv.AddSubagent("cc-sub-1", "Explore Subagent", sampleDays[index].Value * 2 / 5);
                }
                else
                {
                    day.Add("gpt-6-astra", LocalUsageCategory.Conversation, sampleDays[index].Value * 4 / 5);
                    day.Add("gpt-5.6-sol", LocalUsageCategory.Subagent, sampleDays[index].Value / 5);
                }
                days[DateTime.Today.AddDays(index - 6)] = day;
            }
            using (UsageHistoryForm history = new UsageHistoryForm(null))
            {
                if (agHistory)
                {
                    history.SetSource(UsageSource.Antigravity, AntigravityQuotaGroup.Gemini);
                    history.SetHistory(days, CreateMarketHistory(DateTime.UtcNow));
                    history.SetUsage(new UsageSnapshot { ProviderId = "antigravity", LocalTokenUsage = snapshot.LocalTokenUsage });
                }
                else if (ccHistory)
                {
                    history.SetSource(UsageSource.ClaudeCode);
                    history.SetHistory(days, CreateMarketHistory(DateTime.UtcNow));
                    history.SetUsage(new UsageSnapshot
                    {
                        ProviderId = "claude-code",
                        ProviderName = "Claude Code",
                        PlanType = "Max",
                        LocalTokenUsage = snapshot.LocalTokenUsage
                    });
                }
                else
                {
                    history.SetHistory(days, new List<QuotaHistorySample>());
                    history.SetUsage(snapshot);
                }
                Render(history, output, dpi);
            }
            return;
        }

        if (string.Equals(mode, "models-empty", StringComparison.OrdinalIgnoreCase))
        {
            snapshot.LocalTokenUsage.ModelUsage.Clear();
        }
        if (string.Equals(mode, "models-many", StringComparison.OrdinalIgnoreCase))
        {
            snapshot.LocalTokenUsage.ModelUsage.Clear();
            for (int index = 0; index < 20; index++)
            {
                snapshot.LocalTokenUsage.ModelUsage.Add(Model(
                    "preview-model-with-a-long-name-" + index, 1000000, 5d));
            }
        }
        bool models = mode.StartsWith("models", StringComparison.OrdinalIgnoreCase);
        if (models)
        {
            using (ModelUsageForm modelForm = new ModelUsageForm(snapshot))
            {
                Render(modelForm, output, dpi);
            }
            return;
        }

        using (MainForm form = new MainForm())
        {
            if (string.Equals(mode, "quota-overview", StringComparison.OrdinalIgnoreCase))
            {
                form.ShowOverview();
                form.SetOverviewSnapshotForTesting(CreateOverviewPreview(snapshot));
                Render(form, output, dpi);
                return;
            }

            bool quotaChart = mode.StartsWith("chart-", StringComparison.OrdinalIgnoreCase);
            bool liveChart = mode.StartsWith("live", StringComparison.OrdinalIgnoreCase);
            bool offline = string.Equals(mode, "offline",
                StringComparison.OrdinalIgnoreCase);
            if (offline)
            {
                form.ShowError("检测到 Codex Windows 桌面版，但其内置组件受 Windows 保护。");
            }
            else if (string.Equals(mode, "loading", StringComparison.OrdinalIgnoreCase))
            {
                form.SetLoading(true);
            }
            else
            {
                form.ShowSnapshot(snapshot,
                    string.Equals(mode, "stale", StringComparison.OrdinalIgnoreCase)
                        ? "UP-CX-006 连接 Codex 超时" : null);
            }
            if (!offline && (string.Equals(mode, "cny", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(mode, "pro-glass-cny", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(mode, "large-values", StringComparison.OrdinalIgnoreCase)))
            {
                form.SetCurrencyState(new CurrencyDisplayState
                {
                    ShowCny = true,
                    UsdToCnyRate = 6.7010m,
                    RateDateUtc = DateTime.UtcNow.Date
                });
            }
            if (mode.StartsWith("gemini-web", StringComparison.OrdinalIgnoreCase))
            {
                form.ShowSource(UsageSource.GeminiWeb);
                DateTime nowUtc = DateTime.UtcNow;
                if (string.Equals(mode, "gemini-web-empty", StringComparison.OrdinalIgnoreCase))
                {
                    form.SetGeminiWebPreviewForTesting(null, new List<QuotaHistorySample>(), nowUtc);
                }
                else if (string.Equals(mode, "gemini-web-low", StringComparison.OrdinalIgnoreCase))
                {
                    UsageSnapshot lowGw = new UsageSnapshot
                    {
                        ProviderId = "gemini-web",
                        ProviderName = "Gemini Web",
                        FetchedAtUtc = nowUtc.AddSeconds(-8),
                        Primary = new UsageWindowSnapshot
                        {
                            Key = "primary",
                            Label = "5 小时窗口",
                            WindowDurationMinutes = 300,
                            UsedPercent = 99,
                            RemainingPercentExact = 0.4m,
                            ResetsAtUtc = nowUtc.AddMinutes(28).AddSeconds(15)
                        },
                        Secondary = new UsageWindowSnapshot
                        {
                            Key = "secondary",
                            Label = "7 天窗口",
                            WindowDurationMinutes = 10080,
                            UsedPercent = 100,
                            RemainingPercentExact = 0m,
                            ResetsAtUtc = nowUtc.AddDays(2).AddHours(4)
                        }
                    };
                    form.SetGeminiWebPreviewForTesting(lowGw, CreateMarketHistory(nowUtc), nowUtc);
                }
                else
                {
                    UsageSnapshot gwQuota = new UsageSnapshot
                    {
                        ProviderId = "gemini-web",
                        ProviderName = "Gemini Web",
                        PlanType = "Google AI Pro",
                        FetchedAtUtc = nowUtc.AddSeconds(-15),
                        Primary = new UsageWindowSnapshot
                        {
                            Key = "primary",
                            Label = "5 小时窗口",
                            WindowDurationMinutes = 300,
                            UsedPercent = 24,
                            RemainingPercentExact = 76.5m,
                            ResetsAtUtc = nowUtc.AddHours(2).AddMinutes(18).AddSeconds(42)
                        },
                        Secondary = new UsageWindowSnapshot
                        {
                            Key = "secondary",
                            Label = "7 天窗口",
                            WindowDurationMinutes = 10080,
                            UsedPercent = 58,
                            RemainingPercentExact = 42.25m,
                            ResetsAtUtc = nowUtc.AddDays(4).AddHours(6).AddMinutes(12)
                        }
                    };
                    form.SetGeminiWebPreviewForTesting(gwQuota, CreateMarketHistory(nowUtc), nowUtc);
                    if (string.Equals(mode, "gemini-web-7d", StringComparison.OrdinalIgnoreCase))
                    {
                        AdditionalUsagePanel panel = FindByType<AdditionalUsagePanel>(form, null);
                        panel.SelectGwChartPeriod(UsageChartPeriod.WeeklyQuota);
                    }
                }
            }
            if (mode.StartsWith("antigravity", StringComparison.OrdinalIgnoreCase))
            {
                form.ShowSource(UsageSource.Antigravity);
                DateTime nowUtc = DateTime.UtcNow;
                bool missingMode = string.Equals(mode, "antigravity-missing", StringComparison.OrdinalIgnoreCase);
                SourceQuotaSnapshot agQuota = new SourceQuotaSnapshot
                {
                    ObservedAtUtc = nowUtc.AddSeconds(-18),
                    PlanType = missingMode ? null : "Pro",
                    PlanObservedAtUtc = missingMode ? (DateTime?)null : nowUtc.AddMinutes(-2),
                    Windows = new List<SourceQuotaWindow>
                    {
                        new SourceQuotaWindow
                        {
                            Name = AntigravityQuotaBuckets.GeminiFiveHours,
                            RemainingPercent = 82m,
                            ResetsAtUtc = nowUtc.AddHours(2).AddMinutes(13).AddSeconds(45)
                        },
                        new SourceQuotaWindow
                        {
                            Name = AntigravityQuotaBuckets.GeminiWeekly,
                            RemainingPercent = 64m,
                            ResetsAtUtc = nowUtc.AddDays(3).AddHours(8).AddMinutes(12).AddSeconds(4)
                        },
                        new SourceQuotaWindow
                        {
                            Name = AntigravityQuotaBuckets.ClaudeGptFiveHours,
                            RemainingPercent = missingMode ? (decimal?)null : 18m,
                            ResetsAtUtc = missingMode ? (DateTime?)null : nowUtc.AddMinutes(42).AddSeconds(19)
                        },
                        new SourceQuotaWindow
                        {
                            Name = AntigravityQuotaBuckets.ClaudeGptWeekly,
                            RemainingPercent = 76m,
                            ResetsAtUtc = missingMode ? nowUtc.AddSeconds(-10) : nowUtc.AddDays(5).AddHours(14).AddMinutes(5).AddSeconds(30)
                        }
                    }
                };
                AdditionalUsageTotals agTotals = new AdditionalUsageTotals();
                DateTime today = DateTime.Today;
                long[] agDays = { 8200000, 19400000, 6500000, 24100000, 11300000, 9300000, 14800000 };
                Dictionary<DateTime, LocalUsageDay> agDaily = new Dictionary<DateTime, LocalUsageDay>();
                Random agHeatRng = new Random(20261209);
                for (int back = 195; back >= 7; back--)
                {
                    double wave = Math.Cos(back * 0.16d) * 0.35d + 0.52d;
                    double ramp = Math.Min(1.0d, (196 - back) / 120.0d);
                    double roll = agHeatRng.NextDouble();
                    if (roll < 0.25d + (1.0d - ramp) * 0.42d) continue;
                    double peakBoost = roll > 0.92d ? 2.3d : roll > 0.78d ? 1.5d : 0.75d;
                    long dayTokens = (long)(6800000d * wave * ramp * peakBoost * (0.45d + agHeatRng.NextDouble()));
                    LocalUsageDay histDay = new LocalUsageDay();
                    histDay.Add("gemini-3-pro", LocalUsageCategory.Unknown, dayTokens * 3 / 5);
                    histDay.Add("claude-sonnet-4-6", LocalUsageCategory.Unknown, dayTokens * 2 / 5);
                    agDaily[today.AddDays(-back)] = histDay;
                }
                for (int index = 0; index < agDays.Length; index++)
                {
                    LocalUsageDay day = new LocalUsageDay();
                    day.Add("gemini-3-pro", LocalUsageCategory.Unknown, agDays[index] * 3 / 5);
                    day.Add("claude-sonnet-4-6", LocalUsageCategory.Unknown, agDays[index] * 2 / 5);
                    agDaily[today.AddDays(index - 6)] = day;
                }
                LocalTokenUsageSnapshot agLocal = new LocalTokenUsageSnapshot
                {
                    FirstSeenAtUtc = nowUtc.AddMonths(-2),
                    Today = PartialPeriod(14800000, 12900000, 9.42m),
                    Yesterday = Period(9300000, 6.18m),
                    Last30Days = Period(186400000, 112.50m),
                    Lifetime = PartialPeriod(428900000, 412300000, 264.85m),
                    DailyHistory = agDaily,
                    ModelUsage = new List<ModelTokenUsageSnapshot>
                    {
                        Model("gemini-3-pro", 257340000, 60.0d),
                        Model("claude-sonnet-4-6", 154960000, 36.1d),
                        Model("future-preview-model", 16600000, 3.9d, false)
                    }
                };
                agTotals.SetLocalUsage(agLocal, today);
                AntigravityCreditsSnapshot agCredits = new AntigravityCreditsSnapshot
                {
                    RemainingCredits = 2450m,
                    ObservedAtUtc = nowUtc.AddMinutes(-1)
                };
                form.SetAntigravityPreviewForTesting(agQuota, agTotals, agCredits, CreateMarketHistory(nowUtc), nowUtc);
                if (string.Equals(mode, "antigravity-ledger", StringComparison.OrdinalIgnoreCase))
                {
                    form.ActiveCostCardForTesting.SetDetailsExpanded(true);
                }
                else if (string.Equals(mode, "antigravity-7d", StringComparison.OrdinalIgnoreCase))
                {
                    AdditionalUsagePanel panel = FindByType<AdditionalUsagePanel>(form, null);
                    panel.SelectAgChartPeriod(UsageChartPeriod.WeeklyQuota);
                }
                else if (string.Equals(mode, "antigravity-tps", StringComparison.OrdinalIgnoreCase))
                {
                    AdditionalUsagePanel panel = FindByType<AdditionalUsagePanel>(form, null);
                    panel.SelectAgChartPeriod(UsageChartPeriod.LiveTps);
                    DateTime end = new DateTime(nowUtc.Ticks - nowUtc.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
                    double?[] agRates =
                    {
                        0, 0, 12, 24, 38, 29, 15, 6, 0, 0,
                        null, null, 8, 19, 31, 44, 36, 22, 14, 0,
                        0, 10, 26, 18, 0, 0, 18, 42, 7, 0
                    };
                    for (int index = 0; index < agRates.Length; index++)
                        form.SetAntigravityLiveTps(end.AddSeconds(index - agRates.Length + 1), agRates[index]);
                }
            }
            if (mode.StartsWith("claude-code", StringComparison.OrdinalIgnoreCase))
            {
                form.ShowSource(UsageSource.ClaudeCode);
                DateTime nowUtc = DateTime.UtcNow;
                DateTime today = DateTime.Today;
                if (string.Equals(mode, "claude-code-empty", StringComparison.OrdinalIgnoreCase))
                {
                    form.SetClaudeCodePreviewForTesting(null, new AdditionalUsageTotals(), new List<QuotaHistorySample>(), nowUtc, null);
                }
                else if (string.Equals(mode, "claude-code-low", StringComparison.OrdinalIgnoreCase))
                {
                    SourceQuotaSnapshot lowQuota = new SourceQuotaSnapshot
                    {
                        ObservedAtUtc = nowUtc.AddSeconds(-5),
                        PlanType = "Max",
                        Windows = new List<SourceQuotaWindow>
                        {
                            new SourceQuotaWindow
                            {
                                Name = SourceQuotaSnapshot.ClaudeCodeFiveHoursName,
                                RemainingPercent = 0.3m,
                                ResetsAtUtc = nowUtc.AddMinutes(35)
                            },
                            new SourceQuotaWindow
                            {
                                Name = SourceQuotaSnapshot.ClaudeCodeWeeklyName,
                                RemainingPercent = 0m,
                                ResetsAtUtc = nowUtc.AddDays(2)
                            }
                        }
                    };
                    form.SetClaudeCodePreviewForTesting(lowQuota, new AdditionalUsageTotals(), CreateMarketHistory(nowUtc), nowUtc, null);
                }
                else if (string.Equals(mode, "claude-code-partial", StringComparison.OrdinalIgnoreCase))
                {
                    SourceQuotaSnapshot partialQuota = new SourceQuotaSnapshot
                    {
                        ObservedAtUtc = nowUtc.AddMinutes(-12),
                        Windows = new List<SourceQuotaWindow>
                        {
                            new SourceQuotaWindow
                            {
                                Name = SourceQuotaSnapshot.ClaudeCodeFiveHoursName,
                                RemainingPercent = 18m,
                                ResetsAtUtc = nowUtc.AddSeconds(-40)
                            }
                        }
                    };
                    AdditionalUsageTotals partialTotals = new AdditionalUsageTotals();
                    Dictionary<DateTime, LocalUsageDay> partialDaily = new Dictionary<DateTime, LocalUsageDay>();
                    LocalUsageDay pDay = new LocalUsageDay();
                    pDay.Add("claude-sonnet-4-6", LocalUsageCategory.Conversation, 5200000);
                    pDay.Add("claude-experimental-preview", LocalUsageCategory.Subagent, 3200000);
                    partialDaily[today] = pDay;
                    partialTotals.SetLocalUsage(new LocalTokenUsageSnapshot
                    {
                        FirstSeenAtUtc = nowUtc.AddDays(-14),
                        Today = PartialPeriod(8400000, 5200000, 7.25m),
                        Yesterday = Period(4100000, 3.40m),
                        Last30Days = PartialPeriod(64000000, 48000000, 52.80m),
                        Lifetime = PartialPeriod(64000000, 48000000, 52.80m),
                        DailyHistory = partialDaily,
                        ModelUsage = new List<ModelTokenUsageSnapshot>
                        {
                            Model("claude-sonnet-4-6", 48000000, 75.0d),
                            Model("claude-experimental-preview", 16000000, 25.0d, false)
                        }
                    }, today);
                    form.SetClaudeCodePreviewForTesting(partialQuota, partialTotals, CreateMarketHistory(nowUtc), nowUtc, null);
                    DateTime end = new DateTime(nowUtc.Ticks - nowUtc.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
                    double?[] rates = { 0, 12, 26, null, null, 0, 18, 42, 7, 0 };
                    for (int index = 0; index < rates.Length; index++)
                        form.SetClaudeCodeLiveTps(end.AddSeconds(index - rates.Length + 1), rates[index]);
                }
                else
                {
                    SourceQuotaSnapshot ccQuota = new SourceQuotaSnapshot
                    {
                        ObservedAtUtc = nowUtc.AddSeconds(-15),
                        PlanType = "Max",
                        Windows = new List<SourceQuotaWindow>
                        {
                            new SourceQuotaWindow
                            {
                                Name = SourceQuotaSnapshot.ClaudeCodeFiveHoursName,
                                RemainingPercent = 62m,
                                ResetsAtUtc = nowUtc.AddHours(2).AddMinutes(18)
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
                    AdditionalUsageTotals ccTotals = new AdditionalUsageTotals();
                    long[] ccDays = { 6400000, 14200000, 5100000, 19800000, 9200000, 7400000, 15200000 };
                    Dictionary<DateTime, LocalUsageDay> ccDaily = new Dictionary<DateTime, LocalUsageDay>();
                    Random ccHeatRng = new Random(20261214);
                    for (int back = 195; back >= 7; back--)
                    {
                        double wave = Math.Sin(back * 0.13d + 1.1d) * 0.35d + 0.54d;
                        double ramp = Math.Min(1.0d, (196 - back) / 130.0d);
                        double roll = ccHeatRng.NextDouble();
                        if (roll < 0.24d + (1.0d - ramp) * 0.44d) continue;
                        double peakBoost = roll > 0.91d ? 2.4d : roll > 0.77d ? 1.55d : 0.72d;
                        long dayTokens = (long)(6200000d * wave * ramp * peakBoost * (0.45d + ccHeatRng.NextDouble()));
                        LocalUsageDay histDay = new LocalUsageDay();
                        histDay.Add("claude-opus-4-6", LocalUsageCategory.Conversation, dayTokens * 3 / 5);
                        histDay.Add("claude-sonnet-4-6", LocalUsageCategory.Subagent, dayTokens * 2 / 5);
                        ccDaily[today.AddDays(-back)] = histDay;
                    }
                    for (int index = 0; index < ccDays.Length; index++)
                    {
                        LocalUsageDay day = new LocalUsageDay();
                        day.Add("claude-opus-4-6", LocalUsageCategory.Conversation, ccDays[index] * 3 / 5);
                        day.Add("claude-sonnet-4-6", LocalUsageCategory.Subagent, ccDays[index] * 2 / 5);
                        ccDaily[today.AddDays(index - 6)] = day;
                    }
                    ccTotals.SetLocalUsage(new LocalTokenUsageSnapshot
                    {
                        FirstSeenAtUtc = nowUtc.AddMonths(-2),
                        Today = PartialPeriod(15200000, 13400000, 18.90m),
                        Yesterday = Period(7400000, 6.40m),
                        Last30Days = PartialPeriod(148000000, 139200000, 168.40m),
                        Lifetime = PartialPeriod(312000000, 298400000, 342.85m),
                        DailyHistory = ccDaily,
                        ModelUsage = new List<ModelTokenUsageSnapshot>
                        {
                            Model("claude-opus-4-6", 198000000, 63.5d),
                            Model("claude-sonnet-4-6", 100400000, 32.2d),
                            Model("claude-preview-unpriced", 13600000, 4.3d, false)
                        }
                    }, today);
                    UsageSnapshot ccAccount = new UsageSnapshot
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
                    form.SetClaudeCodePreviewForTesting(ccQuota, ccTotals, CreateMarketHistory(nowUtc), nowUtc, ccAccount);
                    if (string.Equals(mode, "claude-code-ledger", StringComparison.OrdinalIgnoreCase))
                    {
                        form.ActiveCostCardForTesting.SetDetailsExpanded(true);
                    }
                    else
                    {
                        DateTime end = new DateTime(nowUtc.Ticks - nowUtc.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
                        double?[] ccRates =
                        {
                            0, 0, 14, 28, 36, 22, 9, 0, 0, null,
                            null, 12, 26, 44, 38, 25, 16, 8, 0, 0,
                            6, 19, 33, 21, 10, 0, 18, 42, 7, 0
                        };
                        for (int index = 0; index < ccRates.Length; index++)
                            form.SetClaudeCodeLiveTps(end.AddSeconds(index - ccRates.Length + 1), ccRates[index]);
                    }
                }
            }
            if (string.Equals(mode, "ustc", StringComparison.OrdinalIgnoreCase)) form.ShowSource(UsageSource.UstcDeepSeek);
            if (!liveChart) FindByType<GlyphButtonControl>(form, "Token").PerformClick();
            else
            {
                FindByType<GlyphButtonControl>(form, "TPS").PerformClick();
                if (!string.Equals(mode, "live-idle", StringComparison.OrdinalIgnoreCase))
                {
                    DateTime end = DateTime.UtcNow;
                    if (mode == "live-bars") FindByType<GlyphButtonControl>(form, "柱形").PerformClick();
                    else if (mode == "live-line") FindByType<GlyphButtonControl>(form, "折线").PerformClick();
                    end = new DateTime(end.Ticks - end.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
                    double?[] rates =
                    {
                        0, 0, 14, 28, 36, 22, 9, 0, 0, null,
                        null, 12, 26, 44, 38, 25, 16, 8, 0, 0,
                        6, 19, 33, 21, 10, 0, 18, 42, 7, 0
                    };
                    for (int index = 0; index < rates.Length; index++)
                        form.SetLiveTps(end.AddSeconds(index - rates.Length + 1), rates[index]);
                }
            }
            if (quotaChart)
            {
                DateTime until = DateTime.UtcNow;
                form.SetQuotaChartHistory(CreateMarketHistory(until), until);
                string range = mode.IndexOf("7d", StringComparison.OrdinalIgnoreCase) >= 0 ? "7d" : "5h";
                GlyphButtonControl rangeButton = FindByType<GlyphButtonControl>(form, range);
                rangeButton.PerformClick();
                if (mode.EndsWith("-inspect", StringComparison.OrdinalIgnoreCase))
                {
                    UsageActivityControl view = FindByType<UsageActivityControl>(rangeButton.Parent);
                    typeof(UsageActivityControl).GetMethod("OnKeyDown",
                        BindingFlags.Instance | BindingFlags.NonPublic).Invoke(view, new object[] { new KeyEventArgs(Keys.End) });
                }
            }
            if (string.Equals(mode, "ledger", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(mode, "details", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(mode, "cny", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(mode, "large-values", StringComparison.OrdinalIgnoreCase))
            {
                form.ActiveCostCardForTesting.SetDetailsExpanded(true);
                form.ActiveAccountCardForTesting.ToggleExpiryDetailForTesting();
            }
            form.TopMost = false;
            Render(form, output, dpi);
        }
    }

    private static T FindByType<T>(Control parent, string text = null) where T : Control
    {
        foreach (Control child in parent.Controls)
        {
            T item = child as T;
            if (item != null && (text == null || item.Text == text)) return item;
            T match = FindByType<T>(child, text);
            if (match != null) return match;
        }
        return null;
    }

    private static List<QuotaHistorySample> CreateMarketHistory(DateTime now)
    {
        List<QuotaHistorySample> points = new List<QuotaHistorySample>();
        DateTime weeklyReset = now.AddDays(-3).AddHours(-8);
        DateTime sessionReset = now.AddHours(-2);
        for (int minute = 7 * 24 * 60 - 5; minute >= 5; minute -= 5)
        {
            DateTime at = now.AddMinutes(-minute);
            if (at > now.AddDays(-2).AddHours(-6) && at < now.AddDays(-2).AddHours(-2)) continue;
            bool weeklyResetOccurred = at >= weeklyReset;
            bool sessionResetOccurred = at >= sessionReset;
            double weeklyProgress = weeklyResetOccurred
                ? (at - weeklyReset).TotalMinutes / (now - weeklyReset).TotalMinutes
                : (at - now.AddDays(-7)).TotalMinutes / (weeklyReset - now.AddDays(-7)).TotalMinutes;
            double sessionProgress = sessionResetOccurred
                ? (at - sessionReset).TotalMinutes / (now - sessionReset).TotalMinutes
                : (at - now.AddHours(-5)).TotalMinutes / (sessionReset - now.AddHours(-5)).TotalMinutes;
            points.Add(new QuotaHistorySample
            {
                AtUtc = at,
                SessionUsedPercent = minute > 300 ? null :
                    (int?)(sessionResetOccurred ? 33 * sessionProgress : 15 + 60 * sessionProgress),
                WeeklyUsedPercent = (int)(weeklyResetOccurred ? 66 * weeklyProgress : 22 + 71 * weeklyProgress),
                SessionResetsAtUtc = sessionResetOccurred ? now.AddHours(3) : sessionReset,
                WeeklyResetsAtUtc = weeklyResetOccurred ? weeklyReset.AddDays(7) : weeklyReset
            });
        }
        return points;
    }

    private static UsageSnapshot CreateQuotaAnimationSnapshot(bool pro, int weeklyUsed, DateTime reset)
    {
        return new UsageSnapshot
        {
            PlanType = pro ? "Pro" : "Plus",
            Primary = pro ? null : new UsageWindowSnapshot
            {
                UsedPercent = 40,
                WindowDurationMinutes = 300,
                ResetsAtUtc = reset
            },
            Secondary = new UsageWindowSnapshot
            {
                UsedPercent = weeklyUsed,
                WindowDurationMinutes = 10080,
                ResetsAtUtc = reset
            }
        };
    }

    private static void RenderClawdNervousDirections(string output, int dpi)
    {
        const int padding = 12;
        const int titleHeight = 26;
        Rectangle area = new Rectangle(0, 0, 1920, 1080);
        var rendered = new Bitmap[2];
        try
        {
            for (int index = 0; index < rendered.Length; index++)
                using (PetForm form = new PetForm())
                {
                    form.SetAppearance(PetAppearance.Clawd);
                    form.ApplyDpiForTesting(dpi > 0 ? dpi : 96);
                    form.Location = new Point(680, 330);
                    Point cursor = new Point(index == 0 ? 1750 : 30, 300);
                    form.AdvanceDesktopMotionForTesting(false, cursor, area, 0d, false);
                    form.SetMoodForTesting(PetMood.Nervous, 0.35f);
                    form.AdvanceDesktopMotionForTesting(false, cursor, area, 0d, false);
                    for (double left = 1.51d; left > 0.00001d; left -= 0.1d)
                        form.AdvanceDesktopMotionForTesting(false, cursor, area, Math.Min(left, 0.1d), false);
                    rendered[index] = form.RenderImageForTesting();
                    Console.WriteLine("Nervous frame {0}, facing {1}",
                        form.ClawdFrameIndexForTesting + 1, form.FacingLeftForTesting ? "left" : "right");
                }

            int tileWidth = rendered[0].Width + 2 * padding;
            using (Bitmap sheet = new Bitmap(tileWidth * 2,
                rendered[0].Height + titleHeight + 2 * padding, PixelFormat.Format32bppPArgb))
            using (Graphics graphics = Graphics.FromImage(sheet))
            using (Font font = new Font("Microsoft YaHei UI", 11f))
            using (Brush ink = new SolidBrush(Color.FromArgb(26, 41, 62)))
            {
                graphics.Clear(Color.FromArgb(233, 240, 248));
                for (int index = 0; index < rendered.Length; index++)
                {
                    int x = padding + tileWidth * index;
                    graphics.DrawString(index == 0 ? "朝右" : "朝左", font, ink, x, padding);
                    graphics.DrawImageUnscaled(rendered[index], x, padding + titleHeight);
                }
                sheet.Save(output, ImageFormat.Png);
            }
        }
        finally
        {
            foreach (Bitmap image in rendered)
                if (image != null) image.Dispose();
        }
    }

    private static void RenderClawdPreview(string output, int dpi)
    {
        string[] labels = { "待机", "走路", "打字", "紧张", "开心", "摸头" };
        double[] sampleTimes = { 0d, 0.44d, 1.24d, 1.92d, 1.08d, 0d };
        const int padding = 12;
        const int titleHeight = 26;
        Rectangle workArea = new Rectangle(0, 0, 1920, 1080);
        Point cursor = new Point(1750, 300);
        using (PetForm form = new PetForm())
        {
            form.SetAppearance(PetAppearance.Clawd);
            if (dpi > 0) form.ApplyDpiForTesting(dpi);
            form.Location = new Point(680, 330);
            form.SetUsage(new UsageSnapshot
            {
                PlanType = "Plus",
                Primary = new UsageWindowSnapshot { UsedPercent = 40, ResetsAtUtc = DateTime.UtcNow.AddHours(2) },
                Secondary = new UsageWindowSnapshot { UsedPercent = 26, ResetsAtUtc = DateTime.UtcNow.AddDays(3) }
            });
            int tileWidth = form.Width + 2 * padding;
            int tileHeight = form.Height + titleHeight + 2 * padding;
            using (Bitmap sheet = new Bitmap(tileWidth * 3, tileHeight * 2, PixelFormat.Format32bppPArgb))
            using (Graphics graphics = Graphics.FromImage(sheet))
            using (Font labelFont = new Font("Microsoft YaHei UI", 11f, FontStyle.Regular))
            using (Brush labelInk = new SolidBrush(Color.FromArgb(26, 41, 62)))
            {
                graphics.Clear(Color.FromArgb(233, 240, 248));
                for (int index = 0; index < labels.Length; index++)
                {
                    bool walking = index == 1;
                    form.SetCodexTps(index == 2, index == 2 ? (double?)30d : null, false);
                    form.SetMoodForTesting(index == 3 ? PetMood.Nervous : index == 4 ? PetMood.Happy : PetMood.Normal, 0.35f);
                    form.AdvanceDesktopMotionForTesting(walking, cursor, workArea, 0d, false);
                    for (double remaining = sampleTimes[index]; remaining > 0.00001d; remaining -= 0.1d)
                        form.AdvanceDesktopMotionForTesting(walking, cursor, workArea, Math.Min(remaining, 0.1d), false);
                    if (index == 5) form.SetPettingProgressForTesting(0.16f);

                    int x = tileWidth * (index % 3) + padding;
                    int y = tileHeight * (index / 3) + padding;
                    graphics.DrawString(labels[index], labelFont, labelInk, x, y);
                    using (Bitmap image = form.RenderImageForTesting())
                        graphics.DrawImageUnscaled(image, x, y + titleHeight);
                    Console.WriteLine("{0}: {1}, frame {2}", labels[index],
                        form.ClawdAnimationNameForTesting, form.ClawdFrameIndexForTesting + 1);
                }
                sheet.Save(output, ImageFormat.Png);
            }
        }
    }

    private static QuotaOverviewSnapshot CreateOverviewPreview(UsageSnapshot codex)
    {
        DateTime now = DateTime.UtcNow;
        codex.PlanType = "Pro";
        var gemini = new UsageSnapshot
        {
            PlanType = "Google AI Pro",
            FetchedAtUtc = now.AddMinutes(-18),
            IsStale = true,
            Primary = new UsageWindowSnapshot { WindowDurationMinutes = 300, UsedPercent = 31, ResetsAtUtc = now.AddHours(2) },
            Secondary = new UsageWindowSnapshot { WindowDurationMinutes = 10080, UsedPercent = 24, ResetsAtUtc = now.AddDays(4) }
        };
        var antigravity = new SourceQuotaSnapshot
        {
            PlanType = "Google AI Pro",
            ObservedAtUtc = now.AddMinutes(-2),
            Windows = new List<SourceQuotaWindow>
            {
                new SourceQuotaWindow { Name = AntigravityQuotaBuckets.GeminiFiveHours, RemainingPercent = 8.5m, ResetsAtUtc = now.AddMinutes(37) },
                new SourceQuotaWindow { Name = AntigravityQuotaBuckets.GeminiWeekly, RemainingPercent = 72m, ResetsAtUtc = now.AddDays(5) },
                new SourceQuotaWindow { Name = AntigravityQuotaBuckets.ClaudeGptFiveHours, RemainingPercent = 36m, ResetsAtUtc = now.AddHours(2) },
                new SourceQuotaWindow { Name = AntigravityQuotaBuckets.ClaudeGptWeekly, RemainingPercent = 0m, ResetsAtUtc = now.AddDays(2) }
            }
        };
        var claude = new SourceQuotaSnapshot
        {
            ObservedAtUtc = now.AddMinutes(-1),
            Windows = new List<SourceQuotaWindow>
            {
                new SourceQuotaWindow { Name = SourceQuotaSnapshot.ClaudeCodeFiveHoursName, RemainingPercent = 91m, ResetsAtUtc = now.AddHours(2) },
                new SourceQuotaWindow { Name = SourceQuotaSnapshot.ClaudeCodeWeeklyName, RemainingPercent = 84m, ResetsAtUtc = now.AddDays(6) }
            }
        };
        return QuotaOverview.Build(codex, gemini, antigravity, claude);
    }

    private static DiagnosticsSnapshot CreateDiagnosticsPreview(string mode)
    {
        DiagnosticsSnapshot result = new DiagnosticsSnapshot
        {
            GeneratedAtUtc = DateTime.UtcNow,
            AppVersion = "v2.0.0",
            OperatingSystem = "Microsoft Windows 11",
            ProcessArchitecture = "64 位",
            ExecutablePath = @"C:\Users\Tester\Apps\UsagePeek.exe",
            ExecutableSha256 =
                "0123456789ABCDEF0123456789ABCDEF" +
                "0123456789ABCDEF0123456789ABCDEF",
            DisplayCount = 2,
            CurrentDpi = 144,
            DisplayMode = "桌宠模式",
            PetAppearance = "鲸鱼娘趴趴",
            PetUsageMode = "显示剩余百分比",
            PetScalePercent = 110,
            PetAlwaysOnTop = false,
            StartupEnabled = true,
            UpdateConfigured = true,
            CodexStatus = "已找到本地组件",
            CodexCandidateCount = 3,
            CodexSource = "Codex Windows 桌面版",
            CodexPath = @"C:\Program Files\OpenAI\codex.exe",
            UsageStatus = "缓存数据",
            ProviderName = "ChatGPT / Codex",
            SnapshotFetchedAtUtc = DateTime.UtcNow.AddMinutes(-6),
            LastRefreshAttemptUtc = DateTime.UtcNow.AddMinutes(-1),
            LastRefreshSuccessUtc = DateTime.UtcNow.AddMinutes(-6),
            LastRefreshError = "UP-CX-006 连接 Codex 超时",
            LocalFilesScanned = 48,
            PriceCoverage = "部分可计价（覆盖 82%），2 个模型暂无公开价格",
            HasLocalUsage = true,
            HasCompletePriceCoverage = false,
            PriceCoveragePercent = 82,
            UnpricedModelCount = 2
        };
        if (string.Equals(mode, "diagnostics-live", StringComparison.OrdinalIgnoreCase))
        {
            result.UsageStatus = "实时数据";
            result.LastRefreshError = null;
            result.HasCompletePriceCoverage = true;
            result.PriceCoveragePercent = 100;
            result.UnpricedModelCount = 0;
        }
        if (string.Equals(mode, "diagnostics-offline", StringComparison.OrdinalIgnoreCase))
        {
            result.UsageStatus = "离线";
            result.CodexCandidateCount = 0;
            result.HasLocalUsage = false;
            result.LastRefreshError = "UP-CX-004 Codex 登录状态不可用";
        }
        return result;
    }

    private static void Render(Form form, string output, int dpi = 0)
    {
        form.TopMost = false;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-10000, -10000);
        form.Show();
        Application.DoEvents();
        form.PerformLayout();

        DpiAwareForm dpiForm = form as DpiAwareForm;
        if (dpiForm != null && dpi > 0)
        {
            dpiForm.ApplyDpiForTesting(dpi);
        }
        Console.WriteLine("DPI={0}; Size={1}x{2}; Client={3}x{4}",
            dpiForm == null ? 96 : dpiForm.CurrentDpi,
            form.Width, form.Height,
            form.ClientSize.Width, form.ClientSize.Height);

        if (dpiForm != null && dpiForm.IsGlassBackdropActive)
        {
            UiColors.GlassShellTintOverrideForTesting = UiTheme.IsDark
                ? Color.FromArgb(255, 13, 14, 21)
                : Color.FromArgb(255, 218, 226, 240);
            try
            {
            using (Bitmap win = new Bitmap(form.Width, form.Height, PixelFormat.Format32bppPArgb))
            {
                form.DrawToBitmap(win, new Rectangle(0, 0, form.Width, form.Height));
                // WinForms DrawToBitmap paints top-level siblings in reverse Z-order; repaint the
                // persistent bottom-right Settings button on top so it matches live DWM composition.
                GlyphButtonControl settingsBtn = FindByType<GlyphButtonControl>(form, "设置");
                if (settingsBtn != null && settingsBtn.Visible && settingsBtn.Parent == form)
                {
                    using (Bitmap btnBmp = new Bitmap(settingsBtn.Width, settingsBtn.Height, PixelFormat.Format32bppPArgb))
                    {
                        settingsBtn.DrawToBitmap(btnBmp, new Rectangle(0, 0, btnBmp.Width, btnBmp.Height));
                        using (Graphics wg = Graphics.FromImage(win))
                        {
                            wg.CompositingMode = CompositingMode.SourceCopy;
                            wg.DrawImageUnscaled(btnBmp, settingsBtn.Left, settingsBtn.Top);
                        }
                    }
                }
                int pad = (int)Math.Round(32 * (dpiForm.DpiScaleFactor));
                using (Bitmap studio = new Bitmap(win.Width + pad * 2, win.Height + pad * 2, PixelFormat.Format32bppPArgb))
                {
                    using (Graphics sg = Graphics.FromImage(studio))
                    {
                        sg.SmoothingMode = SmoothingMode.AntiAlias;
                        using (LinearGradientBrush bg = new LinearGradientBrush(
                            new Rectangle(0, 0, studio.Width, studio.Height),
                            UiTheme.IsDark ? Color.FromArgb(14, 16, 30) : Color.FromArgb(196, 214, 242),
                            UiTheme.IsDark ? Color.FromArgb(46, 42, 82) : Color.FromArgb(238, 226, 248),
                            135f))
                            sg.FillRectangle(bg, 0, 0, studio.Width, studio.Height);

                        // Ambient curved glass refraction waves behind window (matching Liquid Glass studio wallpaper)
                        using (SolidBrush orb1 = new SolidBrush(UiTheme.IsDark ? Color.FromArgb(88, 114, 108, 216) : Color.FromArgb(145, 255, 255, 255)))
                            sg.FillEllipse(orb1, -studio.Width * 0.16f, studio.Height * 0.14f, studio.Width * 0.68f, studio.Height * 0.68f);
                        using (SolidBrush orb2 = new SolidBrush(UiTheme.IsDark ? Color.FromArgb(78, 146, 152, 232) : Color.FromArgb(110, 132, 186, 255)))
                            sg.FillEllipse(orb2, studio.Width * 0.44f, studio.Height * 0.44f, studio.Width * 0.76f, studio.Height * 0.60f);

                        Rectangle targetRect = new Rectangle(pad, pad, win.Width, win.Height);
                        float corner = 12f * dpiForm.DpiScaleFactor;
                        using (GraphicsPath shadow = UiDrawing.RoundedRectangleF(
                            new RectangleF(targetRect.X, targetRect.Y + 8f * dpiForm.DpiScaleFactor, targetRect.Width, targetRect.Height), corner))
                        using (SolidBrush sb = new SolidBrush(Color.FromArgb(UiTheme.IsDark ? 120 : 42, 0, 0, 0)))
                            sg.FillPath(sb, shadow);

                        using (GraphicsPath clip = UiDrawing.RoundedRectangleF(targetRect, corner))
                        {
                            sg.SetClip(clip, CombineMode.Intersect);
                            using (ImageAttributes attrs = new ImageAttributes())
                            {
                                ColorMatrix matrix = new ColorMatrix { Matrix33 = UiTheme.IsDark ? 0.88f : 0.90f };
                                attrs.SetColorMatrix(matrix);
                                sg.DrawImage(win, targetRect, 0, 0, win.Width, win.Height, GraphicsUnit.Pixel, attrs);
                            }
                        }
                    }
                    studio.Save(output, ImageFormat.Png);
                }
            }
            }
            finally { UiColors.GlassShellTintOverrideForTesting = null; }
        }
        else
        {
            using (Bitmap bitmap = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bitmap,
                    new Rectangle(0, 0, bitmap.Width, bitmap.Height));
                bitmap.Save(output, ImageFormat.Png);
            }
        }

        form.Hide();
    }

    private static ModelTokenUsageSnapshot Model(
        string model,
        long tokens,
        double percentage,
        bool hasPriceEstimate = true)
    {
        return new ModelTokenUsageSnapshot
        {
            Model = model,
            TotalTokens = tokens,
            Percentage = percentage,
            HasPriceEstimate = hasPriceEstimate
        };
    }

    private static TokenPeriodSnapshot Period(long tokens, decimal cost)
    {
        return new TokenPeriodSnapshot
        {
            TotalTokens = tokens,
            EstimatedCostUsd = cost,
            HasData = true,
            HasCompleteCostEstimate = true
        };
    }

    private static TokenPeriodSnapshot PartialPeriod(
        long tokens,
        long pricedTokens,
        decimal cost)
    {
        return new TokenPeriodSnapshot
        {
            TotalTokens = tokens,
            PricedTokens = pricedTokens,
            EstimatedCostUsd = cost,
            HasData = true,
            HasCompleteCostEstimate = false
        };
    }
}
