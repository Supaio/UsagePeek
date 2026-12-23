using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using UsagePeek;

internal static class AdditionalUsageQa
{
    private static readonly DateTime Day = new DateTime(2026, 11, 14);

    private static int Main(string[] arguments)
    {
        if (arguments.Length != 0 && arguments[0] != "--gemini-client-live")
            return SimulateQuotaCli(arguments);
        string root = Path.Combine(Path.GetTempPath(), "UsagePeek-sources-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (arguments.Length == 1 && arguments[0] == "--gemini-client-live")
            {
                var provider = new GeminiWebQuota(root, GeminiWebUsagePage.Read);
                UsageSnapshot quota = provider.RefreshAsync(CancellationToken.None).GetAwaiter().GetResult();
                Check(quota != null && quota.Primary != null && quota.Secondary != null,
                    "Gemini client: collected both quota windows from the visible official page");
                Check(quota.Primary.ResetsAtUtc.HasValue && quota.Secondary.ResetsAtUtc.HasValue,
                    "Gemini client: collected both reset times");
                return 0;
            }
            VerifyClaudeLogs(Path.Combine(root, "projects"));
            VerifyClaudeTps(Path.Combine(root, "claude-tps"));
            VerifyAntigravityDatabases(Path.Combine(root, "gemini"));
            VerifyAntigravityGenerationDates(Path.Combine(root, "antigravity-generation-dates"));
            VerifyAntigravityPublishedPrices(Path.Combine(root, "pricing"));
            VerifyStatusLinePayloads();
            VerifyClaudeCodeQuotaHistory(Path.Combine(root, "claude-quota-history"));
            VerifyAntigravityQuotaWindows();
            VerifyAntigravityCliQuota();
            VerifyAntigravityQuotaSourceSelection();
            VerifyAntigravityRefreshRecovery();
            VerifyOverlappingAntigravityRefreshes();
            VerifyUsagePolling();
            VerifyAntigravityPlan();
            VerifyAntigravityDesktopStatus();
            VerifyAntigravityQuotaHistory(Path.Combine(root, "quota-history"));
            VerifyGeminiWebQuota(Path.Combine(root, "gemini-web"));
            VerifyQuotaOverview();
            VerifyAntigravityTps(Path.Combine(root, "tps"));
            Console.WriteLine("Additional usage QA passed.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Additional usage QA failed: " + ex.Message);
            return 1;
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static void VerifyClaudeLogs(string root)
    {
        string project = Path.Combine(root, "project");
        string agents = Path.Combine(project, "test-session", "subagents");
        Directory.CreateDirectory(agents);
        string sessionLog = Path.Combine(project, "test-session.jsonl");
        File.WriteAllLines(sessionLog, new[]
        {
            ClaudeRecord("msg_1", Day, 30, 1, 15, 10, "claude-sonnet-4-6", 7),
            ClaudeRecord("msg_1", Day, 30, 5, 15, 10, "claude-sonnet-4-6", 7),
            ClaudeRecord("msg_2", Day.AddDays(-1), 2, 3, 0, 0),
            ClaudeRecord("msg_3", Day.AddDays(-30), 10, 3, 0, 0),
            "{\"type\":\"assistant\",\"usage\":"
        });
        File.WriteAllLines(Path.Combine(agents, "agent.jsonl"), new[]
        {
            ClaudeRecord("msg_1", Day, 30, 5, 15, 10),
            ClaudeRecord("msg_4", Day, 2, 1, 0, 1)
        });
        AdditionalUsageTotals totals = Read(AdditionalUsageSource.ClaudeCode, root);
        Check(totals.Today == 64 && totals.Yesterday == 5 && totals.Last30Days == 69 && totals.LocalTotal == 82,
            "Claude: aggregate input, output and cache counts once per response across stream blocks and subagents");
        Check(totals.RecentDays.Count == 2 && totals.RecentDays[Day] == 64 && totals.RecentDays[Day.AddDays(-1)] == 5,
            "Claude: the activity overview gets dates and deduplicated daily counts");
        Check(!totals.Partial, "Claude: an unfinished final record leaves valid history available");
        LocalTokenUsageSnapshot usage = totals.LocalUsage;
        LocalUsageDay today = usage.DailyHistory[Day];
        Check(usage.ModelUsage.Exists(model => model.Model == "claude-sonnet-4-6" && model.TotalTokens == 60) &&
            today.CategoryTokens[LocalUsageCategory.Conversation] == 60 &&
            today.CategoryTokens[LocalUsageCategory.Subagent] == 4 &&
            today.Conversations["test-session"].TotalTokens == 64 && today.Conversations["test-session"].Subagents.Count == 1,
            "Claude: deduplicated model and subagent totals roll up to the parent session");
        Check(usage.Today.PricedTokens == 60 && usage.Today.EstimatedCostUsd == 0.00024m,
            "Claude: published rates account for input, output, cache hits, and both cache write periods");
        File.WriteAllLines(sessionLog, new[] { ClaudeRecord("msg_1", Day, 30, 8, 15, 10, "claude-sonnet-4-6", 7) });
        AdditionalUsageTotals revised = Read(AdditionalUsageSource.ClaudeCode, root);
        Check(revised.LocalTotal == 85 && revised.Today == 67 && revised.Yesterday == 5 &&
            revised.LocalUsage.EstimateTotals.AddedTokens == 3 && revised.LocalUsage.Today.EstimatedCostUsd == 0.000285m &&
            Read(AdditionalUsageSource.ClaudeCode, root).LocalTotal == 85,
            "Claude: the persistent ledger preserves older logs and only adds newly reported output");
        Check(Read(AdditionalUsageSource.ClaudeCode, Path.Combine(root, "missing")).LocalTotal == 0,
            "Claude: a new installation has no local usage yet");
        using (StreamWriter writer = new StreamWriter(sessionLog, false))
        {
            string chunk = new string('x', 8192);
            for (int i = 0; i < AdditionalUsageReader.MaximumLogLineLength / chunk.Length + 1; i++)
                writer.Write(chunk);
            writer.WriteLine();
            writer.WriteLine(ClaudeRecord("msg_after_attachment", Day, 12, 1, 0, 0));
        }
        AdditionalUsageTotals large = Read(AdditionalUsageSource.ClaudeCode, root);
        Check(large.Partial && large.LocalTotal == 98,
            "Claude: oversized content is reported as partial and the next valid record is counted once");
    }

    private static void VerifyClaudeTps(string root)
    {
        Directory.CreateDirectory(root);
        string path = Path.Combine(root, "live.jsonl");
        string copy = Path.Combine(root, "copy.jsonl");
        DateTime now = LocalNoonUtc(Day);
        string initial = ClaudeRecord("msg_live", Day, 70, 5, 10, 3) + "\n";
        File.WriteAllText(path, initial);
        File.WriteAllText(copy, initial);
        var monitor = new ClaudeCodeTpsMonitor(root);
        Check(monitor.Poll(now) == 0, "Claude TPS: the first sample establishes a baseline");
        string updated = ClaudeRecord("msg_live", Day, 70, 25, 10, 3) + "\n";
        File.AppendAllText(path, updated);
        File.AppendAllText(copy, updated);
        Check(monitor.Poll(now.AddSeconds(1)) == 4 && monitor.Poll(now.AddSeconds(2)) == 4 &&
            monitor.Poll(now.AddSeconds(6)) == 0,
            "Claude TPS: dated output growth across copies counts once and leaves the five-second window");
        Check(!new ClaudeCodeTpsMonitor(Path.Combine(root, "missing")).Poll(now).HasValue,
            "Claude TPS: a missing installation has no sample");
    }

    private static string ClaudeRecord(string id, DateTime day, int input, int output, int write, int read,
        string model = null, int oneHourWrite = 0)
    {
        string name = model == null ? "" : "\"model\":\"" + model + "\",";
        string cacheCreation = oneHourWrite == 0 ? "" :
            ",\"cache_creation\":{\"ephemeral_1h_input_tokens\":" + oneHourWrite +
            ",\"ephemeral_5m_input_tokens\":" + (write - oneHourWrite) + "}";
        return "{\"type\":\"assistant\",\"timestamp\":\"" + LocalNoonUtc(day).ToString("o", CultureInfo.InvariantCulture) +
            "\",\"message\":{" + name + "\"id\":\"" + id + "\",\"usage\":{\"input_tokens\":" + input + ",\"output_tokens\":" +
            output + ",\"cache_creation_input_tokens\":" + write + ",\"cache_read_input_tokens\":" + read + cacheCreation + "}}}";
    }

    private static void VerifyAntigravityDatabases(string gemini)
    {
        string store = Path.Combine(gemini, "antigravity-ide", "conversations");
        string duplicate = Path.Combine(gemini, "antigravity-cli", "conversations");
        Directory.CreateDirectory(store);
        Directory.CreateDirectory(duplicate);

        string first = "CREATE TABLE gen_metadata (idx INTEGER PRIMARY KEY, data BLOB);";
        const string conversationId = "bf160422-b45d-4f35-a244-1dedee90f22e";
        string dated = "INSERT INTO gen_metadata VALUES(1," +
            SqlBlob(Generation(1532, 2, 7, 5, Day, true, "gemini-4-neon-high")) + ");";
        string original = Path.Combine(store, conversationId + ".db");
        MakeDatabase(original, first + dated);
        string fallback = SqlBlob(Timestamp(Day.AddDays(-1), 1));
        string advanced = first + "CREATE TABLE steps (idx INTEGER PRIMARY KEY, metadata BLOB);" + dated +
            "INSERT INTO gen_metadata VALUES(2," + SqlBlob(Generation(1405, 5, 6, 4, Day, false, "Claude Sonnet 5.5 (High)")) + ");" +
            "INSERT INTO steps VALUES(2," + fallback + ");" +
            "INSERT INTO gen_metadata VALUES(3," + SqlBlob(Generation(80, 0, 0, 0, Day, true)) + ");";
        string second = Path.Combine(duplicate, conversationId + ".db");
        IntPtr live = Open(second, "PRAGMA journal_mode=WAL;PRAGMA wal_autocheckpoint=0;" + advanced);
        try
        {
            AdditionalUsageTotals totals = Read(AdditionalUsageSource.Antigravity, gemini);
            Check(!totals.Partial && totals.Today == 14 && totals.Yesterday == 15 && totals.LocalTotal == 29,
                "Antigravity: read both timestamp layouts and deduplicate copied data without adding model enum or reasoning to total");
            LocalTokenUsageSnapshot usage = totals.LocalUsage;
            Check(usage.Today.PricedTokens == 14 && usage.Yesterday.PricedTokens == 15 &&
                usage.Today.EstimatedCostUsd == 0.00011175m && usage.Yesterday.EstimatedCostUsd == 0.0000704m &&
                usage.ModelUsage.Exists(item => item.Model == "claude-sonnet-5-5" && item.TotalTokens == 15),
                "Antigravity: price normalized Gemini and Claude models by uncached input, cache, and output");
            LocalConversationUsage conversation = usage.DailyHistory[Day].Conversations[conversationId];
            Check(conversation.InputTokens == 7 && conversation.CachedInputTokens == 5 && conversation.OutputTokens == 7,
                "Antigravity: history exposes a ranked conversation's token breakdown");

            Execute(live, "INSERT INTO gen_metadata VALUES(4," + SqlBlob(Generation(1, 0, 2, 0, Day, true)) + ");");
            Check(Read(AdditionalUsageSource.Antigravity, gemini).Today == 16,
                "Antigravity: a second read sees newly committed generations");

            Execute(live, "INSERT INTO gen_metadata VALUES(5,zeroblob(1048577));");
            totals = Read(AdditionalUsageSource.Antigravity, gemini);
            Check(totals.Partial && totals.Today == 16 && totals.LocalUsage.Lifetime.PricedTokens == 29,
                "Antigravity: oversized metadata is skipped and reported without losing valid usage");
        }
        finally { Close(live); }
        File.Delete(original);
        File.Delete(second);
        AdditionalUsageTotals retained = Read(AdditionalUsageSource.Antigravity, gemini);
        Check(retained.LocalTotal == 31 && retained.Today == 16 && retained.LocalUsage.EstimateTotals.AddedTokens == 2,
            "Antigravity: committed totals and reconciliation survive source removal and repeated scans");
    }

    private static void VerifyAntigravityGenerationDates(string gemini)
    {
        string store = Path.Combine(gemini, "antigravity", "conversations");
        Directory.CreateDirectory(store);
        string database = Path.Combine(store, "synthetic.db");
        byte[][] counters = { Value(1, 1532), Value(2, 8), Value(3, 4), Value(5, 1) };
        byte[] usage = Message(4, counters);
        byte[] oldTime = Timestamp(Day.AddDays(-1), 1);
        MakeDatabase(database, "CREATE TABLE gen_metadata (idx INTEGER PRIMARY KEY, data BLOB);" +
            "CREATE TABLE steps (idx INTEGER PRIMARY KEY, metadata BLOB);" +
            "INSERT INTO gen_metadata VALUES(5," + SqlBlob(Message(1, usage)) + ");" +
            "INSERT INTO steps VALUES(5," + SqlBlob(oldTime) + ");");

        AdditionalUsageTotals original = Read(AdditionalUsageSource.Antigravity, gemini);
        Check(!original.Partial && original.Today == 0 && original.Yesterday == 13,
            "Antigravity dates: a legacy ledger already contains the generation under the old date");

        byte[] verifiedStep = Timestamp(Day, 1).Concat(Message(9, counters)).ToArray();
        byte[] largeRecord = Message(1, usage, Message(2, new byte[1024 * 1024]));
        byte[] ambiguousUsage = Value(3, 25);
        byte[] ambiguousStep = Timestamp(Day, 1).Concat(Message(9, ambiguousUsage)).ToArray();
        IntPtr connection = Open(database, "ALTER TABLE steps ADD COLUMN step_type INTEGER DEFAULT 132;" +
            "UPDATE gen_metadata SET data=" + SqlBlob(largeRecord) + " WHERE idx=5;" +
            "INSERT INTO steps VALUES(42," + SqlBlob(verifiedStep) + ",15);" +
            "INSERT INTO gen_metadata VALUES(6," + SqlBlob(Message(1, Message(4, ambiguousUsage))) + ");" +
            "INSERT INTO steps VALUES(6," + SqlBlob(oldTime) + ",132);" +
            "INSERT INTO steps VALUES(43," + SqlBlob(ambiguousStep) + ",15);" +
            "INSERT INTO steps VALUES(44," + SqlBlob(ambiguousStep) + ",15);");
        Close(connection);

        AdditionalUsageTotals corrected = Read(AdditionalUsageSource.Antigravity, gemini);
        Check(corrected.Partial && corrected.Today == 13 && corrected.Yesterday == 0 &&
            corrected.LocalUsage.DailyHistory[Day].TotalTokens == 13,
            "Antigravity dates: match usage on a different step index and skip ambiguous timestamps");
        Check(corrected.LocalTotal == original.LocalTotal &&
            corrected.LocalUsage.EstimateTotals.AddedTokens == original.LocalUsage.EstimateTotals.AddedTokens,
            "Antigravity dates: correcting an existing large generation does not post its tokens twice");
        File.Delete(database);
        AdditionalUsageTotals retained = Read(AdditionalUsageSource.Antigravity, gemini);
        Check(retained.Today == 13 && retained.Yesterday == 0 && retained.LocalTotal == 13,
            "Antigravity dates: the corrected date survives reloading the persistent ledger");
    }

    private static void VerifyStatusLinePayloads()
    {
        DateTime now = LocalNoonUtc(Day);
        SourceQuotaSnapshot claude = SourceQuotaStatusLine.ParseClaudeCodeStatusLine(
            "{\"rate_limits\":{\"five_hour\":{\"used_percentage\":99.7,\"resets_at\":1900000000}," +
            "\"seven_day\":{\"used_percentage\":0},\"spend_limit\":{\"used_percentage\":40}}}", now);
        Check(claude.Windows.Count == 2 && claude.Windows[0].RemainingPercent == 0.3m &&
            claude.Windows[0].ResetsAtUtc == AdditionalUsageReader.FromUnixSeconds(1900000000) &&
            claude.Windows[1].RemainingPercent == 100, "Claude quota: convert used to remaining and preserve zero and reset timestamp");
        UsageSnapshot quota = claude.GetClaudeCodeQuota();
        Check(quota.Primary.RemainingPercentExact == 0.3m && quota.Primary.RemainingPercent == 1 &&
            quota.Primary.UsedPercent == 99 && quota.Secondary.RemainingPercentExact == 100m,
            "Claude quota: preserve exact remaining percentages alongside compatible integers");
        var spendOnly = SourceQuotaStatusLine.ParseClaudeCodeStatusLine(
            "{\"rate_limits\":{\"spend_limit\":{\"used_percentage\":0,\"used_usd\":0,\"limit_usd\":100}}}", now);
        Check(claude.ClaudeSpendLimit.UsedPercent == 40 && spendOnly.ClaudeSpendLimit.UsedUsd == 0 &&
            spendOnly.ClaudeSpendLimit.LimitUsd == 100 && spendOnly.GetClaudeCodeQuota() == null &&
            SourceQuotaStatusLine.ShouldStoreClaudeCodeQuota(null, spendOnly),
            "Claude quota: an official gateway budget is stored separately from subscription windows");

        SourceQuotaSnapshot google = SourceQuotaStatusLine.ParseAntigravityDesktop(null,
            "{\"response\":{\"groups\":[{\"buckets\":[{\"bucketId\":\"gemini-weekly\",\"remainingFraction\":0.9378,\"resetInSeconds\":60}," +
            "{\"bucketId\":\"credits\",\"remainingAmount\":12},{\"bucketId\":\"invalid\",\"remainingFraction\":-1}," +
            "{\"bucketId\":\"disabled\",\"remainingFraction\":0.4,\"disabled\":true}]}]}}", now);
        Check(google.Windows.Count == 2 && google.Windows.Exists(window => window.Name == "gemini-weekly" &&
            window.RemainingPercent == 93.78m && window.ResetsAtUtc == now.AddMinutes(1)) &&
            google.Windows.Exists(window => window.Name == "credits" && window.RemainingAmount == 12),
            "Antigravity quota: preserve units and precision while ignoring disabled or invalid buckets");
        Check(SourceQuotaStatusLine.ParseClaudeCodeStatusLine("{}", now).Windows.Count == 0 &&
            SourceQuotaStatusLine.ParseAntigravityDesktop(null, "{", now) == null,
            "Empty or unfinished quota payloads are handled without inventing values");
        Check(SourceQuotaStatusLine.BuildConfiguration(AdditionalUsageSource.Antigravity, @"C:\UsagePeek.exe") == null &&
            SourceQuotaStatusLine.TryRun(new[] { "--capture-source-quota", "antigravity" }),
            "Antigravity desktop: the retired CLI hook is ignored and no setup command is offered");
    }

    private static void VerifyClaudeCodeQuotaHistory(string root)
    {
        DateTime now = LocalNoonUtc(Day);
        SourceQuotaSnapshot initial = SourceQuotaStatusLine.ParseClaudeCodeStatusLine(
            "{\"rate_limits\":{\"five_hour\":{\"used_percentage\":40,\"resets_at\":1900000000}," +
            "\"seven_day\":{\"used_percentage\":75,\"resets_at\":1900000500}}}", now);
        SourceQuotaSnapshot waiting = SourceQuotaStatusLine.ParseClaudeCodeStatusLine("{}", now.AddSeconds(1));
        Check(!SourceQuotaStatusLine.ShouldStoreClaudeCodeQuota(initial, waiting) &&
            !SourceQuotaStatusLine.ShouldStoreClaudeCodeQuota(initial, initial),
            "Claude quota: empty and duplicate responses preserve the last good snapshot");

        SourceQuotaSnapshot partial = SourceQuotaStatusLine.ParseClaudeCodeStatusLine(
            "{\"rate_limits\":{\"five_hour\":{\"used_percentage\":99,\"resets_at\":1700000000}," +
            "\"seven_day\":{\"used_percentage\":80,\"resets_at\":1900000500}}}", now.AddMinutes(1));
        UsageSnapshot quota = partial.GetClaudeCodeQuota();
        Check(quota.Primary == null && quota.Secondary.UsedPercent == 80 && quota.FetchedAtUtc == now.AddMinutes(1) &&
            SourceQuotaStatusLine.ShouldStoreClaudeCodeQuota(initial, partial) &&
            !SourceQuotaStatusLine.ShouldStoreClaudeCodeQuota(partial, initial),
            "Claude quota: an expired 5-hour window stays unavailable alongside a fresh weekly window");

        var history = new QuotaHistory(root);
        history.Record(initial.GetClaudeCodeQuota());
        history.Record(quota);
        var samples = history.Read(now, now.AddMinutes(2));
        Check(samples.Count == 2 && samples[0].SessionUsedPercent == 40 && samples[0].WeeklyUsedPercent == 75 &&
            samples[1].SessionUsedPercent == null && samples[1].WeeklyUsedPercent == 80 &&
            samples[1].WeeklyResetsAtUtc == AdditionalUsageReader.FromUnixSeconds(1900000500),
            "Claude quota history: both windows are recorded independently with reset times");
    }

    private static void VerifyAntigravityPublishedPrices(string directory)
    {
        const string gemini = "## Gemini Fixture {% id=\"gemini-test\" %}\n" +
            "{% tab title=\"Standard\" %}\n* Feature\n* Free Tier\n* Paid Tier, per 1M tokens in USD\n---\n" +
            "* Input price\n* $0\n* $3.00\n---\n* Output price (including thinking tokens)\n* Free of charge\n* $15.00\n---\n" +
            "* Context caching price\n* Not available\n* $0.15\n$1 / MTok per hour (storage price)\n{% /tab %}\n";
        var google = AntigravityModelPrices.ParseGemini(gemini + gemini.Replace("gemini-test", "gemini-tiered")
            .Replace("* $3.00", "* $3.00 through November 30, 2026.\n$6.00 starting December 1, 2026.") +
            gemini.Replace("gemini-test", "gemini-batch-only").Replace("title=\"Standard\"", "title=\"Batch\""));
        Check(google.Count == 1 && google["gemini-test"].Input == 3m && google["gemini-test"].Output == 15m &&
            google["gemini-test"].Cached == 0.15m, "Antigravity auto-pricing: select published Standard paid rates and skip ambiguous tiers");

        Directory.CreateDirectory(directory);
        string cache = Path.Combine(directory, "gemini-pricing.md");
        string hydrogen = gemini.Replace("gemini-test", "gemini-4-hydrogen");
        File.WriteAllText(cache, hydrogen);
        var cached = new AntigravityModelPrices(directory).GetCached();
        ModelTokenPrice tiered;
        Check(cached.TryGetValue("gemini-4-hydrogen-tiered", out tiered) &&
            object.ReferenceEquals(tiered, cached["gemini-4-hydrogen"]),
            "Antigravity auto-pricing: existing Hydrogen tiered records use the published Hydrogen rates");

        File.WriteAllText(cache, hydrogen + hydrogen.Replace("gemini-4-hydrogen", "gemini-4-hydrogen-tiered")
            .Replace("* $3.00", "* $4.00"));
        cached = new AntigravityModelPrices(directory).GetCached();
        Check(cached["gemini-4-hydrogen-tiered"].Input == 4m,
            "Antigravity auto-pricing: a separately published tiered rate takes precedence");
        VerifyAntigravityAutomaticBackfill(Path.Combine(directory, "backfill"), hydrogen);

        const string claude = "## Model pricing\n" +
            "| Model | Base input tokens | 5m cache writes | 1h cache writes | Cache hits and refreshes | Output tokens |\n" +
            "| --- | --- | --- | --- | --- | --- |\n" +
            "| Claude Example 5.5 | $4 / MTok | $5 / MTok | $8 / MTok | $0.20 / MTok<sup>2</sup> | $20 / MTok |\n" +
            "| Claude Example 6 (for prompts up to 100,000 tokens) | $6 / MTok | $7.50 / MTok | $12 / MTok | $0.30 / MTok | $30 / MTok |\n";
        var anthropic = AntigravityModelPrices.ParseClaude(claude);
        Check(anthropic.Count == 1 && anthropic["claude-example-5-5"].CacheWrite == 5m &&
            anthropic["claude-example-5-5"].Cached == 0.2m && anthropic["claude-example-5-5"].LongOutput == 20m,
            "Antigravity auto-pricing: select Claude text rates and keep prompt-length tiers pending");
    }

    private static void VerifyAntigravityAutomaticBackfill(string directory, string pricingDocument)
    {
        string ledger = Path.Combine(directory, "usage-ledger.json");
        var events = new[] { new LocalUsageScanner.UsageLedgerEvent
        {
            Fingerprint = "hydrogen-fixture:1",
            EventUtc = LocalNoonUtc(Day),
            Model = "gemini-4-hydrogen-tiered",
            InputTokens = 1000000,
            CachedInputTokens = 250000,
            OutputTokens = 100000,
            TotalTokens = 1100000
        } };
        LocalTokenUsageSnapshot unpriced = LocalUsageScanner.ReconcileAntigravity(ledger, events,
            1, Day, CancellationToken.None, false);
        Check(unpriced.Lifetime.TotalTokens == 1100000 && unpriced.Lifetime.PricedTokens == 0,
            "Antigravity auto-pricing: preserve the original unpriced entry");

        int downloads = 0;
        var prices = new AntigravityModelPrices(directory, delegate { downloads++; return pricingDocument; });
        LocalTokenUsageSnapshot updated = LocalUsageScanner.ReconcileAntigravity(ledger,
            new LocalUsageScanner.UsageLedgerEvent[0], 0, Day, CancellationToken.None, false, prices);
        Check(downloads == 1 && updated.Lifetime.TotalTokens == 1100000 &&
            updated.Lifetime.PricedTokens == 1100000 && updated.Lifetime.EstimatedCostUsd == 3.7875m &&
            updated.EstimateTotals.BackfilledTokens == 1100000,
            "Antigravity auto-pricing: download and backfill missing historical rates in the same read");

        LocalTokenUsageSnapshot repeated = LocalUsageScanner.ReconcileAntigravity(ledger, events,
            1, Day, CancellationToken.None, false, prices);
        Check(downloads == 1 && repeated.Lifetime.TotalTokens == 1100000 &&
            repeated.Lifetime.EstimatedCostUsd == 3.7875m && repeated.EstimateTotals.BackfilledTokens == 1100000,
            "Antigravity auto-pricing: a repeated read preserves exactly-once usage and backfill totals");
    }

    private static void VerifyAntigravityQuotaWindows()
    {
        DateTime now = LocalNoonUtc(Day);
        SourceQuotaSnapshot snapshot = SourceQuotaStatusLine.ParseAntigravityDesktop(null,
            "{\"response\":{\"groups\":[{\"buckets\":[{\"bucketId\":\"3p-5h\",\"remainingFraction\":0.45,\"resetInSeconds\":600}," +
            "{\"bucketId\":\"gemini-weekly\",\"remainingFraction\":0.93,\"resetInSeconds\":590000}," +
            "{\"bucketId\":\"3p-weekly\",\"remainingFraction\":0.72,\"resetInSeconds\":591000}," +
            "{\"bucketId\":\"gemini-5h\",\"remainingFraction\":0.72,\"resetInSeconds\":1200}]}]}}", now);
        SourceQuotaWindow geminiWeekly = snapshot.FindWindow(AntigravityQuotaBuckets.GeminiWeekly);
        SourceQuotaWindow geminiFiveHours = snapshot.FindWindow(AntigravityQuotaBuckets.GeminiFiveHours);
        SourceQuotaWindow claudeGptWeekly = snapshot.FindWindow(AntigravityQuotaBuckets.ClaudeGptWeekly);
        SourceQuotaWindow claudeGptFiveHours = snapshot.FindWindow(AntigravityQuotaBuckets.ClaudeGptFiveHours);
        Check(snapshot.Windows.Count == 4 && geminiWeekly.RemainingPercent == 93 && geminiFiveHours.RemainingPercent == 72 &&
            claudeGptWeekly.RemainingPercent == 72 && claudeGptFiveHours.RemainingPercent == 45 &&
            geminiWeekly.ResetsAtUtc == now.AddSeconds(590000) && claudeGptWeekly.ResetsAtUtc == now.AddSeconds(591000) &&
            geminiFiveHours.GetResetCountdown(now.AddMinutes(5)) == TimeSpan.FromMinutes(15) &&
            claudeGptFiveHours.GetResetCountdown(now.AddMinutes(11)) == TimeSpan.Zero,
            "Antigravity: preserve each of the four independent balances and countdowns");

        SourceQuotaSnapshot partial = SourceQuotaStatusLine.ParseAntigravityDesktop(null,
            "{\"response\":{\"groups\":[" +
            "{\"displayName\":\"Gemini\",\"buckets\":[{\"bucketId\":\"gemini-weekly\",\"remainingFraction\":0," +
            "\"resetTime\":\"2026-11-26T19:00:00+09:00\",\"resetInSeconds\":60}," +
            "{\"bucketId\":\"gemini-5h\",\"remainingFraction\":1,\"disabled\":true}]}," +
            "{\"displayName\":\"Claude & GPT\",\"buckets\":[{\"bucketId\":\"3p-weekly\",\"remainingFraction\":1}]}]}}", now);
        Check(partial != null && partial.Windows.Count == 2 &&
            partial.FindWindow(AntigravityQuotaBuckets.GeminiWeekly).RemainingPercent == 0 &&
            partial.FindWindow(AntigravityQuotaBuckets.GeminiWeekly).ResetsAtUtc == new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc) &&
            partial.FindWindow(AntigravityQuotaBuckets.ClaudeGptWeekly).RemainingPercent == 100 &&
            partial.FindWindow(AntigravityQuotaBuckets.ClaudeGptWeekly).GetResetCountdown(now) == null &&
            partial.FindWindow(AntigravityQuotaBuckets.GeminiFiveHours) == null &&
            partial.FindWindow(AntigravityQuotaBuckets.ClaudeGptFiveHours) == null,
            "Antigravity desktop: prefer the absolute UTC reset and keep true zero distinct from missing windows");
    }

    private static void VerifyAntigravityCliQuota()
    {
        DateTime at = LocalNoonUtc(Day);
        const string report = "{\"status\":\"SUCCESS\",\"num_turns\":0,\"command\":{\"data\":{\"groups\":[" +
            "{\"buckets\":[{\"id\":\"gemini-5h\",\"remaining_fraction\":0.743125,\"reset_time\":\"2026-11-14T10:30:00Z\"}," +
            "{\"id\":\"gemini-weekly\",\"remaining_fraction\":1,\"reset_time\":\"1970-01-01T00:00:00Z\"}]}," +
            "{\"buckets\":[{\"id\":\"3p-5h\",\"remaining_fraction\":0,\"reset_time\":\"2026-11-14T10:24:00Z\"}," +
            "{\"id\":\"3p-weekly\",\"remaining_fraction\":0.231,\"reset_time\":\"2026-11-19T12:00:00Z\"}," +
            "{\"id\":\"unrelated\",\"remaining_fraction\":0.8}]}]}}}";
        SourceQuotaSnapshot quota = SourceQuotaStatusLine.ParseAntigravityCli(report, at);
        Check(quota != null && quota.ObservedAtUtc == at && quota.Windows.Count == 4 &&
            quota.FindWindow(AntigravityQuotaBuckets.GeminiFiveHours).RemainingPercent == 74.3125m &&
            quota.FindWindow(AntigravityQuotaBuckets.GeminiFiveHours).ResetsAtUtc ==
                new DateTime(2026, 11, 14, 10, 30, 0, DateTimeKind.Utc) &&
            !quota.FindWindow(AntigravityQuotaBuckets.GeminiWeekly).ResetsAtUtc.HasValue &&
            quota.FindWindow(AntigravityQuotaBuckets.ClaudeGptFiveHours).RemainingPercent == 0m &&
            quota.FindWindow(AntigravityQuotaBuckets.ClaudeGptWeekly).RemainingPercent == 23.1m,
            "Antigravity CLI: four quota buckets, exact fractions, and inactive reset timestamps");
        Check(SourceQuotaStatusLine.ParseAntigravityCli(report.Replace("\"SUCCESS\"", "\"ERROR\""), at) == null &&
            SourceQuotaStatusLine.ParseAntigravityCli(report.Replace("\"num_turns\":0", "\"num_turns\":1"), at) == null &&
            SourceQuotaStatusLine.ParseAntigravityCli("{\"status\":\"SUCCESS\",\"num_turns\":0,\"response\":\"Please sign in\"}", at) == null,
            "Antigravity CLI: failed, non-quota, and signed-out replies never become samples");
        Check(AntigravityCliQuota.QuotaArguments("agy 1.5.22") == "usage --json" &&
            AntigravityCliQuota.QuotaArguments("1.6.1\r\n") == "usage --json" &&
            AntigravityCliQuota.QuotaArguments("agy 1.5.21") == "-p /usage --output-format json" &&
            AntigravityCliQuota.QuotaArguments("1.1.11\r\n") == "-p /usage --output-format json" &&
            AntigravityCliQuota.QuotaArguments("1.1.10") == null &&
            AntigravityCliQuota.QuotaArguments(null) == null,
            "Antigravity CLI: only versions with a documented read-only quota query are used");
        VerifyBackgroundQuotaCli();
    }

    private static void VerifyBackgroundQuotaCli()
    {
        string fixture = typeof(AdditionalUsageQa).Assembly.Location;
        string originalDesktop = DesktopName();
        IntPtr probe = CreateDesktop("UsagePeek-Qa-" + Guid.NewGuid().ToString("N"),
            IntPtr.Zero, IntPtr.Zero, 0, 2, IntPtr.Zero);
        if (probe == IntPtr.Zero)
        {
            int error = Marshal.GetLastWin32Error();
            Check(error == 5 && AntigravityCliQuota.Read(fixture, CancellationToken.None) == null,
                "Antigravity CLI: restricted session refuses the desktop and skips the query (Win32 " + error + ")");
            return;
        }
        CloseDesktop(probe);
        SourceQuotaSnapshot background = AntigravityCliQuota.Read(fixture, CancellationToken.None);
        Check(background != null && background.FindWindow(AntigravityQuotaBuckets.GeminiFiveHours) != null &&
            originalDesktop.Length != 0 && DesktopName() == originalDesktop,
            "Antigravity CLI: version, usage and its helper run off the user desktop, leaving the caller unchanged");

        string previous = Environment.GetEnvironmentVariable("USAGEPEEK_QA_CLI_REPLY");
        try
        {
            Environment.SetEnvironmentVariable("USAGEPEEK_QA_CLI_REPLY", "fail");
            Check(AntigravityCliQuota.Read(fixture, CancellationToken.None) == null,
                "Antigravity CLI: ignore valid output from a failed command");
            Environment.SetEnvironmentVariable("USAGEPEEK_QA_CLI_REPLY", "stall");
            using (var stop = new CancellationTokenSource(250))
            {
                bool canceled = false;
                try { AntigravityCliQuota.Read(fixture, stop.Token); }
                catch (OperationCanceledException) { canceled = true; }
                Check(canceled, "Antigravity CLI: a pending background query can be canceled");
            }
            var elapsed = Stopwatch.StartNew();
            Check(AntigravityCliQuota.Read(fixture, CancellationToken.None) == null &&
                elapsed.ElapsedMilliseconds >= 3900 && elapsed.ElapsedMilliseconds < 9000,
                "Antigravity CLI: version timeout cancels the stalled command without retrying in the foreground");
        }
        finally { Environment.SetEnvironmentVariable("USAGEPEEK_QA_CLI_REPLY", previous); }
    }

    // Reuse this test executable as a local CLI fixture. Never start a real shell or contact AGY.
    private static int SimulateQuotaCli(string[] arguments)
    {
        string desktop = DesktopName();
        if (!desktop.StartsWith("UsagePeek-Quota-", StringComparison.Ordinal)) return 1;
        string mode = Environment.GetEnvironmentVariable("USAGEPEEK_QA_CLI_REPLY");
        if (arguments.SequenceEqual(new[] { "--version" }))
        {
            if (mode == "stall") Thread.Sleep(12000);
            Console.WriteLine("agy 1.6.1");
            return 0;
        }
        if (arguments.SequenceEqual(new[] { "--quota-helper" }))
        {
            Console.WriteLine(desktop);
            return 0;
        }
        if (!arguments.SequenceEqual(new[] { "usage", "--json" })) return 1;
        var helper = new ProcessStartInfo(typeof(AdditionalUsageQa).Assembly.Location, "--quota-helper")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
        };
        using (Process child = Process.Start(helper))
        {
            if (!child.WaitForExit(4000) || child.ExitCode != 0 || child.StandardOutput.ReadLine() != desktop) return 1;
        }
        Console.Error.WriteLine("Fixture diagnostic, not quota JSON");
        Console.Write(new string(' ', 16384)); // More than one pipe buffer.
        Console.WriteLine("{\"status\":\"SUCCESS\",\"num_turns\":0,\"command\":{\"data\":{\"groups\":[" +
            "{\"buckets\":[{\"id\":\"gemini-5h\",\"remaining_fraction\":0.42}]}]}}}");
        return mode == "fail" ? 1 : 0;
    }

