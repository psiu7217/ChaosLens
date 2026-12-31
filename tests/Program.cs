using ChaosLens;
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Nodes;
if (args is ["--verify-release"])
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
    var release = await AppUpdates.Check(new Version(0, 0, 0), timeout.Token) ?? throw new Exception("No release");
    Console.WriteLine($"Downloading {release.Version} for verification only");
    var file = await AppUpdates.Download(release, new Progress<int>(), timeout.Token);
    Console.WriteLine($"Verified {new FileInfo(file).Length} bytes");
    File.Delete(file);
    return;
}
if (args.Length == 2 && args[0] == "--cards")
{
    OverlayChecks.Render(args[1]);
    return;
}
if (args.Length == 2 && args[0] == "--runes")
{
    using var image = new System.Drawing.Bitmap(args[1]);
    foreach (int h in new[] { 0, 1440, 1080, 2160, 900, 720 })
    {
        using var sample = new System.Drawing.Bitmap(h == 0 ? image.Width : (int)(h * .82), h == 0 ? image.Height : h);
        using (var g = System.Drawing.Graphics.FromImage(sample))
        {
            double scale = h == 0 ? 1 : h / 1440d;
            g.DrawImage(image, 0, 0, (int)(image.Width * scale), (int)(image.Height * scale));
        }
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var lines = await RuneReader.Read(sample, CancellationToken.None);
        long first = clock.ElapsedMilliseconds;
        var again = await RuneReader.Read(sample, CancellationToken.None);
        if (!again.SequenceEqual(lines)) throw new Exception("inconsistent OCR replay");
        int exactCount = lines.Count(l => Runeshapes.Parse(l.Text)?.Recognized == true);
        Console.WriteLine($"Height {h}  Labels {lines.Count}, exact {exactCount}, {first} ms, repeat {clock.ElapsedMilliseconds - first} ms");
        foreach (var line in lines) Console.WriteLine($"  y={line.Band.Top} {line.Text}: {Runeshapes.Parse(line.Text)?.Tag}");
    }
    return;
}
if (args.Length == 2 && args[0] is "--trade" or "--trade-strict")
{
    var it = Item.Parse(File.ReadAllText(args[1]));
    var stats = Comparison.ForTrade(it);
    bool strict = args[0] == "--trade-strict";
    var body = Comparison.Query(it, stats, strict: strict)!;
    Console.WriteLine(body.ToJsonString());
    var (page, offers) = await new TradeClient().Lookup(it, strict ? [] : stats, body, CancellationToken.None);
    Console.WriteLine("https://www.pathofexile.com/trade2/search/poe2/" + Uri.EscapeDataString(Common.League) + "/" + page.Id);
    Console.WriteLine($"Results {page.Total}   fetched {offers.Count}");
    foreach (var o in offers) Console.WriteLine($"{o.Base}   {o.Amount} {o.Currency}   {o.Indexed:dd.MM HH:mm}   {string.Join(" / ", o.Rolls)}");
    return;
}

