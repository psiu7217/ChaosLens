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

        long end = Exchange.Boundary;
        var heart = Runeshapes.Parse("Барьерная руна сердца (1)")!;
        var greater = Runeshapes.Parse("Большая руна барьера (2)")!;
        var flux = Runeshapes.Parse("Чародейский расплав (Уровень 18) (1)")!;
        test(heart.Tag == "warding-rune-of-heart" && greater.Tag == "greater-ward-rune" && greater.Count == 2 &&
            flux.Tag == "thaumaturgic-flux-18" && flux.Count == 1, "preserve tier and separate recipe yield");
        var book = new ExchangeBook(end, new()
        {
            ["exalted"] = new() { ["chaos"] = new(20,1) },
            ["divine"] = new() { ["chaos"] = new(1,16) },
            [heart.Tag] = new() { ["chaos"] = new(1,2), ["exalted"] = new(150,1500) },
            [greater.Tag] = new() { ["chaos"] = new(40,8) }
        }, 2);
        var q = Runeshapes.Compare([heart, greater], book, false);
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
}
