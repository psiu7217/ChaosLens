namespace ChaosLens;

// Keep a deadline, not the remaining time measured when the lookup failed.
internal sealed record TradeProblem(string Title, DateTimeOffset? RetryAt = null)
{
    internal const string Limit = "Сервер Trade ограничил запросы",
        Unavailable = "Сервер Trade временно недоступен",
        Timeout = "Сервер Trade не отвечает",
        Connection = "Нет связи с сервером Trade";

    internal int SecondsLeft(DateTimeOffset now) => RetryAt is { } end && end > now
        ? (int)Math.Ceiling((end - now).TotalSeconds) : 0;
}

// Keep columns separate until they are drawn. Never put seller identifiers in the card.
public sealed record ComparableLot(string Price, double?[] Rolls, string? Age = null, int Level = 0,
    string Base = "", string Advantage = "", double? Chaos = null, double? SnapshotEx = null, double? Fit = null);

public class Quote
{
    public bool Live, Relaxed, WiderLink;
    public bool Hourly;
    public DateTimeOffset FeedTime;
    public Rate[] Rates = [];
    public RewardRow[] Rewards = [];
    internal bool RunePanel;
    public int Stack = 1;
    public string Notice = "";
    public string Name = "", Base = "", Source = "", Status = "", Reason = "", Details = "", Extra = "", Trade = "", Strict = "", Foot = "";
    internal ItemEstimate? Estimate { get; set; }
    internal double? ExchangeValue;
    public double? Value => Estimate?.Chaos ?? ExchangeValue;
    public double[] Prices => Estimate?.Sample.Copy() ?? [];
    public string Equivalent => Estimate?.Equivalent ?? "";
    public double? Quick => Estimate?.Faster?.Chaos;
    public double? QuickEx => Estimate?.Faster?.Exalted;
    public KeyStat[] Keys = [];
    public RateSample[] History = [];
    public int ItemLevel;
    internal string Slots = "";
    internal int MarketTotal;
    public ComparableLot[] Lots = [];
    public (string Date, double Price)[] Daily = [];
    public (string Period, Rate[] Rates)[] Hours = [];
    public int DetailCount => Lots.Length + Daily.Length + Hours.Length;
    public bool HasListings => Lots.FirstOrDefault()?.Age != null;
    internal bool HasSearchEvidence;
    internal TradeProblem? Problem;
    internal Item? RefreshItem;
    internal string? SessionKey;
    internal bool CanRefresh => RefreshItem != null && (Reused || Problem != null ||
        Estimate?.Source is PriceSource.SavedTrade or PriceSource.NameOnly or PriceSource.Model);
    internal Quote RefreshFailed(string message, TradeProblem? problem = null)
    {
        var copy = (Quote)MemberwiseClone();
        copy.Problem = problem;
        copy.Reused = true;
        copy.Notice = "Цена не обновлена  ·  " + message.Replace("РЕЗЕРВ  ·  ", "");
        if (Estimate != null) copy.Estimate = Estimate with { Confidence = null, Faster = null };
        return copy;
    }
    internal bool Reused { get; private set; }
    internal Quote AsRecent()
    {
        if (Reused) return this;
        // The overlay only reads completed cards. Keep the original Trade timestamp
        // and all listings, source links, chart data and pricing caveats intact.
        var copy = (Quote)MemberwiseClone();
        copy.Reused = true;
        if (Live) copy.Source = "Кэш " + Source;
        else copy.Notice = "Повтор  ·  " + Notice;
        return copy;
    }
    public bool Caution => Reason != "";
    public string Headline => Rates.Length > 0 ? string.Join("  ·  ", Rates.Select(r => Rate.Format(r.Amount) + " " + r.Label)) :
        Value is > 0 ? Price(Value.Value) : "Проверить вручную";
    public string Offer => QuickEx is > 0 ? Num(QuickEx.Value) + " ex" : Quick is > 0 ? Price(Quick.Value) : "Сверить";
}