if (args.Length > 0 && args[0] == "--profile")
{
    foreach (Match m in Regex.Matches(File.ReadAllText(args[1]), @"~~~text\s*([\s\S]*?)~~~"))
    {
        if (!m.Groups[1].Value.Contains("Класс предмета:")) continue;
        var i = Item.Parse(m.Groups[1].Value); var q = await Valuation.Snapshot(i, true);
        Console.WriteLine($"{q.Name} / {i.Segment} / {q.Headline} / {q.Offer} / {q.Status} / {q.Details} / {q.Extra} / {q.Reason}");
        Console.WriteLine(string.Join("; ", q.Keys.Select(k => k.Summary + " ID=" + k.TradeId)));
        Console.WriteLine(string.Join(" / ", i.Values.Where(s => s.Value > 0).Select(s => s.Key + "=" + s.Value)));
        if (i.Unknown.Count > 0) Console.WriteLine("??? " + string.Join(" | ", i.Unknown));
    }
    return;
}
if (args.Contains("--update")) { Console.WriteLine(await Feeds.Update()); return; }
if (args.Contains("--online"))
{
    foreach (var item in new[] { "Божественная сфера", "Сфера возвышения", "Сфера хаоса", "Большая руна шторма", "Охотник за головами\nТяжёлый ремень", "Волшебная кровь\nПрактичный ремень" })
    {
        var i = Item.Parse("Класс предмета: Проверка\nРедкость: " + (item.Contains('\n') ? "Уникальный" : "Валюта") + "\n" + item + "\n--------\nРазмер стопки: 1/10");
        var q = await Valuation.Snapshot(i);
        Console.WriteLine(i.English + " " + i.Tag + " " + q.Headline + " " + q.Extra + " " + q.Details + " " + q.Reason);
        if (q.Value == null) Environment.ExitCode = 1;
    }
    return;
}
int checks = 0;
if (args.Contains("--grid"))
{
    var model = MarketModel.Open("boots_ar_only", MarketModel.DefaultFile)!;
    var feed = await Feeds.Get("Currency", true);
    List<Quote> grid = new();
    foreach (int move in new[] { 15, 20, 25, 30, 35 }) foreach (int hp in new[] { 40, 60, 80, 100, 120, 140 })
        foreach (int res in new[] { 15, 25, 35, 55, 75 })
        {
            var boot = Item.Parse($"Item Class: Boots\nRarity: Rare\nSample\nOrnate Greaves\n--------\nArmour: 256\n--------\nItem Level: 78\n--------\n+{hp} to maximum Life\n{move}% increased Movement Speed\n+{res / 2}% to Cold Resistance\n+{res - res / 2}% to Fire Resistance");
            var q = new Quote { Keys = Comparison.ForSnapshot(boot) };
            SnapshotPricing.Rare(boot, q, model.Evaluate(boot, q.Keys), feed);
            grid.Add(q);
        }
    foreach (var g in grid.GroupBy(q => q.Reason == "" ? "Reference" : q.Reason)) Console.WriteLine(g.Key + " " + g.Count());
    foreach (var q in grid.Where(s => s.Value > 0).Take(5)) Console.WriteLine(string.Join(" ", q.Keys.Select(k => k.Summary)) + " => " + q.Headline + " " + q.Extra);
    return;
}
void Test(bool b, string msg) { if (!b) throw new Exception(msg); checks++; }
using (var zip = ZipFile.OpenRead(MarketModel.DefaultFile))
{
    var models = zip.Entries.Where(x => x.FullName.EndsWith("model.json")).Select(x => x.FullName.Split('/')[3]).ToArray();
    foreach (string id in models)
    {
        var model = MarketModel.Open(id, MarketModel.DefaultFile)!;
        Test(model.Control(0).Prediction > 0, id);
    }
    Console.WriteLine($"{models.Length} models OK");
}
var ring = MarketModel.Open("ring", MarketModel.DefaultFile)!;
double[] predictions = [602.46, 345.9, 35.84, 143.98, 215.65, 254.43, 423.46, 295.4, 51.26, 174.22];
for (int j = 0; j < predictions.Length; j++)
{
    double actual = ring.Control(j).Prediction;
    Test(Math.Abs(actual - predictions[j]) < .02, "Ring control " + j + " got " + actual);
}
var ru = Item.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "boots-ru.txt")));
var en = Item.Parse("""
Item Class: Boots
Rarity: Rare
Ember Trail
Ornate Greaves
--------
Armour: 256
--------
Item Level: 80
--------
+130 to maximum Life
30% increased Movement Speed
+32% to Cold Resistance
+21% to Chaos Resistance
+21 to Strength
""");
Test(en.Segment == ru.Segment && ru.Segment == "boots_ar_only", "base and defences");
Test(en.Unknown.Count == 0 && ru.Unknown.Count == 0, "unparsed");
Test(en.Values.OrderBy(k => k.Key).SequenceEqual(ru.Values.OrderBy(k => k.Key)), "RU/EN parity");
var keys = Comparison.ForSnapshot(ru);
Test(keys.Length == 4 && keys[0].Roll == 30 && keys[0].Min == 30 && keys[1].Roll == 130 && keys[2].Roll == 21 && keys[3].Roll == 32, "selection");
var ev = MarketModel.Open(ru.Segment, MarketModel.DefaultFile)!.Evaluate(ru, keys);
Test(ev.Total == 12142 && ev.Neighbours.Length >= 8 && ev.Covered == 4 && !ev.Outside, "nearby");
Console.WriteLine($"Boots: {ev.Neighbours.Length}/{ev.Total}   model {ev.Forecast:N2} ex");
var helm = Item.Parse("""
Класс предмета: Шлемы
Редкость: Редкий
Волк
Ржавый большой шлем
--------
Броня: 283 (augmented)
--------
Уровень предмета: 70
--------
+18% к сопротивлению огню (rune)
--------
+48(42-49) к максимуму здоровья
+86(80-99) к максимуму здоровья
+27(26-30)% к сопротивлению молнии
+16(13-17)% к сопротивлениям холоду и хаосу
+33(31-35)% к сопротивлению холоду
""");
Test(helm.Ele == 94 && helm.V(Comparison.Chaos) == 16 && helm.V(Comparison.Life) == 134, "aggregate mods and dual resist");
var weapon = Item.Parse("""
Класс предмета: Двуручные мечи
Редкость: Редкий
Свирепый меч
Фламберг
--------
Качество: +20% (augmented)
Физический урон: 292-584 (augmented)
Урон от холода: 32-51 (cold)
Шанс крит. попадания: 8.00%
Атак в секунду: 1.59 (augmented)
--------
Уровень предмета: 82
--------
+3 к уровню всех умений атак
Расколотый предмет
""");
Test(Math.Abs(weapon.Physical - 696.42) < .01 && weapon.Fractured && weapon.Crit == 8 && Comparison.ForSnapshot(weapon)[0].Roll == 3, "DPS & skill");
Test(Math.Abs(weapon.V("dps_physical") - 580.35) < .01, "quality");
Test(Item.Parse("Редкость: Валюта\nБожественная сфера\n--------\nРазмер стопки: 4/10").Stack == 4, "stack");
Test(Item.Parse("Редкость: Редкий\nКольцо с топазом\n--------\nНеопознано (Ранг 3)").Unid, "unid");
Test(Item.Parse("Rarity: Rare\nSomething\nTopaz Ring\n--------\nCorrupted").Corrupt, "corrupt");
Test(Item.Parse("Редкость: Уникальный\nОхотник за головами\nТяжёлый ремень\n--------").English == "Headhunter", "unique");
Test(!WindowsInput("hello") && !WindowsInput(new string('x', 33000)), "reject invalid clipboard");
bool WindowsInput(string s) { try { Item.Parse(s); return true; } catch (InvalidDataException) { return false; } }
JsonNode Query(bool strict)
{
    var links = new Quote();
    Comparison.AttachTradeLinks(links, ru, Comparison.ForTrade(ru));
    var url = strict ? links.Strict : links.Trade;
    Test(url.StartsWith("https://www.pathofexile.com/trade2/search/poe2/Conquerors%20of%20Wraeclast/"), "league");
    var b = url.Split('/').Last().Replace('-', '+').Replace('_', '/');
    using var gz = new GZipStream(new MemoryStream(Convert.FromBase64String(b.PadRight((b.Length + 3) / 4 * 4, '='))), CompressionMode.Decompress);
    return JsonNode.Parse(gz)!;
}
var broad = Query(false); var exact = Query(true);
Test(broad["type"] == null && broad["stats"]![0]!["filters"]!.AsArray().Count == 5, "all live search stats");
Test(exact["type"]!.ToString() == "Ornate Greaves" && exact["stats"]![0]!["filters"]!.AsArray().Count == 5, "all strict stats with base");
Test(!broad.ToJsonString().Contains("Рассветный") && broad["status"]!["option"]!.ToString() == "securable", "no item name in rare link");
Test(Valuation.Quick(2.67) == 2 && Valuation.Quick(1.95) > 1.5 && Valuation.Quick(3.9) >= 3, "no extreme rounding");
var rates = new Feed(JsonNode.Parse("""{"core":{"primary":"divine","rates":{"exalted":400,"chaos":20}}}""")!.AsObject(), DateTimeOffset.UtcNow);
var dense = new Evidence(2.67 * 20, Enumerable.Repeat(2.67 * 20, 14).ToArray(), 20, 400, DateTimeOffset.UtcNow, 15000, 4, false, []);
Quote Sim(Evidence e, Item? other = null, Feed? feed = null)
{
    var quote = new Quote { Keys = keys };
    SnapshotPricing.Rare(other ?? ru, quote, e, feed ?? rates); return quote;
}
Test(Sim(dense).Quick == null && Sim(dense).Headline == "2.67 хаоса", "snapshot reference without a live discount");
Test(Sim(dense with { Neighbours = [.01, .01, 53.4, 53.4, 53.4, 53.4, 53.4, 53.4, 53.4, 53.4, 53.4, 53.4, 99999] }).Value > 2.65, "bait resilience");
Test(Sim(dense with { Neighbours = [20, 40] }).Quick == null, "sparse");
Test(Sim(dense with { Forecast = 240 }) is { Quick: null, Value: null } conflict &&
    conflict.Reason.Contains("расходятся") && conflict.Extra.Length > 0, "disagreement shows observed prices rather than the larger estimate");
