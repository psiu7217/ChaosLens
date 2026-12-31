using ChaosLens;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class FractureChecks
{
    const string Armour = """
        Класс предмета: Нательные доспехи
        Редкость: Редкий
        Пример
        Доспех кромешной тьмы
        --------
        Качество: +20%
        Броня: 1649
        --------
        Гнёзда: S S
        --------
        Уровень предмета: 81
        --------
        +18% к сопротивлению холоду (rune)
        +18% к сопротивлению молнии (руна)
        --------
        +174 к максимуму здоровья (fractured)
        +185 к броне
        43% брони также применяется к получаемому урону от стихий
        Регенерация 33,9 здоровья в секунду
        82% повышение брони (desecrated)
        """;

    public static async Task Run(Feed rates, Action<bool, string> test)
    {
        var item = Item.Parse(Armour);
        var stats = Comparison.ForTrade(item);
        var query = Comparison.Query(item, stats)!;
        var wider = SearchPlan.Wider(item, stats, query).ToArray();
        test(item.Fractured && item.Fractures[Comparison.Life] == 174 && item.Ele == 36 && item.PermanentEle == 0,
            "a line tag alone identifies a fractured roll, distinct from both socket bonuses");
        test(stats.Length == 4 && stats.Any(k => k is { Key: Comparison.Life, Roll: 174, Tier: 4, Fractured: true }) &&
            stats.Any(k => k is { Key: Comparison.LifeRegen, Roll: 33.9, Tier: 1 }) &&
            stats.Any(k => k is { Key: Comparison.ElementalArmour, Roll: 43 }) && stats.Any(k => k.Roll == 1649),
            "fractured armour uses raw life, defence, mitigation and meaningful life regen");
        test(query.ToString().Contains("fractured.stat_3299347043") && !query.ToString().Contains("pseudo_total") &&
            wider.Length == 2 && wider.All(w => w.Keys.Any(k => k.Fractured && Comparison.Minimum(k) == 161) &&
                w.Keys.Any(k => k.TradeId == "@ar") && w.Keys.Any(k => k.Key == Comparison.ElementalArmour)),
            "no substitute for the fracture or defence pair in any widening step");
        var extra = Item.Parse(Armour + "\n+46 к максимуму здоровья\n+29 к силе\n+35% к сопротивлению холоду");
        test(extra.PermanentEle == 35 && extra.Ele == 71 && extra.V(Comparison.Life) == 220 &&
            Comparison.ForTrade(extra).Single(k => k.Fractured).Roll == 174, "do not add other life or strength to fractured life");
        var tagged = Item.Parse(Armour.Replace("(fractured)", "(расколотое)"));
        test(JsonNode.DeepEquals(query, Comparison.Query(tagged, Comparison.ForTrade(tagged))), "Russian fracture tag");
        var english = Item.Parse("""
            Item Class: Body Armours
            Rarity: Rare
            Sample
            Abyssal Cuirass
            --------
            Quality: +20%
            Armour: 1649
            Item Level: 81
            --------
            { Rune Modifier }
            +18% to Lightning Resistance
            +40 to maximum Life
            --------
            { Fractured Prefix Modifier "Fecund" (Tier: 4) }
            +174(160-179) to maximum Life
            --------
            +43% of Armour also applies to Elemental Damage
            33.9 Life Regeneration per second
            """);
        test(JsonNode.DeepEquals(query, Comparison.Query(english, Comparison.ForTrade(english))) &&
            english.V(Comparison.Life) == 174 && english.Runes[Comparison.Life] == 40, "advanced copy agrees with tagged copy");
        var plain = Item.Parse(Armour.Replace(" (fractured)", ""));
        test(!plain.Fractured && !Comparison.ForSnapshot(plain).Any(k => k.Key == "ele") &&
            Comparison.ForSnapshot(plain).Any(k => k.Key == Comparison.LifeRegen), "runes are excluded from snapshot features too");
        var missing = await Valuation.Check(item, offline: true);
        test(missing.Value == null && missing.Lots.Length == 0 && missing.Reason.Contains("раскол") &&
            missing.Trade == Comparison.Link(query), "never present generic snapshot prices for a fracture");
        var denied = new TradeChecks.Fake((_, _) => new(HttpStatusCode.TooManyRequests));
        var unknown = Item.Parse(Armour.Replace(" (fractured)", "") + "\nРасколотый предмет");
        var unknownQuote = await Valuation.Check(unknown, client: new(denied), fixedRates: rates);
        test(denied.Count == 0 && unknownQuote.Value == null && unknownQuote.Reason.Contains("не видно"),
            "item-level fracture flag cannot identify the locked affix");
        var pause = await Valuation.Check(item, client: new(denied), fixedRates: rates);
        test(denied.Count == 1 && pause.Problem?.RetryAt != null && pause.Reason.Contains("раскол") && pause.Value == null,
            "preserve the reason for no offline price during a server pause");

        var now = DateTimeOffset.UtcNow;
        JsonObject Lot(string id, int life, int ar, int ask, string type = "Warlord Cuirass") =>
            JsonSerializer.SerializeToNode(new
            {
                id, listing = new { indexed = now, account = new { name = id }, price = new { amount = ask, currency = "chaos", type = "~b/o" } },
                item = new
                {
                    rarity = "Rare", league = Common.League, baseType = type, ilvl = 81, fractured = true, extended = new { ar },
                    explicitMods = new object[]
                    {
                        new { description = $"+{life} to maximum Life", domain = "fractured" },
                        "+185 to Armour", "+43% of [Armour|Armour] also applies to [ElementalDamage|Elemental Damage]",
                        "33.9 Life Regeneration per second", "82% increased Armour"
                    }
                }
            })!.AsObject();
        var cheap = Lot("cheap", 170, 1590, 5);
        var own = Lot("own", 174, 1649, 8, item.BaseEn);
        var distant = Lot("distant", 167, 1898, 48);
        var upgrade = Lot("upgrade", 166, 1749, 16, item.BaseEn);
        upgrade["item"]!["explicitMods"]!.AsArray().Add("+46 to maximum Life");
        var stronger = TradeClient.Parse(upgrade, item, stats);
        test(stronger != null && stronger.Rolls[Array.FindIndex(stats, k => k.Fractured)] == 166 && stronger.Advantage.Contains("212"),
            "distinguish locked life from the total on an upgraded listing");
        test(TradeClient.Parse(own, item, stats) == null, "likely self listing cannot corroborate its own asking price");
        var wrong = Lot("wrong", 174, 1649, 1);
        var mods = wrong["item"]!["explicitMods"]!.AsArray();
        mods[0] = "+174 to maximum Life";
        mods.Add(new JsonObject { ["description"] = "+22 to Strength", ["domain"] = "fractured" });
        test(TradeClient.Parse(wrong, item, stats) == null, "ordinary life with a different fracture is not comparable");
        var other = Lot("other", 167, 1404, 10);
        var mark = other["item"]!["explicitMods"]![0]!.AsObject();
        mark.Remove("domain");
        mark["flags"] = new JsonObject { ["fractured"] = true };
        test(TradeClient.Parse(other, item, stats) == null && TradeClient.Parse(other, item, wider[0].Keys, true) != null,
            "nested fracture flag and a relaxed defence minimum");
        var separate = Lot("legacy", 167, 1610, 10);
        separate["item"]!["explicitMods"]!.AsArray().RemoveAt(0);
        separate["item"]!["fracturedMods"] = new JsonArray("+167 to maximum Life");
        test(TradeClient.Parse(separate, item, stats) != null, "legacy fracturedMods array");
        var resistance = Item.Parse(Armour.Replace(" (fractured)", "").Replace("Регенерация 33,9 здоровья в секунду", "+35% к сопротивлению холоду"));
        var runeOnly = Lot("runes", 170, 1590, 1);
        runeOnly["item"]!["runeMods"] = new JsonArray("+18% to Cold Resistance", "+18% to Lightning Resistance");
        var resistKey = Comparison.ForTrade(resistance).Single(k => k.Key == "ele");
        test(resistKey.Roll == 35 && TradeClient.Parse(runeOnly, resistance, [resistKey]) == null,
            "a seller's two runes do not satisfy the target's permanent resistance");

        var clock = now;
        var fixture = new TradeChecks.Fake((_, n) =>
        {
            clock = clock.AddSeconds(3);
            return n switch
            {
                1 => TradeChecks.Reply(new { id = "exact", total = 4, result = new[] { "cheap", "own", "upgrade", "distant" } }),
                2 => TradeChecks.Reply(new { result = new[] { cheap, own, upgrade, distant } }),
                3 => TradeChecks.Reply(new { id = "wide", total = 5, result = new[] { "cheap", "own", "other", "upgrade" } }),
                4 => TradeChecks.Reply(new { result = new[] { cheap, own, other, upgrade } }),
                _ => throw new Exception("extra request")
            };
        });
        var live = await Valuation.Check(item, client: new(fixture, () => clock), fixedRates: rates);
        test(fixture.Count == 4 && live.Live && live.Relaxed && live.Prices.SequenceEqual([5d, 10, 48]) &&
            live.Value == 9 && live.Quick == null && live.Estimate!.Confidence!.Score < 50,
            "two overlapping result sets, three independent sellers, no self-price or high upgrade bias");
        string path = Path.Combine(Path.GetTempPath(), "ChaosLens-cache-" + Guid.NewGuid() + ".json");
        try
        {
            var cache = new TradeCache(path);
            var direct = LiveMarket.Estimate(item, stats,
                new[] { cheap, distant, separate }.Select(r => TradeClient.Parse(r, item, stats)!), 3, rates, now);
            cache.Store(item, direct, now);
            var swapped = Item.Parse(Armour.Replace(" (fractured)", "").Replace("+185 к броне", "+185 к броне (fractured)"));
            var fallback = await Valuation.Check(item, offline: true, cache: cache);
            test(fallback.Value == direct.Value && fallback.Estimate?.Source == PriceSource.SavedTrade &&
                cache.Find(swapped, now) == null, "only reuse the price for the exact fracture");
        }
        finally { File.Delete(path); }
    }
}
