using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Threading;
using System.Web.Script.Serialization;

namespace UsagePeek
{
    internal enum AdditionalUsageSource
    {
        ClaudeCode,
        Antigravity
    }

    internal sealed class AdditionalUsageTotals
    {
        public long Today { get; private set; }
        public long Yesterday { get; private set; }
        public long Last30Days { get; private set; }
        public long LocalTotal { get; private set; }
        public bool Partial { get; set; }
        public readonly Dictionary<DateTime, long> RecentDays = new Dictionary<DateTime, long>();
        public LocalTokenUsageSnapshot LocalUsage { get; private set; }
        public EstimateAudit EstimateAudit { get; internal set; }

        internal void SetLocalUsage(LocalTokenUsageSnapshot usage, DateTime localToday)
        {
            LocalUsage = usage;
            Today = usage.Today.TotalTokens;
            Yesterday = usage.Yesterday.TotalTokens;
            Last30Days = usage.Last30Days.TotalTokens;
            LocalTotal = usage.Lifetime.TotalTokens;
            if (usage.DailyHistory == null) { Partial = true; return; }
            foreach (KeyValuePair<DateTime, LocalUsageDay> day in usage.DailyHistory)
                if (day.Key >= localToday.AddDays(-6) && day.Key <= localToday)
                    RecentDays[day.Key] = day.Value.TotalTokens;
        }

    }

    internal static class AdditionalUsageReader
    {
        internal const int MaximumLogLineLength = 8 * 1024 * 1024;
        private static readonly DateTime UnixEpoch =
            new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private static readonly object EstimateAuditSync = new object();

        public static AdditionalUsageTotals Read(AdditionalUsageSource source, CancellationToken cancellation)
        {
            bool claudeCode = source == AdditionalUsageSource.ClaudeCode;
            string root = claudeCode ? ResolveClaudeCodeProjects()
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini");
            AdditionalUsageTotals totals = Read(source, root, DateTime.Today, cancellation,
                claudeCode ? ClaudeCodeLedgerPath() : AntigravityLedgerPath());
            totals.EstimateAudit = claudeCode ? UpdateClaudeCodeEstimateAudit(totals.LocalUsage, null)
                : UpdateAntigravityEstimateAudit(totals.LocalUsage, null);
            return totals;
        }

        internal static string ResolveClaudeCodeProjects()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string config = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
            return Path.Combine(string.IsNullOrWhiteSpace(config) ? Path.Combine(home, ".claude") : config, "projects");
        }

