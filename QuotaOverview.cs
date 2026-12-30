using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;

namespace UsagePeek
{
    internal enum QuotaOverviewSource
    {
        Codex,
        GeminiWeb,
        AntigravityGemini,
        AntigravityClaudeGpt,
        ClaudeCode
    }

    internal enum QuotaOverviewStatus
    {
        Unavailable,
        AwaitingSync,
        Available,
        Low,
        Exhausted
    }

    internal sealed class QuotaOverviewWindow
    {
        private static readonly TimeSpan FreshnessLimit =
            UsageRefreshPolicy.Interval + TimeSpan.FromMinutes(1);
        private readonly DateTime? observedAtUtc;
        private readonly bool isStale;

        internal QuotaOverviewWindow(UsageWindowSnapshot window, DateTime? observedAtUtc, bool isStale)
        {
            RemainingPercent = Math.Max(0m, Math.Min(100m,
                window.RemainingPercentExact ?? window.RemainingPercent));
            ResetsAtUtc = window.ResetsAtUtc.HasValue
                ? QuotaOverview.NormalizeTimestamp(window.ResetsAtUtc.Value) : null;
            this.observedAtUtc = observedAtUtc;
            this.isStale = isStale;
        }

        public decimal RemainingPercent { get; private set; }
        public DateTime? ResetsAtUtc { get; private set; }

        public QuotaOverviewStatus GetStatus(DateTime utcNow)
        {
            if (isStale || !observedAtUtc.HasValue || observedAtUtc.Value > utcNow ||
                utcNow - observedAtUtc.Value > FreshnessLimit ||
                (ResetsAtUtc.HasValue && ResetsAtUtc.Value <= utcNow))
                return QuotaOverviewStatus.AwaitingSync;

            if (RemainingPercent == 0m) return QuotaOverviewStatus.Exhausted;
            return RemainingPercent <= 10m ? QuotaOverviewStatus.Low : QuotaOverviewStatus.Available;
        }
    }

    internal sealed class QuotaOverviewEntry
    {
        internal QuotaOverviewEntry(QuotaOverviewSource source, string label,
            UsageSnapshot snapshot, bool isStale = false, string planType = null,
            bool awaitingWindows = false, string planEstimate = null)
        {
            Source = source;
            Label = label;
            PlanType = source == QuotaOverviewSource.Codex && snapshot != null ? snapshot.PlanType : planType;
            PlanEstimate = planEstimate;
            AwaitingWindows = awaitingWindows;
            if (snapshot == null) return;

            DateTime? observedAt = QuotaOverview.NormalizeTimestamp(snapshot.FetchedAtUtc);
            bool needsSync = isStale || snapshot.IsStale;
            if (source != QuotaOverviewSource.Codex || !snapshot.IsProPlan())
                FiveHours = CreateWindow(snapshot, 300, observedAt, needsSync);
            Weekly = CreateWindow(snapshot, 10080, observedAt, needsSync);
            if (FiveHours != null || Weekly != null)
                ObservedAtUtc = observedAt;
        }

        public QuotaOverviewSource Source { get; private set; }
        public string Label { get; private set; }
        public string PlanType { get; private set; }
        public string PlanEstimate { get; private set; }
        public bool AwaitingWindows { get; private set; }
        public DateTime? ObservedAtUtc { get; private set; }
        public QuotaOverviewWindow FiveHours { get; private set; }
        public QuotaOverviewWindow Weekly { get; private set; }

        public QuotaOverviewStatus GetStatus(DateTime utcNow)
        {
            QuotaOverviewStatus fiveHours = FiveHours == null
                ? QuotaOverviewStatus.Unavailable : FiveHours.GetStatus(utcNow);
            QuotaOverviewStatus weekly = Weekly == null
                ? QuotaOverviewStatus.Unavailable : Weekly.GetStatus(utcNow);
            if (fiveHours == QuotaOverviewStatus.Exhausted || weekly == QuotaOverviewStatus.Exhausted)
                return QuotaOverviewStatus.Exhausted;
            if (AwaitingWindows || fiveHours == QuotaOverviewStatus.AwaitingSync || weekly == QuotaOverviewStatus.AwaitingSync)
                return QuotaOverviewStatus.AwaitingSync;
            return fiveHours > weekly ? fiveHours : weekly;
        }

