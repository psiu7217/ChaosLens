namespace ChaosLens;

public static partial class Comparison
{
    internal const string Mana = "# to maximum mana", OnKill = "gain # mana per enemy killed",
        Decay = "#% increased decay inflicted", Defence = "#% increased armour, evasion and energy shield";
    internal static bool PerSocket(string key) => key.EndsWith(" per socket filled");
    internal static bool Variant(Item it) => it.Kind == "unique" && (it.English == "Morior Invictus" || it.Explicit.Keys.Any(PerSocket));
    internal static bool BaseMatters(Item it) => it.Kind == "rare" && it.Caster;
    internal static bool NeedsExactCache(Item it) => it.Kind == "rare" && it.Fractured ||
        Variant(it) || BaseMatters(it) && it.V(Decay) > 0 ||
        OpenShield(it) || ManaRing(it) || DamageRing(it) || CasterAccessory(it) || AmuletNeedsTrade(it) || it.Weapon && ByDamage(ForTrade(it)) ||
        BuildValue.Equipment(it) && it.Explicit.Keys.Any(BuildValue.Anchor);
    internal static bool BonusLevel(string key) => key.Contains("to level of all");
    internal static bool ExtraElement(string key) => key.StartsWith("gain #% of damage as extra ") && key.EndsWith(" damage");

    internal static int LevelFloor(Item it, bool strict = false)
    {
        if (it.IsWaystone) return it.Level;
        if (it.Kind != "rare" || it.Level <= 0 || it.Category == "Jewel") return 0;
        if (OpenShield(it) && !strict) return Math.Max(1, it.Level - 2);
        // A small tolerance keeps nearby gear in the sample. Preserve high crafting bases.
        return strict || it.Fractured || it.Level >= 82 && it.Explicit.Count < 4
            ? it.Level : Math.Max(1, it.Level - 3);
    }

    internal static string Caption(Item it)
    {
        if (it.IsWaystone) return Waystones.Caption(it);
        var parts = new List<string> { it.CraftBase ? Crafting.BaseLine(it) : it.Base };
        if (!it.CraftBase && it.Level > 0) parts.Add("Ур. предмета " + it.Level);
        if (it.Granted is { } granted) parts.Add(granted.Label + " " + Num(granted.Roll));
        return string.Join("  ·  ", parts);
    }

    internal static KeyStat[] Relax(Item it, KeyStat[] stats)
    {
        if (Variant(it)) return stats.Where(s => PerSocket(s.Key) || s.TradeId == "@rune_sockets").ToArray();
        if (it.Kind == "unique" || BaseMatters(it)) return stats;
        return stats.Length > 2 && !stats[^1].Exact ? stats[..^1] : stats;
    }

