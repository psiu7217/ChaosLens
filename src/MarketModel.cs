namespace ChaosLens;

public record Evidence(double Forecast, double[] Neighbours, double ChaosInEx, double DivineInEx,
    DateTimeOffset Stamp, int Total, int Covered, bool Outside, ComparableLot[] Lots);
public sealed class MarketModel
{
    readonly string[] features;
    readonly float[] matrix, prices;
    readonly double[] center, scale, weights, xMean, xScale;
    readonly byte[] trees;
    readonly Dictionary<string, int> columns;
    readonly int[] treeColumns;
    readonly int count, stride, treeCount, treeOffset;
    readonly double low, high, chaos, divine;
    readonly DateTimeOffset stamp;
    public const string Prefix = "assets/models/" + Slug + "/";
    public static string DefaultFile => Path.Combine(AppContext.BaseDirectory, "market.zip");
    public static string UpdateFile => Path.Combine(Home, "market.zip");
    public static string FilePath => File.Exists(UpdateFile) ? UpdateFile : DefaultFile;

    public static MarketModel? Open(string segment, string? path = null)
    {
        if (!Regex.IsMatch(segment, @"^[a-z0-9_-]+$")) return null;
        using var zip = ZipFile.OpenRead(path ?? FilePath);
        if (zip.GetEntry(Prefix + segment + "/model.json") == null) return null;
        return new MarketModel(zip, segment);
    }
    MarketModel(ZipArchive zip, string segment)
    {
        byte[] Read(string file)
        {
            var e = zip.GetEntry(Prefix + segment + "/" + file) ?? throw new InvalidDataException("Нет " + file);
            if (e.Length > 65000000) throw new InvalidDataException();
            byte[] data = new byte[e.Length];
            using var s = e.Open(); s.ReadExactly(data); return data;
        }
        float[] Floats(string file)
        {
            var bytes = Read(file);
            var dst = new float[bytes.Length / 4];
            Buffer.BlockCopy(bytes, 0, dst, 0, bytes.Length);
            return dst;
        }
        using var doc = JsonDocument.Parse(Read("model.json"));
        var k = doc.RootElement.GetProperty("knn"); var x = doc.RootElement.GetProperty("xgb");
        double[] ArrayOf(JsonElement obj, string name) => obj.GetProperty(name).Deserialize<double[]>()!;
        var snapshot = k.GetProperty("training_conversion_snapshot");
        stamp = snapshot.GetProperty("captured_at").GetDateTimeOffset();
        var rates = snapshot.GetProperty("conversions");
        chaos = rates.GetProperty("chaos").GetDouble(); divine = rates.GetProperty("divine").GetDouble();
        features = k.GetProperty("features").Deserialize<string[]>()!;
        stride = features.Length;
        count = k.GetProperty("rows").GetInt32();
        if (rates.GetProperty("league").GetString() != League || chaos <= 0 || divine <= 0 || count is < 1 or > 200000 || stride is < 1 or > 600
            || x.GetProperty("engine").GetString() != "xgb-tree-f32-v1" || !x.GetProperty("log_target").GetBoolean())
            throw new InvalidDataException("Несовместимый набор цен.");
        columns = features.Select((f, i) => (f, i)).ToDictionary(t => t.f, t => t.i);
        treeColumns = x.GetProperty("features").Deserialize<string[]>()!.Select(name => columns[name]).ToArray();
        center = ArrayOf(k, "mean"); scale = ArrayOf(k, "scale"); weights = ArrayOf(k, "sqrt_weights");
        xMean = ArrayOf(x, "mean"); xScale = ArrayOf(x, "scale");
        low = x.GetProperty("clip_low").GetDouble(); high = x.GetProperty("clip_high").GetDouble();
        matrix = Floats("knn.f32"); prices = Floats("prices.f32"); trees = Read("trees.bin");
        treeCount = Int(8); treeOffset = 28 + treeCount * 4;
        if (!trees.AsSpan(0, 8).SequenceEqual("SSXGB001"u8) || Int(12) != treeColumns.Length || treeCount is < 1 or > 5000 ||
           trees.Length != treeOffset + 20L * Int(20) || matrix.Length != count * stride || prices.Length != count ||
           new[] { center, scale, weights }.Any(t => t.Length != stride) || weights.Any(w => w <= 0) || xMean.Length != treeColumns.Length || xScale.Length != treeColumns.Length)
            throw new InvalidDataException("Повреждён набор цен.");
    }
    int Int(int offset) => BitConverter.ToInt32(trees, offset);
    float Float(int offset) => BitConverter.ToSingle(trees, offset);
    double Raw(int row, int i) => Math.Round(matrix[row * stride + i] / weights[i] * scale[i] + center[i], 4);
    double At(int row, string key) => columns.TryGetValue(key, out var i) ? Raw(row, i) : 0;
    // The exported trees use local child indices, scaled float32 comparisons and log(1 + ex).
    double Predict(double[] values)
    {
        Span<float> input = stackalloc float[treeColumns.Length];
        for (int i = 0; i < treeColumns.Length; i++) input[i] = (float)((values[treeColumns[i]] - xMean[i]) / xScale[i]);
        float sum = Float(16);
        for (int i = 0; i < treeCount; i++)
        {
            int start = Int(24 + i * 4), end = Int(28 + i * 4), node = 0;
            for (int depth = 0; ; depth++)
            {
                if (depth > 64 || node < 0 || start + node >= end) throw new InvalidDataException("Повреждено дерево.");
                int p = treeOffset + (start + node) * 20;
                if (Int(p) == -1) { sum += Float(p + 12); break; }
                node = Int(p + (input[Int(p + 8)] < Float(p + 12) ? 0 : 4));
            }
        }
        return Math.Exp(Math.Clamp(sum, low, high)) - 1;
    }
    public (double Price, double Prediction) Control(int row) => (prices[row], Predict(Enumerable.Range(0, stride).Select(i => Raw(row, i)).ToArray()));
    public Evidence Evaluate(Item it, KeyStat[] keys)
    {
        var values = features.Select(f => it.V(f.Replace("+#", "#"))).ToArray();
        var forecast = Predict(values);
        var chosen = keys.Where(s => columns.ContainsKey(s.Key) || s.Key == "ele" && columns.ContainsKey("#% to cold resistance")).ToArray();
        var present = keys.Select(x => x.Key).ToHashSet();
        var other = Enumerable.Range(0, stride).Where(i => !present.Contains(features[i]) &&
            !(present.Contains("ele") && features[i].EndsWith("resistance") && features[i] != Comparison.Chaos) &&
            !(present.Any(p => p.StartsWith("dps_")) && features[i].StartsWith("dps_"))).ToArray();
        var neighbours = new List<(double Distance, int Row)>();
        double Value(int row, string f) => f == "ele" ? At(row, "#% to fire resistance") + At(row, "#% to cold resistance")
            + At(row, "#% to lightning resistance") + 3 * At(row, "#% to all elemental resistances") : At(row, f);
        double Target(KeyStat s) => s.Key == "ele" ? it.PermanentEle : it.V(s.Key);
        double[] maxima = new double[chosen.Length];
        // Require the two strongest rolls, allow some give on the remaining ones.
        // Penalise extra affixes instead of insisting that every line must match.
        for (int r = 0; r < count; r++)
        {
            if (!(prices[r] > 0 && float.IsFinite(prices[r]))) continue;
            double loss = 0; bool accept = true;
            for (int j = 0; j < chosen.Length; j++)
            {
                var s = chosen[j]; double target = Target(s), v = Value(r, s.Key);
                maxima[j] = Math.Max(maxima[j], v);
                double delta = (v - target) / Math.Max(target, 1);
                if (s.Exact && Math.Abs(target - v) > .01 || j < 2 && (delta < -.27 || delta > .42) || j >= 2 && delta < -.57) accept = false;
                loss += Math.Min(2, delta * delta) * (j < 2 ? 3 : 1.6);
            }
            if (!accept || loss > .9 || chosen.Length < 2) continue;
            foreach (int i in other)
            {
                double d = (matrix[r * stride + i] / weights[i] - (values[i] - center[i]) / scale[i]);
                loss += Math.Min(5, d * d) * (values[i] > 0 ? .031 : .013);
            }
            neighbours.Add((loss, r));
        }
        // A similar roll on a much stronger item is not a comparable asking price.
        // Break ties with the model's evaluation of the candidate's OTHER properties,
        // never with its observed price. This keeps unusually cheap/bad deals visible.
        var best = neighbours.OrderBy(n => n.Distance)
            .DistinctBy(n => string.Join('|', chosen.Select(s => Value(n.Row, s.Key))) + "|" + prices[n.Row])
            .Take(96).Select(n => (n.Row, n.Distance, Ratio: Math.Abs(Math.Log(Control(n.Row).Prediction / forecast))))
            .Where(n => n.Ratio < Math.Log(3))
            .OrderBy(n => n.Distance + .45 * n.Ratio).Take(24).ToArray();
        bool outside = chosen.Select((s, i) => Target(s) > maxima[i] * 1.03).Any(b => b);
        var examples = best.Take(4).Select(n => new ComparableLot(Num(prices[n.Row]) + " ex",
            keys.Select(s => chosen.Contains(s) ? (double?)Value(n.Row, s.Key) : null).ToArray(), SnapshotEx: prices[n.Row])).ToArray();
        return new(forecast, best.Select(n => (double)prices[n.Row]).Order().ToArray(), chaos, divine, stamp, count, chosen.Length, outside, examples);
    }
}
