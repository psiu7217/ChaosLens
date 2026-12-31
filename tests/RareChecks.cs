using ChaosLens;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class RareChecks
{
    internal static async Task Run(Feed rates, Action<bool, string> test)
    {
        var now = DateTimeOffset.UtcNow;
        JsonObject Row(string basis, string[] mods, int level = 80) => JsonSerializer.SerializeToNode(new
        {
            item = new { league = Common.League, rarity = "Rare", baseType = basis, ilvl = level, explicitMods = mods },
            listing = new { account = new { name = "seller" }, indexed = now, price = new { type = "~b/o", amount = 2, currency = "exalted" } }
        })!.AsObject();

        const string ringText = """
            Класс предмета: Кольца
            Редкость: Редкий
            Тест
            Золотое кольцо
            --------
            Уровень предмета: 81
            --------
            12% повышение редкости найденных предметов (implicit)
            --------
            8% повышение редкости найденных предметов
            Добавляет от 1 до 31 урона от молнии к атакам
            +81 к максимуму маны
            Дарует 14 здоровья за каждого убитого врага
            +27 к интеллекту
            """;
        var ring = Item.Parse(ringText);
        var keys = Comparison.ForTrade(ring);
        var query = Comparison.Query(ring, keys)!;
        test(keys.Length == 4 && keys[0] is { Roll: 20, Combined: true } && keys[1].Roll == 81 &&
            keys[2].Roll == 27 && keys[3].Roll == 16, "sum rarity on card, keep mana and intelligence separate");
        double Min(JsonObject q, string id) => Feed.Read(q["stats"]![0]!["filters"]!.AsArray()
            .Single(s => s!["id"]!.ToString() == id)!["value"]!["min"]);
        test(query["type"]!.ToString() == "Gold Ring" && Min(query, keys[0].TradeId) == 8 &&
            Min(query, "explicit.stat_1050105434") == 72 && Min(query, "pseudo.pseudo_total_intelligence") == 23 &&
            Min(query, keys[3].TradeId) == 15 && Min(Comparison.Query(ring, keys, true)!, keys[0].TradeId) == 8,
            "query only explicit rarity in both links");
        var implicitOnly = Item.Parse(ringText.Replace("8% повышение редкости найденных предметов", ""));
        test(!Comparison.ForTrade(implicitOnly).Any(k => k.Key == Comparison.Rarity), "implicit rarity is not an explicit filter");
        var gold = Row("Gold Ring", ["17% increased [ItemRarity|Rarity of Items] found", "+150 to maximum Mana",
            "+28 to [Intelligence]", "Adds 2 to 55 [Lightning] damage to [Attack|Attacks]"]);
        gold["item"]!["implicitMods"] = new JsonArray("10% increased Rarity of Items found");
        var best = TradeClient.Parse(gold, ring, keys)!;
        test(best.Rolls.SequenceEqual([27d, 150, 28, 28.5]), "both sides use combined rarity");
        var next = best with { Seller = "second", Amount = 3, Rolls = [24,106,30,20.5] };
        Listing[] others = new double[] { 5,5,6,6,7,10,10,20 }.Select((price,i) =>
            best with { Seller = i.ToString(), Amount = price, Rolls = [20,85,27,16] }).ToArray();
        Quote CheckRing(Listing second) => LiveMarket.Estimate(ring, keys, [best, second, ..others], 820, rates, now);
        var price = CheckRing(next);
        test(price.Equivalent == "2 ex" && price.Quick == null && price.Value == price.Prices.Min() &&
            price.Estimate!.Confidence!.Score < Confidence.High, "two recent stronger listings bound ring price");
        test(CheckRing(next with { Seller = best.Seller }).Value > price.Value &&
            CheckRing(next with { Indexed = now.AddDays(-2) }).Value > price.Value &&
            CheckRing(next with { Rolls = [24,106,22,20.5] }).Value > price.Value &&
            CheckRing(next with { Base = "Iron Ring" }).Value > price.Value, "a single, stale or weaker rival cannot set the price");

        const string lazuli = """
            Класс предмета: Кольца
            Редкость: Редкий
            Тест
            Кольцо с лазуритом
            --------
            Уровень предмета: 81
            --------
            +23 к максимуму маны (implicit)
            --------
            Добавляет от 24 до 34 урона от холода к атакам
            37% увеличение урона хаосом
            +37% к сопротивлению огню
            +22 к силе
            18% повышение скорости регенерации маны
            15% увеличение радиуса обзора
            """;
        var attackRing = Item.Parse(lazuli);
        var attackStats = Comparison.ForTrade(attackRing);
        var filterRing = Comparison.Query(attackRing, attackStats)!;
        test(attackStats.Length == 4 && Min(filterRing, "explicit.stat_736967255") == 35 &&
            Min(filterRing, "explicit.stat_4067062424") == 27 && Min(filterRing, "pseudo.pseudo_total_elemental_resistance") == 35 &&
            Min(filterRing, "pseudo.pseudo_total_strength") == 19, "flat cold, chaos damage, resistance and strength all required");
        test(Comparison.OpenDamageRing(attackRing) && !Comparison.OpenDamageRing(Item.Parse(lazuli + "\n+90 к максимуму здоровья")) &&
            !Comparison.OpenDamageRing(Item.Parse(lazuli.Replace("18%", "40%"))) &&
            !Comparison.OpenDamageRing(Item.Parse(lazuli + "\nОсквернено")), "hybrid mana/light suffix requires a known affix combination");
        var cold = Row("Iron Ring", ["Adds 22 to 36 [Cold] damage to [Attack|Attacks]", "35% increased [Chaos] Damage",
            "+21 to [Strength]", "+39% to [Resistances|Cold Resistance]"], 81);
        var actual = TradeClient.Parse(cold, attackRing, attackStats)!;
        test(actual.Rolls.SequenceEqual([35d,29,39,21]), "read chaos damage independently from resistance in Trade results");
        var range = new double[] { 5,8,10,10,23,23,23,46,46,46 }.Select((price,i) =>
            actual with { Seller = i.ToString(), Amount = price }).ToArray();
        var matchRing = LiveMarket.Estimate(attackRing, attackStats, range, 283, rates, now);
        test(matchRing.Equivalent == "10 ex" && matchRing.Quick == null && matchRing.Reason.Contains("префикс") &&
            matchRing.Prices.Length == 10, "three coherent lower listings before a price cliff");
        test((await Valuation.Check(attackRing, true)).Value == null, "avoid snapshot ignoring percent damage");
        var noBonus = Item.Parse(lazuli.Replace("37% увеличение урона хаосом", "37% к сопротивлению хаосу"));
        test(!Comparison.DamageRing(noBonus) && Comparison.ForTrade(noBonus).Any(k => k.Key == Comparison.Chaos),
            "chaos resistance cannot trigger the damage rule");

        const string shieldText = """
            Класс предмета: Ростовые щиты
            Редкость: Редкий
            Тест
            Ростовой щит из чёрной стали
            --------
            Шанс блока: 26%
            Броня: 850
            --------
            Уровень предмета: 80
            Дарует умение: Поднять щит
            --------
            +229 к броне
            102% повышение брони
            +184 к максимуму здоровья
            +27 к силе
            """;
        var shield = Item.Parse(shieldText);
        var def = Comparison.ForTrade(shield);
        var shieldQuery = Comparison.Query(shield, def)!;
        test(shield.Unknown.Count == 0 && def.Select(k => k.Roll).SequenceEqual([184d,1020,26,27,2]) &&
            Min(shieldQuery, Comparison.EmptyMods) == 2 && Min(shieldQuery, "explicit.stat_3299347043") == 178 &&
            Min(shieldQuery, "explicit.stat_4080418644") == 23, "craftable armour and raw life without double counting strength");
        test(Comparison.AtQuality(850, 20) == 850 && Comparison.AtQuality(850, 24) == 850 &&
            Comparison.ForSnapshot(shield).Any(s => s.Roll == 850), "quality is applied once and only on Trade");
        foreach (string extra in new[] { "+8% к сопротивлению холоду", "Осквернено", "Дарует умение: Неизвестно", "+3 к силе" })
            test(!Comparison.OpenShield(Item.Parse(shieldText + "\n" + extra)), "never assume spare mods with " + extra);
        var identical = Row(shield.BaseEn, ["+229 to Armour","102% increased Armour","+184 to maximum Life","+27 to Strength"]);
        test(TradeClient.Parse(identical, shield, def) == null, "avoid self-listing across languages");
        identical["item"]!["explicitMods"]![0] = "+225 to Armour";
        identical["item"]!["extended"] = new JsonObject { ["ar"] = 1012, ["block"] = 26 };
        var match = TradeClient.Parse(identical, shield, def)!;
        test(match.Rolls.SequenceEqual([184d,1012,26,27,2]), "near shield keeps actual indexed armour");
        var offers = new double[] { .22,.26,2,4,14,16,16 }.Select((p,i) =>
            match with { Seller = i.ToString(), Currency = "chaos", Amount = p });
        var craft = LiveMarket.Estimate(shield, def, offers, 13, rates, now);
        test(craft.Value == 4 && craft.Quick == null && craft.Estimate!.Confidence!.Score < 50,
            "wide craft prices use a listed median with no discount");
        test((await Valuation.Check(shield, true)).Value == null && (await Valuation.Check(ring, true)).Value == null,
            "do not substitute an unrelated snapshot on a specialised comparison");

        var bow = Item.Parse("Rarity: Rare\nTest\nChieftain Bow\n--------\nPhysical Damage: 46-94\nElemental Damage: 4-6, 3-56\nAttacks per Second: 1.15\nItem Level: 82");
        var mace = Item.Parse("Редкость: Редкий\nТест\nОгромный молот\n--------\nФизический урон: 104-156\nУрон от молнии: 7-139\nАтак в секунду: 1.00\nУровень предмета: 80");
        foreach (var target in new[] { bow, mace })
        {
            var damage = Comparison.ForTrade(target);
            var search = Comparison.Query(target, damage)!;
            var filter = search["filters"]!["equipment_filters"]!["filters"]!;
            test(Comparison.ByDamage(damage) && search["type"]!.ToString() == target.BaseEn &&
                search["filters"]!["type_filters"]!["filters"]!["ilvl"]!["min"]!.ToString() == target.Level.ToString() &&
                filter["dps"]!["max"] != null && filter["pdps"]!["min"] != null, "damage alone uses base, level, physical and bounded total");
            test(Math.Abs(damage[0].Roll - (target == bow ? 136.275 : 229)) < .001, "quality on physical damage only");
            var weapon = Row(target.BaseEn, [], target.Level);
            weapon["item"]!["extended"] = new JsonObject { ["pdps"] = damage[1].Roll, ["dps"] = damage[0].Roll };
            var close = TradeClient.Parse(weapon, target, damage)!;
            var comparison = LiveMarket.Estimate(target, damage, Enumerable.Range(1,8).Select(i =>
                close with { Seller = i.ToString(), Amount = 1 }), 1500, rates, now);
            test(comparison.Equivalent == "1 ex" && comparison.Quick == null && comparison.Estimate!.Confidence!.Score < Confidence.High,
                "damage-only reference cannot suggest a discount");
            weapon["item"]!["explicitMods"] = new JsonArray("+3 to Level of all Projectile Skills");
            test(TradeClient.Parse(weapon, target, damage)?.Advantage.Length > 0, "skill upgrades kept outside damage-only sample");
            weapon["item"]!["ilvl"] = target.Level - 1;
            test(TradeClient.Parse(weapon, target, damage) == null, "wrong weapon level");
            weapon["item"]!["ilvl"] = target.Level;
            weapon["item"]!["extended"]!["dps"] = 999;
            test(TradeClient.Parse(weapon, target, damage) == null, "weapon above upper bound");
            target.Level = 0;
            test(!Comparison.ByDamage(Comparison.ForTrade(target)), "missing level cannot unlock broad weapon query");
        }

        string Example(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name + "-ru.txt"));
        var hood = Item.Parse(Example("hood"));
        var helmet = Comparison.ForTrade(hood);
        var baseQuery = Comparison.Query(hood, helmet)!;
        var fullQuery = Comparison.Query(hood, helmet, strict: true)!;
        test(hood.BaseEn == "Covert Hood" && helmet.Count(k => k.Secondary) == 2 && !hood.OpenAffix &&
            baseQuery["stats"]![0]!["filters"]!.AsArray().Count == 1 && Min(baseQuery, "explicit.stat_53045048") == 192 &&
            Feed.Read(baseQuery["filters"]!["type_filters"]!["filters"]!["ilvl"]!["min"]) == 81,
            "magic hood compares the defence prefix without requiring perfect accuracy");
        test(Comparison.HasStrictSearch(hood) && Min(fullQuery, "explicit.stat_53045048") == 177 &&
            Min(fullQuery, "explicit.stat_803737631") == 41 && Min(fullQuery, "explicit.stat_1263695895") == 15,
            "manual comparison requires the matching hybrid suffix tier");
        Listing? HoodLot(int evasion, int level = 81, string suffix = "+31 to Dexterity")
        {
            var lot = Row("Covert Hood", [$"+{evasion} to [Evasion] Rating", suffix], level);
            lot["item"]!["rarity"] = "Magic";
            return TradeClient.Parse(lot, hood, helmet);
        }
        var basic = HoodLot(192)!;
        test(basic.Rolls.SequenceEqual(new double[] { 192, 0, 0, 81 }) && HoodLot(191) == null && HoodLot(200, 80) == null,
            "nearby defence, suffix optional and level mandatory");
        var highSkill = HoodLot(199, 81, "+2 to Level of all [Minion|Minion] Skills")!;
        var hoodPrice = LiveMarket.Estimate(hood, helmet, new[] { 1, 1, 1, 2, 4, 4, 4, 5 }
            .Select((amount, i) => basic with { Seller = i.ToString(), Amount = amount })
            .Append(highSkill with { Seller = "upgrade", Amount = 9 })
            .Append(basic with { Seller = "old", Amount = 20, Indexed = now.AddDays(-8) }), 72, rates, now);
        test(highSkill.Advantage != "" && hoodPrice.Equivalent == "3 ex" && hoodPrice.Quick == null &&
            hoodPrice.Estimate!.Sample.Count == 8, "magic hood median excludes upgraded and stale asks");
        test(!Crafting.DefenceWithLight(Item.Parse(Example("hood") + "\nОсквернено")), "special helmets keep their original filters");

        string blade = Example("sword");
        var sword = Item.Parse(blade);
        var mixed = Comparison.ForTrade(sword);
        var mixedQuery = Comparison.Query(sword, mixed)!;
        var equipment = mixedQuery["filters"]!["equipment_filters"]!["filters"]!;
        test(sword.Total == 391.25 && mixed[0].Roll == 423.375 && mixed[1].Roll == 192.75 &&
            mixed[0].Label.Contains("20%") && mixed[2].Roll == 117 && mixed[3].Roll == 67.5,
            "mixed sword actual and attainable DPS, local damage per hit");
        test(mixedQuery["type"]!.ToString() == "Ancestral Sword" &&
            Feed.Read(mixedQuery["filters"]!["type_filters"]!["filters"]!["ilvl"]!["min"]) == 80 &&
            Min(mixedQuery, "explicit.stat_1037193709") == 100 && Min(mixedQuery, "explicit.stat_3336890334") == 50 &&
            Min(mixedQuery, Comparison.EmptyMods) == 2 && Feed.Read(equipment["dps"]!["min"]) == 381 &&
            Feed.Read(equipment["dps"]!["max"]) == 466 && Feed.Read(equipment["pdps"]!["min"]) == 163 &&
            Feed.Read(equipment["pdps"]!["max"]) == 232, "weapon keeps level alongside five bounded damage and craft filters");
        object Mod(string description, string name) => new { description, mods = new[] { new { name } } };
        Listing? SwordLot(string element = "Cold", double physical = 177.5, bool extraSuffix = false)
        {
            var lot = Row(sword.BaseEn, [], 81);
            var mods = new List<object> { Mod("40% increased [Physical] Damage", "Mercenary's"),
                Mod("+79 to [Accuracy|Accuracy] Rating", "Mercenary's"), Mod($"Adds 97 to 116 [{element}] Damage", "First"),
                Mod("Adds 8 to 139 [Lightning|Lightning] Damage", "Second"), Mod("+20 to Strength", "Suffix") };
            if (extraSuffix) mods.Add(Mod("+10 to Dexterity", "Another"));
            lot["item"]!["explicitMods"] = JsonSerializer.SerializeToNode(mods);
            lot["item"]!["extended"] = new JsonObject { ["dps"] = 402.5, ["pdps"] = physical };
            return TradeClient.Parse(lot, sword, mixed);
        }
        var closeBlade = SwordLot()!;
        test(closeBlade.Rolls.SequenceEqual(new double[] { 402.5, 177.5, 106.5, 73.5, 2, 81 }) &&
            SwordLot("Fire") == null && SwordLot(physical: 233) == null && SwordLot(extraSuffix: true) == null,
            "local weapon checks reject wrong element, physical upgrade and extra occupied slot");
        var bladePrice = LiveMarket.Estimate(sword, mixed, new[] {
            closeBlade with { Seller = "one", Amount = 1 }, closeBlade with { Seller = "two", Amount = 9 },
            closeBlade with { Seller = "three", Amount = 1, Currency = "divine" },
            closeBlade with { Seller = "skill", Amount = 1, Currency = "chaos", Advantage = "+4" }
        }, 7, rates, now);
        test(bladePrice.Equivalent == "7.4 ex" && bladePrice.Quick == null && bladePrice.Estimate!.Confidence!.Score < 50,
            "three disparate asks give a weak reference and no fast sale");
        foreach (var uncertain in new[] { blade.Replace("+99", "+180"), blade + "\n+12 to Dexterity", blade + "\nUnknown mod" })
            test(!Comparison.ForTrade(Item.Parse(uncertain)).Any(k => k.TradeId == Comparison.EmptyMods),
                "do not infer free weapon slots from ambiguous modifiers");
        test(!Comparison.ForTrade(Item.Parse(blade.Replace("от 7 до 128", "от 1 до 8"))).Any(k => k.TradeId.StartsWith("explicit.")),
            "a weak secondary element does not over-constrain weapons");
    }
}
