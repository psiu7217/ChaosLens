using System.Net;
using System.Net.Http;
using System.Security.Cryptography;

namespace ChaosLens;

public record Feed(JsonObject Json, DateTimeOffset Stamp)
{
    public double Chaos => Json["core"]?["primary"]?.ToString() == "chaos" ? 1 : Read(Json["core"]?["rates"]?["chaos"]);
    public double Ex => Json["core"]?["primary"]?.ToString() == "exalted" ? 1 : Read(Json["core"]?["rates"]?["exalted"]);
    public static double Read(JsonNode? n) => Number(n?.ToString() ?? "");
    public IEnumerable<JsonNode> Lines => Json["lines"]!.AsArray().OfType<JsonNode>();
    public TimeSpan Age => DateTimeOffset.UtcNow - Stamp;
}
public static class Feeds
{
    static readonly HttpClient Http = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
    {
        Timeout = TimeSpan.FromSeconds(110),
        MaxResponseContentBufferSize = 85_000_000
    };
    static readonly SemaphoreSlim Gate = new(1, 1);
    static readonly Dictionary<string, DateTimeOffset> Retry = new();
    static readonly string Root = Path.Combine(Home, Slug);
    static Feeds() { Http.DefaultRequestHeaders.UserAgent.ParseAdd($"ChaosLens/{AppUpdates.Current} (personal Windows price checker; local operator)"); }
    public static string? Category(Item i)
    {
        if (i.Kind == "unique") return i.Category switch
        {
            "Belt" or "Ring" or "Amulet" => "UniqueAccessories",
            "Flask" => "UniqueFlasks",
            "Charm" => "UniqueCharms",
            "Jewel" => "UniqueJewels",
            "Relic" => "UniqueSanctumRelics",
            "TowerAugment" => "UniqueTablets",
            "Helmet" or "Body Armour" or "Boots" or "Gloves" or "Shield" or "Targe" or "CrestShield" or "Buckler" or "Focus" => "UniqueArmours",
            _ => "UniqueWeapons"
        };
        var s = Clean(i.English);
        if (i.Category == "UncutSkillGem" || s.StartsWith("uncut ")) return "UncutGems";
        if (i.Category == "Omen" || s.StartsWith("omen of ")) return "Ritual";
        if (s.Contains("essence of ")) return "Essences";
        if (s.Contains("soul core")) return "SoulCores";
        if (s.Contains("catalyst") || s.Contains("breach splinter")) return "Breach";
        if (s.StartsWith("liquid ")) return "Delirium";
        if (s.Contains("rune ") || s.EndsWith(" rune")) return "Runes";
        if (s.Contains("idol of")) return "Idols";
        if (s.Contains("forgemark") || s.Contains("bloodmark")) return "Forgemarks";
        if (i.Category is "PinnacleKey" or "MapFragment" or "Breachstone") return "Fragments";
        if (i.Category == "Support Skill Gem") return "LineageSupportGems";
        if (i.Category == "Currency" || i.Tag != "" || i.Kind == "other") return "Currency";
        return null;
    }
    static Feed? Load(string path)
    {
        try
        {
            var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            return json["lines"] is JsonArray { Count: > 0 } ? new Feed(json, File.GetLastWriteTimeUtc(path)) : null;
        }
        catch { return null; }
    }
    // At most one observation per day and category for two weeks. No copied items or accounts.
    static void Archive(string type, Feed data)
    {
        string folder = Path.Combine(Root, "history", type);
        string day = data.Stamp.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string path = Path.Combine(folder, day + ".json");
        if (File.Exists(path)) return;
        var quotes = new Dictionary<string, double>();
        foreach (var line in data.Lines)
        {
            double price = Feed.Read(line["primaryValue"]) * data.Chaos;
            string key = (line["detailsId"] ?? line["id"])?.ToString() ?? "";
            if (key != "" && price > 0) quotes[key] = Math.Round(price, 7);
        }
        Save(path, JsonSerializer.Serialize(quotes));
        foreach (string old in Directory.GetFiles(folder, "????-??-??.json").OrderDescending().Skip(14))
            if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(old), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) File.Delete(old);
    }
    public static (string Date, double Price)[] History(string type, JsonNode row)
    {
        try
        {
            string folder = Path.Combine(Root, "history", type);
            string key = (row["detailsId"] ?? row["id"])?.ToString() ?? "";
            var history = new List<(string, double)>();
            if (Directory.Exists(folder))
                foreach (string file in Directory.GetFiles(folder, "????-??-??.json").OrderDescending().Take(5))
                {
                    using var data = JsonDocument.Parse(File.ReadAllText(file));
                    if (data.RootElement.TryGetProperty(key, out var p)) history.Add((Path.GetFileNameWithoutExtension(file), p.GetDouble()));
                }
            return history.ToArray();
        }
        catch { return []; }
    }
    public static async Task<Feed?> Get(string type, bool offline = false, int cacheMinutes = 10)
    {
        await Gate.WaitAsync();
        try
        {
            string path = Path.Combine(Root, type + ".json");
            var old = Load(path);
            if (old != null) try { Archive(type, old); } catch { }
            if (offline || old?.Age.TotalMinutes < (type.StartsWith("Unique") ? 60 : cacheMinutes) || Retry.GetValueOrDefault(type) > DateTimeOffset.UtcNow) return old;
            string route = type.StartsWith("Unique") ? "stash/current/item" : "exchange/current";
            var url = "https://poe.ninja/poe2/api/economy/" + route + "/overview?league=" + Uri.EscapeDataString(League) + "&type=" + type;
            try
            {
                using var msg = new HttpRequestMessage(HttpMethod.Get, url);
                if (old != null && File.Exists(path + ".etag")) msg.Headers.IfNoneMatch.ParseAdd(File.ReadAllText(path + ".etag"));
                using var timeout = new CancellationTokenSource(3500);
                using var reply = await Http.SendAsync(msg, timeout.Token);
                if (reply.StatusCode == HttpStatusCode.NotModified && old != null)
                {
                    File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
                    return old with { Stamp = DateTimeOffset.UtcNow };
                }
                if (!reply.IsSuccessStatusCode)
                {
                    Retry[type] = DateTimeOffset.UtcNow + (reply.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(15)); return old;
                }
                var raw = await reply.Content.ReadAsStringAsync(timeout.Token);
                var feed = new Feed(JsonNode.Parse(raw)!.AsObject(), DateTimeOffset.UtcNow);
                if (feed.Chaos <= 0 || !feed.Lines.Any()) return old;
                Save(path, raw);
                try { Archive(type, feed); } catch { }
                if (reply.Headers.ETag != null) Save(path + ".etag", reply.Headers.ETag.ToString());
                else if (File.Exists(path + ".etag")) File.Delete(path + ".etag");
                return feed;
            }
            catch { Retry[type] = DateTimeOffset.UtcNow.AddMinutes(5); return old; }
        }
        finally { Gate.Release(); }
    }

    static readonly SemaphoreSlim UpdateGate = new(1, 1);
    public static async Task<string> Update()
    {
        if (!await UpdateGate.WaitAsync(0)) return "Уже обновляется";
        string tmp = MarketModel.UpdateFile + ".part";
        try
        {
            Directory.CreateDirectory(Home);
            var manifest = JsonNode.Parse(await Http.GetStringAsync("https://raw.githubusercontent.com/rheinze08/StashSage/main/docs/update-manifest.json"))!;
            var pack = manifest["mobile_pack"]!;
            string url = pack["url"]!.ToString(), hash = pack["sha256"]!.ToString();
            if (!Regex.IsMatch(url, @"^https://github\.com/rheinze08/StashSage/releases/download/[\w.-]+/stashsage-mobile-pack-[\w.-]+\.zip$") ||
                pack["size"]!.GetValue<long>() > 85_000_000) throw new InvalidDataException();
            if (File.Exists(MarketModel.FilePath))
            {
                using var f = File.OpenRead(MarketModel.FilePath);
                if (Convert.ToHexStringLower(await SHA256.HashDataAsync(f)) == hash) return "Последняя версия уже установлена";
            }
            byte[] data = await Http.GetByteArrayAsync(url);
            if (Convert.ToHexStringLower(SHA256.HashData(data)) != hash) throw new InvalidDataException();
            await File.WriteAllBytesAsync(tmp, data);
            using (var zip = ZipFile.OpenRead(tmp))
            {
                if (zip.Entries.Sum(e => e.Length) > 900_000_000 || zip.Entries.Count > 900 || zip.GetEntry(MarketModel.Prefix + "ring/model.json") == null)
                    return "Набор для другой лиги. Сохранена текущая версия.";
                foreach (string cat in new[] { "ring", "amulet", "boots_ar_only", "sword_two_hand_sword" })
                    if (MarketModel.Open(cat, tmp)?.Control(0).Prediction is not > 0) throw new InvalidDataException();
            }
            File.Move(tmp, MarketModel.UpdateFile, true);
            return "База редких вещей обновлена";
        }
        catch { return "Обновление недоступно. Сохранена текущая база."; }
        finally { UpdateGate.Release(); }
    }
}
