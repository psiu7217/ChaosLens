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
        test(currency.Hours.Length == 5 && currency.Hours.All(h => h.Rates.Length == 2 && h.Rates.All(r => !r.Converted)), "hourly table direct pairs");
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
                if (card.ChartLegend.Text.Contains("2.67") || card.Band.Visibility != Visibility.Collapsed ||
                    card.ConfidenceRow.Visibility != Visibility.Visible || !card.ConfidenceText.Text.Contains("Высокая"))
                    throw new Exception("duplicate estimate or missing rating");
                void Expand() => card.More.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Expand();
                Save("example-lots");
                Expand();
                card.InspectChart(card.Chart.ActualWidth * .5);
                Save("example-hover");
                if (!card.ChartLegend.Text.Contains("из 10")) throw new Exception("no histogram detail");
                card.InspectChart(null);
                if (card.TitleText.FontFamily.Source != "Segoe UI" || card.Amount.FontFamily.Source != "Segoe UI" ||
                    card.Side.FontFamily.Source != "Segoe UI") throw new Exception("inconsistent card font");
                int checks = 0, installs = 0;
                card.OnCheckUpdates = () => checks++;
                card.OnUpdate = () => installs++;
                card.CheckButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (checks != 1 || installs != 0 || card.Pinned) throw new Exception("check must not install or pin");
                var newer = new Version(1, 10, 0);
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
                card.Paint(ConfidenceChecks.Example());
                Save("confidence");
                if (card.Plot.Visibility != Visibility.Collapsed || card.Amount.Text != "0.0427 хаоса" ||
                    card.Side.Text != "1 ex" || card.ConfidenceScale.ScaleX != .94 ||
                    !card.ConfidenceText.Text.Contains("94%") || !card.Summary.Text.Contains("8 продавцов") ||
                    !card.ConfidenceRow.ToolTip.ToString()!.Contains("100%")) throw new Exception("flat market card");
                Expand();
                Save("confidence-lots");
                if (card.DetailRows.Children.Count != 10 || card.MoreCount.Text != "8")
                    throw new Exception("all eight priced sellers must appear in the table");
                card.Paint(ConfidenceChecks.Example(count: 5));
                Save("confidence-medium");
                if (!card.ConfidenceText.Text.Contains("Средняя")) throw new Exception("medium confidence");
                card.Paint(ConfidenceChecks.Example(wide: true));
                Save("confidence-low");
                if (card.Plot.Visibility != Visibility.Visible || !card.ConfidenceText.Text.Contains("Низкая"))
                    throw new Exception("low confidence card");
                card.Paint(CurrencyQuote());
                if (card.ConfidenceRow.Visibility == Visibility.Visible || card.ConfidenceRow.ToolTip != null ||
                    card.PriceBox.Visibility == Visibility.Visible) throw new Exception("rating leaked to currency");
                Save("currency");
                card.InspectChart(card.Chart.ActualWidth - 1);
                Save("currency-hover");
                if (!card.ChartLegend.Text.Contains(Rate.Format(20000)) || !card.ChartTitle.Text.Contains("div")) throw new Exception("no GGG volume");
                Expand();
                Save("hourly");
                if (card.DetailRows.Children.Count != 6 || card.MoreLabel.Text != "История") throw new Exception("hourly history rows");
                card.Paint(new Quote { Name = "История котировок", Daily = [("2026-12-30", 2.67), ("2026-12-29", 2.12)] });
                Expand();
                Save("daily");
                if (card.DetailRows.Children.Count != 3) throw new Exception("daily rows");
                var sample = new Quote
                {
                    Name = "Пример сравнения", Base = "Уникальный предмет", Source = "Демо", ItemLevel = 81,
                    Keys = [new("life", "Здоровье", 115, 0, ""), new("mana", "Мана", 152, 0, ""), new("spirit", "Дух", 33, 0, "")],
                    Trade = "example", Live = true, Details = "Продавцов в расчёте  5    ·    найдено 42",
                    Reason = "Сравни вариант и роллы. Хороший экземпляр может стоить дороже.",
                    Lots = [new("1 aug", [112,152,33], "19 ч", 81), new("1 aug", [119,155,33], "15 ч", 80),
                        new("1 aug", [116,168,33], "13 ч", 70), new("1 aug", [115,141,33], "1 ч", 76), new("1 aug", [117,152,33], "14 ч", 79)],
                    Foot = "Пример  ·  условные свойства предмета"
                };
                card.Paint(sample);
                Expand();
                Save("listings");
                sample.Source = "TRADE  ·  15:10:22";
                if (card.CacheRow.Visibility != Visibility.Collapsed) throw new Exception("fresh price has no refresh action");
                sample.RefreshItem = new Item { Name = sample.Name };
                var cached = sample.AsRecent();
                int refreshes = 0;
                card.OnRefreshPrice = q => { if (q != cached) throw new Exception("wrong item"); refreshes++; };
                card.Paint(cached, offline: true);
                card.RefreshPrice.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (refreshes != 0 || card.RefreshPrice.IsEnabled) throw new Exception("no network in offline mode");
                card.Paint(cached);
                Expand();
                Save("cached-listings");
                if (!card.CacheText.Text.Contains("Кэш TRADE  ·  15:10:22") || card.CacheRow.Visibility != Visibility.Visible)
                    throw new Exception("repeat must retain original search time");
                Grid Row(int i) => (Grid)((Border)card.DetailRows.Children[i]).Child;
                string Text(int r, int c) => (Row(r).Children[c] is Viewbox box ? (TextBlock)box.Child : (TextBlock)Row(r).Children[c]).Text;
                if (card.DetailRows.Children.Count != 7 || Text(0,0) != "Цена" || Text(1,0) != "У вас" || Text(2,3) != "112" ||
                    Text(3,2) != "80" || Text(6,5) != "33") throw new Exception("aligned lot cells");
                Expand();
                if (card.Examples.Visibility != Visibility.Collapsed) throw new Exception("collapse lots");
                card.RefreshPrice.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                card.RefreshPrice.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (refreshes != 1 || card.RefreshPrice.IsEnabled || checks != 1 || installs != 1)
                    throw new Exception("price refresh is single-click and separate from software updates");
                var now = DateTimeOffset.UtcNow;
                var problem = new TradeProblem(TradeProblem.Limit, now.AddSeconds(478));
                var failed = cached.RefreshFailed(problem.Title, problem);
                card.Paint(failed);
                card.UpdateTradeTimer(now);
                Save("cached-pause");
                if (card.RefreshPrice.IsEnabled || card.CacheRow.Visibility != Visibility.Collapsed ||
                    card.WaitTime.Text != "07:58" || card.Notice.Visibility != Visibility.Collapsed)
                    throw new Exception("cached pause shows one countdown without early refresh");
                var dagger = new Quote
                {
                    Name = "Заточенный кинжал подготовки", Base = "Заточенный кинжал  ·  Ур. предмета 82",
                    Keys = [new(Comparison.Attack, "Скорость атаки %", 10, 70, "") { Tier = 7 }],
                    Slots = "Свободно  ·  префиксы 1  ·  суффиксы 0", Problem = problem,
                    RefreshItem = new Item(), Trade = "example", Foot = "Trade 2  ·  цена не получена"
                };
                card.OnRefreshPrice = q => { if (q != dagger) throw new Exception("wrong retry item"); refreshes++; };
                card.Paint(dagger);
                card.UpdateTradeTimer(now);
                Save("trade-pause");
                card.RetryTrade.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (card.WaitTime.Text != "07:58" || card.RetryTrade.IsEnabled || refreshes != 1)
                    throw new Exception("deadline blocks manual retry");
                card.UpdateTradeTimer(now.AddSeconds(1));
                if (card.WaitTime.Text != "07:57") throw new Exception("live second");
                card.UpdateTradeTimer(now.AddSeconds(477.9));
                if (card.WaitTime.Text != "00:01" || card.RetryTrade.IsEnabled) throw new Exception("last partial second");
                if (!card.UpdateTradeTimer(now.AddSeconds(478)) || !card.RetryTrade.IsEnabled || refreshes != 1 ||
                    card.WaitBox.Visibility != Visibility.Collapsed || !card.TradeHint.Text.Contains("F3"))
                    throw new Exception("retry on expiry without an automatic request");
                Save("trade-ready");
                card.RetryTrade.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                card.UpdateTradeTimer(now.AddSeconds(479));
                card.RetryTrade.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (refreshes != 2) throw new Exception("single click after expiry");
                dagger.Problem = new(TradeProblem.Unavailable, now.AddSeconds(4000));
                card.Paint(dagger, "F5");
                card.UpdateTradeTimer(now);
                if (card.WaitTime.Text != "01:06:40") throw new Exception("hours included on long waits");
                card.UpdateTradeTimer(now.AddSeconds(4000));
                if (!card.TradeHint.Text.Contains("F5")) throw new Exception("rebound retry key");
                dagger.Problem = new(TradeProblem.Timeout);
                card.Paint(dagger);
                Save("trade-timeout");
                if (card.WaitBox.Visibility != Visibility.Collapsed || !card.RetryTrade.IsEnabled ||
                    card.TradeError.Text != TradeProblem.Timeout) throw new Exception("timeout without deadline");
                card.Paint(dagger, offline: true);
                if (card.RetryTrade.IsEnabled) throw new Exception("no offline retries");
                card.Paint(failed);
                card.Paint(sample);
                if (card.UpdateTradeTimer(now.AddSeconds(500)) || card.TradeAlert.Visibility != Visibility.Collapsed)
                    throw new Exception("stale timer cannot affect another card");
                sample.Keys = [new("a", "Мана", 141, 0, ""), new("b", "Разложение %", 32, 0, ""),
                    new("c", "Доп. огонь %", 23, 0, ""), new("d", "Интеллект", 27, 0, "") { Secondary = true },
                    new("e", "Мана за убийство", 43, 0, "") { Secondary = true }];
                sample.Lots = [new("4.5 ex", [133,33,23,26,null], "32 мин", 78), new("7 ex", [151,32,28,30,44], "сейчас", 81),
                    new("10 ex", [139,33,26,21,41], "12 ч", 79, Advantage: "+3 чары холода")];
                sample.Name = "Орлиная ветка";
                sample.Base = "Вытягивающий жезл";
                sample.Details = "Два близких лота · без оценки";
                sample.Reason = "Слишком мало близких аналогов.";
                card.Paint(sample);
                Expand();
                Save("five");
                if (Text(2,7) != "—" || Text(2,4) != "33%" || Text(5,0) != "10 ex" || Text(5,8) != "+3 чары холода")
                    throw new Exception("missing stat and excluded upgrade");
                var morior = Item.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "morior-ru.txt")));
                card.Paint(new Quote
                {
                    Name = morior.Name, Base = morior.Base, Live = true, Source = "Демо", Keys = Comparison.ForTrade(morior),
                    Lots = [new("20 div", [11.4,12,10,311,4], "4 мин", 84), new("25 div", [12,12,9,305,4], "1 ч", 79)]
                });
                Expand();
                Save("unique");
                if (Text(2,3) != "11.4" || Text(2,6) != "311%" || Text(2,7) != "4") throw new Exception("unique column mapping");
                card.Paint(WaystoneChecks.Example());
                Expand();
                Save("waystone");
                if (Text(1,6) != "Да" || Text(1,7) != "14%" || Text(2,5) != "35%" ||
                    !card.BaseText.Text.Contains("T15")) throw new Exception("waystone properties and flag");
                card.Paint(new Quote { Name = "Обмен", Hours = [("01.01  10:00–11:00", [new("chaos", 5, false), new("exalted", 90, false)]),
                    ("01.01  09:00–10:00", [new("divine", .2, false), new("chaos", 6, false)])] });
                Expand();
                Save("mixed-hours");
                if (Text(2,1) != "6" || Text(2,2) != "—" || Text(2,3) != "0.2") throw new Exception("hourly pairs stick to their columns");
                sample.Keys = [new("item_level", "Ур. предмета", 81, 0, "@ilvl"), new("quality", "Качество %", 25, 0, "@quality")];
                sample.Lots = [new("12 div", [83,26], "5 ч", 83)];
                card.Paint(sample);
                Expand();
                if (Row(2).ColumnDefinitions.Count != 4 || Text(2,3) != "26%") throw new Exception("do not duplicate ilvl");
                sample.Keys = [];
                sample.ItemLevel = 0;
                sample.Lots = [new("1.5 div", [], "16 ч", Base: "Очень длинное название базы предмета")];
                card.Paint(sample);
                Expand();
                Save("basis");
                if (Text(0,3) != "База" || Text(1,2) != "—") throw new Exception("missing level and no rolls");
                sample.Live = false;
                sample.Keys = [new("x", "Здоровье", 130, 0, ""), new("y", "Скорость %", 35, 0, "")];
                sample.Lots = [new("200 ex", [123, 35]), new("181 ex", [null, 30])];
                card.Paint(sample);
                Expand();
                Save("snapshot");
                if (Text(3,1) != "—" || Text(3,2) != "30%" || card.MoreLabel.Text != "Аналоги") throw new Exception("snapshot values");
                card.Paint(new Quote
                {
                    Name = "Рунотворческие комбинации", Source = "Биржа GGG   ·   30.12  18:00–19:00", Hourly = true,
                    Rewards = [new(new("Сага Утреда", "", 1), 10.64, false, 100, true), new(new("Большая сфера хаоса", "", 3), 2.928, false, 450)],
                    Details = "Разница с ближайшим вариантом   +1.86 хаоса", Foot = "Стоимость наград  ·  средний курс за час"
                }, "Shift+F3");
                Save("runeshapes");
                if (card.Rewards.Children.Count != 3 || card.KeyTip.Text != "Shift+F3") throw new Exception("reward table and shortcut");
                string[] skillNames = ["Дождь клинков", "Барьерные приспешники", "Электрический барьер", "Пустая оболочка",
                    "Взрывное преображение", "Осколки анимы"];
                var choices = skillNames.Select(n => Runeshapes.Parse("Уровень умения 20: " + n)!)
                    .Append(Runeshapes.Parse("Руна памяти Сакаваля (1)")!).ToArray();
                var scrolled = Runeshapes.Summary(choices.Select((c, i) => new RewardRow(
                    i < 3 ? c : c with { Band = new Rectangle(0, i * 30, 520, 20) },
                    i == 2 ? 3 : 1, true, 10) { Display = i == 2 ? "3 хаоса" : "1 хаос" }).ToArray(),
                    new(Exchange.Boundary, new()), false, false);
                scrolled.Notice = "ДЕМО  ·  вымышленные цены";
                card.Paint(scrolled, "Shift+F3");
                Save("rune-scroll");
                if (card.PageBar.Visibility != Visibility.Visible || !card.PageText.Text.Contains("4–7") ||
                    !card.Summary.Text.Contains("вверх") || card.Rewards.Children.Count != 8) throw new Exception("scrolled range and offscreen leader");
                int resets = 0;
                card.OnResetPages = () => resets++;
                card.ResetPages.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var pile = Runeshapes.ReadChoice("Груда веризия");
                var support = Runeshapes.ReadChoice("Поддержка: Рунное насыщение");
                var skill = Runeshapes.ReadChoice("Умение: Дождь клинков");
                var pileCard = Runeshapes.Summary([new(pile, .001, false, 1000) { Display = "0.02 ex/шт." },
                    new(support, .25, true, 10) { Display = "5 ex" }, new(skill, .1, true, 10) { Display = "2 ex" }],
                    new(Exchange.Boundary, new()), false, false);
                card.Paint(pileCard, "Shift+F3");
                string RewardText(int row, int col) =>
                    ((TextBlock)((Grid)((Border)card.Rewards.Children[row]).Child).Children[col]).Text;
                if (RewardText(1, 2) != "—" || RewardText(1, 3) != "0.02 ex/шт." || !RewardText(2, 3).Contains("◆") ||
                    !RewardText(3, 3).StartsWith("≈") || !card.Message.Text.Contains("251"))
                    throw new Exception("unit price is separate from totals, tierless skill estimate and pile comparison");
                card.Paint(new Quote { Name = "Обычная вещь" });
                if (card.PageBar.Visibility != Visibility.Collapsed || resets != 1) throw new Exception("rune reset and gear mode");
                var badge = new RuneBadge();
                badge.Hide();
                var label = RuneBadge.Label(new RewardRow(new RuneChoice("Test", "", 1), 2, false, 1)
                    { Display = "2 хаоса", Tentative = true });
                if (badge.ShowActivated || badge.IsHitTestVisible || badge.ShowInTaskbar || !badge.Topmost ||
                    ((TextBlock)label.Child).Text != "◆  ≈ 2 хаоса") throw new Exception("non-interactive marker");
                badge.Close();
                if (card.DetailRows.Children.Count != 0 || card.More.Visibility != Visibility.Collapsed) throw new Exception("stale detail rows");
                card.Pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (!card.Pinned || card.Plot.Visibility != Visibility.Collapsed) throw new Exception("pin or chart state");
                card.Pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (card.Pinned) throw new Exception("unpin");
                var longCard = Card.Example();
                longCard.Keys = [];
                longCard.ItemLevel = 0;
                longCard.Lots = Enumerable.Repeat(new ComparableLot("1 ex", [], Base: "Лот"), 20).ToArray();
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
