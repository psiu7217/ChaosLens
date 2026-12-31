namespace ChaosLens;

public record KeyStat(string Key, string Label, double Roll, double Rank, string TradeId, bool Exact = false)
{
    public bool Secondary { get; init; }
    internal bool Fractured => TradeId.StartsWith("fractured.");
    internal int Tier { get; init; }
    public bool PresenceOnly { get; init; }
    public string? Hint { get; init; }
    internal double? SearchFloor { get; init; }
    internal double? StrictFloor { get; init; }
    internal double? SearchCeiling { get; init; }
    internal bool Combined { get; init; }
    public double Min => Exact ? Roll : Roll < 15 ? Math.Floor(Roll * 9) / 10 : Math.Floor(Roll * .85);
    public string Summary => PresenceOnly ? Label : Label.TrimEnd('%', ' ') + "  " + Num(Roll) + (Label.EndsWith('%') ? "%" : "");
}

public static partial class Comparison
{
    public const string Life = "# to maximum life", Speed = "#% increased movement speed", Chaos = "#% to chaos resistance",
        Attack = "#% increased attack speed", Spirit = "# to spirit", Rarity = "#% increased rarity of items found";
    public static KeyStat[] ForTrade(Item item)
    {
        var stats = Select(item, live: true);
        if (item.Kind == "rare" && item.Fractured && !item.IsWaystone) stats = WithFractures(item, stats);
        if (BuildValue.Equipment(item) && stats.Length <= 1 && item.Level > 0 && Lexicon.Item(item.BaseEn)[1] == item.Category)
            stats = [..stats, new("ilvl", "Ур. предмета", item.Level, 100, "@ilvl", true)];
        return BuildValue.Describe(item, stats);
    }
    internal static bool BaseOnly(Item item, KeyStat[] keys) => BuildValue.Equipment(item) &&
        keys is [{ TradeId: "@ilvl" }];
    public static KeyStat[] ForSnapshot(Item item) => Select(item, live: false);

