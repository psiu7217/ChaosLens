namespace ChaosLens;

public static partial class Comparison
{
    internal const string EmptyMods = "pseudo.pseudo_number_of_empty_affix_mods";
    const string Strength = "# to strength", Intellect = "# to intelligence";
    internal const string LifeRegen = "# life regeneration per second",
        ElementalArmour = "#% of armour also applies to elemental damage";

    // A fractured stat is a crafting constraint in its own right. Never
    // substitute total life (including strength and hybrid rolls) for it.
    static KeyStat[] WithFractures(Item item, KeyStat[] stats)
    {
        var locks = new List<KeyStat>();
        foreach (var (key, roll) in item.Fractures)
        {
            if (roll <= 0 || !item.Ids.TryGetValue(key, out string? id) || !id.StartsWith("explicit.")) continue;
            var known = stats.FirstOrDefault(k => k.Key == key);
            string label = key == Life ? "Жизнь" : known?.Label.Replace(" ∑", "") ?? ShortLabel(item.Labels[key]);
            bool exact = BuildValue.Anchor(key) || key == Speed;
            locks.Add(new(key, "Раскол · " + label, roll, 180, id.Replace("explicit.", "fractured."), exact)
            {
                Hint = $"Расколотое свойство · {item.Labels[key]}. Учитывается отдельно от других бонусов."
            });
        }
        return locks.Concat(stats.Where(k => !locks.Any(f => f.Key == k.Key))).Take(5).ToArray();
    }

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

    internal static bool OpenDamageRing(Item it) => DamageRing(it) && it.Layout.Prefixes > 0;

    // Trade indexes defence and physical weapon damage at attainable 20% quality.
    // The local snapshot model has its own (zero-quality) units.
    internal static double AtQuality(double raw, double quality) =>
        raw * 120 / (100 + Math.Clamp(quality, 0, 20));

    static KeyStat LiveStat(Item it, KeyStat stat)
    {
        if (stat.Key == LifeRegen && it.ArmourPiece) return stat with { SearchFloor = Math.Ceiling(stat.Roll * .85) };
        if (RareAmulet(it)) return AmuletStat(it, stat);
        if (it.Weapon && stat.TradeId is "@dps" or "@pdps")
        {
            double physical = AtQuality(it.Physical, it.Quality);
            return stat with { Roll = stat.TradeId == "@pdps" ? physical : it.Total - it.Physical + physical,
                Label = (stat.TradeId == "@pdps" ? "Физ./с" : "Урон/с") + (it.Quality < 20 ? " (20%)" : ""),
                Hint = $"Сейчас {Num(stat.Roll)} урона/с. Trade учитывает качество до 20% для физического урона." };
        }
        if (it.Kind == "rare" && it.Category is "Shield" or "Body Armour" && stat.TradeId == "@ar")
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

    internal static bool ShieldAffixes(Item it) =>
        it.Layout is { Prefixes: 0, Suffixes: 2 } && it.Explicit.ContainsKey("# to armour") &&
        it.Explicit.ContainsKey("#% increased armour") && it.Explicit.ContainsKey(Life) && it.Explicit.ContainsKey(Strength);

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

    // Reserve room for build-defining stats first. Physical DPS, free slots
    // and supporting rolls compete for the remaining filter budget.
    static KeyStat[] MixedWeapon(KeyStat[] usable, KeyStat[] damage)
    {
        var core = usable.Where(k => BuildValue.Anchor(k.Key) || k.TradeId == "@rune_sockets")
            .Concat(damage.Where(k => k.TradeId == "@dps" || k.TradeId.StartsWith("explicit.")));
        var options = damage.Where(k => k.TradeId is "@pdps" or EmptyMods)
            .Concat(usable.Where(k => !k.Key.StartsWith("dps_"))).OrderByDescending(k => k.Rank);
        return core.Concat(options).DistinctBy(k => k.TradeId).Take(5).Append(damage.Single(k => k.TradeId == "@ilvl")).ToArray();
    }

    static KeyStat[] ElementRolls(Item it, double total)
    {
        // Only local, explicit damage. DPS from runes or a tiny extra roll
        // should not turn into a mandatory element on the other weapon.
        var rolls = new List<KeyStat>();
        foreach (var (element, label) in new[] { ("cold", "Холод"), ("lightning", "Молния"), ("fire", "Огонь") })
        {
            string key = $"adds # to # {element} damage";
            if (!it.Explicit.TryGetValue(key, out double value) || value * it.Aps < total * .12 ||
                !it.Ids.TryGetValue(key, out string? id) || !id.StartsWith("explicit.")) continue;
            rolls.Add(new(key, label + " / удар", value, 90, id) { Hint = "Средний добавленный урон за один удар." });
        }
        if (rolls.Count < 2) return [];
        var pair = rolls.OrderByDescending(r => r.Roll).Take(2).ToArray();
        if (pair.Sum(r => r.Roll) * it.Aps < total * .35) return [];
        return [
            pair[0] with { SearchFloor = Math.Ceiling(pair[0].Roll * .85) },
            pair[1] with { SearchFloor = Math.Max(1, Math.Floor(pair[1].Roll * .75)) }
        ];
    }

    static KeyStat[] DamageRolls(Item it)
    {
        double physical = AtQuality(it.Physical, it.Quality);
        double total = it.Total - it.Physical + physical;
        var elements = ElementRolls(it, total);
        bool mixed = elements.Length == 2;
        string quality = it.Quality < 20 ? " (20%)" : "";
        // A bounded range keeps entry-level weapons apart from high DPS upgrades.
        var keys = new List<KeyStat>
        {
            new("dps_total", "Урон/с" + quality, total, 155, "@dps")
            {
                SearchFloor = Math.Floor(total * (mixed ? .90 : .84)), SearchCeiling = Math.Ceiling(total * (mixed ? 1.10 : 1.15)),
                Hint = $"Сейчас {Num(it.Total)} урона/с. Для Trade учтено качество до 20% только у физического урона."
            }
        };
        if (physical >= total * .25)
            keys.Add(new("dps_physical", "Физ./с" + quality, physical, 110, "@pdps")
            {
                SearchFloor = Math.Floor(physical * (mixed ? .85 : .8)),
                SearchCeiling = mixed ? Math.Ceiling(physical * 1.2) : null,
                Hint = $"Сейчас {Num(it.Physical)} физ. урона/с. Сравнение с учётом качества."
            });
        keys.AddRange(elements);
        if (it.Layout.Free is >= 2 and <= 3 && it.Level >= 75)
            keys.Add(new("empty_mods", "Свободно свойств", it.Layout.Free.Value, 70, EmptyMods, true)
                { Hint = it.Layout.Summary + ". Поиск проверяет суммарное число свободных мест." });
        keys.Add(new("ilvl", "Ур. предмета", it.Level, 100, "@ilvl", true));
        return keys.ToArray();
    }
}
