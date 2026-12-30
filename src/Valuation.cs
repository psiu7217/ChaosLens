namespace ChaosLens;

// Keep columns separate until they are drawn. Never put seller identifiers in the card.
public sealed record ComparableLot(string Price, double?[] Rolls, string? Age = null, int Level = 0,
    string Base = "", string Advantage = "", double? Chaos = null);

public class Quote
{
    public bool Live, Relaxed, WiderLink;
    public bool Hourly;
    public DateTimeOffset FeedTime;
    public Rate[] Rates = [];
    public RewardRow[] Rewards = [];
    public int Stack = 1;
    public string Notice = "";
    public string Name = "", Base = "", Source = "", Status = "", Reason = "", Details = "", Extra = "", Trade = "", Strict = "", Foot = "", Equivalent = "";
    public double? Value, Quick, QuickEx;
    public KeyStat[] Keys = [];
    public double[] Prices = [];
    public RateSample[] History = [];
    public int ItemLevel;
    public ComparableLot[] Lots = [];
    public (string Date, double Price)[] Daily = [];
    public (string Period, Rate[] Rates)[] Hours = [];
    public int DetailCount => Lots.Length + Daily.Length + Hours.Length;
    public bool HasListings => Lots.FirstOrDefault()?.Age != null;
    internal bool HasSearchEvidence;
    internal bool Reused { get; private set; }
    internal Quote AsRecent()
    {
        // The overlay only reads completed cards. Keep the original Trade timestamp
        // and all listings, source links, chart data and pricing caveats intact.
        var copy = (Quote)MemberwiseClone();
        copy.Reused = true;
        if (Live) copy.Source = "Кэш " + Source;
        else copy.Notice = "Повтор  ·  " + Notice;
        return copy;
    }
    public bool Caution => Reason != "";
    public string Headline => Rates.Length > 0 ? string.Join("  ·  ", Rates.Select(r => Rate.Format(r.Amount) + " " + r.Label)) :
        Value is > 0 ? Price(Value.Value) : "Проверить вручную";
    public string Offer => QuickEx is > 0 ? Num(QuickEx.Value) + " ex" : Quick is > 0 ? Price(Quick.Value) : "Сверить";
}

