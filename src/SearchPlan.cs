namespace ChaosLens;

internal sealed record SearchStep(KeyStat[] Keys, JsonObject Query);

// Keep the build intact. Drop only the weakest optional condition at a time.
// The second fallback is for rare gear, never for a different unique variant.
internal static class SearchPlan
{
    internal static IEnumerable<SearchStep> Wider(Item item, KeyStat[] initial, JsonObject query)
    {
        if (initial.Length == 0 || item.CraftBase || item.IsWaystone) yield break;
        if (!BuildValue.Equipment(item))
        {
            var fewer = Comparison.Relax(item, initial);
            if (Comparison.Query(item, fewer, relaxed: true) is { } next && !JsonNode.DeepEquals(next, query))
                yield return new(fewer, next);
            yield break;
        }
        var keys = initial;
        var last = query;
        if (Comparison.ManaPair(item))
        {
            // Hold the mana pair, cast tier and craft slots. Drop one
            // supporting roll before ever relaxing a core build requirement.
            for (int step = 0; step < 2; step++)
            {
                var drop = keys.OrderBy(k => k.Rank).FirstOrDefault(k => !BuildValue.Protected(k) &&
                    k.Key is not (Comparison.Mana or Comparison.MaxMana or Comparison.CastSpeed) &&
                    !k.TradeId.StartsWith("implicit."));
                keys = keys.Where(k => k != drop).Select(k => k with { SearchFloor = Comparison.Minimum(k) }).ToArray();
                if (Comparison.Query(item, keys, relaxed: true) is not { } alternative ||
                    JsonNode.DeepEquals(last, alternative)) yield break;
                yield return new(keys, alternative);
                last = alternative;
            }
            yield break;
        }
        var pair = Comparison.CasterAccessory(item) ? Comparison.AccessoryPair(item, initial) : [];
        for (int step = 1; step <= 2; step++)
        {
            if (pair.Length == 2)
            {
                var drop = keys.Where(k => !BuildValue.Protected(k) && !pair.Contains(k.Key))
                    .OrderBy(k => Comparison.SpellRoll(k.Key) || k.Key == Comparison.ManaRegen)
                    .ThenBy(k => k.Rank).FirstOrDefault();
                keys = keys.Where(k => k != drop).Select(k =>
                {
                    double min = Comparison.Minimum(k);
                    double floor = item.Layout.Floor(k.Key);
                    return k with { SearchFloor = drop == null && pair.Contains(k.Key) && floor > 0
                        ? Math.Min(floor, min) : min };
                }).ToArray();
                if (Comparison.Query(item, keys, relaxed: true) is not { } broader || JsonNode.DeepEquals(last, broader)) yield break;
                last = broader;
                yield return new(keys, broader);
                continue;
            }
            var required = keys.Where(k => !k.Secondary && k.TradeId != "@ilvl").ToArray();
            var elements = required.Where(k => k.Key.StartsWith("adds # to #")).OrderBy(k => k.Roll).ToArray();
            var optionalElement = step == 2 && elements.Length == 2 && required.Any(k => BuildValue.Anchor(k.Key))
                ? elements[0] : null;
            var remove = required.OrderBy(k => k.Rank).FirstOrDefault(k =>
                k == optionalElement || !BuildValue.Protected(k) && !k.Combined && k.Tier != 1 && k.Key != Comparison.Decay &&
                !(item.ArmourPiece && item.V(Comparison.ElementalArmour) > 0 && k.Key is "ar_norm" or Comparison.ElementalArmour) &&
                !(Comparison.ByDamage(keys) && k.Key.StartsWith("adds # to #")) &&
                !(Comparison.OpenShield(item) && k.Key == Comparison.Life));
            if (required.Length > 3 && remove != null) keys = keys.Where(k => k != remove).ToArray();
            keys = keys.Select(k => WiderRoll(k, step)).ToArray();
            if (Comparison.Query(item, keys, relaxed: true) is not { } wide || JsonNode.DeepEquals(last, wide)) continue;
            last = wide;
            yield return new(keys, wide);
        }
    }

    static KeyStat WiderRoll(KeyStat k, int step)
    {
        if (k.Secondary || k.Exact || k.Fractured || k.Combined || BuildValue.Anchor(k.Key) ||
            k.Key is Comparison.Speed or Comparison.Spirit) return k with { SearchFloor = Comparison.Minimum(k) };
        double min = Comparison.Minimum(k);
        double factor = k.TradeId is "@dps" or "@pdps" ? .95 :
            k.Tier == 1 ? .97 : k.Key.StartsWith("adds # to #") ? .94 : .92;
        if (step == 2) factor = Math.Max(factor, .94);
        double next = min >= 12 ? Math.Floor(min * factor) : Math.Floor(min * factor * 10) / 10;
        return k with { SearchFloor = Math.Min(min, Math.Max(next, Math.Ceiling(k.Roll * .70 * 10) / 10)) };
    }
}
