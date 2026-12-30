using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace UsagePeek
{
    internal sealed class AnnualUsage
    {
        internal static readonly string[] Sources = { "Codex", "Antigravity", "Claude Code" };
        private static readonly char[] InvalidModelCharacters = { '\r', '\n', '\\', ':', '@' };
        internal readonly int Year;
        internal readonly long[] Daily;
        internal readonly long[] Hourly = new long[24];
        internal readonly long[] Platforms = new long[Sources.Length];
        internal readonly Dictionary<string, long> Models = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private readonly List<DateTime> times = new List<DateTime>();
        internal long Total { get; private set; }
        internal long Priced { get; private set; }
        internal decimal CostUsd { get; private set; }
        internal int ActiveDays { get; private set; }
        internal int LongestStreak { get; private set; }
        internal DateTime FirstDay { get; private set; }
        internal DateTime LastDay { get; private set; }
        internal DateTime PeakDay { get; private set; }
        internal TimeSpan LongestRun { get; private set; }
        internal string PartialSources { get; private set; }

        private AnnualUsage(int year)
        {
            Year = year;
            Daily = new long[DateTime.IsLeapYear(year) ? 366 : 365];
        }

        internal static List<AnnualUsage> ReadLocal(CancellationToken token)
        {
            return Read(DateTime.UtcNow, token, LocalUsageScanner.ResolveLedgerPath(),
                AdditionalUsageReader.AntigravityLedgerPath(), AdditionalUsageReader.ClaudeCodeLedgerPath());
        }

        internal static List<AnnualUsage> Read(DateTime nowUtc, CancellationToken token, params string[] paths)
        {
            var years = new Dictionary<int, AnnualUsage>();
            var partial = new List<string>();
            for (int i = 0; i < paths.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var ledger = new LocalUsageScanner(null, paths[i], null);
                bool complete = ledger.VisitRecordedUsage(item =>
                {
                    DateTime utc = item.EventUtc.ToUniversalTime();
                    if (utc > nowUtc) return;
                    DateTime local = utc.ToLocalTime();
                    AnnualUsage year;
                    if (!years.TryGetValue(local.Year, out year))
                        years.Add(local.Year, year = new AnnualUsage(local.Year));
                    year.Add(item, i, local, utc);
                }, token);
                if (!complete) partial.Add(Sources[i]);
            }
            int current = nowUtc.ToLocalTime().Year;
            if (years.Count == 0) years.Add(current, new AnnualUsage(current));
            foreach (AnnualUsage year in years.Values)
            {
                token.ThrowIfCancellationRequested();
                year.PartialSources = string.Join("、", partial);
                year.Finish();
            }
            return years.Values.OrderByDescending(year => year.Year).ToList();
        }

        private void Add(LocalUsageScanner.UsageLedgerEvent item, int source, DateTime local, DateTime utc)
        {
            long tokens = item.TotalTokens;
            string model = string.IsNullOrWhiteSpace(item.Model) ? "未知模型" : item.Model.Trim();
            if (model.Length > 100 || model.IndexOfAny(InvalidModelCharacters) >= 0 ||
                model.StartsWith("sk-", StringComparison.OrdinalIgnoreCase)) model = "未知模型";
            checked
            {
                Total += tokens;
                Platforms[source] += tokens;
                Daily[local.DayOfYear - 1] += tokens;
                Hourly[local.Hour] += tokens;
                LocalUsageDay.AddTokens(Models, model, tokens);
                if (item.HasPriceEstimate) { Priced += tokens; CostUsd += item.EstimatedCostUsd; }
            }
            times.Add(utc);
        }

        private void Finish()
        {
            if (Total == 0) return;
            DateTime january = new DateTime(Year, 1, 1);
            FirstDay = january.AddDays(Array.FindIndex(Daily, value => value > 0));
            LastDay = january.AddDays(Array.FindLastIndex(Daily, value => value > 0));
            PeakDay = january.AddDays(Array.IndexOf(Daily, Daily.Max()));
            int streak = 0;
            foreach (long value in Daily)
            {
                if (value == 0) { streak = 0; continue; }
                ActiveDays++;
                LongestStreak = Math.Max(LongestStreak, ++streak);
            }
            times.Sort();
            DateTime start = times[0];
            for (int i = 1; i < times.Count; i++)
            {
                if (times[i] - times[i - 1] > TimeSpan.FromMinutes(30)) start = times[i];
                if (times[i] - start > LongestRun) LongestRun = times[i] - start;
            }
            times.Clear();
            times.TrimExcess();
        }
    }
}