        internal static AdditionalUsageTotals Read(AdditionalUsageSource source, string root,
            DateTime localToday, CancellationToken cancellation, string persistentLedgerPath = null)
        {
            AdditionalUsageTotals totals = new AdditionalUsageTotals();
            if (source == AdditionalUsageSource.Antigravity)
            {
                string path = persistentLedgerPath ?? Path.Combine(root, "usagepeek-antigravity-ledger.json");
                ReadAntigravity(root, path, localToday, totals, cancellation, persistentLedgerPath != null);
                return totals;
            }

            var events = new Dictionary<string, LocalUsageScanner.UsageLedgerEvent>(StringComparer.Ordinal);
            var sessionParents = new Dictionary<string, string>(StringComparer.Ordinal);
            int filesScanned = 0;
            try
            {
                JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = MaximumLogLineLength };
                foreach (string path in FindClaudeLogs(root, totals))
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (ReadClaudeLog(path, json, totals, events, cancellation, sessionParents, 0)) filesScanned++;
                }
            }
            catch (DirectoryNotFoundException) { }
            catch (IOException) { totals.Partial = true; }
            catch (UnauthorizedAccessException) { totals.Partial = true; }
            catch (SecurityException) { totals.Partial = true; }
            string claudeLedger = persistentLedgerPath ?? Path.Combine(root, "usagepeek-claude-code-ledger.json");
            totals.SetLocalUsage(LocalUsageScanner.ReconcileClaudeCode(claudeLedger,
                events.Values.Where(item => item.EventUtc.ToLocalTime().Date <= localToday.Date).ToList(),
                sessionParents, filesScanned, localToday, cancellation, persistentLedgerPath != null), localToday);
            return totals;
        }

        public static Dictionary<DateTime, LocalUsageDay> ReadAntigravityDailyHistory(DateTime firstDay, DateTime lastDay)
        {
            return new LocalUsageScanner(null, AntigravityLedgerPath(), null).ReadDailyHistory(firstDay, lastDay);
        }

        public static EstimateAudit UpdateAntigravityEstimateAudit(LocalTokenUsageSnapshot usage, CurrencyDisplayState currency)
        {
            return UpdateEstimateAudit("antigravity-estimate-audit.json", usage, currency);
        }

        public static Dictionary<DateTime, LocalUsageDay> ReadClaudeCodeDailyHistory(DateTime firstDay, DateTime lastDay)
        {
            return new LocalUsageScanner(null, ClaudeCodeLedgerPath(), null).ReadDailyHistory(firstDay, lastDay, true);
        }

        public static EstimateAudit UpdateClaudeCodeEstimateAudit(LocalTokenUsageSnapshot usage, CurrencyDisplayState currency)
        {
            return UpdateEstimateAudit("claude-code-estimate-audit.json", usage, currency);
        }

        private static EstimateAudit UpdateEstimateAudit(string fileName, LocalTokenUsageSnapshot usage,
            CurrencyDisplayState currency)
        {
            lock (EstimateAuditSync)
            {
                var cache = new UsageCache(Path.Combine(Path.GetDirectoryName(AntigravityLedgerPath()), fileName));
                UsageSnapshot saved = cache.Load();
                EstimateAudit audit = (saved == null ? null : saved.EstimateAudit) ?? new EstimateAudit();
                CurrencyDisplayState rate = currency ?? new CurrencyDisplayState
                {
                    UsdToCnyRate = audit.Current == null ? null : audit.Current.CnyRate,
                    RateDateUtc = audit.Current == null ? null : audit.Current.RateDateUtc
                };
                EstimateLedgerTotals previous = audit.Current == null ? null : audit.Current.Ledger;
                EstimateLedgerTotals candidate = usage == null ? null : usage.EstimateTotals;
                bool older = previous != null && candidate != null && previous.LedgerId == candidate.LedgerId &&
                    !candidate.CanCompareWith(previous);
                bool changed = older ? currency != null && audit.RecordRate(rate, DateTime.UtcNow) :
                    audit.RecordLedger(usage, rate, DateTime.UtcNow);
                if (changed) cache.Save(new UsageSnapshot { EstimateAudit = audit });
                return audit;
            }
        }

        internal static string AntigravityLedgerPath()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "UsagePeek", "antigravity-usage-ledger.json");
        }

        internal static string ClaudeCodeLedgerPath()
        {
            return Path.Combine(Path.GetDirectoryName(AntigravityLedgerPath()), "claude-code-usage-ledger.json");
        }

        private static void ReadAntigravity(string root, string ledgerPath, DateTime localToday,
            AdditionalUsageTotals totals, CancellationToken cancellation, bool fetchPublished)
        {
            var events = new Dictionary<string, LocalUsageScanner.UsageLedgerEvent>(StringComparer.Ordinal);
            int filesScanned = 0;
            try
            {
                foreach (string path in FindAntigravityDatabases(root, totals))
                {
                    cancellation.ThrowIfCancellationRequested();
                    string conversation = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                    totals.Partial |= !AntigravityUsageDatabase.Read(path, cancellation, generation =>
                    {
                        if (generation.AtUtc.ToLocalTime().Date > localToday.Date) return;
                        string key = AntigravityGenerationKey(conversation, generation.Index);
                        LocalUsageScanner.UsageLedgerEvent previous;
                        if (events.TryGetValue(key, out previous) && (previous.TotalTokens > generation.TotalTokens ||
                            previous.TotalTokens == generation.TotalTokens && previous.Model != "未知模型"))
                        {
                            if (generation.HasVerifiedTimestamp && !previous.HasVerifiedAntigravityTimestamp)
                            {
                                previous.EventUtc = generation.AtUtc;
                                previous.HasVerifiedAntigravityTimestamp = true;
                            }
                            return;
                        }

                        bool keepPreviousTime = !generation.HasVerifiedTimestamp &&
                            previous != null && previous.HasVerifiedAntigravityTimestamp;
                        LocalUsageScanner.UsageLedgerEvent item = LocalUsageScanner.UsageLedgerEvent.From(key,
                            keepPreviousTime ? previous.EventUtc : generation.AtUtc,
                            generation.Model ?? "未知模型", LocalUsageCategory.Unknown, new LocalUsageScanner.TokenVector
                            {
                                InputTokens = generation.InputTokens,
                                CachedInputTokens = generation.CachedInputTokens,
                                CacheWriteInputTokens = generation.CacheWriteInputTokens,
                                OutputTokens = generation.OutputTokens,
                                ReasoningOutputTokens = generation.ReasoningOutputTokens,
                                TotalTokens = generation.TotalTokens
                            }, conversation, null);
                        item.HasVerifiedAntigravityTimestamp = generation.HasVerifiedTimestamp || keepPreviousTime;
                        events[key] = item;
                    });
                    filesScanned++;
                }
            }
            catch (IOException) { totals.Partial = true; }
            catch (UnauthorizedAccessException) { totals.Partial = true; }
            catch (SecurityException) { totals.Partial = true; }
            catch (DllNotFoundException) { totals.Partial = true; }
            catch (EntryPointNotFoundException) { totals.Partial = true; }
            totals.SetLocalUsage(LocalUsageScanner.ReconcileAntigravity(ledgerPath, events.Values,
                filesScanned, localToday, cancellation, fetchPublished), localToday);
        }

        internal static string AntigravityGenerationKey(string conversation, long generationIndex)
        {
            return conversation + ":" + generationIndex.ToString(CultureInfo.InvariantCulture);
        }

        internal static IEnumerable<string> FindAntigravityDatabases(string root, AdditionalUsageTotals totals)
        {
            foreach (string store in ListPaths(root, "antigravity*", true, totals))
                foreach (string database in ListPaths(Path.Combine(store, "conversations"), "*.db", false, totals))
                    yield return database;
        }

        internal static IEnumerable<string> FindClaudeLogs(string root, AdditionalUsageTotals totals)
        {
            Stack<string> directories = new Stack<string>();
            directories.Push(root);
            while (directories.Count > 0)
            {
                string folder = directories.Pop();
                foreach (string path in ListPaths(folder, "*.jsonl", false, totals)) yield return path;
                foreach (string child in ListPaths(folder, "*", true, totals))
                {
                    // Project roots can be redirected. Skip nested junctions to avoid recursive loops.
                    try
                    {
                        if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0) directories.Push(child);
                    }
                    catch (IOException) { totals.Partial = true; }
                    catch (UnauthorizedAccessException) { totals.Partial = true; }
                }
            }
        }

        private static string[] ListPaths(string folder, string pattern, bool directories, AdditionalUsageTotals totals)
        {
            try
            {
                return directories ? Directory.GetDirectories(folder, pattern) : Directory.GetFiles(folder, pattern);
            }
            catch (DirectoryNotFoundException) { }
            catch (IOException) { totals.Partial = true; }
            catch (UnauthorizedAccessException) { totals.Partial = true; }
            return new string[0];
        }

        internal static bool ReadClaudeLog(string path, JavaScriptSerializer json, AdditionalUsageTotals totals,
            Dictionary<string, LocalUsageScanner.UsageLedgerEvent> events, CancellationToken cancellation,
            Dictionary<string, string> sessionParents, int tailBytes)
        {
            try
            {
                DirectoryInfo folder = Directory.GetParent(path);
                string logId = ClaudeIdentifier(Path.GetFileNameWithoutExtension(path));
                string parentSession = folder.Name == "subagents" && folder.Parent != null
                    ? ClaudeIdentifier(folder.Parent.Name) : null;
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                {
                    bool partialLine = tailBytes > 0 && stream.Length > tailBytes;
                    if (partialLine)
                    {
                        stream.Position = stream.Length - tailBytes - 1;
                        partialLine = stream.ReadByte() != '\n';
                    }
                    using (UsageLogReader reader = new UsageLogReader(stream, MaximumLogLineLength))
                    {
                        if (partialLine) reader.ReadPart(true);
                        string line;
                        while ((line = reader.ReadLine()) != null)
                        {
                            cancellation.ThrowIfCancellationRequested();
                            if (reader.HasContinuation) { totals.Partial = true; continue; }
                            if (line.IndexOf("\"assistant\"", StringComparison.Ordinal) < 0 ||
                                line.IndexOf("\"usage\"", StringComparison.Ordinal) < 0) continue;
                            ReadClaudeUsage(ParseObject(json, line), logId, parentSession, events, sessionParents, totals);
                        }
                    }
                }
                return true;
            }
            catch (IOException) { totals.Partial = true; return false; }
            catch (UnauthorizedAccessException) { totals.Partial = true; return false; }
        }

        private static void ReadClaudeUsage(IDictionary<string, object> record, string logId, string parentSession,
            Dictionary<string, LocalUsageScanner.UsageLedgerEvent> events, Dictionary<string, string> parents,
            AdditionalUsageTotals totals)
        {
            if (ReadText(record, "type") != "assistant") return;
            var message = ReadObject(record, "message");
            var usage = ReadObject(message, "usage");
            string id = ClaudeIdentifier(ReadText(message, "id"));
            DateTime timestamp;
            if (usage == null || id == null || !DateTime.TryParse(ReadText(record, "timestamp"),
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out timestamp)) return;

            var creation = ReadObject(usage, "cache_creation");
            long oneHour = Count(creation, "ephemeral_1h_input_tokens");
            decimal write = Math.Max(Count(usage, "cache_creation_input_tokens"),
                (decimal)oneHour + Count(creation, "ephemeral_5m_input_tokens"));
            long cached = Count(usage, "cache_read_input_tokens");
            decimal input = Count(usage, "input_tokens") + write + cached;
            long output = Count(usage, "output_tokens");
            decimal total = input + output;
            if (total > long.MaxValue) { totals.Partial = true; return; }
            if (total == 0) return;

            string session = ClaudeIdentifier(ReadText(record, "sessionId")) ?? logId;
            object sidechain;
            bool subagent = parentSession != null || record.TryGetValue("isSidechain", out sidechain) && true.Equals(sidechain);
            if (subagent)
            {
                string rootSession = parentSession ?? session;
                string agent = ClaudeIdentifier(ReadText(record, "agentId")) ?? (parentSession == null ? null : logId);
                if (rootSession != null && agent != null)
                {
                    session = rootSession + ":agent:" + agent;
                    if (parents != null) parents[session] = rootSession;
                }
            }
            string model = ClaudeIdentifier(ReadText(message, "model"));
            if (model != null && !model.StartsWith("claude-", StringComparison.OrdinalIgnoreCase)) model = null;
            var item = LocalUsageScanner.UsageLedgerEvent.From(id, timestamp, model ?? "未知模型",
                subagent ? LocalUsageCategory.Subagent : LocalUsageCategory.Conversation, new LocalUsageScanner.TokenVector
                {
                    TotalTokens = (long)total, InputTokens = (long)input, CachedInputTokens = cached,
                    CacheWriteInputTokens = (long)write, OneHourCacheWriteInputTokens = oneHour, OutputTokens = output
                }, session, null);
            LocalUsageScanner.UsageLedgerEvent previous;
            if (events.TryGetValue(id, out previous))
            {
                var owner = previous.Category == LocalUsageCategory.Conversation || item.Category != LocalUsageCategory.Conversation
                    ? previous : item;
                var largest = item.TotalTokens > previous.TotalTokens ? item : previous;
                largest.EventUtc = previous.EventUtc < item.EventUtc ? previous.EventUtc : item.EventUtc;
                largest.Category = owner.Category;
                largest.SessionId = owner.SessionId;
                if (largest.Model == "未知模型") largest.Model = previous.Model == "未知模型" ? item.Model : previous.Model;
                item = largest;
            }
            events[id] = item;
        }

        private static string ClaudeIdentifier(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 128) return null;
            foreach (char ch in value)
                if ((ch < 'a' || ch > 'z') && (ch < 'A' || ch > 'Z') && (ch < '0' || ch > '9') &&
                    ch != '-' && ch != '_' && ch != '.') return null;
            return value;
        }

        internal static IDictionary<string, object> ParseObject(JavaScriptSerializer json, string text)
        {
            try { return json.DeserializeObject(text) as IDictionary<string, object>; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        internal static IDictionary<string, object> ReadObject(IDictionary<string, object> parent, string key)
        {
            object value;
            return parent != null && parent.TryGetValue(key, out value) ? value as IDictionary<string, object> : null;
        }

        internal static string ReadText(IDictionary<string, object> parent, string key)
        {
            object value;
            return parent != null && parent.TryGetValue(key, out value) ? value as string : null;
        }

        internal static decimal? ReadNumber(IDictionary<string, object> parent, string key)
        {
            object value;
            if (parent == null || !parent.TryGetValue(key, out value) ||
                (!(value is int) && !(value is long) && !(value is decimal) && !(value is double))) return null;
            try { return Convert.ToDecimal(value, CultureInfo.InvariantCulture); }
            catch (OverflowException) { return null; }
        }

        private static long Count(IDictionary<string, object> values, string key)
        {
            decimal? number = ReadNumber(values, key);
            return number >= 0 && number <= long.MaxValue && decimal.Truncate(number.Value) == number
                ? (long)number.Value : 0;
        }

        internal static DateTime? FromUnixSeconds(long seconds)
        {
            return seconds > 0 && seconds <= 253402300799L ? (DateTime?)UnixEpoch.AddSeconds(seconds) : null;
        }
    }
}
