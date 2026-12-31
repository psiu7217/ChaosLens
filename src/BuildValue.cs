namespace ChaosLens;

// Signals are capped ranking hints from comparable groups in the league
// snapshot. They never set the price, the currency or the confidence.
internal static class BuildValue
{
    static readonly Lazy<Dictionary<string, Dictionary<string, double[]>>> Signals = new(() =>
    {
        using var stream = typeof(Item).Assembly.GetManifestResourceStream("signals")!;
        using var zip = new GZipStream(stream, CompressionMode.Decompress);
        return JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double[]>>>(zip)!;
    });
    internal static int Support(Item item, string key, double roll) =>
        Signals.Value.TryGetValue(item.Segment, out var fields) && fields.TryGetValue(key, out var signal) &&
        roll >= signal[0] ? (int)signal[1] : 0;

    internal static bool Projectile(string key) => key is "bow attacks fire # additional arrows" or
        "attacks fire # additional projectiles" or "skills fire # additional projectiles" or "fires # additional projectiles";
    internal static bool Anchor(string key) => Comparison.BonusLevel(key) || Projectile(key);
    internal static bool Protected(KeyStat stat) => stat.Exact || stat.Fractured || Anchor(stat.Key) || stat.TradeId is
        "@dps" or "@pdps" or "@rune_sockets" || stat.Key is Comparison.Spirit or Comparison.Speed;
    internal static bool Equipment(Item it) => it.Kind == "rare" && !it.IsWaystone &&
        (it.Weapon || it.Caster || it.ArmourPiece || it.Category is "Amulet" or "Ring" or "Belt" or "Quiver");

    // A tier only describes a roll within its own family. A T1 utility suffix
    // must not push levels, arrows, DPS, or a build's core pairing out of view.
    static int Pairing(Item item, string key)
    {
        bool skills = item.Explicit.Keys.Any(Comparison.BonusLevel);
        if (Anchor(key)) return 50;
        if (item.Weapon && key is "aps" or "crit_chance" or "#% to critical damage bonus")
            return skills || item.Crit >= 7 ? 16 : 6;
        if (item.Caster && skills && (Comparison.ExtraElement(key) || key is "#% increased cast speed" or
            "#% increased spell damage" or "#% increased critical hit chance for spells" or "#% increased critical spell damage bonus")) return 18;
        if (key == Comparison.Spirit && skills) return 22;
        if (item.ArmourPiece && item.V(Comparison.Life) > 0 && key is "ele" or Comparison.Chaos) return 6;
        if (key == Comparison.Life && (item.PermanentEle >= 30 || item.V(Comparison.Chaos) > 0)) return 10;
        if (key == Comparison.Attack && item.Explicit.Keys.Any(k => k.EndsWith("damage to attacks"))) return 15;
        if (key == Comparison.Mana && item.V("# to intelligence") >= 20) return 6;
        return 0;
    }

    internal static KeyStat Prioritise(Item item, KeyStat key)
    {
        int tier = item.Layout.Tier(key.Key);
        double value = key.Rank + Pairing(item, key.Key) + Support(item, key.Key, item.V(key.Key));
        if (tier is 1 or 2 && !item.Top.Contains(key.Key)) value += tier == 1 ? 8 : 4;
        if (key.Key == Comparison.Speed && item.Category == "Boots") value += 30;
        return key with { Rank = value };
    }

    internal static KeyStat[] Describe(Item item, KeyStat[] keys)
    {
        if (!Equipment(item) && !item.CraftBase) return keys;
        return keys.Select(k => k with { Tier = item.Layout.Tier(k.Key) }).ToArray();
    }
}