    static KeyStat[] Select(Item it, bool live)
    {
        if (it.IsWaystone) return Waystones.Keys(it);
        if (it.CraftBase) return Crafting.Keys(it);
        var result = new List<KeyStat>();
        void Add(string key, string label, double weight, string? trade = null, bool exact = false, double? raw = null)
        {
            double val = raw ?? it.V(key);
            if (val <= 0 || weight <= 0) return;
            result.Add(new(key, label, val, weight + (it.Top.Contains(key) ? 8 : 0), trade ?? it.Ids.GetValueOrDefault(key, ""), exact));
        }
        foreach (var (k, v) in it.Values)
        {
            if (live && it.Kind == "rare" && it.Category == "Ring" && DamageLabel(k) is { Length: > 0 } label &&
                it.Explicit.TryGetValue(k, out double bonus) && bonus >= 25)
                Add(k, label, 45 + bonus * .9, raw: bonus);
            if (BuildValue.Anchor(k))
            {
                // The exact weapon base already includes its implicit arrow.
                // Do not demand a second explicit arrow or a level from a rune.
                double roll = live && BuildValue.Equipment(it) ? it.Explicit.GetValueOrDefault(k) : v;
                Add(k, BuildValue.Projectile(k) ? "Доп. снаряды" : SkillName(k), 160 + roll, null, true, roll);
            }
            else if (!live && (k.Contains("additional arrow") || k.Contains("additional projectile")))
                Add(k, "Доп. снаряды", 160, null, true);
            if (k.StartsWith("adds # to #") && k.EndsWith("to attacks"))
                Add(k, k.Contains("physical") ? "Физ. к атакам" : k.Contains("cold") ? "Холод к атакам" : k.Contains("fire") ? "Огонь к атакам" :
                    k.Contains("chaos") ? "Хаос к атакам" : "Молния к атакам",
                    34 + Math.Min(44, v * (k.Contains("physical") ? 2 : 1)));
        }
        if (it.Weapon && it.Total > 0)
        {
            bool phys = it.Physical >= it.Total * .75;
            Add(phys ? "dps_physical" : "dps_total", phys ? "Физ. DPS" : "Урон в сек.", 155, phys ? "@pdps" : "@dps", false, phys ? it.Physical : it.Total);
            if (it.Crit >= 7) Add("crit_chance", "Крит. %", 63, "@crit");
            if (it.Aps > 0 && it.V(Attack) > 0) Add("aps", "Атак/сек.", 58, "@aps", false, it.Aps);
        }
        else Add(Attack, "Скорость атаки %", 64 + it.V(Attack) * 1.6);
        Add(Speed, "Скорость %", it.Category == "Boots" ? 150 : 80, null, true);
        Add(Spirit, "Дух", 90 + it.V(Spirit) * .5, it.Category == "Sceptre" ? "@spirit" : null);
        Add(Life, "Здоровье", 32 + Math.Min(67, it.V(Life) * .45), "pseudo.pseudo_total_life");
        Add("ele", "Стихии ∑ %", 32 + Math.Min(70, it.PermanentEle * .76), "pseudo.pseudo_total_elemental_resistance", false, it.PermanentEle);
        Add(Chaos, "Хаос %", 38 + it.V(Chaos) * 1.7, "pseudo.pseudo_total_chaos_resistance");
        Add(Rarity, "Редкость %", 46 + it.V(Rarity) * 1.7);
        Add(ElementalArmour, "Броня к стихиям %", 76);
        if (it.Kind == "rare" && it.ArmourPiece && it.Explicit.TryGetValue(LifeRegen, out double regen) &&
            (regen >= 25 || it.Layout.Tier(LifeRegen) is 1 or 2))
            Add(LifeRegen, "Реген. жизни/с", 48 + Math.Min(18, regen * .4), raw: regen);
        Add(CastSpeed, "Скорость чар %", 70);
        Add("#% more spell damage", "Больше урона чар %", 80);
        Add(Decay, "Разложение %", 71 + it.V(Decay) * .3);
        Add(OnKill, "Мана за убийство", 36 + Math.Min(it.V(OnKill) * .3, 18));
        foreach (var k in it.Values.Keys.Where(ExtraElement))
            Add(k, k.Contains("fire") ? "Доп. огонь %" : k.Contains("cold") ? "Доп. холод %" :
                k.Contains("lightning") ? "Доп. молния %" : "Доп. урон %", 62 + it.V(k) * .45);
        Add(SpellDamage, "Урон чар %", 50 + it.V(SpellDamage) * .32);
        Add(SpellCrit, "Крит. чар %", 57);
        Add("#% to critical damage bonus", "Крит. урон %", 69);
        Add("#% increased critical damage bonus", "Крит. урон %", 67);
        Add("#% increased maximum life", "Здоровье %", 87);
        Add("#% increased maximum energy shield", "Энерг. щит %", 73);
        Add("#% increased elemental damage with attacks", "Стихии атак %", 56);
        if (live && BuildValue.Equipment(it))
        {
            if (it.Category == "Amulet")
            {
                Add(MaxMana, "Макс. мана %", 88);
                Add(FlatShield, "Энерг. щит", 35 + it.V(FlatShield) * .45);
                Add(EvasionPercent, "Уклонение %", 53 + it.V(EvasionPercent) * .3);
                Add("#% increased armour", "Броня %", 50 + it.V("#% increased armour") * .3);
                Add(Accuracy, "Меткость", 34 + Math.Min(50, it.V(Accuracy) * .13));
                Add(GlobalCrit, "Шанс крита %", 22 + it.V(GlobalCrit));
            }
            if (it.Category is "Ring" or "Amulet" or "Belt")
            {
                Add(SpellCost, "Эфф. маны чар %", 90);
                Add(Surge, "Колд. выброс %", 88);
                if (CasterAccessory(it)) Add(ManaRegen, "Реген. маны %", 72);
            }
            Add(SpellBonus, "Крит. урон чар %", 61);
            Add("#% increased bonuses gained from equipped quiver", "Бонус колчана %", 78);
            Add("#% increased effect of socketed augment items", "Эффект рун %", 81);
            Add("minions deal #% increased damage", "Урон присп. %", 74);
            Add("#% increased attack damage", "Урон атак %", 53);
            Add("#% increased elemental damage", "Урон стихий %", 59);
            Add("#% increased skill speed", "Скор. умений %", 75);
            Add("# to maximum rage", "Ярость", 49);
        }
        if ((it.Caster || live && ManaRing(it)) && it.Explicit.TryGetValue(Mana, out var rawMana))
            Add(Mana, "Мана", 45 + rawMana * .28, it.Ids[Mana], false, rawMana);
        else Add(Mana, "Мана", 22 + it.V(Mana) * .28, "pseudo.pseudo_total_mana");
        foreach (string a in new[] { "strength", "dexterity", "intelligence", "all attributes" })
        {
            string key = "# to " + a;
            Add(key, a switch { "strength" => "Сила", "dexterity" => "Ловкость", "intelligence" => "Интеллект", _ => "Все атрибуты" },
                17 + it.V(key) * (a == "all attributes" ? 3 : 1.55), "pseudo.pseudo_total_" + a.Replace(' ', '_'));
        }
        double size = it.Category == "Body Armour" ? 2 : 1;
        Add("ar_norm", "Броня", Math.Min(95, 18 + it.Armour / size * .075), "@ar", false, it.Armour);
        Add("es_norm", "Энерг. щит", Math.Min(122, 35 + it.Shield / size * .32), "@es", false, it.Shield);
        Add("ev_norm", "Уклонение", Math.Min(101, 18 + it.Evasion / size * .065), "@ev", false, it.Evasion);
        Add("block_norm", "Блок %", 64, "@block");
        if (it.V("extra_sockets") > 0) Add("extra_sockets", "Гнёзда", 104, "@rune_sockets", true, it.Sockets);
        foreach (var (k, label) in it.Labels)
        {
            if (result.Any(s => s.Key == k) || k.Contains("resistance") || k.Contains("physical damage") && it.Weapon || k == Attack) continue;
            if (it.Ids.ContainsKey(k) && (it.Category == "Jewel" || k.Contains("minion") || k.Contains("extra ")))
                Add(k, Regex.Replace(label, @"[+\d.,%]+", "").Trim() is { Length: > 22 } t ? t[..21] + "…" : label, 45 + Math.Min(it.V(k) * .25, 18));
        }
        if (it.Kind == "unique") return UniqueRolls(it, result);
        var sorted = result.DistinctBy(k => k.Key)
            .Select(k => live && BuildValue.Equipment(it) ? BuildValue.Prioritise(it, k) : k)
            .OrderByDescending(s => s.Rank).ToArray();
        if (live)
        {
            // A fifth, genuinely useful roll can identify a different market altogether.
            // Smaller defence numbers are already part of the equipment filter.
            var usable = sorted.Where(s => s.TradeId != "" && s.Roll > 0)
                .Where(s => !it.Weapon || s.Key is not ("# to strength" or "# to dexterity" or "# to intelligence") || s.Roll >= 35)
                .Select(s => LiveStat(it, s)).Where(s => s.Roll > 0).ToArray();
            if (BaseMatters(it)) return CasterRolls(usable);
            if (RareAmulet(it) && (ManaPair(it) || !CasterAccessory(it))) return AmuletRolls(it, usable);
            if (CasterAccessory(it)) return AccessoryRolls(it, usable);
            if (OpenShield(it)) return ShieldRolls(it, usable);
            if (CanCompareDamage(it) && usable.Any(k => k.Key.StartsWith("dps_")))
            {
                var damage = DamageRolls(it);
                if (usable.Length == 1) return damage;
                if (damage.Count(k => k.TradeId.StartsWith("explicit.")) == 2)
                    return MixedWeapon(usable, damage);
            }
            var main = usable.Take(3).ToList();
            foreach (var s in usable.Skip(3))
            {
                if (main.Count >= 5) break;
                bool attribute = s.Key is "# to strength" or "# to dexterity" or "# to intelligence";
                if (s.Rank >= (main.Count == 3 ? 54 : 67) || attribute && s.Roll >= 20 ||
                    ManaRing(it) && main.Count == 3 && s.Rank >= 48)
                    main.Add(s);
            }
            return main.ToArray();
        }
        return sorted.Take(sorted.Length >= 4 && sorted[3].Rank >= 54 ? 4 : 3).ToArray();
    }
    // The trade site's pseudo filters include attribute bonuses.
    public static double TradeValue(Item it, KeyStat stat)
    {
        if (stat.Fractured) return it.Fractures.GetValueOrDefault(stat.Key);
        if (stat.TradeId.StartsWith("implicit.")) return it.Implicit.GetValueOrDefault(stat.Key);
        if (RareAmulet(it) && stat.TradeId.StartsWith("explicit.") && !stat.Combined)
            return it.Explicit.GetValueOrDefault(stat.Key);
        if (stat.TradeId.StartsWith("explicit.") && !stat.Combined && it.Explicit.TryGetValue(stat.Key, out var roll)) return roll;
        double all = it.V("# to all attributes");
        return stat.Key switch
        {
            Life => it.V(Life) + 2 * (it.V("# to strength") + all),
            "# to maximum mana" => it.V("# to maximum mana") + 2 * (it.V("# to intelligence") + all),
            "# to strength" or "# to dexterity" or "# to intelligence" => it.V(stat.Key) + all,
            "ele" => it.PermanentEle,
            _ => stat.TradeId.StartsWith('@') ? stat.Roll : it.V(stat.Key)
        };
    }
    static string SkillName(string k) => k switch
    {
        "# to level of all melee skills" => "Ур. ближнего боя",
        "# to level of all attack skills" => "Ур. атак",
        "# to level of all spell skills" => "Ур. чар",
        "# to level of all minion skills" => "Ур. приспешников",
        "# to level of all projectile skills" => "Ур. снарядов",
        _ => "Ур. умений"
    };
    public static double Minimum(KeyStat s, bool relaxed = false) =>
        s.SearchFloor ?? (s.Exact ? s.Roll : PerSocket(s.Key) ? Math.Max(1, Math.Floor(s.Roll * (relaxed ? .8 : .92))) :
        relaxed ? (s.Key.StartsWith("dps_") ? Math.Ceiling(s.Roll * .91) : s.Min) : s.Key switch
        {
            "dps_total" or "dps_physical" => Math.Ceiling(s.Roll * .96),
            "aps" or "crit_chance" => Math.Floor(s.Roll * 94) / 100,
            "# to strength" or "# to dexterity" or "# to intelligence" => Math.Ceiling(s.Roll * .85),
            _ => Math.Ceiling(s.Roll * .92)
        });
    internal static bool RequiresBase(Item item, KeyStat[] keys, bool relaxed = false) =>
        !OtherManaBases(item, keys, relaxed) && (item.CraftBase || item.Kind == "unique" ||
        item.IsWaystone || item.Category == "Jewel" || item.PremiumBase || BaseMatters(item) || CasterAccessory(item) || ByDamage(keys) ||
        keys.Any(k => k.TradeId == "@ilvl") || item.Weapon && item.Values.Keys.Any(BuildValue.Anchor));