        private static QuotaOverviewWindow CreateWindow(UsageSnapshot snapshot, int duration,
            DateTime? observedAtUtc, bool needsSync)
        {
            bool fiveHours = duration == 300;
            UsageWindowSnapshot expected = fiveHours ? snapshot.Primary : snapshot.Secondary;
            UsageWindowSnapshot other = fiveHours ? snapshot.Secondary : snapshot.Primary;
            if (expected != null && expected.WindowDurationMinutes == duration)
                return new QuotaOverviewWindow(expected, expected.ObservedAtUtc ?? observedAtUtc,
                    needsSync || expected.ObservedAtUtc < observedAtUtc);
            if (other != null && other.WindowDurationMinutes == duration)
                return new QuotaOverviewWindow(other, other.ObservedAtUtc ?? observedAtUtc,
                    needsSync || other.ObservedAtUtc < observedAtUtc);
            // The original Codex cache can omit the window duration.
            if (expected != null && expected.WindowDurationMinutes.GetValueOrDefault() <= 0)
                return new QuotaOverviewWindow(expected, observedAtUtc, needsSync);
            return null;
        }
    }

    internal sealed class QuotaOverviewReset
    {
        internal QuotaOverviewReset(QuotaOverviewEntry entry, QuotaOverviewWindow window, DateTime resetsAtUtc)
        {
            Entry = entry;
            Window = window;
            ResetsAtUtc = resetsAtUtc;
        }

        public QuotaOverviewEntry Entry { get; private set; }
        public QuotaOverviewWindow Window { get; private set; }
        public DateTime ResetsAtUtc { get; private set; }
    }

    internal sealed class QuotaOverviewSnapshot
    {
        internal QuotaOverviewSnapshot(List<QuotaOverviewEntry> entries)
        {
            Entries = entries.AsReadOnly();
        }

        public ReadOnlyCollection<QuotaOverviewEntry> Entries { get; private set; }

        public QuotaOverviewReset GetNextReset(DateTime utcNow)
        {
            QuotaOverviewEntry nextEntry = null;
            QuotaOverviewWindow nextWindow = null;
            DateTime nextTime = DateTime.MaxValue;
            foreach (QuotaOverviewEntry entry in Entries)
            {
                if (CanResetSooner(entry.FiveHours, nextTime, utcNow))
                {
                    nextEntry = entry;
                    nextWindow = entry.FiveHours;
                    nextTime = nextWindow.ResetsAtUtc.Value;
                }
                if (CanResetSooner(entry.Weekly, nextTime, utcNow))
                {
                    nextEntry = entry;
                    nextWindow = entry.Weekly;
                    nextTime = nextWindow.ResetsAtUtc.Value;
                }
            }
            return nextWindow == null ? null : new QuotaOverviewReset(nextEntry, nextWindow, nextTime);
        }

        private static bool CanResetSooner(QuotaOverviewWindow window, DateTime nextTime, DateTime utcNow)
        {
            return window != null && window.RemainingPercent < 100m &&
                window.ResetsAtUtc.HasValue && window.ResetsAtUtc.Value < nextTime &&
                window.GetStatus(utcNow) != QuotaOverviewStatus.AwaitingSync;
        }
    }

