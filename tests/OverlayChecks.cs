using ChaosLens;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

internal static class OverlayChecks
{
    internal static async Task Run(Action<bool, string> test)
    {
        var old = JsonSerializer.Deserialize<Desktop.Settings>("""{"Key":5,"Offline":true,"Auto":false}""")!;
        test(old is { Key: 5, Offline: true, Auto: false, CheckUpdates: true, Position: null }, "upgrade user preferences");
        var saved = old with { Position = new("second", 115, 77), CheckUpdates = false };
        test(JsonSerializer.Deserialize<Desktop.Settings>(JsonSerializer.Serialize(saved)) == saved, "remember monitor position");
        var area = new Rectangle(-1920, -180, 1920, 1040);
        test(saved.Position.Resolve(area, 434, 650) == new System.Drawing.Point(-1805, -103), "negative monitor origin");
        test(new CardPosition("missing", 4000, -900).Resolve(area, 434, 650) == new System.Drawing.Point(-434, -180), "clamp after display change");
        test(new CardPosition("a", 0, 2000).Resolve(area, 434, 650).Y == 210, "fit tall card");
        var all = PriceDistribution.Create([2.67, 2.67, 2.67], 2.67)!;
        test(all.Bins.Length == 1 && all.Nearest(.5).Count == 3 && all.Bins[0].Label == "2.67 хаоса", "single price bin");
        var d = PriceDistribution.Create([600, 0, 2, 1, 2, 7, double.NaN], 3)!;
        test(d.Count == 5 && d.Bins.Sum(b => b.Count) == 5, "invalid prices ignored");
        test(d.Nearest(0).Low == 1 && d.Nearest(1).High == 600, "nearest visible bar");
        test(PriceDistribution.Create([1, 2], 2) == null && PriceDistribution.Create([1, 2, 3], null) == null, "insufficient information");
        var currency = CurrencyQuote();
        test(currency.History.Length == 5 && currency.History.All(p => p.Rate.Id == "divine" && !p.Rate.Converted), "same direct exchange pair");
        test(currency.History[0].End == currency.History[^1].End - 6 * 3600 && currency.History[0].Rate.Units == 20000, "gaps and volumes");
        var unrelated = new Quote();
        Exchange.AttachHistory(unrelated, "chaos", new(3600, new() { ["chaos"] = new() { ["divine"] = new(20000, 1270) } }),
            t => t == 0 ? new(t, new() { ["chaos"] = new() { ["exalted"] = new(100, 2200) } }) : null);
        test(unrelated.History.Length == 0, "no cross-pair trend");

        var payload = "setup test"u8.ToArray();
        string hex = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        string json = JsonSerializer.Serialize(new
        {
            draft = false, prerelease = false, tag_name = "v1.10.0",
            assets = new[] { new { name = "ChaosLens-Setup.exe", state = "uploaded", size = payload.Length,
                digest = "sha256:" + hex, browser_download_url = "https://github.com/psiu7217/ChaosLens/releases/download/v1.10.0/ChaosLens-Setup.exe" } }
        });
        var current = new Version(1, 9, 0);
        var release = AppUpdates.Parse(json, current)!;
        test(release.Version == new Version(1, 10, 0), "compare numeric version");
        test(AppUpdates.Parse(json, release.Version) == null && AppUpdates.Parse(json, new(2, 0, 0)) == null, "no downgrade or repeat");
        test(AppUpdates.Parse(json.Replace("false", "true"), current) == null &&
            AppUpdates.Parse(json.Replace("v1.10.0", "v1.10.0-rc"), current) == null, "stable releases only");
        foreach (var bad in new[] { json.Replace("psiu7217", "someone"), json.Replace("sha256:", ""), json.Replace("uploaded", "open"), json.Replace("https://", "http://") })
        {
            bool refused = false;
            try { AppUpdates.Parse(bad, current); }
            catch (InvalidDataException) { refused = true; }
            test(refused, "reject untrusted or incomplete release");
        }
        var dir = Directory.CreateTempSubdirectory("ChaosLens-test-");
        try
        {
            foreach (var bad in new[] { release with { Digest = new string('0', 64) }, release with { Size = payload.Length - 1 }, release with { Size = payload.Length + 1 } })
            {
                bool refused = false;
                try { await AppUpdates.SaveVerified(new MemoryStream(payload), dir.FullName, bad, new Progress<int>(), default); }
                catch (InvalidDataException) { refused = true; }
                test(refused && dir.GetFiles().Length == 0, "no installer on corrupt download");
            }
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            try { await AppUpdates.SaveVerified(new MemoryStream(payload), dir.FullName, release, new Progress<int>(), cancel.Token); }
            catch (OperationCanceledException) { }
            test(dir.GetFiles().Length == 0, "no leftover after cancellation");
            var path = await AppUpdates.SaveVerified(new MemoryStream(payload), dir.FullName, release, new Progress<int>(), default);
            test(File.ReadAllBytes(path).SequenceEqual(payload) && dir.GetFiles().Length == 1, "verified package");
            File.Delete(path);
        }
        finally { dir.Delete(); }
    }

