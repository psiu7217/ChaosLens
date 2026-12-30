using System.Net;
using System.Net.Http;

namespace ChaosLens;

public record Rate(string Id, double Amount, bool Converted, double Units = 0)
{
    public string Label => Id switch { "chaos" => "ХАОСЫ", "divine" => "DIV", _ => "EX" };
    public static string Format(double value)
    {
        if (value >= 10000) return value.ToString("#,0.##", CultureInfo.InvariantCulture).Replace(',', ' ');
        if (value >= 1) return Num(value);
        return value < 0.0000001 ? "<0.0000001" : value.ToString(value >= .01 ? "0.####" : "0.#######", CultureInfo.InvariantCulture);
    }
}
public sealed record Turnover(double Units, double Paid);
public sealed record RateSample(long End, Rate Rate);
public sealed record ExchangeBook(long End, Dictionary<string, Dictionary<string, Turnover>> Pairs, int Version = 1)
{
    public DateTimeOffset Stamp => DateTimeOffset.FromUnixTimeSeconds(End);
    public string Period => $"{Stamp.AddHours(-1).ToLocalTime():dd.MM  HH:mm}–{Stamp.ToLocalTime():HH:mm}";
    public Turnover? Pair(string from, string to) => Pairs.GetValueOrDefault(from)?.GetValueOrDefault(to);
    public double Ratio(string from, string to) => from == to ? 1 :
        Pair(from, to) is { Units: > 0, Paid: > 0 } p ? p.Paid / p.Units : 0;
}

