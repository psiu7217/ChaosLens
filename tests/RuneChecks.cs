using ChaosLens;
using System.Drawing;
using System.Text.Json.Nodes;

internal static class RuneChecks
{
    internal static void Run(Action<bool, string> test)
    {
        // Generated geometry only. Do not retain game screenshots.
        const int w = 880, h = 1080;
        var pixels = new byte[w * h * 4];
        void Paint(int left, int top, int width, int height, byte r, byte g, byte b)
        {
            for (int y = top; y < top + height; y++)
                for (int x = left; x < left + width; x++)
                {
                    int i = (w * y + x) * 4;
                    pixels[i] = b; pixels[i + 1] = g; pixels[i + 2] = r;
                }
        }
        test(RuneReader.Bands(pixels, w, h).Count == 0, "no panel on empty background");
        for (int i = 0; i < 11; i++)
        {
            int y = 134 + i * 47;
            Paint(34, y, 492, 39, 183, (byte)(168 - 4 * i), 110);
            for (int x = 40; x < 198; x += 41) Paint(x, y + 11, 23, 16, 20, 20, 20);
            Paint(246, y + 17, 254, 5, 0, 0, 0);
        }
        Paint(640, 129, 158, 109, 199, 183, 142);
        var bands = RuneReader.Bands(pixels, w, h);
        test(bands.Count == 11 && bands[0].Right == 526 && bands[10].Top == 604, "eleven inline bands including dark rows");
        var bounds = RuneBadge.Bounds(new(-1920, 60, w, h), bands[3], 90, 31);
        test(bounds.Left == -1388 && bounds.Top == 339, "badge follows actual band and signed monitor origin");

        Array.Clear(pixels);
        for (int i = 0; i < 6; i++)
        {
            int y = 110 + i * 81;
            Paint(34, y, 492, 75, 190, 160, 116);
            Paint(42, y + 6, 235, 29, 33, 22, 18);
            for (int x = 254; x < 513; x += 8) Paint(x, y + 50, 3, 12, 14, 14, 12);
        }
        var tall = RuneReader.Bands(pixels, w, h);
        test(tall.Count == 6 && tall[0].Top < 160 && tall[^1].Bottom > 575, "dark labels on uninterrupted two-line recipe panels");

        long end = Exchange.Boundary;
        var heart = Runeshapes.Parse("Барьерная руна сердца (1)")!;
        var greater = Runeshapes.Parse("Большая руна барьера (2)")!;
        var flux = Runeshapes.Parse("Чародейский расплав (Уровень 18) (1)")!;
        var noCount = heart with { Count = 0 };
        var onlyCount = new RuneChoice("Обрывок", "", 1, true);
        test(Runeshapes.Consensus([noCount, onlyCount, onlyCount]) == "Барьерная руна сердца (1)" &&
            Runeshapes.Consensus([noCount, onlyCount]) == null &&
            Runeshapes.Consensus([noCount, onlyCount, onlyCount with { Count = 2 }]) == null &&
            Runeshapes.Consensus([noCount, onlyCount, onlyCount, greater]) == null, "combine repeated matching yields only, no conflicting labels or digits");
        test(heart.Tag == "warding-rune-of-heart" && greater.Tag == "greater-ward-rune" && greater.Count == 2 &&
            flux.Tag == "thaumaturgic-flux-18" && flux.Count == 1, "preserve tier and separate recipe yield");
        var gems = new[] { "Дождь клинков", "Барьерные приспешники", "Электрический барьер", "Пустая оболочка",
            "Взрывное преображение", "Осколки анимы" }.Select(name => Runeshapes.Parse("Уровень умения 20: " + name)!).ToArray();
        test(gems.All(c => c is { Uncertain: false, Level: 20, Count: 1 }) && gems.Select(c => c.Skill).SequenceEqual(
            new[] { "Rain of Blades", "Wardbound Minions", "Voltaic Barrier", "Hollow Shell", "Explosive Transmutation", "Animus Splinters" }),
            "all six level 20 gem rewards use the skill lexicon");
        test(Runeshapes.Parse("Skill Level 20: Rain of Blades (2)") is { Skill: "Rain of Blades", Count: 2 } &&
            Runeshapes.Parse("Уровень умения 21: Дождь клинков")?.Skill is null or "" &&
            Runeshapes.Parse("Уровень умения 20: неизвестный камень") is { Uncertain: true, Tag: "" }, "never guess a skill or level");
        RuneChoice[] Frame(params RuneChoice[] rows) =>
            rows.Select((c, i) => c with { Band = new Rectangle(0, 100 + i * 50, 520, 40) }).ToArray();
        var next = Frame(new[] { "Уровень умения 20: Взрывное преображение", "Уровень умения 20: Осколки анимы",
            "Руна памяти Сакаваля (1)", "Руна неба Сакаваля (1)", "Руна эрозии Сакаваля (1)", "Груда веризия",
            "Умение: Дождь клинков", "Поддержка: Рунное насыщение", "Поддержка: Рунное извлечение", "Поддержка: Кулак Калгуура" }
            .Select(Runeshapes.ReadChoice).ToArray());
        var merged = RunePages.Merge(Frame([..gems, next[2]]), next);
        test(merged.Length == 14 && merged.All(c => c.Recognized) && merged.Skip(4).SequenceEqual(next) &&
            merged[0].Tag != merged[10].Tag && RunePages.Merge(merged, next).SequenceEqual(merged), "7 + 10 rewards with 3 overlapping lines");
        test(merged[9] is { Pile: true, Count: 0, Tag: "verisium" } && merged[10] is { Level: 0, Count: 1, Skill: "Rain of Blades", Support: false } &&
            merged.Skip(11).All(c => c.Support && c.Count == 1) && merged.Skip(11).Select(c => c.Skill)
                .SequenceEqual(new[] { "Runic Infusion", "Runic Extraction", "Fist Of Kalguur" }), "typed rewards without quantity or level");
        test(Runeshapes.ReadChoice("Verisium Pile").Pile && Runeshapes.ReadChoice("Skill: Rain of Blades").Tag == next[6].Tag &&
            Runeshapes.ReadChoice("Support: Runic Infusion").Tag == next[7].Tag, "English equivalents");
        test(Runeshapes.ReadChoice("Умение: Рунное извлечение").Tag == "" && Runeshapes.ReadChoice("Поддержка: Дождь клинков").Tag == "" &&
            Runeshapes.ReadChoice("Новая награда") is { Uncertain: true, Name: "Новая награда", Tag: "" }, "unmatched text stays visible without a trade id");
        test(RunePages.Merge(Frame(heart, next[5], next[6]), Frame(next[5], next[6], greater)).Length == 4 &&
            Runeshapes.Consensus([next[5], onlyCount, onlyCount]) == null, "pile can anchor a scroll but its size stays unknown");
        var a = Frame(gems[0], gems[1], gems[2], gems[3]);
        var b = Frame(gems[2], gems[3], gems[4], gems[5], heart);
        var all = RunePages.Merge(a, b);
        test(all.Length == 7 && all.Take(2).All(c => c.Band.IsEmpty) && all.Skip(2).SequenceEqual(b), "scroll down and discard old badge positions");
        test(RunePages.Merge(all, b).SequenceEqual(all) && RunePages.Merge(b, a).Select(c => c.Tag).SequenceEqual(all.Select(c => c.Tag)),
            "repeat without duplicates and scroll up");
        test(RunePages.Merge(all, a).Take(4).SequenceEqual(a) && RunePages.Merge(all, a).Length == 7, "scroll back into accumulated rows");
        test(RunePages.Merge(a, Frame(gems[3], heart)).Length == 2 && RunePages.Merge(a, Frame(gems[3], gems[2], heart)).Length == 3,
            "a single shared reward or wrong order starts a new list");
        var otherLevel = Runeshapes.Parse("Уровень умения 19: Пустая оболочка")!;
        test(RunePages.Merge(a, Frame(gems[2], otherLevel, heart)).Length == 3 &&
            RunePages.Merge(a, Frame(gems[2], gems[3] with { Count = 2 }, heart)).Length == 3,
            "same title but different quantity or level never anchors a merge");
        test(RunePages.Merge(Frame(heart, greater, heart, greater), Frame(heart, greater)).Length == 2 &&
            RunePages.Merge(Frame(greater, heart, heart), Frame(heart, heart, flux)).Length == 3, "refuse ambiguous and identical anchors");
        test(RunePages.Merge(Frame(heart, heart, greater), Frame(heart, greater, heart)).Length == 4 &&
            RunePages.Merge(a, Frame(gems[2], gems[3] with { Uncertain = true }, heart)).Length == 3, "keep real repetitions and ignore uncertain anchors");
        var partial = Runeshapes.Summary(all.Select((c, i) => new RewardRow(c, i == 0 ? 10 : 1, true, 10)).ToArray(), new(end, new()), false, false);
        test(partial.Rewards[0].Tentative && partial.Rewards[0].Choice.Band.IsEmpty && partial.Details.Contains("вверх"),
            "global best above viewport carries no badge position");
        var book = new ExchangeBook(end, new()
        {
            ["exalted"] = new() { ["chaos"] = new(20,1) },
            ["divine"] = new() { ["chaos"] = new(1,16) },
            ["verisium"] = new() { ["chaos"] = new(1000,1) },
            [heart.Tag] = new() { ["chaos"] = new(1,2), ["exalted"] = new(150,1500) },
            [greater.Tag] = new() { ["chaos"] = new(40,8) }
        }, 2);
        var q = Runeshapes.Compare([heart, greater], book, false);
        var withPile = Runeshapes.Compare([heart, greater, next[5]], book, false);
        test(withPile.Rewards[2] is { Unit: .001, Total: 0, Marked: false } && withPile.Rewards[2].Display.Contains("/шт.") &&
            withPile.Rewards[0].Tentative && !withPile.Rewards[0].Best && withPile.Reason.Contains("501"),
            "pile compares by unit and computes the strictly higher quantity from unrounded stack totals");
        test(!Runeshapes.Compare([heart, greater, next[5], onlyCount], book, false).Rewards.Any(r => r.Marked) &&
            !Runeshapes.Compare([next[5]], book, false).Rewards.Any(r => r.Marked), "no ranking with other unknowns or a lone pile");
        test(q.Rewards[0] is { Display: "10 ex", Tentative: true, Volume: 150 } && q.Rewards[1].Display == "8 ex",
            "liquid pair outranks one extreme exchange, full stack display");
        test(RewardPrices.Format(1.999999, book) == "2 хаоса" && RewardPrices.Format(16, book) == "1 div" &&
            RewardPrices.Format(.99999, book) == "1 хаос", "compact display selects currency after rounding");
        var feed = new Feed(JsonNode.Parse("""
            {"core":{"primary":"divine","rates":{"chaos":16}},"lines":[{"id":"warding-rune-of-heart","primaryValue":0.0625,"volumePrimaryValue":0.125}]}
            """)!.AsObject(), DateTimeOffset.UtcNow.AddMinutes(-10));
        var refreshed = RewardPrices.Fill(q.Rewards[0], feed, book);
        test(refreshed.Total == 1 && refreshed.Thin && refreshed.RuneStamp == feed.Stamp &&
            RewardPrices.Fill(q.Rewards[1], feed, book) == q.Rewards[1], "rune snapshot exact tag and thin volume");
        var choice = Runeshapes.Summary([refreshed,q.Rewards[1]], book, false, true);
        test(choice.Rewards[0].Tentative && choice.Reason.Contains("№2") && choice.Source.Contains("poe.ninja"),
            "thin leader provides a more liquid alternative");
        test(RewardPrices.Fill(q.Rewards[0], feed with { Stamp = feed.Stamp.AddHours(-25) }, book) == q.Rewards[0],
            "discard expired rune snapshot");
        var old = new ExchangeBook(end - 3600, new() { [flux.Tag] = new() { ["chaos"] = new(3,6) } });
        var prior = RewardPrices.For(flux, book, [old]);
        test(prior.Total == 2 && prior.Backup && RewardPrices.For(flux, book, [old with { End = end - 21600 }]).Total == 0,
            "limited history only from the same six-hour window");
        foreach (var missing in new[] { heart with { Count = 0 }, heart with { Uncertain = true }, heart with { Tag = "" } })
            test(!Runeshapes.Compare([greater,missing], book, false).Rewards.Any(r => r.Marked), "no badge with unreadable choice");
        test(!Runeshapes.Compare([heart,heart], book, false).Rewards.Any(r => r.Marked) &&
            !Runeshapes.Compare([heart,greater], book with { End = end - 3600 }, false).Rewards.Any(r => r.Marked),
            "no leader on ties or stale snapshots");
    }

