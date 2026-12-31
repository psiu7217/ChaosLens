namespace ChaosLens;

public static class Valuation
{
    public static double Quick(double estimate)
    {
        // Permit 2 at 2.67. Avoid a 40–50% discount near other whole-number steps.
        double step = estimate >= 2 ? 1 : .1;
        double q = Math.Floor(estimate * .94 / step) * step;
        return q >= estimate * .74 ? q : Math.Ceiling(estimate * .88 / step) * step;
    }
    public static async Task<Quote> Check(Item i, bool offline = false, CancellationToken cancel = default, TradeClient? client = null, Feed? fixedRates = null, TradeCache? cache = null)
    {
        cancel.ThrowIfCancellationRequested();
        if (Crafting.MissingProperties(i) is { } incomplete) return incomplete;
        if (i.IsWaystone && i.Tier <= 0)
            return new Quote { Name = i.Name, Reason = "Не удалось определить тир путевого камня. Скопируй полное описание." };
        if (i.IsWaystone && !i.Unid && i.Kind != "normal" && Waystones.Keys(i).Length == 0)
            return new Quote { Name = i.Name, Base = Waystones.Caption(i), Reason = "Не удалось прочитать свойства путевого камня. Скопируй полное описание." };
        if (i.Category == "UncutSkillGem" && i.Tier <= 0)
            return new Quote { Name = i.Name, Reason = "Не удалось определить уровень камня. Скопируй его ещё раз, чтобы не перепутать цены." };
        if (Exchange.Handles(i))
        {
            var book = await Exchange.Get(offline, cancel);
            cancel.ThrowIfCancellationRequested();
            var hourly = book == null ? null : Exchange.QuoteFor(i, book, offline);
            if (hourly != null && book!.End == Exchange.Boundary) return hourly;
            var summary = await Snapshot(i, offline);
            if (hourly != null && (summary.Rates.Length == 0 || summary.FeedTime <= book!.Stamp)) return hourly;
            if (summary.Rates.Length > 0) summary.Notice = offline ? "ОФЛАЙН  ·  сохранённая сводка" : "РЕЗЕРВ  ·  сводка poe.ninja";
            return summary;
        }
        bool gear = i.CanSearchTrade;
        string fallback = "";
        TradeUnavailable? missing = null;
        TradeProblem? problem = null;
        if (gear && !offline)
        {
            try
            {
                var price = await LiveMarket.Check(i, cancel, client, fixedRates);
                cancel.ThrowIfCancellationRequested();
                cache?.Store(i, price, DateTimeOffset.UtcNow);
                price.RefreshItem = i;
                return price;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
            catch (TradeUnavailable e) { fallback = e.Message; missing = e; problem = e.Problem; }
            catch (OperationCanceledException) { problem = new(TradeProblem.Timeout); }
            catch (System.Net.Http.HttpRequestException) { problem = new(TradeProblem.Connection); }
            catch (Exception e) when (e is JsonException or InvalidOperationException or InvalidDataException or FormatException or IOException)
            { fallback = "Ошибка данных Trade"; }
        }
        cancel.ThrowIfCancellationRequested();
        var saved = gear ? cache?.Find(i, DateTimeOffset.UtcNow) : null;
        var q = saved ?? await Snapshot(i, offline || gear);
        if (gear) q.RefreshItem = i;
        if (offline || gear)
        {
            q.Problem = problem;
            q.Notice = offline ? "ОФЛАЙН  ·  выбран в трее" : "РЕЗЕРВ  ·  " + (problem?.Title ?? fallback);
            if (problem != null && q.Value == null)
            {
                if (!i.Fractured && q.Lots.Length == 0) q.Reason = "";
                q.Source = "";
                q.Foot = "Trade 2  ·  цена не получена";
            }
            else if (gear && saved == null && !i.CraftBase && !i.IsWaystone && !Comparison.NeedsExactCache(i))
                q.Source = i.Kind == "rare" ? "Снимок StashSage" : q.Value != null ? "Кэш poe.ninja" : "";
            if (gear && !offline)
            {
                if (missing is { SearchUrl.Length: > 0 })
                {
                    q.Trade = missing.SearchUrl;
                    q.HasSearchEvidence = true;
                    if (q.Value == null && i.Kind == "unique" && !Comparison.Variant(i))
                    {
                        q.Foot = "Trade 2  ·  без оценки";
                        // Keep the base, name, corruption, sockets and exact rolls.
                        // A broader search is for manual comparison only.
                        var essential = q.Keys.Where(k => k.Exact).ToArray();
                        if (essential.Length < q.Keys.Length && Comparison.Query(i, essential) is { } wider)
                        {
                            q.Strict = Comparison.Link(wider);
                            q.WiderLink = true;
                            q.Reason = "Для оценки мало близких лотов. «Шире» покажет тот же предмет без ограничений на часть свойств.";
                        }
                    }
                }
                if (missing is { Evidence.Length: > 0 }) q.Reason = missing.Evidence;
                if (q.Strict == q.Trade) q.Strict = "";
            }
        }
        else if (q.Rates.Length > 0 && DateTimeOffset.UtcNow - q.FeedTime > TimeSpan.FromMinutes(10)) q.Notice = "РЕЗЕРВ  ·  сохранённая сводка";
        return q;
    }

    public static async Task<Quote> Snapshot(Item i, bool offline = false)
    {
        var liveKeys = i.CanSearchTrade ? Comparison.ForTrade(i) : [];
        var keys = i.CanSearchTrade && i.Kind == "rare" && !i.IsWaystone && !Comparison.NeedsExactCache(i)
            ? Comparison.ForSnapshot(i) : liveKeys;
        var q = new Quote
        {
            Name = Exchange.Name(i),
            Base = i.Name == i.Base && !i.IsWaystone ? i.Class : Comparison.Caption(i),
            Slots = i.Layout.Summary,
            Keys = keys
        };
        if (i.CanSearchTrade) Comparison.AttachTradeLinks(q, i, liveKeys);
        if (i.Unid) { q.Reason = "Сначала опознай предмет. Скрытые свойства могут сильно влиять на цену."; return q; }
        if (i.IsWaystone)
        {
            q.Reason = "Нет сохранённой цены для этого тира и набора свойств. Сверь лоты на Trade.";
            return q;
        }
        if (Comparison.NeedsExactCache(i))
        {
            q.Source = "";
            q.Reason = i.Kind == "rare" && i.Fractured
                ? (keys.Any(k => k.Fractured) ? SnapshotPricing.FractureWarning : "В описании не видно расколотого свойства. Сверь предмет на Trade.")
                : q.Trade == "" ? "Не распознаны все бонусы за гнездо. Скопируй полное описание." :
                "Нет сохранённой цены с таким сочетанием свойств. Сравни лоты на Trade.";
            return q;
        }
        if (i.CraftBase)
        {
            q.Base = Crafting.BaseLine(i);
            q.Reason = "Сохранённой цены этой базы нет. Сравни лоты на Trade с теми же свойствами и уровнем.";
            return q;
        }
        if (i.Kind == "rare")
        {
            q.Source = "Редкая вещь";
            if (keys.Length < 2) { q.Reason = "Недостаточно ключевых свойств для сравнения. Проверь базу и крафт."; return q; }
            var model = MarketModel.Open(i.Segment);
            if (model == null) { q.Reason = "Для этого типа пока нет модели. Проверь похожие лоты на Trade."; return q; }
            var evidence = model.Evaluate(i, keys);
            var rates = await Feeds.Get("Currency", offline);
            SnapshotPricing.Rare(i, q, evidence, rates);
            return q;
        }
        var cat = Feeds.Category(i);
        if (cat == null) { q.Reason = "База под крафт или неподдерживаемый тип. Надёжной цены нет."; return q; }
        bool unique = i.Kind == "unique";
        var feed = await Feeds.Get(cat, offline);
        q.Source = unique ? "Уникальный · лоты" : "Обмен · за штуку";
        if (feed == null || feed.Chaos <= 0)
        {
            q.Reason = offline ? "Сохранённой цены для этого предмета нет. Сверь лоты на Trade." :
                "Нет данных poe.ninja для этой лиги. Попробуй позже.";
            return q;
        }
        q.Foot = "poe.ninja  ·  " + LocalStamp(feed.Stamp) + (feed.Age.TotalHours > 2 ? "   ·   кэш" : "");
        JsonNode? row;
        if (unique)
        {
            var set = feed.Lines.Where(l => Clean(l["name"]?.ToString() ?? "") == Clean(i.English)).ToArray();
            if (set.Length > 1) set = set.Where(l => Clean(l["baseType"]?.ToString() ?? "") == Clean(i.BaseEn)).ToArray();
            if (set.Length > 1) { q.Reason = "Есть несколько версий. Сравни варианты отдельно на Trade."; return q; }
            row = set.FirstOrDefault();
        }
        else
        {
            var meta = feed.Json["items"]?.AsArray().FirstOrDefault(n => n?["name"]?.ToString() == i.English);
            string id = !string.IsNullOrEmpty(i.Tag) ? i.Tag : meta?["id"]?.ToString() ?? "";
            row = feed.Lines.FirstOrDefault(l => id != "" && l["id"]?.ToString() == id)
                ?? (cat == "UncutGems" || meta?["id"] == null ? null : feed.Lines.FirstOrDefault(l => l["id"]?.ToString() == meta["id"]?.ToString()));
        }
        double raw = Feed.Read(row?["primaryValue"]);
        if (row == null || raw <= 0) { q.Reason = "Точного совпадения в poe.ninja нет. Цена не определена."; return q; }
        double price = raw * feed.Chaos;
        if (row["id"]?.ToString() == "chaos") price = 1;
        if (feed.Age.TotalDays > 3 || feed.Age.TotalMinutes < -5)
        {
            q.Reason = "Сводка устарела. Обнови курс перед обменом.";
            return q;
        }
        q.Daily = Feeds.History(cat, row);
        var line = row["sparkLine"] ?? row["sparkline"];
        double change = Feed.Read(line?["totalChange"]);
        string trend = line == null ? "" : "   ·   тренд " + (change > 0 ? "+" : "") + Num(change) + "%";
        q.Extra = feed.Ex > 0 ? Num(price * feed.Ex / feed.Chaos) + " ex за шт." : "";
        if (unique)
        {
            q.Estimate = new(PriceSource.NameOnly, price, new PriceSample([]),
                feed.Json["core"]?["primary"]?.ToString() == "divine" && raw >= 1 ? Num(raw) + " div" : "");
            q.Status = "Ориентир по названию";
            var count = Feed.Read(row["listingCount"]);
            q.Details = Num(count) + " объявлений" + trend;
            q.Reason = i.Corrupt ? "Осквернение меняет стоимость. Показан ориентир по названию." : count < 15 ? "Мало лотов. Сравни значения свойств вручную." : "Проверь разброс роллов, гнёзда и вариант. Удачный экземпляр может стоить дороже.";
        }
        else
        {
            string id = row["id"]!.ToString();
            q.Rates = Exchange.Converted(id, raw, feed);
            q.Stack = i.Stack;
            q.Base = "";
            q.FeedTime = feed.Stamp;
            q.Source = "Сводка poe.ninja   ·   " + LocalStamp(feed.Stamp);
            q.Foot = "poe.ninja   ·   пересчёт по сводке обмена";
            q.ExchangeValue = id == "chaos" ? 1 : q.Rates.FirstOrDefault(r => r.Id == "chaos")?.Amount ?? price;
            double volume = Feed.Read(row["volumePrimaryValue"]);
            q.Details = Exchange.Inverse(id, q.Rates);
            q.Extra = trend.Trim(' ', '·');
            if (id == "chaos") q.Daily = [];
            if (volume < 10) q.Reason = "Малый объём обмена. Проверь встречные заявки.";
            else if (Math.Abs(change) >= 30) q.Reason = "Курс заметно изменился. Проверь стакан обмена.";
        }
        if (feed.Age.TotalHours > 4) { q.Reason = "Старый кэш. Перед продажей обнови котировки."; }
        return q;
    }
}
