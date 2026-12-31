namespace ChaosLens;

public static partial class LiveMarket
{
    internal static readonly TradeClient Default = new();
    public static async Task<Quote> Check(Item target, CancellationToken cancel, TradeClient? client = null, Feed? fixedRates = null)
    {
        var stats = Comparison.ForTrade(target);
        if (target.Kind == "rare" && target.Fractured && !target.IsWaystone && !stats.Any(k => k.Fractured))
            throw new TradeUnavailable("Не видно, какое свойство расколото");
        if (target.Kind == "rare" && !target.IsWaystone && stats.Length < 2 && !Comparison.BaseOnly(target, stats))
            throw new TradeUnavailable("Мало фильтров для Trade");
        var query = Comparison.Query(target, stats) ?? throw new TradeUnavailable(
            Comparison.Variant(target) ? "Не распознан вариант предмета" : "Нет точного типа на Trade");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var ratesTask = fixedRates == null ? Feeds.Get("Currency") : Task.FromResult<Feed?>(fixedRates);
        var (page, offers) = await (client ?? Default).Lookup(target, stats, query, timeout.Token);
        cancel.ThrowIfCancellationRequested();
        var link = "https://www.pathofexile.com/trade2/search/poe2/" + Uri.EscapeDataString(League) + "/" + page.Id;
        if (page.Ids.Length == 0) throw new TradeUnavailable("На Trade нет совпадений") { SearchUrl = link };
        if (target.IsWaystone && offers.Count == 0)
            throw new TradeUnavailable("В первых лотах нет близких камней") { SearchUrl = link };
        if (Crafting.VerifyRolls(target) && offers.Count == 0)
            throw new TradeUnavailable("Свойства лотов не совпали") { SearchUrl = link };
        var rates = await ratesTask.WaitAsync(timeout.Token);
        Quote q;
        try
        {
            q = Estimate(target, page.Broadened ?? stats, offers, page.Total, rates, DateTimeOffset.UtcNow,
                fixedRates == null ? Exchange.Latest : null, relaxed: page.Broadened != null);
        }
        catch (TradeUnavailable e) { e.SearchUrl = link; throw; }
        if (page.Broadened != null)
        {
            q.Relaxed = true;
            var dropped = stats.ExceptBy(page.Broadened.Select(k => k.Key), k => k.Key).ToArray();
            string filter = dropped.Length == 1 ? "снят фильтр" : "сняты фильтры";
            q.Notice = dropped.Length == 0 ? "Расширенный поиск · ниже минимумы" :
                Comparison.CasterAccessory(target) || Comparison.RareAmulet(target) ? "Поиск расширен  ·  вне фильтров\n" + string.Join("   ·   ", dropped.Select(k => k.Summary)) :
                $"Расширенный поиск · {filter} «" + string.Join("», «", dropped.Select(k => k.Label.TrimEnd(' ', '%'))) + "»";
            if (Comparison.RequiresBase(target, stats) && !Comparison.RequiresBase(target, page.Broadened, relaxed: true))
                q.Notice = "Другие базы  ·  " + (dropped.Length > 0
                    ? "вне фильтров " + string.Join(", ", dropped.Select(k => k.Summary)) : "те же свойства");
            if (q.Value == null) q.Notice += " · без оценки";
            if (q.Reason == "") q.Reason = "Сравнение с менее строгими фильтрами. Проверь цену вручную.";
        }
        q.Problem = page.Problem;
        q.Trade = link;
        if (Comparison.Variant(target) && page.Broadened == null && q.Value == null)
        {
            var wide = Comparison.Query(target, Comparison.Relax(target, stats), relaxed: true);
            if (wide != null && !JsonNode.DeepEquals(wide, query))
            {
                q.Strict = Comparison.Link(wide);
                q.WiderLink = true;
                q.Reason = "Мало близких лотов. «Шире» покажет те же виды бонусов с менее строгими значениями.";
            }
        }
        else if (Comparison.HasStrictSearch(target) && Comparison.Query(target, stats, strict: true) is { } strict &&
                 (page.Broadened != null || !JsonNode.DeepEquals(strict, query)))
            q.Strict = Comparison.Link(strict);
        return q;
    }
}
