using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace UsagePeek
{
    internal sealed class SourceQuotaWindow
    {
        public string Name { get; set; }
        public decimal? RemainingPercent { get; set; }
        public decimal? RemainingAmount { get; set; }
        public DateTime? ResetsAtUtc { get; set; }
        public DateTime? ObservedAtUtc { get; set; }
        public bool Disabled { get; set; }
        public bool HasReportedResetTime { get; set; }

        public TimeSpan? GetResetCountdown(DateTime nowUtc)
        {
            if (!ResetsAtUtc.HasValue) return null;
            TimeSpan remaining = ResetsAtUtc.Value - nowUtc;
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }
    }

    internal sealed class SourceQuotaSnapshot
    {
        internal const string ClaudeCodeFiveHoursName = "5 小时";
        internal const string ClaudeCodeWeeklyName = "7 天";

        public DateTime ObservedAtUtc { get; set; }
        public List<SourceQuotaWindow> Windows { get; set; }
        public string PlanType { get; set; }
        public DateTime? PlanObservedAtUtc { get; set; }
        public bool PlanFromUserTier { get; set; }
        public string PlanRevisionId { get; set; }
        public DateTime? PlanChangedAtUtc { get; set; }
        public long QuotaRevision { get; set; }
        public List<SourceQuotaWindow> RetiredWindows { get; set; }
        public ClaudeCodeSpendLimit ClaudeSpendLimit { get; set; }
        internal int DesktopPort { get; set; }
        internal int DesktopProcessId { get; set; }
        internal bool FromBackgroundQuery { get; set; }
        internal AntigravityModelAccess ModelAccess { get; set; }
        internal SourceQuotaSnapshot LastAttributedQuota { get; set; }

        internal DateTime LatestObservationUtc
        {
            get { return ObservedAtUtc > PlanObservedAtUtc.GetValueOrDefault()
                ? ObservedAtUtc : PlanObservedAtUtc.GetValueOrDefault(); }
        }

        // Compare at the same precision as the JSON cache, including after a restart.
        internal long LatestObservationMilliseconds
        {
            get { return LatestObservationUtc.Ticks / TimeSpan.TicksPerMillisecond; }
        }

        internal bool IsNewerThan(SourceQuotaSnapshot previous)
        {
            return previous == null || (QuotaRevision != previous.QuotaRevision
                ? QuotaRevision > previous.QuotaRevision : LatestObservationMilliseconds > previous.LatestObservationMilliseconds);
        }

        public SourceQuotaWindow FindWindow(string bucketId)
        {
            return Windows == null ? null : Windows.Find(window => window != null && window.Name == bucketId);
        }

        public UsageSnapshot GetClaudeCodeQuota()
        {
            UsageWindowSnapshot session = ToUsageWindow(FindWindow(ClaudeCodeFiveHoursName), 300);
            UsageWindowSnapshot weekly = ToUsageWindow(FindWindow(ClaudeCodeWeeklyName), 10080);
            return session == null && weekly == null ? null : new UsageSnapshot
            {
                ProviderId = "claude-code",
                ProviderName = "Claude Code",
                Primary = session,
                Secondary = weekly,
                FetchedAtUtc = ObservedAtUtc
            };
        }

        public UsageSnapshot GetAntigravityGroup(AntigravityQuotaGroup group, bool isStale = false,
            bool observedWindowsOnly = false, bool includePending = false)
        {
            bool gemini = group == AntigravityQuotaGroup.Gemini;
            UsageWindowSnapshot session = ToUsageWindow(FindWindow(gemini
                ? AntigravityQuotaBuckets.GeminiFiveHours : AntigravityQuotaBuckets.ClaudeGptFiveHours), 300);
            UsageWindowSnapshot weekly = ToUsageWindow(FindWindow(gemini
                ? AntigravityQuotaBuckets.GeminiWeekly : AntigravityQuotaBuckets.ClaudeGptWeekly), 10080);
            if (observedWindowsOnly && session != null && session.ObservedAtUtc != ObservedAtUtc) session = null;
            if (observedWindowsOnly && weekly != null && weekly.ObservedAtUtc != ObservedAtUtc) weekly = null;
            DateTime observed = ObservedAtUtc;
            if (!observedWindowsOnly && (session != null || weekly != null))
            {
                DateTime? sessionAt = session == null ? null : session.ObservedAtUtc;
                DateTime? weeklyAt = weekly == null ? null : weekly.ObservedAtUtc;
                observed = sessionAt.GetValueOrDefault() > weeklyAt.GetValueOrDefault()
                    ? sessionAt.Value : (weeklyAt ?? sessionAt ?? ObservedAtUtc);
                isStale |= observed < ObservedAtUtc;
                if (includePending && sessionAt.HasValue && weeklyAt.HasValue && sessionAt.Value != weeklyAt.Value)
                {
                    isStale = true;
                    observed = sessionAt.Value < weeklyAt.Value ? sessionAt.Value : weeklyAt.Value;
                }
            }
            bool pending = session == null && weekly == null;
            if (pending && !(includePending && PlanType != null && IsAntigravityGroupPending(group))) return null;
            return new UsageSnapshot
            {
                ProviderId = "antigravity",
                ProviderName = gemini ? "Antigravity · Gemini" : "Antigravity · Claude / GPT",
                Primary = session,
                Secondary = weekly,
                FetchedAtUtc = observed,
                PlanRevisionId = PlanRevisionId,
                QuotaRevision = QuotaRevision,
                IsStale = isStale || pending
            };
        }

        internal bool IsAntigravityGroupPending(AntigravityQuotaGroup group)
        {
            bool gemini = group == AntigravityQuotaGroup.Gemini;
            return IsWindowPending(FindWindow(gemini ? AntigravityQuotaBuckets.GeminiFiveHours : AntigravityQuotaBuckets.ClaudeGptFiveHours)) ||
                IsWindowPending(FindWindow(gemini ? AntigravityQuotaBuckets.GeminiWeekly : AntigravityQuotaBuckets.ClaudeGptWeekly));
        }

        private static bool IsWindowPending(SourceQuotaWindow window)
        {
            return window == null || (!window.Disabled && !window.RemainingPercent.HasValue);
        }

        private static UsageWindowSnapshot ToUsageWindow(SourceQuotaWindow window, int minutes)
        {
            if (window == null || window.Disabled || !window.RemainingPercent.HasValue ||
                window.RemainingPercent < 0m || window.RemainingPercent > 100m) return null;
            decimal remaining = window.RemainingPercent.Value;
            int used = (int)Math.Round(100m - remaining, MidpointRounding.AwayFromZero);
            if (remaining > 0m && remaining < 100m) used = Math.Max(1, Math.Min(99, used));
            return new UsageWindowSnapshot
            {
                UsedPercent = used,
                RemainingPercentExact = remaining,
                ResetsAtUtc = window.ResetsAtUtc,
                ObservedAtUtc = window.ObservedAtUtc,
                WindowDurationMinutes = minutes,
                Label = minutes == 300 ? "5 小时窗口" : "7 天窗口"
            };
        }
    }

    internal enum AntigravityQuotaGroup { Gemini, ClaudeGpt }

    internal sealed class ClaudeCodeSpendLimit
    {
        public decimal? UsedPercent { get; set; }
        public decimal? UsedUsd { get; set; }
        public decimal? LimitUsd { get; set; }
        public DateTime? ResetsAtUtc { get; set; }
    }

    internal sealed class AntigravityCreditsSnapshot
    {
        public decimal RemainingCredits { get; set; }
        public DateTime ObservedAtUtc { get; set; }
        internal string PlanRevisionId { get; set; }

        internal bool MatchesPlan(SourceQuotaSnapshot quota)
        {
            return quota != null && PlanRevisionId != null && PlanRevisionId == quota.PlanRevisionId;
        }
    }

    internal static class AntigravityQuotaBuckets
    {
        public const string GeminiWeekly = "gemini-weekly";
        public const string GeminiFiveHours = "gemini-5h";
        public const string ClaudeGptWeekly = "3p-weekly";
        public const string ClaudeGptFiveHours = "3p-5h";

        internal static bool IsTracked(string key)
        {
            return key == GeminiWeekly || key == GeminiFiveHours ||
                key == ClaudeGptWeekly || key == ClaudeGptFiveHours;
        }
    }

    // Only the Windows connection state is checked between quota requests.
    // Startup, reconnect and the timer reserve a single refresh for all sources.
    internal sealed class UsageRefreshSchedule
    {
        internal const int NetworkCheckMilliseconds = 15000;
        private readonly Func<long> elapsedMilliseconds;
        private long nextPoll;

        internal UsageRefreshSchedule(Func<long> clock)
        {
            elapsedMilliseconds = clock;
        }

        internal void RecordAttempt()
        {
            Interlocked.Exchange(ref nextPoll, elapsedMilliseconds() + UsageRefreshPolicy.IntervalMilliseconds);
        }

        internal void Pause()
        {
            Interlocked.Exchange(ref nextPoll, 0);
        }

        internal long DeadlineMilliseconds { get { return Interlocked.Read(ref nextPoll); } }

        internal bool IsCurrentCycle(long deadline)
        {
            return deadline > elapsedMilliseconds() && deadline == DeadlineMilliseconds;
        }

        internal bool TryBeginPoll(bool online)
        {
            if (!online)
            {
                Pause();
                return false;
            }
            long due = DeadlineMilliseconds;
            long now = elapsedMilliseconds();
            return now >= due && Interlocked.CompareExchange(ref nextPoll,
                now + UsageRefreshPolicy.IntervalMilliseconds, due) == due;
        }

        internal int NextCheckMilliseconds
        {
            get
            {
                long due = DeadlineMilliseconds;
                return due == 0 ? NetworkCheckMilliseconds :
                    (int)Math.Max(1000, Math.Min(NetworkCheckMilliseconds, due - elapsedMilliseconds()));
            }
        }
    }

    internal static class SourceQuotaStatusLine
    {
        private const string CaptureArgument = "--capture-source-quota";
        private const int MaximumPayloadLength = 128 * 1024;
        private const int MaximumQuotaWindows = 40;
        private static readonly SemaphoreSlim AntigravityRefresh = new SemaphoreSlim(1, 1);
        private static readonly Stopwatch QuotaClock = Stopwatch.StartNew();
        internal static readonly UsageRefreshSchedule RefreshSchedule =
            new UsageRefreshSchedule(() => QuotaClock.ElapsedMilliseconds);
        private static CancellationTokenSource activeAntigravityRead;
        private static int antigravityQuotaGeneration;
        private static SourceQuotaSnapshot lastAntigravityResult;
        private static SourceQuotaSnapshot currentAntigravity;
        private static long liveAntigravityObservationMilliseconds;
        private static long liveAntigravityPlanMilliseconds;
        private static readonly Lazy<QuotaHistory> GeminiHistory = new Lazy<QuotaHistory>(
            () => new QuotaHistory(AntigravityHistoryDirectory(AntigravityQuotaGroup.Gemini)));
        private static readonly Lazy<QuotaHistory> ClaudeGptHistory = new Lazy<QuotaHistory>(
            () => new QuotaHistory(AntigravityHistoryDirectory(AntigravityQuotaGroup.ClaudeGpt)));
        private static readonly Lazy<QuotaHistory> ClaudeCodeHistory = new Lazy<QuotaHistory>(
            () => new QuotaHistory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "UsagePeek", "claude-code-quota-history")));
        private static volatile AntigravityCreditsSnapshot antigravityCredits;
        private static long creditsDeadline;

        public static bool TryRun(string[] arguments)
        {
            if (arguments.Length == 0 || arguments[0] != CaptureArgument) return false;
            if (arguments.Length != 2 || arguments[1] != "claude-code") return true;

            try
            {
                using (Stream input = Console.OpenStandardInput())
                using (StreamReader reader = new StreamReader(input, Encoding.UTF8))
                {
                    char[] characters = new char[MaximumPayloadLength + 1];
                    int length = reader.ReadBlock(characters, 0, characters.Length);
                    if (length > 0 && length <= MaximumPayloadLength)
                    {
                        SourceQuotaSnapshot snapshot = ParseClaudeCodeStatusLine(new string(characters, 0, length), DateTime.UtcNow);
                        if (snapshot != null) Save(AdditionalUsageSource.ClaudeCode, snapshot);
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return true;
        }

        internal static SourceQuotaSnapshot ParseClaudeCodeStatusLine(string input, DateTime observedAt)
        {
            IDictionary<string, object> data = AdditionalUsageReader.ParseObject(CreateSerializer(), input);
            if (data == null) return null;
            SourceQuotaSnapshot snapshot = new SourceQuotaSnapshot
            {
                ObservedAtUtc = observedAt,
                Windows = new List<SourceQuotaWindow>()
            };
            IDictionary<string, object> limits = AdditionalUsageReader.ReadObject(data, "rate_limits");
            AddClaudeWindow(snapshot, limits, "five_hour", SourceQuotaSnapshot.ClaudeCodeFiveHoursName);
            AddClaudeWindow(snapshot, limits, "seven_day", SourceQuotaSnapshot.ClaudeCodeWeeklyName);
            snapshot.ClaudeSpendLimit = ReadClaudeCodeSpendLimit(limits, observedAt);
            return snapshot;
        }

        private static ClaudeCodeSpendLimit ReadClaudeCodeSpendLimit(IDictionary<string, object> limits, DateTime observedAt)
        {
            var spend = AdditionalUsageReader.ReadObject(limits, "spend_limit");
            decimal? percent = AdditionalUsageReader.ReadNumber(spend, "used_percentage");
            decimal? used = AdditionalUsageReader.ReadNumber(spend, "used_usd");
            decimal? limit = AdditionalUsageReader.ReadNumber(spend, "limit_usd");
            DateTime? reset = ReadClaudeReset(spend);
            if (reset <= observedAt) return null;
            if (percent < 0 || percent > 100) percent = null;
            if (used < 0) used = null;
            if (limit <= 0) limit = null;
            return !percent.HasValue && !used.HasValue && !limit.HasValue ? null : new ClaudeCodeSpendLimit
            {
                UsedPercent = percent,
                UsedUsd = used,
                LimitUsd = limit,
                ResetsAtUtc = reset
            };
        }

        private static string FormatAntigravityPlan(string value)
        {
            string plan = (value ?? string.Empty).Trim();
            const string prefix = "Google AI ";
            if (plan.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) plan = plan.Substring(prefix.Length);
            switch (plan.ToLowerInvariant())
            {
                case "free": return "Free";
                case "plus": return "Plus";
                case "pro": return "Pro";
                case "pro trial": return "Pro Trial";
                case "ultra": return "Ultra";
                case "ultra lite": return "Ultra Lite";
                case "teams": return "Teams";
                case "gemini enterprise":
                case "enterprise": return "Enterprise";
                case "pay as you go": return "Pay as you go";
                default: return null;
            }
        }

        private static void AddClaudeWindow(SourceQuotaSnapshot snapshot,
            IDictionary<string, object> limits, string key, string title)
        {
            IDictionary<string, object> limit = AdditionalUsageReader.ReadObject(limits, key);
            decimal? used = AdditionalUsageReader.ReadNumber(limit, "used_percentage");
            if (used == null || used < 0 || used > 100) return;
            DateTime? reset = ReadClaudeReset(limit);
            if (reset <= snapshot.ObservedAtUtc) return;
            snapshot.Windows.Add(new SourceQuotaWindow { Name = title, RemainingPercent = 100 - used, ResetsAtUtc = reset });
        }

        private static DateTime? ReadClaudeReset(IDictionary<string, object> limit)
        {
            decimal? unixSeconds = AdditionalUsageReader.ReadNumber(limit, "resets_at");
            return unixSeconds > 0 && unixSeconds <= long.MaxValue
                ? AdditionalUsageReader.FromUnixSeconds((long)unixSeconds.Value) : null;
        }

        internal static SourceQuotaSnapshot ParseAntigravityDesktop(string status, string quotas, DateTime observedAt)
        {
            var json = new JavaScriptSerializer { MaxJsonLength = AntigravityDesktopStatus.MaximumReplyLength, RecursionLimit = 48 };
            var user = AdditionalUsageReader.ReadObject(AdditionalUsageReader.ParseObject(json, status), "userStatus");
            // planStatus.planInfo can say Pro (TEAMS_TIER_PRO) even on a free account.
            // Only the current user tier identifies membership. Missing windows do not.
            var tier = AdditionalUsageReader.ReadObject(user, "userTier");
            string id = AdditionalUsageReader.ReadText(tier, "id");
            string plan = string.Equals(id, "free-tier", StringComparison.OrdinalIgnoreCase)
                ? "Free" : FormatAntigravityPlan(AdditionalUsageReader.ReadText(tier, "name"));
            var snapshot = new SourceQuotaSnapshot
            {
                ObservedAtUtc = observedAt,
                Windows = new List<SourceQuotaWindow>(),
                PlanType = plan,
                PlanFromUserTier = plan != null,
                PlanObservedAtUtc = plan == null ? (DateTime?)null : observedAt
            };
            var summary = AdditionalUsageReader.ReadObject(AdditionalUsageReader.ParseObject(json, quotas), "response");
            ReadAntigravityGroups(snapshot, summary);
            if (snapshot.Windows.Count > 0) return snapshot;
            snapshot.ObservedAtUtc = default(DateTime);
            return plan == null ? null : snapshot;
        }

        internal static SourceQuotaSnapshot ParseAntigravityCli(string input, DateTime observedAt)
        {
            var reply = AdditionalUsageReader.ParseObject(CreateSerializer(), input);
            if (AdditionalUsageReader.ReadText(reply, "status") != "SUCCESS" ||
                AdditionalUsageReader.ReadNumber(reply, "num_turns") != 0m) return null;
            var command = AdditionalUsageReader.ReadObject(reply, "command");
            var snapshot = new SourceQuotaSnapshot
            {
                FromBackgroundQuery = true,
                ObservedAtUtc = observedAt,
                Windows = new List<SourceQuotaWindow>()
            };
            ReadAntigravityGroups(snapshot, AdditionalUsageReader.ReadObject(command, "data"), true);
            return snapshot.Windows.Count > 0 ? snapshot : null;
        }

        private static void ReadAntigravityGroups(SourceQuotaSnapshot snapshot,
            IDictionary<string, object> usage, bool cli = false)
        {
            object rawGroups;
            if (usage == null || !usage.TryGetValue("groups", out rawGroups)) return;
            object[] groups = rawGroups as object[];
            if (groups == null) return;
            foreach (object rawGroup in groups)
            {
                IDictionary<string, object> group = rawGroup as IDictionary<string, object>;
                object rawBuckets;
                if (group == null || !group.TryGetValue("buckets", out rawBuckets)) continue;
                object[] buckets = rawBuckets as object[];
                if (buckets == null) continue;
                foreach (object rawBucket in buckets)
                {
                    IDictionary<string, object> bucket = rawBucket as IDictionary<string, object>;
                    string key = AdditionalUsageReader.ReadText(bucket, cli ? "id" : "bucketId");
                    if (!cli || AntigravityQuotaBuckets.IsTracked(key))
                        AddAntigravityWindow(snapshot, key, bucket, cli);
                }
            }
        }

        private static void AddAntigravityWindow(SourceQuotaSnapshot snapshot, string key,
            IDictionary<string, object> quota, bool cli)
        {
            object disabled;
            if (snapshot.Windows.Count >= MaximumQuotaWindows || !IsBucketId(key) || quota == null ||
                snapshot.FindWindow(key) != null) return;
            if (quota.TryGetValue("disabled", out disabled) && true.Equals(disabled))
            {
                if (!cli) snapshot.Windows.Add(new SourceQuotaWindow
                {
                    Name = key, Disabled = true, ObservedAtUtc = snapshot.ObservedAtUtc
                });
                return;
            }
            decimal? fraction = AdditionalUsageReader.ReadNumber(quota, cli ? "remaining_fraction" : "remainingFraction");
            decimal? amount = cli ? null : AdditionalUsageReader.ReadNumber(quota, "remainingAmount");
            bool hasFraction = fraction >= 0 && fraction <= 1;
            if (amount < 0) amount = null;
            if (!hasFraction && !amount.HasValue) return;

            DateTime timestamp;
            DateTime? reset = null;
            if (DateTime.TryParse(AdditionalUsageReader.ReadText(quota, cli ? "reset_time" : "resetTime"), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out timestamp) &&
                (!cli || timestamp > new DateTime(1970, 1, 1))) reset = timestamp;
            decimal? seconds = cli ? null : AdditionalUsageReader.ReadNumber(quota, "resetInSeconds");
            DateTime observedAt = snapshot.ObservedAtUtc;
            if (!reset.HasValue && seconds >= 0 && seconds <= (decimal)(DateTime.MaxValue - observedAt).TotalSeconds - 1)
                reset = observedAt.AddSeconds((double)seconds.Value);

            snapshot.Windows.Add(new SourceQuotaWindow
            {
                Name = key,
                RemainingPercent = hasFraction ? fraction * 100 : null,
                RemainingAmount = amount,
                ResetsAtUtc = reset,
                ObservedAtUtc = observedAt,
                HasReportedResetTime = timestamp != default(DateTime) && reset == timestamp
            });
        }

        private static bool IsBucketId(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 64) return false;
            foreach (char ch in value)
            {
                if ((ch < 'a' || ch > 'z') && (ch < 'A' || ch > 'Z') && (ch < '0' || ch > '9') &&
                    ch != '_' && ch != '-' && ch != '.') return false;
            }
            return true;
        }

        public static string BuildConfiguration(AdditionalUsageSource source, string executable)
        {
            if (source != AdditionalUsageSource.ClaudeCode) return null;
            // Keep both the official Windows shells and Git Bash able to read the command.
            if (executable.IndexOfAny(new[] { '%', '!', '$', '`', '"', '\r', '\n', '&', '^' }) >= 0) return null;
            string arguments = CaptureArgument + " " + SourceId(source);
            string path = executable.Replace('\\', '/');
            string command = "powershell.exe -NoProfile -NonInteractive -Command \"[Console]::In.ReadToEnd() | & '" +
                path.Replace("'", "''") + "' " + arguments + "\"";
            return "{\r\n  \"statusLine\": { \"type\": \"command\", \"command\": " +
                CreateSerializer().Serialize(command) + " }\r\n}";
        }

        public static SourceQuotaSnapshot Load(AdditionalUsageSource source)
        {
            return source == AdditionalUsageSource.Antigravity
                ? Volatile.Read(ref currentAntigravity) ?? ReadAntigravityCache(CachePath(source))
                : ReadCache(source, CachePath(source));
        }

        // The CLI reports balances without identifying the membership. Keep the last
        // desktop evidence intact across restarts, without inheriting its plan or windows.
        internal static SourceQuotaSnapshot ReadAntigravityCache(string path)
        {
            var desktop = ReadCache(AdditionalUsageSource.Antigravity, path);
            string backgroundPath = Path.ChangeExtension(path, "background.json");
            if (!File.Exists(backgroundPath)) return desktop;
            var background = ReadCache(AdditionalUsageSource.Antigravity, backgroundPath);
            if (background == null || background.Windows.Count == 0 || background.PlanType != null ||
                background.PlanObservedAtUtc.HasValue || background.PlanRevisionId != null ||
                !background.IsNewerThan(desktop) || (desktop != null &&
                    background.LatestObservationMilliseconds <= desktop.LatestObservationMilliseconds)) return desktop;
            background.FromBackgroundQuery = true;
            background.LastAttributedQuota = desktop;
            return background;
        }

        private static SourceQuotaSnapshot ReadCache(AdditionalUsageSource source, string path)
        {
            try
            {
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    if (stream.Length > MaximumPayloadLength) return null;
                    SourceQuotaSnapshot snapshot = CreateSerializer().Deserialize<SourceQuotaSnapshot>(reader.ReadToEnd());
                    if (snapshot == null || snapshot.Windows == null) return null;
                    if (source == AdditionalUsageSource.ClaudeCode &&
                        snapshot.Windows.Count == 0 && snapshot.ClaudeSpendLimit == null) return null;
                    return snapshot.ObservedAtUtc != default(DateTime) ||
                        (source == AdditionalUsageSource.Antigravity && snapshot.PlanObservedAtUtc.HasValue && snapshot.PlanType != null)
                        ? snapshot : null;
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        public static Task<SourceQuotaSnapshot> RefreshAntigravityAsync(CancellationToken cancellation)
        {
            return RefreshAntigravityAsync(cancellation, ReadAntigravityQuota,
                () => Load(AdditionalUsageSource.Antigravity),
                snapshot =>
                {
                    StoreAntigravitySnapshot(CachePath(AdditionalUsageSource.Antigravity), snapshot,
                        GeminiHistory.Value, ClaudeGptHistory.Value);
                    Volatile.Write(ref currentAntigravity, snapshot);
                });
        }

        internal static bool IsAntigravityQuotaStale(DateTime observedAtUtc)
        {
            // The JSON cache stores timestamps at millisecond precision.
            long milliseconds = observedAtUtc.Ticks / TimeSpan.TicksPerMillisecond;
            return milliseconds == 0 || milliseconds != Interlocked.Read(ref liveAntigravityObservationMilliseconds);
        }

        internal static bool IsAntigravityPlanConfirmed(DateTime? observedAtUtc)
        {
            long milliseconds = observedAtUtc.GetValueOrDefault().Ticks / TimeSpan.TicksPerMillisecond;
            return milliseconds != 0 && milliseconds == Interlocked.Read(ref liveAntigravityPlanMilliseconds);
        }

        internal static string CurrentAntigravityPlan(SourceQuotaSnapshot snapshot)
        {
            return snapshot == null ? null : UsageRefreshPolicy.CurrentPlan(snapshot.PlanType, snapshot.PlanObservedAtUtc,
                IsAntigravityPlanConfirmed(snapshot.PlanObservedAtUtc), DateTime.UtcNow);
        }

        // Display only. A percentage is a balance, not the size of the account's allowance.
        // Do not give inferred labels a plan revision, credits, or a confirmed observation.
        internal static string InferredAntigravityPlan(SourceQuotaSnapshot snapshot)
        {
            if (snapshot == null || !snapshot.FromBackgroundQuery || snapshot.PlanType != null ||
                snapshot.ModelAccess == AntigravityModelAccess.Unknown || IsAntigravityQuotaStale(snapshot.ObservedAtUtc))
                return null;
            DateTime now = DateTime.UtcNow;
            TimeSpan age = now - snapshot.ObservedAtUtc;
            if (age < TimeSpan.Zero || age > UsageRefreshPolicy.Interval + TimeSpan.FromMinutes(1)) return null;
            SourceQuotaWindow weekly = snapshot.FindWindow(AntigravityQuotaBuckets.GeminiWeekly);
            if (weekly == null || snapshot.Windows.Exists(window => window == null || window.Disabled ||
                !window.RemainingPercent.HasValue || window.ResetsAtUtc <= now)) return null;

            bool basic = snapshot.ModelAccess == AntigravityModelAccess.Basic;
            if (basic ? snapshot.Windows.Count != 1 : snapshot.FindWindow(AntigravityQuotaBuckets.GeminiFiveHours) == null)
                return null;

            // Free and Plus share a weekly profile. Paid Pro and Ultra share the 5h profile.
            // Narrow the pair only when the desktop verified a compatible tier in this same week.
            SourceQuotaSnapshot last = snapshot.LastAttributedQuota;
            SourceQuotaWindow prior = last == null ? null : last.FindWindow(AntigravityQuotaBuckets.GeminiWeekly);
            if (prior != null && last.PlanFromUserTier && last.PlanObservedAtUtc.HasValue &&
                last.PlanObservedAtUtc <= snapshot.ObservedAtUtc && last.PlanObservedAtUtc >= snapshot.ObservedAtUtc.AddDays(-7) &&
                weekly.ResetsAtUtc.HasValue && prior.ResetsAtUtc.HasValue &&
                (weekly.ResetsAtUtc.Value - prior.ResetsAtUtc.Value).Duration() < TimeSpan.FromMinutes(1) &&
                (basic ? last.PlanType == "Free" || last.PlanType == "Plus" : last.PlanType == "Pro" || last.PlanType == "Ultra"))
                return last.PlanType + " · 推断";
            return basic ? "Free / Plus" : "Pro / Ultra";
        }

        internal static async Task<SourceQuotaSnapshot> RefreshAntigravityAsync(CancellationToken cancellation,
            Func<CancellationToken, SourceQuotaSnapshot> readQuota, Func<SourceQuotaSnapshot> loadQuota, Action<SourceQuotaSnapshot> saveQuota)
        {
            int generation = Volatile.Read(ref antigravityQuotaGeneration);
            await AntigravityRefresh.WaitAsync(cancellation).ConfigureAwait(false);
            try
            {
                cancellation.ThrowIfCancellationRequested();
                // Share a completed quota attempt, including a failure or plan-only reply.
                // Credits and canceled reads do not satisfy a waiting quota request.
                if (generation != antigravityQuotaGeneration) return lastAntigravityResult;
                SourceQuotaSnapshot result = null;
                long liveObservationMilliseconds = 0;
                long livePlanMilliseconds = 0;
                try
                {
                    result = await Task.Run(delegate
                    {
                        SourceQuotaSnapshot snapshot = ReadWhileConnected(cancellation, readQuota);
                        cancellation.ThrowIfCancellationRequested();
                        if (snapshot == null) return null;
                        SourceQuotaSnapshot previous = loadQuota();
                        SourceQuotaSnapshot resolved = MergeAntigravitySnapshot(previous, snapshot);
                        if (resolved == null) return null;
                        saveQuota(resolved);
                        if (resolved.ObservedAtUtc == snapshot.ObservedAtUtc)
                            liveObservationMilliseconds = resolved.ObservedAtUtc.Ticks / TimeSpan.TicksPerMillisecond;
                        if (resolved.PlanObservedAtUtc == snapshot.PlanObservedAtUtc)
                            livePlanMilliseconds = resolved.PlanObservedAtUtc.GetValueOrDefault().Ticks /
                                TimeSpan.TicksPerMillisecond;
                        return resolved;
                    }, cancellation).ConfigureAwait(false);
                }
                catch (Win32Exception) { }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                Interlocked.Exchange(ref liveAntigravityObservationMilliseconds, liveObservationMilliseconds);
                Interlocked.Exchange(ref liveAntigravityPlanMilliseconds, livePlanMilliseconds);
                lastAntigravityResult = result;
                Interlocked.Increment(ref antigravityQuotaGeneration);
                return result;
            }
            finally { AntigravityRefresh.Release(); }
        }

        // AntigravityRefresh serializes the reader, including requests owned by the panel.
        private static SourceQuotaSnapshot ReadWhileConnected(CancellationToken cancellation,
            Func<CancellationToken, SourceQuotaSnapshot> readQuota)
        {
            using (var request = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                Interlocked.Exchange(ref activeAntigravityRead, request);
                try
                {
                    SourceQuotaSnapshot result = readQuota(request.Token);
                    return request.IsCancellationRequested ? null : result;
                }
                catch (OperationCanceledException)
                {
                    if (cancellation.IsCancellationRequested || !request.IsCancellationRequested) throw;
                    return null;
                }
                finally { Interlocked.CompareExchange(ref activeAntigravityRead, null, request); }
            }
        }

        internal static SourceQuotaSnapshot ReadAntigravityQuota(CancellationToken token)
        {
            return ReadAntigravityQuota(CheckAntigravityConnection, () => AntigravityDesktopStatus.Read(token),
                AntigravityDesktopStatus.IsRunning, () => AntigravityCliQuota.Read(token));
        }

        internal static SourceQuotaSnapshot ReadAntigravityQuota(Func<bool> isOnline,
            Func<SourceQuotaSnapshot> readDesktop, Func<bool> desktopRunning, Func<SourceQuotaSnapshot> readBackground)
        {
            if (!isOnline()) return null;
            SourceQuotaSnapshot desktop = readDesktop();
            // Never combine two different sessions during startup, sign-out or a partial desktop reply.
            if (desktop != null || desktopRunning() || !isOnline()) return desktop;
            return readBackground();
        }

        private static bool CheckAntigravityConnection()
        {
            bool connected = HasInternetConnection();
            if (!connected) MarkAntigravityOffline();
            return connected;
        }

        internal static void MarkAntigravityOffline()
        {
            RefreshSchedule.Pause();
            Interlocked.Exchange(ref liveAntigravityObservationMilliseconds, 0);
            Interlocked.Exchange(ref liveAntigravityPlanMilliseconds, 0);
            CancellationTokenSource request = Volatile.Read(ref activeAntigravityRead);
            if (request == null) return;
            try { request.Cancel(); }
            catch (ObjectDisposedException) { } // Reader finished as the network went away.
        }

        internal static bool HasInternetConnection(bool assumeOnlineIfUnknown = true)
        {
            object manager = null;
            try
            {
                if (!NetworkInterface.GetIsNetworkAvailable()) return false;
                Type managerType = Type.GetTypeFromCLSID(new Guid("DCB00C01-570F-4A9B-8D69-199FDBA5723B"));
                manager = Activator.CreateInstance(managerType);
                object connected = managerType.InvokeMember("IsConnectedToInternet", BindingFlags.GetProperty,
                    null, manager, null);
                return connected is bool ? (bool)connected : assumeOnlineIfUnknown;
            }
            catch (NetworkInformationException) { return false; }
            catch (COMException) { return assumeOnlineIfUnknown; }
            catch (TargetInvocationException) { return assumeOnlineIfUnknown; }
            catch (MissingMemberException) { return assumeOnlineIfUnknown; }
            catch (UnauthorizedAccessException) { return false; }
            finally
            {
                if (manager != null) Marshal.ReleaseComObject(manager);
            }
        }

        private static bool CreditsAreCurrent(AntigravityCreditsSnapshot cached)
        {
            // Use the shared deadline, not the response time. A slow read must not skip the next cycle.
            return cached != null && cached.MatchesPlan(Volatile.Read(ref currentAntigravity)) &&
                RefreshSchedule.IsCurrentCycle(Interlocked.Read(ref creditsDeadline));
        }

        public static async Task<AntigravityCreditsSnapshot> RefreshAntigravityCreditsAsync(CancellationToken cancellation)
        {
            AntigravityCreditsSnapshot cached = antigravityCredits;
            await AntigravityRefresh.WaitAsync(cancellation).ConfigureAwait(false);
            try
            {
                cancellation.ThrowIfCancellationRequested();
                SourceQuotaSnapshot quota = Volatile.Read(ref currentAntigravity);
                if (quota == null || !IsAntigravityPlanConfirmed(quota.PlanObservedAtUtc) ||
                    quota.DesktopPort == 0 || (quota.RetiredWindows != null && quota.Windows.Count == 0))
                    return null;
                cached = antigravityCredits;
                if (CreditsAreCurrent(cached)) return cached;
                if (cached != null && !cached.MatchesPlan(quota)) cached = null;
                long deadline = RefreshSchedule.DeadlineMilliseconds;
                AntigravityCreditsSnapshot snapshot = await Task.Run(
                    () => HasInternetConnection() ? AntigravityDesktopStatus.ReadCredits(
                        quota.DesktopPort, quota.DesktopProcessId, cancellation) : null, cancellation)
                    .ConfigureAwait(false);
                if (snapshot != null && !cancellation.IsCancellationRequested &&
                    IsAntigravityPlanConfirmed(quota.PlanObservedAtUtc))
                {
                    snapshot.PlanRevisionId = quota.PlanRevisionId;
                    antigravityCredits = snapshot;
                    Interlocked.Exchange(ref creditsDeadline, deadline);
                    return snapshot;
                }
                return cached;
            }
            catch (Win32Exception) { return cached; }
            catch (IOException) { return cached; }
            catch (UnauthorizedAccessException) { return cached; }
            finally { AntigravityRefresh.Release(); }
        }

        internal static AntigravityCreditsSnapshot ParseAntigravityDesktopCredits(string input, DateTime observedAt)
        {
            var json = new JavaScriptSerializer { MaxJsonLength = AntigravityDesktopStatus.MaximumReplyLength, RecursionLimit = 48 };
            var response = AdditionalUsageReader.ReadObject(AdditionalUsageReader.ParseObject(json, input), "response");
            var tier = AdditionalUsageReader.ReadObject(response, "paidTier");
            object rawCredits;
            if (tier == null || !tier.TryGetValue("availableCredits", out rawCredits)) return null;
            object[] balances = rawCredits as object[];
            if (balances == null) return null;
            foreach (object item in balances)
            {
                var balance = item as IDictionary<string, object>;
                if (AdditionalUsageReader.ReadText(balance, "creditType") != "GOOGLE_ONE_AI") continue;
                // Protobuf JSON omits zero amounts on an explicitly reported balance row.
                decimal? remaining = balance.ContainsKey("creditAmount") ? ReadCreditAmount(balance, "creditAmount") : 0m;
                return CreateCreditsSnapshot(remaining, observedAt);
            }
            return null;
        }

        private static decimal? ReadCreditAmount(IDictionary<string, object> data, string key)
        {
            decimal? remaining = AdditionalUsageReader.ReadNumber(data, key);
            decimal parsed;
            if (!remaining.HasValue && decimal.TryParse(AdditionalUsageReader.ReadText(data, key),
                NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out parsed)) remaining = parsed;
            return remaining;
        }

        private static AntigravityCreditsSnapshot CreateCreditsSnapshot(decimal? remaining, DateTime observedAt)
        {
            return remaining >= 0m ? new AntigravityCreditsSnapshot
                { RemainingCredits = remaining.Value, ObservedAtUtc = observedAt } : null;
        }

        public static List<QuotaHistorySample> ReadAntigravityHistory(AntigravityQuotaGroup group, DateTime fromUtc, DateTime untilUtc)
        {
            return (group == AntigravityQuotaGroup.Gemini ? GeminiHistory : ClaudeGptHistory).Value.Read(fromUtc, untilUtc);
        }

        public static List<QuotaHistorySample> ReadClaudeCodeHistory(DateTime fromUtc, DateTime untilUtc)
        {
            return ClaudeCodeHistory.Value.Read(fromUtc, untilUtc);
        }

        private static string AntigravityHistoryDirectory(AntigravityQuotaGroup group)
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(appData, "UsagePeek", "antigravity-quota-history",
                group == AntigravityQuotaGroup.Gemini ? "gemini" : "claude-gpt");
        }

        private static void Save(AdditionalUsageSource source, SourceQuotaSnapshot snapshot)
        {
            string path = CachePath(source);
            using (Mutex gate = new Mutex(false, "Local\\UsagePeek.SourceQuota." + SourceId(source)))
            {
                bool acquired;
                try { acquired = gate.WaitOne(250); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired) return;

                string temporary = path + ".tmp";
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    SourceQuotaSnapshot previous = ReadCache(source, path);
                    if (!ShouldStoreClaudeCodeQuota(previous, snapshot)) return;
                    File.WriteAllText(temporary, CreateSerializer().Serialize(snapshot), new UTF8Encoding(false));
                    try
                    {
                        if (File.Exists(path)) File.Replace(temporary, path, null);
                        else File.Move(temporary, path);
                    }
                    catch (IOException) { File.Copy(temporary, path, true); }
                    catch (UnauthorizedAccessException) { File.Copy(temporary, path, true); }
                    catch (PlatformNotSupportedException) { File.Copy(temporary, path, true); }

                    RecordQuotaHistory(ClaudeCodeHistory.Value, snapshot.GetClaudeCodeQuota(),
                        previous == null ? null : previous.GetClaudeCodeQuota());
                }
                finally
                {
                    try { File.Delete(temporary); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    gate.ReleaseMutex();
                }
            }
        }

        internal static bool ShouldStoreClaudeCodeQuota(SourceQuotaSnapshot previous, SourceQuotaSnapshot current)
        {
            // The status line omits limits before the session's first API response.
            return current != null && (current.Windows.Count > 0 || current.ClaudeSpendLimit != null) &&
                (previous == null || previous.ObservedAtUtc < current.ObservedAtUtc);
        }

        internal static SourceQuotaSnapshot MergeAntigravitySnapshot(SourceQuotaSnapshot previous, SourceQuotaSnapshot current)
        {
            if (current == null || (previous != null &&
                current.LatestObservationMilliseconds <= previous.LatestObservationMilliseconds)) return null;
            bool hasPlan = current.PlanObservedAtUtc.HasValue && !string.IsNullOrWhiteSpace(current.PlanType);
            SourceQuotaSnapshot attributed = previous == null ? null :
                previous.LastAttributedQuota ?? (previous.FromBackgroundQuery ? null : previous);
            // A legacy feature label is not proof of a subscription switch. Start with only
            // this response's windows, without retiring the same live week for seven days.
            if (hasPlan && current.PlanFromUserTier && attributed != null &&
                attributed.PlanType != null && !attributed.PlanFromUserTier) attributed = null;
            if (current.FromBackgroundQuery || (!hasPlan && attributed != null && attributed.PlanType != null))
            {
                // Show only fresh, independently reported windows. Never attach them to the cached tier.
                if ((!current.FromBackgroundQuery && attributed.Windows.Count == 0) ||
                    current.ObservedAtUtc == default(DateTime)) return null;
                var windows = current.Windows.FindAll(window => window != null && AntigravityQuotaBuckets.IsTracked(window.Name) &&
                    (window.Disabled || (window.RemainingPercent.HasValue &&
                        (!window.ResetsAtUtc.HasValue || window.ResetsAtUtc > current.ObservedAtUtc))) &&
                    (attributed == null || CanUseAntigravityWindow(attributed, window)));
                if (windows.Count == 0) return null;
                return new SourceQuotaSnapshot
                {
                    ObservedAtUtc = current.ObservedAtUtc, Windows = windows,
                    FromBackgroundQuery = current.FromBackgroundQuery,
                    ModelAccess = windows.Count == current.Windows.Count ? current.ModelAccess : AntigravityModelAccess.Unknown,
                    QuotaRevision = previous == null ? 1 : previous.QuotaRevision + 1, LastAttributedQuota = attributed
                };
            }
            bool planChanged = hasPlan && attributed != null &&
                !string.Equals(attributed.PlanType, current.PlanType, StringComparison.Ordinal);
            bool reuseWindows = attributed != null && !planChanged && (!hasPlan || attributed.PlanRevisionId != null);
            var merged = new SourceQuotaSnapshot
            {
                Windows = !reuseWindows ? new List<SourceQuotaWindow>() :
                    attributed.Windows.FindAll(window => window != null &&
                        (current.Windows.Count == 0 || AntigravityQuotaBuckets.IsTracked(window.Name))),
                ObservedAtUtc = reuseWindows ? attributed.ObservedAtUtc : default(DateTime),
                PlanType = current.PlanType,
                PlanObservedAtUtc = current.PlanObservedAtUtc,
                PlanFromUserTier = current.PlanFromUserTier,
                PlanRevisionId = !hasPlan ? null : attributed == null || planChanged || attributed.PlanRevisionId == null
                    ? Guid.NewGuid().ToString("N") : attributed.PlanRevisionId,
                PlanChangedAtUtc = planChanged ? current.PlanObservedAtUtc : attributed == null ? null : attributed.PlanChangedAtUtc,
                QuotaRevision = previous == null ? 1 : previous.QuotaRevision + 1,
                RetiredWindows = attributed == null ? null : attributed.RetiredWindows,
                DesktopPort = current.DesktopPort,
                DesktopProcessId = current.DesktopProcessId
            };
            if (planChanged)
            {
                var retired = attributed.RetiredWindows == null ? new List<SourceQuotaWindow>() :
                    new List<SourceQuotaWindow>(attributed.RetiredWindows);
                foreach (SourceQuotaWindow window in attributed.Windows)
                {
                    if (window == null || !AntigravityQuotaBuckets.IsTracked(window.Name)) continue;
                    retired.RemoveAll(old => old.Name == window.Name && old.Disabled == window.Disabled &&
                        old.ResetsAtUtc == window.ResetsAtUtc);
                    retired.Add(window);
                }
                retired.RemoveAll(old => old.ResetsAtUtc.HasValue && old.ResetsAtUtc <= current.LatestObservationUtc);
                if (retired.Count > MaximumQuotaWindows)
                    retired.RemoveRange(0, retired.Count - MaximumQuotaWindows);
                merged.RetiredWindows = retired;
                // The desktop returns the plan and quotas separately. Reconfirm the tier on a later refresh.
                return merged;
            }

            foreach (SourceQuotaWindow window in current.Windows)
            {
                if (!CanUseAntigravityWindow(merged, window)) continue;
                merged.Windows.RemoveAll(old => old != null && old.Name == window.Name);
                merged.Windows.Add(window);
                merged.ObservedAtUtc = current.ObservedAtUtc;
            }
            return merged;
        }

        private static bool CanUseAntigravityWindow(SourceQuotaSnapshot snapshot, SourceQuotaWindow window)
        {
            if (snapshot.RetiredWindows == null || window.Disabled) return true;
            if (!AntigravityQuotaBuckets.IsTracked(window.Name) ||
                !window.HasReportedResetTime || !window.ResetsAtUtc.HasValue ||
                window.ResetsAtUtc <= window.ObservedAtUtc) return false;
            DateTime reset = window.ResetsAtUtc.Value;
            // A balance can still change inside an older tier's reset window, even after another tier was active.
            if (snapshot.RetiredWindows.Exists(old => old.Name == window.Name && old.ResetsAtUtc.HasValue &&
                (reset - old.ResetsAtUtc.Value).Duration() < TimeSpan.FromMinutes(1))) return false;
            // The reported deadline must put the start of this window after the tier was confirmed.
            int windowHours = window.Name.EndsWith("-5h", StringComparison.Ordinal) ? 5 : 7 * 24;
            return snapshot.PlanChangedAtUtc.HasValue &&
                reset - snapshot.PlanChangedAtUtc.Value >= TimeSpan.FromHours(windowHours);
        }

        internal static bool StoreAntigravitySnapshot(string path, SourceQuotaSnapshot snapshot,
            QuotaHistory geminiHistory, QuotaHistory claudeHistory)
        {
            if (snapshot.LastAttributedQuota != null && !snapshot.FromBackgroundQuery) return false;
            SourceQuotaSnapshot previous = ReadAntigravityCache(path);
            if (!snapshot.IsNewerThan(previous)) return false;
            if (snapshot.FromBackgroundQuery)
                path = Path.ChangeExtension(path, "background.json");
            else if (previous != null && previous.FromBackgroundQuery)
                previous = previous.LastAttributedQuota;
            bool changedPlan = !snapshot.FromBackgroundQuery && previous != null && previous.PlanRevisionId != snapshot.PlanRevisionId;
            if (changedPlan && previous.Windows.Count > 0 &&
                !UsageCache.PreserveQuota(path, previous.LatestObservationUtc, previous)) return false;

            string temporary = path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(temporary, CreateSerializer().Serialize(snapshot), new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (PlatformNotSupportedException) { return false; }
            finally
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (previous == null || snapshot.ObservedAtUtc > previous.ObservedAtUtc)
            {
                bool preserve = snapshot.FromBackgroundQuery || changedPlan || (previous != null && snapshot.RetiredWindows != null &&
                    snapshot.Windows.Exists(window => previous.FindWindow(window.Name) == null));
                RecordQuotaHistory(geminiHistory,
                    snapshot.GetAntigravityGroup(AntigravityQuotaGroup.Gemini, observedWindowsOnly: true),
                    previous == null ? null : previous.GetAntigravityGroup(AntigravityQuotaGroup.Gemini), preserve);
                RecordQuotaHistory(claudeHistory,
                    snapshot.GetAntigravityGroup(AntigravityQuotaGroup.ClaudeGpt, observedWindowsOnly: true),
                    previous == null ? null : previous.GetAntigravityGroup(AntigravityQuotaGroup.ClaudeGpt), preserve);
            }
            return true;
        }

        private static void RecordQuotaHistory(QuotaHistory history, UsageSnapshot sample, UsageSnapshot prior,
            bool preserveExistingDays = false)
        {
            if (sample == null || (prior != null && sample.PlanRevisionId == prior.PlanRevisionId &&
                sample.FetchedAtUtc.Ticks / TimeSpan.TicksPerMinute == prior.FetchedAtUtc.Ticks / TimeSpan.TicksPerMinute &&
                SameQuotaWindow(sample.Primary, prior.Primary) && SameQuotaWindow(sample.Secondary, prior.Secondary))) return;
            history.Record(sample, preserveExistingDays);
        }

        private static bool SameQuotaWindow(UsageWindowSnapshot left, UsageWindowSnapshot right)
        {
            return left == null || right == null ? left == right :
                left.UsedPercent == right.UsedPercent && left.ResetsAtUtc == right.ResetsAtUtc;
        }

        private static string CachePath(AdditionalUsageSource source)
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(appData, "UsagePeek", "source-quotas", SourceId(source) + ".json");
        }

        private static string SourceId(AdditionalUsageSource source)
        {
            return source == AdditionalUsageSource.ClaudeCode ? "claude-code" : "antigravity";
        }

        private static JavaScriptSerializer CreateSerializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = MaximumPayloadLength, RecursionLimit = 32 };
        }
    }
}
