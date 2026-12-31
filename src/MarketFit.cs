namespace ChaosLens;

// Similarity is computed before looking at the price. A higher asking price
// cannot make an item more comparable. Keep this score with its own listing.
internal static class MarketFit
{
    internal static double Compare(Item target, Item other, KeyStat[] keys, double[] rolls)
    {
        double possible = 0, matched = 0;
        void Include(double weight, double ratio)
        {
            possible += weight;
            matched += weight * Math.Clamp(ratio, 0, 1);
        }
        static double Near(double actual, double wanted)
        {
            if (actual <= 0 || wanted <= 0) return 0;
            // Small roll differences are common. A double or half roll is
            // meaningful, even when both pass the minimum in the search.
            return 1 - Math.Max(0, Math.Abs(Math.Log2(actual / wanted)) - .07);
        }
        Include(.65, target.BaseEn == other.BaseEn ? 1 : .35);
        if (target.Level > 0 && other.Level > 0)
            Include(.25, 1 - Math.Abs(target.Level - other.Level) / 12d);
        for (int i = 0; i < keys.Length; i++)
        {
            var k = keys[i];
            if (k.TradeId == "@ilvl") continue;
            double weight = BuildValue.Anchor(k.Key) ? 3 : k.Secondary ? .35 : Math.Clamp(k.Rank / 85, .55, 2);
            Include(weight, Near(rolls[i], k.Roll));
        }
        // Features omitted for query complexity or a wider search are still
        // useful locally. Utility T1s never carry the weight of skill levels.
        foreach (var (key, roll) in target.Explicit)
        {
            if (keys.Any(k => k.Key == key) || key.EndsWith(" resistance") && keys.Any(k => k.Key == "ele")) continue;
            int signal = BuildValue.Support(target, key, roll);
            Include(.10 + signal / 30d + (target.Layout.Tier(key) == 1 ? .12 : 0),
                Near(other.Explicit.GetValueOrDefault(key), roll));
        }
        if (target.Layout.Free > 0 && other.Layout.Free != null)
        {
            Include(.65, other.Layout.Prefixes >= target.Layout.Prefixes ? 1 : 0);
            Include(.65, other.Layout.Suffixes >= target.Layout.Suffixes ? 1 : 0);
        }
        return Math.Clamp(matched / possible, 0, 1);
    }

    // Only down-select if at least three independent competitors survive.
    internal static Offer[] Closest(Offer[] rows, DateTimeOffset now)
    {
        if (rows.Length < 4 || rows.Any(o => o.Row.Fit == null)) return rows;
        double third = rows.Where(r => now - r.Row.Indexed <= TimeSpan.FromHours(36))
            .Select(r => r.Row.Fit!.Value).OrderDescending().ElementAtOrDefault(2);
        if (third < .78) return rows;
        return rows.Where(o => o.Row.Direct || o.Row.Fit >= third - .15).ToArray();
    }

    // Two qualifying offers from the original narrow query can bound an
    // otherwise inflated fallback. A single ask, a stale pair, or an upgrade
    // is not enough. The input is already deduplicated and sorted by price.
    internal static double? DirectCompetition(Offer[] rows, DateTimeOffset now)
    {
        var direct = rows.Where(o => o.Row.Direct && o.Row.Fit >= .80 &&
            now - o.Row.Indexed <= TimeSpan.FromHours(36)).ToArray();
        for (int i = 1; i < direct.Length; i++)
            if (direct[i].Price <= direct[i-1].Price * 1.30) return direct[i].Price;
        return null;
    }

    // Broad amulet markets often mix ordinary rolls and much stronger upgrades.
    // Three independently priced substitutes can bound the ask when the next
    // group costs at least twice as much. Require recent or same-base support.
    internal static double? AmuletCompetition(Item item, KeyStat[] keys, Offer[] rows, DateTimeOffset now)
    {
        if (!Comparison.RareAmulet(item) || item.Special || item.Fractured || item.Corrupt ||
            item.Unknown.Count != 0 || item.PremiumBase || keys.Length < 4 ||
            keys.Any(k => k.Secondary || BuildValue.Anchor(k.Key) || k.Key is Comparison.Spirit or Comparison.MaxMana) ||
            rows.Length < 4 || rows[2].Price > rows[0].Price * 1.25 || rows[3].Price < rows[2].Price * 2)
            return null;
        var group = rows.Take(3).ToArray();
        if (group.Any(o => o.Row.Fit is null or < .60 ||
            keys.Where((k, i) => o.Row.Rolls.ElementAtOrDefault(i) < k.Roll * (k.Exact ? 1 : .9)).Any()))
            return null;
        bool same = group.Any(o => o.Row.Base == item.BaseEn && now - o.Row.Indexed <= TimeSpan.FromDays(3) &&
            !keys.Where((k, i) => o.Row.Rolls.ElementAtOrDefault(i) < k.Roll).Any());
        return same || group.Count(o => now - o.Row.Indexed <= TimeSpan.FromHours(36)) >= 2 ? rows[2].Price : null;
    }

    // Interpolate at the 40th percentile of seller weights. At equal weights
    // this is the usual linear sample quantile. Do not invent extra sellers.
    internal static double AskingPrice(Offer[] rows, double baseline, DateTimeOffset now)
    {
        if (rows.Length < 4 || rows.Any(o => o.Row.Fit == null)) return baseline;
        double Weight(Offer offer)
        {
            double days = Math.Max(0, (now - offer.Row.Indexed).TotalDays);
            double age = 1 / (1 + days / 2);
            return age * Math.Pow(Math.Max(.4, offer.Row.Fit!.Value), 2);
        }
        double[] weights = rows.Select(Weight).ToArray();
        if (weights.Max() - weights.Min() < .005) return baseline;
        var centres = new double[rows.Length];
        double cumulative = 0;
        for (int i = 0; i < weights.Length; i++)
        {
            centres[i] = cumulative + weights[i] / 2;
            cumulative += weights[i];
        }
        // Include both tails in the normalization, so even the cheapest and
        // most expensive listing are discounted when old or dissimilar.
        double point = cumulative * (.4 + .1 / rows.Length);
        int right = Array.FindIndex(centres, v => v >= point);
        if (right <= 0) return baseline;
        double lower = rows[right - 1].Price, upper = rows[right].Price;
        double result = lower + (upper - lower) * (point - centres[right - 1]) / (centres[right] - centres[right - 1]);
        // A single cheap listing cannot set the price, even with high fit.
        return Math.Clamp(result, rows[1].Price, rows[rows.Length / 2].Price);
    }
}
