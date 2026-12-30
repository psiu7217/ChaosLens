using ChaosLens;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static class WaystoneChecks
{
    static string Description => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "waystone-ru.txt"));
    static JsonObject Row(int n, int tier = 15, int rarity = 16, int pack = 7, int drop = 35, int revives = 4,
        int penetration = 14, int level = 82, string ground = "Shocked", string kind = "Magic", bool corrupted = false)
    {
        static object Prop(string name, string value) => new { name, values = new object[][] { [value, 1] } };
        return JsonSerializer.SerializeToNode(new
        {
            id = "test" + n,
            item = new
            {
                league = Common.League, rarity = kind, baseType = $"Waystone (Tier {tier})", ilvl = level, corrupted,
                properties = new[] {
                    Prop("Monster Level", "79"), Prop("[LimitedRespawn|Revives Available]", revives.ToString()),
                    Prop("[ItemRarity|Item Rarity]", $"+{rarity}%"), Prop("[Pack|Pack Size]", $"+{pack}%"),
                    Prop("Waystone Drop Chance", $"+{drop}%"), Prop("[MonsterRarity|Monster Rarity]", "+18%")
                },
                explicitMods = new[] {
                    new { description = $"Area has patches of [Ground|{ground} Ground]" },
                    new { description = $"Monster Damage Penetrates {penetration}% Elemental Resistances" }
                }
            },
            listing = new
            {
                indexed = DateTimeOffset.UtcNow.AddMinutes(-30 * n),
                account = new { name = "test-seller" + n },
                price = new { type = "~b/o", amount = n, currency = "exalted" }
            }
        })!.AsObject();
    }

    sealed class Market(int count = 8, int revives = 4) : HttpMessageHandler
    {
        public int Count;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Count++;
            var ids = Enumerable.Range(15, count);
            string body = req.Method == HttpMethod.Post ?
                JsonSerializer.Serialize(new { id = "waystones", result = ids.Select(n => "test" + n), total = count < 3 ? count : 38 }) :
                JsonSerializer.Serialize(new { result = ids.Select(n => Row(n, penetration: 12 + n % 3, revives: revives)) });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
        }
    }

    internal static Quote Example()
    {
        var item = Item.Parse(Description);
        var keys = Comparison.Select(item, true);
        var listings = new[] { 15, 19, 25, 25, 25, 25, 25, 25 }
            .Select((price, n) => TradeClient.Parse(Row(n + 1, penetration: 12 + n % 3), item, keys)! with { Amount = price });
        var feed = new Feed(JsonNode.Parse("{\"core\":{\"primary\":\"divine\",\"rates\":{\"exalted\":500,\"chaos\":20}}}")!.AsObject(), DateTimeOffset.UtcNow);
        var q = LiveMarket.Estimate(item, keys, listings, 38, feed, DateTimeOffset.UtcNow);
        q.Source = "Демо";
        q.Foot = "Пример  ·  условные цены";
        q.Trade = "example";
        return q;
    }

    internal static async Task Run(Feed rates, Action<bool, string> test)
    {
        string raw = Description.Replace("\r", "");
        var item = Item.Parse(raw);
        var keys = Comparison.Select(item, true);
        var query = Comparison.Query(item, keys, live: true)!;
        test(item.IsWaystone && item is { Kind: "magic", Tier: 15, Level: 82, BaseEn: "Waystone (Tier 15)" }
            && !item.CraftBase && item.V("monster_level") == 79 && item.Unknown.Count == 0, "waystone tier separate from monster and item level");
        test(keys.Length == 5 && keys.Select(s => s.Roll).SequenceEqual([16d, 7, 35, 1, 14]) && keys[3].PresenceOnly, "waystone yields and two modifiers");
        var type = query["filters"]!["type_filters"]!["filters"]!;
        var map = query["filters"]!["map_filters"]!["filters"]!;
        var mods = query["stats"]![0]!["filters"]!.AsArray();
        test(query["type"]!.ToString() == item.BaseEn && type["rarity"]!["option"]!.ToString() == "magic" &&
            type["ilvl"]!["min"]!.ToString() == "82" && map["map_iir"]!["min"]!.ToString() == "16" &&
            map["map_bonus"]!["min"]!.ToString() == "35" && map.AsObject().Count == 2, "compact map filters");
        test(mods.Count == 2 && mods[0]!["id"]!.ToString() == "explicit.stat_3477720557" && mods[0]!["value"] == null &&
            mods[1]!["id"]!.ToString() == "explicit.stat_1898978455" && mods[1]!["value"]!["min"]!.ToString() == "11" &&
            mods[1]!["value"]!["max"]!.ToString() == "17", "presence-only ground and bounded penetration");
        var english = Item.Parse("""
            Item Class: Waystones
            Rarity: Magic
            Penetrating Waystone (Tier 15) of Shocking
            --------
            Monster Level: 79
            Revives Available: 4 (augmented)
            Item Rarity: +16% (augmented)
            Pack Size: +7% (augmented)
            Waystone Drop Chance: +35% (augmented)
            --------
            Item Level: 82
            --------
            Area has patches of Shocked Ground
            Monster Damage Penetrates 14(12-14)% Elemental Resistances
            """);
        test(JsonNode.DeepEquals(query, Comparison.Query(english, Comparison.Select(english, true), live: true)), "same waystone search in English");
        var noLevel = Item.Parse(raw.Replace("Уровень предмета: 82", ""));
        test(Comparison.Query(noLevel, Comparison.Select(noLevel, true), live: true)!["filters"]!["type_filters"]!["filters"]!["ilvl"] == null,
            "no inferred level 79 or 82");
        var market = new Market();
        var client = new TradeClient(market);
        var partial = Item.Parse(raw[..raw.IndexOf("Редкость предметов", StringComparison.Ordinal)]);
        var incomplete = await Valuation.Check(partial, client: client, fixedRates: rates);
        test(incomplete.Value == null && incomplete.Reason.Contains("свойства") && market.Count == 0,
            "revives and tier alone cannot price a modified stone");
        var hidden = await Valuation.Check(Item.Parse(raw + "\nНеопознано"), client: client, fixedRates: rates);
        test(hidden.Value == null && hidden.Reason.Contains("опознай") && market.Count == 0, "hidden map modifiers");
        var sparse = new Market(count: 2);
        var few = await Valuation.Check(item, client: new(sparse), fixedRates: rates);
        test(few.Live && few.Lots.Length == 2 && few.Value == null && few.Quick == null && sparse.Count == 2,
            "two map listings are shown without guessing a price or widening the search");
        var rejected = new Market(revives: 3);
        var none = await Valuation.Check(item, client: new(rejected), fixedRates: rates);
        test(!none.Live && none.Value == null && none.Notice.Contains("нет близких камней") &&
            none.Trade.EndsWith("/waystones") && rejected.Count == 2, "distinguish filtered maps from an empty market");
        foreach (var bad in new[] { raw.Replace("(Ур. 15)", ""), raw.Replace("(Ур. 15)", "(Ур. 98)"),
            raw.Replace("Уровень монстров: 79", "Уровень путевого камня: 16") })
        {
            var invalid = await Valuation.Check(Item.Parse(bad), client: client, fixedRates: rates);
            test(invalid.Value == null && invalid.Reason.Contains("тир") && market.Count == 0, "unknown or conflicting map tier");
        }
        var normal = Item.Parse("Item Class: Waystones\nRarity: Normal\nWaystone\n--------\nWaystone Tier: 16\nRevives Available: 5");
        test(normal.IsWaystone && normal.BaseEn == "Waystone (Tier 16)" &&
            Comparison.Query(normal, Comparison.Select(normal), live: true)!["type"]!.ToString() == normal.BaseEn, "normal stone separate tier line");
        var rare = Item.Parse(raw.Replace("Волшебный", "Редкий").Replace("Пробивающий Путевой камень (Ур. 15) шока", "Вихрь\nПутевой камень (Ур. 15)")
            .Replace("Редкость предметов: +16%", "Редкость предметов: +16%\nРедкость монстров: +18%"));
        var rareKeys = Comparison.Select(rare, true);
        var rareQuery = Comparison.Query(rare, rareKeys, live: true)!;
        test(rareQuery["filters"]!["map_filters"]!["filters"]!["map_rare_monsters"]!["min"]!.ToString() == "17"
            && rareQuery["stats"]![0]!["filters"]!.AsArray().Count == 0 && TradeClient.Parse(Row(1, kind:"Rare"), rare, rareKeys) != null,
            "rare stone prioritizes rewards");
        test(TradeClient.Parse(Row(2, penetration: 13), item, keys)!.Rolls.SequenceEqual([16d,7,35,1,13]), "read trade properties with tags");
        foreach (var wrong in new[] { Row(2, tier:14), Row(2, level:81), Row(2, kind:"Rare"), Row(2, corrupted:true), Row(2, pack:6),
            Row(2, drop:34), Row(2, rarity:15), Row(2, revives:3), Row(2, penetration:20), Row(2, ground:"Chilled") })
            test(TradeClient.Parse(wrong, item, keys) == null, "reject different waystone");
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var cache = new TradeCache(path);
            var session = new PriceSession();
            Task<Quote> Check() => session.Start(raw, token => Valuation.Check(item, false, token, client, rates, cache));
            var first = await Check();
            var again = await Check();
            test(first.Live && first.Value > 0 && first.Lots.Length == 5 && first.Trade.EndsWith("/waystones") &&
                first.Strict == "" && again.Reused && market.Count == 2, "F3 waystone live lookup, table, repeat");
            var offline = await Valuation.Check(item, true, client:client, fixedRates:rates, cache:cache);
            test(!offline.Live && offline.Value == first.Value && offline.Keys.Length == 5 && market.Count == 2, "waystone offline cache");
            foreach (var changed in new[] {raw.Replace("Ур. 15", "Ур. 14"), raw.Replace("+16%", "+17%"), raw.Replace("14%", "12%")})
            {
                var other = await Valuation.Check(Item.Parse(changed), true, client:client, fixedRates:rates, cache:cache);
                test(other.Value == null && other.Trade != "" && other.Reason.Contains("тира"), "no offline quote for different tier, properties or hazard");
            }
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