public static class Valuation
{
    static double Quant(double[] sorted, double f)
    {
        double i = (sorted.Length - 1) * f;
        int n = (int)i;
        return sorted[n] + (sorted[(int)Math.Ceiling(i)] - sorted[n]) * (i - n);
    }
    static string Age(DateTimeOffset t) => t.ToLocalTime().ToString("dd.MM · HH:mm");
    // A broad distribution can still have a clear group near the estimate.
    // Require corroboration by the median and reject a second strong, pricier band.
    static double? Cluster(double[] sorted, double model)
    {
        if (sorted.Length < 10) return null;
        double med = Quant(sorted, .5);
        if (med > model * 1.65 || model > med * 1.65) return null;
        var groups = sorted.Distinct().Select(p => sorted.Where(x => x >= p && x <= p * 1.6).ToArray())
            .Select(g => (Size: g.Length, Mid: Quant(g, .5))).ToArray();
        var best = groups.Where(g => g.Size >= Math.Max(5, Math.Ceiling(sorted.Length * .25)) &&
                g.Mid >= model * .72 && g.Mid <= model * 1.33 && g.Mid >= med * .72 && g.Mid <= med * 1.3)
            .OrderByDescending(g => g.Size).ThenBy(g => Math.Abs(Math.Log(g.Mid / model))).FirstOrDefault();
        return best.Size == 0 || groups.Any(g => g.Mid >= best.Mid * 1.8 && g.Size >= best.Size * .85) ? null : best.Mid;
    }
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
        bool gear = (i.Kind is "rare" or "unique" || i.CraftBase || i.IsWaystone) && !i.Unid;
        string fallback = "";
        TradeUnavailable? missing = null;
        if (gear && !offline)
        {
            try
            {
                var price = await LiveMarket.Check(i, cancel, client, fixedRates);
                cancel.ThrowIfCancellationRequested();
                cache?.Store(i, price, DateTimeOffset.UtcNow);
                return price;
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
            catch (TradeUnavailable e) { fallback = e.Message; missing = e; }
            catch (OperationCanceledException) { fallback = "Trade не ответил за 7 с"; }
            catch (System.Net.Http.HttpRequestException) { fallback = "Trade недоступен"; }
            catch (Exception e) when (e is JsonException or InvalidOperationException or InvalidDataException or FormatException or IOException)
            { fallback = "Ошибка данных Trade"; }
        }
        cancel.ThrowIfCancellationRequested();
        var saved = gear ? cache?.Find(i, DateTimeOffset.UtcNow) : null;
        var q = saved ?? await Snapshot(i, offline || gear);
        if (offline || gear)
        {
            q.Notice = offline ? "ОФЛАЙН  ·  выбран в трее" : "РЕЗЕРВ  ·  " + fallback;
            if (gear && !offline) { q.Quick = null; q.QuickEx = null; }
            if (gear && saved == null && !i.CraftBase && !i.IsWaystone && !Comparison.NeedsExactCache(i)) q.Source = i.Kind == "rare" ? "Снимок StashSage" : "Кэш poe.ninja";
            if (gear && !offline)
            {
                var stats = Comparison.Select(i, true);
                if (Comparison.Query(i, stats, live: true) is { } main) q.Trade = Comparison.Link(main);
                if (i.Kind == "rare" && !i.IsWaystone && Comparison.Query(i, stats, strict: true, live: true) is { } strict) q.Strict = Comparison.Link(strict);
                if (missing is { SearchUrl.Length: > 0 })
                {
                    q.Trade = missing.SearchUrl;
                    q.HasSearchEvidence = true;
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
        var keys = i.Kind is "rare" or "unique" || i.CraftBase || i.IsWaystone ? Comparison.Select(i) : [];
        var q = new Quote
        {
            Name = Exchange.Name(i),
            Base = i.Name == i.Base && !i.IsWaystone ? i.Class : Comparison.Caption(i),
            Keys = keys,
            Trade = Comparison.Trade(i, keys) ?? "",
            Strict = Comparison.Trade(i, keys, true) ?? ""
        };
        if (q.Trade == q.Strict) q.Strict = "";
        if (i.Unid) { q.Reason = "Сначала опознай предмет. Скрытые свойства могут сильно влиять на цену."; return q; }
        if (i.IsWaystone)
        {
            q.Reason = "Нет сохранённой цены для этого тира и набора свойств. Сверь лоты на Trade.";
            return q;
        }
        if (Comparison.NeedsExactCache(i))
        {
            q.Keys = Comparison.Select(i, true);
            q.Trade = Comparison.Query(i, q.Keys, live: true) is { } query ? Comparison.Link(query) : "";
            q.Strict = Comparison.Query(i, q.Keys, strict: true, live: true) is { } tight ? Comparison.Link(tight) : "";
            if (q.Strict == q.Trade) q.Strict = "";
            q.Source = "";
            q.Reason = q.Trade == "" ? "Не распознаны все бонусы за гнездо. Скопируй полное описание." :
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
            Rare(i, q, evidence, rates);
            return q;
        }
        var cat = Feeds.Category(i);
        if (cat == null) { q.Reason = "База под крафт или неподдерживаемый тип. Надёжной цены нет."; return q; }
        bool unique = i.Kind == "unique";
        var feed = await Feeds.Get(cat, offline);
        q.Source = unique ? "Уникальный · лоты" : "Обмен · за штуку";
        if (feed == null || feed.Chaos <= 0) { q.Reason = "Нет данных poe.ninja для этой лиги. Проверь интернет."; return q; }
        q.Foot = "poe.ninja  ·  " + Age(feed.Stamp) + (feed.Age.TotalHours > 2 ? "   ·   кэш" : "");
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
        q.Value = price;
        if (feed.Json["core"]?["primary"]?.ToString() == "divine" && raw >= 1 && row["id"]?.ToString() != "divine")
            q.Equivalent = Num(raw) + " div";
        q.Daily = Feeds.History(cat, row);
        var line = row["sparkLine"] ?? row["sparkline"];
        double change = Feed.Read(line?["totalChange"]);
        string trend = line == null ? "" : "   ·   тренд " + (change > 0 ? "+" : "") + Num(change) + "%";
        q.Extra = feed.Ex > 0 ? Num(price * feed.Ex / feed.Chaos) + " ex за шт." : "";
        if (unique)
        {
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
            q.Source = "Сводка poe.ninja   ·   " + Age(feed.Stamp);
            q.Foot = "poe.ninja   ·   пересчёт по сводке обмена";
            q.Equivalent = "";
            double volume = Feed.Read(row["volumePrimaryValue"]);
            q.Details = Exchange.Inverse(id, q.Rates);
            q.Extra = trend.Trim(' ', '·');
            if (id == "chaos") q.Daily = [];
            if (volume < 10) q.Reason = "Малый объём обмена. Проверь встречные заявки.";
            else if (Math.Abs(change) >= 30) q.Reason = "Курс заметно изменился. Проверь стакан обмена.";
        }
        if (feed.Age.TotalHours > 4) { q.Reason = "Старый кэш. Перед продажей обнови котировки."; q.Quick = null; }
        if (feed.Age.TotalDays > 3 || feed.Age.TotalMinutes < -5) { q.Value = null; q.Extra = q.Details = ""; q.Rates = []; q.Reason = "Сводка устарела. Обнови курс перед обменом."; }
        return q;
    }

    public static void Rare(Item i, Quote q, Evidence e, Feed? rates)
    {
        bool recent = rates != null && rates.Age.TotalHours <= 4 && rates.Ex > 0 && rates.Chaos > 0;
        double ex = recent ? rates!.Ex / rates.Chaos : e.ChaosInEx;
        double drift = Math.Abs(ex / e.ChaosInEx - 1);
        double model = e.Forecast / ex;
        // The pack records ex equivalents. Only revalue exact currency multiples.
        double ConvertAsk(double x)
        {
            double d = x / e.DivineInEx, c = x / e.ChaosInEx;
            if (recent && d >= .99 && Math.Abs(d - Math.Round(d)) < .00005)
                return Math.Round(d) * rates!.Chaos;
            if (c >= .99 && Math.Abs(c - Math.Round(c)) < .00005) return Math.Round(c);
            return x / ex;
        }
        var a = e.Neighbours.Select(ConvertAsk).Order().ToArray();
        q.Prices = a; q.Lots = e.Lots;
        q.Source = "Редкая · предложения"; q.Status = "Ориентир";
        q.Foot = "StashSage  ·  " + Age(e.Stamp) + "   /   " + (recent ? "курс poe.ninja" : "курс снимка");
        q.Details = a.Length > 0 ? $"Аналоги  {a.Length} из {e.Total:N0}    ·    медиана {Price(Quant(a, .5))}" : "Нет близких аналогов";
        q.Extra = "Модель " + Price(model) + "   ·   1 хаос = " + Num(ex) + " ex";
        if (e.Covered < 2 || e.Outside || !double.IsFinite(model) || model <= 0)
        {
            q.Reason = e.Outside ? "Свойство выше диапазона базы. Проверь дорогие аналоги." : "Слишком мало совпавших свойств.";
            q.Extra = ""; return;
        }
        double med = a.Length > 0 ? Quant(a, .5) : model, lo = a.Length > 0 ? Quant(a, .25) : model, hi = a.Length > 0 ? Quant(a, .75) : model;
        // Compare with the lower quartile of a sufficiently large, similar group.
        // High unsold asks can be overrepresented. Never take the lowest as a guide.
        double? cluster = Cluster(a, model);
        double anchor = cluster ?? (a.Length >= 8 ? lo : med);
        double ratio = Math.Max(model / anchor, anchor / model);
        double value = a.Length < 4 ? model : Math.Exp(.45 * Math.Log(model) + .55 * Math.Log(anchor));
        if (ratio > 1.8 && a.Length >= 4) value = Math.Max(model, anchor);
        q.Value = value;
        q.Equivalent = recent && value >= rates!.Chaos ? Num(value / rates.Chaos) + " div" : Num(value * ex) + " ex";
        var age = DateTimeOffset.UtcNow - e.Stamp;
        if (a.Length >= 4) q.Status = $"Половина лотов   {Num(lo)} – {Price(hi)}";
        if (age.TotalDays > 10 || age.TotalMinutes < -30) { q.Reason = "Нужна свежая база. Обнови через меню в трее."; q.Value = null; q.Details = q.Extra = ""; q.Prices = []; q.Lots = []; return; }
        string risk =
            i.Corrupt || i.Fractured || i.Special ? "Особые свойства, раскол или осквернение. Сравни отдельно." :
            i.PremiumBase || i.V("extra_sockets") > 0 ? "Сама база или лишнее гнездо могут стоить дороже." :
            i.Unknown.Count > 0 ? "Не учтено: " + Short(i.Unknown[0]) :
            e.Covered < q.Keys.Length ? "Модель не учитывает часть ключевых свойств." :
            age.TotalDays > 3 ? "Снимок старше трёх дней. Обнови базу в трее." :
            a.Length < 8 ? "Мало близких аналогов. Не снижай цену без проверки." :
            ratio > 1.8 ? "Модель и похожие лоты расходятся. Сначала проверь Trade." :
            cluster == null && (hi / lo > 3 || Quant(a, .4) / Quant(a, .12) > 1.85) ? "Большой разброс. Проверь лоты перед продажей." :
            i.Top.Count >= 3 || i.Category == "Jewel" || i.Level >= 82 && i.Labels.Count < 4 ? "Проверь высокие тиры и потенциал крафта." :
            !recent || drift > .3 ? "Курс устарел или сильно изменился. Проверь перед продажей." :
            value * ex >= e.DivineInEx * .75 ? "Дорогая вещь. Перепроверь цену в божественных сферах." :
            "";
        q.Reason = risk;
        if (risk == "" && value >= 2 && Quick(value) < value && Quick(value) >= anchor * .74 && Quick(value) <= med) q.Quick = Quick(value);
        if (risk == "" && value < 2)
        {
            double ask = Math.Floor(value * ex * .93);
            if (ask >= 1 && ask / ex >= Math.Max(anchor, value) * .79 && ask / ex <= med)
            {
                q.QuickEx = ask;
                q.Quick = ask / ex;
            }
        }
        if (cluster != null && q.Quick != null) q.Status = "Группа похожих лотов около " + Price(cluster.Value);
    }
    static string Short(string s) => s.Length > 57 ? s[..55] + "…" : s;
}
