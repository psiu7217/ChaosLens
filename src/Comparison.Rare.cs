namespace ChaosLens;

public static partial class Comparison
{
    internal const string EmptyMods = "pseudo.pseudo_number_of_empty_affix_mods";
    const string Strength = "# to strength", Intellect = "# to intelligence";

    internal static bool ManaRing(Item it) => it.Kind == "rare" && it.Category == "Ring" &&
        it.Explicit.GetValueOrDefault(Mana) >= 60 && it.V(Intellect) >= 20;

    static string DamageLabel(string key) => key switch
    {
        "#% increased chaos damage" => "Урон хаосом %",
        "#% increased cold damage" => "Урон холодом %",
        "#% increased fire damage" => "Урон огнём %",
        "#% increased lightning damage" => "Урон молнией %",
        "#% increased physical damage" => "Физ. урон %",
        _ => ""
    };

    internal static bool DamageRing(Item it) => it.Kind == "rare" && it.Category == "Ring" &&
        it.Explicit.Any(p => p.Value >= 25 && DamageLabel(p.Key) != "");

    internal static bool OpenDamageRing(Item it)
    {
        // Mana regeneration and light radius can be two lines of one suffix.
        // Only infer a spare prefix when all other mod families are accounted for.
        if (!DamageRing(it) || it.Corrupt || it.Special || it.Fractured || it.Unknown.Count != 0 ||
            it.Explicit.Count != 6 || it.ExplicitLines != 6) return false;
        var rolls = it.Explicit;
        return rolls.GetValueOrDefault("#% increased mana regeneration rate") is >= 18 and <= 22 &&
            rolls.GetValueOrDefault("#% increased light radius") == 15 &&
            rolls.Keys.Any(k => k.StartsWith("adds # to #") && k.EndsWith("damage to attacks")) &&
            rolls.Keys.Any(k => k is "# to strength" or "# to dexterity" or "# to intelligence") &&
            rolls.Keys.Any(k => k is "#% to fire resistance" or "#% to cold resistance" or "#% to lightning resistance");
    }

    // Trade indexes defence and physical weapon damage at attainable 20% quality.
    // The local snapshot model has its own (zero-quality) units.
    internal static double AtQuality(double raw, double quality) =>
        raw * 120 / (100 + Math.Clamp(quality, 0, 20));

    static KeyStat LiveStat(Item it, KeyStat stat)
    {
        if (it.Kind == "rare" && it.Category == "Shield" && stat.TradeId == "@ar")
            return stat with
            {
                Roll = Math.Round(AtQuality(it.Armour, it.Quality)), Label = it.Quality > 20 ? "Броня" : "Броня (20%)",
                Hint = $"Сейчас {Num(it.Armour)} брони при качестве {Num(it.Quality)}%. Для Trade учтено качество до 20%."
            };
        if (it.Kind == "rare" && it.Category == "Ring")
        {
            // A base-only rarity bonus cannot be required as an explicit roll.
            if (stat.Key == Rarity && !it.Explicit.ContainsKey(Rarity)) return stat with { Roll = 0 };
            if (stat.Key == Rarity && it.Explicit.TryGetValue(Rarity, out double affix) && stat.Roll > affix)
                return stat with
                {
                    Combined = true, Label = "Редкость ∑ %", SearchFloor = Math.Ceiling(affix * .92),
                    Hint = $"База и бонусы {Num(stat.Roll - affix)}% + свойство {Num(affix)}%. В фильтре Trade только свойство."
                };
            if (stat.Key == Mana && ManaRing(it))
                return stat with { SearchFloor = Math.Floor(stat.Roll * .90) };
        }
        bool total = stat.TradeId is "pseudo.pseudo_total_life" or "pseudo.pseudo_total_mana";
        return stat with { Roll = TradeValue(it, stat), Label = total ? stat.Label + " ∑" : stat.Label };
    }

    // Only infer two free mods for this unambiguous three-prefix, one-suffix
    // combination. Counting arbitrary tooltip lines fails for hybrid affixes.
    internal static bool ShieldAffixes(Item it) =>
        it.Unknown.Count == 0 && it.ExplicitLines == 4 && it.Explicit.Count == 4 &&
        it.Explicit.ContainsKey("# to armour") && it.Explicit.ContainsKey("#% increased armour") &&
        it.Explicit.ContainsKey(Life) && it.Explicit.ContainsKey(Strength);

    internal static bool OpenShield(Item it) =>
        it.Kind == "rare" && it.Category == "Shield" && it.Level > 0 && !it.Corrupt && !it.Special &&
        !it.Fractured && it.Armour > 0 && it.V("block_norm") > 0 && it.V("extra_sockets") == 0 && ShieldAffixes(it);

    static KeyStat[] ShieldRolls(Item it, KeyStat[] usable)
    {
        var armour = usable.Single(s => s.TradeId == "@ar");
        return [
            new(Life, "Здоровье", it.Explicit[Life], 100, it.Ids[Life])
                { SearchFloor = Math.Floor(it.Explicit[Life] * .97) },
            armour with { SearchFloor = Math.Ceiling(armour.Roll * .91) },
            new("block_norm", "Блок %", it.V("block_norm"), 75, "@block", true),
            new(Strength, "Сила", it.Explicit[Strength], 70, it.Ids[Strength]),
            new("empty_mods", "Свободно свойств", 2, 70, EmptyMods, true)
                { Hint = "Три префикса и один суффикс. Поиск требует не менее двух свободных мест." }
        ];
    }

    static bool CanCompareDamage(Item it) =>
        it.Kind == "rare" && it.Weapon && it.Aps > 0 && it.Physical > 0 && it.Level > 0 &&
        !it.Special && !it.Fractured && !it.Corrupt && Lexicon.Item(it.BaseEn)[1] == it.Category;

    internal static bool ByDamage(KeyStat[] keys) => keys.Any(s => s.TradeId == "@dps" && s.SearchCeiling != null);

    static KeyStat[] DamageRolls(Item it)
    {
        double physical = AtQuality(it.Physical, it.Quality);
        double total = it.Total - it.Physical + physical;
        // A bounded range keeps entry-level weapons apart from high DPS upgrades.
        var keys = new List<KeyStat>
        {
            new("dps_total", "Урон в сек.", total, 155, "@dps")
            {
                SearchFloor = Math.Floor(total * .84), SearchCeiling = Math.Ceiling(total * 1.15),
                Hint = $"Сейчас {Num(it.Total)} урона/с. Для Trade учтено качество до 20% только у физического урона."
            }
        };
        if (physical >= total * .25)
            keys.Add(new("dps_physical", "Физ. DPS", physical, 110, "@pdps")
                { SearchFloor = Math.Floor(physical * .8), Hint = $"Сейчас {Num(it.Physical)} физ. урона/с. Сравнение с учётом качества." });
        keys.Add(new("ilvl", "Ур. предмета", it.Level, 100, "@ilvl", true));
        return keys.ToArray();
    }
}
