namespace ChaosLens;

internal sealed record PriceBin(int Index, int Count, double Low, double High)
{
    internal string Label => Low == High ? Price(Low) : Num(Low) + " – " + Price(High);
}

internal sealed record PriceDistribution(PriceBin[] Bins, int Count, double Low, double High, double Estimate, int Marker)
{
    internal const int Slots = 27;

    internal static PriceDistribution? Create(double[] data, double? estimate)
    {
        if (estimate is not > 0 || !double.IsFinite(estimate.Value)) return null;
        var valid = data.Where(p => double.IsFinite(p) && p > 0).ToArray();
        if (valid.Length < 3) return null;
        double low = Math.Min(valid.Min(), estimate.Value), high = Math.Max(valid.Max(), estimate.Value);
        double min = Math.Log(low), max = Math.Log(high);
        if (max - min < .1) { min -= .08; max += .08; }
        int Bin(double p) => (int)Math.Clamp(Math.Round((Math.Log(p) - min) / (max - min) * (Slots - 1)), 0, Slots - 1);
        var bins = valid.GroupBy(Bin).OrderBy(g => g.Key)
            .Select(g => new PriceBin(g.Key, g.Count(), g.Min(), g.Max())).ToArray();
        return new(bins, valid.Length, Math.Exp(min), Math.Exp(max), estimate.Value, Bin(estimate.Value));
    }

    internal PriceBin Nearest(double fraction) =>
        Bins.MinBy(b => Math.Abs(b.Index + .5 - fraction * Slots))!;
}