// GGG publishes volumes for completed UTC hours. Each pair is a different market.
// Do not force a triangle of direct rates to agree or interpret volume as seller count.
public static class Exchange
{
    static readonly string[] Units = ["chaos", "divine", "exalted"];
    static readonly Dictionary<string, string> Items = LoadItems();
    static readonly HashSet<string> Tags = new(Items.Values);
    static Dictionary<string, string> LoadItems()
    {
        using var s = typeof(Exchange).Assembly.GetManifestResourceStream("exchange-map")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(s)!;
    }
    public static bool Handles(Item it) => it.Kind is not ("rare" or "unique") && Tags.Contains(it.Tag);
    static string Id(string path) => Items.GetValueOrDefault(path, "");
    public static ExchangeBook? Parse(string json, long end)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("next_change_id", out var next) || next.GetInt64() != end ||
            !root.TryGetProperty("markets", out var markets)) return null;
        var book = new ExchangeBook(end, new(), 2);
        foreach (var market in markets.EnumerateArray())
        {
            if (market.GetProperty("league").GetString() != League) continue;
            var pair = market.GetProperty("market_pair");
            if (pair.GetArrayLength() != 2) continue;
            string a = pair[0].GetString() ?? "", b = pair[1].GetString() ?? "";
            string left = Id(a), right = Id(b);
            if (left == "" || right == "" || left == right || !Units.Contains(left) && !Units.Contains(right)) continue;
            var volume = market.GetProperty("volume_traded");
            if (!volume.TryGetProperty(a, out var v1) || !volume.TryGetProperty(b, out var v2) ||
                !v1.TryGetInt64(out long n1) || !v2.TryGetInt64(out long n2) || n1 <= 0 || n2 <= 0) continue;
            void Add(string from, string to, long quantity, long cost)
            {
                if (!Units.Contains(to)) return;
                if (!book.Pairs.TryGetValue(from, out var row)) book.Pairs[from] = row = new();
                row[to] = new(quantity, cost);
            }
            Add(left, right, n1, n2);
            Add(right, left, n2, n1);
        }
        return book.Pairs.Count == 0 ? null : book;
    }

    static readonly string Folder = Path.Combine(Home, Slug, "exchange-hours");
    static readonly SemaphoreSlim Gate = new(1, 1);
    static readonly HttpClient Http = new(new HttpClientHandler
    {
        AutomaticDecompression = DecompressionMethods.All,
        UseCookies = false,
        AllowAutoRedirect = false
    })
    { Timeout = TimeSpan.FromSeconds(4), MaxResponseContentBufferSize = 24_000_000 };
    static DateTimeOffset nextTry;
    static ExchangeBook? memory;
    public static long Boundary => DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 3600 * 3600;
    public static ExchangeBook? Latest => memory?.End == Boundary ? memory : Load(Boundary);
    static string FileName(long end) => Path.Combine(Folder, end + ".json");
    static ExchangeBook? Load(long end)
    {
        try
        {
            var file = FileName(end);
            if (!File.Exists(file) || new FileInfo(file).Length > 500000) return null;
            var entry = JsonSerializer.Deserialize<ExchangeBook>(File.ReadAllText(file));
            return entry?.End == end && entry.Pairs is { Count: > 0 } ? entry : null;
        }
        catch { return null; }
    }
    static ExchangeBook? Last(long end)
    {
        for (int i = 1; i <= 72; i++) if (Load(end - 3600 * i) is { } book) return book;
        return null;
    }
    // Reuse observations already made on this PC. Never download missing hours.
    internal static IEnumerable<ExchangeBook> Recent(long end)
    {
        for (int i = 1; i < 6; i++)
            if (Load(end - i * 3600) is { Version: >= 2 } book) yield return book;
    }
    static void Store(ExchangeBook book)
    {
        try
        {
            Save(FileName(book.End), JsonSerializer.Serialize(book));
            foreach (string path in Directory.GetFiles(Folder, "*.json"))
                if (long.TryParse(Path.GetFileNameWithoutExtension(path), out var end) && book.End - end > 72 * 3600)
                    File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    public static async Task<ExchangeBook?> Get(bool offline, CancellationToken cancel)
    {
        await Gate.WaitAsync(cancel);
        try
        {
            var end = Boundary;
            if (memory?.End == end && memory.Version >= 2) return memory;
            var disk = Load(end);
            if (disk?.Version >= 2) return memory = disk;
            if (offline || DateTimeOffset.UtcNow < nextTry) return disk ?? Last(end);
            // Once per completed period, on demand only. Respect a missing/unfinished digest.
            nextTry = DateTimeOffset.UtcNow.AddMinutes(2);
            try
            {
                using var msg = new HttpRequestMessage(HttpMethod.Get, "https://web.poecdn.com/api/currency-exchange/poe2/" + (end - 3600));
                msg.Headers.UserAgent.ParseAdd($"ChaosLens/{AppUpdates.Current} (Windows; on-demand exchange prices)");
                using var response = await Http.SendAsync(msg, cancel);
                if (!response.IsSuccessStatusCode)
                {
                    if (response.Headers.RetryAfter is { } retry)
                        nextTry = retry.Date ?? DateTimeOffset.UtcNow.Add(retry.Delta ?? TimeSpan.FromHours(1));
                    else if ((int)response.StatusCode is >= 400 and < 500) nextTry = DateTimeOffset.FromUnixTimeSeconds(end + 3600);
                    return disk ?? Last(end);
                }
                var book = Parse(await response.Content.ReadAsStringAsync(cancel), end);
                nextTry = DateTimeOffset.FromUnixTimeSeconds(end + 3600);
                if (book == null) return disk ?? Last(end);
                Store(book);
                return memory = book;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { nextTry = default; throw; }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or IOException or InvalidOperationException or FormatException or KeyNotFoundException)
            { return disk ?? Last(end); }
        }
        finally { Gate.Release(); }
    }

    public static Rate[] Rates(string id, ExchangeBook book)
    {
        var rates = new List<Rate>();
        foreach (string target in Units.Where(u => u != id))
        {
            if (book.Pair(id, target) is { Units: > 0, Paid: > 0 } direct)
                rates.Add(new(target, direct.Paid / direct.Units, false, direct.Units));
            else
            {
                // Only use a cross rate when the direct pair had no trading.
                var via = Units.Where(u => u != id && book.Ratio(id, u) > 0 && book.Ratio(u, target) > 0)
                    .OrderByDescending(u => book.Pair(id, u)?.Units).FirstOrDefault();
                if (via != null) rates.Add(new(target, book.Ratio(id, via) * book.Ratio(via, target), true));
            }
        }
        return rates.ToArray();
    }
    public static Rate[] Converted(string id, double primaryValue, Feed feed)
    {
        double PerPrimary(string u) => feed.Json["core"]?["primary"]?.ToString() == u ? 1 : Feed.Read(feed.Json["core"]?["rates"]?[u]);
        double value = Units.Contains(id) && PerPrimary(id) > 0 ? 1 / PerPrimary(id) : primaryValue;
        return Units.Where(u => u != id && PerPrimary(u) > 0).Select(u => new Rate(u, value * PerPrimary(u), true)).ToArray();
    }
    public static string Name(Item it) => it.Category == "UncutSkillGem" && it.Tier > 0 ? it.Name + "  ·  ур. " + it.Tier : it.Name;
    static string PerItem(string id, double n) => id switch
    {
        "chaos" => Price(n),
        "exalted" => Rate.Format(n) + " ex",
        "divine" => Rate.Format(n) + " div",
        _ => Rate.Format(n) + " шт."
    };
    public static string Inverse(string id, Rate[] rates)
    {
        var major = rates.FirstOrDefault(r => r.Id == "divine");
        if (id is "chaos" or "exalted" && major != null) return "1 div  ≈  " + PerItem(id, 1 / major.Amount);
        if (id == "divine") return "";
        var unit = rates.FirstOrDefault(r => r.Id == "exalted" && r.Amount < 1) ?? rates.FirstOrDefault(r => r.Id == "chaos" && r.Amount < 1);
        return unit != null ? (unit.Id == "exalted" ? "1 ex" : "1 хаос") + "  ≈  " + PerItem(id, 1 / unit.Amount) : "";
    }
    public static Quote? QuoteFor(Item it, ExchangeBook book, bool offline = false, bool includeHistory = true)
    {
        if (book.End > Boundary || Boundary - book.End > 72 * 3600) return null;
        var rates = Rates(it.Tag, book);
        if (rates.Length == 0) return null;
        var real = rates.Where(r => !r.Converted).ToArray();
        if (real.Length == 0) return null;
        var q = new Quote
        {
            Name = Name(it),
            Source = "Биржа GGG   ·   " + book.Period,
            Rates = rates,
            Stack = it.Stack,
            ExchangeValue = it.Tag == "chaos" ? 1 : rates.FirstOrDefault(r => r.Id == "chaos")?.Amount,
            Details = Inverse(it.Tag, rates),
            Extra = "Обменяли за час   " + Rate.Format(real.Sum(r => r.Units)) + " шт. в показанных парах",
            Foot = "GGG  ·  средний курс сделок за час",
            Notice = offline ? "ОФЛАЙН  ·  сохранённый час" : book.End < Boundary ? "РЕЗЕРВ  ·  нет новой сводки" : ""
        };
        if (Boundary - book.End >= 4 * 3600) q.Reason = "Старая сводка. Перед обменом проверь курс.";
        else if (real.Sum(r => r.Units) < 10) q.Reason = "За час обменяли мало предметов. Проверь заявки перед обменом.";
        else if (real.Any(r => r.Units < 10)) q.Reason = "В одной из пар мало обменов. Проверь её курс.";
        else if (!Units.Contains(it.Tag))
        {
            var values = real.Select(r => r.Amount * book.Ratio(r.Id, "chaos")).Where(p => p > 0).ToArray();
            if (values.Length > 1 && values.Max() > values.Min() * 1.25) q.Reason = "Курсы в разных парах заметно расходятся. Сравни заявки перед обменом.";
        }
        if (rates.Any(r => r.Converted)) q.Foot += "    ·    * пересчёт";
        if (includeHistory) AttachHistory(q, it.Tag, book, Load);
        q.Hourly = true;
        return q;
    }

    internal static void AttachHistory(Quote q, string id, ExchangeBook book, Func<long, ExchangeBook?> load)
    {
        var history = new List<(string, Rate[])>();
        var samples = new List<RateSample>();
        for (int n = 0; n < 24; n++)
        {
            long end = book.End - 3600 * n;
            var entry = n == 0 ? book : load(end);
            if (entry == null || entry.End != end) continue;
            var direct = Rates(id, entry).Where(r => !r.Converted && double.IsFinite(r.Amount) && r.Amount > 0).ToArray();
            if (direct.Length == 0) continue;
            samples.AddRange(direct.Select(r => new RateSample(end, r)));
            if (history.Count < 6) history.Add((entry.Period, direct));
        }
        q.Hours = history.Count >= 2 ? history.ToArray() : [];
        // Never join different currencies or cross rates into a single series.
        q.History = samples.GroupBy(p => p.Rate.Id)
            .Where(g => g.Count() >= 2 && g.First().End == book.End)
            .OrderByDescending(g => g.Key == "chaos").ThenByDescending(g => g.Count())
            .FirstOrDefault()?.OrderBy(p => p.End).ToArray() ?? [];
    }
}
