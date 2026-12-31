using System.Net;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ChaosLens;

internal static class TradeChecks
{
    internal sealed class Fake(Func<HttpRequestMessage, int, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Count;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            return Task.FromResult(respond(req, ++Count));
        }
    }
    internal static HttpResponseMessage Reply(object data) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(data), Encoding.UTF8, "application/json")
    };
    static async Task CheckFlasks(Feed rates, Action<bool, string> test)
    {
        var text = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "flask-ru.txt"));
        var flask = Item.Parse(text);
        var keys = Comparison.ForTrade(flask);
        var query = Comparison.Query(flask, keys)!;
        var filters = query["filters"]!["type_filters"]!["filters"]!;
        test(flask.CraftBase && flask.Kind == "normal" && flask.BaseEn == "Ultimate Life Flask" &&
            flask.Level == 79 && flask.Quality == 13 && flask.Unknown.Count == 0 && !Exchange.Handles(flask), "superior life flask RU");
        test(query["type"]!.ToString() == flask.BaseEn && filters["rarity"]!["option"]!.ToString() == "normal" &&
            filters["ilvl"]!["min"]!.ToString() == "79" && filters["quality"]!["min"]!.ToString() == "13" &&
            keys.Length == 2 && query["stats"]![0]!["filters"]!.AsArray().Count == 0, "flask ignores required level, recovery and current charges");
        var en = Item.Parse("Item Class: Life Flasks\nRarity: Normal\nSuperior Ultimate Life Flask\n--------\nFlask: Item Level: 79\nQuality: +13%\nRequires Level 60");
        test(JsonNode.DeepEquals(query, Comparison.Query(en, Comparison.ForTrade(en))) &&
            Item.Parse(text.Replace("Уровень предмета:", "Флакон: Уровень предмета:")).Level == 79, "flask EN and RU detailed levels");
        var magic = Item.Parse(text.Replace("Обычный", "Волшебный").Replace("жизни высокого качества", "маны пополнения")
            .Replace("Щёлкните", "Получает зарядов в секунду: 0,20\n--------\nЩёлкните"));
        test(magic.OpenAffix && magic.BaseEn == "Ultimate Mana Flask" && magic.Affixes[0].Roll == .2 &&
            Comparison.Query(magic, Comparison.ForTrade(magic))!.ToJsonString().Contains("explicit.stat_1873752457"),
            "charge regeneration is an affix even with a colon");
        var blue = Item.Parse("Item Class: Flasks\nRarity: Magic\nUltimate Mana Flask of Refilling\n--------\nItem Level: 79\nQuality: +13%\nRecovers 310 Mana over 3 Seconds\nConsumes 10 of 75 Charges on use\nCurrently has 0 Charges\n--------\nGains 0.20 Charges per Second\nRight click to drink.");
        test(blue.OpenAffix && JsonNode.DeepEquals(Comparison.Query(blue, Comparison.ForTrade(blue)),
            Comparison.Query(magic, Comparison.ForTrade(magic))), "flask recovery and current charges do not consume mod slots");
        var plain = Item.Parse("Item Class: Flasks\nRarity: Normal\nUltimate Mana Flask\n--------\nItem Level: 78");
        test(plain.CraftBase && Comparison.ForTrade(plain).Single().TradeId == "@ilvl" &&
            !Item.Parse(text.Replace("Совершенный", "Несуществующий")).CraftBase, "plain flask uses known base only");
        var unique = Item.Parse("Rarity: Unique\nMelting Maelstrom\nUltimate Mana Flask\n--------\nItem Level: 80");
        test(!unique.CraftBase && Comparison.Query(unique, Comparison.ForTrade(unique))!["name"]!.ToString() == "Melting Maelstrom",
            "unique flask retains named search");

        JsonObject Lot(int id, int level, int quality, string basis = "Ultimate Life Flask") => JsonSerializer.SerializeToNode(new
        {
            id = $"lot{id}",
            item = new
            {
                league = Common.League, rarity = "Normal", baseType = basis, ilvl = level,
                properties = new[] { new { name = "[Quality]", values = new object[][] { [$"+{quality}%", 1] } } }
            },
            listing = new { price = new { type = "~b/o", amount = 1, currency = "chaos" },
                account = new { name = $"seller{id}" }, indexed = DateTimeOffset.UtcNow }
        })!.AsObject();
        var missing = Lot(0, 79, 13);
        missing["item"]!.AsObject().Remove("properties");
        var differentRarity = Lot(0, 79, 13);
        differentRarity["item"]!["rarity"] = "Magic";
        test(TradeClient.Parse(differentRarity, flask, keys) == null, "normal and magic flask listings stay separate");
        test(TradeClient.Parse(missing, flask, keys) == null && TradeClient.Parse(Lot(1, 79, 12), flask, keys) == null &&
            TradeClient.Parse(Lot(2, 78, 20), flask, keys) == null && TradeClient.Parse(Lot(3, 79, 13, plain.BaseEn), flask, keys) == null,
            "reject missing or lower quality, lower item level and mana flask");
        var results = new[] { Lot(4, 79, 13), Lot(5, 80, 14), Lot(6, 79, 13), Lot(7, 79, 10) };
        var market = new Fake((request, _) => request.Method == HttpMethod.Post
            ? Reply(new { id = "flask", result = results.Select(r => r["id"]!.ToString()), total = 4 })
            : Reply(new { result = results }));
        var session = new PriceSession();
        Task<Quote> Check(string input) => session.Start(input, token =>
            Valuation.Check(Item.Parse(input), cancel: token, client: new(market), fixedRates: rates));
        var q = await Check(text);
        test(q.Live && q.Value == 1 && q.Lots.Length == 3 && q.Reason.Contains("2 из 3") && q.Trade.EndsWith("/flask") &&
            q.Quick == null && market.Count == 2, "flask estimate counts exact matches only among priced lots");
        test((await Check(text.Replace("зарядов: 0", "зарядов: 75"))).Reused && market.Count == 2, "refill preserves recent flask quote");
        var higher = await Check(text.Replace("+13%", "+14%"));
        test(!higher.Reused && higher.Live && higher.Value == null && higher.Lots.Length == 1 && market.Count == 4,
            "changed quality requires new results, one seller cannot set the price");
        var lower = await Check(text.Replace("+13%", "+12%"));
        test(lower.Value == 1 && lower.Reason.Contains("завышена"), "warn when every comparable is stronger");
        var offline = await Valuation.Check(flask, offline: true);
        test(offline.Value == null && offline.Trade == Comparison.Link(query), "flask offline keeps exact search");
    }

    public static async Task Run(Item ru, Item weapon, Feed rates, Action<bool, string> test)
    {
        await CheckFlasks(rates, test);
        await EquipmentChecks.Run(rates, test);
        var now = DateTimeOffset.UtcNow;
        var keys = Comparison.ForTrade(ru);
        var query = Comparison.Query(ru, keys)!;
        test(keys.Length == 5 && keys[1].Roll == 172 && Comparison.Minimum(keys[1]) == 159 && keys.Last().Roll == 21, "live pseudo and fifth");
        test(query["filters"]!["equipment_filters"]!["filters"]!["ar"]!["min"]!.ToString() == "205", "armour included");
        test(Comparison.Query(weapon, Comparison.ForTrade(weapon))!["filters"]!["equipment_filters"]!["filters"]!["pdps"]!["max"]!.ToString() == "767", "DPS ceiling");
        Listing Ask(int n, double amount = 2.67, string currency = "chaos") => new($"seller{n}", amount, currency, now, "Ornate Greaves", keys.Select(k => k.Roll).ToArray());
        var set = Enumerable.Range(0, 10).Select(n => Ask(n)).ToArray();
        Quote Estimate(IEnumerable<Listing> asks, Feed? feed = null) => LiveMarket.Estimate(ru, keys, asks, 20, feed ?? rates, now);
        bool Reject(IEnumerable<Listing> asks, Feed? feed = null)
        {
            try { return Estimate(asks, feed).Value == null; } catch (TradeUnavailable) { return true; }
        }
        test(Estimate(set).Quick == 2 && Estimate(set).Live, "quick on dense live band");
        test(Estimate(set.Take(6)).Quick == null && Reject(set.Take(2)), "thin");
        test(Estimate(set.Take(2)) is { Live: true, Value: null, Lots.Length: 2 },
            "a thin live sample shows the two actual asks instead of falling back to an unrelated model");
        test(Reject([Ask(0), Ask(0), Ask(1)]), "duplicate sellers");
        test(Reject([Ask(0), Ask(1), Ask(2) with { Indexed = now.AddDays(-8) }]), "stale");
        test(Reject([Ask(0), Ask(1), Ask(2, 1, "unknown")]), "unknown currency");
        test(Reject([Ask(0), Ask(1), Ask(2, 1, "divine")], rates with { Stamp = now.AddHours(-5) }), "stale currency");
        test(Estimate([Ask(0, 1, "divine"), Ask(1, 400, "exalted"), Ask(2, 20)]).Value == 20, "normalize");
        var bait = Estimate([Ask(30, .01), Ask(31, .02), .. set.Take(8)]);
        test(bait.Quick == null && bait.Value == 2.67 && bait.Prices.Length == 8, "two low asks");
        test(Estimate(set.Select(l => l with { Indexed = now.AddDays(-3) })).Quick == null, "aged market");
        test(Estimate(set.Select((l, i) => i < 4 ? l : l with { Amount = 13 })).Quick == null, "wide market");
        var weaker = set.Take(5).Select(o => o with { Amount = 1.5, Rolls = keys.Select(k => Comparison.Minimum(k)).ToArray() }).ToArray();
        var closer = Estimate([..weaker, ..set.Skip(5)]);
        test(closer.Value == 2.67 && closer.Lots.Length == 5 && closer.Prices.Length == 5 && closer.Quick == null,
            "several barely passing stats should not price down a better matched group");
        test(Estimate([..weaker, ..set.Skip(8)]).Lots.Length == 7 &&
            Estimate([..weaker, ..set.Skip(5).Select(o => o with { Indexed = now.AddDays(-3) })]).Lots.Length == 10,
            "do not narrow on two or stale sellers alone");
        var ids = Enumerable.Range(0, 14).Select(n => "lot" + n).ToArray();
        object Row(string id) => new
        {
            id,
            item = new
            {
                league = Common.League,
                rarity = "Rare",
                baseType = "Ornate Greaves",
                identified = true,
                extended = new { ar = 256 },
                explicitMods = new[] { "+130 to maximum [Life]", "+21 to [Strength]", "30% increased Movement Speed", "+21% to Chaos Resistance", "+32% to Cold Resistance" }
            },
            listing = new { price = new { type = "~b/o", amount = 2.67, currency = "chaos" }, account = new { name = "seller" + id }, indexed = now }
        };
        var row = JsonSerializer.SerializeToNode(Row("a"))!.AsObject();
        test(TradeClient.Parse(row, ru, keys)!.Rolls[1] == 172, "parse trade modifiers");
        row["gone"] = true;
        test(TradeClient.Parse(row, ru, keys) == null, "gone");
        row.Remove("gone"); row["item"]!["league"] = "Standard";
        test(TradeClient.Parse(row, ru, keys) == null, "other league");
        row["item"]!["league"] = Common.League; row["item"]!["corrupted"] = true;
        test(TradeClient.Parse(row, ru, keys) == null, "corrupted");
        var belt = Item.Parse("Rarity: Unique\nHeadhunter\nHeavy Belt\n--------");
        row["item"] = new JsonObject { ["league"] = Common.League, ["name"] = "Different", ["baseType"] = "Heavy Belt", ["rarity"] = "Unique" };
        test(TradeClient.Parse(row, belt, []) == null, "unique name");
        row["item"]!["name"] = "Headhunter";
        test(TradeClient.Parse(row, belt, []) != null, "matching unique");
        var swordText = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "greatsword-ru.txt"));
        var baseSword = Item.Parse(swordText);
        test(baseSword.CraftBase && baseSword.Kind == "magic" && baseSword.Base == "Большой меч" && baseSword.BaseEn == "Greatsword", "magic RU suffix");
        test(baseSword.Level == 0 && baseSword.Crit == 11.85 && baseSword.OpenAffix && baseSword.Affixes[0].Roll == 58, "required level distinct, implicit excluded");
        var sword = Item.Parse(swordText.Replace("25% увеличение", "Уровень предмета: 82\n--------\n25% увеличение"));
        var mods = Comparison.ForTrade(sword);
        var magicQuery = Comparison.Query(sword, mods)!;
        var magicJSON = magicQuery.ToJsonString();
        test(magicQuery["type"]!.ToString() == "Greatsword" && !magicJSON.Contains("небытия") && !magicJSON.Contains("pdps"), "base only, no suffix or DPS");
        test(magicQuery["filters"]!["type_filters"]!["filters"]!["ilvl"]!["min"]!.ToString() == "82" && mods[1].Roll == 82, "item level filter");
        test(magicJSON.Contains("pseudo.pseudo_number_of_empty_affix_mods") && mods[0].TradeId == "explicit.stat_2375316951" && !magicJSON.Contains("stat_548198834"), "open affix and local crit");
        var advanced = Item.Parse(swordText.Replace("25% увеличение", "{ Собственное свойство }\n25% увеличение").Replace(" (implicit)", "").Replace("58%", "{ Суффикс (Уровень: 1) }\n58(56-66)%"));
        test(advanced.OpenAffix && advanced.Affixes[0].Roll == 58 && advanced.Top.Contains(Crafting.Crit), "advanced RU modifiers");
        var two = Item.Parse("Item Class: Two Hand Swords\nRarity: Magic\nStrong Greatsword of Unmaking\n--------\nItem Level: 78\n--------\n+25 to maximum Life\n58% increased Critical Hit Chance");
        test(two.CraftBase && two.BaseEn == "Greatsword" && !two.OpenAffix && two.Affixes.Count == 2, "prefix and suffix EN");
        test(!Comparison.Query(two, Comparison.ForTrade(two))!.ToJsonString().Contains("empty_affix"), "no false free slots");
        var white = Item.Parse("Item Class: Two Hand Swords\nRarity: Normal\nSuperior Greatsword\n--------\nItem Level: 84\nQuality: +25%");
        test(white.CraftBase && Comparison.Query(white, Comparison.ForTrade(white))!.ToJsonString().Contains("normal") && !white.OpenAffix, "white base distinct");
        var ordinary = Item.Parse("Rarity: Normal\nSuperior Greatsword\n--------\nItem Level: 84\nQuality: +13%");
        test(Comparison.ForTrade(white).Any(k => k.TradeId == "@quality") && Comparison.ForTrade(ordinary).All(k => k.TradeId != "@quality"),
            "lower quality threshold only for flasks");
        var bad = Item.Parse("Item Class: Two Hand Swords\nRarity: Magic\nUnknown Item\n--------\nItem Level: 80");
        test(!bad.CraftBase && Comparison.Query(bad, []) == null, "no blind class search");
        var hidden = Item.Parse(swordText + "\nНеопознано");
        test(Comparison.Query(hidden, []) == null, "unidentified blocked");
        var magicListing = JsonSerializer.SerializeToNode(Row("a"))!.AsObject();
        magicListing["item"] = JsonSerializer.SerializeToNode(new
        {
            league = Common.League,
            rarity = "Magic",
            baseType = "Greatsword",
            ilvl = 82,
            explicitMods = new[] { new { description = "63% increased [Critical|Critical Hit] Chance" } },
            implicitMods = new[] { new { description = "25% increased [Melee] [Strike] Range with this weapon" } }
        });
        test(TradeClient.Parse(magicListing, sword, mods)!.Rolls.SequenceEqual([63d, 82d]), "read actual trade rolls");
        magicListing["item"]!["ilvl"] = 79;
        test(TradeClient.Parse(magicListing, sword, mods) == null, "lower item level");
        magicListing["item"]!["ilvl"] = 82; magicListing["item"]!["baseType"] = "Flamberge";
        test(TradeClient.Parse(magicListing, sword, mods) == null, "wrong base");
        magicListing["item"]!["baseType"] = "Greatsword";
        var market = new Fake((r, n) => n == 1 ? Reply(new { id = "magic", result = ids.Take(10), total = 14 }) :
            Reply(new
            {
                result = ids.Take(10).Select((id, j) =>
                {
                    var lot = magicListing.DeepClone();
                    lot["id"] = id; lot["listing"]!["account"]!["name"] = id; lot["listing"]!["price"]!["amount"] = j < 4 ? 20 : 40;
                    return lot;
                })
            }));
        var priced = await Valuation.Check(sword, client: new(market), fixedRates: rates);
        test(market.Count == 2 && priced.Live && priced.Trade.EndsWith("/magic") && priced.Value == 20 && priced.Quick == null, "magic live and no discount at price gap");
        var only = new Fake((r, n) => n == 1 ? Reply(new { id = "one", result = new[] { "a" }, total = 1 }) : Reply(new { result = new[] { magicListing } }));
        var single = await Valuation.Check(sword, client: new(only), fixedRates: rates);
        test(only.Count == 2 && single.Live && single.Value == null && single.Details.Contains("2.67 c") && single.Trade.EndsWith("/one"), "one seller is evidence not a valuation");
        var noMatch = new Fake((_, _) => Reply(new { id = "none", result = Array.Empty<string>(), total = 0 }));
        var noMatchSession = new PriceSession();
        Task<Quote> EmptySearch() => noMatchSession.Start("sword", token =>
            Valuation.Check(sword, cancel: token, client: new(noMatch), fixedRates: rates));
        var empty = await EmptySearch();
        var stillEmpty = await EmptySearch();
        test(noMatch.Count == 1 && stillEmpty.Reused && !stillEmpty.Live && empty.Value == null && stillEmpty.Value == null &&
            stillEmpty.Trade.EndsWith("/none"), "empty search result can be reopened without contacting Trade");
        var noHelm = new Fake((_, _) => Reply(new { id = "empty-helm", result = Array.Empty<string>(), total = 0 }));
        var missingUnique = Item.Parse("Rarity: Unique\nUnlisted Helmet\nElite Greathelm\n--------\n64% increased Armour\nSockets: S S\nCorrupted");
        var fewer = Comparison.ForTrade(missingUnique).Where(k => k.Exact).ToArray();
        var missingQuote = await Valuation.Check(missingUnique, client: new(noHelm), fixedRates: rates);
        test(noHelm.Count == 2 && missingQuote.Value == null && missingQuote.WiderLink && missingQuote.Trade.EndsWith("/empty-helm") &&
            fewer.Single().TradeId == "@rune_sockets" && missingQuote.Strict == Comparison.Link(Comparison.Query(missingUnique, fewer)!) &&
            !missingQuote.Source.Contains("poe.ninja") && !missingQuote.Reason.Contains("интернет"),
            "zero unique results keep sockets and corruption on manual wider link, no imaginary feed failure");
        var morior = Item.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "morior-ru.txt")));
        var moriorListing = JsonSerializer.SerializeToNode(Row("a"))!.AsObject();
        moriorListing["item"] = JsonSerializer.SerializeToNode(new
        {
            league = Common.League, rarity = "Unique", name = "Morior Invictus", baseType = "Grand Regalia",
            ilvl = 84, sockets = new int[4],
            explicitMods = new[] { "331% increased Armour, Evasion and Energy Shield", "11 Life Regeneration per second per Socket filled",
                "12% increased Global Armour, Evasion and Energy Shield per Socket filled", "+9% to all Elemental Resistances per Socket filled" }
        });
        moriorListing["listing"]!["price"] = JsonSerializer.SerializeToNode(new { type = "~b/o", amount = 20, currency = "divine" });
        var oneVariant = new Fake((r, n) => n == 1 ? Reply(new { id = "exact", result = new[] { "a" }, total = 1 }) :
            r.Method == HttpMethod.Get ? Reply(new { result = new[] { moriorListing } }) : throw new Exception("lost exact variant"));
        var closest = await Valuation.Check(morior, client: new(oneVariant), fixedRates: rates);
        test(oneVariant.Count == 2 && closest.Live && closest.Value == null && closest.Details.Contains("20 div") &&
            closest.WiderLink && closest.Strict != "" && closest.Trade.EndsWith("/exact"), "preserve one exact variant and offer a wider link");
        var offlineBase = await Valuation.Check(sword, true, client: new(only), fixedRates: rates);
        test(!offlineBase.Live && offlineBase.Value == null && offlineBase.Trade != "" && only.Count == 2 && !offlineBase.Source.Contains("ninja"), "no rare or currency fallback");
        HttpResponseMessage Offers(HttpRequestMessage req, int n)
        {
            if (req.Method == HttpMethod.Post)
            {
                test(req.RequestUri!.AbsolutePath.EndsWith("/search/poe2/Conquerors%20of%20Wraeclast"), "league route");
                var body = JsonNode.Parse(req.Content!.ReadAsStringAsync().Result)!;
                test(body["sort"]!["price"]!.ToString() == "asc" && !body.ToString().Contains(ru.Name), "sort and privacy");
                test(!req.Headers.Contains("Cookie") && req.Headers.Authorization == null, "no credentials");
                return Reply(new { id = "test-id", result = ids, total = 14 });
            }
            test(req.Method == HttpMethod.Get && req.RequestUri!.PathAndQuery.EndsWith("lot9?query=test-id&realm=poe2"), "10 details maximum");
            return Reply(new { result = ids.Select(Row).ToArray() });
        }
        var fake = new Fake(Offers);
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        var cache = new TradeCache(file);
        try
        {
            var quote = await Valuation.Check(ru, client: new(fake), fixedRates: rates, cache: cache);
            test(quote.Live && quote.Prices.Length == 10 && quote.Quick == 2 && quote.Trade.EndsWith("/test-id") && fake.Count == 2, "Trade before snapshot");
            test(!File.ReadAllText(file).Contains("seller") && cache.Find(weapon, now.AddMinutes(2)) == null && cache.Find(ru, now.AddHours(13)) == null, "cache expiry and matching");
            var offline = await Valuation.Check(ru, true, client: new(fake), fixedRates: rates, cache: cache);
            test(!offline.Live && offline.Notice.StartsWith("ОФЛАЙН") && offline.Source.Contains("Кэш Trade") && fake.Count == 2, "offline cache");
            test(offline.Keys.SequenceEqual(quote.Keys) && offline.ItemLevel == ru.Level &&
                offline.Estimate is { Source: PriceSource.SavedTrade, Confidence: null, Faster: null } &&
                offline.Value == quote.Value && offline.Prices.SequenceEqual(quote.Prices), "cache keeps price inputs without live ratings");
            var modelCard = await Valuation.Check(ru, offline: true);
            test(offline.Trade == Comparison.Link(query) && modelCard.Trade == offline.Trade && modelCard.Strict == offline.Strict &&
                modelCard.Keys[1].Roll == 130 && offline.Keys[1].Roll == 172, "Trade links keep pseudo life independent of model units");
            var down = new Fake((_, _) => throw new HttpRequestException());
            var backup = await Valuation.Check(ru, client: new(down), fixedRates: rates, cache: cache);
            test(backup.Notice.StartsWith("РЕЗЕРВ") && !backup.Live && backup.Quick == null && backup.Value == 2.67 && down.Count == 1, "network fallback");
            test(backup.Problem is { Title: TradeProblem.Connection, RetryAt: null }, "connection failure has no invented retry deadline");
            var newer = await Valuation.Check(ru, client: new(fake), fixedRates: rates, cache: cache);
            test(newer.Live && fake.Count == 4, "disk fallback alone never suppresses a live request");

            var repeated = new Fake(Offers);
            long tick = 0;
            var session = new PriceSession(() => tick);
            var boots = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "boots-ru.txt"));
            Task<Quote> Check(string text) => session.Start(text, token =>
                Valuation.Check(Item.Parse(text), cancel: token, client: new(repeated), fixedRates: rates, cache: cache));
            var fresh = await Check(boots);
            tick = 2_000;
            var again = await Check(boots.Replace("\r", "").Trim());
            test(!fresh.Reused && !fresh.Source.Contains("Кэш") && again.Reused && again.Source.EndsWith(fresh.Source) &&
                again.Lots.Length == 10 && again.Trade == fresh.Trade && again.Quick == fresh.Quick &&
                again.Prices.SequenceEqual(fresh.Prices) && repeated.Count == 2, "second F3 keeps full card without another search or fetch");
            var changed = await Check(boots.Replace("+130(", "+131("));
            test(!changed.Reused && repeated.Count == 4, "modified roll starts a new lookup");
            var higher = await Check(boots.Replace("предмета: 80", "предмета: 81"));
            test(!higher.Reused && repeated.Count == 6, "modified item level starts a new lookup");
            tick = 59_999;
            test((await Check(boots)).Reused && repeated.Count == 6, "A-B-A within the minute");
            tick = 60_000;
            test(!(await Check(boots)).Reused && repeated.Count == 8, "one minute from the result, never extended by cache hits");
            var local = await session.Start(boots, token => Valuation.Check(ru, true, token, new(repeated), rates, cache), offline: true);
            test(!local.Reused && !local.Live && local.Notice.StartsWith("ОФЛАЙН") && repeated.Count == 8, "offline cannot read online session");
            test(local.SessionKey == again.SessionKey && local.CanRefresh && (await Check(boots)).Reused,
                "offline preserves the item key without replacing the online minute cache");
            var afterFailure = new PriceSession();
            var noTrade = await afterFailure.Start(boots, token => Valuation.Check(ru, cancel: token, client: new(down), fixedRates: rates, cache: cache));
            var recovered = await afterFailure.Start(boots, token => Valuation.Check(ru, cancel: token, client: new(repeated), fixedRates: rates, cache: cache));
            test(!noTrade.Live && !recovered.Reused && recovered.Live && repeated.Count == 10, "network failure does not mask recovery");

            var manual = new PriceSession(() => tick);
            var disk = await manual.Start(boots, _ => Task.FromResult(backup));
            test(disk.CanRefresh && !fresh.CanRefresh && again.CanRefresh, "refresh only cached trade cards");
            var updated = new Fake((req, n) =>
            {
                if (req.Method == HttpMethod.Post) return Offers(req, n);
                var offers = ids.Select(id => JsonSerializer.SerializeToNode(Row(id))!).ToArray();
                foreach (var o in offers) o["listing"]!["price"]!["amount"] = 4;
                return Reply(new { result = offers });
            });
            Task<Quote> Update(Item item, CancellationToken token) =>
                Valuation.Check(item, cancel: token, client: new(updated), fixedRates: rates, cache: cache);
            var reloaded = await manual.Refresh(disk, Update);
            test(reloaded.Live && reloaded.Value == 4 && updated.Count == 2 && !reloaded.CanRefresh &&
                cache.Find(ru, DateTimeOffset.UtcNow)?.Value == 4, "manual search replaces disk price");
            var reused = await manual.Start(boots, _ => throw new Exception("extra lookup"));
            test(reused.Reused && reused.Value == 4 && reused.Lots[0].Price == "4 c", "F3 reuses replacement");
            var denied = new Fake((_, _) => new(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new(TimeSpan.FromSeconds(45)) } });
            var throttled = new TradeClient(denied, () => now);
            Task<Quote> Limited(Item item, CancellationToken token) =>
                Valuation.Check(item, cancel: token, client: throttled, fixedRates: rates, cache: cache);
            tick += 55_000;
            var failure = await manual.Refresh(reused, Limited);
            var retry = await manual.Refresh(failure, Limited);
            test(retry.CanRefresh && retry.Value == 4 && retry.Source == reused.Source && retry.Quick == null &&
                retry.Problem?.RetryAt == now.AddSeconds(46) && denied.Count == 1, "manual refresh obeys server cooldown and preserves old card");
            var reopened = await manual.Start(boots, _ => throw new Exception("extra lookup during pause"));
            test(reopened.Problem == failure.Problem && reopened.Value == 4, "failed refresh keeps timer on reopened price");
            tick += 5_000;
            test(!(await manual.Start(boots, _ => Task.FromResult(reloaded))).Reused, "failed refresh never extends TTL");
            var elapsed = new TradeProblem(TradeProblem.Limit, DateTimeOffset.UtcNow.AddSeconds(-1));
            await manual.Refresh(reused, (_, _) => Task.FromResult(new Quote { Problem = elapsed }));
            var resumed = await manual.Start(boots, _ => Task.FromResult(reloaded));
            test(!resumed.Reused && resumed.Problem == null, "F3 retries after a short cooldown inside the minute cache");
            using var pendingRefresh = new SemaphoreSlim(0);
            var stillLoading = manual.Refresh(reused, async (item, token) => { await pendingRefresh.WaitAsync(token); return reloaded; });
            test(stillLoading == manual.Refresh(reused, Update) && stillLoading == manual.Start(boots, _ => throw new Exception()),
                "simultaneous refresh and F3 share a lookup");
            var different = await manual.Start("different", _ => Task.FromResult(changed));
            try { await stillLoading; test(false, "stale price should cancel"); } catch (OperationCanceledException) { }
            var refreshAgain = await manual.Refresh(reused, (item, token) =>
            {
                test(ReferenceEquals(item, reused.RefreshItem) && item.Name == ru.Name, "refresh bound to original item");
                return Update(item, token);
            });
            test(!refreshAgain.Reused && updated.Count == 4 && (await manual.Start("different", _ => throw new Exception())).Reused,
                "manual search bypasses only its own entry");

            var pending = new PriceSession();
            using var slow = new SemaphoreSlim(0);
            int calls = 0;
            async Task<Quote> Delayed(CancellationToken token)
            {
                calls++;
                await slow.WaitAsync(token);
                return fresh;
            }
            var first = pending.Start(boots, Delayed);
            var second = pending.Start(boots, Delayed);
            slow.Release(2);
            await Task.WhenAll(first, second);
            test(first == second && calls == 1, "two presses while loading share the same task");
            using var blocked = new SemaphoreSlim(0);
            var cancelled = pending.Start("other", async token => { await blocked.WaitAsync(token); return changed; });
            test((await pending.Start(boots, Delayed)).Reused, "cached item cancels a stale search for another one");
            try { await cancelled; test(false, "previous lookup should cancel"); } catch (OperationCanceledException) { }
            test(!(await pending.Start("other", _ => Task.FromResult(changed))).Reused, "cancelled lookups leave no entry");
            var bounded = new PriceSession(() => tick);
            for (int j = 0; j < 65; j++)
            {
                tick++;
                await bounded.Start("item" + j, _ => Task.FromResult(fresh));
            }
            test((await bounded.Start("item1", _ => Task.FromResult(fresh))).Reused &&
                !(await bounded.Start("item0", _ => Task.FromResult(fresh))).Reused, "only the oldest of 65 entries is evicted");
        }
        finally { if (File.Exists(file)) File.Delete(file); }
        var block = new Fake((_, _) => new(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new(TimeSpan.FromSeconds(45)) } });
        var client = new TradeClient(block, () => now);
        for (int i = 0; i < 2; i++)
        {
            var q = await Valuation.Check(ru, client: client, fixedRates: rates);
            test(!q.Live && q.Problem is { Title: TradeProblem.Limit } && q.Problem.SecondsLeft(now) == 46 &&
                q.Source.Contains("StashSage") && q.Quick == null, "snapshot fallback with actual retry time");
        }
        test(block.Count == 1, "no retry on 429");
        var noResponse = new Fake((_, _) => throw new TaskCanceledException());
        var timeout = await Valuation.Check(ru, client: new(noResponse), fixedRates: rates);
        test(timeout.Problem is { Title: TradeProblem.Timeout, RetryAt: null } && timeout.CanRefresh,
            "timeout allows manual retry without claiming a server delay");
        var server = new Fake((_, _) => new(HttpStatusCode.ServiceUnavailable)
            { Headers = { RetryAfter = new(TimeSpan.FromSeconds(477)) } });
        var time = now;
        var unavailable = new TradeClient(server, () => time);
        var failed = await Valuation.Check(ru, client: unavailable, fixedRates: rates);
        time = now.AddSeconds(60);
        var subsequent = await Valuation.Check(ru, client: unavailable, fixedRates: rates);
        test(failed.Problem?.Title == TradeProblem.Unavailable && failed.Problem.SecondsLeft(now) == 478 &&
            subsequent.Problem == failed.Problem && subsequent.Problem.SecondsLeft(time) == 418 && server.Count == 1,
            "503 Retry-After countdown uses one deadline for all checks");
        var timeoutWithDelay = new Fake((_, _) => new(HttpStatusCode.GatewayTimeout)
            { Headers = { RetryAfter = new(now.AddSeconds(12)) } });
        var gateway = await Valuation.Check(ru, client: new(timeoutWithDelay, () => now), fixedRates: rates);
        test(gateway.Problem?.Title == TradeProblem.Timeout && gateway.Problem.SecondsLeft(now) == 13,
            "gateway timeout with HTTP date gives a live deadline");
        var limits = Directory.CreateTempSubdirectory("ChaosLens-throttle-");
        try
        {
            var other = new Fake(Offers);
            var t = now;
            using var busy = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Headers = { RetryAfter = new(TimeSpan.FromSeconds(45)) } };
            new TradeClient(other, () => t, limits.FullName).Observe("search", busy);
            var restarted = new TradeClient(other, () => t, limits.FullName);
            var stopped = await Valuation.Check(ru, client: restarted, fixedRates: rates);
            test(other.Count == 0 && stopped.Problem?.RetryAt == now.AddSeconds(46), "server limit survives app restart");
            t = now.AddSeconds(47);
            var afterPause = await Valuation.Check(ru, client: restarted, fixedRates: rates);
            test(afterPause.Live && other.Count == 2, "server limit expires without manual reset");
        }
        finally { foreach (var f in limits.GetFiles()) f.Delete(); limits.Delete(); }
        var sparseTime = now;
        HttpResponseMessage Sparse(HttpRequestMessage r, int n)
        {
            // Let the local pacing interval expire before the optional wider lookup.
            sparseTime = sparseTime.AddSeconds(3);
            return r.Method == HttpMethod.Post ? Offers(r, n) : Reply(new { result = ids.Take(2).Select(Row).ToArray() });
        }
        var sparse = new Fake(Sparse);
        var thin = await Valuation.Check(ru, client: new(sparse, () => sparseTime), fixedRates: rates);
        test(thin.Problem == null && thin.Live && thin.Value == null && thin.Lots.Length == 2 && thin.Details.Contains("2.67 c") && thin.Trade.EndsWith("/test-id") && thin.Quick == null, "preserve sparse market evidence");
        var partial = new PriceSession();
        await partial.Start("thin", _ => Task.FromResult(thin));
        var thinAgain = await partial.Start("thin", _ => throw new Exception("sparse query duplicated"));
        test(thinAgain.Reused && thinAgain.Live && thinAgain.Value == null && thinAgain.Quick == null && thinAgain.Reason == thin.Reason, "sparse results keep market warnings");
        var widerDenied = new Fake((r, n) => n <= 2 ? Sparse(r, n) : new(HttpStatusCode.TooManyRequests));
        var firstOnly = await Valuation.Check(ru, client: new(widerDenied, () => sparseTime), fixedRates: rates);
        test(widerDenied.Count == 3 && firstOnly.Live && firstOnly.Lots.Length == 2 &&
            firstOnly.Problem?.Title == TradeProblem.Limit && firstOnly.Problem.SecondsLeft(sparseTime) == 60,
            "refused wider lookup keeps both original lots and the active pause");
        var limited = new Fake((_, _) => new(HttpStatusCode.Forbidden));
        var limitedClient = new TradeClient(limited);
        for (int i = 0; i < 2; i++) await Valuation.Check(ru, client: limitedClient, fixedRates: rates);
        test(limited.Count == 1, "stop on access refusal");
        var throttle = new Fake(Offers);
        var capped = new TradeClient(throttle, () => now);
        using var limit = new HttpResponseMessage();
        limit.Headers.Add("X-Rate-Limit-Rules", "Ip");
        limit.Headers.Add("X-Rate-Limit-Ip", "4:10:60,10:60:100");
        limit.Headers.Add("X-Rate-Limit-Ip-State", "4:10:0,6:60:0");
        capped.Observe("search", limit);
        var paused = await Valuation.Check(ru, client: capped, fixedRates: rates);
        test(paused.Problem?.SecondsLeft(now) == 11 && throttle.Count == 0, "respect active policy");
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        try { await Valuation.Check(ru, cancel: cancel.Token, client: capped, fixedRates: rates); test(false, "cancel"); }
        catch (OperationCanceledException) { test(throttle.Count == 0, "cancelled before request"); }
        var relaxed = new Fake((r, n) =>
        {
            if (n != 1) return Offers(r, n);
            now = now.AddSeconds(3);
            return Reply(new { id = "empty", result = Array.Empty<string>(), total = 0 });
        });
        var wide = await Valuation.Check(ru, client: new(relaxed, () => now), fixedRates: rates);
        test(wide.Live && wide.Relaxed && wide.Quick == null && wide.Keys.Length == 4 && relaxed.Count == 3, "one broader pass on sparse results");
    }
}