Test(Sim(dense with { Outside = true }).Value == null, "out-of-distribution");
Test(Sim(dense with { Stamp = DateTimeOffset.UtcNow.AddDays(-11) }).Value == null, "expired");
Test(Sim(dense with { Stamp = DateTimeOffset.UtcNow.AddDays(-4) }).Quick == null, "old");
Test(Sim(dense with { Covered = 1 }).Value == null, "insufficient stats");
Test(Sim(dense, weapon) is { Quick: null, Value: null, Lots.Length: 0 }, "fractured items require verified trade data");
Test(Sim(dense, feed: rates with { Stamp = DateTimeOffset.UtcNow.AddHours(-6) }).Quick == null, "old rate");
Test(Sim(dense with { Neighbours = [1, 2, 3, 4, 50, 53, 60, 90, 100, 300, 330, 450] }).Quick == null, "spread");
Test(Sim(dense with { Forecast = 400, Neighbours = Enumerable.Repeat(400d, 10).ToArray() }).Quick == null, "expensive");
Test(Sim(dense with { Forecast = 300, Neighbours = Enumerable.Repeat(300d, 10).ToArray(), DivineInEx = 300 }).Prices[0] == 20, "currency conversion");
Test(Sim(dense with { Neighbours = Enumerable.Repeat(63d, 10).ToArray(), ChaosInEx = 21 }).Prices[0] == 3, "chaos conversion");
var snapshotCards = Sim(ev with { Stamp = DateTimeOffset.UtcNow });
Test(snapshotCards.Lots.Length == 4 && snapshotCards.Lots.All(l => l.Chaos is double c && snapshotCards.Prices.Contains(c)),
    "the snapshot table uses the same FX conversion as the chart");
await TradeChecks.Run(ru, weapon, rates, Test);
ConfidenceChecks.Run(ru, rates, Test);
await ExchangeChecks.Run(ru, rates, Test);
RuneChecks.Run(Test);
await RuneChecks.Gems(Test);
await OverlayChecks.Run(Test);
await ModifierChecks.Run(rates, Test);
await RareChecks.Run(rates, Test);
await BuildChecks.Run(rates, Test);
await AccessoryChecks.Run(rates, Test);
await AmuletChecks.Run(rates, Test);
await FractureChecks.Run(rates, Test);
await WaystoneChecks.Run(rates, Test);
Console.WriteLine(checks + " checks OK.");
