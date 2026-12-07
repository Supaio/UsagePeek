using System;
using System.Globalization;

namespace UsagePeek
{
    internal static class UsageCardControl
    {
        internal static decimal ResolveRemainingExact(UsageWindowSnapshot value)
        {
            if (value == null) return 0m;
            decimal raw = value.RemainingPercentExact ?? value.RemainingPercent;
            return Math.Max(0m, Math.Min(100m, raw));
        }

        internal static string FormatRemainingPercent(UsageWindowSnapshot value)
        {
            if (value == null) return "—";
            decimal exact = ResolveRemainingExact(value);
            if (exact == 0m) return "0%";
            if (exact > 0m && exact < 1m) return "<1%";
            return Math.Round(exact, 0, MidpointRounding.AwayFromZero)
                .ToString("0", CultureInfo.InvariantCulture) + "%";
        }
    }
}