    static ExchangeBook Hour(long end, double divine) => new(end, new()
    {
        ["chaos"] = new() { ["divine"] = new(20000, divine), ["exalted"] = new(3600, 96768) }
    });

    static Quote CurrencyQuote()
    {
        var now = Exchange.Boundary;
        var book = Hour(now, 1330);
        var quote = Exchange.QuoteFor(Item.Parse("Класс предмета: Валюта\nРедкость: Валюта\nСфера хаоса\n--------\nРазмер стопки: 10/20"),
            book, includeHistory: false)!;
        Exchange.AttachHistory(quote, "chaos", book, t => ((now - t) / 3600) switch
        {
            1 => Hour(t, 1300), 2 => Hour(t, 1315), 5 => Hour(t, 1270), 6 => Hour(t, 1260), _ => null
        });
        return quote;
    }

    internal static void Render(string folder)
    {
        Exception? error = null;
        var ui = new Thread(() =>
        {
            try
            {
                Directory.CreateDirectory(folder);
                var card = new Card();
                void Save(string name) => card.RenderFile(Path.Combine(folder, name + ".png"));
                card.Paint(Card.Example());
                Save("example");
                card.InspectChart(card.Chart.ActualWidth * .5);
                Save("example-hover");
                if (!card.ChartLegend.Text.Contains("из 12")) throw new Exception("no histogram detail");
                card.InspectChart(null);
                if (card.TitleText.FontFamily.Source != "Segoe UI" || card.Amount.FontFamily.Source != "Segoe UI" ||
                    card.Side.FontFamily.Source != "Segoe UI") throw new Exception("inconsistent card font");
                int checks = 0, installs = 0;
                card.OnCheckUpdates = () => checks++;
                card.OnUpdate = () => installs++;
                card.CheckButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (checks != 1 || installs != 0 || card.Pinned) throw new Exception("check must not install or pin");
                var newer = new Version(1, 7, 0);
                card.SetUpdate(newer, -1, "Проверяю обновления на GitHub…", checking: true);
                if (card.CheckButton.IsEnabled || card.UpdateBox.Visibility != Visibility.Visible ||
                    card.UpdateButton.Visibility != Visibility.Collapsed) throw new Exception("check in progress");
                card.SetUpdate(null, -1, $"Установлена последняя версия  ·  {AppUpdates.Current}");
                Save("up-to-date");
                if (!card.CheckButton.IsEnabled || card.UpdateButton.Visibility != Visibility.Collapsed)
                    throw new Exception("no installer for current version");
                card.SetUpdate(newer, -1);
                Save("new-release");
                if (card.UpdateButton.Visibility != Visibility.Visible || !card.UpdateButton.IsEnabled || installs != 0)
                    throw new Exception("offer requires confirmation");
                card.UpdateButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (installs != 1 || checks != 1) throw new Exception("update action");
                card.SetUpdate(newer, 41);
                if (card.CheckButton.IsEnabled || card.UpdateButton.IsEnabled || !card.UpdateText.Text.Contains("41%"))
                    throw new Exception("update progress");
                card.SetUpdate(null, -1);
                if (!card.CheckButton.IsEnabled || card.UpdateBox.Visibility != Visibility.Collapsed) throw new Exception("reset check");
                card.Paint(CurrencyQuote());
                Save("currency");
                card.InspectChart(card.Chart.ActualWidth - 1);
                Save("currency-hover");
                if (!card.ChartLegend.Text.Contains(Rate.Format(20000)) || !card.ChartTitle.Text.Contains("div")) throw new Exception("no GGG volume");
                card.Paint(new Quote
                {
                    Name = "Рунотворческие комбинации", Source = "Биржа GGG   ·   30.12  18:00–19:00", Hourly = true,
                    Rewards = [new(new("Сага Утреда", "", 1), 10.64, false, 100, true), new(new("Большая сфера хаоса", "", 3), 2.928, false, 450)],
                    Details = "Разница с ближайшим вариантом   +1.86 хаоса", Foot = "Стоимость наград  ·  средний курс за час"
                }, "Shift+F3");
                Save("runeshapes");
                card.Pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (!card.Pinned || card.Plot.Visibility != Visibility.Collapsed) throw new Exception("pin or chart state");
                card.Pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (card.Pinned) throw new Exception("unpin");
                var longCard = Card.Example();
                longCard.Examples = Enumerable.Repeat("Лот", 20).ToArray();
                card.Paint(longCard);
                card.LimitHeight(375);
                card.More.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Save("small-screen");
                if (card.Panel.ActualHeight > 375 || card.BodyScroll.ScrollableHeight <= 0) throw new Exception("scroll");
            }
            catch (Exception ex) { error = ex; }
        });
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        ui.Join();
        if (error != null) throw error;
        Console.WriteLine("WPF checks OK");
    }
}
