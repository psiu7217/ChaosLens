using System.Text.Json;
using ChaosLens;

internal static class ExchangeChecks
{
    static Item Currency(string text) => Item.Parse("Класс предмета: Валюта\nРедкость: Валюта\n" + text);
    public static async Task Run(Item boots, Feed feed, Action<bool, string> test)
    {
        var chaos = Currency("Сфера хаоса\n--------\nРазмер стопки: 10/20");
        var div = Currency("Божественная сфера");
        var ex = Currency("Сфера возвышения");
        test(Exchange.Handles(chaos) && Exchange.Handles(div) && Exchange.Handles(ex) && !Exchange.Handles(boots), "supported currencies");
        var skill = Currency("Неогранённый камень умения (уровень 20)\n--------\nУровень предмета: 82");
        var lvl19 = Currency("Неограненный камень умения\n--------\nУровень камня: 19");
        var spirit = Currency("Неограненный камень духа (ур. 20)");
        var support = Currency("Неогранённый камень поддержки\n--------\nРанг: 5");
        test(skill.Tier == 20 && skill.Tag == "uncut-skill-gem-20" && skill.Level == 82, "tier in name");
        test(lvl19.Tag == "uncut-skill-gem-19" && lvl19.English == "Uncut Skill Gem (Level 19)", "RU gem property");
        test(spirit.Tag == "uncut-spirit-gem-20" && support.Tag == "uncut-support-gem-5", "separate gem families");
        foreach (var (name, tag, max) in new[] { ("Skill", "skill", 20), ("Spirit", "spirit", 20), ("Support", "support", 5) })
            for (int n = tag == "spirit" ? 4 : 1; n <= max; n++)
            {
                var gem = Item.Parse($"Item Class: Uncut {name} Gems\nRarity: Currency\nUncut {name} Gem (Level {n})\n--------");
                test(gem.Tag == $"uncut-{tag}-gem-{n}" && Feeds.Category(gem) == "UncutGems", "EN gem " + gem.Tag);
            }
        var unknown = await Valuation.Check(Currency("Неогранённый камень умения\n--------\nУровень предмета: 19"));
        test(unknown.Value == null && unknown.Reason.Contains("уровень"), "never use item level");
        var conflict = await Valuation.Check(Currency("Неограненный камень умения (уровень 20)\n--------\nУровень: 19"));
        test(conflict.Value == null && conflict.Rates.Length == 0, "ambiguous level");
        const string c = "Currency/CurrencyRerollRare", d = "Currency/CurrencyModValues", e = "Currency/CurrencyAddModToRare";
        object Pair(string a, string b, int n, int v, string league = Common.League)
        {
            a = "Metadata/Items/" + a; b = "Metadata/Items/" + b;
            return new { league, market_pair = new[] { a, b }, volume_traded = new Dictionary<string, int> { { b, v }, { a, n } } };
        }
        long end = Exchange.Boundary;
        var markets = new[]{Pair(c,d,1500,100),Pair(c,e,500,13000),Pair(d,e,100,35000),Pair(c,d,1,1,"Standard"),
            Pair(c,d,200,100,"HC "+Common.League),Pair(c,d,0,0),Pair("Gems/SkillGemUncut20",c,2000,100000),
            Pair(d,"Gems/SkillGemUncut20",400,100),Pair("Gems/SkillGemUncut19",e,200,2400),
            Pair(c,"Gems/ReservationGemUncut20",60,20),Pair("Gems/SupportGemUncut5",d,3,1)};
        string data = JsonSerializer.Serialize(new { next_change_id = end, markets });
        test(Exchange.Parse(data, end + 3600) == null, "never relabel previous hour");
        var book = Exchange.Parse(data, end)!;
        test(book.Ratio("divine", "chaos") == 15 && book.Ratio("chaos", "exalted") == 26, "ignore wrong leagues and empty volumes");
        var q = Exchange.QuoteFor(chaos, book, includeHistory: false)!;
        test(q.Stack == 10 && q.Hourly && q.Rates.Length == 2 && !q.Live && q.Quick == null && q.Notice == "", "stack and source");
        test(q.Rates[0].Id == "divine" && Rate.Format(q.Rates[0].Amount) == "0.0667" && Rate.Format(q.Rates[0].Amount * q.Stack) == "0.6667", "multiply before rounding");
        test(q.Rates[1].Amount == 26 && q.Details.Contains("15 хаосов"), "direct rates override cross");
        test(Exchange.Rates("divine", book)[1].Amount == 350 && Exchange.Rates("exalted", book)[0].Amount == 1d / 26, "quote both directions");
        var gem20 = Exchange.QuoteFor(skill, book, true, false)!;
        test(gem20.Name.EndsWith("20") && gem20.Notice.StartsWith("ОФЛАЙН") && gem20.Rates.Length == 3, "gem presentation");
        test(gem20.Value == 50 && gem20.Rates[1].Amount == 4 && !gem20.Rates[1].Converted, "direct item volume ratio");
        test(gem20.Rates[2].Converted && gem20.Rates[2].Amount == 1300 && gem20.Foot.Contains("*"), "cross rate explicit");
        var gem19 = Exchange.QuoteFor(lvl19, book, includeHistory: false)!;
        test(gem19.Rates[2].Amount == 12 && gem19.Value == 12d / 26 && gem19.Value != gem20.Value, "isolate levels");
        test(Exchange.QuoteFor(spirit, book, includeHistory: false)!.Value == 3, "spirit not skill");
        test(Exchange.QuoteFor(support, book, includeHistory: false)!.Caution, "thin market");
        test(Exchange.QuoteFor(Currency("Uncut Skill Gem (Level 18)"), book, includeHistory: false) == null, "missing tier");
        test(Exchange.QuoteFor(chaos, book with { End = end - 3600 }, includeHistory: false)!.Notice.Contains("РЕЗЕРВ"), "mark stale hour");
        test(Exchange.QuoteFor(chaos, book with { End = end - 73 * 3600 }, includeHistory: false) == null, "expire hourly");
        var fallback = Exchange.Converted("chaos", .05001, feed);
        test(fallback.Length == 2 && fallback[0].Amount == .05 && fallback[1].Amount == 20, "ninja equivalent");
        test(Exchange.Converted("uncut-skill-gem-20", 2, feed).Select(x => x.Amount).SequenceEqual([40d, 2d, 800d]), "ninja gem");
        var now = DateTimeOffset.UtcNow;
        var offers = Enumerable.Range(1, 4).Select(n => new Listing(n.ToString(), 1, "divine", now, "Ornate Greaves", []));
        test(LiveMarket.Estimate(boots, [], offers, 4, feed, now, book).Value == 15, "gear uses same chaos exchange");
        var current = new TradeRates(feed, book, now);
        test(current.InChaos("exalted") == book.Ratio("exalted", "chaos") &&
            current.InChaos(lvl19.Tag) == gem19.Value && current.Caption.Contains("пересчёт"),
            "trade and exchange share direct and indirect GGG pairs");
        test(current.InChaos("missing") == 0 && !current.Caption.Contains("ninja"), "absent rates are never assumed");
        var stale = new TradeRates(feed, book with { End = end - 3600 }, now);
        test(stale.InChaos("divine") == 20 && !stale.Caption.Contains("GGG") && stale.Caption.Contains("poe.ninja"),
            "a stale hourly book does not receive credit for the conversion");
        test(new TradeRates(feed with { Stamp = now.AddHours(1) }, null, now).InChaos("divine") == 0,
            "future conversion rates rejected");
        var saga = Runeshapes.Parse("Сага Утреда (1)")!;
        var greater = Runeshapes.Parse("Большая сфера хаоса (3)")!;
        test(saga.Tag == "uhtreds-saga" && saga.Count == 1 && greater.Tag == "greater-chaos-orb" && greater.Count == 3, "RU reward labels");
        test(Runeshapes.Parse("Uhtred's Saga (1)")?.Tag == saga.Tag && Runeshapes.Parse("Greater Chaos Orb ( 3 )")?.Count == 3, "EN rewards");
        test(Runeshapes.Parse("Сага Угреда (1)") is { Uncertain: true, Tag: "uhtreds-saga" }, "OCR correction flagged");
        test(Runeshapes.Parse("Большая сфера хаоса")?.Count == 0 && Runeshapes.Parse("Большая сфера хаоса (O)")?.Count == 0, "never guess missing count");
        test(Runeshapes.Parse("Неогранённый камень умения (уровень 20) (1)")?.Tag == "uncut-skill-gem-20", "level separate from yield");
        test(Runeshapes.Parse("Руна погони Фаррул (1)")?.Tag == "farruls-rune-of-the-chase", "rune reward");
        test(Runeshapes.Parse("? Сфера хаоса (3)") is { Uncertain: true, Tag: "" }, "clipped prefix suppressed");
        var recipeMarkets = new[] { Pair("Expedition/Expedition2LogbookUhtred", c, 3439, 36606), Pair("Currency/CurrencyRerollRare2", c, 57466, 168296), Pair("Expedition/Expedition2LogbookUhtred", c, 10, 1, "Standard") };
        var exchange = Exchange.Parse(JsonSerializer.Serialize(new { next_change_id = end, markets = recipeMarkets }), end)!;
        var comparison = Runeshapes.Compare([saga, greater], exchange, false);
        test(comparison.Rewards.Length == 2 && comparison.Rewards[0].Best && !comparison.Rewards[1].Best && Common.Num(comparison.Rewards[0].Total) == "10.64" && Common.Num(comparison.Rewards[1].Total) == "8.79", "saga vs three greater chaos");
        test(Runeshapes.Compare([saga, greater with { Count = 4 }], exchange, false).Rewards[1].Best, "compare full amount");
        test(Runeshapes.Compare([saga, greater with { Count = 0 }], exchange, false).Rewards.All(r => !r.Best), "unreadable count not ranked");
        test(Runeshapes.Compare([saga, greater], exchange with { End = end - 3600 }, false).Rewards.All(r => !r.Best), "older hours not ranked");
        test(Runeshapes.Compare([saga, greater], null, true).Rewards.All(r => !r.Best && r.Unit == 0), "offline absence");
        test(Runeshapes.Compare([saga, greater with { Tag = "unknown" }], exchange, false).Rewards.All(r => !r.Best), "unknown not zero");
        var stash = Currency("Сага Утреда");
        test(Exchange.Handles(stash) && Exchange.QuoteFor(stash, exchange, includeHistory: false)?.Value == comparison.Rewards[0].Total, "regular item price consistent with recipes");
    }
}
