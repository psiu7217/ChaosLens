namespace ChaosLens;

public static partial class Comparison
{
    internal const string MaxMana = "#% increased maximum mana", FlatShield = "# to maximum energy shield",
        EvasionPercent = "#% increased evasion rating", Accuracy = "# to accuracy rating",
        GlobalCrit = "#% increased critical hit chance", AllAttributes = "# to all attributes",
        EmptySuffixes = "pseudo.pseudo_number_of_empty_suffix_mods";
    internal static bool RareAmulet(Item it) => it.Kind == "rare" && it.Category == "Amulet";
    internal static bool ManaPair(Item it) => RareAmulet(it) && it.Explicit.ContainsKey(MaxMana) && it.Explicit.ContainsKey(Mana);
    internal static bool AmuletNeedsTrade(Item it) => RareAmulet(it) && (it.Implicit.ContainsKey(Rarity) ||
        it.Explicit.Keys.Any(k => k is MaxMana or EvasionPercent or FlatShield or Accuracy) || it.Layout.Suffixes >= 2);

    // Flat rolls and attributes are separate markets. In particular 132 mana
    // and 29 total intelligence must not match an item with just 190 mana.
    static KeyStat AmuletStat(Item item, KeyStat k)
    {
        if (k.Key == Rarity && !item.Explicit.ContainsKey(Rarity))
            return k with { TradeId = "implicit.stat_3917489142", Label = "Редк. базы %",
                Roll = item.Implicit.GetValueOrDefault(Rarity),
                Hint = "Собственная редкость базы. Дополнительная редкость не требуется." };
        if (k.Key is Life or Mana or AllAttributes)
        {
            if (!item.Explicit.TryGetValue(k.Key, out double value)) return k with { Roll = 0 };
            k = k with { Roll = value, TradeId = item.Ids[k.Key] };
        }
        if (k.Key is Intellect or Strength or "# to dexterity")
        {
            if (!item.Explicit.ContainsKey(k.Key)) return k with { Roll = 0 };
            if (item.V(AllAttributes) > 0) k = k with { Label = k.Label + " ∑" };
        }
        k = k with { Roll = TradeValue(item, k) };
        if (k.Roll <= 0 || !k.TradeId.StartsWith("explicit.")) return k;
        double floor = item.Layout.Floor(k.Key);
        if (k.Key == MaxMana) return k with { SearchFloor = floor > 0 ? floor : k.Roll,
            Hint = "Отдельный процентный бонус к максимуму маны. Интеллект его не заменяет." };
        return floor > 0 ? k with { SearchFloor = Math.Max(floor, Minimum(k)) } : k;
    }

    static KeyStat[] AmuletRolls(Item item, KeyStat[] usable)
    {
        bool mana = ManaPair(item);
        bool pairedDefence = item.Explicit.ContainsKey(EvasionPercent) &&
            item.Explicit.ContainsKey("#% increased maximum energy shield");
        double Rank(KeyStat k) => k.Rank + (mana ? k.Key switch
        {
            Mana or MaxMana => 85, CastSpeed => 50, Intellect => 35, _ => 0
        } : 0) + (pairedDefence && k.Key == EvasionPercent ? 18 : 0);
        // Keep the side of the open affixes. A spare suffix cannot receive
        // another mana/defence prefix, and vice versa.
        KeyStat? slots = item.Layout switch
        {
            { Prefixes: > 0 } when mana || item.Layout.Prefixes >= 2 =>
                new("empty_prefixes", "Своб. префиксы", item.Layout.Prefixes.Value, 100, EmptyPrefixes, true),
            { Suffixes: >= 2 } =>
                new("empty_suffixes", "Своб. суффиксы", item.Layout.Suffixes.Value, 100, EmptySuffixes, true),
            _ => null
        };
        var ranked = usable.OrderByDescending(BuildValue.Protected).ThenByDescending(Rank).ToArray();
        int cap = slots == null ? 5 : 4;
        var keys = ranked.Take(cap).ToList();
        if (slots != null && keys.Count > 0) keys.Add(slots);
        // Weak utility rolls are useful for sorting, but requiring every one
        // selects unusual, often much better combinations at ambitious prices.
        if (!mana && keys.Count >= 4)
        {
            int index = keys.FindLastIndex(k => !BuildValue.Protected(k) && !k.TradeId.StartsWith("implicit.") &&
                (k.Key == FlatShield && item.Layout.Tier(k.Key) >= 4 && item.Explicit.ContainsKey(Accuracy) ||
                 k.Key == GlobalCrit && item.Layout.Tier(k.Key) >= 4));
            if (index >= 0) keys[index] = keys[index] with { Secondary = true };
        }
        return keys.ToArray();
    }

    internal static bool OtherManaBases(Item item, KeyStat[] keys, bool relaxed) =>
        relaxed && ManaPair(item) && !item.Fractured && !item.Special && !item.Corrupt &&
        keys.Any(k => k.Key == Mana) && keys.Any(k => k.Key == MaxMana) && keys.Any(k => k.Key == CastSpeed) &&
        item.V(Spirit) == 0 && !keys.Any(k => k.TradeId.StartsWith("implicit.") || BuildValue.Anchor(k.Key));
}
