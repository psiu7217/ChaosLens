namespace ChaosLens;

// Normalised chaos per item, after filtering and deduplication. Never use a
// chart bin, the first few visible rows, or Trade's total as the price sample.
internal sealed class PriceSample
{
    readonly double[] sorted;
    internal PriceSample(IEnumerable<double> values)
    {
        sorted = values.Order().ToArray();
        if (sorted.Any(n => !double.IsFinite(n) || n <= 0))
            throw new InvalidDataException("Некорректная цена аналога.");
    }

    internal double[] Copy() => [.. sorted];
    internal int Count => sorted.Length;
    internal bool SamePrice => Count > 0 && sorted[^1] <= sorted[0] * (1 + 1e-10);
    internal double At(double fraction) => Quantile(sorted, fraction);
    internal double Low => At(.25);
    internal double Median => At(.50);
    internal double High => At(.75);
    internal int Outlying => sorted.Count(p => p < Median * .8 || p > Median * 1.25);
    internal bool Wide => High / Low > 1.8 || Median / Low > 1.6 || At(.35) > At(.1) * 1.95 ||
        At(.9) > At(.1) * 2;

    internal static double Quantile(double[] ordered, double fraction)
    {
        double index = (ordered.Length - 1) * fraction;
        int n = (int)index;
        return ordered[n] + (ordered[(int)Math.Ceiling(index)] - ordered[n]) * (index - n);
    }

    internal double AskingPrice(bool crafting)
    {
        // Do not interpolate across a large price cliff on crafting bases.
        if (crafting && Count >= 5 && sorted[3] <= sorted[0] * 1.05 && sorted[4] > sorted[3] * 1.5)
            return sorted[3];
        return At(.4);
    }

    internal string Describe()
    {
        if (SamePrice) return "Все лоты по одной цене.";
        if (Num(Low) == Num(High))
            return $"Лотов по одной цене — {sorted.Count(x => Num(x) == Num(Low))} из {Count}.";
        return $"Средние 50% цен — от {Num(Low)} до {Price(High)}.";
    }
}

internal enum PriceSource { Trade, SavedTrade, Model, NameOnly }
internal sealed record SaleAsk(double Chaos, double? Exalted = null);

// An estimate belongs to a single source. The UI, history and cache use
// exactly the same value and sample. Exchange rates have their own units.
internal sealed record ItemEstimate(PriceSource Source, double Chaos, PriceSample Sample,
    string Equivalent = "", Confidence? Confidence = null, SaleAsk? Faster = null);