    internal static async Task Gems(Action<bool, string> test)
    {
        var gem = Runeshapes.Parse("Уровень умения 20: Дождь клинков")!;
        var target = RuneGems.Target(gem);
        var query = RuneGems.Query(target);
        var filters = query["filters"]!;
        var level = filters["misc_filters"]!["filters"]!["gem_level"]!;
        test(query["type"]!.ToString() == "Rain of Blades" && level["min"]!.ToString() == "20" && level["max"]!.ToString() == "20" &&
            filters["type_filters"]!["filters"]!["quality"]!["max"]!.ToString() == "0", "cut gem search exact level and quality");
        var sample = JsonNode.Parse("""
            {"id":"a","item":{"baseType":"Rain of Blades","extended":[],"sockets":[{},{}],
            "properties":[{"name":"Level","values":[["20 (Max)",0]]}]},"listing":{"price":{"type":"~b/o","currency":"chaos","amount":3},
            "account":{"name":"alice"}}}
            """)!.AsObject();
        sample["item"]!["league"] = Common.League;
        sample["listing"]!["indexed"] = DateTimeOffset.UtcNow.ToString("O");
        test(TradeClient.Parse(sample, target, []) is { Amount: 3 }, "cut gem listings have no rarity");
        var skill = RuneGems.Target(Runeshapes.ReadChoice("Умение: Дождь клинков"));
        var support = RuneGems.Target(Runeshapes.ReadChoice("Поддержка: Рунное насыщение"));
        foreach (var unlevelled in new[] { skill, support })
        {
            var search = RuneGems.Query(unlevelled);
            var misc = search["filters"]!["misc_filters"]!["filters"]!;
            test(search["type"]!.ToString() == unlevelled.BaseEn && misc["gem_level"] == null &&
                misc["corrupted"]!["option"]!.ToString() == "false" &&
                search["filters"]!["type_filters"]!["filters"]!["quality"]!["max"]!.ToString() == "0",
                "omit only level for unlevelled recipe");
        }
        var supportLot = sample.DeepClone().AsObject();
        supportLot["item"]!["baseType"] = "Runic Infusion";
        supportLot["item"]!["properties"] = JsonNode.Parse("""
            [{"name":"[SupportGem|Support], [Attack]","values":[]},{"name":"[SupportGemCategory|Category]","values":[["Runic Infusion",0]]}]
            """);
        supportLot["item"]!["sockets"] = null;
        test(TradeClient.Parse(supportLot, support, []) is { Amount: 3 } && TradeClient.Parse(supportLot, skill, []) == null &&
            TradeClient.Parse(sample, support, []) == null, "support without a Level property still needs matching gem identity");
        var lower = sample.DeepClone().AsObject();
        lower["item"]!["properties"]![0]!["values"]![0]![0] = "15";
        test(TradeClient.Parse(lower, skill, []) != null && TradeClient.Parse(lower, target, []) == null,
            "same skill with and without a specified level has different matching rules");
        foreach (Action<JsonNode> change in new Action<JsonNode>[] {
            x => x["baseType"] = "Other", x => x["properties"]![0]!["values"]![0]![0] = "19",
            x => x["corrupted"] = true, x => x["sockets"]!.AsArray().Add(new JsonObject()),
            x => x["properties"]!.AsArray().Add(JsonNode.Parse("""{"name":"Quality","values":[["+15%",0]]}""")),
            x => x["properties"] = null })
        {
            var copy = sample.DeepClone().AsObject();
            change(copy["item"]!);
            test(TradeClient.Parse(copy, target, []) == null, "reject a noncomparable gem");
        }
        var ids = new[] { "a", "b", "c", "d" };
        var fake = new TradeChecks.Fake((_, n) => n == 1
            ? TradeChecks.Reply(new { id = "test", total = 4, result = ids })
            : TradeChecks.Reply(new { result = ids.Select(id =>
            {
                var copy = sample.DeepClone();
                copy["id"] = id;
                copy["listing"]!["account"]!["name"] = id;
                return copy;
            }).ToArray() }));
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var cache = new TradeCache(path);
            var market = new RuneGems(new TradeClient(fake), cache);
            RewardRow[] Rows() => [new(gem, 0, false, 0), new(gem with { Count = 2 }, 0, false, 0)];
            var rows = Rows();
            int progress = 0;
            await market.Fill(rows, null, false, _ => progress++, default, () => Task.FromResult<Feed?>(null));
            test(fake.Count == 2 && progress == 1 && rows[0].Unit == 3 && rows[1].Total == 6, "one lookup per skill and level including multiple stacks");
            foreach (bool offline in new[] { false, true })
            {
                var again = Rows();
                await market.Fill(again, null, offline, _ => throw new Exception("unexpected pending request"), default, () => throw new Exception("unexpected rates request"));
                test(again[0].Unit == 3 && again[1].Total == 6 && fake.Count == 2 &&
                    Runeshapes.Summary(again, null, offline, false).Source.Contains("кэша"), "repeat gem cache without Trade or conversion requests");
            }
            test(cache.Gem(skill, DateTimeOffset.UtcNow) == null && cache.Gem(target, DateTimeOffset.UtcNow.AddMinutes(31)) == null &&
                cache.Gem(RuneGems.Target(Runeshapes.Parse("Уровень умения 19: Дождь клинков")!), DateTimeOffset.UtcNow) == null, "gem cache expiration and level separation");
            var unavailable = Rows();
            unavailable[0] = new(Runeshapes.Parse("Уровень умения 19: Дождь клинков")!, 0, false, 0);
            await market.Fill(unavailable, null, true, _ => throw new Exception(), default, () => throw new Exception());
            test(unavailable[0].Unit == 0 && !Runeshapes.Summary(unavailable, null, true, true).Rewards.Any(r => r.Marked),
                "offline cache miss cannot pick a false winner");
            var limited = new TradeChecks.Fake((_, _) => new(System.Net.HttpStatusCode.TooManyRequests));
            var blocked = new RuneGems(new TradeClient(limited), cache);
            var issue = await blocked.Fill(unavailable, null, false, _ => { }, default, () => Task.FromResult<Feed?>(null));
            test(issue.Problem?.RetryAt != null && unavailable[1].Unit == 3 && limited.Count == 1,
                "Shift+F3 retains cached gem prices and surfaces the shared Trade timer");
        }
        finally { System.IO.File.Delete(path); }
    }
}
