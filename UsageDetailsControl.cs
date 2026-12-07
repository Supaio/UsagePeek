using System;
using System.Globalization;

namespace UsagePeek
{
    internal static class UsageDetailsControl
    {
        internal static decimal? ResolveSpendPercent(ClaudeCodeSpendLimit spend)
        {
            if (spend == null) return null;
            if (spend.UsedPercent.HasValue) return Math.Max(0m, spend.UsedPercent.Value);
            if (spend.UsedUsd.HasValue && spend.LimitUsd.HasValue && spend.LimitUsd.Value > 0m)
                return Math.Max(0m, spend.UsedUsd.Value * 100m / spend.LimitUsd.Value);
            return null;
        }

        internal static string FormatClaudeSpendLimit(
            ClaudeCodeSpendLimit spend,
            CurrencyDisplayState currency,
            DateTime nowUtc)
        {
            if (spend == null) return string.Empty;
            string amountPart = string.Empty;
            if (spend.UsedUsd.HasValue && spend.LimitUsd.HasValue)
            {
                decimal remainingUsd = Math.Max(0m, spend.LimitUsd.Value - spend.UsedUsd.Value);
                amountPart = "剩余 " + DisplayFormatting.FormatCreditMoney(remainingUsd, currency) + " / " +
                    DisplayFormatting.FormatCreditMoney(spend.LimitUsd.Value, currency);
            }
            else if (spend.LimitUsd.HasValue)
            {
                amountPart = "上限 " + DisplayFormatting.FormatCreditMoney(spend.LimitUsd.Value, currency);
            }
            else if (spend.UsedUsd.HasValue)
            {
                amountPart = "已用 " + DisplayFormatting.FormatCreditMoney(spend.UsedUsd.Value, currency);
            }

            decimal? usedPct = ResolveSpendPercent(spend);
            decimal? remainingPct = usedPct.HasValue ? (decimal?)Math.Max(0m, Math.Min(100m, 100m - usedPct.Value)) : null;
            string pctPart = remainingPct.HasValue
                ? Math.Round(remainingPct.Value, 0, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "%"
                : string.Empty;

            string result = amountPart;
            if (!string.IsNullOrEmpty(pctPart))
                result = string.IsNullOrEmpty(result) ? "剩余 " + pctPart : result + " (" + pctPart + ")";

            if (spend.ResetsAtUtc.HasValue)
            {
                TimeSpan remaining = spend.ResetsAtUtc.Value - nowUtc;
                string resetPart = remaining.TotalSeconds <= 0
                    ? "已到点 · 待同步"
                    : DisplayFormatting.FormatDuration(remaining) + "后重置";
                result = string.IsNullOrEmpty(result) ? resetPart : result + " · " + resetPart;
            }
            return string.IsNullOrEmpty(result) ? "已启用" : result;
        }
    }
}