    public static JsonObject? Query(Item it, KeyStat[] keys, bool strict = false, bool relaxed = false)
    {
        if (it.IsWaystone) return Waystones.Query(it, keys);
        string cat = it.Category switch
        {
            "Boots" => "armour.boots",
            "Helmet" => "armour.helmet",
            "Body Armour" => "armour.chest",
            "Gloves" => "armour.gloves",
            "Belt" => "accessory.belt",
            "Ring" => "accessory.ring",
            "Amulet" => "accessory.amulet",
            "Quiver" => "armour.quiver",
            "One Hand Sword" => "weapon.onesword",
            "Two Hand Sword" => "weapon.twosword",
            "One Hand Mace" => "weapon.onemace",
            "Two Hand Mace" => "weapon.twomace",
            "Focus" => "armour.focus",
            "Targe" => "armour.targe",
            "Buckler" => "armour.buckler",
            "CrestShield" => "armour.crestshield",
            "Shield" => "armour.towershield",
            "Jewel" => "jewel",
            "TrapTool" => "weapon.trap",
            "Wand" or "Sceptre" or "Bow" or "Crossbow" or "Spear" or "Warstaff" or "Staff" or "Dagger" or "Talisman" => "weapon." + Clean(it.Category),
            _ => ""
        };
        bool unique = it.Kind == "unique";
        if (it.Unid || (it.Kind != "rare" && !unique && !it.CraftBase)) return null;
        if (Variant(it) && (keys.Count(s => PerSocket(s.Key)) < (it.English == "Morior Invictus" ? 3 : 1) ||
            it.Explicit.Keys.Where(PerSocket).Any(k => !keys.Any(s => s.Key == k)))) return null;
        var q = new JsonObject { ["status"] = new JsonObject { ["option"] = "securable" } };
        if (unique && !Regex.IsMatch(it.English, @"[а-яА-Я]")) q["name"] = it.English;
        if (unique && !q.ContainsKey("name")) return null;
        if ((strict || cat == "" || RequiresBase(it, keys, relaxed)) &&
            !Regex.IsMatch(it.BaseEn, @"[а-яА-Я]")) q["type"] = it.BaseEn;
        if (it.CraftBase && !q.ContainsKey("type")) return null;
        if (!q.ContainsKey("type") && !q.ContainsKey("name") && (cat == "" || unique)) return null;
        var equipment = new Dictionary<string, object>();
        var stats = new List<object>();
        var types = new Dictionary<string, object> { { "rarity", new { option = it.Kind } } };
        if (it.OpenAffix) stats.Add(new { id = "pseudo.pseudo_number_of_empty_affix_mods", value = new { min = 1 }, disabled = false });
        // Item level is a type filter. Keep it even with five damage/craft constraints.
        bool byDamage = ByDamage(keys);
        int level = byDamage ? it.Level : LevelFloor(it, strict);
        if (level > 0) types["ilvl"] = new { min = level };
        var required = keys.Where(s => s.TradeId != "" && (!byDamage || s.TradeId != "@ilvl") &&
            (!s.Secondary || strict)).Take(5).ToArray();
        // Anonymous Trade rejects the sixth stat. The exact caster base and item
        // level still constrain the built-in skill when all five rolls are used.
        if (it.Granted is { } granted && BaseMatters(it) && required.Count(s => !s.TradeId.StartsWith('@')) < 5)
            stats.Add(new { id = granted.TradeId, value = new { min = granted.Roll }, disabled = false });
        foreach (var s in required)
        {
            double min = strict && s.StrictFloor.HasValue ? s.StrictFloor.Value : Minimum(s, relaxed);
            if (strict && !s.Exact && !s.Combined) min = Math.Max(min, Math.Floor(s.Roll * .96));
            object range = new { min };
            // Trade stores charge savings as negative consumption.
            if (s.Key == Crafting.ReducedCost) range = new { max = -min };
            else if (s.SearchCeiling is double max) range = new { min, max };
            else if (s.Key.StartsWith("dps_") && !ByDamage(keys)) range = new { min, max = Math.Ceiling(s.Roll * (relaxed ? 1.15 : 1.10)) };
            if (s.TradeId is "@ilvl" or "@quality") types[s.TradeId[1..]] = range;
            else if (s.TradeId.StartsWith('@')) equipment[s.TradeId[1..]] = range;
            else stats.Add(new { id = s.TradeId, value = range, disabled = false });
        }
        if (!unique && !it.CraftBase && cat.StartsWith("armour."))
        {
            foreach (var (id, roll) in new[] { ("ar", it.Armour), ("ev", it.Evasion), ("es", it.Shield) })
                if (roll > 0) equipment.TryAdd(id, new { min = Math.Ceiling(roll * (relaxed ? .65 : .8)) });
        }
        var misc = new Dictionary<string, object> { { "corrupted", new { option = it.Corrupt ? "true" : "false" } }, { "identified", new { option = "true" } } };
        if (it.CraftBase || it.Kind == "rare" && it.Fractured && !required.Any(k => k.Fractured))
            misc["fractured_item"] = new { option = it.Fractured ? "true" : "false" };
        if (!unique && cat != "" && !q.ContainsKey("type")) types["category"] = new { option = cat };
        q["stats"] = JsonSerializer.SerializeToNode(new[] { new { type = "and", filters = stats } });
        q["filters"] = JsonSerializer.SerializeToNode(new
        {
            type_filters = new { filters = types },
            equipment_filters = new { filters = equipment },
            trade_filters = new { filters = new { collapse = new { option = "true" } } },
            misc_filters = new { filters = misc }
        });
        return q;
    }
    // Buttons on offline cards must reproduce the same trade filters as F3.
    // Features of the historical model can have different units (e.g. raw life).
    internal static void AttachTradeLinks(Quote quote, Item item, KeyStat[] liveKeys)
    {
        quote.Trade = Query(item, liveKeys) is { } main ? Link(main) : "";
        quote.Strict = HasStrictSearch(item) && Query(item, liveKeys, strict: true) is { } strict
            ? Link(strict) : "";
        if (quote.Strict == quote.Trade) quote.Strict = "";
    }

    internal static bool HasStrictSearch(Item item) => item.Kind == "rare" && !item.IsWaystone ||
        Variant(item) || Crafting.DefenceWithLight(item);

    public static string Link(JsonObject q)
    {
        using var buffer = new MemoryStream();
        using (var gzip = new GZipStream(buffer, CompressionLevel.SmallestSize, true)) gzip.Write(Encoding.UTF8.GetBytes(q.ToJsonString()));
        return "https://www.pathofexile.com/trade2/search/poe2/" + Uri.EscapeDataString(League) + "/" + Convert.ToBase64String(buffer.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