    internal static class QuotaOverview
    {
        public static Task<QuotaOverviewSnapshot> ReadAsync(UsageSnapshot codex, UsageSnapshot geminiWeb,
            SourceQuotaSnapshot antigravity)
        {
            return Task.Run(delegate
            {
                UsageSnapshot cachedGemini = GeminiWebQuota.Default.Load();
                if (cachedGemini != null && (cachedGemini.IsNewerQuotaThan(geminiWeb) ||
                    !geminiWeb.IsNewerQuotaThan(cachedGemini)))
                    geminiWeb = cachedGemini.WithQuotaStale(!GeminiWebQuota.Default.IsObservationConfirmed(cachedGemini.FetchedAtUtc));
                SourceQuotaSnapshot cachedAntigravity = SourceQuotaStatusLine.Load(AdditionalUsageSource.Antigravity);
                if (cachedAntigravity != null && cachedAntigravity.IsNewerThan(antigravity))
                    antigravity = cachedAntigravity;
                // This reads Windows' connection state. It doesn't make a request to any provider.
                bool online = SourceQuotaStatusLine.HasInternetConnection();
                return Build(codex, geminiWeb, antigravity,
                    SourceQuotaStatusLine.Load(AdditionalUsageSource.ClaudeCode),
                    antigravity == null || SourceQuotaStatusLine.IsAntigravityQuotaStale(antigravity.ObservedAtUtc),
                    geminiWeb == null || !GeminiWebQuota.Default.IsObservationConfirmed(geminiWeb.FetchedAtUtc),
                    online);
            });
        }

        internal static QuotaOverviewSnapshot Build(UsageSnapshot codex, UsageSnapshot geminiWeb,
            SourceQuotaSnapshot antigravity, SourceQuotaSnapshot claudeCode,
            bool antigravityIsStale = false, bool geminiWebIsStale = false, bool online = true)
        {
            string antigravityPlan = online ? SourceQuotaStatusLine.CurrentAntigravityPlan(antigravity) : null;
            string estimate = online && !antigravityIsStale ? SourceQuotaStatusLine.InferredAntigravityPlan(antigravity) : null;
            bool weeklyOnly = estimate != null && antigravity.ModelAccess == AntigravityModelAccess.Basic;
            var entries = new List<QuotaOverviewEntry>
            {
                new QuotaOverviewEntry(QuotaOverviewSource.Codex, "Codex", codex, !online),
                new QuotaOverviewEntry(QuotaOverviewSource.GeminiWeb, "Gemini 网页版", geminiWeb, geminiWebIsStale || !online,
                    online ? GeminiWebQuota.Default.CurrentPlan(geminiWeb) : null,
                    geminiWeb != null && (geminiWeb.Primary == null || geminiWeb.Secondary == null)),
                new QuotaOverviewEntry(QuotaOverviewSource.AntigravityGemini, "AGY · Gemini",
                    antigravity == null ? null : antigravity.GetAntigravityGroup(AntigravityQuotaGroup.Gemini),
                    antigravityIsStale || !online, antigravityPlan,
                    !weeklyOnly && antigravity != null && antigravity.IsAntigravityGroupPending(AntigravityQuotaGroup.Gemini), estimate),
                new QuotaOverviewEntry(QuotaOverviewSource.AntigravityClaudeGpt, "AGY · Claude / GPT",
                    antigravity == null ? null : antigravity.GetAntigravityGroup(AntigravityQuotaGroup.ClaudeGpt),
                    antigravityIsStale || !online, antigravityPlan,
                    !weeklyOnly && antigravity != null && antigravity.IsAntigravityGroupPending(AntigravityQuotaGroup.ClaudeGpt), estimate)
            };
            UsageSnapshot claude = claudeCode == null ? null : claudeCode.GetClaudeCodeQuota();
            if (claude != null)
                entries.Add(new QuotaOverviewEntry(QuotaOverviewSource.ClaudeCode, "Claude Code", claude,
                    planType: claudeCode.PlanType));
            return new QuotaOverviewSnapshot(entries);
        }

        internal static DateTime? NormalizeTimestamp(DateTime time)
        {
            if (time == default(DateTime)) return null;
            return time.Kind == DateTimeKind.Local
                ? time.ToUniversalTime() : DateTime.SpecifyKind(time, DateTimeKind.Utc);
        }
    }
}
