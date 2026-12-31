namespace ChaosLens;

public static partial class Comparison
{
    internal const string SpellCost = "#% increased mana cost efficiency of spells",
        Surge = "#% increased effect of arcane surge on you",
        ManaRegen = "#% increased mana regeneration rate",
        SpellDamage = "#% increased spell damage", CastSpeed = "#% increased cast speed",
        SpellCrit = "#% increased critical hit chance for spells",
        SpellBonus = "#% increased critical spell damage bonus",
        EmptyPrefixes = "pseudo.pseudo_number_of_empty_prefix_mods";

    internal static bool SpellRoll(string key) => key is SpellCost or Surge or SpellDamage or CastSpeed or SpellCrit or SpellBonus;
    internal static bool CasterAccessory(Item item) => item.Kind == "rare" && item.Category is "Ring" or "Amulet" or "Belt" &&
        item.Explicit.Keys.Any(SpellRoll) && item.Explicit.Keys.Count(k => SpellRoll(k) || k == ManaRegen) >= 2;

    // Keep a complementary pair ahead of unrelated high tiers. Mana regeneration
    // can complete a pair, but does not turn an attack ring into a spell item.
    internal static string[] AccessoryPair(Item item, KeyStat[] stats)
    {
        bool Has(string key) => item.Explicit.ContainsKey(key) && stats.Any(k => k.Key == key);
        if (Has(SpellCost) && Has(Surge)) return [SpellCost, Surge];
        if (Has(SpellDamage) && Has(CastSpeed)) return [SpellDamage, CastSpeed];
        return stats.Where(k => SpellRoll(k.Key) || k.Key == ManaRegen)
            .OrderBy(k => k.Key == ManaRegen).Take(2).Select(k => k.Key).ToArray();
    }

    static KeyStat[] AccessoryRolls(Item item, KeyStat[] usable)
    {
        var pair = AccessoryPair(item, usable);
        int free = item.Layout.Prefixes ?? 0;
        var keys = usable.Where(k => BuildValue.Protected(k) || pair.Contains(k.Key) ||
                k.Rank >= 58 || k.Key == ManaRegen)
            .OrderByDescending(k => BuildValue.Protected(k)).ThenByDescending(k => pair.Contains(k.Key))
            .Take(free > 0 ? 4 : 5).Select(k =>
            {
                double floor = item.Layout.Floor(k.Key);
                if (floor <= 0 || !SpellRoll(k.Key) && k.Key != ManaRegen) return k;
                // Keep narrow bands intact. For broad damage ranges also
                // require proximity to the actual roll, not just its tier.
                return k with { SearchFloor = k.Key is Surge or SpellCost or ManaRegen
                    ? floor : Math.Max(floor, Minimum(k)) };
            }).ToList();
        if (free > 0)
            keys.Add(new("empty_prefixes", "Своб. префиксы", free, 100, EmptyPrefixes, true));
        return keys.ToArray();
    }

    static string AccessoryUpgrade(Item target, Item other)
    {
        if (other.Layout.Tier(CastSpeed) == 1 && target.Layout.Tier(CastSpeed) > 1)
            return "скорость чар T1";
        if (other.Layout.Tier(ManaRegen) == 1 && target.V(ManaRegen) == 0) return "регенерация маны T1";
        if (target.V(SpellDamage) > 0 && target.V(CastSpeed) > 0 &&
            (other.V(SpellCrit) > 0 && target.V(SpellCrit) == 0 || other.V(SpellBonus) > 0 && target.V(SpellBonus) == 0))
            return "доп. крит. чар";
        return "";
    }
}
