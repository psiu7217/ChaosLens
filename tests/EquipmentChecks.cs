using ChaosLens;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using static TradeChecks;

internal static class EquipmentChecks
{
    // Keep an explicit list of non-gear families. A new equipment category in
    // the data should trigger a failing test, not a silent unsupported F3 card.
    static void CheckDictionary()
    {
        using var stream = typeof(Item).Assembly.GetManifestResourceStream("lexicon")!;
        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        var names = JsonSerializer.Deserialize<Dictionary<string, string[]>[]>(gzip)![0];
        int bases = 0, uniques = 0;
        foreach (var (name, data) in names)
        {
            if (data[3] != "")
            {
                var unique = Item.Parse($"Rarity: Unique\n{name}\n{data[3]}\n--------");
                if (unique.English != data[0] || unique.BaseEn != data[3] || !unique.CanSearchTrade)
                    throw new Exception($"Unique identification failed: {name}");
                uniques++;
                continue;
            }
            if (data[1] is "" or "Support Skill Gem" or "Active Skill Gem" or "SoulCore" or "Currency" or "Omen" or
                "UncutSkillGem" or "MetaSkillGem" or "Map" or "MapFragment" or "PinnacleKey" or "VaultKey" or
                "MiscMapItem" or "BrequelFruit" or "QuestItem" or "AssassinCoin" or "Incubator" or "ExpeditionLogbook" or "Breachstone") continue;
            foreach (string rarity in new[] { "Normal", "Magic" })
            {
                string title = rarity == "Magic" ? name + " of Testing" : name;
                var it = Item.Parse($"Rarity: {rarity}\n{title}\n--------\nItem Level: 80");
                if (!it.CraftBase || it.BaseEn != data[0] || Comparison.Query(it, Comparison.ForTrade(it))?["type"]?.ToString() != data[0])
                    throw new Exception($"Trade base selection failed: {rarity} {name} ({data[1]})");
                bases++;
            }
        }
        Console.WriteLine($"Equipment dictionary OK: {bases} base queries, {uniques} unique names");
    }

