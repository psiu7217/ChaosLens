using System.Net;
using System.Net.Http;

namespace ChaosLens;

// Manual item lookup using the search + fetch flow published by Exiled Exchange 2.
// No account session, background searches, HTML scraping, or retry on refusal.
public sealed record Listing(string Seller, double Amount, string Currency, DateTimeOffset Indexed, string Base, double[] Rolls)
{
    public int Level { get; init; }
    public string Advantage { get; init; } = "";
    internal double? Fit { get; init; }
    internal bool Direct { get; init; }
}
public sealed record SearchPage(string Id, int Total, string[] Ids, KeyStat[]? Broadened = null)
{
    internal TradeProblem? Problem { get; init; }
}
public sealed class TradeUnavailable(string reason) : Exception(reason)
{
    public string SearchUrl { get; set; } = "";
    public string Evidence { get; init; } = "";
    internal TradeProblem? Problem { get; init; }
}

public sealed class TradeClient
{
    const string Root = "https://www.pathofexile.com/api/trade2/";
    readonly HttpClient http;
    readonly SemaphoreSlim gate = new(1, 1);
    readonly Dictionary<string, (DateTimeOffset Until, string Title)> resume = new();
    readonly Dictionary<string, string> policy = new();
    readonly Dictionary<string, Queue<DateTimeOffset>> history = new();
    bool reserveSearch;
    readonly Func<DateTimeOffset> clock;
    readonly string? pauseFolder;
    public TradeClient(HttpMessageHandler? handler = null, Func<DateTimeOffset>? now = null)
        : this(handler, now, handler == null ? Home : null) { }
    internal TradeClient(HttpMessageHandler? handler, Func<DateTimeOffset>? now, string? pauseFolder)
    {
        this.pauseFolder = pauseFolder;
        clock = now ?? (() => DateTimeOffset.UtcNow);
        http = new HttpClient(handler ?? new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = false,
            AllowAutoRedirect = false
        })
        { MaxResponseContentBufferSize = 3_000_000, Timeout = TimeSpan.FromSeconds(7) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"ChaosLens/{AppUpdates.Current} (Windows; on-demand item comparison)");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    }
    // A server pause still applies after restarting the overlay or changing version.
    // Only the expiration time is shared, never an item or account identifier.
    void RestorePause(string bucket)
    {
        if (pauseFolder == null) return;
        try
        {
            string path = Path.Combine(pauseFolder, $"trade-pause-{bucket}.txt");
            if (File.Exists(path) && new FileInfo(path).Length < 64 &&
                DateTimeOffset.TryParseExact(File.ReadAllText(path), "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end) &&
                end > resume.GetValueOrDefault(bucket).Until && end <= clock().AddDays(1))
                resume[bucket] = (end, TradeProblem.Unavailable);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    void WaitUntil(string bucket, double seconds, bool serverLimit = false, string title = TradeProblem.Limit)
    {
        var time = clock().AddSeconds(Math.Clamp(seconds, 0, 86400));
        if (time <= resume.GetValueOrDefault(bucket).Until) return;
        resume[bucket] = (time, title);
        if (pauseFolder == null || !serverLimit) return;
        RestorePause(bucket);
        if (time != resume[bucket].Until) return;
        try { Save(Path.Combine(pauseFolder, $"trade-pause-{bucket}.txt"), time.ToString("O", CultureInfo.InvariantCulture)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
    public void Observe(string bucket, HttpResponseMessage response)
    {
        var headers = response.Headers;
        string Read(string name) => headers.TryGetValues(name, out var values) ? string.Join(",", values) : "";
        string group = Read("X-Rate-Limit-Policy");
        if (group != "") policy[bucket] = "policy:" + group;
        var retry = headers.RetryAfter;
        double pause = retry?.Delta?.TotalSeconds ?? (retry?.Date - clock())?.TotalSeconds ?? 0;
        if (pause > 0 || response.StatusCode == HttpStatusCode.TooManyRequests)
            WaitUntil("all", pause > 0 ? pause + 1 : 60, serverLimit: true, title: response.StatusCode switch
            {
                HttpStatusCode.TooManyRequests => TradeProblem.Limit,
                HttpStatusCode.GatewayTimeout or HttpStatusCode.RequestTimeout => TradeProblem.Timeout,
                _ => TradeProblem.Unavailable
            });
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
            WaitUntil("all", 300, serverLimit: true, title: "Trade ограничил доступ");
        if (bucket == "search") reserveSearch = false;
        foreach (var rule in Read("X-Rate-Limit-Rules").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var key = "X-Rate-Limit-" + rule;
            var bounds = Read(key).Split(',');
            var states = Read(key + "-State").Split(',');
            for (int j = 0; j < Math.Min(bounds.Length, states.Length); j++)
            {
                var limit = bounds[j].Split(':').Select(Number).ToArray();
                var status = states[j].Split(':').Select(Number).ToArray();
                if (limit.Length != 3 || status.Length != 3 || limit[0] <= 0 || limit[1] <= 0) continue;
                if (status[2] > 0) WaitUntil("all", status[2] + 1, serverLimit: true);
                // Reserve the last calls for the user's next F3, including
                // traffic counted by Trade from other clients on the same IP.
                if (bucket == "search" && status[0] >= limit[0] * .80)
                    reserveSearch = true;
                if (status[0] >= limit[0])
                {
                    // With no timestamps for other apps, use the whole period conservatively.
                    double remaining = limit[1];
                    if (history.TryGetValue(bucket, out var stamps))
                    {
                        var window = stamps.Where(d => (clock() - d).TotalSeconds < limit[1]).ToArray();
                        if (window.Length >= limit[0]) remaining -= (clock() - window[0]).TotalSeconds;
                    }
                    WaitUntil(bucket, remaining + 1, serverLimit: true);
                    if (group != "") WaitUntil("policy:" + group, remaining + 1);
                }
            }
        }
    }
    void CheckLimit(string bucket, bool both = false)
    {
        RestorePause("all");
        var wait = resume.GetValueOrDefault("all");
        void Include(string key)
        {
            RestorePause(key);
            if (resume.TryGetValue(key, out var entry) && entry.Until > wait.Until) wait = entry;
            if (policy.TryGetValue(key, out var group) && resume.TryGetValue(group, out entry) &&
                entry.Until > wait.Until) wait = entry;
        }
        Include(bucket);
        if (both) Include(bucket == "search" ? "fetch" : "search");
        if (wait.Until > clock())
            throw new TradeUnavailable(wait.Title) { Problem = new(wait.Title, wait.Until) };
    }
    async Task<JsonObject> Send(string bucket, HttpRequestMessage request, CancellationToken cancel)
    {
        using (request)
        {
            cancel.ThrowIfCancellationRequested();
            CheckLimit(bucket);
            if (!history.TryGetValue(bucket, out var h)) history[bucket] = h = new();
            while (h.Count > 0 && clock() - h.Peek() > TimeSpan.FromHours(6)) h.Dequeue();
            h.Enqueue(clock());
            WaitUntil(bucket, bucket == "search" ? 2 : .5, title: "Пауза между запросами");
            using var response = await http.SendAsync(request, cancel);
            Observe(bucket, response);
            int code = (int)response.StatusCode;
            if (code is 429 or 401 or 403 || !response.IsSuccessStatusCode && response.Headers.RetryAfter != null)
                CheckLimit(bucket, both: true);
            if (!response.IsSuccessStatusCode)
            {
                if (code is 408 or 504)
                    throw new TradeUnavailable(TradeProblem.Timeout) { Problem = new(TradeProblem.Timeout) };
                if (code >= 500)
                    throw new TradeUnavailable(TradeProblem.Unavailable) { Problem = new(TradeProblem.Unavailable) };
                string message = code switch
                {
                    400 or 422 when (await response.Content.ReadAsStringAsync(cancel)).Contains("Query is too complex", StringComparison.OrdinalIgnoreCase)
                        => "Trade отклонил слишком сложный поиск",
                    400 or 422 => "Trade отклонил фильтр",
                    _ => "Trade · HTTP " + code
                };
                if (code is >= 400 and < 500)
                {
                    WaitUntil(bucket, 30, title: message);
                    CheckLimit(bucket, both: true);
                }
                throw new TradeUnavailable(message);
            }
            if (response.Content.Headers.ContentType?.MediaType != "application/json")
            {
                WaitUntil("all", 120, title: "Trade запросил проверку");
                CheckLimit(bucket, both: true);
                throw new TradeUnavailable("Trade запросил проверку");
            }
            var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancel)) as JsonObject;
            if (json == null || json["error"] != null || json["result"] is not JsonArray)
                throw new TradeUnavailable("Изменился формат Trade");
            return json;
        }
    }
    static bool Token(string? s) => s is { Length: > 0 and <= 4096 } && Regex.IsMatch(s, @"\A[a-zA-Z0-9_=-]+\z");
    async Task<SearchPage> Search(JsonObject query, CancellationToken cancel)
    {
        var msg = new HttpRequestMessage(HttpMethod.Post, Root + "search/poe2/" + Uri.EscapeDataString(League))
        {
            Content = new StringContent(JsonSerializer.Serialize(new { query, sort = new { price = "asc" } }), Encoding.UTF8, "application/json")
        };
        var json = await Send("search", msg, cancel);
        string id = json["id"]?.ToString() ?? "";
        if (!Token(id)) throw new TradeUnavailable("Нет номера поиска Trade");
        var ids = json["result"]!.AsArray().Select(n => n?.ToString() ?? "").Where(s => s.Length <= 128 && Token(s)).Distinct().Take(10).ToArray();
        return new SearchPage(id, (int)Feed.Read(json["total"]), ids);
    }
    public async Task<(SearchPage Page, List<Listing> Offers)> Lookup(Item item, KeyStat[] stats, JsonObject query, CancellationToken cancel)
    {
        if (!await gate.WaitAsync(0, cancel)) throw new TradeUnavailable("Идёт другой поиск");
        try
        {
            CheckLimit("fetch", both: true);
            var page = await Search(query, cancel);
            var originalIds = page.Ids;
            if (page.Ids.Length >= 3 || Comparison.Variant(item) && page.Ids.Length > 0)
            {
                var full = await Fetch(page, item, stats, cancel);
                if (!BuildValue.Equipment(item) || Usable(full) >= 3) return (page, full);
                // One more page at most after a fetch. Keep the original result
                // if the fallback adds no independent, recent comparables.
                try
                {
                    var step = SearchPlan.Wider(item, stats, query).FirstOrDefault();
                    if (step != null && await ReadyForWider(cancel))
                    {
                        var next = await Search(step.Query, cancel);
                        if (next.Ids.Length >= 3 && !next.Ids.SequenceEqual(page.Ids))
                        {
                            var other = await Fetch(next, item, step.Keys, cancel, originalIds);
                            // A cheaper top ten can displace a valid original listing. Keep
                            // independent sellers from both pages only when the columns
                            // match and every original roll still satisfies the wider query.
                            if (item.Fractured && stats.Select(k => k.TradeId).SequenceEqual(step.Keys.Select(k => k.TradeId)))
                            {
                                foreach (var original in full)
                                    if (!other.Any(o => string.Equals(o.Seller, original.Seller, StringComparison.OrdinalIgnoreCase)) &&
                                        step.Keys.Select((k, j) => original.Rolls[j] >= Comparison.Minimum(k) &&
                                            !(original.Rolls[j] > k.SearchCeiling)).All(x => x))
                                        other.Add(original with { Direct = true });
                            }
                            if (Usable(other) > Usable(full)) return (next with { Broadened = step.Keys }, other);
                        }
                    }
                }
                // Keep the original offers if a wider lookup fails, but
                // surface a server pause even when we have partial results.
                catch (TradeUnavailable e) when (full.Count > 0) { page = page with { Problem = e.Problem }; }
                catch (HttpRequestException) when (full.Count > 0) { page = page with { Problem = new(TradeProblem.Connection) }; }
                return (page, full);
            }
            // Pick the most specific viable search before fetching any rows.
            foreach (var step in SearchPlan.Wider(item, stats, query))
            {
                if (!await ReadyForWider(cancel)) break;
                var next = await Search(step.Query, cancel);
                if (next.Ids.Length <= page.Ids.Length) continue;
                page = next with { Broadened = step.Keys };
                if (page.Ids.Length >= 3) break;
            }
            return (page, await Fetch(page, item, page.Broadened ?? stats, cancel,
                page.Broadened != null ? originalIds : null));
        }
        finally { gate.Release(); }
    }

    int Usable(IEnumerable<Listing> offers) => offers.Where(l => l.Advantage == "" &&
        l.Indexed >= clock().AddDays(-7) && l.Indexed <= clock().AddMinutes(5))
        .DistinctBy(l => l.Seller, StringComparer.OrdinalIgnoreCase).Count();

    async Task<bool> ReadyForWider(CancellationToken cancel)
    {
        if (reserveSearch) return false;
        var next = resume.GetValueOrDefault("search").Until - clock();
        if (next.TotalSeconds > 2.1 || resume.GetValueOrDefault("all").Until > clock()) return false;
        if (next.TotalMilliseconds > 0) await Task.Delay(next + TimeSpan.FromMilliseconds(20), cancel);
        return true;
    }

    async Task<List<Listing>> Fetch(SearchPage page, Item item, KeyStat[] stats, CancellationToken cancel, string[]? original = null)
    {
        var results = new List<Listing>();
        if (page.Ids.Length == 0) return results;
        var msg = new HttpRequestMessage(HttpMethod.Get, Root + "fetch/" + string.Join(',', page.Ids) +
            "?query=" + Uri.EscapeDataString(page.Id) + "&realm=poe2");
        var json = await Send("fetch", msg, cancel);
        foreach (var row in json["result"]!.AsArray().OfType<JsonObject>())
        {
            string id = row["id"]?.ToString() ?? "";
            if (page.Ids.Contains(id) && Parse(row, item, stats, relaxed: original != null) is Listing listing)
                results.Add(listing with { Direct = original?.Contains(id) == true });
        }
        return results;
    }

    static int? AffixCount(JsonObject data, char? side = null)
    {
        // Anonymous responses nest the same named hybrid under both lines.
        // Include crafted suffixes, even if they have no explicit hash.
        if (data["explicitMods"] is not JsonArray { Count: > 0 }) return null;
        var names = new HashSet<string>();
        foreach (var group in new[] { "explicitMods", "craftedMods", "fracturedMods", "desecratedMods" })
        {
            if (data[group] is not JsonArray entries) continue;
            foreach (var entry in entries)
            {
                if (entry is not JsonObject line || line["mods"] is not JsonArray { Count: > 0 } mods) return null;
                foreach (var mod in mods)
                {
                    if (mod is not JsonObject info || info["name"]?.ToString() is not { Length: > 0 } name) return null;
                    if (side.HasValue)
                    {
                        string tier = info["tier"]?.ToString() ?? "";
                        if (tier.Length < 2 || tier[0] is not ('S' or 'P')) return null;
                        if (tier[0] != side) continue;
                    }
                    names.Add(name);
                }
            }
        }
        return names.Count;
    }

    static double[]? Rolls(JsonObject data, KeyStat[] stats, Item target, out string advantage, out double? fit)
    {
        advantage = "";
        fit = null;
        if (stats.Length == 0 && !target.IsWaystone) return [];
        // Trade descriptions carry formatting links such as [Resistances|Cold Resistance].
        var lines = new List<string>();
        int? uses = null;
        foreach (var key in new[] { "explicitMods", "implicitMods", "runeMods", "fracturedMods", "desecratedMods", "craftedMods", "enchantMods" })
        {
            if (data[key] is not JsonArray mods) continue;
            if (key == "implicitMods" && target.Category == "TowerAugment")
                foreach (var mod in mods)
                    uses ??= Crafting.TabletUses((mod is JsonObject ? mod["description"] : mod)?.ToString() ?? "");
            if ((target.CraftBase || target.IsWaystone || target.Kind == "unique") && key is "implicitMods" or "runeMods" or "enchantMods") continue;
            foreach (var mod in mods)
            {
                var text = mod is JsonObject ? mod["description"]?.ToString() : mod?.ToString();
                if (string.IsNullOrWhiteSpace(text)) continue;
                // Trade 2 also nests fractured stats inside explicitMods.
                string domain = mod is JsonObject entry ? entry["domain"]?.ToString() ?? "" : "";
                bool fracture = key == "fracturedMods" || domain == "fractured" ||
                    mod is JsonObject info && (info["flags"] is JsonObject flags && flags["fractured"]?.GetValue<bool>() == true ||
                        info["hash"]?.ToString().StartsWith("stat.fractured.") == true);
                string tag = key == "runeMods" || domain == "rune" ? " (rune)" : fracture ? " (fractured)" :
                    key == "implicitMods" ? " (implicit)" : key == "enchantMods" ? " (enchant)" : "";
                lines.Add(Regex.Replace(text, @"\[(?:[^\[\]|]*\|)?([^\[\]]+)\]", "$1") + tag);
            }
        }
        var other = Item.Parse("Item Class: Equipment\nRarity: Rare\nComparable\n" + data["baseType"] +
            "\n--------\nItem Level: " + Feed.Read(data["ilvl"]) + "\n--------\n" + string.Join('\n', lines));
        bool byDamage = Comparison.ByDamage(stats);
        bool defence = Crafting.DefenceWithLight(target);
        bool equipment = BuildValue.Equipment(target);
        bool casterAccessory = Comparison.CasterAccessory(target);
        if (equipment && target.Fractured && !other.Fractured) return null;
        if (equipment || defence) advantage = Comparison.Advantage(target, other);
        if (equipment && target.Explicit.Any(p => BuildValue.Anchor(p.Key) &&
            other.Explicit.GetValueOrDefault(p.Key) < p.Value)) return null;
        // A rare name changes with the client language. Match the entire set of
        // explicit rolls, base and level before excluding a possible self-listing.
        if ((Comparison.OpenShield(target) || equipment && target.Fractured && target.Explicit.Count >= 4 &&
            target.Fractures.Count > 0 && target.Fractures.All(p => other.Fractures.GetValueOrDefault(p.Key) == p.Value)) &&
            data["baseType"]?.ToString() == target.BaseEn &&
            Feed.Read(data["ilvl"]) == target.Level && other.ExplicitLines == target.ExplicitLines &&
            target.Explicit.All(p => other.Explicit.GetValueOrDefault(p.Key) == p.Value)) return null;
        var extended = data["extended"] as JsonObject;
        var properties = new Dictionary<string, double>();
        if (data["properties"] is JsonArray props)
        {
            foreach (var prop in props.OfType<JsonObject>())
            {
                if (prop["values"] is not JsonArray { Count: > 0 } vals || vals[0] is not JsonArray { Count: > 0 } pair) continue;
                string label = Clean(Regex.Replace(prop["name"]?.ToString() ?? "", @"\[(?:[^\[\]|]*\|)?([^\[\]]+)\]", "$1"));
                if (target.IsWaystone)
                {
                    string property = Waystones.Property(label);
                    if (property != "") other.Values[property] = Number(pair[0]?.ToString()?.TrimEnd('%') ?? "");
                    continue;
                }
                string id = label switch
                {
                    "attacks per second" => "aps",
                    "critical hit chance" or "critical strike chance" => "crit",
                    "armour" => "ar",
                    "evasion rating" => "ev",
                    "energy shield" => "es",
                    "block chance" => "block",
                    "quality" => "quality",
                    "spirit" => "spirit",
                    _ => ""
                };
                if (id != "") properties[id] = Number(pair[0]?.ToString()?.TrimEnd('%') ?? "");
            }
        }
        if (target.IsWaystone) return Waystones.Rolls(target, stats, other);
        var values = new double[stats.Length];
        for (int j = 0; j < stats.Length; j++)
        {
            var stat = stats[j];
            if (stat.TradeId is Comparison.EmptyPrefixes or Comparison.EmptySuffixes)
            {
                bool prefix = stat.TradeId == Comparison.EmptyPrefixes;
                int? open = AffixCount(data, prefix ? 'P' : 'S') is int used ? 3 - used :
                    prefix ? other.Layout.Prefixes : other.Layout.Suffixes;
                if (open == null || open < stat.Roll) return null;
                values[j] = open.Value;
                continue;
            }
            if (stat.TradeId == Comparison.EmptyMods)
            {
                if (byDamage && AffixCount(data) is int count)
                {
                    if (6 - count < stat.Roll) return null;
                    values[j] = 6 - count;
                }
                else if (extended?["mods"]?["explicit"] is JsonArray { Count: > 0 } mods)
                {
                    if (6 - mods.Count < stat.Roll) return null;
                    values[j] = 6 - mods.Count;
                }
                else if (other.Layout.Free is int free)
                {
                    if (free < stat.Roll) return null;
                    values[j] = free;
                }
                continue;
            }
            if (stat.TradeId == "@ilvl") { values[j] = Feed.Read(data["ilvl"]); continue; }
            if (stat.Key == Crafting.Uses)
            {
                if (uses != stat.Roll) return null;
                values[j] = stat.Roll;
                continue;
            }
            if (stat.TradeId == "@rune_sockets" && data["sockets"] is JsonArray sockets) { values[j] = sockets.Count; continue; }
            values[j] = stat.TradeId.StartsWith('@') ? Feed.Read(extended?[stat.TradeId[1..]]) : Comparison.TradeValue(other, stat);
            if (values[j] == 0 && stat.TradeId.StartsWith('@'))
            {
                values[j] = properties.GetValueOrDefault(stat.TradeId[1..]);
                if (stat.TradeId == "@ar" && target.Category is "Shield" or "Body Armour" && target.Kind == "rare")
                    values[j] = Math.Round(Comparison.AtQuality(values[j], properties.GetValueOrDefault("quality")));
            }
            // Pseudo filters may include removable runes on the returned
            // item. Recheck mandatory rolls using the same basis as the target.
            if ((byDamage || stat.Fractured || equipment && !stat.Secondary &&
                (target.Fractured || stat.Key is "ele" or Comparison.Chaos or Comparison.LifeRegen) ||
                Comparison.RareAmulet(target) && !stat.Secondary ||
                casterAccessory && (Comparison.SpellRoll(stat.Key) || stat.Key == Comparison.ManaRegen) ||
                defence && !stat.Secondary || stat.TradeId == "@quality" || Crafting.VerifyRolls(target)) &&
                (values[j] < Comparison.Minimum(stat) || values[j] > stat.SearchCeiling)) return null;
            if (equipment && target.Fractured && advantage == "" && stat.TradeId is "@ar" or "@es" or "@ev" &&
                values[j] > stat.Roll * 1.25)
                advantage = stat.Label + " " + Num(values[j]);
        }
        if (equipment && !Comparison.BaseOnly(target, stats) || defence)
            fit = MarketFit.Compare(target, other, stats, values);
        return values;
    }
    public static Listing? Parse(JsonObject row, Item target, KeyStat[] stats, bool relaxed = false)
    {
        if (row["gone"]?.GetValue<bool>() == true || row["item"] is not JsonObject data ||
           row["listing"] is not JsonObject listing || listing["price"] is not JsonObject price) return null;
        if (data["league"]?.ToString() != League ||
           (target.Kind == "gem" ? !RuneGems.Matches(target, data) : Clean(data["rarity"]?.ToString() ?? "") != target.Kind) ||
           (data["corrupted"]?.GetValue<bool>() ?? false) != target.Corrupt || data["identified"]?.GetValue<bool>() == false) return null;
        string baseType = data["baseType"]?.ToString() ?? "";
        if (target.Kind == "unique" && (data["name"]?.ToString() != target.English || baseType != target.BaseEn)) return null;
        if (Comparison.RequiresBase(target, stats, relaxed) && target.BaseEn != baseType) return null;
        if (Comparison.RareAmulet(target) && Lexicon.Item(baseType)[1] != "Amulet") return null;
        if (!target.Fractured && (Comparison.CasterAccessory(target) || Comparison.RareAmulet(target)) &&
            data["fractured"]?.GetValue<bool>() == true) return null;
        int level = (int)Feed.Read(data["ilvl"]);
        if (stats.Any(k => k.TradeId == "@ilvl") && level < target.Level) return null;
        if ((level > 0 || target.IsWaystone) && level < Comparison.LevelFloor(target)) return null;
        if (target.CraftBase && (Feed.Read(data["ilvl"]) < target.Level || (data["fractured"]?.GetValue<bool>() ?? false) != target.Fractured)) return null;
        double amount = Feed.Read(price["amount"]);
        string seller = listing["account"]?["name"]?.ToString() ?? "";
        string currency = price["currency"]?.ToString() ?? "";
        if (amount <= 0 || string.IsNullOrWhiteSpace(seller) || currency.Length == 0 || price["type"]?.ToString() is not ("~b/o" or "~price")) return null;
        if (!DateTimeOffset.TryParse(listing["indexed"]?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var stamp)) return null;
        var rolls = Rolls(data, stats, target, out var advantage, out var fit);
        if (rolls == null) return null;
        if (Comparison.Variant(target))
        {
            if (!stats.Any(s => Comparison.PerSocket(s.Key))) return null;
            for (int j = 0; j < stats.Length; j++)
            {
                if (Comparison.PerSocket(stats[j].Key) && rolls[j] <= 0) return null;
                if (stats[j].TradeId == "@rune_sockets" && rolls[j] < stats[j].Roll) return null;
            }
        }
        return new(seller, amount, currency, stamp, baseType, rolls) { Level = level, Advantage = advantage, Fit = fit };
    }
}
