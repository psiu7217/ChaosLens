using ChaosLens;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class AccessoryChecks
{
    internal static async Task Run(Feed rates, Action<bool, string> test)
    {
        string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name + "-ru.txt"));
        var agony = Item.Parse(Read("agony"));
        var dusk = Item.Parse(Read("dusk"));
        const string leech = "leech #% of physical attack damage as life";
        test(agony.Layout is { Prefixes: 1, Suffixes: 0 } && agony.Quality == 0 &&
            agony.Ids[leech] == "explicit.stat_2557965901" && agony.Layout.Tier(leech) == 1 &&
            agony.Layout.Tier("#% to lightning resistance") == 2, "Breach implicit and global attack leech RU");
        test(dusk.Layout is { Prefixes: 2, Suffixes: 0 } && dusk.Layout.Tier(Comparison.SpellDamage) == 1 &&
            dusk.Layout.Tier(Comparison.CastSpeed) == 2 && dusk.Layout.Tier(leech) == 2 &&
            dusk.Layout.Tier("gain # life per enemy killed") == 3, "Genesis jewellery and three distinct suffixes");
        var english = Item.Parse("""
            Rarity: Rare
            Another Name
            Breach Ring
            --------
            Item Level: 80
            --------
            +20% to Maximum Quality (implicit)
            --------
            25% increased Mana Cost Efficiency of Spells
            39% increased effect of Arcane Surge on you
            68% increased Mana Regeneration Rate
            +36% to Lightning Resistance
            Leech 7.23% of Physical Attack Damage as Life
            """);
        var a = Comparison.ForTrade(agony);
        var d = Comparison.ForTrade(dusk);
        var first = Comparison.Query(agony, a)!;
        test(JsonNode.DeepEquals(first, Comparison.Query(english, Comparison.ForTrade(english))) &&
            english.Layout.Prefixes == 1, "caster filters independent of language and item name");
        double Min(KeyStat[] keys, string id) => Comparison.Minimum(keys.Single(k => k.TradeId == id));
        test(a.Length == 5 && a.Count(k => k.Tier == 1) == 3 &&
            Min(a, "explicit.stat_2653231923") == 23 && Min(a, "explicit.stat_2103650854") == 33 &&
            Min(a, "explicit.stat_789117908") == 60 && Min(a, Comparison.EmptyPrefixes) == 1 &&
            Min(a, "pseudo.pseudo_total_elemental_resistance") == 34, "caster trio by tier, resistance and prefix");
        var steps = SearchPlan.Wider(agony, a, first).ToArray();
        test(steps.Length == 2 && steps[0].Keys.Length == 4 && steps[1].Keys.Length == 3 &&
            steps[0].Keys.Any(k => k.Key == Comparison.ManaRegen) && steps.All(s =>
            Min(s.Keys, Comparison.EmptyPrefixes) == 1 && Min(s.Keys, "explicit.stat_2653231923") == 23 &&
            Min(s.Keys, "explicit.stat_2103650854") == 33 && s.Query["type"]!.ToString() == "Breach Ring"),
            "staged relaxation preserves spell pair and prefix count");
        var wider = SearchPlan.Wider(dusk, d, Comparison.Query(dusk, d)!).Single();
        test(d.Length == 3 && Min(d, "explicit.stat_2974417149") == 32 && Min(d, "explicit.stat_2891184298") == 17 &&
            Min(wider.Keys, "explicit.stat_2974417149") == 30 && Min(wider.Keys, "explicit.stat_2891184298") == 17 &&
            Min(wider.Keys, Comparison.EmptyPrefixes) == 2, "keep cast tier and two open prefixes when wider");
        test(!Comparison.ForTrade(Item.Parse(Read("dusk") + "\nUndocumented modifier")).Any(k => k.TradeId == Comparison.EmptyPrefixes) &&
            !Comparison.ForTrade(Item.Parse(Read("agony") + "\nCorrupted")).Any(k => k.TradeId == Comparison.EmptyPrefixes),
            "no presumed crafting slots on unverified items");
        test((await Valuation.Check(agony, true)).Value == null && (await Valuation.Check(dusk, true)).Value == null,
            "no generic model for caster pairs without saved trade");
        var now = DateTimeOffset.UtcNow;
        object Mod(string description, string name, string tier) => new { description, mods = new[] { new { name, tier } } };
        JsonObject Lot(int id, object[] lines) => JsonSerializer.SerializeToNode(new
        {
            id = $"lot{id}",
            item = new { league = Common.League, rarity = "Rare", baseType = "Breach Ring", ilvl = 81, explicitMods = lines },
            listing = new { account = new { name = $"seller{id}" }, indexed = now.AddHours(-2),
                price = new { type = "~b/o", amount = 1, currency = "divine" } }
        })!.AsObject();
        object damage = Mod("34% increased [Spell] Damage", "Glyphic", "P1");
        object cast = Mod("18% increased Cast Speed", "speed", "S2");
        var competitor = Lot(0, [damage, cast, Mod("+24% to Cold Resistance", "res", "S5"),
            Mod("Leech 7.4% of Physical Attack Damage as Life", "leech", "S1")]);
        var parsed = TradeClient.Parse(competitor, dusk, d);
        test(parsed != null && parsed.Rolls[Array.FindIndex(d, k => k.TradeId == Comparison.EmptyPrefixes)] == 2,
            "read prefix slots from anonymous trade metadata");
        var extra = Lot(0, [damage, cast, Mod("+146 to Accuracy Rating", "another", "P4")]);
        test(TradeClient.Parse(extra, dusk, d) == null, "empty suffixes cannot replace empty prefixes");
        test(TradeClient.Parse(Lot(0, [damage, Mod("16% increased Cast Speed", "slow", "S3")]), dusk, d) == null &&
            TradeClient.Parse(Lot(0, [damage, Mod("20% increased Cast Speed", "fast", "S1")]), dusk, d)?.Advantage is { Length: > 0 },
            "inferior cast tier rejected and superior tier shown separately");
        competitor["item"]!["fractured"] = true;
        test(TradeClient.Parse(competitor, dusk, d) == null, "fractured crafting pieces kept separate");
        var sellers = new[] { 10, 16, 32, 127 }.Select((price, i) => parsed! with
            { Seller = $"user{i}", Amount = price, Currency = "chaos" }).ToArray();
        Quote Price() => LiveMarket.Estimate(dusk, d, sellers, 32, rates, now);
        test(Price().Value == 10 && Price().Quick == null, "recent competing pair limits long tail");
        sellers[1] = sellers[1] with { Indexed = now.AddDays(-3) };
        test(Price().Value > 10, "single undercut with stale support cannot set price");
        sellers[1] = sellers[1] with { Indexed = now, Seller = sellers[0].Seller };
        test(Price().Value > 10, "competing evidence must come from separate sellers");

        var fake = new TradeChecks.Fake((req, n) =>
        {
            now = now.AddSeconds(3);
            if (req.Method == HttpMethod.Get)
                return TradeChecks.Reply(new { result = Enumerable.Range(1, 4).Select(i => Lot(i, [
                    Mod("25% increased Mana Cost Efficiency of Spells", "cost", "P1"),
                    Mod("39% increased effect of Arcane Surge on you", "surge", "P1")])) });
            return TradeChecks.Reply(new { id = "page" + n, total = n == 3 ? 4 : 0,
                result = n == 3 ? new[] { "lot1", "lot2", "lot3", "lot4" } : [] });
        });
        var result = await Valuation.Check(agony, client: new(fake, () => now), fixedRates: rates);
        test(fake.Count == 4 && result.Live && result.Relaxed && result.Equivalent == "1 div" &&
            result.Notice.Contains("68%") && result.Notice.Contains("36%") && result.Quick == null &&
            result.Estimate?.Confidence?.Score <= 49 && result.Reason.Contains("части свойств"),
            "pair-only reference discloses missing rolls and stays low confidence");
    }
}
