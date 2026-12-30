namespace ChaosLens;

// Bind the rates once per lookup so lots, equivalents and suggested prices
// use the same conversion even if the global exchange cache advances an hour.
internal sealed class TradeRates(Feed? feed, ExchangeBook? hourly, DateTimeOffset now)
{
    readonly Dictionary<string, double> units = new();
    bool usedBook, usedFeed, usedCross;

    internal double InChaos(string currency)
    {
        if (currency == "chaos") return 1;
        if (units.TryGetValue(currency, out var saved)) return saved;
        double result = Lookup(currency);
        return units[currency] = double.IsFinite(result) && result > 0 ? result : 0;
    }

    double Lookup(string currency)
    {
        if (hourly != null && hourly.End == now.ToUnixTimeSeconds() / 3600 * 3600 &&
            Exchange.Rates(currency, hourly).FirstOrDefault(r => r.Id == "chaos") is { Amount: > 0 } rate)
        {
            usedBook = true;
            usedCross |= rate.Converted;
            return rate.Amount;
        }
        if (feed == null || (now - feed.Stamp).TotalMinutes is < -5 or > 240 || feed.Chaos <= 0) return 0;
        var core = feed.Json["core"];
        double unitsPerPrimary = core?["primary"]?.ToString() == currency ? 1 : Feed.Read(core?["rates"]?[currency]);
        double value = unitsPerPrimary > 0 ? feed.Chaos / unitsPerPrimary :
            feed.Json["lines"] is JsonArray ? Feed.Read(feed.Lines.FirstOrDefault(l => l["id"]?.ToString() == currency)?["primaryValue"]) * feed.Chaos : 0;
        if (value > 0) usedFeed = true;
        return value;
    }

    internal string Caption => string.Join("  ·  ", new[]
    {
        "Trade 2  ·  выкуп",
        usedBook ? $"GGG до {hourly!.Stamp.ToLocalTime():HH:mm}" + (usedCross ? " (пересчёт)" : "") : "",
        usedFeed ? $"poe.ninja {feed!.Stamp.ToLocalTime():HH:mm}" : ""
    }.Where(p => p != ""));
}
