namespace ChaosLens;

public static class Lexicon
{
    static readonly Dictionary<string, string[]> Names = new(), Mods = new();
    public static IEnumerable<string> ExchangeNames { get; }
    internal static IEnumerable<string> SkillNames { get; }
    static Lexicon()
    {
        using var s = new GZipStream(typeof(Lexicon).Assembly.GetManifestResourceStream("lexicon")!, CompressionMode.Decompress);
        var data = JsonSerializer.Deserialize<Dictionary<string, string[]>[]>(s)!;
        ExchangeNames = data[0].Where(p => p.Value[2] != "" && p.Value[1] != "QuestItem").Select(p => p.Key).ToArray();
        SkillNames = data[0].Where(p => p.Value[1] is "Active Skill Gem" or "MetaSkillGem" or "Support Skill Gem")
            .Select(p => p.Key).ToArray();
        foreach (var (k, v) in data[0]) Names.TryAdd(Clean(k), v);
        foreach (var (k, v) in data[1]) Mods.TryAdd(Clean(k), v);
    }
    public static string[] Item(string name) => Names.GetValueOrDefault(Clean(name)) ?? [name, "", "", ""];
    public static string[]? Match(string template, Item? item = null)
    {
        if (item != null)
        {
            string[]? For(string scope) => Mods.GetValueOrDefault(scope + "|" + template);
            if (item.BaseEn == "Overseer Tablet" && For("overseer tablet") is { } tablet) return tablet;
            if (For(Clean(item.Category)) is { } specific) return specific;
            if (item.ArmourPiece && For("armour") is { } armour) return armour;
            if ((item.Weapon || item.Caster) && For("weapon") is { } weapon) return weapon;
            if (item.Kind == "unique" && For("unique") is { } unique) return unique;
        }
        var match = Mods.GetValueOrDefault(template);
        // The Russian attack-leech line is shared by local weapon and global rolls.
        if (item?.Category is "Ring" or "Gloves" && match?[0] is
            "leeches #% of physical damage as life" or "leeches #% of physical damage as mana")
            return Mods.GetValueOrDefault(match[0].Replace("leeches #% of physical", "leech #% of physical attack"));
        return match;
    }
}

