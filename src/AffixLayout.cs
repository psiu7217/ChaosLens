namespace ChaosLens;

internal sealed record ModLine(string Key, double[] Values, int Group, bool Prefix, int Tier);

// A mod can span several lines. Entries are generated from natural affixes
// permitted by the tags of this exact base, including two-handed damage ranges.
internal sealed class AffixLayout
{
    sealed record Range(string Key, double[][] Bounds)
    {
        internal bool Fits(ModLine line) => line.Key == Key && Bounds.Length == line.Values.Length &&
            Bounds.Select((b, i) => line.Values[i] >= b[0] && line.Values[i] <= b[1]).All(x => x);
    }
    sealed record Affix(string Group, bool Prefix, int Level, int Tier, Range[] Lines);
    sealed record Catalogue(Dictionary<string, int> Bases, Affix[][] Pools);
    static readonly Lazy<Catalogue> Data = new(() =>
    {
        using var stream = typeof(Item).Assembly.GetManifestResourceStream("affixes")!;
        using var zip = new GZipStream(stream, CompressionMode.Decompress);
        return JsonSerializer.Deserialize<Catalogue>(zip)!;
    });
    readonly Dictionary<string, int> tiers = new();
    readonly Dictionary<string, double> floors = new();
    public int Tier(string key) => tiers.GetValueOrDefault(key);
    public double Floor(string key) => floors.GetValueOrDefault(key);
    public int? Prefixes { get; private set; }
    public int? Suffixes { get; private set; }
    public int? Free => Prefixes + Suffixes;
    public string Summary => Free == 0 ? "Свободных мест под крафт нет" :
        Free.HasValue ? $"Свободно  ·  префиксы {Prefixes}  ·  суффиксы {Suffixes}" : "";

    internal static AffixLayout Analyse(Item item)
    {
        var result = new AffixLayout();
        var lines = item.ModLines;
        if (item.Kind is not ("rare" or "magic") || item.IsWaystone || item.Unid || lines.Count is 0 or > 12)
            return result;
        int limit = item.Kind == "rare" ? 3 : 1;
        bool clean = !item.Special && !item.Corrupt && !item.Fractured && item.Unknown.Count == 0 &&
            lines.DistinctBy(l => l.Key).Count() == lines.Count &&
            !lines.Any(l => l.Key.Contains("modifier allowed") || l.Key.Contains("modifiers allowed"));
        foreach (var line in lines.Where(l => l.Tier > 0)) result.tiers[line.Key] = line.Tier;
        // Advanced item copy is authoritative, including crafted affixes.
        if (clean && lines.All(l => l.Group > 0))
        {
            var groups = lines.DistinctBy(l => l.Group).ToArray();
            int p = groups.Count(l => l.Prefix), s = groups.Length - p;
            if (p <= limit && s <= limit) { result.Prefixes = limit - p; result.Suffixes = limit - s; }
        }
        var catalogue = Data.Value;
        if (!catalogue.Bases.TryGetValue(Clean(item.BaseEn), out int index)) return result;
        var choices = new List<(Affix Mod, int Mask)>();
        foreach (var affix in catalogue.Pools[index])
        {
            if (item.Level > 0 && affix.Level > item.Level) continue;
            int bits = 0;
            foreach (var range in affix.Lines)
            {
                int i = lines.FindIndex(range.Fits);
                if (i < 0 || lines[i].Group > 0 && lines[i].Prefix != affix.Prefix) { bits = 0; break; }
                bits |= 1 << i;
            }
            if (bits != 0) choices.Add((affix, bits));
        }
        // Cover every line once, respecting the affix limit and mutually
        // exclusive mod families. Never guess the slot split on ambiguity.
        var solutions = new List<Affix[]>();
        var path = new List<Affix>();
        int budget = 256;
        void Cover(int remaining, int p, int s)
        {
            if (--budget < 0 || p > limit || s > limit) return;
            if (remaining == 0) { solutions.Add(path.ToArray()); return; }
            int first = remaining & -remaining;
            foreach (var (mod, mask) in choices)
            {
                if ((mask & first) == 0 || (remaining & mask) != mask || path.Any(m => m.Group == mod.Group)) continue;
                path.Add(mod);
                Cover(remaining ^ mask, p + (mod.Prefix ? 1 : 0), s + (mod.Prefix ? 0 : 1));
                path.RemoveAt(path.Count - 1);
                if (budget < 0) return;
            }
        }
        if (clean && lines.All(l => l.Group == 0)) Cover((1 << lines.Count) - 1, 0, 0);
        if (budget < 0) return result;
        var slots = solutions.Select(a => (P: limit - a.Count(m => m.Prefix), S: limit - a.Count(m => !m.Prefix))).Distinct().ToArray();
        if (slots.Length == 1) (result.Prefixes, result.Suffixes) = slots[0];
        var possible = solutions.Count == 0 ? choices.Select(c => c.Mod) : solutions.SelectMany(s => s);
        foreach (var group in possible.SelectMany(m => m.Lines.Select(r => (m, r))).GroupBy(pair => pair.r.Key))
        {
            var matches = group.DistinctBy(pair => (pair.m.Group, pair.m.Tier, pair.m.Prefix)).ToArray();
            if (matches.Length != 1) continue;
            var (mod, range) = matches[0];
            result.tiers.TryAdd(group.Key, mod.Tier);
            if (range.Bounds.Length == 1) result.floors[group.Key] = range.Bounds[0][0];
        }
        return result;
    }
}
