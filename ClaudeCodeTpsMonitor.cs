using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace UsagePeek
{
    internal sealed class ClaudeCodeTpsMonitor
    {
        private const int RecentLogs = 8;
        private const int TailBytes = 512 * 1024;
        private static readonly TimeSpan SampleWindow = TimeSpan.FromSeconds(CodexTpsMonitor.LiveSampleSeconds);
        private static readonly TimeSpan ActiveLogAge = TimeSpan.FromMinutes(5);
        private readonly string root;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer
            { MaxJsonLength = AdditionalUsageReader.MaximumLogLineLength };
        private Dictionary<string, LogSample> logs = new Dictionary<string, LogSample>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, long> previous = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly Queue<Tuple<DateTime, double>> output = new Queue<Tuple<DateTime, double>>();
        private DateTime previousPollUtc;

        public ClaudeCodeTpsMonitor() : this(AdditionalUsageReader.ResolveClaudeCodeProjects()) { }

        internal ClaudeCodeTpsMonitor(string root)
        {
            this.root = root;
        }

        public double? Poll(DateTime nowUtc)
        {
            var state = new AdditionalUsageTotals();
            FileInfo[] candidates;
            try
            {
                candidates = AdditionalUsageReader.FindClaudeLogs(root, state)
                    .Select(path => new FileInfo(path)).Where(file => file.Exists)
                    .OrderByDescending(file => file.LastWriteTimeUtc).Take(RecentLogs).ToArray();
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }

            var latest = new Dictionary<string, LogSample>(StringComparer.OrdinalIgnoreCase);
            var current = new Dictionary<string, LocalUsageScanner.UsageLedgerEvent>(StringComparer.Ordinal);
            bool readable = false;
            foreach (FileInfo file in candidates)
            {
                if (nowUtc - file.LastWriteTimeUtc > ActiveLogAge) continue;
                LogSample sample;
                logs.TryGetValue(file.FullName, out sample);
                if (sample == null || sample.Length != file.Length || sample.ModifiedAtUtc != file.LastWriteTimeUtc)
                {
                    var records = new Dictionary<string, LocalUsageScanner.UsageLedgerEvent>(StringComparer.Ordinal);
                    if (AdditionalUsageReader.ReadClaudeLog(file.FullName, json, state, records, CancellationToken.None, null, TailBytes))
                    {
                        sample = new LogSample { Length = file.Length, ModifiedAtUtc = file.LastWriteTimeUtc, Records = records };
                        readable = true;
                    }
                }
                else readable = true;
                if (sample == null) continue;
                latest[file.FullName] = sample;
                foreach (var entry in sample.Records)
                {
                    LocalUsageScanner.UsageLedgerEvent existing;
                    if (!current.TryGetValue(entry.Key, out existing) || existing.OutputTokens < entry.Value.OutputTokens)
                        current[entry.Key] = entry.Value;
                }
            }
            logs = latest;

            bool contiguous = previousPollUtc != default(DateTime) && previousPollUtc <= nowUtc &&
                nowUtc - previousPollUtc <= SampleWindow;
            if (!contiguous) output.Clear();
            var next = new Dictionary<string, long>(StringComparer.Ordinal);
            double added = 0;
            foreach (var entry in current)
            {
                long before;
                if (previous.TryGetValue(entry.Key, out before))
                {
                    if (contiguous) added += Math.Max(0L, entry.Value.OutputTokens - before);
                    next[entry.Key] = Math.Max(before, entry.Value.OutputTokens);
                }
                else
                {
                    if (contiguous && entry.Value.EventUtc >= nowUtc - SampleWindow && entry.Value.EventUtc <= nowUtc)
                        added += entry.Value.OutputTokens;
                    next[entry.Key] = entry.Value.OutputTokens;
                }
            }
            previous = next;
            previousPollUtc = candidates.Length == 0 ? default(DateTime) : nowUtc;
            if (added > 0) output.Enqueue(Tuple.Create(nowUtc, added));
            while (output.Count > 0 && output.Peek().Item1 <= nowUtc - SampleWindow) output.Dequeue();
            return output.Count == 0 && (candidates.Length == 0 || state.Partial && !readable)
                ? (double?)null : output.Sum(item => item.Item2) / SampleWindow.TotalSeconds;
        }

        private sealed class LogSample
        {
            public long Length;
            public DateTime ModifiedAtUtc;
            public Dictionary<string, LocalUsageScanner.UsageLedgerEvent> Records;
        }
    }
}
