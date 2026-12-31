namespace ChaosLens;

// A magic item's displayed name contains a base plus optional affixes. A craft
// comparison needs the base itself and the rolled mods, not the combined name.
public static class Crafting
{
    static bool Equipment(string category) => category is "One Hand Sword" or "Two Hand Sword" or
        "One Hand Mace" or "Two Hand Mace" or "Bow" or "Crossbow" or "Warstaff" or "Dagger" or
        "Spear" or "TrapTool" or "Talisman" or "Staff" or "Wand" or "Sceptre" or "Quiver" or
        "Boots" or "Gloves" or "Helmet" or "Body Armour" or "Shield" or "Targe" or "CrestShield" or
        "Buckler" or "Focus" or "Ring" or "Belt" or "Amulet" or "Jewel" or "Flask" or "Charm" or
        "One Hand Axe" or "Two Hand Axe" or "Flail" or "Relic" or "TowerAugment";

    internal const string Uses = "tablet_uses", ReducedCost = "#% reduced charges per use";
    internal static int? TabletUses(string line)
    {
        var m = Regex.Match(line, @"(?:^|\n)\s*(?:осталось зарядов\s*[-–:]\s*(?<n>[0-9]{1,3})|(?<n>[0-9]{1,3}) uses? remaining)\b", RegexOptions.IgnoreCase);
        return m.Success ? int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture) : null;
    }

    internal static bool VerifyRolls(Item item) =>
        item.CraftBase && (item.UsesCharges || item.Category is "Relic" or "TowerAugment");

    internal static Quote? MissingProperties(Item it)
    {
        if (it.Unid || !VerifyRolls(it)) return null;
        if (it.Category == "TowerAugment" && it.V(Uses) <= 0)
            return new Quote { Name = it.Name, Reason = "Не удалось прочитать остаток зарядов плитки. Скопируй полное описание." };
        if (it.Kind != "magic" || it.Affixes.Count > 0) return null;
        return new Quote
        {
            Name = it.Name, Base = it.Base, Reason = "Не удалось прочитать свойства. Сверь лоты вручную.",
            Trade = Comparison.Query(it, Keys(it)) is { } manual ? Comparison.Link(manual) : ""
        };
    }

    internal static bool ChargeProperty(string line) =>
        line.StartsWith("щелкните пкм") || line.StartsWith("используется") || line.StartsWith("used when ") ||
        line.StartsWith("used automatically") || line.StartsWith("activates when ") ||
        line is "на вашу скорость не влияют замедления" or "your speed is unaffected by slows" ||
        Regex.IsMatch(line, @"^(?:длится \d|lasts \d|восстанавливает .+ за |расходует \d+ из |recovers .+ over |consumes \d+ of |currently (?:has|holds) )");

    public static string? FindBase(string title, string category, bool magic)
    {
        if (title.Length > 150) return null;
        var words = title.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string? best = null;
        for (int start = 0; start < words.Length; start++)
        {
            for (int count = words.Length - start; count > 0; count--)
            {
                if (!magic && count != words.Length) continue;
                string part = string.Join(" ", words, start, count);
                if (best != null && part.Length <= best.Length) break;
                var entry = Lexicon.Item(part);
                if (!Equipment(entry[1]) || entry[3] != "") continue;
                if (category != "" && category != entry[1] && !(category == "Shield" && entry[1] is "CrestShield" or "Targe" or "Buckler")) continue;
                best = part;
            }
        }
        return best;
    }

    public const string Crit = "#% increased critical hit chance";
    public static KeyStat? Affix(Item it, string key, string trade, double roll, string text, bool fractured)
    {
        if (!trade.StartsWith(it.Category == "Relic" ? "sanctum." : "explicit.") || roll <= 0) return null;
        if (fractured) { it.Fractured = true; trade = trade.Replace("explicit.", "fractured."); }
        string label = key switch
        {
            Crit => "К шансу крита %",
            Comparison.Attack => "Скорость атаки %",
            Comparison.Speed => "Скорость %",
            Comparison.Life => "Здоровье",
            Comparison.Chaos => "Хаос %",
            Comparison.Spirit => "Дух",
            "#% increased physical damage" => "Физ. урон %",
            "#% increased spell damage" => "Урон чар %",
            "#% to fire resistance" => "Огонь %",
            "#% to cold resistance" => "Холод %",
            "#% to lightning resistance" => "Молния %",
            "# to strength" => "Сила",
            "# to intelligence" => "Интеллект",
            "# to dexterity" => "Ловкость",
            "#% increased cast speed" => "Скорость чар %",
            "gains # charges per second" => "Зарядов/сек",
            "#% increased duration" => "Длительность %",
            "#% increased maximum charges" => "Макс. заряды %",
            ReducedCost => "Экономия %",
            "recover # life when used" => "Здоровье",
            "recover # mana when used" => "Мана",
            "also grants # guard" => "Оборона",
            "gain # sacred water at the start of the trial" => "Вода на старте",
            "#% increased maximum honour" => "Макс. честь %",
            "#% to honour resistance" => "Защита чести %",
            "#% increased quantity of relics dropped by monsters" => "Реликвии %",
            "the merchant has an additional choice" => "Товары",
            "#% increased gold found in map" => "Золото %",
            "#% increased rarity of items found in map" => "Редкость %",
            "#% increased effectiveness of rare breach monsters in map" => "Эфф. Разлома %",
            "#% increased charges gained" => "К зарядам %",
            "#% increased amount recovered" => "Объём восст. %",
            "#% increased recovery rate" => "Темп восст. %",
            "#% of recovery applied instantly" => "Мгновенно %",
            _ when key.Contains("to level of all") => "Ур. умений",
            _ when key.StartsWith("adds # to #") => "Средний урон",
            _ => Regex.Replace(text, @"[+\d.,%]+", "").Trim()
        };
        if (label.Length > 15) label = label[..14] + "…";
        return new(key, label, roll, 100, trade, true);
    }
    // Accuracy and light radius can be two lines of one utility suffix.
    // Matching the top accuracy roll exactly hides almost every craft base.
    internal static bool DefenceWithLight(Item item) =>
        item.Kind == "magic" && item.Category == "Helmet" && item.Level > 0 &&
        !item.Special && !item.Corrupt && !item.Fractured && item.Unknown.Count == 0 &&
        item.Affixes.Count == 3 && item.Explicit.ContainsKey("# to accuracy rating") &&
        item.Explicit.ContainsKey("#% increased light radius") &&
        item.Affixes.Any(a => a.Key is "# to evasion rating" or "# to armour" or "# to maximum energy shield");

    public static KeyStat[] Keys(Item item)
    {
        var keys = item.Affixes.Take(2).ToList();
        if (DefenceWithLight(item))
        {
            // In the manual search require the whole suffix but allow a roll
            // anywhere in its tier. A perfect 60 should also find 41–59.
            double accuracy = item.Explicit["#% increased light radius"] switch
            {
                15 => 41, 10 => 21, 5 => 10, _ => item.Explicit["# to accuracy rating"]
            };
            double? evasionTier = item.Explicit.GetValueOrDefault("# to evasion rating") is >= 177 and <= 207 ? 177 : null;
            keys = item.Affixes.Select(a => a.Key switch
            {
                "# to accuracy rating" => a with { Label = "Меткость", Secondary = true, StrictFloor = accuracy },
                "#% increased light radius" => a with { Label = "Радиус обзора %", Secondary = true },
                _ => a with
                {
                    Label = a.Key switch { "# to evasion rating" => "К уклонению", "# to armour" => "К броне", _ => "К энергощиту" },
                    SearchFloor = Math.Max(evasionTier ?? 0, Math.Ceiling(a.Roll * .96)),
                    StrictFloor = evasionTier,
                    Hint = "Сравниваем добавленную защиту на той же базе. Кнопка «Точнее» учитывает и суффикс."
                }
            }).OrderBy(a => a.Secondary).ToList();
        }
        if (item.Level > 0) keys.Add(new("item_level", "Ур. предмета", item.Level, 100, "@ilvl", true));
        if (item.Quality > 20 || item.UsesCharges && item.Quality > 0)
            keys.Add(new("quality", "Качество %", item.Quality, 100, "@quality", true));
        if (item.Category == "TowerAugment" && item.V(Uses) > 0)
            keys.Add(new(Uses, "Зарядов", item.V(Uses), 100, "pseudo.pseudo_number_of_uses_remaining", true)
            { SearchCeiling = item.V(Uses), Hint = "Сравниваем плитки с тем же числом оставшихся применений." });
        if (item.V("extra_sockets") > 0) keys.Add(new("extra_sockets", "Гнёзда", item.Sockets, 100, "@rune_sockets", true));
        return keys.ToArray();
    }
    public static string BaseLine(Item it) => it.Kind != "normal" ? it.Base : it.Category switch
    {
        "Flask" => "Обычный флакон",
        "Charm" => "Обычный оберег",
        "TowerAugment" => "Обычная плитка",
        "Relic" => "Обычная реликвия",
        _ => "Обычная база"
    };
    internal static string Caution(Item it, KeyStat[] stats, Offer[] rows)
    {
        if (it.Kind == "magic" && it.Affixes.Count == 0) return "Только цена базы. Свойства не распознаны, проверь их отдельно.";
        if (it.Unknown.Count > 0 || it.Affixes.Count > 2) return "Часть свойств вне сравнения. Проверь свободные места под крафт.";
        if (it.Level == 0) return "Уровень предмета неизвестен. База высокого уровня может стоить заметно дороже.";
        if (it.Fractured || it.Special || it.Corrupt) return "Особая база. Сверь раскол, осквернение и пригодность для крафта.";
        if (it.UsesCharges && it.Kind == "normal" && it.Quality > 0)
        {
            int quality = Array.FindIndex(stats, k => k.TradeId == "@quality");
            if (quality >= 0)
            {
                int same = rows.Count(o => o.Row.Level == it.Level && o.Row.Rolls.ElementAtOrDefault(quality) == it.Quality);
                return same == 0 ? "У всех аналогов выше уровень или качество. Цена может быть завышена." :
                    $"С таким же уровнем и качеством в выборке — {same} из {rows.Length}. Сравни цены в «Лотах».";
            }
        }
        if (it.Category == "Charm" && it.Kind == "normal")
            return $"Та же база, уровень предмета от {it.Level}. Текущий запас зарядов не учитывается.";
        if (it.Category == "TowerAugment")
            return "В расчёте только плитки с тем же числом оставшихся применений.";
        if (it.OpenAffix) return "Сравнение с базами, где свободно место под ещё одно свойство. Перед продажей сверь лоты.";
        return "Цена базы для крафта. Проверь уровень и свойства перед продажей.";
    }
}
