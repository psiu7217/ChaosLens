namespace ChaosLens;

// A waystone's tier belongs to its base. Monster level and item level are separate.
internal static class Waystones
{
    static readonly Regex BaseName = new(@"(?:^|\s)(?:путевой камень|waystone)\s*\((?:ур\.?|уровень|tier|level)\s*:?\s*(\d{1,2})\)(?:\s|$)");
    const string Penetration = "monster damage penetrates #% elemental resistances";

    internal static void Identify(Item it)
    {
        if (it.Kind is not ("normal" or "magic" or "rare")) return;
        var match = BaseName.Match(Clean(it.Base));
        if (!match.Success && Clean(it.Class) is not ("путевые камни" or "waystones")) return;
        it.IsWaystone = true;
        if (match.Success) it.Tier = int.Parse(match.Groups[1].Value);
    }

    internal static void Finish(Item it)
    {
        var name = $"Waystone (Tier {it.Tier})";
        if (it.Tier <= 0 || Lexicon.Item(name)[1] != "Map") { it.Tier = 0; return; }
        it.BaseEn = name;
        it.Base = Regex.IsMatch(it.Name, "[а-яА-Я]") ? $"Путевой камень (Ур. {it.Tier})" : name;
    }

    internal static string Property(string label) => label switch
    {
        "уровень монстров" or "monster level" => "monster_level",
        "доступно возрождений" or "revives available" => "map_revives",
        "редкость предметов" or "item rarity" => "map_iir",
        "размер групп монстров" or "pack size" => "map_packsize",
        "шанс выпадения путевого камня" or "waystone drop chance" => "map_bonus",
        // Trade retained the older internal names for these two filters.
        "редкость монстров" or "monster rarity" or "редкие монстры" or "rare monsters" => "map_rare_monsters",
        "эффективность монстров" or "monster effectiveness" or "волшебные монстры" or "magic monsters" => "map_magic_monsters",
        _ => ""
    };

    internal static void AddMod(Item it, string key, string id, double value, string text, bool flag)
    {
        if (!id.StartsWith("explicit.") || it.Affixes.Any(s => s.TradeId == id)) return;
        string label = key switch
        {
            "area has patches of shocked ground" => "Заряженная земля",
            "area has patches of chilled ground" => "Мёрзлая земля",
            "area has patches of ignited ground" => "Горящая земля",
            Penetration => "Пробитие %",
            _ => Regex.Replace(text, @"[+\d.,%]+", "").Trim()
        };
        if (label.Length > 22) label = label[..21] + "…";
        var (min, max) = Range(value);
        it.Affixes.Add(new(key, label, value, 100, id, true)
        {
            PresenceOnly = flag,
            Hint = key == Penetration ? $"Пробитие сопротивлений стихиям  ·  {min}–{max}%" : text
        });
    }

    internal static KeyStat[] Keys(Item it)
    {
        var keys = new List<KeyStat>();
        void Add(string id, string label)
        {
            if (it.V(id) <= 0) return;
            var stat = new KeyStat(id, label, it.V(id), 100, "@" + id, true);
            keys.Add(stat with { Hint = label + "   ≥ " + Num(Floor(it, stat)) });
        }
        Add("map_iir", "Редк. предметов %");
        Add("map_packsize", "Размер групп %");
        Add("map_bonus", "Выпадение %");
        if (it.Kind == "magic") keys.AddRange(it.Affixes.Take(2));
        Add("map_rare_monsters", "Редк. монстров %");
        Add("map_magic_monsters", "Эффективность %");
        if (it.Kind == "normal") Add("map_revives", "Возрождения");
        return keys.Take(5).ToArray();
    }

    internal static string Caption(Item it)
    {
        var parts = new List<string> { $"T{it.Tier}" };
        if (it.Level > 0) parts.Add("Ур. предмета " + it.Level);
        if (it.V("map_revives") > 0) parts.Add("Возрождений " + Num(it.V("map_revives")));
        return string.Join("  ·  ", parts);
    }

    static double Floor(Item target, KeyStat k) => target.Kind == "rare" ? Math.Ceiling(k.Roll * .9) : k.Roll;
    static (double Min, double Max) Range(double value) => (Math.Floor(value * .8), Math.Ceiling(value * 1.2));

    internal static JsonObject? Query(Item it, KeyStat[] keys)
    {
        if (it.Tier <= 0 || it.Unid || (it.Kind != "normal" && keys.Length == 0)) return null;
        var types = new Dictionary<string, object> { ["rarity"] = new { option = it.Kind } };
        if (it.Level > 0) types["ilvl"] = new { min = it.Level };
        var mods = new List<object>();
        var map = new Dictionary<string, object>();
        // Trade limits anonymous searches. The exact base already specifies the
        // tier. Verify the remaining properties on fetched listings locally.
        foreach (var k in keys)
        {
            if (k.TradeId.StartsWith("explicit."))
            {
                if (k.Key == Penetration)
                {
                    var (min, max) = Range(k.Roll);
                    mods.Add(new { id = k.TradeId, value = new { min, max }, disabled = false });
                }
                else mods.Add(new { id = k.TradeId, disabled = false });
            }
            else if (k.Key.StartsWith("map_") && k.Key != "map_revives" &&
                (it.Kind != "magic" || k.Key != "map_packsize") && map.Count < (it.Kind == "magic" ? 2 : 4))
                map[k.Key] = new { min = Floor(it, k) };
        }
        return JsonSerializer.SerializeToNode(new
        {
            status = new { option = "securable" },
            type = it.BaseEn,
            stats = new[] { new { type = "and", filters = mods } },
            filters = new
            {
                type_filters = new { filters = types },
                map_filters = new { filters = map },
                trade_filters = new { filters = new { collapse = new { option = "true" } } },
                misc_filters = new { filters = new { corrupted = new { option = it.Corrupt ? "true" : "false" }, identified = new { option = "true" } } }
            }
        })!.AsObject();
    }

    internal static double[]? Rolls(Item target, KeyStat[] keys, Item other)
    {
        if (other.V("map_revives") < target.V("map_revives")) return null;
        var rolls = new double[keys.Length];
        for (int j = 0; j < keys.Length; j++)
        {
            var k = keys[j];
            double actual = rolls[j] = other.V(k.Key);
            if (k.TradeId.StartsWith('@'))
            {
                if (actual < Floor(target, k)) return null;
            }
            else
            {
                if (!other.Affixes.Any(a => a.TradeId == k.TradeId)) return null;
                if (k.Key == Penetration)
                {
                    var (min, max) = Range(k.Roll);
                    if (actual < min || actual > max) return null;
                }
            }
        }
        return rolls;
    }

    internal static string Caution(Item it) => it.Kind switch
    {
        "rare" => "Сравнение по наградам. Сверь опасные свойства карты перед продажей.",
        "magic" when it.Affixes.Count == 0 || it.Unknown.Count > 0 => "Часть свойств карты вне поиска. Проверь лоты вручную.",
        _ => ""
    };
}
