using ChaosLens;
using System.IO;
using System.Text.Json.Nodes;

internal static class ConfidenceChecks
{
    internal static Quote Example(int count = 8, bool wide = false)
    {
        var item = Item.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "boots-ru.txt")));
        var keys = Comparison.ForTrade(item);
        var now = DateTimeOffset.UtcNow;
        var feed = new Feed(JsonNode.Parse("""{"core":{"primary":"divine","rates":{"exalted":2342,"chaos":100}}}""")!.AsObject(), now);
        var rows = Enumerable.Range(1, count).Select(i =>
            new Listing("seller" + i, wide && i >= 4 ? 8 : 1, "exalted", now.AddHours(-i), item.BaseEn,
                keys.Select(k => k.Roll).ToArray()) { Level = 81 });
        var q = LiveMarket.Estimate(item, keys, rows, 46, feed, now);
        q.Source = "Демо";
        q.Foot = "Пример  ·  условные цены";
        return q;
    }

    internal static void Run(Item item, Feed feed, Action<bool, string> test)
    {
        var keys = Comparison.ForTrade(item);
        var now = DateTimeOffset.UtcNow;
        var rows = Enumerable.Range(1, 10).Select(n => new Listing(n.ToString(), 2.67, "chaos", now,
            item.BaseEn, keys.Select(k => k.Roll).ToArray()) { Level = 80 }).ToArray();
        Quote Check(IEnumerable<Listing> sample, bool relaxed = false, int total = 24) =>
            LiveMarket.Estimate(item, keys, sample, total, feed, now, relaxed: relaxed);
        int Score(Quote q) => q.Estimate!.Confidence!.Score;
        var perfect = Check(rows);
        test(Score(perfect) == 100 && perfect.Quick == 2 && perfect.Prices.Length == 10, "ten fresh independent sellers in agreement");
        var eight = Example();
        test(Score(eight) == 94 && eight.Headline == "0.0427 хаоса" && eight.Equivalent == "1 ex" &&
            eight.Quick == null && eight.Extra == "" && eight.Status == "" && eight.Estimate!.Sample.SamePrice,
            "screenshot: one exalt, identical asks, one price");
        test(Score(Check(rows.Take(8))) == Score(eight) && Score(Check(rows.Take(3))) < 50 &&
            Score(Check(rows.Take(5))) is >= 50 and < 75, "confidence increases with independent sellers");
        test(Score(Check([.. rows.Take(7), rows[0], rows[0]])) == Score(Check(rows.Take(7))), "seller duplicates cannot inflate score");
        test(Score(Check(rows, total: 1400)) == Score(perfect) && Score(Check(rows, total: 15000)) < Confidence.High,
            "unexamined search hits add no confidence");
        var old = Check(rows.Select(l => l with { Indexed = now.AddDays(-3) }));
        test(Score(old) < 50 && old.Quick == null, "stale market cannot receive green");
        var loose = Check(rows, relaxed: true);
        test(Score(loose) < 50 && loose.Quick == null && loose.Relaxed, "widened search is conservative before UI");
        var missing = Check(rows.Select(l => l with { Rolls = [] }));
        test(Score(missing) < 50 && missing.Quick == null, "identical prices alone are insufficient");
        var weak = Check(rows.Select(l => l with { Rolls = [.. l.Rolls.Take(3), 0, 0] }));
        test(Score(weak) < Confidence.High && weak.Quick == null, "recognition affects confidence");
        var spread = Example(wide: true);
        test(Score(spread) < 50 && spread.Quick == null && !spread.Estimate!.Sample.SamePrice, "price spread suppresses discount");
        var tails = Check(rows.Select((l,i) => i <= 1 ? l with { Amount = 1.8 } : l));
        test(tails.Estimate!.Sample.Low == tails.Estimate.Sample.High && Score(tails) < 75 &&
            tails.Quick == null && tails.Estimate.Confidence!.Hint.Contains("8 из 10"), "a flat middle can hide two cheaper asks");
        var low = Check([rows[0] with { Amount = .01 }, ..rows.Skip(1)]);
        test(Score(low) < 75 && low.Prices.Length == 9 && low.Quick == null && low.Lots.All(l => l.Chaos == 2.67), "excluded bait also excluded from chart");
        var upgrade = Check([rows[0] with { Amount = .1, Advantage = "+3" }, ..rows.Take(8)]);
        test(upgrade.Prices.SequenceEqual(rows.Take(8).Select(l => l.Amount)), "an upgrade from one seller cannot mask their comparable lot");
        var varied = Check(rows.Select((l, n) => l with { Amount = 2 + n * .1 }));
        var d = PriceDistribution.Create(varied.Prices, varied.Value)!;
        test(d.Estimate == varied.Value && d.Count == varied.Prices.Length && d.Bins.Sum(b => b.Count) == varied.Prices.Length &&
            varied.Lots.Select(l => l.Chaos!.Value).SequenceEqual(varied.Prices), "table and histogram come from the same sellers");
        test(ReferenceEquals(varied.AsRecent().Estimate, varied.Estimate), "minute cache reuses the whole estimate");
        var isolated = varied.Prices;
        isolated[0] = 100;
        test(varied.Prices[0] == 2 && varied.Estimate!.Sample.At(.4) == varied.Value, "chart cannot mutate the price sample");
        var snapshot = new Quote { Keys = keys };
        SnapshotPricing.Rare(item, snapshot, new Evidence(60, Enumerable.Repeat(60d, 12).ToArray(), 20, 400,
            now, 1000, keys.Length, false, []), feed);
        test(snapshot.Estimate is { Source: PriceSource.Model, Confidence: null, Faster: null } &&
            !snapshot.Extra.Contains("Модель") && snapshot.Status.Contains("снимку"), "no live claims for the offline model");
    }
}
