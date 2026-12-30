using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace UsagePeek
{
    internal sealed class GeminiWebQuota
    {
        public const string UsagePageUrl = "https://gemini.google.com/usage";
        private const string ProviderId = "gemini-web";
        internal const int MaximumPageTextLength = 24000;
        private static readonly Regex UsagePagePath = new Regex(@"^/(?:u/[0-9]+/)?usage/?$",
            RegexOptions.CultureInvariant);
        private static readonly Regex WindowHeading = new Regex(
            @"^[ \t]*(?:(?<session>Current usage|当前(?:用量|使用量)|目前(?:用量|使用量)|5[ \t]*小[时時](?:用量|限[额額])|現在の使用量)|" +
            @"Weekly (?:limit|usage)|每[周週](?:用量)?(?:限[额額]|上限)|每[周週]用量|1[ \t]*週間の上限)(?=$|[\s:])[ \t:]*",
            RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);
        private static readonly Regex UsageHeading = new Regex(
            @"^[ \t]*(?:Usage limits?|用量限[额額]|用量限制|用量上限|使用量上限)(?=$|[\s:])[ \t:]*(?<badge>[^\r\n]*)",
            RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);
        private static readonly Regex PercentLine = new Regex(
            @"^(?:(?<remaining>remaining|剩[余餘])|used|已使用|已用)?[ \t]*" +
            @"(?<value>[0-9]{1,3}(?:[.,][0-9]{1,4})?)[ \t]*%" +
            @"(?:[ \t]*(?:(?<remaining>remaining|left|剩[余餘])|used|已使用|已用|使用中|使用済み))?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex ResetLine = new Regex(
            @"^(?:Resets?(?:[ \t]+(?:at|on))?[ \t:]+|(?:重置|重設|刷新|恢[复復])(?:[于於]|[时時][间間])?[ \t:]*)" +
            @"(?<time>.+)$|^(?<time>.+?)[ \t]*(?:重置|重設|刷新|恢[复復]|にリセット(?:されます)?)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex ResetClock = new Regex(
            @"(?:(?:AM|PM|上午|下午|午前|午後)[ \t]*)?[0-9]{1,2}:[0-9]{2}(?::[0-9]{2})?(?:[ \t]*(?:AM|PM|上午|下午|午前|午後))?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly CultureInfo[] ResetCultures =
        {
            CultureInfo.GetCultureInfo("en-US"),
            CultureInfo.GetCultureInfo("zh-CN"),
            CultureInfo.GetCultureInfo("zh-TW"),
            CultureInfo.GetCultureInfo("ja-JP")
        };

        public static readonly GeminiWebQuota Default = new GeminiWebQuota(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UsagePeek"),
            token => SourceQuotaStatusLine.HasInternetConnection() ? GeminiWebUsagePage.Read(token) : null);

        private readonly string cachePath;
        private readonly UsageCache cache;
        private readonly QuotaHistory history;
        private readonly Func<CancellationToken, UsageSnapshot> readPage;
        private readonly SemaphoreSlim refreshGate = new SemaphoreSlim(1, 1);
        private UsageSnapshot current;
        private long confirmedObservationMilliseconds;
        private long confirmedPlanMilliseconds;
        private int networkGeneration;
#if USAGEPEEK_QA
        internal Func<CancellationToken, UsageSnapshot> ReadOnlyPageForTesting { get; set; }
#endif

        internal GeminiWebQuota(string directory, Func<CancellationToken, UsageSnapshot> readPage)
        {
            cachePath = Path.Combine(directory, "source-quotas", "gemini-web.json");
            cache = new UsageCache(cachePath);
            history = new QuotaHistory(Path.Combine(directory, "gemini-web-quota-history"));
            this.readPage = readPage;
        }

        public UsageSnapshot Load()
        {
            UsageSnapshot inMemory = Volatile.Read(ref current);
            if (inMemory != null) return inMemory.WithQuotaStale(true);
            UsageSnapshot snapshot = cache.Load();
            return snapshot != null && snapshot.ProviderId == ProviderId ? snapshot : null;
        }

        internal bool IsObservationConfirmed(DateTime observedAtUtc)
        {
            long milliseconds = observedAtUtc.Ticks / TimeSpan.TicksPerMillisecond;
            return milliseconds != 0 && milliseconds == Interlocked.Read(ref confirmedObservationMilliseconds);
        }

        internal bool IsPlanConfirmed(DateTime? observedAtUtc)
        {
            long milliseconds = observedAtUtc.GetValueOrDefault().Ticks / TimeSpan.TicksPerMillisecond;
            return milliseconds != 0 && milliseconds == Interlocked.Read(ref confirmedPlanMilliseconds);
        }

        internal string CurrentPlan(UsageSnapshot snapshot)
        {
            return snapshot == null ? null : UsageRefreshPolicy.CurrentPlan(snapshot.PlanType, snapshot.PlanObservedAtUtc,
                IsPlanConfirmed(snapshot.PlanObservedAtUtc), DateTime.UtcNow);
        }

        internal void MarkOffline()
        {
            Interlocked.Increment(ref networkGeneration);
            Interlocked.Exchange(ref confirmedObservationMilliseconds, 0);
            Interlocked.Exchange(ref confirmedPlanMilliseconds, 0);
        }

        public List<QuotaHistorySample> ReadHistory(DateTime fromUtc, DateTime untilUtc)
        {
            return history.Read(fromUtc, untilUtc);
        }

        public async Task<UsageSnapshot> RefreshAsync(CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!refreshGate.Wait(0)) return null;
            long previous = Interlocked.Read(ref confirmedObservationMilliseconds);
            long previousPlan = Interlocked.Read(ref confirmedPlanMilliseconds);
            int network = Volatile.Read(ref networkGeneration);
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                // A stalled browser can outlive this request. Keep the gate until its read actually ends.
                deadline.CancelAfter(TimeSpan.FromSeconds(4));
                CancellationToken token = deadline.Token;
                Task<UsageSnapshot> work = Task.Run(() => ReadAndStore(token, network));
                Task completed = await Task.WhenAny(work, Task.Delay(Timeout.Infinite, token)).ConfigureAwait(false);
                cancellation.ThrowIfCancellationRequested();
                if (completed != work)
                {
                    Interlocked.CompareExchange(ref confirmedObservationMilliseconds, 0, previous);
                    Interlocked.CompareExchange(ref confirmedPlanMilliseconds, 0, previousPlan);
                    return null;
                }
                deadline.Cancel();
                return await work.ConfigureAwait(false);
            }
        }

        private UsageSnapshot ReadAndStore(CancellationToken cancellation, int network)
        {
            UsageSnapshot confirmed = null;
            try
            {
                if (cancellation.IsCancellationRequested) return null;
                Func<CancellationToken, UsageSnapshot> reader = readPage;
                bool persist = true;
#if USAGEPEEK_QA
                if (ReadOnlyPageForTesting != null)
                {
                    reader = ReadOnlyPageForTesting;
                    persist = false;
                }
#endif
                UsageSnapshot observation = reader(cancellation);
                if (cancellation.IsCancellationRequested || network != Volatile.Read(ref networkGeneration)) return null;
                UsageSnapshot previous = Volatile.Read(ref current) ?? Load();
                UsageSnapshot snapshot = MergeObservation(previous, observation);
                if (snapshot == null) return null;

                // Missing membership evidence must not replace a verified cache or append a plan-specific sample.
                if (snapshot.LastAttributedGeminiQuota != null) persist = false;
                UsageSnapshot onDisk = persist ? cache.Load() : null;
                bool replacedPlan = onDisk != null && onDisk.PlanRevisionId != snapshot.PlanRevisionId;
                bool canSave = !replacedPlan || onDisk.FetchedAtUtc == default(DateTime) ||
                    UsageCache.PreserveQuota(cachePath, onDisk.LatestQuotaObservationUtc, onDisk);
                if (persist && canSave && cache.TrySave(snapshot, requireAtomicReplace: true) &&
                    observation.FetchedAtUtc != default(DateTime) &&
                    (onDisk == null || onDisk.PlanRevisionId != snapshot.PlanRevisionId ||
                        onDisk.FetchedAtUtc < observation.FetchedAtUtc &&
                        (observation.Primary != null && !SameWindow(onDisk.Primary, observation.Primary) ||
                            observation.Secondary != null && !SameWindow(onDisk.Secondary, observation.Secondary))))
                {
                    var sample = new UsageSnapshot
                    {
                        ProviderId = ProviderId,
                        FetchedAtUtc = observation.FetchedAtUtc,
                        PlanRevisionId = snapshot.PlanRevisionId,
                        Primary = observation.Primary,
                        Secondary = observation.Secondary
                    };
                    history.Record(sample, replacedPlan || (onDisk != null &&
                        (onDisk.Primary == null || onDisk.Secondary == null)));
                }
                Volatile.Write(ref current, snapshot);
                if (network != Volatile.Read(ref networkGeneration)) return snapshot.WithQuotaStale(true);
                confirmed = observation;
                return snapshot;
            }
            catch (OperationCanceledException) { return null; }
            finally
            {
                if (!cancellation.IsCancellationRequested && network == Volatile.Read(ref networkGeneration))
                {
                    Interlocked.Exchange(ref confirmedObservationMilliseconds, confirmed == null
                        ? 0 : confirmed.FetchedAtUtc.Ticks / TimeSpan.TicksPerMillisecond);
                    Interlocked.Exchange(ref confirmedPlanMilliseconds, confirmed == null
                        ? 0 : confirmed.PlanObservedAtUtc.GetValueOrDefault().Ticks / TimeSpan.TicksPerMillisecond);
                }
                refreshGate.Release();
            }
        }

        internal static UsageSnapshot MergeObservation(UsageSnapshot previous, UsageSnapshot observation)
        {
            if (observation == null || observation.ProviderId != ProviderId || (previous != null &&
                observation.LatestQuotaObservationUtc <= previous.LatestQuotaObservationUtc)) return null;

            bool hasPlan = observation.PlanObservedAtUtc.HasValue && !string.IsNullOrWhiteSpace(observation.PlanType);
            UsageSnapshot attributed = previous == null ? null : previous.LastAttributedGeminiQuota ?? previous;
            bool quotaOnly = !hasPlan && attributed != null && attributed.PlanType != null;
            if (quotaOnly && ((attributed.Primary == null && attributed.Secondary == null) ||
                (observation.Primary == null && observation.Secondary == null))) return null;
            bool samePlan = hasPlan && attributed != null && attributed.PlanRevisionId != null &&
                string.Equals(attributed.PlanType, observation.PlanType, StringComparison.Ordinal);
            bool reuse = samePlan || (attributed != null && !hasPlan && !quotaOnly);
            return new UsageSnapshot
            {
                ProviderId = ProviderId,
                ProviderName = observation.ProviderName,
                PlanType = hasPlan ? observation.PlanType : null,
                PlanObservedAtUtc = hasPlan ? observation.PlanObservedAtUtc : null,
                PlanRevisionId = !hasPlan ? null : samePlan ? attributed.PlanRevisionId : Guid.NewGuid().ToString("N"),
                LastAttributedGeminiQuota = quotaOnly ? attributed : null,
                QuotaRevision = previous == null ? 1 : previous.QuotaRevision + 1,
                Primary = observation.Primary ?? (reuse ? attributed.Primary : null),
                Secondary = observation.Secondary ?? (reuse ? attributed.Secondary : null),
                FetchedAtUtc = observation.FetchedAtUtc != default(DateTime) || !reuse
                    ? observation.FetchedAtUtc : attributed.FetchedAtUtc,
                IsStale = reuse && observation.FetchedAtUtc == default(DateTime),
                LocalTokenUsage = previous == null ? observation.LocalTokenUsage :
                    observation.LocalTokenUsage ?? previous.LocalTokenUsage,
                EstimateAudit = previous == null ? observation.EstimateAudit :
                    observation.EstimateAudit ?? previous.EstimateAudit
            };
        }

        private static bool SameWindow(UsageWindowSnapshot left, UsageWindowSnapshot right)
        {
            return left == null || right == null ? left == right :
                left.RemainingPercentExact == right.RemainingPercentExact && left.ResetsAtUtc == right.ResetsAtUtc;
        }

        internal static bool IsUsagePage(string address)
        {
            Uri uri;
            return Uri.TryCreate(address, UriKind.Absolute, out uri) && uri.Scheme == Uri.UriSchemeHttps &&
                uri.Host == "gemini.google.com" && uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo) &&
                UsagePagePath.IsMatch(uri.AbsolutePath);
        }

        internal static UsageSnapshot ParsePage(string text, DateTime observedAtUtc, TimeZoneInfo timeZone)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > MaximumPageTextLength) return null;
            text = text.Normalize(NormalizationForm.FormKC);
            UsageWindowSnapshot session = null;
            UsageWindowSnapshot weekly = null;
            Match heading = WindowHeading.Match(text);
            while (heading.Success)
            {
                Match next = heading.NextMatch();
                int start = heading.Index + heading.Length;
                int end = next.Success ? next.Index : text.Length;
                bool shortWindow = heading.Groups["session"].Success;
                UsageWindowSnapshot window = ReadWindow(text.Substring(start, Math.Min(end - start, 1200)),
                    shortWindow, observedAtUtc, timeZone);
                if (shortWindow && session == null) session = window;
                if (!shortWindow && weekly == null) weekly = window;
                if (session != null && weekly != null) break;
                heading = next;
            }

            string plan = ReadPlanType(text);
            if (plan == null && session == null && weekly == null) return null;
            return new UsageSnapshot
            {
                ProviderId = ProviderId,
                ProviderName = "Gemini 网页版",
                PlanType = plan,
                PlanObservedAtUtc = plan == null ? (DateTime?)null : observedAtUtc,
                Primary = session,
                Secondary = weekly,
                FetchedAtUtc = session == null && weekly == null ? default(DateTime) : observedAtUtc
            };
        }

        private static string ReadPlanType(string text)
        {
            Match heading = UsageHeading.Match(text);
            if (!heading.Success) return null;
            string badge = heading.Groups["badge"].Value.Trim();
            if (badge.Length == 0)
            {
                int start = heading.Index + heading.Length;
                string rest = text.Substring(start).TrimStart();
                int end = rest.IndexOfAny(new[] { '\r', '\n' });
                badge = (end < 0 ? rest : rest.Substring(0, end)).Trim();
            }

            switch (badge.ToLowerInvariant())
            {
                case "pro": case "ai pro": case "google ai pro": return "Google AI Pro";
                case "ultra": case "ai ultra": case "google ai ultra": return "Google AI Ultra";
                case "plus": case "ai plus": case "google ai plus": return "Google AI Plus";
                case "free": case "免费版": case "免費版": case "無料": return "Free";
                default: return null;
            }
        }

        private static UsageWindowSnapshot ReadWindow(string text, bool shortWindow, DateTime observedAtUtc, TimeZoneInfo timeZone)
        {
            decimal? used = null;
            DateTime? reset = null;
            foreach (string raw in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                Match percent = PercentLine.Match(line);
                decimal value;
                if (!used.HasValue && percent.Success &&
                    decimal.TryParse(percent.Groups["value"].Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint,
                        CultureInfo.InvariantCulture, out value) && value <= 100m)
                    used = percent.Groups["remaining"].Success ? 100m - value : value;
                if (reset.HasValue) continue;
                Match resetLine = ResetLine.Match(line);
                if (resetLine.Success) reset = ReadReset(resetLine.Groups["time"].Value,
                    shortWindow, observedAtUtc, timeZone);
            }

            if (!used.HasValue) return null;
            int usedPercent = (int)Math.Round(used.Value, MidpointRounding.AwayFromZero);
            if (used.Value > 0m && used.Value < 100m) usedPercent = Math.Max(1, Math.Min(99, usedPercent));
            return new UsageWindowSnapshot
            {
                Key = shortWindow ? "primary" : "secondary",
                Label = shortWindow ? "5 小时窗口" : "7 天窗口",
                WindowDurationMinutes = shortWindow ? 300 : 10080,
                UsedPercent = usedPercent,
                RemainingPercentExact = 100m - used.Value,
                ObservedAtUtc = observedAtUtc,
                ResetsAtUtc = reset
            };
        }

        private static DateTime? ReadReset(string value, bool shortWindow, DateTime observedAtUtc, TimeZoneInfo timeZone)
        {
            value = Regex.Replace(value.Trim(), @"\s+at\s+", " ", RegexOptions.IgnoreCase);
            Match clock = ResetClock.Match(value);
            if (!clock.Success) return null;
            string date = value.Substring(0, clock.Index).TrimEnd(' ', ',', '\t', 'の');
            DateTime observedLocal = TimeZoneInfo.ConvertTimeFromUtc(observedAtUtc, timeZone);
            foreach (CultureInfo culture in ResetCultures)
            {
                DateTime time;
                if (!DateTime.TryParse(clock.Value, culture, DateTimeStyles.NoCurrentDateDefault, out time)) continue;
                DateTime reset;
                if (date.Length == 0)
                {
                    if (!shortWindow) return null;
                    reset = observedLocal.Date.Add(time.TimeOfDay);
                    if (reset < observedLocal && reset.AddDays(1) <= observedLocal.AddHours(5))
                        reset = reset.AddDays(1);
                }
                else
                {
                    if (!DateTime.TryParse(date, culture, DateTimeStyles.AllowWhiteSpaces, out reset)) continue;
                    reset = reset.Date.Add(time.TimeOfDay);
                    if (!Regex.IsMatch(date, @"(?<![0-9])[0-9]{4}(?![0-9])"))
                    {
                        reset = reset.AddYears(observedLocal.Year - reset.Year);
                        if (reset < observedLocal.AddDays(-7) && reset.AddYears(1) <= observedLocal.AddDays(7))
                            reset = reset.AddYears(1);
                    }
                }

                if (timeZone.IsInvalidTime(reset) || timeZone.IsAmbiguousTime(reset)) return null;
                return TimeZoneInfo.ConvertTimeToUtc(reset, timeZone);
            }
            return null;
        }
    }
}