    // Only explicit rolls belong to the unique itself. Never treat a rune or a
    // bonded effect as a defining modifier, even if it has the same stat ID.
    static KeyStat[] UniqueRolls(Item it, List<KeyStat> ranked)
    {
        var rolls = new List<KeyStat>();
        bool deidbell = it.English == "Deidbell";
        foreach (var (key, value) in it.Explicit)
        {
            if (value <= 0 || !it.Ids.TryGetValue(key, out string? id) || !id.StartsWith("explicit.")) continue;
            // Deidbell's 10% corpse explosion is fixed. Compare the four
            // variable rolls, including both warcry modifiers.
            if (deidbell && key == "warcries explode corpses dealing #% of their life as physical damage" && value == 10) continue;
            // These fixed bonuses do not distinguish two pairs of Legionstride.
            if (it.English == "Legionstride" && (key, value) is
                ("#% to block chance", 10) or ("#% increased block chance while sprinting", 100) or
                ("#% increased movement speed while sprinting", 20)) continue;
            var known = ranked.FirstOrDefault(k => k.Key == key);
            if (Variant(it) && !PerSocket(key) && key != Defence) continue;
            if (!PerSocket(key) && (key.Contains("reduced") || key.Contains("less ") || key.Contains("damage taken") ||
                key.Contains("lose ") || key.Contains("cost of") || key.Contains("requirements") || key.Contains("cooldown time"))) continue;
            string label = key switch
            {
                Defence => "Защита %",
                "# to armour" => "К броне",
                "# to stun threshold" => "Порог оглушения",
                "#% to block chance" => "Шанс блока %",
                "#% increased armour" => "Броня %",
                "#% increased evasion rating" => "Уклонение %",
                "#% increased block chance" => "Шанс блока %",
                "#% increased warcry speed" => "Скорость кличей %",
                "warcry skills have #% increased area of effect" => "Область кличей %",
                "# life regeneration per second per socket filled" => "Реген. / гнездо",
                "#% increased global armour, evasion and energy shield per socket filled" => "Защита / гнездо %",
                "#% to all elemental resistances per socket filled" => "Стихии / гнездо %",
                "#% to chaos resistance per socket filled" => "Хаос / гнездо %",
                "#% increased rarity of items found per socket filled" => "Редкость / гнездо %",
                "#% increased attributes per socket filled" => "Атриб. / гнездо %",
                "# to all attributes per socket filled" => "Атриб. / гнездо",
                "# to spirit per socket filled" => "Дух / гнездо",
                "# to maximum life per socket filled" => "Жизнь / гнездо",
                "# to maximum mana per socket filled" => "Мана / гнездо",
                "#% increased maximum life per socket filled" => "Жизнь / гнездо %",
                "#% increased maximum mana per socket filled" => "Мана / гнездо %",
                "# to stun threshold per socket filled" => "Порог / гнездо",
                "hits against you have #% reduced critical damage bonus per socket filled" => "Антикрит / гнездо %",
                _ => known?.Label ?? ShortLabel(it.Labels[key])
            };
            rolls.Add(new(key, label, value, PerSocket(key) ? 250 : known?.Rank ?? 48, id, BonusLevel(key)));
        }
        var result = rolls.OrderByDescending(s => s.Rank).DistinctBy(s => s.TradeId).Take(Variant(it) || deidbell ? 4 : 3).ToList();
        if (it.Sockets > 0 && (Variant(it) || it.V("extra_sockets") > 0))
            result.Add(new("extra_sockets", "Гнёзда", it.Sockets, 100, "@rune_sockets", true));
        return result.ToArray();
    }

    static string ShortLabel(string text)
    {
        var s = Regex.Replace(text, @"[+\d.,%]+", "").Trim();
        return (s.Length > 16 ? s[..15] + "…" : s) + (text.Contains('%') ? " %" : "");
    }

    internal static string Advantage(Item target, Item other)
    {
        if (target.ArmourPiece && target.Fractures.TryGetValue(Life, out var locked) && locked > 0 &&
            other.Explicit.GetValueOrDefault(Life) > target.Explicit[Life] * 1.15)
            return "Здоровье от свойств  +" + Num(other.Explicit[Life]);
        foreach (var (key, value) in other.Explicit)
        {
            if (BuildValue.Projectile(key) && value > target.Explicit.GetValueOrDefault(key)) return "+" + Num(value) + " доп. снаряд";
            if (!BonusLevel(key) || value <= target.Explicit.GetValueOrDefault(key)) continue;
            string what = key switch
            {
                "# to level of all attack skills" => "ур. атак",
                "# to level of all melee skills" => "ур. ближнего боя",
                "# to level of all projectile skills" => "ур. снарядов",
                "# to level of all cold spell skills" => "чары холода",
                "# to level of all lightning spell skills" => "чары молнии",
                "# to level of all fire spell skills" => "чары огня",
                "# to level of all physical spell skills" => "физ. чары",
                "# to level of all chaos spell skills" => "чары хаоса",
                _ => "ур. умений"
            };
            return "+" + Num(value) + " " + what;
        }
        const string more = "#% more spell damage";
        if (other.V(more) > 0 && target.V(more) <= 0) return Num(other.V(more)) + "% больше урона чар";
        if (other.Explicit.Keys.Count(ExtraElement) > target.Explicit.Keys.Count(ExtraElement))
            return "доп. урон другой стихии";
        if (CasterAccessory(target)) return AccessoryUpgrade(target, other);
        return "";
    }

    static KeyStat[] CasterRolls(KeyStat[] usable)
    {
        // Keep utility rolls for comparison and the strict link. Requiring all
        // five affixes on the same base can leave only expensive +level wands.
        var main = usable.Where(s => s.Key is not (OnKill or "# to intelligence" or "# to dexterity" or "# to strength"))
            .Take(3).ToList();
        foreach (var s in usable)
        {
            if (main.Count >= 5) break;
            if (main.Contains(s)) continue;
            bool secondary = main.Count >= 3 && !s.Exact;
            main.Add(s with { Secondary = secondary });
        }
        return main.ToArray();
    }
}
