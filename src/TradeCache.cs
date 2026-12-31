using System.Security.Cryptography;

namespace ChaosLens;

// A successful, full-strength search may serve as a short-lived offline fallback.
// Fingerprints are local. Never store copied text, account names, or trade result ids.
public sealed class TradeCache(string file)
{
    sealed record Entry(DateTimeOffset Stamp, double Value, double[] Prices);
    readonly object gate = new();
    static string Key(Item it)
    {
        var shape = new
        {
            League,
            it.Kind,
            it.Name,
            it.BaseEn,
            it.Category,
            it.Level,
            it.Quality,
            it.Armour,
            it.Shield,
            it.Evasion,
            it.Aps,
            it.Crit,
            it.Sockets,
            it.Corrupt,
            it.Fractured,
            it.Special,
            comparison = BuildValue.Equipment(it) || it.CraftBase
                ? (object)new
                {
                    schema = it.Fractured || it.ArmourPiece || it.Runes.Count > 0 ? 10 :
                        Comparison.RareAmulet(it) ? 9 : Comparison.CasterAccessory(it) ? 8 : 7,
                    it.Layout.Prefixes, it.Layout.Suffixes,
                    modTiers = it.ModLines.OrderBy(m => m.Key).Select(m => it.Layout.Tier(m.Key))
                }
                : 2,
            skill = it.Granted?.TradeId,
            skillLevel = it.Granted?.Roll,
            explicitMods = it.Fractures.Count > 0
                ? (object)new { rolls = it.Explicit.OrderBy(x => x.Key), fractures = it.Fractures.OrderBy(x => x.Key) }
                : it.Explicit.OrderBy(x => x.Key),
            damage = it.Damage.OrderBy(x => x.Key),
            mods = it.Values.OrderBy(x => x.Key),
            unknown = it.Unknown,
            tiers = it.Top.Order()
        };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(shape)));
    }
    Dictionary<string, Entry> Load(DateTimeOffset now)
    {
        if (!File.Exists(file) || new FileInfo(file).Length > 1_000_000) return new();
        var rows = JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(file));
        return rows?.Where(x => x.Value is { Value: > 0, Prices.Length: >= 3 and <= 10 } e &&
            e.Stamp <= now && now - e.Stamp < TimeSpan.FromHours(12) && e.Prices.All(p => p > 0 && double.IsFinite(p)) &&
            e.Value >= e.Prices.Min() && e.Value <= e.Prices.Max())
            .OrderByDescending(x => x.Value.Stamp).Take(200).ToDictionary() ?? new();
    }
    public void Store(Item it, Quote q, DateTimeOffset now)
    {
        if (!q.Live || q.Relaxed || q.Estimate is not { Source: PriceSource.Trade, Chaos: > 0, Sample.Count: >= 3 } price) return;
        lock (gate)
        {
            try
            {
                var rows = Load(now);
                rows[Key(it)] = new(now, price.Chaos, price.Sample.Copy());
                Save(file, JsonSerializer.Serialize(rows.OrderByDescending(x => x.Value.Stamp).Take(200).ToDictionary()));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        }
    }
    internal (DateTimeOffset Stamp, double Value, int Sellers)? Gem(Item it, DateTimeOffset now)
    {
        lock (gate)
        {
            try
            {
                if (Load(now).TryGetValue(Key(it), out var e) && now - e.Stamp < TimeSpan.FromMinutes(30))
                    return (e.Stamp, e.Value, e.Prices.Length);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
            return null;
        }
    }
    public Quote? Find(Item it, DateTimeOffset now)
    {
        lock (gate)
        {
            try
            {
                if (!Load(now).TryGetValue(Key(it), out var e)) return null;
                var keys = Comparison.ForTrade(it);
                var quote = new Quote
                {
                    Name = it.Name,
                    Base = Comparison.Caption(it),
                    Keys = keys,
                    ItemLevel = it.Level,
                    Slots = it.Layout.Summary,
                    Source = "Кэш Trade",
                    Estimate = new(PriceSource.SavedTrade, e.Value, new PriceSample(e.Prices)),
                    Status = "Прошлая проверка   " + e.Stamp.ToLocalTime().ToString("dd.MM · HH:mm"),
                    Details = "Продавцов в прошлом расчёте   " + e.Prices.Length,
                    Reason = "Рынок мог измениться. Перед продажей проверь свежие лоты.",
                    Foot = "Сохранённая оценка  ·  цены объявлений"
                };
                Comparison.AttachTradeLinks(quote, it, keys);
                return quote;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
        }
    }
}
