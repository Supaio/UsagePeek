using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace UsagePeek
{
    internal sealed class AntigravityModelPrices
    {
        private const string GeminiPricingUrl = "https://aistudio.google.com/docs/pricing.md";
        private const string GeminiModelsUrl = "https://aistudio.google.com/docs/models.md";
        private const string ModelIndexMarker = "\n\n<!-- UsagePeek: Gemini model index -->\n";
        private readonly PublishedModelPrices gemini;
        private readonly PublishedModelPrices claude;
        private static readonly Regex GeminiSectionId = new Regex(
            @"\{(?:% id=""(?<id>gemini-[a-z0-9.-]{1,70})"" %|#(?<id>gemini-[a-z0-9.-]{1,70}))\}");
        private static readonly Regex GeminiModelLink = new Regex(
            @"\[`(gemini-[a-z0-9.-]{1,70})`\]\(/docs/models/(gemini-[a-z0-9.-]{1,70})(?:#[a-z0-9.-]+)?\)");
        private static readonly Regex GeminiFamily = new Regex(@"^## Gemini (\d+(?:\.\d+)?) \{#gemini-\1\}$");
        private static readonly Regex GeminiCode = new Regex(@"^\*\s+\*Model code\*\s+`gemini-([a-z]{2,32})`$");
        private static readonly Regex StandardTable = new Regex(@"(?m)^[ \t]*(?:### |\*\*)?Standard(?:\*\*)?[ \t]*\r?\n\s*<table(?: [^>]*)?>");
        private static readonly Regex HtmlCell = new Regex(@"<t[hd](?: [^>]*)?>((?:[^<]|<=)*)</t[hd]>");
        private static readonly Regex GeminiPromptRates = new Regex(
            @"^\$([0-9.]+), prompts <= (\d{1,6})k tokens\s+\$([0-9.]+), prompts > \2k(?: tokens)?$");
        private static readonly Regex GeminiDatedRates = new Regex(
            @"^\$([0-9.]+) through ([A-Za-z]+ \d{1,2}, \d{4})\.\s+\$([0-9.]+) starting ([A-Za-z]+ \d{1,2}, \d{4})\.$");
        private static readonly Regex Effort = new Regex(@"-(?:low|medium|high|xhigh|extra-high|extra|thinking|tiered|trial)$");
        private static readonly Regex ClaudeDate = new Regex(@"-\d{8}$");
        private static readonly Regex ClaudeName = new Regex(
            @"^Claude ([A-Za-z]+) ([0-9]+(?:\.[0-9]+)*)(?: \(\[(?:limited availability|retired[^]]*)\]\(https://[^)]+\)\)| \(for prompts (up to|over) ([\d,]+) tokens\))?$");
        private static readonly Regex ClaudeRate = new Regex(@"^\$([0-9]+(?:\.[0-9]+)?)\s*/\s*MTok(?:<sup>[0-9]+</sup>)?$");
        private static readonly Regex GeminiRate = new Regex(@"^(?:\* )?\$([0-9]+(?:\.[0-9]+)?)(?: \(text(?:, image, video| / image / video(?: / audio)?)?\))?$");

        public AntigravityModelPrices(string directory, Func<string> downloadGemini = null)
        {
            gemini = new PublishedModelPrices(Path.Combine(directory, "gemini-pricing.md"),
                GeminiPricingUrl, ParseGemini, downloadGemini ?? DownloadGeminiCatalog);
            claude = new PublishedModelPrices(Path.Combine(directory, "claude-pricing.md"),
                "https://platform.claude.com/docs/en/about-claude/pricing.md", ParseClaude);
        }

        private static string DownloadGeminiCatalog()
        {
            string rates = PublishedModelPrices.DownloadDocument(GeminiPricingUrl);
            if (string.IsNullOrWhiteSpace(rates)) return rates;
            try
            {
                return WithModelIndex(rates, PublishedModelPrices.DownloadDocument(GeminiModelsUrl));
            }
            catch (System.Net.WebException) { return rates; }
            catch (IOException) { return rates; }
        }

        // Cache only published family headings and model codes alongside the price
        // document. No model from a user's session is ever sent as a search term.
        internal static string WithModelIndex(string rates, string index)
        {
            if (string.IsNullOrEmpty(index)) return rates;
            var families = new Dictionary<string, string>(StringComparer.Ordinal);
            string family = null;
            foreach (string raw in index.Split('\n'))
            {
                string line = raw.Trim();
                if (line.StartsWith("## ", StringComparison.Ordinal))
                {
                    Match section = GeminiFamily.Match(line);
                    family = section.Success ? section.Groups[1].Value : null;
                }
                if (family == null) continue;
                Match model = GeminiCode.Match(line);
                if (model.Success) RegisterAlias(families, model.Groups[1].Value, family);
            }
            var rows = new List<string>();
            foreach (var item in families)
                if (item.Value != null) rows.Add(item.Value + " " + item.Key);
            if (rows.Count == 0) return rates;
            string combined = rates + ModelIndexMarker + string.Join("\n", rows);
            return combined.Length <= PublishedModelPrices.MaximumDocumentLength ? combined : rates;
        }

        public Dictionary<string, ModelTokenPrice> GetCached()
        {
            var result = new Dictionary<string, ModelTokenPrice>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in gemini.GetCached()) result[row.Key] = row.Value;
            foreach (var row in claude.GetCached()) result[row.Key] = row.Value;

            AddAlias(result, "gemini-4-hydrogen-tiered", "gemini-4-hydrogen");
            AddAlias(result, "gemini-4-helium", "gemini-helium");
            return result;
        }

        private static void AddAlias(Dictionary<string, ModelTokenPrice> prices, string alias, string model)
        {
            ModelTokenPrice price;
            if (!prices.ContainsKey(alias) && prices.TryGetValue(model, out price)) prices.Add(alias, price);
        }

        internal void CheckCatalogs(List<ModelTokenUsageSnapshot> usage)
        {
            if (usage == null || usage.Count == 0) return;
            bool google = false, anthropic = false;
            foreach (var item in usage)
            {
                if (string.IsNullOrEmpty(item.Model)) continue;
                google |= item.Model.StartsWith("gemini-", StringComparison.OrdinalIgnoreCase);
                anthropic |= item.Model.StartsWith("claude-", StringComparison.OrdinalIgnoreCase);
            }
            if (google) gemini.RefreshIfDueAsync(routineCheck: true);
            if (anthropic) claude.RefreshIfDueAsync(routineCheck: true);
        }

        // Standard USD / 1M text tokens. Keep the local AGY name in the ledger and match
        // aliases only here. A separately published price for an exact ID wins.
        internal static ModelTokenPrice Find(string model, IReadOnlyDictionary<string, ModelTokenPrice> published,
            DateTime eventUtc)
        {
            if (!model.StartsWith("gemini-", StringComparison.Ordinal) &&
                !model.StartsWith("claude-", StringComparison.Ordinal)) return null;
            ModelTokenPrice exact = null;
            if (published != null) published.TryGetValue(model, out exact);
            model = Effort.Replace(model, string.Empty);
            if (model.StartsWith("claude-", StringComparison.Ordinal))
                model = ClaudeDate.Replace(model.Replace('.', '-'), string.Empty);
            switch (model)
            {
                case "gemini-4-helium": model = "gemini-helium"; break;
                case "gemini-hydrogen": model = "gemini-4-hydrogen"; break;
                case "gemini-neon": model = "gemini-4-neon"; break;
                case "gemini-carbon": model = "gemini-4-carbon"; break;
                case "gemini-argon": model = "gemini-4-argon"; break;
                case "gemini-3.1-pro":
                case "gemini-3.1-pro-preview-customtools": model = "gemini-3.1-pro-preview"; break;
            }
            if (exact == null && published != null) published.TryGetValue(model, out exact);

            if (exact != null && exact.HasSchedule) return exact.At(eventUtc);
            // Google Cloud Model Garden lists promotional periods by usage date.
            // Never apply a later list price to an earlier, previously unpriced call.
            if ((model == "gemini-4-argon" || model == "gemini-4-carbon") &&
                eventUtc < new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc))
                return FlatPrice(2m, 0.1m, null, 10m);
            if ((model == "gemini-3.6-flash" || model == "gemini-3.7-flash" || model == "gemini-3.8-flash") &&
                eventUtc < new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc))
                return FlatPrice(0.75m, 0.075m, null, 3.75m);
            if (exact != null) return exact;

            // Offline coverage for the Antigravity model picker, including enterprise.
            // Orchestrator reports the actual planner and executor calls separately.
            switch (model)
            {
                case "gemini-helium":
                case "gemini-4-hydrogen": return FlatPrice(1.5m, 0.075m, null, 7.5m);
                case "gemini-4-neon": return FlatPrice(3m, 0.15m, null, 15m);
                case "gemini-4-carbon":
                case "gemini-4-argon": return FlatPrice(4m, 0.2m, null, 20m);
                case "gemini-3.6-flash":
                case "gemini-3.7-flash":
                case "gemini-3.8-flash": return FlatPrice(1.5m, 0.15m, null, 7.5m);
                case "gemini-3.1-pro-preview":
                    return new ModelTokenPrice(2m, 0.2m, null, 12m, 4m, 0.4m, null, 18m, 200000);
                case "claude-opus-5-6":
                case "claude-opus-5-5": return FlatPrice(4m, 0.2m, 5m, 20m);
                case "claude-sonnet-5-6":
                case "claude-sonnet-5-5": return FlatPrice(2m, 0.1m, 2.5m, 10m);
                case "claude-sonnet-4-5":
                case "claude-sonnet-4-6": return FlatPrice(3m, 0.3m, 3.75m, 15m);
                case "claude-opus-4-5":
                case "claude-opus-4-6":
                case "claude-opus-4-7":
                case "claude-opus-4-8": return FlatPrice(5m, 0.5m, 6.25m, 25m);
                default: return null;
            }
        }

        public async Task<bool> RefreshIfDueAsync(bool missingGemini, bool missingClaude)
        {
            Task<bool> geminiRefresh = missingGemini ? gemini.RefreshIfDueAsync() : Task.FromResult(false);
            Task<bool> claudeRefresh = missingClaude ? claude.RefreshIfDueAsync() : Task.FromResult(false);
            bool geminiUpdated = await geminiRefresh.ConfigureAwait(false);
            bool claudeUpdated = await claudeRefresh.ConfigureAwait(false);
            return geminiUpdated || claudeUpdated;
        }

        internal static Dictionary<string, ModelTokenPrice> ParseClaude(string markdown)
        {
            var prices = new Dictionary<string, ModelTokenPrice>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(markdown)) return prices;
            bool modelPricing = false;
            bool table = false;
            string shortId = null;
            int shortLimit = 0;
            ModelTokenPrice shortRate = null;
            foreach (string raw in markdown.Split('\n'))
            {
                string line = raw.Trim();
                if (line == "## Model pricing") { modelPricing = true; continue; }
                if (!modelPricing) continue;
                if (line.StartsWith("## ", StringComparison.Ordinal)) break;
                if (!line.StartsWith("|", StringComparison.Ordinal))
                {
                    if (table) break;
                    continue;
                }
                if (!table)
                {
                    table = line == "| Model | Base input tokens | 5m cache writes | 1h cache writes | Cache hits and refreshes | Output tokens |";
                    continue;
                }
                string[] cells = line.Trim('|').Split('|');
                if (cells.Length != 6) continue;
                Match model = ClaudeName.Match(cells[0].Trim());
                decimal? input = ParseRate(ClaudeRate, cells[1]);
                decimal? output = ParseRate(ClaudeRate, cells[5]);
                if (!model.Success || !input.HasValue || !output.HasValue) continue;
                string id = "claude-" + model.Groups[1].Value.ToLowerInvariant() + "-" + model.Groups[2].Value.Replace('.', '-');
                var rate = FlatPrice(input.Value, ParseRate(ClaudeRate, cells[4]), ParseRate(ClaudeRate, cells[2]), output.Value);
                if (!model.Groups[3].Success) { prices[id] = rate; continue; }
                int limit;
                if (!int.TryParse(model.Groups[4].Value, NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out limit) ||
                    limit <= 0) continue;
                if (model.Groups[3].Value == "up to")
                {
                    shortId = id;
                    shortLimit = limit;
                    shortRate = rate;
                }
                else if (shortId == id && shortLimit == limit)
                {
                    prices[id] = new ModelTokenPrice(shortRate.Input, shortRate.Cached, shortRate.CacheWrite,
                        shortRate.Output, rate.Input, rate.Cached, rate.CacheWrite, rate.Output, limit);
                    shortId = null;
                }
            }
            return prices;
        }

        internal static Dictionary<string, ModelTokenPrice> ParseGemini(string markdown)
        {
            var prices = new Dictionary<string, ModelTokenPrice>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(markdown)) return prices;
            var aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int index = markdown.IndexOf(ModelIndexMarker, StringComparison.Ordinal);
            if (index >= 0)
            {
                foreach (string row in markdown.Substring(index + ModelIndexMarker.Length).Split('\n'))
                {
                    if (!Regex.IsMatch(row, @"^\d+(?:\.\d+)? [a-z]{2,32}$")) continue;
                    string[] parts = row.Split(' ');
                    RegisterAlias(aliases, "gemini-" + parts[0] + "-" + parts[1], "gemini-" + parts[1]);
                }
                markdown = markdown.Substring(0, index);
            }
            foreach (string section in Regex.Split(markdown.Replace("\r\n", "\n"), @"(?m)^## "))
            {
                int newline = section.IndexOf('\n');
                if (newline < 0) continue;
                string heading = section.Substring(0, newline);
                Match model = GeminiSectionId.Match(heading);
                // Google also lists model codes directly below the title. Only accept
                // aliases from that model's own header, never from links in the body.
                string intro = section.Substring(newline + 1).TrimStart();
                int endIntro = intro.IndexOf("\n\n", StringComparison.Ordinal);
                if (endIntro >= 0) intro = intro.Substring(0, endIntro);
                MatchCollection codes = GeminiModelLink.Matches(intro);
                if (!model.Success && (codes.Count != 1 || codes[0].Groups[1].Value != codes[0].Groups[2].Value)) continue;
                string id = model.Success ? model.Groups["id"].Value : codes[0].Groups[1].Value;
                foreach (Match code in codes)
                    if (code.Groups[2].Value == id) RegisterAlias(aliases, code.Groups[1].Value, id);
                string title = (model.Success ? heading.Substring(0, model.Index) : heading).Trim()
                    .ToLowerInvariant().Replace(' ', '-');
                if (title.StartsWith("gemini-", StringComparison.Ordinal) &&
                    id == "gemini-4-" + title.Substring(7)) RegisterAlias(aliases, title, id);
                Match html = StandardTable.Match(section, newline);
                if (html.Success)
                {
                    int tableStart = html.Index + html.Length;
                    int tableEnd = section.IndexOf("</table>", tableStart, StringComparison.Ordinal);
                    if (tableEnd < 0) continue;
                    ModelTokenPrice price = ReadGeminiTable(section.Substring(tableStart, tableEnd - tableStart));
                    if (price != null) prices[id] = price;
                    continue;
                }
                // Older, still-valid offline caches use the tab/list representation.
                const string standard = "{% tab title=\"Standard\" %}";
                int start = section.IndexOf(standard, newline, StringComparison.Ordinal);
                if (start < 0) continue;
                start += standard.Length;
                int end = section.IndexOf("{% /tab %}", start, StringComparison.Ordinal);
                if (end < 0) continue;
                string table = section.Substring(start, end - start);
                if (table.IndexOf("Paid Tier, per 1M tokens in USD", StringComparison.Ordinal) < 0) continue;
                decimal? input = null, output = null, cached = null;
                foreach (string row in Regex.Split(table, @"(?m)^[ \t]*---[ \t]*\r?$"))
                {
                    string text = row.TrimStart();
                    if (text.StartsWith("* Input price", StringComparison.Ordinal)) input = ReadGeminiRate(row);
                    else if (text.StartsWith("* Output price", StringComparison.Ordinal)) output = ReadGeminiRate(row);
                    else if (text.StartsWith("* Context caching price", StringComparison.Ordinal)) cached = ReadGeminiRate(row);
                }
                if (input.HasValue && output.HasValue)
                    prices[id] = FlatPrice(input.Value, cached, null, output.Value);
            }
            foreach (var alias in aliases)
                if (alias.Value != null) AddAlias(prices, alias.Key, alias.Value);
            return prices;
        }

        private static void RegisterAlias(Dictionary<string, string> aliases, string name, string id)
        {
            if (name == id) return;
            string previous;
            aliases[name] = aliases.TryGetValue(name, out previous) && previous != id ? null : id;
        }

        private static ModelTokenPrice ReadGeminiTable(string table)
        {
            bool header = false;
            string input = null, output = null, cached = null;
            table = table.Replace("&lt;", "<").Replace("&gt;", ">").Replace("<br>", "\n").Replace("<br/>", "\n");
            foreach (string row in table.Split(new[] { "</tr>" }, StringSplitOptions.None))
            {
                MatchCollection cells = HtmlCell.Matches(row);
                if (cells.Count != 3) continue;
                string label = cells[0].Groups[1].Value.Trim();
                string paid = cells[2].Groups[1].Value.Trim();
                if (!header)
                {
                    if (label != "Feature" || paid != "Paid Tier, per 1M tokens in USD") return null;
                    header = true;
                    continue;
                }
                if (label == "Input price") input = paid;
                else if (label == "Output price" || label == "Output price (including thinking tokens)")
                    output = paid;
                else if (label == "Context caching price") cached = paid;
            }
            if (input == null || output == null) return null;
            decimal? flatInput = ReadGeminiTextPrice(input), flatOutput = ReadGeminiTextPrice(output);
            if (flatInput.HasValue && flatOutput.HasValue)
                return FlatPrice(flatInput.Value, cached == null ? null : ReadGeminiTextPrice(cached), null, flatOutput.Value);
            return ReadGeminiRatePair(input, output, cached);
        }

        private static ModelTokenPrice ReadGeminiRatePair(string input, string output, string cached)
        {
            // Only combine tiers when every column uses exactly the same threshold
            // or two adjacent calendar periods. Storage is a separate hourly charge.
            var pattern = GeminiPromptRates.IsMatch(input) ? GeminiPromptRates : GeminiDatedRates;
            string[] columns = { input, output, cached };
            decimal?[] first = new decimal?[3], second = new decimal?[3];
            Match boundary = null;
            for (int i = 0; i < columns.Length; i++)
            {
                if (columns[i] == null) continue;
                string cell = Regex.Replace(columns[i], @"(?m)^(?:[^\n]*\(storage price\)[^\n]*|Implicit caching only\.)$", "").Trim();
                Match pair = pattern.Match(cell);
                if (!pair.Success) return null;
                if (boundary == null) boundary = pair;
                if (pair.Groups[2].Value != boundary.Groups[2].Value ||
                    pair.Groups[4].Value != boundary.Groups[4].Value) return null;
                first[i] = ParseRate(GeminiRate, "$" + pair.Groups[1].Value);
                second[i] = ParseRate(GeminiRate, "$" + pair.Groups[3].Value);
                if (!first[i].HasValue || !second[i].HasValue) return null;
            }
            if (pattern == GeminiPromptRates)
            {
                int limit = int.Parse(boundary.Groups[2].Value, CultureInfo.InvariantCulture) * 1000;
                if (limit == 0) return null;
                return new ModelTokenPrice(first[0].Value, first[2], null, first[1].Value,
                    second[0], second[2], null, second[1], limit);
            }
            DateTime end, start;
            const DateTimeStyles utc = DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal;
            if (!DateTime.TryParseExact(boundary.Groups[2].Value, "MMMM d, yyyy", CultureInfo.InvariantCulture, utc, out end) ||
                !DateTime.TryParseExact(boundary.Groups[4].Value, "MMMM d, yyyy", CultureInfo.InvariantCulture, utc, out start) ||
                (start - end).Days != 1) return null;
            return new ModelTokenPrice(second[0].Value, second[2], null, second[1].Value,
                second[0], second[2], null, second[1], effectiveUtc: start,
                earlier: FlatPrice(first[0].Value, first[2], null, first[1].Value));
        }

        private static decimal? ReadGeminiTextPrice(string cell)
        {
            string[] lines = cell.Split('\n');
            decimal? rate = ParseRate(GeminiRate, lines[0]);
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (!line.Contains("$") || line.Contains("(storage price)")) continue;
                if (lines[0].Contains("(text") && line.EndsWith("(audio)", StringComparison.Ordinal)) continue;
                return null;
            }
            return rate;
        }

        private static decimal? ReadGeminiRate(string row)
        {
            decimal? rate = null;
            int column = 0;
            foreach (string line in row.Split('\n'))
            {
                string text = line.Trim();
                if (text.StartsWith("* ", StringComparison.Ordinal))
                {
                    column++;
                    if (column < 3) continue;
                    if (column > 3) return null;
                    rate = ParseRate(GeminiRate, text);
                    if (!rate.HasValue) return null;
                }
                else if (column == 3 && text.IndexOf('$') >= 0 &&
                    text.IndexOf("(storage price)", StringComparison.Ordinal) < 0)
                    return null;
            }
            return rate;
        }

        private static decimal? ParseRate(Regex pattern, string text)
        {
            Match match = pattern.Match(text.Trim());
            decimal rate;
            return match.Success && decimal.TryParse(match.Groups[1].Value, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out rate) && rate <= 1000000m ? (decimal?)rate : null;
        }

        private static ModelTokenPrice FlatPrice(decimal input, decimal? cached, decimal? write, decimal output)
        {
            return new ModelTokenPrice(input, cached, write, output, input, cached, write, output);
        }
    }
}