    internal static async Task Run(Feed rates, Action<bool, string> test)
    {
        CheckDictionary();
        string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name));
        JsonObject Query(Item i) => Comparison.Query(i, Comparison.ForTrade(i))!;
        var now = DateTimeOffset.UtcNow;
        JsonObject Row(string basis, string rarity, int ilvl, string[] mods, int n = 0, string name = "") =>
            JsonSerializer.SerializeToNode(new
            {
                id = $"ref{n}",
                item = new { league = Common.League, rarity, name, baseType = basis, ilvl, explicitMods = mods },
                listing = new { price = new { type = "~b/o", amount = n < 2 ? 1 : 2, currency = "exalted" },
                    account = new { name = $"seller{n}" }, indexed = now }
            })!.AsObject();

        var bootsText = Read("legionstride-ru.txt");
        var boots = Item.Parse(bootsText.Replace("Уровень предмета:", "Сапоги эзомитского происхождения: Уровень предмета:"));
        var rolls = Comparison.ForTrade(boots);
        test(boots.English == "Legionstride" && boots.BaseEn == "Rough Greaves" && boots.Level == 80 &&
            rolls.Select(k => k.TradeId).SequenceEqual(["explicit.stat_3484657501", "explicit.stat_915769802"]) &&
            rolls.Select(k => k.Roll).SequenceEqual([62d, 59]), "Legionstride local armour and stun threshold only");
        var lot = Row("Rough Greaves", "Unique", 66, ["+63 to [Armour|Armour]", "+62 to [StunThreshold|Stun Threshold]",
            "+10% to [Block] chance", "100% increased [Block] chance while [Sprint|Sprinting]"], name: "Legionstride");
        test(TradeClient.Parse(lot, boots, rolls)?.Rolls.SequenceEqual([63d, 62]) == true, "Legionstride listing rolls");
        lot["item"]!["baseType"] = "Runemastered Rough Greaves";
        test(TradeClient.Parse(lot, boots, rolls) == null, "never mix the Runemastered base");

        var text = Read("charm-ru.txt");
        var charm = Item.Parse(text);
        var keys = Comparison.ForTrade(charm);
        var q = Query(charm);
        test(charm is { CraftBase: true, BaseEn: "Silver Charm", Level: 79, Kind: "normal" } &&
            keys.Single().TradeId == "@ilvl" && keys[0].Roll == 79 && charm.Unknown.Count == 0 &&
            q["type"]!.ToString() == "Silver Charm" && q["stats"]![0]!["filters"]!.AsArray().Count == 0, "silver charm RU uses only base and level, no charges or automatic effect");
        test(JsonNode.DeepEquals(q, Query(Item.Parse("Item Class: Charms\nRarity: Normal\nSilver Charm\n--------\nCharm: Item Level: 79\nRequires Level 10"))) &&
            JsonNode.DeepEquals(q, Query(Item.Parse(text.Replace("Уровень предмета:", "Оберег: Уровень предмета:")))), "charm detailed EN/RU parity");
        var all = new[] { "Amethyst", "Antidote", "Dousing", "Golden", "Grounding", "Ruby", "Sapphire",
            "Silver", "Staunching", "Stone", "Thawing", "Topaz" };
        foreach (var prefix in all)
        {
            string basis = prefix + " Charm";
            var it = Item.Parse($"Item Class: Charms\nRarity: Normal\n{basis}\n--------\nItem Level: 79");
            test(it.CraftBase && Query(it)["type"]!.ToString() == basis, "known base " + basis);
        }
        var rows = Enumerable.Range(0, 10).Select(n => Row("Silver Charm", "Normal", 79 + n % 2, [], n)).ToArray();
        var market = new Fake((request, n) => n == 1
            ? Reply(new { id = "charm", result = rows.Select(row => row["id"]!.ToString()), total = 722 })
            : Reply(new { result = rows }));
        var session = new PriceSession();
        Task<Quote> Check(string input) => session.Start(input, token =>
            Valuation.Check(Item.Parse(input), cancel: token, client: new(market), fixedRates: rates));
        var live = await Check(text);
        var recent = await Check(text.Replace("зарядов: 0", "зарядов: 40"));
        test(live.Live && live.Equivalent == "2 ex" && live.Lots.Length == 10 && live.Quick == null && recent.Reused &&
            market.Count == 2 && recent.CanRefresh, "silver charm live pricing and refill cache");
        test(TradeClient.Parse(Row("Silver Charm", "Normal", 78, []), charm, keys) == null &&
            TradeClient.Parse(Row("Golden Charm", "Normal", 79, []), charm, keys) == null &&
            TradeClient.Parse(Row("Silver Charm", "Magic", 79, []), charm, keys) == null, "charm base, rarity and ilvl guards");

        var blue = Item.Parse(text.Replace("Обычный", "Волшебный").Replace("Серебряный оберег", "Серебряный оберег ученика")
            .Replace("Используется автоматически", "Восстанавливает 205 здоровья при использовании\n15% уменьшение количества используемых зарядов\n--------\nИспользуется автоматически"));
        var stats = Comparison.ForTrade(blue);
        var mods = Query(blue)["stats"]![0]!["filters"]!.AsArray();
        test(blue.Affixes.Count == 2 && !blue.OpenAffix && blue.Unknown.Count == 0 &&
            mods.Count == 2 && mods[1]!["id"]!.ToString() == "explicit.stat_388617051" &&
            mods[1]!["value"]!["max"]!.ToString() == "-15" && mods[1]!["value"]!["min"] == null, "reduced charge cost uses negative Trade ceiling");
        JsonObject Cost(int roll) => Row("Silver Charm", "Magic", 80, ["Recover 205 [Life] when Used", $"{roll}% reduced Charges per use"]);
        test(TradeClient.Parse(Cost(18), blue, stats)?.Rolls.SequenceEqual([205d, 18, 80]) == true &&
            TradeClient.Parse(Cost(14), blue, stats) == null, "charge savings positive in UI, reject weaker listing");
        var ruby = Item.Parse("Item Class: Charms\nRarity: Magic\nRuby Charm of Testing\n--------\nQuality: +8%\nLasts 3.2 Seconds\nConsumes 20 of 40 Charges on use\n+35% to Fire Resistance\n--------\nItem Level: 80\n--------\n19% increased Duration\nUsed automatically when conditions are met.");
        test(ruby.OpenAffix && ruby.Affixes[0].TradeId == "explicit.stat_2541588185" &&
            Comparison.ForTrade(ruby).Last() is { TradeId: "@quality", Roll: 8 }, "charm built-in resist excluded, positive quality preserved");
        test(Item.Parse(text + "\nNote: Item Level: 1").Level == 79, "a price note cannot overwrite item level");
        var incomplete = Item.Parse("Item Class: Charms\nRarity: Magic\nSilver Charm of Mystery\n--------\nItem Level: 79\nRare effect");
        test((await Valuation.Check(incomplete, client: new(market), fixedRates: rates)).Value == null && market.Count == 2,
            "avoid pricing unknown magic charm as bare base");

        var relic = Item.Parse("Класс предмета: Реликвии\nРедкость: Волшебный\nУрна\n--------\nУровень предмета: 65\nДарует святой воды в начале испытания: 40");
        var water = Comparison.ForTrade(relic);
        test(relic.BaseEn == "Urn Relic" && water[0].TradeId == "sanctum.stat_2393318075" && relic.OpenAffix &&
            TradeClient.Parse(Row("Urn Relic", "Magic", 67, ["Gain 40 [SacredWater|Sacred Water] at the start of the Trial"]), relic, water)?.Rolls
            .SequenceEqual([40d, 67]) == true, "sanctum stat domain and Russian colon on relics");
        var tabletText = "Класс предмета: Плитки\nРедкость: Волшебный\nПлитка Разлома\n--------\nУровень предмета: 79\nДобавляет Потусторонний Разлом на карту\nОсталось зарядов - 10 (implicit)\n--------\n18% увеличение эффективности редких монстров Разлома на карте\n28% увеличение количества находимого на карте золота";
        var tablet = Item.Parse(tabletText);
        var tabletKeys = Comparison.ForTrade(tablet);
        var uses = Query(tablet)["stats"]![0]!["filters"]!.AsArray().Last()!;
        test(tablet.BaseEn == "Breach Tablet" && tabletKeys.Select(k => k.TradeId).SequenceEqual(["explicit.stat_2895378479",
            "explicit.stat_1276056105", "@ilvl", "pseudo.pseudo_number_of_uses_remaining"]) &&
            uses["value"]!["min"]!.ToString() == "10" && uses["value"]!["max"]!.ToString() == "10", "tablet uses and contextual stats");
        var tabletRow = Row("Breach Tablet", "Magic", 82, ["18% increased [MonsterEffectiveness|Effectiveness] of [Rarity|Rare] [ContainsBreach|Breach] Monsters in Map", "28% increased Gold found in Map"]);
        Listing? Tablet(int count)
        {
            tabletRow["item"]!["implicitMods"] = new JsonArray(new JsonObject { ["description"] = "Adds an Otherworldy Breach to a Map \n" + count + " uses remaining" });
            return TradeClient.Parse(tabletRow, tablet, tabletKeys);
        }
        test(Tablet(10)?.Rolls.SequenceEqual([18d, 28, 82, 10]) == true && Tablet(9) == null && Tablet(11) == null, "tablet use count checked locally");
        test((await Valuation.Check(Item.Parse(tabletText.Replace("Осталось зарядов - 10", "")), client: new(market), fixedRates: rates)).Value == null &&
            market.Count == 2, "tablet without remaining uses is not valued");
        foreach (var basis in new[] { "Arched Greataxe", "Battle Axe", "Chain Flail" })
        {
            var weapon = Item.Parse($"Rarity: Magic\n{basis} of Speed\n--------\nItem Level: 80\n10% increased Attack Speed");
            test(weapon.Weapon && weapon.CraftBase && weapon.Affixes[0].TradeId == "explicit.stat_210067635" &&
                Query(weapon)["type"]!.ToString() == basis, "exact weapon base " + basis);
        }
        string? Id(string category, string key) => Lexicon.Match(key, new Item { Category = category })?[1];
        test(Id("Flask", "#% increased duration") == "explicit.stat_1256719186" && Id("Charm", "#% увеличение длительности") == "explicit.stat_2541588185",
            "duration belongs to flask or charm");
        test(Id("Wand", "#% more spell damage") == "explicit.stat_586295982" && Id("Staff", "#% more spell damage") == "explicit.stat_2886964002" &&
            Id("Focus", "на #% больше урона от чар") == "explicit.stat_3217704906", "three spell damage domains");
        test(Id("Sceptre", "#% increased spirit") == "explicit.stat_3984865854" && Id("Amulet", "#% increased spirit") == "explicit.stat_1416406066",
            "sceptre spirit does not leak to amulets");
        test(Lexicon.Match("map contains an additional essence", new Item { BaseEn = "Overseer Tablet", Category = "TowerAugment" })?[1] ==
            "explicit.stat_2162684861" && Id("TowerAugment", "map contains an additional essence") == "explicit.stat_395808938",
            "Overseer Tablet overrides the general map filter");
    }
}