public class Item
{
    public string Name = "", Base = "", English = "", BaseEn = "", Category = "", Kind = "", Tag = "", Class = "";
    public bool Corrupt, Unid, Fractured, Special, PremiumBase;
    public bool CraftBase, IsWaystone;
    internal bool CanSearchTrade => !Unid && (Kind is "rare" or "unique" || CraftBase || IsWaystone);
    public readonly List<KeyStat> Affixes = new();
    public bool OpenAffix => CraftBase && Kind == "magic" && Unknown.Count == 0 &&
        (Affixes.Count == 1 || Layout.Free == 1);
    public int Stack = 1, Sockets, Level, Tier;
    public double Quality, Aps, Armour, Evasion, Shield, Physical, Total, Crit;
    public readonly Dictionary<string, double> Values = new();
    public readonly Dictionary<string, string> Ids = new(), Labels = new();
    public readonly Dictionary<string, double> Explicit = new();
    // Keep source-specific values even when several lines share a stat ID.
    // A fractured roll also contributes to the item's total, a rune does not
    // contribute to the permanent stats of rare equipment.
    internal readonly Dictionary<string, double> Fractures = new();
    internal readonly Dictionary<string, double> Runes = new();
    internal readonly Dictionary<string, double> Implicit = new();
    internal int ExplicitLines;
    internal readonly List<ModLine> ModLines = new();
    AffixLayout? layout;
    internal AffixLayout Layout => layout ??= AffixLayout.Analyse(this);
    public KeyStat? Granted;
    internal bool UsesCharges => Category is "Flask" or "Charm";
    public bool Caster => Category is "Wand" or "Staff" or "Sceptre";
    internal bool ArmourPiece => Category is "Helmet" or "Body Armour" or "Boots" or "Gloves" or
        "Shield" or "Targe" or "CrestShield" or "Buckler" or "Focus";
    public readonly List<string> Unknown = new();
    public readonly HashSet<string> Top = new();
    public readonly Dictionary<string, double> Damage = new();
    public double V(string key) => Values.GetValueOrDefault(key);
    static double Elements(Dictionary<string, double> mods) => mods.GetValueOrDefault("#% to cold resistance") +
        mods.GetValueOrDefault("#% to fire resistance") + mods.GetValueOrDefault("#% to lightning resistance") +
        3 * mods.GetValueOrDefault("#% to all elemental resistances");
    internal double PermanentEle => Elements(Values);
    public double Ele => PermanentEle + Elements(Runes);
    public string Defences => string.Join("_", new[] { Armour > 0 ? "ar" : "", Evasion > 0 ? "ev" : "", Shield > 0 ? "es" : "" }.Where(x => x != ""));
    public string Segment
    {
        get
        {
            string cat = Clean(Category).Replace(' ', '_');
            return cat switch
            {
                "shield" or "crestshield" or "targe" => "shield_" + Defences + "_only",
                "helmet" or "boots" or "gloves" or "body_armour" or "focus" or "buckler"
                    => cat + "_" + (Defences == "ar_ev_es" ? "all_three" : Defences + "_only"),
                "warstaff" => "quarterstaff",
                "traptool" => "trap",
                "one_hand_sword" or "two_hand_sword" => "sword_" + cat,
                "one_hand_mace" or "two_hand_mace" => "mace_" + cat,
                "jewel" => Clean(BaseEn).Replace(' ', '_'),
                _ => cat
            };
        }
    }
    public bool Weapon => Category is "Bow" or "Crossbow" or "Warstaff" or "Dagger" or "Talisman" or "Spear" or "TrapTool" or "Flail" || Category.Contains("Hand ");
    static readonly Regex Numbers = new(@"\d+(?:[.,]\d+)?");
    static readonly Regex Ranges = new(@"\(\s*[+-]?\d+(?:[.,]\d+)?\s*[-–]\s*[+-]?\d+(?:[.,]\d+)?\s*\)");
    static readonly Regex Tags = new(@"\s*\((?:augmented|implicit|собственное|enchant|rune|руна|fractured|раскол[а-я]*|crafted|desecrated|mutated|scourge|corrupted|unveiled|suffix|prefix)\)", RegexOptions.IgnoreCase);
    static string CategoryFallback(string c) => Clean(c) switch
    {
        "кольца" or "rings" => "Ring",
        "амулеты" or "amulets" => "Amulet",
        "пояса" or "belts" => "Belt",
        "флакон" or "флаконы" or "флаконы жизни" or "флаконы маны" or "flask" or "flasks" or "life flasks" or "mana flasks" => "Flask",
        "оберег" or "обереги" or "charm" or "charms" => "Charm",
        "реликвии" or "relics" or "sanctum relics" => "Relic",
        "плитки" or "tablets" => "TowerAugment",
        "одноручные топоры" or "one hand axes" => "One Hand Axe",
        "двуручные топоры" or "two hand axes" => "Two Hand Axe",
        "гасила" or "flails" => "Flail",
        "сапоги" or "boots" => "Boots",
        "перчатки" or "gloves" => "Gloves",
        "шлемы" or "helmets" => "Helmet",
        "нательные доспехи" or "body armours" => "Body Armour",
        "колчаны" or "quivers" => "Quiver",
        "самоцветы" or "jewels" => "Jewel",
        "луки" or "bows" => "Bow",
        "жезлы" or "wands" => "Wand",
        "щиты" or "shields" => "Shield",
        "посохи" or "staves" => "Staff",
        "фокусы" or "foci" => "Focus",
        "двуручные мечи" or "two hand swords" => "Two Hand Sword",
        "одноручные мечи" or "one hand swords" => "One Hand Sword",
        _ => ""
    };
    public static Item Parse(string text)
    {
        if (text.Length > 32000) throw new InvalidDataException("Слишком длинное описание.");
        var lines = text.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        int r = Array.FindIndex(lines, l => Regex.IsMatch(l, @"^(Класс предмета|Item Class|Редкость|Rarity):", RegexOptions.IgnoreCase));
        if (r < 0 || r > 1) throw new InvalidDataException("Наведи на вещь в инвентаре и нажми F3.");
        var it = new Item();
        if (!Regex.IsMatch(lines[r], @"^(Редкость|Rarity):", RegexOptions.IgnoreCase)) it.Class = lines[r++].Split(':', 2)[1].Trim();
        if (r + 1 >= lines.Length || !Regex.IsMatch(lines[r], @"^(Редкость|Rarity):", RegexOptions.IgnoreCase)) throw new InvalidDataException("Нет строки редкости.");
        var rarity = Clean(lines[r].Split(':', 2)[1]);
        it.Kind = rarity switch
        {
            "unique" or "уникальный" or "уникальная" or "уникальное" => "unique",
            "rare" or "редкий" or "редкая" or "редкое" => "rare",
            "magic" or "волшебный" or "волшебная" or "волшебное" or "магический" or "магическая" or "магическое" => "magic",
            "normal" or "обычный" or "обычное" or "обычная" => "normal",
            _ => "other"
        };
        string[] header = lines.Skip(r + 1).TakeWhile(l => !l.StartsWith("----")).ToArray();
        if (header.Length is < 1 or > 3 || header[0].Length > 150) throw new InvalidDataException("Не удалось прочитать название.");
        it.Name = header[0]; it.Base = Regex.Replace(header[^1], @"(^Superior | высокого качества$)", "", RegexOptions.IgnoreCase);
        Waystones.Identify(it);
        if (!it.IsWaystone && it.Kind is "magic" or "normal" && Crafting.FindBase(it.Base, CategoryFallback(it.Class), it.Kind == "magic") is { } craft)
        {
            it.CraftBase = true;
            it.Base = craft;
        }
        var name = Lexicon.Item(it.Name); var b = Lexicon.Item(it.Base);
        it.English = name[0]; it.BaseEn = b[0]; it.Category = b[1]; it.Tag = b[2];
        if (it.IsWaystone) { it.Category = "Map"; it.Tag = ""; }
        if (it.Category == "") it.Category = CategoryFallback(it.Class);
        if (it.Kind == "unique" && name[3] != "" && it.Category == "") it.Category = Lexicon.Item(name[3])[1];
        it.PremiumBase = Regex.IsMatch(it.BaseEn, @"^(Breach|Prismatic|Runeforged|Runemastered|Unset|Stellar|Kalandra|Golden|Solar|Lunar|Amethyst|Gold (Ring|Amulet)|Cultist)\b", RegexOptions.IgnoreCase);
        bool inMods = false, top = false, implicitMod = false, fracturedMod = false, socketMod = false, runeMod = false;
        int block = 0, group = 0, tier = 0;
        bool prefix = false;
        // A charm's built-in effect can be numeric (e.g. a resistance). In a
        // standard item copy this section precedes the separate item level.
        bool charmHeader = it.Category == "Charm" && lines.Any(s =>
            Regex.IsMatch(s, @"^(?:Item Level|Уровень предмета):", RegexOptions.IgnoreCase));
        foreach (var line in lines.Skip(r + header.Length + 1))
        {
            var l = Clean(line);
            if (l.StartsWith("----")) { top = false; implicitMod = false; fracturedMod = false; socketMod = runeMod = false; group = tier = 0; continue; }
            if (l.StartsWith('{'))
            {
                inMods = true;
                var heading = Regex.Match(l, @"(?:уровень|ранг|tier):\s*(\d{1,2})\)");
                int.TryParse(heading.Groups[1].Value, out tier);
                top = tier == 1;
                prefix = l.Contains("префикс") || l.Contains("prefix");
                group = prefix || l.Contains("суффикс") || l.Contains("suffix") ? ++block : 0;
                implicitMod = l.Contains("implicit") || l.Contains("собственное");
                runeMod = group == 0 && (l.Contains("rune") || l.Contains("рун"));
                socketMod = runeMod || l.Contains("enchant") || l.Contains("зачарован");
                fracturedMod = l.Contains("расколот") || l.Contains("fractured");
                if (fracturedMod) it.Fractured = true;
                continue;
            }
            if (l is "corrupted" or "осквернено" or "осквернен" or "оскверненный" or "дважды осквернено" or "double corrupted") { it.Corrupt = true; continue; }
            if (l.StartsWith("unidentified") || l.StartsWith("неопознан") || l.StartsWith("не опознано")) { it.Unid = true; continue; }
            if (l is "fractured item" or "расколотый предмет") { it.Fractured = true; continue; }
            if (l is "mirrored" or "отражено" or "освящено" or "sanctified" or "desecrated" || l.Contains("unrevealed") || l.Contains("нераскрыт")) it.Special = true;
            if (it.Category == "Shield" && l is "дарует умение: поднять щит" or "grants skill: raise shield") continue;
            // Advanced tooltips prefix the item level with a localized subtype.
            if (!l.StartsWith("note:") && !l.StartsWith("примечание:") && !l.StartsWith("заметка:"))
                l = Regex.Replace(l, @"^[\p{L} '-]{1,64}:\s*(?=уровень предмета:|item level:)", "");
            if (it.CraftBase && it.Category == "TowerAugment" && Crafting.TabletUses(l) is int uses)
            {
                it.Values[Crafting.Uses] = uses;
                continue;
            }
            var parts = l.Split(':', 2);
            if (parts.Length == 2)
            {
                var value = parts[1].Trim(); double n = Number(Numbers.Match(value).Value);
                if (it.IsWaystone)
                {
                    if (parts[0] is "уровень путевого камня" or "waystone tier" or "map tier" or "tier")
                    {
                        it.Tier = it.Tier == 0 || it.Tier == n ? (int)n : -1;
                        continue;
                    }
                    string property = Waystones.Property(parts[0]);
                    if (property != "") { it.Values[property] = n; continue; }
                    if (parts[0] is not ("уровень предмета" or "item level" or "качество" or "quality")) continue;
                }
                switch (parts[0])
                {
                    case "уровень предмета": case "item level": it.Level = (int)n; inMods = true; continue;
                    case "качество": case "quality": it.Quality = n; continue;
                    case "размер стопки": case "размер пачки": case "stack size": it.Stack = Math.Clamp((int)n, 1, 100000); continue;
                    case "уровень": case "level": case "уровень камня": case "gem level": case "ранг": case "tier": it.Tier = (int)n; continue;
                    case "гнезда": case "sockets": it.Sockets = value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length; continue;
                    case "броня": case "armour": it.Armour = n; continue;
                    case "уклонение": case "evasion rating": it.Evasion = n; continue;
                    case "энергетический щит": case "энерг. щит": case "energy shield": it.Shield = n; continue;
                    case "шанс блока": case "block chance": case "шанс блокировать": it.Values["block_norm"] = n; continue;
                    case "дух": case "spirit": it.Values["# to spirit"] = n; continue;
                    case "атак в секунду": case "attacks per second": it.Aps = n; continue;
                    case "шанс крит. попадания": case "шанс критического удара": case "critical hit chance": case "critical strike chance": it.Crit = n; continue;
                    case "требуется": case "requirements": case "note": case "заметка": case "примечание": continue;
                }
                if (parts[0].Contains("урон") || parts[0].Contains("damage"))
                {
                    foreach (Match m in Regex.Matches(value, @"(\d+)\s*[-–]\s*(\d+)\s*(?:\((\w+)\))?"))
                    {
                        var type = parts[0] + " " + m.Groups[3].Value;
                        string k = type.Contains("физ") || type.Contains("physical") ? "physical" :
                            type.Contains("огн") || type.Contains("fire") ? "fire" : type.Contains("холод") || type.Contains("cold") ? "cold" :
                            type.Contains("молни") || type.Contains("lightning") ? "lightning" : type.Contains("хаос") || type.Contains("chaos") ? "chaos" : "unknown";
                        it.Damage[k] = it.Damage.GetValueOrDefault(k) + (Number(m.Groups[1].Value) + Number(m.Groups[2].Value)) / 2;
                    }
                    continue;
                }
            }
            if (it.CraftBase)
            {
                if (charmHeader && !inMods || it.UsesCharges && Crafting.ChargeProperty(l)) continue;
                // Russian recovery, relic and tablet rolls can contain a colon.
                bool property = parts.Length == 2 && !(it.UsesCharges && parts[0] == "получает зарядов в секунду") &&
                    it.Category is not ("Relic" or "TowerAugment");
                if (it.Kind == "normal" || implicitMod || l.Contains("(implicit)") || l.Contains("(rune)") ||
                   l.Contains("(enchant)") || l.Contains("(собственное)") || l.Contains("(руна)") ||
                   property || l.StartsWith("требуется") || l.StartsWith("requires") ||
                   l.StartsWith("дважды щелкните") || l.StartsWith("right click")) continue;
                if (!inMods && !Numbers.IsMatch(l)) continue;
            }
            else if (it.IsWaystone)
            {
                if (implicitMod || socketMod || l.Contains("(implicit)") || l.Contains("(enchant)") ||
                    l.StartsWith("можно использовать") || l.StartsWith("can be used") ||
                    l.StartsWith("travel to") || l.StartsWith("waystones can") || l.StartsWith("путевые камни одноразовые")) continue;
            }
            else if (it.Kind is not ("rare" or "unique")) continue;
            bool rune = runeMod || l.Contains("(rune)") || l.Contains("(руна)");
            bool fractured = fracturedMod || l.Contains("(fractured)") || l.Contains("(раскол");
            if (fractured) it.Fractured = true;
            string clean = Tags.Replace(Ranges.Replace(l, ""), "").Trim();
            var numbers = Numbers.Matches(clean).Select(m => Number(m.Value)).ToArray();
            string pattern = Numbers.Replace(clean, "#").Replace("+#", "#");
            var matched = Lexicon.Match(pattern, it);
            if (matched == null)
            {
                if (!inMods || socketMod || rune || l.StartsWith("bonded:") || l.StartsWith("связано:")) continue;
                if (!implicitMod && !l.Contains("(implicit)") && !l.Contains("(rune)") && it.Unknown.Count < 10) it.Unknown.Add(line);
                continue;
            }
            string key = matched[0].Replace("+#", "#");
            double val = numbers.Length == 0 ? 1 : key.StartsWith("adds # to #") && numbers.Length >= 2 ? (numbers[0] + numbers[1]) / 2 : numbers[0];
            if (rune && it.Kind == "rare" && !it.IsWaystone)
            {
                it.Add(key, val, "", false, clean, rune: true);
                continue;
            }
            if (matched[1].StartsWith("skill."))
            {
                if (numbers.Length == 1 && it.Caster)
                    it.Granted = new(key, matched[1] == "skill.mana_drain" ? "Вытягивание маны" : "Ур. умения базы", val, 100, matched[1], true);
                continue;
            }
            if (implicitMod || l.Contains("(implicit)") || l.Contains("(собственное)"))
                it.Implicit[key] = it.Implicit.GetValueOrDefault(key) + val;
            if (!implicitMod && !socketMod && !l.Contains("(implicit)") && !l.Contains("(rune)") &&
                !l.Contains("(enchant)") && !l.Contains("(руна)") && !l.Contains("(собственное)") &&
                (matched[1].StartsWith("explicit.") || it.Category == "Relic" && matched[1].StartsWith("sanctum.")))
            {
                it.ExplicitLines++;
                if (fractured) it.Fractures[key] = it.Fractures.GetValueOrDefault(key) + val;
                it.ModLines.Add(new(key, numbers, group, prefix, tier));
                if (numbers.Length > 0) it.Explicit[key] = it.Explicit.GetValueOrDefault(key) + val;
                else if (key.Contains("additional arrow") || key.Contains("additional projectile")) it.Explicit[key] = val;
            }
            if (it.CraftBase)
            {
                if (it.BaseEn == "Greatsword" && key == "#% increased melee strike range with this weapon") continue;
                var affix = Crafting.Affix(it, key, matched[1], val, clean, fractured);
                if (affix == null) { it.Unknown.Add(line); continue; }
                it.Affixes.Add(affix);
            }
            if (it.IsWaystone) Waystones.AddMod(it, key, matched[1], val, clean, numbers.Length == 0);
            it.Add(key, val, matched[1], top, clean);
        }
        it.Complete();
        return it;
    }

