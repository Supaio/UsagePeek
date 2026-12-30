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
        string root = Path.Combine(Path.GetDirectoryName(typeof(AdditionalUsageQa).Assembly.Location),
            "qa-tmp", "UsagePeek-sources-" + Guid.NewGuid().ToString("N"));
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
            VerifyAntigravityBackgroundCache(Path.Combine(root, "antigravity-background"));
            VerifyAntigravityPlanInference();
            VerifyAntigravityRefreshRecovery();
            VerifyOverlappingAntigravityRefreshes();
            VerifyUsagePolling();
            VerifyAntigravityUserTier(Path.Combine(root, "antigravity-user-tier"));
            VerifyAntigravityPlan(Path.Combine(root, "antigravity-plans"));
            VerifyAntigravityDesktopStatus();
            VerifyAntigravityQuotaHistory(Path.Combine(root, "quota-history"));
            VerifyGeminiWebQuota(Path.Combine(root, "gemini-web"));
            VerifyCurrentPlans(Path.Combine(root, "current-plans"));
            VerifyPlanChangesKeepUsageLedger(Path.Combine(root, "entitlement-ledger"));
            VerifyAnnualReport(Path.Combine(root, "annual"));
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
        Check(google.Windows.Count == 3 && google.Windows.Exists(window => window.Name == "gemini-weekly" &&
            window.RemainingPercent == 93.78m && window.ResetsAtUtc == now.AddMinutes(1)) &&
            google.Windows.Exists(window => window.Name == "credits" && window.RemainingAmount == 12) &&
            google.FindWindow("disabled").Disabled && !google.FindWindow("disabled").RemainingPercent.HasValue,
            "Antigravity quota: preserve explicit disabled status, numeric units and precision");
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
        const string modern = "## Gemini Example {#gemini-example}\n\nStandard\n\n<table>\n<thead><tr>" +
            "<th>Feature</th><th>Free Tier</th><th>Paid Tier, per 1M tokens in USD</th></tr></thead><tbody>\n" +
            "<tr><th>Input price</th><th>Free of charge</th><th>\n$3.00\n</th></tr>\n" +
            "<tr><td>Output price (including thinking tokens)</td><td>Free of charge</td><td>$15.00</td></tr>\n" +
            "<tr><td>Context caching price</td><td>Free of charge</td><td>$0.15   \nImplicit caching only.</td></tr>\n" +
            "</tbody></table>\n";
        var html = AntigravityModelPrices.ParseGemini(modern +
            modern.Replace("gemini-example", "gemini-batch").Replace("Standard", "Batch") +
            modern.Replace("gemini-example", "gemini-mixed").Replace("$3.00", "$3.00\n$4.50") +
            modern.Replace("gemini-example", "gemini-unit").Replace("per 1M", "per 1K"));
        Check(html.Count == 1 && html["gemini-example"].Input == 3m && html["gemini-example"].Output == 15m &&
            html["gemini-example"].Cached == 0.15m, "AGY pricing: current HTML standard rates, never batch, mixed or other units");
        VerifyOfficialModelDirectory(modern);
        VerifyAntigravityAutomaticBackfill(Path.Combine(directory, "backfill"), modern);
        VerifyAntigravityCatalogRefresh(Path.Combine(directory, "catalog"), modern);
        VerifyAntigravityCatalogRetry(Path.Combine(directory, "retry"), modern);
        VerifyAutomaticPriceChecks(Path.Combine(directory, "online"), modern);
        VerifyAntigravityBundledPrices(directory);

        const string claude = "## Model pricing\n" +
            "| Model | Base input tokens | 5m cache writes | 1h cache writes | Cache hits and refreshes | Output tokens |\n" +
            "| --- | --- | --- | --- | --- | --- |\n" +
            "| Claude Example 5.5 | $4 / MTok | $5 / MTok | $8 / MTok | $0.20 / MTok<sup>2</sup> | $20 / MTok |\n" +
            "| Claude Example 6 (for prompts up to 100,000 tokens) | $6 / MTok | $7.50 / MTok | $12 / MTok | $0.30 / MTok | $30 / MTok |\n";
        var anthropic = AntigravityModelPrices.ParseClaude(claude);
        Check(anthropic.Count == 1 && anthropic["claude-example-5-5"].CacheWrite == 5m &&
            anthropic["claude-example-5-5"].Cached == 0.2m && anthropic["claude-example-5-5"].LongOutput == 20m,
            "Antigravity auto-pricing: select Claude text rates and keep prompt-length tiers pending");
        anthropic = AntigravityModelPrices.ParseClaude(claude +
            "| Claude Example 6 (for prompts over 100,000 tokens) | $9 / MTok | $11.25 / MTok | $18 / MTok | $0.45 / MTok | $45 / MTok |\n");
        Check(anthropic["claude-example-6"].LongContextThreshold == 100000 &&
            anthropic["claude-example-6"].Input == 6m && anthropic["claude-example-6"].LongInput == 9m,
            "Antigravity auto-pricing: pair Claude prompt tiers only at a matching threshold");
    }

    private static void VerifyOfficialModelDirectory(string document)
    {
        const string index = "## Gemini 8 {#gemini-8}\n*   *Model code* `gemini-example`\n";
        string catalog = AntigravityModelPrices.WithModelIndex(document, index);
        var prices = AntigravityModelPrices.ParseGemini(catalog);
        var matched = AntigravityModelPrices.Find("gemini-8-example-xhigh", prices, Day);
        Check(matched != null && matched.Output == 15m &&
            AntigravityModelPrices.Find("gemini-9-example", prices, Day) == null,
            "AGY pricing: a new generation alias requires explicit evidence in Google's model index");
        var ambiguous = AntigravityModelPrices.ParseGemini(AntigravityModelPrices.WithModelIndex(document,
            index + index.Replace("8", "9")));
        Check(!ambiguous.ContainsKey("gemini-8-example") && !ambiguous.ContainsKey("gemini-9-example"),
            "AGY pricing: do not guess a family when the same code is published for two generations");
        var separate = AntigravityModelPrices.ParseGemini(AntigravityModelPrices.WithModelIndex(document +
            document.Replace("gemini-example", "gemini-8-example").Replace("$3.00", "$8.00"), index));
        Check(separate["gemini-8-example"].Input == 8m, "AGY pricing: an independently priced exact ID wins over an alias");

        string dated = document.Replace("$3.00", "$3.00 through June 30, 2026.\n$4.00 starting July 1, 2026.")
            .Replace("$15.00", "$15.00 through June 30, 2026.\n$20.00 starting July 1, 2026.")
            .Replace("$0.15", "$0.15 through June 30, 2026.\n$0.20 starting July 1, 2026.");
        var schedule = AntigravityModelPrices.ParseGemini(dated);
        DateTime change = new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc);
        Check(AntigravityModelPrices.Find("gemini-example", schedule, change.AddTicks(-1)).Input == 3m &&
            AntigravityModelPrices.Find("gemini-example", schedule, change).Cached == 0.20m &&
            AntigravityModelPrices.ParseGemini(dated.Replace("July 1,", "July 2,")).Count == 0,
            "AGY pricing: respect published effective dates and reject a gap between price periods");
        string tiered = document.Replace("$3.00", "$3.00, prompts <= 150k tokens\n$6.00, prompts > 150k tokens")
            .Replace("$15.00", "$15.00, prompts <= 150k tokens\n$30.00, prompts > 150k")
            .Replace("$0.15", "$0.15, prompts <= 150k tokens\n$0.30, prompts > 150k");
        var promptPrices = AntigravityModelPrices.ParseGemini(tiered)["gemini-example"];
        Check(promptPrices.LongContextThreshold == 150000 && promptPrices.LongInput == 6m &&
            promptPrices.LongCached == 0.30m && promptPrices.LongOutput == 30m &&
            AntigravityModelPrices.ParseGemini(tiered.Replace("$30.00, prompts > 150k", "$30.00, prompts > 200k")).Count == 0,
            "AGY pricing: recognize newly published context lengths without applying unrelated tiers");
    }

    private static void VerifyAutomaticPriceChecks(string directory, string document)
    {
        Directory.CreateDirectory(directory);
        string cache = Path.Combine(directory, "gemini-pricing.md");
        string ledger = Path.Combine(directory, "usage.json");
        File.WriteAllText(cache, document);
        File.SetLastWriteTimeUtc(cache, DateTime.UtcNow.AddDays(-2));
        int downloads = 0;
        var prices = new AntigravityModelPrices(directory, delegate {
            Interlocked.Increment(ref downloads);
            return document.Replace("$3.00", "$4.00") +
                document.Replace("Gemini Example", "Gemini Orchid").Replace("gemini-example", "gemini-4-orchid");
        });
        var first = new LocalUsageScanner.UsageLedgerEvent {
            Fingerprint = "check:1", Model = "gemini-example", InputTokens = 1000000,
            TotalTokens = 1000000, EventUtc = LocalNoonUtc(Day)
        };
        var original = LocalUsageScanner.ReconcileAntigravity(ledger, new[] { first }, 1, Day,
            CancellationToken.None, false, prices);
        Check(original.Lifetime.EstimatedCostUsd == 3m &&
            SpinWait.SpinUntil(() => prices.GetCached().ContainsKey("gemini-4-orchid"), 2000),
            "AGY pricing: refresh an expired catalog even when all historical rows already have prices");
        var second = new LocalUsageScanner.UsageLedgerEvent {
            Fingerprint = "check:2", Model = "gemini-example", InputTokens = 1000000,
            TotalTokens = 1000000, EventUtc = LocalNoonUtc(Day)
        };
        var discovered = new LocalUsageScanner.UsageLedgerEvent {
            Fingerprint = "check:3", Model = "gemini-orchid-high", InputTokens = 1000000,
            TotalTokens = 1000000, EventUtc = LocalNoonUtc(Day)
        };
        var next = LocalUsageScanner.ReconcileAntigravity(ledger, new[] { second, discovered }, 1, Day,
            CancellationToken.None, false, prices);
        Check(downloads == 1 && next.Lifetime.TotalTokens == 3000000 && next.Lifetime.PricedTokens == 3000000 &&
            next.Lifetime.EstimatedCostUsd == 10m && second.EstimatedCostUsd == 4m && discovered.EstimatedCostUsd == 3m,
            "AGY pricing: newly published model names and rates apply automatically without repricing older calls");
    }

    private static void VerifyAntigravityCatalogRefresh(string directory, string document)
    {
        int downloads = 0;
        using (var allowDownload = new ManualResetEventSlim())
        {
            var prices = new AntigravityModelPrices(directory, delegate
            {
                Interlocked.Increment(ref downloads);
                return allowDownload.Wait(3000) ? document + document.Replace("gemini-example", "gemini-helium") : "";
            });
            string path = Path.Combine(directory, "usage.json");
            var empty = new LocalUsageScanner.UsageLedgerEvent[0];
            LocalUsageScanner.ReconcileAntigravity(path, empty, 0, Day, CancellationToken.None, false, prices);
            var call = new LocalUsageScanner.UsageLedgerEvent {
                Fingerprint = "offline:1", Model = "gemini-4-helium", EventUtc = LocalNoonUtc(Day),
                InputTokens = 1000000, TotalTokens = 1000000
            };
            var first = LocalUsageScanner.ReconcileAntigravity(path, new[] { call }, 1, Day,
                CancellationToken.None, false, prices);
            allowDownload.Set();
            Check(first.Lifetime.EstimatedCostUsd == 1.5m &&
                SpinWait.SpinUntil(() => prices.GetCached().ContainsKey("gemini-example"), 3000),
                "AGY pricing: bundled estimates return while the provider's full catalog loads in the background");
            var next = LocalUsageScanner.ReconcileAntigravity(path, empty, 0, Day, CancellationToken.None, false, prices);
            Check(downloads == 1 && prices.GetCached()["gemini-4-helium"].Input == 3m &&
                next.Lifetime.EstimatedCostUsd == 1.5m && next.Lifetime.TotalTokens == 1000000,
                "AGY pricing: automatic catalog refresh never reprices a completed entry or double counts tokens");
        }
    }

    private static void VerifyAntigravityCatalogRetry(string directory, string document)
    {
        int downloads = 0;
        var prices = new AntigravityModelPrices(directory, delegate
        {
            if (Interlocked.Increment(ref downloads) == 1) throw new System.Net.WebException();
            return document;
        });
        var models = new List<ModelTokenUsageSnapshot> {
            new ModelTokenUsageSnapshot { Model = "gemini-4-argon", HasPriceEstimate = true }
        };
        const System.Reflection.BindingFlags flags =
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var provider = (PublishedModelPrices)typeof(AntigravityModelPrices).GetField("gemini", flags).GetValue(prices);
        var due = typeof(PublishedModelPrices).GetField("nextAttemptUtc", flags);
        var pending = typeof(PublishedModelPrices).GetField("refresh", flags);
        prices.CheckCatalogs(models);
        ((Task<bool>)pending.GetValue(provider)).GetAwaiter().GetResult();
        prices.CheckCatalogs(models);
        Check(downloads == 1 && prices.GetCached().Count == 0,
            "AGY pricing: an offline first scan keeps the normal retry interval");

        // Advance only the test provider's deadline, without sleeping or touching the system clock.
        due.SetValue(provider, DateTime.MinValue);
        prices.CheckCatalogs(models);
        ((Task<bool>)pending.GetValue(provider)).GetAwaiter().GetResult();
        Check(downloads == 2 && prices.GetCached().ContainsKey("gemini-example"),
            "AGY pricing: the next eligible scan recovers a failed catalog download");
        due.SetValue(provider, DateTime.MinValue);
        prices.CheckCatalogs(models);
        ((Task<bool>)pending.GetValue(provider)).GetAwaiter().GetResult();
        Check(downloads == 2 && prices.RefreshIfDueAsync(true, false).GetAwaiter().GetResult() && downloads == 3,
            "AGY pricing: a fresh catalog avoids redundant downloads but allows an early missing model lookup");
        due.SetValue(provider, DateTime.MinValue);
        typeof(PublishedModelPrices).GetField("nextReviewUtc", flags).SetValue(provider, DateTime.MinValue);
        prices.CheckCatalogs(models);
        ((Task<bool>)pending.GetValue(provider)).GetAwaiter().GetResult();
        Check(downloads == 4, "AGY pricing: a long-running process rechecks prices without restarting");
    }

    private static void VerifyAntigravityAutomaticBackfill(string directory, string pricingDocument)
    {
        string ledger = Path.Combine(directory, "usage-ledger.json");
        var events = new[] { new LocalUsageScanner.UsageLedgerEvent
        {
            Fingerprint = "new-model-fixture:1",
            EventUtc = LocalNoonUtc(Day),
            Model = "gemini-example",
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

    private static void VerifyAntigravityBundledPrices(string directory)
    {
        var names = new[] { "gemini-4-helium", "gemini-helium-xhigh", "gemini-4-neon", "gemini-4-carbon",
            "gemini-4-hydrogen-tiered", "gemini-4-argon", "gemini-3.8-flash", "gemini-3.7-flash",
            "gemini-3.6-flash", "gemini-3.1-pro", "claude-sonnet-5-5", "claude-opus-5-5", "claude-sonnet-4-6" };
        DateTime at = new DateTime(2026, 12, 27, 9, 0, 0, DateTimeKind.Utc);
        var calls = names.Select((name, index) => new LocalUsageScanner.UsageLedgerEvent
        {
            Fingerprint = "bundled:" + index, Model = name, EventUtc = at, InputTokens = 100000,
            CachedInputTokens = 80000, OutputTokens = 10000, TotalTokens = 110000
        }).ToArray();
        string path = Path.Combine(directory, "bundled.json");
        var all = LocalUsageScanner.ReconcileAntigravity(path, calls, 1, at.Date, CancellationToken.None, false);
        Check(all.Lifetime.TotalTokens == names.Length * 110000 && all.Lifetime.PricedTokens == all.Lifetime.TotalTokens &&
            calls.All(c => c.HasPriceEstimate), "AGY pricing: every desktop reasoning model and historical aliases work offline");
        Check(calls[0].EstimatedCostUsd == 0.111m && calls[1].EstimatedCostUsd == 0.111m &&
            calls[4].EstimatedCostUsd == 0.111m && calls[5].EstimatedCostUsd == 0.296m,
            "AGY pricing: Helium aliases count cache reads once and use standard text rates");
        var tiered = new[] { 200000, 200001 }.Select(n => new LocalUsageScanner.UsageLedgerEvent {
            Fingerprint = "long:" + n, Model = "gemini-3.1-pro-preview", EventUtc = at,
            InputTokens = n, OutputTokens = 10000, TotalTokens = n + 10000
        }).ToArray();
        LocalUsageScanner.ReconcileAntigravity(path, tiered, 1, at.Date, CancellationToken.None, false);
        Check(tiered[0].EstimatedCostUsd == 0.52m && tiered[1].EstimatedCostUsd == 0.980004m,
            "AGY pricing: Gemini 3.1 Pro changes all token prices above 200k input");
        var flash = new LocalUsageScanner.UsageLedgerEvent {
            Fingerprint = "flash-after", Model = "gemini-3.8-flash", EventUtc = at.AddDays(6),
            InputTokens = 100000, CachedInputTokens = 80000, OutputTokens = 10000, TotalTokens = 110000
        };
        LocalUsageScanner.ReconcileAntigravity(path, new[] { flash }, 1, at.AddDays(6).Date, CancellationToken.None, false);
        Check(calls[6].EstimatedCostUsd == 0.0585m && flash.EstimatedCostUsd == 0.117m,
            "AGY pricing: promotional prices use the call date, not the backfill date");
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
        Check(partial != null && partial.Windows.Count == 3 &&
            partial.FindWindow(AntigravityQuotaBuckets.GeminiWeekly).RemainingPercent == 0 &&
            partial.FindWindow(AntigravityQuotaBuckets.GeminiWeekly).ResetsAtUtc == new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc) &&
            partial.FindWindow(AntigravityQuotaBuckets.ClaudeGptWeekly).RemainingPercent == 100 &&
            partial.FindWindow(AntigravityQuotaBuckets.ClaudeGptWeekly).GetResetCountdown(now) == null &&
            partial.FindWindow(AntigravityQuotaBuckets.GeminiFiveHours).Disabled &&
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
            background.ModelAccess == AntigravityModelAccess.Paid &&
            originalDesktop.Length != 0 && DesktopName() == originalDesktop,
            "Antigravity CLI: version, usage, models and the helper all run off the user desktop");

        string previous = Environment.GetEnvironmentVariable("USAGEPEEK_QA_CLI_REPLY");
        try
        {
            Environment.SetEnvironmentVariable("USAGEPEEK_QA_CLI_REPLY", "no-models");
            var partial = AntigravityCliQuota.Read(fixture, CancellationToken.None);
            Check(partial != null && partial.Windows.Count == 2 && partial.ModelAccess == AntigravityModelAccess.Unknown,
                "Antigravity CLI: a failed model query keeps the successful quota response");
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
        if (arguments.SequenceEqual(new[] { "models" }))
        {
            Console.WriteLine("gemini-4-carbon-high\tGemini Carbon (High)");
            return mode == "no-models" ? 1 : 0;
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
            "{\"buckets\":[{\"id\":\"gemini-5h\",\"remaining_fraction\":0.42}," +
            "{\"id\":\"gemini-weekly\",\"remaining_fraction\":0.61}]}]}}}");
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
        Check(SourceQuotaStatusLine.ReadAntigravityQuota(() => false, unexpected, () => false, unexpected) == null,
            "Antigravity refresh: offline skips both providers");
        Check(SourceQuotaStatusLine.ReadAntigravityQuota(() => true, () => fetched, () => false, unexpected) == fetched &&
            SourceQuotaStatusLine.ReadAntigravityQuota(() => true, () => planOnly, () => false, unexpected) == planOnly &&
            SourceQuotaStatusLine.ReadAntigravityQuota(() => true, () => null, () => true, unexpected) == null,
            "Antigravity refresh: prefer desktop results and never start CLI while the desktop is running");
        int checks = 0;
        Check(SourceQuotaStatusLine.ReadAntigravityQuota(() => ++checks == 1, () => null, () => false, unexpected) == null &&
            checks == 2, "Antigravity refresh: a disconnect during desktop discovery prevents a CLI launch");
        Check(SourceQuotaStatusLine.ReadAntigravityQuota(() => true, () => null, () => false, () => fetched) == fetched,
            "Antigravity refresh: without the desktop the official background provider is used");
    }

    private static void VerifyAntigravityBackgroundCache(string directory)
    {
        string path = Path.Combine(directory, "antigravity.json");
        var gemini = new QuotaHistory(Path.Combine(directory, "gemini"));
        var claude = new QuotaHistory(Path.Combine(directory, "claude"));
        DateTime now = LocalNoonUtc(Day);
        const string weekly = "{\"status\":\"SUCCESS\",\"num_turns\":0,\"command\":{\"data\":{\"groups\":[" +
            "{\"buckets\":[{\"id\":\"gemini-weekly\",\"remaining_fraction\":0.6874}]}]}}}";
        var desktop = SourceQuotaStatusLine.MergeAntigravitySnapshot(null, AntigravityReading("Free", 0.8m, null, now));
        Check(SourceQuotaStatusLine.StoreAntigravitySnapshot(path, desktop, gemini, claude),
            "Antigravity background: persist the verified desktop fixture");
        string original = File.ReadAllText(path);
        bool online = true;
        int queries = 0;
        SourceQuotaSnapshot reply = SourceQuotaStatusLine.ParseAntigravityCli(weekly, now.AddMinutes(10));
        Func<SourceQuotaSnapshot> refresh = () => SourceQuotaStatusLine.RefreshAntigravityAsync(CancellationToken.None,
            token => SourceQuotaStatusLine.ReadAntigravityQuota(() => online, () => null, () => false,
                delegate { queries++; return reply; }),
            () => SourceQuotaStatusLine.ReadAntigravityCache(path),
            value => SourceQuotaStatusLine.StoreAntigravitySnapshot(path, value, gemini, claude)).GetAwaiter().GetResult();
        var fresh = refresh();
        var restored = SourceQuotaStatusLine.ReadAntigravityCache(path);
        Check(fresh != null && restored.FromBackgroundQuery && restored.Windows.Count == 1 &&
            restored.FindWindow(AntigravityQuotaBuckets.GeminiWeekly).RemainingPercent == 68.74m &&
            !SourceQuotaStatusLine.IsAntigravityQuotaStale(restored.ObservedAtUtc) &&
            restored.PlanType == null && restored.PlanRevisionId == null && restored.PlanObservedAtUtc == null &&
            restored.LastAttributedQuota.PlanType == "Free" && restored.LastAttributedQuota.PlanFromUserTier &&
            restored.LastAttributedQuota.PlanObservedAtUtc == now && File.ReadAllText(path) == original,
            "Antigravity background: live weekly quota survives restart without inheriting membership or desktop balances");
        Check(refresh() == null && gemini.Read(now, now.AddHours(1)).Count == 2 && claude.Read(now, now.AddHours(1)).Count == 0,
            "Antigravity background: a duplicate reply adds no history or phantom group");
        online = false;
        Check(refresh() == null && refresh() == null && queries == 2 &&
            SourceQuotaStatusLine.IsAntigravityQuotaStale(restored.ObservedAtUtc),
            "Antigravity background: repeated offline refreshes pause without starting the CLI");
        online = true;
        reply = null;
        Check(refresh() == null && SourceQuotaStatusLine.ReadAntigravityCache(path).ObservedAtUtc == fresh.ObservedAtUtc &&
            File.ReadAllText(path) == original, "Antigravity background: failure retains both cached observations");
        reply = SourceQuotaStatusLine.ParseAntigravityCli(weekly.Replace("0.6874", "0.52"), now.AddMinutes(20));
        var recovered = refresh();
        Check(recovered.IsNewerThan(restored) && recovered.Windows[0].RemainingPercent == 52m &&
            !SourceQuotaStatusLine.IsAntigravityQuotaStale(recovered.ObservedAtUtc) &&
            gemini.Read(now, now.AddHours(1)).Count == 3, "Antigravity background: manual retry recovers after a network failure");
        var verified = SourceQuotaStatusLine.MergeAntigravitySnapshot(SourceQuotaStatusLine.ReadAntigravityCache(path),
            AntigravityReading("Free", 0.6m, null, now.AddMinutes(21)));
        Check(verified.PlanRevisionId == desktop.PlanRevisionId && verified.Windows.Count == 1 &&
            verified.FindWindow(AntigravityQuotaBuckets.GeminiWeekly) == null &&
            SourceQuotaStatusLine.StoreAntigravitySnapshot(path, verified, gemini, claude) &&
            !SourceQuotaStatusLine.ReadAntigravityCache(path).FromBackgroundQuery &&
            !SourceQuotaStatusLine.StoreAntigravitySnapshot(path, recovered, gemini, claude),
            "Antigravity background: returning desktop takes precedence and ignores delayed background data");
        var first = SourceQuotaStatusLine.MergeAntigravitySnapshot(null, reply);
        var upgraded = SourceQuotaStatusLine.MergeAntigravitySnapshot(first,
            AntigravityReading("Pro", 0.74m, null, now.AddMinutes(22)));
        Check(first.FromBackgroundQuery && first.LastAttributedQuota == null && upgraded.PlanType == "Pro" &&
            upgraded.Windows.Count == 1 && upgraded.Windows[0].RemainingPercent == 74m,
            "Antigravity background: the first desktop membership after CLI-only startup is not a plan change");
    }

    private static void VerifyAntigravityPlanInference()
    {
        const string basic = "gemini-helium-high\tGemini Helium (High)\r\ngemini-4-hydrogen-xhigh\tGemini Hydrogen (XHigh)";
        const string paid = basic + "\nclaude-sonnet-5-5\tClaude Sonnet";
        Check(AntigravityCliQuota.ReadModelAccess(basic) == AntigravityModelAccess.Basic &&
            AntigravityCliQuota.ReadModelAccess(paid) == AntigravityModelAccess.Paid &&
            AntigravityCliQuota.ReadModelAccess("gemini-neon-high\tGemini Neon") == AntigravityModelAccess.Paid &&
            AntigravityCliQuota.ReadModelAccess(basic + "\nnew-model\tGemini Pro") == AntigravityModelAccess.Unknown &&
            AntigravityCliQuota.ReadModelAccess("gemini-3-pro\tClaude Sonnet") == AntigravityModelAccess.Unknown &&
            AntigravityCliQuota.ReadModelAccess(null) == AntigravityModelAccess.Unknown,
            "Antigravity inference: classify available model IDs only and reject partial or unrecognized lists");
        DateTime now = DateTime.UtcNow.AddSeconds(-2);
        DateTime reset = now.AddDays(5);
        Func<string, bool, string, DateTime, SourceQuotaSnapshot> read = (tier, hasFiveHours, models, priorReset) =>
        {
            var previous = tier == null ? null : SourceQuotaStatusLine.ParseAntigravityDesktop(
                "{\"userStatus\":{\"userTier\":{\"name\":\"" + tier + "\"}}}",
                "{\"response\":{\"groups\":[{\"buckets\":[{\"bucketId\":\"gemini-weekly\",\"remainingFraction\":0.9," +
                "\"resetTime\":\"" + priorReset.ToString("o") + "\"}]}]}}", now.AddHours(-1));
            var quota = SourceQuotaStatusLine.ParseAntigravityCli(
                "{\"status\":\"SUCCESS\",\"num_turns\":0,\"command\":{\"data\":{\"groups\":[{\"buckets\":[" +
                (hasFiveHours ? "{\"id\":\"gemini-5h\",\"remaining_fraction\":0.22}," : "") +
                "{\"id\":\"gemini-weekly\",\"remaining_fraction\":0.6874,\"reset_time\":\"" + reset.ToString("o") +
                "\"}]}]}}}", now);
            quota.ModelAccess = AntigravityCliQuota.ReadModelAccess(models);
            return SourceQuotaStatusLine.RefreshAntigravityAsync(CancellationToken.None, token => quota,
                () => previous, ignored => { }).GetAwaiter().GetResult();
        };
        foreach (string tier in new[] { "Free", "Plus", "Pro", "Ultra" })
        {
            bool upper = tier == "Pro" || tier == "Ultra";
            var result = read(tier, upper, upper ? paid : basic, reset);
            string estimate = tier + " · 推断";
            var overview = QuotaOverview.Build(null, null, result, null);
            Check(SourceQuotaStatusLine.InferredAntigravityPlan(result) == estimate &&
                SourceQuotaStatusLine.CurrentAntigravityPlan(result) == null &&
                result.PlanType == null && result.PlanRevisionId == null && !result.PlanObservedAtUtc.HasValue &&
                overview.Entries[2].PlanEstimate == estimate && overview.Entries[3].PlanEstimate == estimate &&
                overview.Entries[2].PlanType == null && !overview.Entries[2].AwaitingWindows &&
                !new JavaScriptSerializer().Serialize(result).Contains("ModelAccess"),
                "Antigravity inference: " + tier + " requires the same verified week and stays display-only");
        }
        Check(SourceQuotaStatusLine.InferredAntigravityPlan(read(null, false, basic, reset)) == "Free / Plus" &&
            SourceQuotaStatusLine.InferredAntigravityPlan(read("Pro", false, basic, reset)) == "Free / Plus" &&
            SourceQuotaStatusLine.InferredAntigravityPlan(read("Free", true, paid, reset)) == "Pro / Ultra" &&
            SourceQuotaStatusLine.InferredAntigravityPlan(read("Ultra", true, paid, reset.AddDays(-7))) == "Pro / Ultra",
            "Antigravity inference: a changed cycle or incompatible prior plan never selects an individual tier");
        Check(SourceQuotaStatusLine.InferredAntigravityPlan(read("Free", true, basic, reset)) == null &&
            SourceQuotaStatusLine.InferredAntigravityPlan(read("Ultra", false, paid, reset)) == null &&
            SourceQuotaStatusLine.InferredAntigravityPlan(read("Plus", false, null, reset)) == null,
            "Antigravity inference: incomplete and conflicting model and quota signals do not decide membership");
        var live = read("Free", false, basic, reset);
        Check(QuotaOverview.Build(null, null, live, null, online: false).Entries[2].PlanEstimate == null &&
            QuotaOverview.Build(null, null, live, null, antigravityIsStale: true).Entries[2].PlanEstimate == null,
            "Antigravity inference: offline and stale overviews withhold the estimate");
        SourceQuotaStatusLine.MarkAntigravityOffline();
        Check(SourceQuotaStatusLine.InferredAntigravityPlan(live) == null && live.LastAttributedQuota.PlanType == "Free",
            "Antigravity inference: disconnect clears only the live label");
    }

    private static void VerifyAntigravityRefreshRecovery()
    {
        DateTime now = LocalNoonUtc(Day);
        const string desktop = "{\"response\":{\"groups\":[{\"buckets\":[" +
            "{\"bucketId\":\"gemini-5h\",\"remainingFraction\":0.68}," +
            "{\"bucketId\":\"3p-weekly\",\"remainingFraction\":0.40}]}]}}";
        SourceQuotaSnapshot saved = SourceQuotaStatusLine.ParseAntigravityDesktop(null, desktop, now);
        SourceQuotaSnapshot cached = saved;
        SourceQuotaSnapshot desktopResult = null;
        bool online = false;
        int desktopCalls = 0;
        int saves = 0;
        Func<CancellationToken, SourceQuotaSnapshot> read = token => SourceQuotaStatusLine.ReadAntigravityQuota(() => online, delegate
        {
            desktopCalls++;
            return desktopResult;
        }, () => true, delegate { throw new InvalidOperationException("Unexpected background read."); });
        Action<SourceQuotaSnapshot> save = delegate(SourceQuotaSnapshot snapshot)
        {
            saved = snapshot;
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
        Check(refresh() == null && refresh() == null && desktopCalls == 0 && saves == 0 && saved == cached,
            "Antigravity refresh: repeated offline requests never query providers or replace the snapshot");
        online = true;
        Check(refresh() == null && refresh() == null && desktopCalls == 2 && saves == 0 && saved == cached,
            "Antigravity refresh: repeated failures on a running desktop keep the snapshot and skip CLI");
        DateTime recoveredAt = now.AddSeconds(30).AddTicks(1234);
        desktopResult = SourceQuotaStatusLine.ParseAntigravityDesktop(null, desktop, recoveredAt);
        SourceQuotaSnapshot recovered = refresh();
        Check(recovered != null && recovered.ObservedAtUtc == recoveredAt &&
            desktopCalls == 3 && saves == 1,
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
        Check(refresh() == null && desktopCalls == 4 && saved == recovered,
            "Antigravity refresh: an unresponsive running desktop preserves the old observation");
        desktopResult = SourceQuotaStatusLine.ParseAntigravityDesktop(null, desktop.Replace("0.68", "0.5205"), now.AddMinutes(1));
        SourceQuotaSnapshot refreshed = refresh();
        Check(refreshed != null && refreshed == saved && refreshed.ObservedAtUtc == now.AddMinutes(1) &&
            refreshed.FindWindow(AntigravityQuotaBuckets.GeminiFiveHours).RemainingPercent == 52.05m &&
            desktopCalls == 5 && saves == 2,
            "Antigravity refresh: a manual request reads the reopened desktop");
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

        desktopResult = SourceQuotaStatusLine.ParseAntigravityDesktop(
            "{\"userStatus\":{\"userTier\":{\"name\":\"Google AI Pro\"}}}", null, now.AddMinutes(2));
        SourceQuotaSnapshot planOnlyMerged = refresh();
        Check(planOnlyMerged != null && planOnlyMerged.ObservedAtUtc == default(DateTime) &&
            planOnlyMerged.PlanObservedAtUtc == now.AddMinutes(2) &&
            SourceQuotaStatusLine.IsAntigravityPlanConfirmed(planOnlyMerged.PlanObservedAtUtc) &&
            SourceQuotaStatusLine.IsAntigravityQuotaStale(planOnlyMerged.ObservedAtUtc),
            "Antigravity pet: the first confirmed plan does not inherit unassigned quota");
    }

    private static void VerifyOverlappingAntigravityRefreshes()
    {
        DateTime observed = LocalNoonUtc(Day);
        SourceQuotaSnapshot live = SourceQuotaStatusLine.ParseAntigravityDesktop(null,
            "{\"response\":{\"groups\":[{\"buckets\":[{\"bucketId\":\"gemini-5h\",\"remainingFraction\":0.65}]}]}}",
            observed);
        SourceQuotaSnapshot plan = AntigravityReading("Pro", null, null, observed.AddMinutes(1));
        SourceQuotaSnapshot cached = null;
        int saves = 0;
        Action<SourceQuotaSnapshot> save = snapshot =>
        {
            cached = snapshot;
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
                delegate { retries++; return AntigravityReading("Pro", 0.5m, null, observed.AddMinutes(2)); }, () => cached, save);
            owner.Cancel();
            release.Set();
            try { first.GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { }
            Check(next.GetAwaiter().GetResult() != null && first.IsCanceled && retries == 1 &&
                SourceQuotaStatusLine.IsAntigravityPlanConfirmed(observed.AddMinutes(2)),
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
                token => AntigravityReading("Pro", 0.4m, null, observed.AddMinutes(3)), () => cached, save).GetAwaiter().GetResult();
            Check(recovered != null && saves == savedBefore + 1 &&
                SourceQuotaStatusLine.IsAntigravityPlanConfirmed(observed.AddMinutes(3)),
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

    private static SourceQuotaSnapshot AntigravityReading(string plan, decimal? fraction,
        DateTime? reset, DateTime at)
    {
        var json = new JavaScriptSerializer();
        string status = plan == null ? null :
            "{\"userStatus\":{\"userTier\":{\"name\":" + json.Serialize(plan) + "}}}";
        string quotas = fraction.HasValue
            ? "{\"response\":{\"groups\":[{\"buckets\":[{\"bucketId\":\"gemini-5h\",\"remainingFraction\":" +
                fraction.Value.ToString(CultureInfo.InvariantCulture) + (reset.HasValue
                    ? ",\"resetTime\":" + json.Serialize(reset.Value.ToString("o", CultureInfo.InvariantCulture)) : "") + "}]}]}}"
            : null;
        return SourceQuotaStatusLine.ParseAntigravityDesktop(status, quotas, at);
    }

    private static void VerifyAntigravityUserTier(string directory)
    {
        DateTime now = DateTime.UtcNow.AddMinutes(-1);
        now = now.AddTicks(1234 - now.Ticks % TimeSpan.TicksPerMillisecond);
        const string status = "{\"userStatus\":{\"userTier\":{\"id\":\"free-tier\"}," +
            "\"planStatus\":{\"planInfo\":{\"planName\":\"Pro\",\"teamsTier\":\"TEAMS_TIER_PRO\"}}}}";
        string quotas = "{\"response\":{\"groups\":[{\"buckets\":[{\"bucketId\":\"gemini-weekly\"," +
            "\"remainingFraction\":0.9146,\"resetTime\":\"" + now.AddDays(6).ToString("o", CultureInfo.InvariantCulture) + "\"}]}]}}";
        SourceQuotaSnapshot fresh = SourceQuotaStatusLine.ParseAntigravityDesktop(status, quotas, now);
        Check(fresh.PlanType == "Free" && fresh.PlanObservedAtUtc == now && fresh.Windows.Count == 1 &&
            fresh.FindWindow(AntigravityQuotaBuckets.GeminiWeekly).RemainingPercent == 91.46m,
            "AGY: free-tier overrides the Pro feature plan without guessing missing windows");
        const string featuresOnly = "{\"userStatus\":{\"planStatus\":{\"planInfo\":{\"planName\":\"Pro\"}}}}";
        Check(SourceQuotaStatusLine.ParseAntigravityDesktop(featuresOnly, quotas, now).PlanType == null &&
            SourceQuotaStatusLine.ParseAntigravityDesktop(featuresOnly, null, now) == null &&
            SourceQuotaStatusLine.ParseAntigravityDesktop(status.Replace("free-tier", "unrecognized"), quotas, now).PlanType == null &&
            SourceQuotaStatusLine.ParseAntigravityDesktop(null, quotas, now).PlanType == null,
            "AGY: a feature plan, unfamiliar tier or weekly-only response does not establish membership");

        var legacy = new SourceQuotaSnapshot
        {
            PlanType = "Pro", PlanRevisionId = "legacy", PlanObservedAtUtc = now.AddMinutes(-1),
            ObservedAtUtc = now.AddMinutes(-1), QuotaRevision = 3,
            Windows = new List<SourceQuotaWindow>
            {
                new SourceQuotaWindow { Name = AntigravityQuotaBuckets.GeminiWeekly, RemainingPercent = 95m,
                    ResetsAtUtc = now.AddDays(6), ObservedAtUtc = now.AddMinutes(-1), HasReportedResetTime = true },
                new SourceQuotaWindow { Name = AntigravityQuotaBuckets.ClaudeGptWeekly, RemainingPercent = 40m,
                    ObservedAtUtc = now.AddMinutes(-1) }
            }
        };
        var gemini = new QuotaHistory(Path.Combine(directory, "gemini"));
        var claude = new QuotaHistory(Path.Combine(directory, "claude"));
        string path = Path.Combine(directory, "source-quotas", "antigravity.json");
        SourceQuotaStatusLine.StoreAntigravitySnapshot(path, legacy, gemini, claude);
        string historyPath = Directory.GetFiles(Path.Combine(directory, "gemini"), "*.jsonl").Single();
        string oldHistory = File.ReadAllText(historyPath);
        SourceQuotaSnapshot resolved = SourceQuotaStatusLine.RefreshAntigravityAsync(CancellationToken.None,
            token => fresh, () => legacy, value => SourceQuotaStatusLine.StoreAntigravitySnapshot(path, value, gemini, claude))
            .GetAwaiter().GetResult();
        var overview = QuotaOverview.Build(null, null, resolved, null);
        Check(resolved.PlanRevisionId != legacy.PlanRevisionId && resolved.QuotaRevision == 4 &&
            resolved.Windows.Count == 1 && resolved.FindWindow(AntigravityQuotaBuckets.GeminiWeekly).RemainingPercent == 91.46m &&
            overview.Entries[2].PlanType == "Free" && overview.Entries[3].PlanType == "Free" &&
            overview.Entries[3].Weekly == null && legacy.Windows.Count == 2,
            "AGY: first user-tier check keeps only newly reported weekly quota, even at the legacy reset time");
        var reread = new JavaScriptSerializer().Deserialize<SourceQuotaSnapshot>(File.ReadAllText(path));
        var again = SourceQuotaStatusLine.MergeAntigravitySnapshot(reread,
            SourceQuotaStatusLine.ParseAntigravityDesktop(status, quotas, now.AddSeconds(1)));
        Check(reread.PlanType == "Free" && again.PlanRevisionId == resolved.PlanRevisionId,
            "AGY: a plan confirmed from the user tier survives a restart without a second migration");
        Check(File.ReadAllText(historyPath).StartsWith(oldHistory, StringComparison.Ordinal) &&
            Directory.GetFiles(Path.Combine(Path.GetDirectoryName(path), "previous-plans")).Length == 1,
            "AGY: correcting the label preserves prior samples and archives the previous quota");
        Check(SourceQuotaStatusLine.MergeAntigravitySnapshot(reread, fresh) == null &&
            !SourceQuotaStatusLine.StoreAntigravitySnapshot(path, resolved, gemini, claude),
            "AGY: replaying the corrected observation does not rewrite the disk snapshot");
    }

    private static void VerifyAntigravityPlan(string directory)
    {
        DateTime now = LocalNoonUtc(Day);
        SourceQuotaSnapshot planOnly = AntigravityReading(" Google AI Pro ", null, null, now);
        Check(planOnly != null && planOnly.PlanType == "Pro" && planOnly.PlanObservedAtUtc == now &&
            planOnly.Windows.Count == 0 && planOnly.ObservedAtUtc == default(DateTime),
            "Antigravity plan: accept a confirmed tier before quotas arrive and keep timestamps distinct");

        DateTime oldReset = now.AddHours(2);
        SourceQuotaSnapshot pro = SourceQuotaStatusLine.MergeAntigravitySnapshot(null,
            AntigravityReading("Pro", 0.68m, oldReset, now));
        var gemini = new QuotaHistory(Path.Combine(directory, "gemini"));
        var claudeGpt = new QuotaHistory(Path.Combine(directory, "claude-gpt"));
        string cache = Path.Combine(directory, "source-quotas", "antigravity.json");
        Check(SourceQuotaStatusLine.StoreAntigravitySnapshot(cache, pro, gemini, claudeGpt),
            "Antigravity plan: store the original quota and history");
        string quotaHistory = Path.Combine(directory, "gemini", now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".jsonl");
        string before = File.ReadAllText(quotaHistory);
        string older = Path.Combine(directory, "gemini", "2020-01-01.jsonl");
        File.WriteAllText(older, before);

        SourceQuotaSnapshot free = SourceQuotaStatusLine.MergeAntigravitySnapshot(pro,
            AntigravityReading("Free", 0.68m, oldReset, now.AddSeconds(5)));
        var credits = new AntigravityCreditsSnapshot { PlanRevisionId = pro.PlanRevisionId };
        Check(free.PlanType == "Free" && free.PlanRevisionId != pro.PlanRevisionId &&
            free.Windows.Count == 0 && free.ObservedAtUtc == default(DateTime) &&
            free.IsNewerThan(pro) && credits.MatchesPlan(pro) && !credits.MatchesPlan(free),
            "Antigravity plan: a downgrade immediately retires Pro balances even when the same reply contains them");
        Check(SourceQuotaStatusLine.MergeAntigravitySnapshot(free, planOnly) == null &&
            SourceQuotaStatusLine.MergeAntigravitySnapshot(free,
                AntigravityReading("unknown", 0.20m, oldReset, now.AddSeconds(6))) == null &&
            AntigravityReading("unknown", null, null, now) == null,
            "Antigravity plan: out-of-order and unattributed replies cannot confirm a new tier's quota");
        SourceQuotaSnapshot echoed = SourceQuotaStatusLine.MergeAntigravitySnapshot(free,
            AntigravityReading("Free", 0.61m, oldReset, now.AddSeconds(7)));
        Check(echoed.Windows.Count == 0, "Antigravity plan: percentage changes on the previous reset window are still pending");
        Check(SourceQuotaStatusLine.StoreAntigravitySnapshot(cache, free, gemini, claudeGpt) &&
            SourceQuotaStatusLine.StoreAntigravitySnapshot(cache, echoed, gemini, claudeGpt) &&
            File.ReadAllText(quotaHistory) == before && File.ReadAllText(older) == before &&
            Directory.GetFiles(Path.Combine(Path.GetDirectoryName(cache), "previous-plans")).Length == 1,
            "Antigravity plan: a plan-only change preserves both the raw prior snapshot and existing history");

        SourceQuotaSnapshot olderCycle = SourceQuotaStatusLine.MergeAntigravitySnapshot(echoed,
            AntigravityReading("Free", 0.52m, now.AddHours(3), now.AddSeconds(8)));
        Check(olderCycle.Windows.Count == 0,
            "Antigravity plan: a different reset deadline that started before the switch is still ambiguous");
        SourceQuotaSnapshot confirmed = SourceQuotaStatusLine.MergeAntigravitySnapshot(olderCycle,
            AntigravityReading("Free", 0m, now.AddHours(5).AddMinutes(1), now.AddSeconds(9)));
        Check(confirmed.FindWindow(AntigravityQuotaBuckets.GeminiFiveHours).RemainingPercent == 0m &&
            confirmed.FindWindow(AntigravityQuotaBuckets.GeminiWeekly) == null &&
            SourceQuotaStatusLine.StoreAntigravitySnapshot(cache, confirmed, gemini, claudeGpt) &&
            !SourceQuotaStatusLine.StoreAntigravitySnapshot(cache, confirmed, gemini, claudeGpt) &&
            gemini.Read(now, now.AddMinutes(1)).Count == 2 && File.ReadAllText(quotaHistory).StartsWith(before, StringComparison.Ordinal) &&
            File.ReadAllText(older) == before,
            "Antigravity plan: verified new windows append once, preserving zero, missing and old records");
        SourceQuotaSnapshot restored = SourceQuotaStatusLine.MergeAntigravitySnapshot(confirmed,
            AntigravityReading("Pro", null, null, now.AddSeconds(10)));
        Check(restored.PlanRevisionId != pro.PlanRevisionId && restored.PlanType == "Pro" &&
            restored.Windows.Count == 0 &&
            QuotaOverview.Build(null, null, restored, null).Entries[2].GetStatus(now) == QuotaOverviewStatus.AwaitingSync &&
            restored.GetAntigravityGroup(AntigravityQuotaGroup.Gemini, includePending: true).Primary == null,
            "Antigravity plan: returning to Pro creates a new revision and the overview and pet wait for quota");
        SourceQuotaSnapshot oldProReply = SourceQuotaStatusLine.MergeAntigravitySnapshot(restored,
            AntigravityReading("Pro", 0.31m, oldReset, now.AddSeconds(11)));
        Check(oldProReply.Windows.Count == 0 &&
            SourceQuotaStatusLine.MergeAntigravitySnapshot(oldProReply,
                AntigravityReading("Pro", 0.74m, now.AddHours(5).AddMinutes(3), now.AddSeconds(12))).Windows.Count == 1,
            "Antigravity plan: an older Pro reset anchor stays retired when Pro returns");

        SourceQuotaSnapshot noReset = SourceQuotaStatusLine.MergeAntigravitySnapshot(null,
            AntigravityReading("Pro", 0.42m, null, now));
        SourceQuotaSnapshot switchWithoutReset = SourceQuotaStatusLine.MergeAntigravitySnapshot(noReset,
            AntigravityReading("Free", null, null, now.AddMinutes(1)));
        SourceQuotaSnapshot newCycle = SourceQuotaStatusLine.MergeAntigravitySnapshot(switchWithoutReset,
            AntigravityReading("Free", 0.89m, now.AddHours(6), now.AddMinutes(2)));
        Check(newCycle.Windows.Count == 1,
            "Antigravity plan: a full new window after the change can recover a prior reading with no reset time");
        SourceQuotaSnapshot legacy = AntigravityReading("Pro", 0.6m, oldReset, now);
        SourceQuotaSnapshot verified = SourceQuotaStatusLine.MergeAntigravitySnapshot(legacy,
            AntigravityReading("Pro", null, null, now.AddSeconds(1)));
        Check(verified.Windows.Count == 0 && verified.PlanRevisionId != null && legacy.Windows.Count == 1,
            "Antigravity plan: a legacy cache stays readable but its quota is not attached to the newly verified tier");
    }

    private static void VerifyAntigravityDesktopStatus()
    {
        DateTime now = LocalNoonUtc(Day);
        const string status = "{\"userStatus\":{\"userTier\":{\"name\":\"Google AI Pro\"}}}";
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
        Check(GeminiWebQuota.ParsePage(page.Replace("24% used", "—"), now, timeZone).Secondary == null &&
            GeminiWebQuota.ParsePage(page.Replace("24% used", "103% used"), now, timeZone).Secondary == null &&
            GeminiWebQuota.ParsePage("Sign in to Gemini", now, timeZone) == null,
            "Gemini web: partial observations retain valid windows and never turn an invalid value into a quota");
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
        Check(provider.Load() == null && refresh().PlanRevisionId != null && provider.Load().IsStale &&
            provider.IsObservationConfirmed(quota.FetchedAtUtc) &&
            provider.ReadHistory(now, now.AddHours(1)).Count == 1,
            "Gemini web: reading an open usage page saves a separate quota snapshot and history");
        UsageSnapshot cached = provider.Load();
        Check(cached.PlanType == "Google AI Pro" && cached.Primary.RemainingPercentExact == 56.75m &&
            cached.Secondary.RemainingPercentExact == 76m && cached.LocalTokenUsage == null,
            "Gemini web: the plan and both quota windows survive cache reload");
        visible = GeminiWebQuota.ParsePage(page, now.AddMinutes(2), timeZone);
        Check(refresh().FetchedAtUtc == visible.FetchedAtUtc && provider.Load().FetchedAtUtc == visible.FetchedAtUtc &&
            provider.ReadHistory(now, now.AddHours(1)).Count == 1,
            "Gemini web: rereading an unchanged page updates capture time without duplicating history");
        visible = null;
        Check(refresh() == null && refresh() == null && provider.Load().FetchedAtUtc == now.AddMinutes(2) &&
            !provider.IsObservationConfirmed(now.AddMinutes(2)) &&
            provider.ReadHistory(now, now.AddHours(1)).Count == 1,
            "Gemini web: a closed or unreadable page preserves the snapshot and history");
        visible = GeminiWebQuota.ParsePage(page.Replace("43.25% used", "50% used"), now.AddMinutes(3), timeZone);
        UsageSnapshot refreshed = refresh();
        Check(refreshed != null && provider.Load().Primary.RemainingPercentExact == 50m &&
            provider.IsObservationConfirmed(visible.FetchedAtUtc) &&
            provider.ReadHistory(now, now.AddHours(1)).Count == 2,
            "Gemini web: reopening the official page accepts the next quota reading");

        string path = Path.Combine(directory, "gemini-web-quota-history", now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".jsonl");
        string originalHistory = File.ReadAllText(path);
        visible = GeminiWebQuota.ParsePage("Usage limits\nFree", now.AddMinutes(4), timeZone);
        UsageSnapshot free = refresh();
        Check(free.PlanType == "Free" && free.IsNewerQuotaThan(refreshed) && free.Primary == null && free.Secondary == null &&
            free.PlanRevisionId != refreshed.PlanRevisionId && provider.IsPlanConfirmed(visible.PlanObservedAtUtc) &&
            !provider.IsObservationConfirmed(refreshed.FetchedAtUtc) &&
            File.ReadAllText(path) == originalHistory,
            "Gemini web: downgrade is visible even if the official page has no active windows");
        Check(QuotaOverview.Build(null, free, null, null).Entries[1].GetStatus(now) == QuotaOverviewStatus.AwaitingSync,
            "Gemini web: the overview shows waiting for a plan-only change");
        visible = GeminiWebQuota.ParsePage(page.Replace("PRO", "Upgrade to Pro"), now.AddMinutes(5), timeZone);
        provider.MarkOffline();
        Check(refresh() == null && provider.Load().PlanType == "Free" && provider.Load().Primary == null &&
            !provider.IsPlanConfirmed(free.PlanObservedAtUtc),
            "Gemini web: missing evidence or a marketing label leaves an offline plan cache");
        visible = GeminiWebQuota.ParsePage("Usage limits\nFree\nWeekly limit\n100% used", now.AddMinutes(6), timeZone);
        UsageSnapshot partial = refresh();
        Check(partial.Primary == null && partial.Secondary.RemainingPercentExact == 0m &&
            partial.PlanRevisionId == free.PlanRevisionId && provider.IsObservationConfirmed(partial.FetchedAtUtc),
            "Gemini web: reconnect accepts a single true zero for the verified tier");
        visible = GeminiWebQuota.ParsePage(page.Replace("PRO", "Ultra").Replace("24% used", "—"), now.AddMinutes(7), timeZone);
        UsageSnapshot ultra = refresh();
        Check(ultra.PlanType == "Google AI Ultra" && ultra.Primary.RemainingPercentExact == 56.75m &&
            ultra.Secondary == null && ultra.PlanRevisionId != free.PlanRevisionId, "Gemini web: upgrade uses only same-page values");
        visible = GeminiWebQuota.ParsePage("Usage limits\nPro\nWeekly limit\n4% used", now.AddMinutes(8), timeZone);
        UsageSnapshot restored = refresh();
        Check(restored.PlanType == "Google AI Pro" && restored.PlanRevisionId != refreshed.PlanRevisionId &&
            restored.Primary == null && restored.Secondary.RemainingPercentExact == 96m &&
            File.ReadAllText(path).StartsWith(originalHistory, StringComparison.Ordinal),
            "Gemini web: returning to Pro does not reuse the previous Pro quota or rewrite earlier samples");

        var json = new JavaScriptSerializer();
        string cachePath = Path.Combine(directory, "source-quotas", "gemini-web.json");
        File.WriteAllText(cachePath, json.Serialize(new
        {
            ProviderId = "gemini-web", PlanType = "Free", FetchedAtUtc = now.AddMinutes(9),
            Primary = new UsageWindowSnapshot { WindowDurationMinutes = 300, UsedPercent = 81 }
        }));
        var afterRollback = new GeminiWebQuota(directory, token => null);
        Check(afterRollback.Load().PlanType == "Free" && afterRollback.Load().IsStale &&
            afterRollback.Load().PlanRevisionId == null && afterRollback.Load().Primary.UsedPercent == 81 &&
            !afterRollback.IsPlanConfirmed(afterRollback.Load().PlanObservedAtUtc) &&
            File.ReadAllText(path).StartsWith(originalHistory, StringComparison.Ordinal),
            "Gemini web: cache written by the earlier schema stays readable as unverified after re-upgrading");
        UsageSnapshot migrated = GeminiWebQuota.MergeObservation(afterRollback.Load(),
            GeminiWebQuota.ParsePage("Usage limits\nFree", now.AddMinutes(10), timeZone));
        Check(migrated.Primary == null && migrated.PlanRevisionId != null,
            "Gemini web: verifying a legacy plan alone leaves the old quota unassigned");
    }

    private static void VerifyPlanChangesKeepUsageLedger(string directory)
    {
        DateTime now = LocalNoonUtc(Day);
        string ledgerPath = Path.Combine(directory, "usage-ledger.json");
        var call = new LocalUsageScanner.UsageLedgerEvent
        {
            Fingerprint = "qa-original:1", EventUtc = now, SessionId = "qa-original",
            Model = "claude-sonnet-4-6", InputTokens = 100, OutputTokens = 25, TotalTokens = 125
        };
        var calls = new[] { call };
        LocalTokenUsageSnapshot before = LocalUsageScanner.ReconcileAntigravity(ledgerPath, calls, 1, Day,
            CancellationToken.None, false);
        byte[] original = File.ReadAllBytes(ledgerPath);
        string sourceQuotas = Path.Combine(directory, "source-quotas");
        string antigravityPath = Path.Combine(sourceQuotas, "antigravity.json");
        var agGemini = new QuotaHistory(Path.Combine(directory, "ag-gemini"));
        var agClaude = new QuotaHistory(Path.Combine(directory, "ag-claude"));
        SourceQuotaSnapshot ag = null;
        UsageSnapshot geminiObservation = null;
        var gemini = new GeminiWebQuota(directory, token => geminiObservation);
        foreach (string tier in new[] { "Pro", "Free", "Ultra", "Pro" })
        {
            now = now.AddMinutes(1);
            ag = SourceQuotaStatusLine.MergeAntigravitySnapshot(ag, AntigravityReading(tier, 0.5m, now.AddHours(2), now));
            Check(SourceQuotaStatusLine.StoreAntigravitySnapshot(antigravityPath, ag, agGemini, agClaude),
                "Refreshing Antigravity saves only its quota data");
            geminiObservation = GeminiWebQuota.ParsePage("Usage limits\n" + tier + "\nWeekly limit\n34% used",
                now, TimeZoneInfo.Utc);
            Check(gemini.RefreshAsync(CancellationToken.None).GetAwaiter().GetResult() != null,
                "Refreshing Gemini web saves only its own quota data");
            Check(File.ReadAllBytes(ledgerPath).SequenceEqual(original),
                "Upgrade, downgrade and restoration leave each pre-existing usage event intact");
        }
        LocalTokenUsageSnapshot repeated = LocalUsageScanner.ReconcileAntigravity(ledgerPath, new[] { call, call }, 2, Day,
            CancellationToken.None, false);
        var json = new JavaScriptSerializer();
        var saved = (Dictionary<string, object>)json.DeserializeObject(File.ReadAllText(ledgerPath));
        Check(before.Lifetime.TotalTokens == 125 && before.Lifetime.EstimatedCostUsd > 0 &&
            repeated.Today.TotalTokens == before.Today.TotalTokens && repeated.Last30Days.TotalTokens == before.Last30Days.TotalTokens &&
            repeated.Lifetime.TotalTokens == before.Lifetime.TotalTokens &&
            repeated.Lifetime.EstimatedCostUsd == before.Lifetime.EstimatedCostUsd &&
            ((object[])saved["Events"]).Length == 1,
            "Replayed usage counts one call, while today's, monthly and lifetime Token and cost totals agree");
    }

    private static void VerifyAnnualReport(string root)
    {
        Directory.CreateDirectory(root);
        string[] paths = { Path.Combine(root, "a.json"), Path.Combine(root, "b.json"), Path.Combine(root, "c.json") };
        DateTime start = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Local);
        DateTime now = start.AddYears(1).AddSeconds(-1).ToUniversalTime();
        Func<DateTime, int, string, object> record = (at, count, id) => new
        {
            Fingerprint = id, EventUtc = at.ToUniversalTime(), Model = id == "second" ? "QA" : "qa",
            TotalTokens = count, HasPriceEstimate = id != "second", EstimatedCostUsd = 0.25m
        };
        var json = new JavaScriptSerializer();
        string saved = json.Serialize(new
        {
            Version = 1, BaselineLifetime = new { TotalTokens = 9999999 },
            Events = new[] {
                record(start.AddSeconds(-1), 99, "prior"), record(start, 40, "first"),
                record(start, 40, "first"), record(start.AddMinutes(30), 10, "second"),
                record(start.AddMinutes(61), 1, "new run"), record(start.AddDays(59), 5, "leap"),
                record(start.AddDays(60), 7, "march"), record(start.AddYears(1), 80, "future")
            }
        });
        File.WriteAllText(paths[0], saved);
        File.WriteAllText(paths[1], json.Serialize(new { Version = 1, Events = new[] { record(start.AddMinutes(18), 36, "first") } }));
        var years = AnnualUsage.Read(now, CancellationToken.None, paths);
        var report = years[0];
        Check(years.Count == 2 && report.Year == 2024 && report.Total == 99 && years[1].Total == 99 &&
            report.Daily.Length == 366 && report.Daily[59] == 5 && report.PartialSources == "",
            "Annual: local midnight, leap day, undated baseline, absent provider and duplicate events");
        Check(report.ActiveDays == 3 && report.LongestStreak == 2 && report.PeakDay == start &&
            report.LongestRun == TimeSpan.FromMinutes(30) && report.Hourly[0] == 98 && report.Hourly[1] == 1,
            "Annual: gaps break runs and consecutive days span leap month boundaries");
        Check(report.Platforms.SequenceEqual(new long[] { 63, 36, 0 }) && report.Models.Count == 1 &&
            report.Models["QA"] == 99 && report.CostUsd == 1.25m && report.Priced == 89,
            "Annual: separate source identities, case-insensitive model totals and partial estimates");
        var midnight = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Local);
        string rolloverPath = Path.Combine(root, "rollover.json");
        string rolloverData = json.Serialize(new
        {
            Version = 1, Events = new[] {
                record(midnight.AddSeconds(-1), 120, "december"),
                record(midnight, 35, "january"), record(midnight, 35, "january")
            }
        });
        File.WriteAllText(rolloverPath, rolloverData);
        var december = AnnualUsage.Read(midnight.AddSeconds(-1).ToUniversalTime(), CancellationToken.None, rolloverPath);
        var nextDecember = AnnualUsage.Read(midnight.AddYears(1).AddSeconds(-1).ToUniversalTime(), CancellationToken.None, rolloverPath);
        Check(december.Count == 1 && december[0].Year == 2026 && december[0].Total == 120 &&
            nextDecember.Count == 2 && nextDecember[0].Year == 2027 && nextDecember[0].Total == 35 &&
            nextDecember[1].Year == 2026 && nextDecember[1].Total == december[0].Total &&
            nextDecember[1].CostUsd == december[0].CostUsd && File.ReadAllText(rolloverPath) == rolloverData,
            "Annual: local 2027 rollover keeps 2026 totals and prices without duplicate events or writes");
        File.WriteAllText(paths[2], "{");
        File.WriteAllText(paths[2] + ".bak", json.Serialize(new { Version = 1, Events = new[] { record(start, 8, "first") } }));
        var fallback = AnnualUsage.Read(now, CancellationToken.None, paths)[0];
        Check(fallback.Total == 107 && fallback.PartialSources == "Claude Code" && File.ReadAllText(paths[0]) == saved &&
            File.ReadAllText(paths[2]) == "{" && !File.Exists(paths[0] + ".bak"),
            "Annual: backup is marked and read alone, no repair or ledger writes");
        Check(AnnualUsage.Read(now, CancellationToken.None, Path.Combine(root, "absent"))[0].Total == 0,
            "Annual: empty accounts have no invented active days");
        bool cancelled = false;
        try { AnnualUsage.Read(now, new CancellationToken(true), paths); }
        catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled, "Annual: closing the report cancels pending work");
    }

    private static void VerifyCurrentPlans(string root)
    {
        DateTime start = DateTime.UtcNow.AddSeconds(-10);
        // History JSON stores UTC timestamps at millisecond precision.
        start = start.AddTicks(-(start.Ticks % TimeSpan.TicksPerMillisecond));
        UsageSnapshot page = GeminiWebQuota.ParsePage("Usage limits\nPRO\nCurrent usage\n10% used", start, TimeZoneInfo.Utc);
        var web = new GeminiWebQuota(root, token => page);
        UsageSnapshot pro = web.RefreshAsync(CancellationToken.None).GetAwaiter().GetResult();
        Check(web.CurrentPlan(pro) == "Google AI Pro" &&
            new GeminiWebQuota(root, token => null).CurrentPlan(web.Load()) == null,
            "Gemini: a cache with a recent timestamp still needs session proof");
        page = GeminiWebQuota.ParsePage("Usage limits\nCurrent usage\n21% used", start.AddSeconds(1), TimeZoneInfo.Utc);
        UsageSnapshot quotaOnly = web.RefreshAsync(CancellationToken.None).GetAwaiter().GetResult();
        UsageSnapshot savedPro = new GeminiWebQuota(root, token => null).Load();
        Check(quotaOnly != null && web.CurrentPlan(quotaOnly) == null && web.CurrentPlan(pro) == null &&
            quotaOnly.PlanType == null && quotaOnly.PlanRevisionId == null && quotaOnly.Primary.UsedPercent == 21 &&
            web.IsObservationConfirmed(quotaOnly.FetchedAtUtc) && savedPro.PlanType == "Google AI Pro" &&
            savedPro.Primary.UsedPercent == 10 && web.ReadHistory(start, start.AddMinutes(1)).Count == 1,
            "Gemini: new quota without a badge is visible separately and leaves the Pro cache and history intact");
        page = GeminiWebQuota.ParsePage("Usage limits\nWeekly limit\n0% used", start.AddMilliseconds(1500), TimeZoneInfo.Utc);
        UsageSnapshot weeklyOnly = web.RefreshAsync(CancellationToken.None).GetAwaiter().GetResult();
        Check(weeklyOnly.Primary == null && weeklyOnly.Secondary.UsedPercent == 0 &&
            weeklyOnly.IsNewerQuotaThan(quotaOnly) && weeklyOnly.PlanType == null,
            "Gemini: no older windows fill in missing data without plan evidence");
        web.MarkOffline();
        Check(web.Load().IsStale && web.Load().Secondary.UsedPercent == 0 && !web.IsObservationConfirmed(weeklyOnly.FetchedAtUtc),
            "Gemini: going offline keeps the latest unattributed reading pending");
        UsageSnapshot sameTier = GeminiWebQuota.MergeObservation(weeklyOnly,
            GeminiWebQuota.ParsePage("Usage limits\nPro", start.AddSeconds(2), TimeZoneInfo.Utc));
        Check(sameTier.PlanRevisionId == pro.PlanRevisionId && sameTier.Primary != null &&
            sameTier.Primary.UsedPercent == 10 && sameTier.Secondary == null &&
            sameTier.FetchedAtUtc == pro.FetchedAtUtc && sameTier.IsStale,
            "Gemini: same-tier reconfirmation keeps only the previously verified quota as stale");
        page = GeminiWebQuota.ParsePage("Usage limits\nFree", start.AddSeconds(2), TimeZoneInfo.Utc);
        UsageSnapshot free = web.RefreshAsync(CancellationToken.None).GetAwaiter().GetResult();
        Check(web.CurrentPlan(free) == "Free" && free.Primary == null && free.Secondary == null &&
            web.CurrentPlan(pro) == null && free.IsNewerQuotaThan(weeklyOnly) &&
            web.ReadHistory(start, start.AddMinutes(1)).Count == 1,
            "Gemini: confirmed Free is visible independently of a new quota");
        var ag = SourceQuotaStatusLine.RefreshAntigravityAsync(CancellationToken.None,
            token => AntigravityReading("Pro", 0.58m, null, start), () => null, ignored => { }).GetAwaiter().GetResult();
        var overview = QuotaOverview.Build(null, pro, ag, null);
        Check(overview.Entries[1].PlanType == null && overview.Entries[2].PlanType == "Pro" &&
            overview.Entries[3].PlanType == "Pro" && web.CurrentPlan(free) == "Free",
            "Overview: matching timestamps across products do not confirm another product's old plan");
        SourceQuotaSnapshot unassigned = SourceQuotaStatusLine.RefreshAntigravityAsync(CancellationToken.None,
            token => AntigravityReading(null, 0.32m, null, start.AddSeconds(3)), () => ag, ignored => { })
            .GetAwaiter().GetResult();
        overview = QuotaOverview.Build(null, pro, unassigned, null);
        Check(unassigned != null && unassigned.IsNewerThan(ag) && unassigned.PlanRevisionId == null &&
            !SourceQuotaStatusLine.IsAntigravityQuotaStale(unassigned.ObservedAtUtc) &&
            overview.Entries.Skip(1).All(entry => entry.PlanType == null) &&
            overview.Entries[2].FiveHours.RemainingPercent == 32m && ag.PlanType == "Pro" &&
            ag.FindWindow(AntigravityQuotaBuckets.GeminiFiveHours).RemainingPercent == 58m,
            "AGY: current desktop quota is independent of the unconfirmed Pro cache");
        string agCache = Path.Combine(root, "source-quotas", "antigravity.json");
        var agHistory = new QuotaHistory(Path.Combine(root, "agy-history"));
        Check(SourceQuotaStatusLine.StoreAntigravitySnapshot(agCache, ag, agHistory, agHistory),
            "AGY: persist the verified fixture before testing a partial response");
        string original = File.ReadAllText(agCache);
        Check(!SourceQuotaStatusLine.StoreAntigravitySnapshot(agCache, unassigned, agHistory, agHistory) &&
            File.ReadAllText(agCache) == original && agHistory.Read(start, start.AddMinutes(1)).Count == 1,
            "AGY: an unattributed reading cannot rewrite the confirmed balance or its history");
        var reconfirmed = SourceQuotaStatusLine.MergeAntigravitySnapshot(unassigned,
            AntigravityReading("Pro", null, null, start.AddSeconds(4)));
        var downgraded = SourceQuotaStatusLine.MergeAntigravitySnapshot(unassigned,
            AntigravityReading("Free", 0.32m, null, start.AddSeconds(4)));
        Check(reconfirmed.PlanRevisionId == ag.PlanRevisionId && reconfirmed.Windows.Count == 1 &&
            reconfirmed.Windows[0].RemainingPercent == 58m && reconfirmed.ObservedAtUtc == ag.ObservedAtUtc &&
            SourceQuotaStatusLine.IsAntigravityQuotaStale(reconfirmed.ObservedAtUtc) &&
            downgraded.PlanRevisionId != ag.PlanRevisionId && downgraded.Windows.Count == 0 &&
            downgraded.RetiredWindows.Exists(window => window.RemainingPercent == 58m),
            "AGY: reconfirming or changing membership never adopts an unattributed window");
        Check(UsageRefreshPolicy.CurrentPlan("Pro", start, true, start.AddMinutes(12)) == null &&
            UsageRefreshPolicy.CurrentPlan("Pro", start, true, start.AddMinutes(-1)) == null,
            "Membership: an expired plan or clock rollback cannot keep a paid badge live");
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
