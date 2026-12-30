using ChaosLens;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class ModifierChecks
{
    internal static async Task Run(Feed rates, Action<bool, string> test)
    {
        string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name));
        var wandText = Read("wand-ru.txt");
        var wand = Item.Parse(wandText);
        var stats = Comparison.ForTrade(wand);
        var query = Comparison.Query(wand, stats)!;
        var strict = Comparison.Query(wand, stats, strict: true)!;
        int Level(JsonObject q) => q["filters"]!["type_filters"]!["filters"]!["ilvl"]!["min"]!.GetValue<int>();
        test(wand.Level == 81 && wand.Granted?.Roll == 18 && wand.Unknown.Count == 0, "ilvl separate from character and granted skill");
        test(wand.Granted!.TradeId == "skill.mana_drain" && query.ToString().Contains("skill.mana_drain"), "granted skill filter");
        test(query["type"]!.ToString() == "Attuned Wand" && !query.ToString().Contains(wand.Name), "caster base without random name");
        test(Level(query) == 78 && Level(strict) == 81, "rare level window and full level in strict");
        var high = Item.Parse(wandText.Replace("Уровень предмета: 81", "Уровень предмета: 83").Split("+27 к")[0]);
        test(Comparison.LevelFloor(high) == 83, "high item level with crafting potential");
        var fractured = Item.Parse(wandText + "\nРасколотый предмет");
        test(Comparison.LevelFloor(fractured) == 81, "fractured item level");
        test(strict["stats"]![0]!["filters"]!.AsArray().Count == 5 && !strict.ToString().Contains("skill.mana_drain"), "respect anonymous query complexity");
        test(stats.Single(s => s.Key == Comparison.Mana) is { Roll: 141, TradeId: "explicit.stat_1050105434" }, "raw caster mana");
        test(stats.Single(s => s.Key == Comparison.Decay) is { Roll: 32, Secondary: false }, "decay primary");
        test(stats.Any(s => s.TradeId == "explicit.stat_3015669065" && s.Roll == 23), "extra fire");
        test(stats.Single(s => s.Key == Comparison.OnKill) is { Roll: 43, Secondary: true }, "on kill is a soft match");
        test(stats.Any(s => s.Key == "# to intelligence" && s.Roll == 27 && s.Secondary), "intelligence secondary");
        test(stats.Where(s => s.Secondary).All(s => !query.ToString().Contains(s.TradeId) && strict.ToString().Contains(s.TradeId)), "strict requires secondary stats");
        test(Comparison.Relax(wand, stats).Any(s => s.Key == Comparison.Decay), "relaxation does not drop decay");
        var noLevel = Item.Parse(wandText.Replace("Уровень предмета: 81", ""));
        test(noLevel.Level == 0 && Comparison.LevelFloor(noLevel) == 0 && Comparison.ForTrade(noLevel).Length == 5, "no inferred level");
        var qualified = Item.Parse(wandText.Replace("Уровень предмета:", "Жезл: Уровень предмета:").Replace("32%", "32(31-37)%").Replace("+141", "+141(125-149)"));
        test(qualified.Level == 81 && qualified.V(Comparison.Decay) == 32 && qualified.V(Comparison.Mana) == 141, "expanded RU wand");
        var alternate = Item.Parse("Item Class: Wands\nRarity: Rare\nEagle Branch\nAttuned Wand\n--------\nGrants Skill: Level 18 Mana Drain\nItem Level: 81\n--------\nGain 43 Mana per enemy killed\n+141 to maximum Mana\n+27 to Intelligence\n32% increased Decay inflicted\nGain 23% of Damage as Extra Fire Damage");
        test(Comparison.Query(alternate, Comparison.ForTrade(alternate))!.ToJsonString() == query.ToJsonString(), "same English query");
        test((await Valuation.Check(wand, offline: true)).Value == null, "no blind fallback on a caster with decay");
        var now = DateTimeOffset.UtcNow;
        JsonObject ListingRow(string rarity, string name, string basis, string[] explicitMods, int level, int sockets = 0) =>
            JsonSerializer.SerializeToNode(new
            {
                item = new { league = Common.League, rarity, name, baseType = basis, ilvl = level, explicitMods, sockets = new int[sockets] },
                listing = new { price = new { type = "~b/o", amount = 10, currency = "exalted" }, account = new { name = "seller" }, indexed = now }
            })!.AsObject();

        var helmText = Read("deidbell-ru.txt");
        var helm = Item.Parse(helmText);
        var helmetKeys = Comparison.ForTrade(helm);
        var helmetQuery = Comparison.Query(helm, helmetKeys)!;
        test(helm.English == "Deidbell" && helm.BaseEn == "Elite Greathelm" && helm.Level == 80 && helm.Armour == 290 &&
            helmetQuery["name"]!.ToString() == helm.English && helmetQuery["type"]!.ToString() == helm.BaseEn,
            "Deidbell identity, base and level");
        test(helmetKeys.Select(k => k.TradeId).SequenceEqual(["explicit.stat_1062208444", "explicit.stat_1316278494",
            "explicit.stat_2567751411", "explicit.stat_4080418644"]) && helmetKeys.Select(k => k.Roll).SequenceEqual([64d, 23, 25, 17]) &&
            !helmetQuery.ToString().Contains("stat_2866361420") && !helmetQuery.ToString().Contains("stat_11014011"),
            "local armour, warcry speed and area, strength, no constant corpse roll");
        var englishHelmet = Item.Parse("Item Class: Helmets\nRarity: Unique\nDeidbell\nElite Greathelm\n--------\nEzomyte Helmet: Item Level: 80\nArmour: 290\n--------\n64% increased Armour\n+17 to Strength\n23% increased Warcry Speed\nWarcries Explode Corpses dealing 10% of their Life as Physical Damage\nWarcry Skills have 25% increased Area of Effect");
        test(englishHelmet.Level == 80 && JsonNode.DeepEquals(helmetQuery, Comparison.Query(englishHelmet, Comparison.ForTrade(englishHelmet))),
            "Deidbell RU and EN use identical filters");
        var listedHelm = ListingRow("Unique", "Deidbell", "Elite Greathelm",
            ["64% increased [Armour|Armour]", "+18 to [Strength|Strength]", "29% increased [Warcry|Warcry] Speed",
             "[Warcry|Warcries] Explode [Corpse|Corpses] dealing 10% of their Life as [Physical] Damage",
             "[Warcry|Warcry] Skills have 23% increased Area of Effect"], 80);
        test(TradeClient.Parse(listedHelm, helm, helmetKeys)?.Rolls.SequenceEqual([64d, 29, 23, 18]) == true, "Trade listing maps all four Deidbell rolls");
        var global = Item.Parse("Rarity: Unique\nSample\nGold Ring\n--------\n64% increased Armour\n+21 to maximum Energy Shield");
        test(global.Ids["#% increased armour"] == "explicit.stat_2866361420" &&
            global.Ids["# to maximum energy shield"] == "explicit.stat_3489782002", "accessories retain global IDs");
        var armour = Item.Parse("Rarity: Magic\nElite Greathelm\n--------\nItem Level: 80\n64% increased Armour (fractured)\n+21 to Armour");
        test(armour.Affixes.Select(k => k.TradeId).SequenceEqual(["fractured.stat_1062208444", "explicit.stat_3484657501"]),
            "local armour is selected before converting to fractured ID");
        var defence = Item.Parse("Rarity: Rare\nSample\nOrnate Greaves\n--------\nItem Level: 80\n+22 to Evasion Rating\n63% increased Evasion Rating\n+44 to maximum Energy Shield");
        test(defence.Ids["# to evasion rating"] == "explicit.stat_53045048" && defence.Ids["#% increased evasion rating"] == "explicit.stat_124859000" &&
            defence.Ids["# to maximum energy shield"] == "explicit.stat_4052037485", "local energy shield and evasion");
        var shield = Item.Parse("Rarity: Rare\nSample\nBlacksteel Tower Shield\n--------\nItem Level: 80\n20% increased Block Chance");
        test(shield.Ids["#% increased block chance"] == "explicit.stat_2481353198", "local block chance");

        string[] rolls = ["[Gain] 26% of Damage as Extra [Fire] Damage", "+139 to maximum Mana",
            "+3 to Level of all [Cold|Cold] [Spell|Spell] Skills", "+21 to [Intelligence]", "Gain 41 Mana per enemy killed", "33% increased [Decay] inflicted"];
        var other = ListingRow("Rare", "Other", "Attuned Wand", rolls, 79);
        var better = TradeClient.Parse(other, wand, stats)!;
        test(better.Advantage.Contains("+3") && better.Level == 79 && better.Rolls.SequenceEqual([139d, 33, 26, 21, 41]), "stronger listed wand");
        test(TradeClient.Parse(ListingRow("Rare", "Other", "Attuned Wand", rolls, 77), wand, stats) == null, "under-level caster");
        test(TradeClient.Parse(ListingRow("Rare", "Other", "Siphoning Wand", rolls, 82), wand, stats) == null, "different granted skill base");
        var onlyBetter = LiveMarket.Estimate(wand, stats, [better], 1, rates, now);
        test(onlyBetter.Value == null && onlyBetter.Quick == null && onlyBetter.Extra.Contains("10 ex") && onlyBetter.Extra.Contains("+3"), "reference only, no guessed discount");
        var plain = TradeClient.Parse(ListingRow("Rare", "Other", "Attuned Wand", rolls.Where(s => !s.Contains("Level of")).ToArray(), 81), wand, stats)!;
        var similar = Enumerable.Range(1, 4).Select(n => plain with { Seller = "other" + n, Amount = 6 }).ToArray();
        var missing = Enumerable.Range(1, 6).Select(n => plain with { Seller = "plain" + n, Amount = 1, Rolls = [139, 33, 26, 0, 0] });
        var result = LiveMarket.Estimate(wand, stats, [better, ..similar, ..missing], 11, rates, now);
        test(result.Prices.Length == 4 && result.Prices.All(p => Math.Abs(p - .3) < .001) && result.Quick == null, "rank by secondary stats, omit premium");
        var mixed = LiveMarket.Estimate(wand, stats, [better, ..similar], 5, rates, now);
        test(mixed.Lots.Length == 5 && mixed.Lots[^1] is { Price: "10 ex", Level: 79 } reference &&
            reference.Advantage.Contains("+3") && reference.Rolls[4] == 41 && mixed.Lots[..4].All(l => l.Advantage == "") &&
            mixed.Prices.Length == 4, "upgraded lot stays outside sample");

        var moriorText = Read("morior-ru.txt");
        var morior = Item.Parse(moriorText);
        var mods = Comparison.ForTrade(morior);
        var body = Comparison.Query(morior, mods)!;
        test(morior.English == "Morior Invictus" && morior.BaseEn == "Grand Regalia" && morior.Level == 0, "unique name, base, no invented ilvl");
        test(mods.Length == 5 && mods.Count(s => Comparison.PerSocket(s.Key)) == 3 && mods.Single(s => s.Key == Comparison.Defence).Roll == 311, "all socket bonuses and no rune stats");
        test(mods.Select(s => s.Roll).SequenceEqual([11.4, 12, 10, 311, 4]), "decimal regen, defences and sockets");
        test(mods.All(s => s.TradeId.StartsWith('@') || body.ToString().Contains(s.TradeId)) && body.ToString().Contains("rune_sockets"), "variant search");
        var relaxed = Comparison.Relax(morior, mods);
        test(relaxed.Length == 4 && relaxed.Count(s => Comparison.PerSocket(s.Key)) == 3 && Comparison.Query(morior, relaxed, relaxed: true) != null, "never widen to other variants");
        test(Comparison.Query(morior, []) == null, "no name-only query");
        var incomplete = Item.Parse(moriorText[..moriorText.LastIndexOf("+10%", StringComparison.Ordinal)]);
        test(Comparison.Query(incomplete, Comparison.ForTrade(incomplete)) == null, "partial variant");
        var fallback = await Valuation.Check(morior, offline: true);
        test(fallback.Value == null && !fallback.Source.Contains("ninja") && fallback.Keys.Length == 5 && fallback.Trade != "", "no unique price by name for missing combo");
        string[] properties = ["306% increased [Armour], [Evasion] and [EnergyShield|Energy Shield]", "10.1 Life Regeneration per second per Socket filled",
            "12% increased Global [Armour], [Evasion] and [EnergyShield|Energy Shield] per Socket filled",
            "+9% to all [Resistances|Elemental Resistances] per Socket filled"];
        JsonObject Armour(string[] affixes, int slots = 4) => ListingRow("Unique", "Morior Invictus", "Grand Regalia", affixes, 84, slots);
        test(TradeClient.Parse(Armour(properties), morior, mods)?.Rolls.SequenceEqual([10.1, 12d, 9, 306, 4]) == true, "listed unique variant");
        test(TradeClient.Parse(Armour(properties, 3), morior, mods) == null, "wrong socket count");
        test(TradeClient.Parse(Armour([..properties[..3], "+10 to Spirit per Socket filled"]), morior, mods) == null, "wrong variant");
        var sameName = Item.Parse(moriorText.Replace("11.4 регенерация здоровья в секунду", "+11 к духу"));
        var cacheFile = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var cache = new TradeCache(cacheFile);
            cache.Store(morior, new Quote { Live = true, Estimate = new(PriceSource.Trade, 50, new PriceSample([40, 50, 60])) }, now);
            test(cache.Find(morior, now)?.Value == 50 && cache.Find(sameName, now) == null, "cache is specific to the variant");
        }
        finally { if (File.Exists(cacheFile)) File.Delete(cacheFile); }
    }
}
