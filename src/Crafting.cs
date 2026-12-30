namespace ChaosLens;

// A magic item's displayed name contains a base plus optional affixes. A craft
// comparison needs the base itself and the rolled mods, not the combined name.
public static class Crafting
{
    static bool Equipment(string category) => category is "One Hand Sword" or "Two Hand Sword" or
        "One Hand Mace" or "Two Hand Mace" or "Bow" or "Crossbow" or "Warstaff" or "Dagger" or
        "Spear" or "TrapTool" or "Talisman" or "Staff" or "Wand" or "Sceptre" or "Quiver" or
        "Boots" or "Gloves" or "Helmet" or "Body Armour" or "Shield" or "Targe" or "CrestShield" or
        "Buckler" or "Focus" or "Ring" or "Belt" or "Amulet" or "Jewel" or "Flask";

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
        // Exiled Exchange 2 has different local and global IDs for these templates.
        if (it.Weapon || it.Category is "Wand" or "Staff" or "Sceptre")
            trade = key switch
            {
                Crit => "explicit.stat_2375316951",
                Comparison.Attack => "explicit.stat_210067635",
                "# to accuracy rating" => "explicit.stat_691932474",
                "# to all attributes" => "explicit.stat_2897413282",
                "dazes on hit" => "explicit.stat_2933846633",
                _ => trade
            };
        if (!trade.StartsWith("explicit.") || roll <= 0) return null;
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
    public static KeyStat[] Keys(Item item)
    {
        var keys = item.Affixes.Take(2).ToList();
        if (item.Level > 0) keys.Add(new("item_level", "Ур. предмета", item.Level, 100, "@ilvl", true));
        if (item.Quality > 20 || item.Category == "Flask" && item.Quality > 0)
            keys.Add(new("quality", "Качество %", item.Quality, 100, "@quality", true));
        if (item.V("extra_sockets") > 0) keys.Add(new("extra_sockets", "Гнёзда", item.Sockets, 100, "@rune_sockets", true));
        return keys.ToArray();
    }
    public static string BaseLine(Item it) => it.Kind != "normal" ? it.Base :
        it.Category == "Flask" ? "Обычный флакон" : "Обычная база";
    internal static string Caution(Item it, KeyStat[] stats, Offer[] rows)
    {
        if (it.Kind == "magic" && it.Affixes.Count == 0) return "Только цена базы. Свойства не распознаны, проверь их отдельно.";
        if (it.Unknown.Count > 0 || it.Affixes.Count > 2) return "Часть свойств вне сравнения. Проверь свободные места под крафт.";
        if (it.Level == 0) return "Уровень предмета неизвестен. База высокого уровня может стоить заметно дороже.";
        if (it.Fractured || it.Special || it.Corrupt) return "Особая база. Сверь раскол, осквернение и пригодность для крафта.";
        if (it.Category == "Flask" && it.Kind == "normal" && it.Quality > 0)
        {
            int quality = Array.FindIndex(stats, k => k.TradeId == "@quality");
            if (quality >= 0)
            {
                int same = rows.Count(o => o.Row.Level == it.Level && o.Row.Rolls.ElementAtOrDefault(quality) == it.Quality);
                return same == 0 ? "У всех аналогов выше уровень или качество. Цена может быть завышена." :
                    $"С таким же уровнем и качеством в выборке — {same} из {rows.Length}. Сравни цены в «Лотах».";
            }
        }
        if (it.OpenAffix) return "Сравнение с базами, где свободно место под ещё одно свойство. Перед продажей сверь лоты.";
        return "Цена базы для крафта. Проверь уровень и свойства перед продажей.";
    }
}