    private static string DesktopName()
    {
        var name = new StringBuilder(256);
        int needed;
        return GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), 2, name, name.Capacity * 2, out needed)
            ? name.ToString() : string.Empty;
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, uint flags, uint access, IntPtr security);

    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(IntPtr desktop);

    [DllImport("user32.dll")]
    private static extern IntPtr GetThreadDesktop(uint threadId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetUserObjectInformation(IntPtr handle, int index, StringBuilder name, int size, out int needed);

    private static void VerifyAntigravityQuotaSourceSelection()
    {
        var fetched = new SourceQuotaSnapshot { ObservedAtUtc = LocalNoonUtc(Day) };
        var planOnly = new SourceQuotaSnapshot { PlanType = "Pro" };
        Func<SourceQuotaSnapshot> unexpected = delegate
        {
            throw new InvalidOperationException("The quota provider must not be called.");
        };
        Func<bool> unexpectedDesktopCheck = delegate
        {
            throw new InvalidOperationException("The desktop process state must not be needed.");
        };
        Check(SourceQuotaStatusLine.ReadAntigravityQuota(() => false, unexpected, unexpectedDesktopCheck, unexpected) == null,
            "Antigravity refresh: offline skips desktop and CLI quota queries");
        bool online = true;
        Check(SourceQuotaStatusLine.ReadAntigravityQuota(() => online, delegate
        {
            online = false;
            return null;
        }, unexpectedDesktopCheck, unexpected) == null,
            "Antigravity refresh: losing connectivity during the desktop read also skips CLI");
        Check(SourceQuotaStatusLine.ReadAntigravityQuota(() => true, () => fetched, unexpectedDesktopCheck, unexpected) == fetched,
            "Antigravity refresh: a usable desktop result takes precedence");
        Check(SourceQuotaStatusLine.ReadAntigravityQuota(() => true, () => null, () => true, unexpected) == null &&
            SourceQuotaStatusLine.ReadAntigravityQuota(() => true, () => planOnly, () => true, unexpected) == planOnly,
            "Antigravity refresh: a running desktop with missing quotas never starts CLI");
        Check(SourceQuotaStatusLine.ReadAntigravityQuota(() => true, () => null, () => false, () => fetched) == fetched &&
            SourceQuotaStatusLine.ReadAntigravityQuota(() => true, () => planOnly, () => false, () => null) == planOnly,
            "Antigravity refresh: CLI remains available once the desktop exits");
    }

    private static void VerifyAntigravityRefreshRecovery()
    {
        DateTime now = LocalNoonUtc(Day);
        const string desktop = "{\"response\":{\"groups\":[{\"buckets\":[" +
            "{\"bucketId\":\"gemini-5h\",\"remainingFraction\":0.68}," +
            "{\"bucketId\":\"3p-weekly\",\"remainingFraction\":0.40}]}]}}";
        const string cli = "{\"status\":\"SUCCESS\",\"num_turns\":0,\"command\":{\"data\":{\"groups\":[{\"buckets\":[" +
            "{\"id\":\"gemini-5h\",\"remaining_fraction\":0.5205}]}]}}}";
        SourceQuotaSnapshot saved = SourceQuotaStatusLine.ParseAntigravityDesktop(null, desktop, now);
        SourceQuotaSnapshot cached = saved;
        SourceQuotaSnapshot desktopResult = null;
        SourceQuotaSnapshot cliResult = null;
        bool online = false;
        bool desktopRunning = true;
        int desktopCalls = 0;
        int cliCalls = 0;
        int saves = 0;
        Func<CancellationToken, SourceQuotaSnapshot> read = token => SourceQuotaStatusLine.ReadAntigravityQuota(() => online, delegate
        {
            desktopCalls++;
            return desktopResult;
        }, () => desktopRunning, delegate
        {
            cliCalls++;
            return cliResult;
        });
        Action<SourceQuotaSnapshot> save = delegate(SourceQuotaSnapshot snapshot)
        {
            saved = SourceQuotaStatusLine.MergeAntigravitySnapshot(saved, snapshot);
            saves++;
        };
        Func<SourceQuotaSnapshot> refresh = () => SourceQuotaStatusLine.RefreshAntigravityAsync(
            CancellationToken.None, read, () => saved, save).GetAwaiter().GetResult();

        bool startupStale = SourceQuotaStatusLine.IsAntigravityQuotaStale(cached.ObservedAtUtc);
        UsageSnapshot geminiCache = cached.GetAntigravityGroup(AntigravityQuotaGroup.Gemini, startupStale);
        UsageSnapshot claudeCache = cached.GetAntigravityGroup(AntigravityQuotaGroup.ClaudeGpt, startupStale);
        Check(geminiCache.IsStale && claudeCache.IsStale && geminiCache.FetchedAtUtc == now &&
            claudeCache.FetchedAtUtc == now && geminiCache.Primary.RemainingPercentExact == 68m &&
            claudeCache.Secondary.RemainingPercentExact == 40m,
            "Antigravity pet: both startup cache groups preserve their percentage and are pending sync");
        Check(refresh() == null && refresh() == null && desktopCalls == 0 && cliCalls == 0 && saves == 0 && saved == cached,
            "Antigravity refresh: repeated offline requests never query providers or replace the snapshot");
        online = true;
        Check(refresh() == null && refresh() == null && desktopCalls == 2 && cliCalls == 0 && saves == 0 && saved == cached,
            "Antigravity refresh: repeated failures on a running desktop keep the snapshot and skip CLI");
        DateTime recoveredAt = now.AddSeconds(30).AddTicks(1234);
        desktopResult = SourceQuotaStatusLine.ParseAntigravityDesktop(null, desktop, recoveredAt);
        SourceQuotaSnapshot recovered = refresh();
        Check(recovered != null && recovered.ObservedAtUtc == recoveredAt &&
            desktopCalls == 3 && cliCalls == 0 && saves == 1,
            "Antigravity refresh: the next successful desktop response updates the cache without CLI");
        var json = new JavaScriptSerializer();
        SourceQuotaSnapshot cacheReread = json.Deserialize<SourceQuotaSnapshot>(json.Serialize(recovered));
        Check(!SourceQuotaStatusLine.IsAntigravityQuotaStale(cacheReread.ObservedAtUtc) &&
            SourceQuotaStatusLine.IsAntigravityQuotaStale(cached.ObservedAtUtc),
            "Antigravity pet: a reread preserves the live status at cache precision, even if an older poll completes late");

        online = false;
        Check(refresh() == null && refresh() == null && saved == recovered &&
            SourceQuotaStatusLine.IsAntigravityQuotaStale(cacheReread.ObservedAtUtc),
            "Antigravity pet: offline failures mark the last observation pending without replacing its cache");
        online = true;
        desktopResult = null;
        desktopRunning = false;
        cliResult = SourceQuotaStatusLine.ParseAntigravityCli(cli, now.AddMinutes(1));
        SourceQuotaSnapshot refreshed = refresh();
        Check(refreshed != null && refreshed == saved && refreshed.ObservedAtUtc == now.AddMinutes(1) &&
            refreshed.FindWindow(AntigravityQuotaBuckets.GeminiFiveHours).RemainingPercent == 52.05m &&
            desktopCalls == 4 && cliCalls == 1 && saves == 2,
            "Antigravity refresh: a manual request can save a new CLI sample after the desktop exits");
        Check(!SourceQuotaStatusLine.IsAntigravityQuotaStale(refreshed.ObservedAtUtc),
            "Antigravity pet: a successful retry clears the pending state");

        bool canceled = false;
        try
        {
            SourceQuotaStatusLine.RefreshAntigravityAsync(CancellationToken.None,
                delegate { throw new OperationCanceledException(); }, () => saved, save).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) { canceled = true; }
        Check(canceled && !SourceQuotaStatusLine.IsAntigravityQuotaStale(refreshed.ObservedAtUtc),
            "Antigravity pet: canceling a refresh does not turn a live sample into a pending sample");

        desktopRunning = true;
        desktopResult = SourceQuotaStatusLine.ParseAntigravityDesktop(
            "{\"userStatus\":{\"planStatus\":{\"planInfo\":{\"planName\":\"Google AI Pro\"}}}}", null, now.AddMinutes(2));
        SourceQuotaSnapshot planOnlyMerged = refresh();
        Check(planOnlyMerged != null && planOnlyMerged.ObservedAtUtc == refreshed.ObservedAtUtc &&
            planOnlyMerged.PlanObservedAtUtc == now.AddMinutes(2) &&
            SourceQuotaStatusLine.IsAntigravityQuotaStale(planOnlyMerged.ObservedAtUtc),
            "Antigravity pet: an updated plan alone keeps the earlier quota observation pending");
    }

    private static void VerifyOverlappingAntigravityRefreshes()
    {
        DateTime observed = LocalNoonUtc(Day);
        SourceQuotaSnapshot live = SourceQuotaStatusLine.ParseAntigravityDesktop(null,
            "{\"response\":{\"groups\":[{\"buckets\":[{\"bucketId\":\"gemini-5h\",\"remainingFraction\":0.65}]}]}}",
            observed);
        SourceQuotaSnapshot plan = SourceQuotaStatusLine.ParseAntigravityDesktop(
            "{\"userStatus\":{\"planStatus\":{\"planInfo\":{\"planName\":\"Google AI Pro\"}}}}", null, observed.AddMinutes(1));
        SourceQuotaSnapshot cached = null;
        int saves = 0;
        Action<SourceQuotaSnapshot> save = snapshot =>
        {
            cached = SourceQuotaStatusLine.MergeAntigravitySnapshot(cached, snapshot) ?? cached;
            saves++;
        };
        foreach (SourceQuotaSnapshot reply in new[] { live, null, plan })
        {
            int calls = 0;
            int savedBefore = saves;
            using (var started = new ManualResetEventSlim(false))
            using (var release = new ManualResetEventSlim(false))
            using (var canceled = new CancellationTokenSource())
            {
                Func<CancellationToken, SourceQuotaSnapshot> read = delegate
                {
                    Interlocked.Increment(ref calls);
                    started.Set();
                    if (!release.Wait(5000)) throw new TimeoutException();
                    return reply;
                };
                Func<CancellationToken, Task<SourceQuotaSnapshot>> refresh = token =>
                    SourceQuotaStatusLine.RefreshAntigravityAsync(token, read, () => cached, save);
                Task<SourceQuotaSnapshot> first = refresh(CancellationToken.None);
                if (!started.Wait(5000)) throw new TimeoutException();
                Task<SourceQuotaSnapshot> second = refresh(CancellationToken.None);
                Task<SourceQuotaSnapshot> leaving = refresh(canceled.Token);
                canceled.Cancel();
                release.Set();
                Task.WaitAll(first, second);
                try { leaving.GetAwaiter().GetResult(); }
                catch (OperationCanceledException) { }
                Check(leaving.IsCanceled && calls == 1 && first.Result == second.Result &&
                    first.Result == (reply == null ? null : cached) && saves - savedBefore == (reply == null ? 0 : 1) &&
                    SourceQuotaStatusLine.IsAntigravityQuotaStale(observed) == (reply != live),
                    "AGY overlapping requests share one " +
                    (reply == null ? "failed" : reply == plan ? "plan-only" : "successful") +
                    " read while a departing waiter cancels independently");
            }
        }
        using (var owner = new CancellationTokenSource())
        using (var release = new ManualResetEventSlim(false))
        {
            int retries = 0;
            Task<SourceQuotaSnapshot> first = SourceQuotaStatusLine.RefreshAntigravityAsync(owner.Token,
                delegate { release.Wait(5000); return null; }, () => cached, save);
            Task<SourceQuotaSnapshot> next = SourceQuotaStatusLine.RefreshAntigravityAsync(CancellationToken.None,
                delegate { retries++; return live; }, () => cached, save);
            owner.Cancel();
            release.Set();
            try { first.GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { }
            Check(next.GetAwaiter().GetResult() != null && first.IsCanceled && retries == 1 &&
                !SourceQuotaStatusLine.IsAntigravityQuotaStale(observed),
                "canceling the AGY reader lets a waiting manual refresh collect its own sample");
        }
        using (var started = new ManualResetEventSlim(false))
        {
            int savedBefore = saves;
            SourceQuotaSnapshot previous = cached;
            Task<SourceQuotaSnapshot> interrupted = SourceQuotaStatusLine.RefreshAntigravityAsync(
                CancellationToken.None, token =>
                {
                    started.Set();
                    if (!token.WaitHandle.WaitOne(5000)) throw new TimeoutException();
                    token.ThrowIfCancellationRequested();
                    return live;
                }, () => cached, save);
            if (!started.Wait(5000)) throw new TimeoutException();
            SourceQuotaStatusLine.MarkAntigravityOffline();
            SourceQuotaStatusLine.MarkAntigravityOffline();
            Check(interrupted.GetAwaiter().GetResult() == null && savedBefore == saves && previous == cached &&
                SourceQuotaStatusLine.IsAntigravityQuotaStale(observed),
                "disconnect cancels an in-flight AGY query without overwriting the last observation");
            SourceQuotaSnapshot recovered = SourceQuotaStatusLine.RefreshAntigravityAsync(CancellationToken.None,
                token => live, () => cached, save).GetAwaiter().GetResult();
            Check(recovered != null && saves == savedBefore + 1 && !SourceQuotaStatusLine.IsAntigravityQuotaStale(observed),
                "a manual AGY read after reconnect has a fresh cancellation token and confirms the cache");
        }
    }

    private static void VerifyUsagePolling()
    {
        long now = 0;
        var schedule = new UsageRefreshSchedule(() => now);
        const long tenMinutes = 600000;
        Check(!schedule.TryBeginPoll(false) && schedule.TryBeginPoll(true) && !schedule.TryBeginPoll(true),
            "Usage polling: offline startup waits for connectivity, then starts one combined refresh");
        Check(UsageRefreshPolicy.Interval.TotalMilliseconds == tenMinutes &&
            UsageRefreshPolicy.IntervalMilliseconds == tenMinutes,
            "Usage polling: the cache and all-source deadline share the ten-minute policy");
        long creditsCycle = schedule.DeadlineMilliseconds;
        now = tenMinutes - 3500;
        Check(schedule.IsCurrentCycle(creditsCycle) && !schedule.TryBeginPoll(true) && schedule.NextCheckMilliseconds == 3500,
            "Usage polling: a local network check cannot start a query early or skip the deadline");
        now = tenMinutes;
        Check(schedule.TryBeginPoll(true) && !schedule.TryBeginPoll(true),
            "Usage polling: one query at ten minutes, even with a simultaneous network event");
        Check(!schedule.IsCurrentCycle(creditsCycle),
            "Usage polling: late AGY credit replies from the previous cycle do not skip this refresh");
        now += tenMinutes - 1;
        Check(!schedule.TryBeginPoll(true), "Usage polling: a failed query does not cause a retry loop");
        schedule.RecordAttempt();
        now += 1;
        Check(!schedule.TryBeginPoll(true), "Usage polling: a manual refresh replaces the pending automatic one");
        now += tenMinutes - 1;
        Check(schedule.TryBeginPoll(true), "Usage polling: ten minutes after the manual request, polling resumes");

        now += 4000;
        Check(!schedule.TryBeginPoll(false) && schedule.NextCheckMilliseconds == 15000,
            "Usage polling: offline only checks local connectivity");
        now += 4 * tenMinutes;
        Check(!schedule.TryBeginPoll(false) && !schedule.TryBeginPoll(false) &&
            schedule.TryBeginPoll(true) && !schedule.TryBeginPoll(true),
            "Usage polling: a long outage results in one reconnect refresh, without queued catch-up calls");
        now += 1000;
        schedule.Pause();
        Check(schedule.TryBeginPoll(true) && !schedule.TryBeginPoll(true),
            "Usage polling: even a short disconnect between checks prompts one refresh after reconnect");
        now += tenMinutes - 1;
        Check(!schedule.TryBeginPoll(true), "Usage polling: reconnect starts a new interval");
        now++;
        Check(schedule.TryBeginPoll(true), "Usage polling: the next ten-minute deadline fires after recovery");
        schedule.Pause();
        schedule.RecordAttempt();
        Check(!schedule.TryBeginPoll(true), "Usage polling: manual recovery consumes the pending reconnect refresh");
        now += 18 * tenMinutes;
        Check(schedule.TryBeginPoll(true) && !schedule.TryBeginPoll(true),
            "Usage polling: waking from sleep never replays missed intervals");
    }

    private static void VerifyAntigravityPlan()
    {
        DateTime now = LocalNoonUtc(Day);
        const string status = "{\"userStatus\":{\"planStatus\":{\"planInfo\":{\"planName\":\" Google AI Pro \"}}}}";
        SourceQuotaSnapshot plan = SourceQuotaStatusLine.ParseAntigravityDesktop(status, null, now);
        Check(plan != null && plan.PlanType == "Pro" && plan.PlanObservedAtUtc == now &&
            plan.Windows.Count == 0 && plan.ObservedAtUtc == default(DateTime),
            "Antigravity plan: accept a confirmed tier before quotas arrive and keep timestamps distinct");

        SourceQuotaSnapshot quotas = SourceQuotaStatusLine.ParseAntigravityDesktop(null,
            "{\"response\":{\"groups\":[{\"buckets\":[{\"bucketId\":\"gemini-5h\",\"remainingFraction\":0.68}]}]}}", now.AddSeconds(10));
        SourceQuotaSnapshot combined = SourceQuotaStatusLine.MergeAntigravitySnapshot(plan, quotas);
        Check(quotas.PlanType == null && combined.PlanType == "Pro" && combined.PlanObservedAtUtc == now &&
            combined.ObservedAtUtc == quotas.ObservedAtUtc && combined.Windows[0].RemainingPercent == 68m,
            "Antigravity plan: quota refresh preserves the confirmed tier and five-hour quota");

        SourceQuotaSnapshot upgrade = SourceQuotaStatusLine.ParseAntigravityDesktop(
            status.Replace(" Google AI Pro ", "Ultra"), null, now.AddSeconds(5));
        SourceQuotaSnapshot upgraded = SourceQuotaStatusLine.MergeAntigravitySnapshot(combined, upgrade);
        Check(upgraded.PlanType == "Ultra" && upgraded.PlanObservedAtUtc == upgrade.PlanObservedAtUtc &&
            upgraded.ObservedAtUtc == combined.ObservedAtUtc && upgraded.Windows[0].RemainingPercent == 68m &&
            SourceQuotaStatusLine.MergeAntigravitySnapshot(upgraded, plan) == null,
            "Antigravity plan: late older samples cannot overwrite a newer tier or quota");
        Check(SourceQuotaStatusLine.ParseAntigravityDesktop(status.Replace(" Google AI Pro ", "unknown"), null, now) == null,
            "Antigravity plan: a missing or unsupported tier is not reported as Free");
    }

    private static void VerifyAntigravityDesktopStatus()
    {
        DateTime now = LocalNoonUtc(Day);
        const string status = "{\"userStatus\":{\"planStatus\":{\"planInfo\":{\"planName\":\"Pro\"}}}}";
        const string quotas = "{\"response\":{\"groups\":[{\"buckets\":[" +
            "{\"bucketId\":\"gemini-5h\",\"remainingFraction\":0.6835,\"resetTime\":\"2026-11-26T19:00:00+09:00\"}," +
            "{\"bucketId\":\"gemini-weekly\",\"remainingFraction\":0}," +
            "{\"bucketId\":\"3p-5h\",\"remainingFraction\":1}," +
            "{\"bucketId\":\"3p-weekly\",\"remainingFraction\":0.45}]}]}}";
        SourceQuotaSnapshot desktop = SourceQuotaStatusLine.ParseAntigravityDesktop(status, quotas, now);
        Check(desktop.PlanType == "Pro" && desktop.PlanObservedAtUtc == now && desktop.Windows.Count == 4 &&
            desktop.FindWindow(AntigravityQuotaBuckets.GeminiFiveHours).RemainingPercent == 68.35m &&
            desktop.FindWindow(AntigravityQuotaBuckets.GeminiFiveHours).ResetsAtUtc == new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc) &&
            desktop.FindWindow(AntigravityQuotaBuckets.GeminiWeekly).RemainingPercent == 0m &&
            desktop.FindWindow(AntigravityQuotaBuckets.ClaudeGptFiveHours).ResetsAtUtc == null,
            "Antigravity desktop: read the real membership and independent balances without creating reset dates");
        Check(SourceQuotaStatusLine.ParseAntigravityDesktop(null, quotas, now).PlanType == null &&
            SourceQuotaStatusLine.ParseAntigravityDesktop(status, null, now).Windows.Count == 0 &&
            SourceQuotaStatusLine.ParseAntigravityDesktop(null, null, now) == null,
            "Antigravity desktop: a missing response leaves the other source data usable");
        const string credits = "{\"response\":{\"paidTier\":{\"availableCredits\":[" +
            "{\"creditType\":\"GOOGLE_ONE_AI\",\"minimumCreditAmountForUsage\":\"50\"}]}}}";
        AntigravityCreditsSnapshot zero = SourceQuotaStatusLine.ParseAntigravityDesktopCredits(credits, now);
        AntigravityCreditsSnapshot paid = SourceQuotaStatusLine.ParseAntigravityDesktopCredits(
            credits.Replace("\"minimumCreditAmountForUsage\":\"50\"", "\"creditAmount\":\"25.5\""), now);
        Check(zero != null && zero.RemainingCredits == 0m && zero.ObservedAtUtc == now &&
            paid != null && paid.RemainingCredits == 25.5m &&
            SourceQuotaStatusLine.ParseAntigravityDesktopCredits(credits.Replace("GOOGLE_ONE_AI", "OTHER_CREDITS"), now) == null &&
            SourceQuotaStatusLine.ParseAntigravityDesktopCredits(null, now) == null,
            "Antigravity desktop Credits: use the verified balance and distinguish zero from missing data");
    }

    private static void VerifyAntigravityQuotaHistory(string directory)
    {
        DateTime now = LocalNoonUtc(Day);
        var snapshot = new SourceQuotaSnapshot
        {
            ObservedAtUtc = now,
            Windows = new System.Collections.Generic.List<SourceQuotaWindow>
            {
                new SourceQuotaWindow { Name = AntigravityQuotaBuckets.GeminiFiveHours, RemainingPercent = 0.3m, ResetsAtUtc = now.AddHours(1) },
                new SourceQuotaWindow { Name = AntigravityQuotaBuckets.ClaudeGptWeekly, RemainingPercent = 42m, ResetsAtUtc = now.AddDays(2) }
            }
        };
        QuotaHistory gemini = new QuotaHistory(Path.Combine(directory, "gemini"));
        QuotaHistory claudeGpt = new QuotaHistory(Path.Combine(directory, "claude-gpt"));
        UsageSnapshot geminiQuota = snapshot.GetAntigravityGroup(AntigravityQuotaGroup.Gemini);
        Check(geminiQuota.Primary.RemainingPercentExact == 0.3m,
            "Antigravity: a quota group keeps the exact remaining percentage below one percent");
        gemini.Record(geminiQuota);
        claudeGpt.Record(snapshot.GetAntigravityGroup(AntigravityQuotaGroup.ClaudeGpt));
        QuotaHistorySample shortSample = gemini.Read(now, now.AddSeconds(1))[0];
        QuotaHistorySample weeklySample = claudeGpt.Read(now, now.AddSeconds(1))[0];
        Check(shortSample.SessionUsedPercent == 99 && !shortSample.WeeklyUsedPercent.HasValue &&
            !weeklySample.SessionUsedPercent.HasValue && weeklySample.WeeklyUsedPercent == 58 &&
            shortSample.SessionResetsAtUtc == now.AddHours(1) && weeklySample.WeeklyResetsAtUtc == now.AddDays(2),
            "Antigravity: history separates groups and avoids rounding a nonempty balance to exhausted");
    }

    private static void VerifyGeminiWebQuota(string directory)
    {
        Check(GeminiWebQuota.IsUsagePage(GeminiWebQuota.UsagePageUrl) &&
            GeminiWebQuota.IsUsagePage("https://gemini.google.com/u/2/usage?hl=zh-TW") &&
            !GeminiWebQuota.IsUsagePage("https://gemini.google.com/app") &&
            !GeminiWebQuota.IsUsagePage("https://gemini.google.com.example.test/usage") &&
            !GeminiWebQuota.IsUsagePage("http://gemini.google.com/usage"),
            "Gemini web: only official HTTPS quota pages are eligible");

        var timeZone = TimeZoneInfo.CreateCustomTimeZone("Gemini QA UTC+09", TimeSpan.FromHours(9), "UTC+09", "UTC+09");
        var now = new DateTime(2026, 12, 31, 14, 50, 0, DateTimeKind.Utc);
        const string page = "Usage limits\r\nPRO\r\nCurrent usage\r\n43.25% used\r\nResets at 12:05 AM\r\n" +
            "Weekly limit\r\n24% used\r\nResets on January 4 at 11:30 AM";
        UsageSnapshot quota = GeminiWebQuota.ParsePage(page, now, timeZone);
        Check(quota != null && quota.ProviderId == "gemini-web" && quota.FetchedAtUtc == now &&
            quota.Primary.RemainingPercentExact == 56.75m && quota.Secondary.RemainingPercentExact == 76m &&
            quota.Primary.ResetsAtUtc == new DateTime(2026, 12, 31, 15, 5, 0, DateTimeKind.Utc) &&
            quota.Secondary.ResetsAtUtc == new DateTime(2027, 1, 4, 2, 30, 0, DateTimeKind.Utc),
            "Gemini web: two quotas preserve decimal precision and reset times across midnight and year end");

        UsageSnapshot localized = GeminiWebQuota.ParsePage(
            "目前用量\n100% 已使用\n每週上限\n剩餘 0.4%\n重設時間：2027年1月4日 11:30", now, timeZone);
        Check(localized != null && localized.Primary.RemainingPercentExact == 0m &&
            localized.Primary.ResetsAtUtc == null && localized.Secondary.RemainingPercentExact == 0.4m &&
            localized.Secondary.UsedPercent == 99 && localized.Secondary.ResetsAtUtc == quota.Secondary.ResetsAtUtc,
            "Gemini web: Chinese labels distinguish remaining, exhausted and unreported reset");
        UsageSnapshot japanese = GeminiWebQuota.ParsePage(
            "使用量上限\n現在の使用量\n4:30にリセット\n0% 使用中\n" +
            "1週間の上限\n12月11日の12:30にリセットされます\n28% 使用中",
            new DateTime(2026, 12, 4, 16, 51, 0, DateTimeKind.Utc), timeZone);
        Check(japanese != null && japanese.Primary.RemainingPercentExact == 100m &&
            japanese.Secondary.RemainingPercentExact == 72m &&
            japanese.Primary.ResetsAtUtc == new DateTime(2026, 12, 4, 19, 30, 0, DateTimeKind.Utc) &&
            japanese.Secondary.ResetsAtUtc == new DateTime(2026, 12, 11, 3, 30, 0, DateTimeKind.Utc),
            "Gemini web: Japanese usage and reset labels match the Windows client");
        Check(GeminiWebQuota.ParsePage(page.Replace("24% used", "—"), now, timeZone) == null &&
            GeminiWebQuota.ParsePage(page.Replace("24% used", "103% used"), now, timeZone) == null &&
            GeminiWebQuota.ParsePage("Sign in to Gemini", now, timeZone) == null,
            "Gemini web: signed-out, incomplete and invalid pages never replace quota data");
        var plans = new[]
        {
            new[] { "Usage limits\r\nPRO", "Google AI Pro" },
            new[] { "使用量上限 ULTRA", "Google AI Ultra" },
            new[] { "用量上限\n免費版", "Free" },
            new[] { "Usage limits Google AI Plus", "Google AI Plus" },
            new[] { "Usage limits\nUpgrade to Pro", null }
        };
        foreach (string[] plan in plans)
        {
            UsageSnapshot parsed = GeminiWebQuota.ParsePage(page.Replace("Usage limits\r\nPRO", plan[0]), now, timeZone);
            Check(parsed != null && parsed.PlanType == plan[1] && parsed.LocalTokenUsage == null,
                "Gemini web: only explicit plan badges are recognized and quotas never imply Token or cost");
        }

        UsageSnapshot visible = quota;
        var provider = new GeminiWebQuota(directory, cancellation => visible);
        Func<UsageSnapshot> refresh = () => provider.RefreshAsync(CancellationToken.None).GetAwaiter().GetResult();
        Check(provider.Load() == null && refresh() == quota && provider.Load().IsStale &&
            provider.IsObservationConfirmed(quota.FetchedAtUtc) &&
            provider.ReadHistory(now, now.AddHours(1)).Count == 1,
            "Gemini web: reading an open usage page saves a separate quota snapshot and history");
        UsageSnapshot cached = provider.Load();
        Check(cached.PlanType == "Google AI Pro" && cached.Primary.RemainingPercentExact == 56.75m &&
            cached.Secondary.RemainingPercentExact == 76m && cached.LocalTokenUsage == null,
            "Gemini web: the plan and both quota windows survive cache reload");
        visible = GeminiWebQuota.ParsePage(page, now.AddMinutes(2), timeZone);
        Check(refresh() == visible && provider.Load().FetchedAtUtc == visible.FetchedAtUtc &&
            provider.ReadHistory(now, now.AddHours(1)).Count == 1,
            "Gemini web: rereading an unchanged page updates capture time without duplicating history");
        visible = null;
        Check(refresh() == null && refresh() == null && provider.Load().FetchedAtUtc == now.AddMinutes(2) &&
            !provider.IsObservationConfirmed(now.AddMinutes(2)) &&
            provider.ReadHistory(now, now.AddHours(1)).Count == 1,
            "Gemini web: a closed or unreadable page preserves the snapshot and history");
        visible = GeminiWebQuota.ParsePage(page.Replace("43.25% used", "50% used"), now.AddMinutes(3), timeZone);
        Check(refresh() == visible && provider.Load().Primary.RemainingPercentExact == 50m &&
            provider.IsObservationConfirmed(visible.FetchedAtUtc) &&
            provider.ReadHistory(now, now.AddHours(1)).Count == 2,
            "Gemini web: reopening the official page accepts the next quota reading");
    }

    private static void VerifyQuotaOverview()
    {
        DateTime now = new DateTime(2026, 12, 20, 13, 30, 0, DateTimeKind.Utc);
        var codex = new UsageSnapshot
        {
            PlanType = "pro",
            FetchedAtUtc = now,
            Primary = new UsageWindowSnapshot { WindowDurationMinutes = 300, UsedPercent = 80, ResetsAtUtc = now.AddSeconds(1) },
            Secondary = new UsageWindowSnapshot { WindowDurationMinutes = 10080, UsedPercent = 100, ResetsAtUtc = now.AddDays(1) }
        };
        var gemini = new UsageSnapshot
        {
            PlanType = "Google AI Pro",
            FetchedAtUtc = now.AddSeconds(-1),
            Primary = new UsageWindowSnapshot { WindowDurationMinutes = 300, RemainingPercentExact = 72m, ResetsAtUtc = now.AddMinutes(4) },
            Secondary = new UsageWindowSnapshot { WindowDurationMinutes = 10080, RemainingPercentExact = 100m, ResetsAtUtc = now.AddSeconds(2) }
        };
        var antigravity = new SourceQuotaSnapshot
        {
            PlanType = "Google AI Pro",
            ObservedAtUtc = now.AddSeconds(-2),
            Windows = new List<SourceQuotaWindow>
            {
                new SourceQuotaWindow { Name = AntigravityQuotaBuckets.GeminiFiveHours, RemainingPercent = 0.3m, ResetsAtUtc = now.AddMinutes(2) },
                new SourceQuotaWindow { Name = AntigravityQuotaBuckets.GeminiWeekly, RemainingPercent = 63m, ResetsAtUtc = now.AddDays(6) },
                new SourceQuotaWindow { Name = AntigravityQuotaBuckets.ClaudeGptWeekly, RemainingPercent = 0m, ResetsAtUtc = now.AddDays(2) }
            }
        };
        var claude = new SourceQuotaSnapshot
        {
            ObservedAtUtc = now.AddSeconds(-3),
            ClaudeSpendLimit = new ClaudeCodeSpendLimit { UsedPercent = 99m }
        };

        QuotaOverviewSnapshot result = QuotaOverview.Build(codex, gemini, antigravity, claude);
        Check(result.Entries.Select(row => row.Source).SequenceEqual(new[]
            {
                QuotaOverviewSource.Codex, QuotaOverviewSource.GeminiWeb,
                QuotaOverviewSource.AntigravityGemini, QuotaOverviewSource.AntigravityClaudeGpt
            }),
            "Overview: all visible groups are distinct and a Claude spend limit alone is not a quota");
        Check(result.Entries[0].FiveHours == null && result.Entries[0].Weekly.RemainingPercent == 0m &&
            result.Entries[0].GetStatus(now) == QuotaOverviewStatus.Exhausted && codex.Primary != null,
            "Overview: Codex Pro suppresses 5h without changing its input snapshot or hiding real zero");
        Check(result.Entries[2].FiveHours.RemainingPercent == 0.3m &&
            result.Entries[2].GetStatus(now) == QuotaOverviewStatus.Low &&
            result.Entries[3].FiveHours == null && result.Entries[3].Weekly.RemainingPercent == 0m,
            "Overview: Antigravity groups preserve fractional and zero values without inventing missing windows");

        QuotaOverviewReset next = result.GetNextReset(now);
        Check(next != null && next.Entry.Source == QuotaOverviewSource.AntigravityGemini &&
            next.Window == next.Entry.FiveHours && next.ResetsAtUtc == now.AddMinutes(2),
            "Overview: earliest upcoming reset skips hidden and already-full windows");
        DateTime atReset = next.ResetsAtUtc;
        Check(next.Window.GetStatus(atReset) == QuotaOverviewStatus.AwaitingSync &&
            next.Window.RemainingPercent == 0.3m &&
            result.GetNextReset(atReset).Entry.Source == QuotaOverviewSource.GeminiWeb,
            "Overview: reaching a reset time keeps the last percentage and moves the next-reset marker");

        claude.Windows = new List<SourceQuotaWindow>
        {
            new SourceQuotaWindow { Name = SourceQuotaSnapshot.ClaudeCodeWeeklyName, RemainingPercent = 77.5m }
        };
        result = QuotaOverview.Build(codex, gemini, antigravity, claude, online: false);
        Check(result.Entries.Count == 5 && result.Entries.Take(4).All(row => row.GetStatus(now) == QuotaOverviewStatus.AwaitingSync) &&
            result.Entries[4].GetStatus(now) == QuotaOverviewStatus.Available && result.Entries[4].FiveHours == null &&
            result.Entries[2].ObservedAtUtc == antigravity.ObservedAtUtc && result.GetNextReset(now) == null,
            "Overview: going offline preserves group observations while Claude's locally reported data remains readable");
        result = QuotaOverview.Build(codex, gemini, antigravity, claude, antigravityIsStale: true, geminiWebIsStale: true);
        Check(result.Entries[1].GetStatus(now) == QuotaOverviewStatus.AwaitingSync &&
            result.Entries[3].GetStatus(now) == QuotaOverviewStatus.AwaitingSync &&
            result.GetNextReset(now).Entry.Source == QuotaOverviewSource.Codex &&
            result.Entries[4].GetStatus(now.AddMinutes(12)) == QuotaOverviewStatus.AwaitingSync,
            "Overview: failed reads and old statusline samples cannot confirm a reset");
        result = QuotaOverview.Build(null, null, null, null);
        Check(result.Entries.All(row => row.GetStatus(now) == QuotaOverviewStatus.Unavailable &&
            !row.ObservedAtUtc.HasValue) && result.GetNextReset(now) == null,
            "Overview: missing data stays distinct from zero usage or zero remaining");
    }

    private static void VerifyAntigravityTps(string root)
    {
        string store = Path.Combine(root, "antigravity", "conversations");
        string backup = Path.Combine(root, "antigravity-ide", "conversations");
        Directory.CreateDirectory(store);
        Directory.CreateDirectory(backup);
        DateTime now = DateTime.UtcNow;
        string sql = "CREATE TABLE gen_metadata (idx INTEGER PRIMARY KEY, data BLOB);";
        string first = "INSERT INTO gen_metadata VALUES(1," + SqlBlob(GenerationAt(10, now.AddSeconds(-1))) + ");";
        const string incomplete = "zeroblob(8388609)";
        string damagedRow = "INSERT INTO gen_metadata VALUES(3," + incomplete + ");";
        IntPtr a = Open(Path.Combine(store, "conversation.db"), "PRAGMA journal_mode=WAL;" + sql + first + damagedRow);
        IntPtr b = Open(Path.Combine(backup, "conversation.db"), "PRAGMA journal_mode=WAL;" + sql + first + damagedRow);
        try
        {
            var monitor = new AntigravityTpsMonitor(root);
            Check(monitor.Poll(now) == 0, "Antigravity TPS: one unreadable row does not prevent a usable baseline");
            string sample = SqlBlob(GenerationAt(40, now.AddDays(-3)));
            string second = "INSERT INTO gen_metadata VALUES(2," + sample + ");";
            Execute(a, second);
            Execute(b, second);
            Check(monitor.Poll(now.AddSeconds(1)) == 8,
                "Antigravity TPS: newly committed output counts once across stores, independent of its stored timestamp");

            Execute(a, "UPDATE gen_metadata SET data=" + incomplete + " WHERE idx=2;");
            Execute(b, "UPDATE gen_metadata SET data=" + incomplete + " WHERE idx=2;");
            Check(monitor.Poll(now.AddSeconds(2)) == 8, "Antigravity TPS: a temporarily unreadable row preserves the last count");
            Execute(a, "UPDATE gen_metadata SET data=" + sample + " WHERE idx=2;");
            Execute(b, "UPDATE gen_metadata SET data=" + sample + " WHERE idx=2;");
            Check(monitor.Poll(now.AddSeconds(3)) == 8, "Antigravity TPS: a recovered row is not counted again");
            Check(monitor.Poll(now.AddSeconds(6)) == 0,
                "Antigravity TPS: completed output leaves the same 5-second sampling window as Codex");

            string large = SqlBlob(Message(1, Message(2, new byte[2 * 1024 * 1024]),
                Message(4, Value(3, 60))));
            Execute(a, "INSERT INTO gen_metadata VALUES(4," + large + ");");
            Execute(b, "INSERT INTO gen_metadata VALUES(4," + large + ");");
            Check(monitor.Poll(now.AddSeconds(7)) == 12,
                "Antigravity TPS: large output records without a timestamp contribute to the live rate");
        }
        finally { Close(a); Close(b); }

        string unreadableRoot = Path.Combine(root, "unreadable");
        string unreadableStore = Path.Combine(unreadableRoot, "antigravity", "conversations");
        Directory.CreateDirectory(unreadableStore);
        MakeDatabase(Path.Combine(unreadableStore, "conversation.db"), sql + damagedRow);
        Check(!new AntigravityTpsMonitor(unreadableRoot).Poll(DateTime.UtcNow).HasValue,
            "Antigravity TPS: a database with no readable usage still reports missing data");
    }

    private static AdditionalUsageTotals Read(AdditionalUsageSource source, string folder)
    {
        return AdditionalUsageReader.Read(source, folder, Day, CancellationToken.None);
    }

    private static DateTime LocalNoonUtc(DateTime day)
    {
        return day.AddHours(12).ToUniversalTime();
    }

    private static byte[] Generation(ulong modelId, ulong input, ulong output, ulong cached, DateTime day, bool dated, string model = null)
    {
        byte[] usage = Message(4, Value(1, modelId), Value(2, input), Value(3, output), Value(5, cached), Value(9, output / 2));
        byte[] label = model == null ? new byte[0] : Message(19, Encoding.UTF8.GetBytes(model));
        return dated ? Message(1, usage, label, Message(9, Timestamp(day, 4))) : Message(1, usage, label);
    }

    private static byte[] GenerationAt(ulong output, DateTime atUtc)
    {
        DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        return Message(1, Message(4, Value(1, 1532), Value(3, output)),
            Message(9, Message(4, Value(1, (ulong)(atUtc - epoch).TotalSeconds))));
    }

    private static byte[] Timestamp(DateTime day, int field)
    {
        DateTime epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        return Message(field, Value(1, (ulong)(LocalNoonUtc(day) - epoch).TotalSeconds));
    }

    private static byte[] Message(int field, params byte[][] parts)
    {
        using (MemoryStream result = new MemoryStream())
        {
            WriteVarint(result, (ulong)(field * 8 + 2));
            int size = 0;
            foreach (byte[] part in parts) size += part.Length;
            WriteVarint(result, (ulong)size);
            foreach (byte[] part in parts) result.Write(part, 0, part.Length);
            return result.ToArray();
        }
    }

    private static byte[] Value(int field, ulong value)
    {
        using (MemoryStream result = new MemoryStream())
        {
            WriteVarint(result, (ulong)(field * 8));
            WriteVarint(result, value);
            return result.ToArray();
        }
    }

    private static void WriteVarint(Stream stream, ulong value)
    {
        while (value >= 128)
        {
            stream.WriteByte((byte)((value & 127) | 128));
            value >>= 7;
        }
        stream.WriteByte((byte)value);
    }

    private static string SqlBlob(byte[] value)
    {
        return "X'" + BitConverter.ToString(value).Replace("-", "") + "'";
    }

    private static void MakeDatabase(string path, string sql)
    {
        Close(Open(path, sql));
    }

    private static IntPtr Open(string path, string sql)
    {
        IntPtr db;
        int result = sqlite3_open_v2(Encoding.UTF8.GetBytes(path + "\0"), out db, 6, IntPtr.Zero);
        try
        {
            if (result != 0) throw new InvalidOperationException("Could not open the fixture database: " + result);
            Execute(db, sql);
            return db;
        }
        catch
        {
            Close(db);
            throw;
        }
    }

    private static void Execute(IntPtr db, string sql)
    {
        int result = sqlite3_exec(db, Encoding.UTF8.GetBytes(sql + "\0"), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (result != 0) throw new InvalidOperationException("Could not write fixture records: " + result);
    }

    private static void Close(IntPtr db)
    {
        if (db != IntPtr.Zero) sqlite3_close(db);
    }

    private static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_open_v2(byte[] path, out IntPtr db, int flags, IntPtr vfs);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_exec(IntPtr db, byte[] sql, IntPtr callback, IntPtr state, IntPtr error);

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sqlite3_close(IntPtr db);
}
