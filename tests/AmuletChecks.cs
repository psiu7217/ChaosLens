using ChaosLens;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class AmuletChecks
{
    internal static async Task Run(Feed rates, Action<bool, string> test)
    {
        string Read(string id) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, $"amulet-{id}-ru.txt"));
        var gold = Item.Parse(Read("gold"));
        var lapis = Item.Parse(Read("lapis"));
        var azure = Item.Parse(Read("azure"));
        var stellar = Item.Parse(Read("stellar"));
        var g = Comparison.ForTrade(gold);
        var l = Comparison.ForTrade(lapis);
        var a = Comparison.ForTrade(azure);
        var s = Comparison.ForTrade(stellar);
        JsonObject Query(Item it) => Comparison.Query(it, Comparison.ForTrade(it))!;
        double Min(KeyStat[] keys, string id) => Comparison.Minimum(keys.Single(k => k.TradeId == id));
        test(gold.Layout is { Prefixes: 1, Suffixes: 1 } && gold.Layout.Tier(Comparison.Accuracy) == 2 &&
            Min(g, "implicit.stat_3917489142") == 17 && Min(g, "explicit.stat_803737631") == 277 &&
            !Query(gold).ToJsonString().Contains("explicit.stat_3917489142"), "gold base rarity and global accuracy");
        test(!Query(gold).ToJsonString().Contains("explicit.stat_3489782002") &&
            Comparison.Query(gold, g, strict: true)!.ToJsonString().Contains("explicit.stat_3489782002") &&
            g.Single(k => k.Key == Comparison.FlatShield).Secondary, "minor shield affects similarity and strict search");
        var doubleRarity = Item.Parse(Read("gold") + "\n12% повышение редкости найденных предметов");
        test(doubleRarity.V(Comparison.Rarity) == 30 && doubleRarity.Implicit[Comparison.Rarity] == 18 &&
            Comparison.ForTrade(doubleRarity).Any(k => k.TradeId == "explicit.stat_3917489142" && k.Roll == 12),
            "implicit rarity must not inflate an explicit filter");
        test(lapis.Layout is { Prefixes: 0, Suffixes: 2 } && Min(l, Comparison.EmptySuffixes) == 2 &&
            Min(l, "explicit.stat_2482852589") == 27 && Min(l, "explicit.stat_2106365538") == 29 &&
            Min(l, "explicit.stat_1050105434") == 80, "paired defences, tier floor and open suffixes");
        test(azure.Layout.Free == 0 && a.Single(k => k.Key == Comparison.Life).Roll == 76 &&
            a.Single(k => k.Key == Comparison.Mana).Roll == 113 && Min(a, "explicit.stat_1379411836") == 14 &&
            !a.Any(k => k.TradeId.Contains("empty_")), "attribute bonus never substitutes for flat life and mana");
        test(stellar.Layout is { Prefixes: 1, Suffixes: 0 } && Min(s, Comparison.EmptyPrefixes) == 1 &&
            Min(s, "explicit.stat_1050105434") == 125 && Min(s, "explicit.stat_2748665614") == 7 &&
            Min(s, "explicit.stat_2891184298") == 17 && Min(s, "pseudo.pseudo_total_intelligence") == 25 &&
            s.Single(k => k.Key == Comparison.MaxMana).Tier == 1, "flat and percent mana alongside total intelligence");
        var english = Item.Parse("""
            Rarity: Rare
            Another Name
            Stellar Amulet
            --------
            Item Level: 80
            --------
            +5 to all Attributes (implicit)
            --------
            +132 to maximum Mana
            7% increased maximum Mana
            +24 to Intelligence
            +32% to Cold Resistance
            17% increased Cast Speed
            """);
        test(JsonNode.DeepEquals(Query(english), Query(stellar)), "same EN and RU market for rare mana amulets");
        var step = SearchPlan.Wider(stellar, s, Query(stellar)).Single();
        test(!step.Query.ContainsKey("type") && step.Query["filters"]!["type_filters"]!["filters"]!["category"]!["option"]!.ToString() == "accessory.amulet" &&
            Min(step.Keys, "explicit.stat_2748665614") == 7 && Min(step.Keys, "explicit.stat_1050105434") == 125 &&
            Min(step.Keys, "explicit.stat_2891184298") == 17 && Min(step.Keys, Comparison.EmptyPrefixes) == 1,
            "fallback retains core and a prefix even when allowing other bases");
        test(!Comparison.ForTrade(Item.Parse(Read("lapis") + "\nUnknown mod")).Any(k => k.TradeId == Comparison.EmptySuffixes) &&
            !Comparison.ForTrade(Item.Parse(Read("stellar") + "\nCorrupted")).Any(k => k.TradeId == Comparison.EmptyPrefixes),
            "unverified or corrupted amulets have no assumed empty slots");
        foreach (var item in new[] { gold, lapis, azure, stellar })
            test((await Valuation.Check(item, true)).Value == null, "avoid incompatible model for " + item.BaseEn);

        var now = DateTimeOffset.UtcNow;
        object Mod(string description, string name, string tier) => new { description, mods = new[] { new { name, tier } } };
        JsonObject Lot(int id, string basis, object[] lines, string[]? implicitMods = null) =>
            JsonSerializer.SerializeToNode(new
            {
                id = $"lot{id}",
                item = new { league = Common.League, rarity = "Rare", baseType = basis, ilvl = 80,
                    explicitMods = lines, implicitMods = implicitMods ?? [] },
                listing = new { account = new { name = $"seller{id}" }, indexed = now.AddHours(-2),
                    price = new { type = "~b/o", amount = 5 + id, currency = "exalted" } }
            })!.AsObject();
        object[] defence = [Mod("38% increased maximum Energy Shield", "shield", "P3"),
            Mod("46% increased Evasion Rating", "eva", "P2"), Mod("+108 to maximum Mana", "mana", "P5"),
            Mod("+33% to Cold Resistance", "cold", "S3")];
        test(TradeClient.Parse(Lot(1, lapis.BaseEn, defence), lapis, l) != null &&
            TradeClient.Parse(Lot(2, lapis.BaseEn, [..defence, Mod("+25 to Strength", "str", "S3")]), lapis, l) == null,
            "require two actual open suffixes on the listed item");
        object[] attack = ["+310 to Accuracy Rating", "+27 to Dexterity", "+30% to Cold Resistance", "18% increased Rarity of Items found"];
        test(TradeClient.Parse(Lot(1, gold.BaseEn, attack, ["18% increased Rarity of Items found"]), gold, g) != null &&
            TradeClient.Parse(Lot(2, gold.BaseEn, attack, ["12% increased Rarity of Items found"]), gold, g) == null,
            "verify base rarity independently of the seller's explicit bonus");
        object[] mana = [Mod("+132 to maximum Mana", "flat", "P4"), Mod("7% increased maximum Mana", "max", "P1"),
            Mod("17% increased Cast Speed", "cast", "S3")];
        test(TradeClient.Parse(Lot(1, "Jade Amulet", mana), stellar, step.Keys) == null &&
            TradeClient.Parse(Lot(1, "Jade Amulet", mana), stellar, step.Keys, true) != null &&
            TradeClient.Parse(Lot(1, "Gold Ring", mana), stellar, step.Keys, true) == null &&
            TradeClient.Parse(Lot(1, "Jade Amulet", [mana[0], mana[2]]), stellar, step.Keys, true) == null,
            "only a wider amulet query may use other bases and it never skips percent mana");
        var fake = new TradeChecks.Fake((req, n) =>
        {
            now = now.AddSeconds(3);
            if (req.Method == HttpMethod.Get)
                return TradeChecks.Reply(new { result = Enumerable.Range(1, 4).Select(i => Lot(i, "Jade Amulet", mana)) });
            return TradeChecks.Reply(new { id = "s" + n, total = n == 1 ? 0 : 4,
                result = n == 1 ? Array.Empty<string>() : ["lot1", "lot2", "lot3", "lot4"] });
        });
        var result = await Valuation.Check(stellar, client: new(fake, () => now), fixedRates: rates);
        test(result.Live && result.Relaxed && result.Quick == null && result.Notice.Contains("Другие базы") &&
            result.Notice.Contains("Интеллект") && result.Keys.Length == 4 && result.Prices.Length == 4 &&
            result.Estimate?.Confidence?.Score <= 49 && fake.Count == 3, "visible fallback and matching price sample");
        var busy = new TradeChecks.Fake((_, n) =>
        {
            now = now.AddSeconds(3);
            var msg = TradeChecks.Reply(new { id = "s" + n, total = 0, result = Array.Empty<string>() });
            msg.Headers.Add("X-Rate-Limit-Rules", "Ip");
            msg.Headers.Add("X-Rate-Limit-Ip", "5:10:60,15:60:300");
            msg.Headers.Add("X-Rate-Limit-Ip-State", "2:10:0,12:60:0");
            return msg;
        });
        var client = new TradeClient(busy, () => now);
        await Valuation.Check(stellar, client: client, fixedRates: rates);
        await Valuation.Check(stellar, client: client, fixedRates: rates);
        test(busy.Count == 2, "reserve remaining searches for manual requests before the server quota fills");
        var sellers = new[] { 1, 1, 1, 3, 3, 3, 3, 5 }.Select((price, i) =>
            new Listing("seller" + i, price, "chaos", now, "Jade Amulet", a.Select(k => k.Roll).ToArray()) { Fit = .7 }).ToArray();
        Quote Price() => LiveMarket.Estimate(azure, a, sellers, 80, rates, now);
        test(Price().Value == 1 && Price().Prices.Length == 8, "recent cheaper substitutes bound the ask");
        sellers[1] = sellers[1] with { Seller = sellers[0].Seller };
        test(Price().Value > 1, "duplicate seller does not confirm the lower group");
        for (int i = 0; i < 3; i++) sellers[i] = sellers[i] with { Seller = "other" + i, Indexed = now.AddDays(-4) };
        test(Price().Value > 1, "stale group alone cannot cap the price");
    }
}
