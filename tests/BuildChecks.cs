using ChaosLens;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class BuildChecks
{
    internal static async Task Run(Feed rates, Action<bool, string> test)
    {
        string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name + "-ru.txt"));
        var blade = Item.Parse(Read("sword"));
        var hood = Item.Parse(Read("hood"));
        var boots = Item.Parse(Read("boots"));
        test(blade.Layout is { Prefixes: 0, Suffixes: 2 } &&
            blade.Layout.Tier("adds # to # cold damage") == 2 && blade.Layout.Tier("adds # to # lightning damage") == 4 &&
            blade.Layout.Tier("# to accuracy rating") == 4 && blade.Layout.Tier("grants # life per enemy hit") == 1,
            "infer local tiers on the right weapon class and group physical/accuracy");
        test(hood.Layout is { Free: 0 } && hood.Layout.Floor("# to evasion rating") == 177 &&
            hood.Layout.Floor("# to accuracy rating") == 41, "helmet ranges come from the applicable pool");
        test(boots.Layout is { Prefixes: 1, Suffixes: 0 } && boots.Layout.Tier(Comparison.Speed) == 2,
            "advanced RU headings supply exact slot counts and tier");
        var grouped = Item.Parse("""
            Rarity: Rare
            Test
            Ancestral Sword
            --------
            Item Level: 80
            --------
            { Prefix Modifier "Champion's" (Tier: 4) }
            51(45-54)% increased Physical Damage
            +100(98-123) to Accuracy Rating
            { Suffix Modifier "of the Essence" }
            +3 to Level of all Attack Skills
            """);
        test(grouped.Layout is { Prefixes: 2, Suffixes: 2 } && grouped.Layout.Tier("# to accuracy rating") == 4,
            "one advanced English block can span two lines");
        test(Item.Parse(Read("sword") + "\nUndocumented modifier").Layout.Free == null &&
            Item.Parse(Read("sword") + "\nCorrupted").Layout.Free == null, "incomplete and special gear has no presumed empty slots");
        const string attack = "# to level of all attack skills";
        string text = Read("sword").Replace("Дарует 5 здоровья за каждый удар по врагу", "+3 к уровню всех умений атак");
        var target = Item.Parse(text);
        var stats = Comparison.ForTrade(target);
        var query = Comparison.Query(target, stats)!;
        test(stats[0].Key == attack && stats[0].Roll == 3 && stats[0].Exact &&
            BuildValue.Support(target, attack, 3) is > 0 and <= 12, "segment evidence and build priority for +3 attacks");
        var plans = SearchPlan.Wider(target, stats, query).ToArray();
        test(plans.Length == 2 && plans[0].Keys.Length == stats.Length && plans[1].Keys.Length == stats.Length - 1 &&
            !plans[1].Keys.Any(k => k.Key.Contains("lightning")), "strong attack bonus lets the weakest element go last");
        foreach (var step in plans.Prepend(new SearchStep(stats, query)))
        {
            var filters = step.Query["stats"]![0]!["filters"]!.AsArray();
            test(step.Query["type"]!.ToString() == target.BaseEn &&
                Feed.Read(step.Query["filters"]!["type_filters"]!["filters"]!["ilvl"]!["min"]) == 80 &&
                filters.Any(s => s!["id"]!.ToString() == "explicit.stat_3035140377" && Feed.Read(s["value"]!["min"]) == 3) &&
                filters.Any(s => s!["id"]!.ToString() == "explicit.stat_1037193709") &&
                filters.Count + step.Query["filters"]!["equipment_filters"]!["filters"]!.AsObject().Count <= 5,
                "every pass preserves base, level, attack family, primary element and Trade budget");
        }
        var arrow = Item.Parse("Rarity: Rare\nTest\nChieftain Bow\n--------\nItem Level: 82\nPhysical Damage: 130-250\nAttacks per Second: 1.4\n--------\nBow Attacks fire an additional Arrow\n+4 to Level of all Projectile Skills");
        var bowKeys = Comparison.ForTrade(arrow);
        test(bowKeys.Count(k => BuildValue.Anchor(k.Key) && k.Exact) == 2 &&
            Comparison.Query(arrow, bowKeys)!.ToString().Contains("stat_3885405204"), "singular extra arrow and projectile skill levels coexist");
        var implicitBow = Item.Parse("Rarity: Rare\nTest\nDualstring Bow\n--------\nItem Level: 82\nPhysical Damage: 130-250\nAttacks per Second: 1.4\n--------\nBow Attacks fire an additional Arrow (implicit)\n+4 to Level of all Projectile Skills");
        var implicitQuery = Comparison.Query(implicitBow, Comparison.ForTrade(implicitBow))!;
        test(implicitQuery["type"]!.ToString() == "Dualstring Bow" && !implicitQuery.ToString().Contains("stat_3885405204"),
            "implicit arrow locks the base without demanding a second explicit arrow");
        var caster = Item.Parse("Rarity: Rare\nTest\nAttuned Wand\n--------\nItem Level: 81\n--------\n+4 to Level of all Spell Skills\n26% increased Cast Speed\n90% increased Spell Damage\n+23 to Intelligence\nGain 40 Mana per enemy killed");
        var spell = Comparison.ForTrade(caster);
        test(spell[0].Key == "# to level of all spell skills" && spell.Any(k => k.Key == "#% increased cast speed" && !k.Secondary) &&
            spell.Any(k => k.Key == "#% increased spell damage" && !k.Secondary) && spell.Any(k => k.Secondary),
            "levels, cast speed and spell damage outrank utility rolls");
        test((await Valuation.Check(caster, true)).Value == null, "no generic offline substitutes for level-defined markets");

        var now = DateTimeOffset.UtcNow;
        JsonObject Lot(int i, string skill = "+3 to Level of all Attack Skills", int age = 1) =>
            JsonSerializer.SerializeToNode(new
            {
                id = "a" + i,
                item = new { league = Common.League, rarity = "Rare", baseType = target.BaseEn, ilvl = 80,
                    explicitMods = new[] { skill, "Adds 90 to 144 Cold Damage", "Adds 7 to 128 Lightning Damage",
                        "52% increased Physical Damage", "+99 to Accuracy Rating" },
                    extended = new { dps = 423.38, pdps = 192.75 } },
                listing = new { account = new { name = "seller" + i }, indexed = now.AddHours(-age),
                    price = new { type = "~b/o", amount = i + 2, currency = "chaos" } }
            })!.AsObject();
        test(TradeClient.Parse(Lot(1, "+3 to Level of all Melee Skills"), target, stats) == null &&
            TradeClient.Parse(Lot(1, "+2 to Level of all Attack Skills"), target, stats) == null,
            "local validation rejects even equal numeric levels of another family");
        var matched = TradeClient.Parse(Lot(0), target, stats)!;
        var unresolved = Item.Parse("Rarity: Rare\nSample\nAncestral Sword\n--------\nItem Level: 80\n--------\nUnknown property");
        var unknownKeys = Comparison.ForTrade(unresolved);
        test(Comparison.BaseOnly(unresolved, unknownKeys) && Comparison.Query(unresolved, unknownKeys)!["type"]!.ToString() == "Ancestral Sword",
            "known rare base remains searchable even with no recognised roll");
        var unknownOffers = Enumerable.Range(1,5).Select(n => TradeClient.Parse(Lot(n), unresolved, unknownKeys)!);
        var unknownQuote = LiveMarket.Estimate(unresolved, unknownKeys, unknownOffers, 300, rates, now);
        test(unknownQuote.Live && unknownQuote.Value == null && unknownQuote.Lots.Length == 5,
            "base listing prices never pose as a valuation of unknown rare equipment");
        test(matched.Fit > .95 && TradeClient.Parse(Lot(1, "+4 to Level of all Attack Skills"), target, stats)!.Advantage != "",
            "similarity excludes better skill tiers from market price");
        var cheap = Lot(0);
        cheap["listing"]!["price"]!["amount"] = .001;
        test(TradeClient.Parse(cheap, target, stats)!.Fit == matched.Fit, "price does not affect item similarity");
        var fresh = Enumerable.Range(0, 7).Select(i => matched with { Amount = i + 1, Seller = i.ToString() }).ToArray();
        Quote Rate(Listing[] rows) => LiveMarket.Estimate(target, stats, rows, 100, rates, now);
        var baseline = Rate(fresh);
        var aged = Rate(fresh.Select((o,i) => i < 3 ? o with { Indexed = now.AddDays(-6) } : o).ToArray());
        var lessClose = Rate(fresh.Select((o,i) => i < 3 ? o with { Fit = .55 } : o).ToArray());
        test(aged.Value > baseline.Value && aged.Value <= 4 && aged.Prices.Length == 7,
            "stale low offers have less influence and are not dropped on price alone");
        test(lessClose.Prices.SequenceEqual([4d,5,6,7]) && lessClose.Lots.Length == 4 && lessClose.Quick == null,
            "nearest sellers, chart and table use the same sample");
        var distant = Rate(fresh.Select(o => o with { Fit = .60, Amount = 2 }).ToArray());
        test(distant.Estimate!.Confidence!.Score < 50 && distant.Quick == null, "weak neighbours cannot give high confidence");

        var direct = fresh.Select((row, i) => row with { Direct = i < 2, Amount = i < 2 ? 1 + .1*i : 5 }).ToArray();
        Quote Wider() => LiveMarket.Estimate(target, stats, direct, 50, rates, now, relaxed: true);
        test(Wider().Value == 1.1 && Wider().Prices.Length == 7 && Wider().Quick == null,
            "two independent close competitors cap a broader, more expensive sample");
        direct[0] = direct[0] with { Indexed = now.AddDays(-3) };
        test(Wider().Value == 5 && Wider().Prices.Length == 5, "old direct ask cannot corroborate a lone cheap offer");

        var searches = new List<JsonNode>();
        var fake = new TradeChecks.Fake((req,n) =>
        {
            if (req.Method != HttpMethod.Post)
                return TradeChecks.Reply(new { result = Enumerable.Range(0,4).Select(i => Lot(i)) });
            searches.Add(JsonNode.Parse(req.Content!.ReadAsStringAsync().Result)!["query"]!);
            now = now.AddSeconds(3);
            return TradeChecks.Reply(new { id = "s" + n, total = n == 3 ? 4 : 2,
                result = n == 3 ? new[] { "a0", "a1", "a2", "a3" } : new[] { "a0", "a1" } });
        });
        var result = await Valuation.Check(target, client: new(fake, () => now), fixedRates: rates);
        test(result.Live && result.Relaxed && result.Quick == null && result.Trade.EndsWith("s3") &&
            result.Strict != "" && result.Keys.Length == 5 && result.Lots.Length == 4 && result.Estimate!.Confidence!.Score < 50 &&
            searches.Count == 3 && fake.Count == 4 && JsonNode.DeepEquals(searches[2], plans[1].Query), "two fallbacks, one fetch, honest links and confidence");
        var denied = new TradeChecks.Fake((_, n) =>
        {
            now = now.AddSeconds(3);
            return n == 1 ? TradeChecks.Reply(new { id = "empty", total = 0, result = Array.Empty<string>() }) :
                new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        });
        var blocked = await Valuation.Check(target, client: new(denied, () => now), fixedRates: rates);
        test(denied.Count == 2 && blocked.Problem?.Title == TradeProblem.Limit && blocked.Value == null,
            "refusal on the first wider step stops immediately");
    }
}