    void Add(string key, double val, string id, bool top, string label, bool rune = false)
    {
        if (key.EndsWith(" resistances") && key.Contains(" and ") && key.StartsWith("#% to "))
        {
            foreach (string k in new[] { "fire", "cold", "lightning", "chaos" })
                if (key.Contains(k)) Add("#% to " + k + " resistance", val, "", top, label, rune);
            return;
        }
        if (rune) { Runes[key] = Runes.GetValueOrDefault(key) + val; return; }
        Values[key] = V(key) + val;
        if (id != "") Ids[key] = id;
        Labels[key] = label;
        if (top) Top.Add(key);
    }
    void Complete()
    {
        if (IsWaystone) { Waystones.Finish(this); return; }
        double q = 1 + Quality / 100;
        Values["ar_norm"] = Armour / q; Values["ev_norm"] = Evasion / q; Values["es_norm"] = Shield / q;
        Values["crit_chance"] = Crit;
        Values["extra_sockets"] = Math.Max(0, Sockets - (Category is "Body Armour" or "Bow" or "Crossbow" or "Warstaff" or "Staff" || Category.StartsWith("Two Hand") ? 2 : 1));
        foreach (var (k, v) in Damage)
        {
            double dps = v * Aps;
            if (k == "physical") Physical = dps;
            Total += dps;
            Values["dps_" + k] = dps / (k == "physical" ? q : 1);
            Values["dps_total"] = V("dps_total") + V("dps_" + k);
        }
        // The level may be part of the name or a separate property. Never use item level.
        var gem = Regex.Match(Clean(Name), @"^(?<base>uncut (?:skill|support|spirit) gem|неограненный камень (?:умения|поддержки|духа))(?:\s*\((?:уровень|ур\.?|level|tier|ранг)\s*:?\s*(?<tier>\d{1,3})\))?$");
        if (gem.Success)
        {
            string stem = gem.Groups["base"].Value;
            string kind = stem.Contains("умения") || stem.Contains("skill") ? "skill" :
                stem.Contains("духа") || stem.Contains("spirit") ? "spirit" : "support";
            if (int.TryParse(gem.Groups["tier"].Value, out var fromName))
                Tier = Tier == 0 || Tier == fromName ? fromName : -1;
            Category = "UncutSkillGem";
            Tag = Tier > 0 ? $"uncut-{kind}-gem-{Tier}" : "";
            English = Tier > 0 ? $"Uncut {char.ToUpperInvariant(kind[0]) + kind[1..]} Gem (Level {Tier})" : "";
            Name = Name[..stem.Length];
            Base = Name;
        }
        if (Kind == "rare" && (Category == "" || BaseEn == Base && Regex.IsMatch(Base, @"[а-яА-Я]"))) Special = true;
    }
}
