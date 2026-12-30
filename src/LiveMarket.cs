namespace ChaosLens;

public static class LiveMarket
{
    static readonly TradeClient Default = new();
    public static async Task<Quote> Check(Item target, CancellationToken cancel, TradeClient? client = null, Feed? fixedRates = null)
    {
        var stats = Comparison.Select(target, live: true);
        if (target.Kind == "rare" && stats.Length < 2) throw new TradeUnavailable("Мало фильтров для Trade");
        var query = Comparison.Query(target, stats, live: true) ?? throw new TradeUnavailable("Нет точного типа на Trade");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(7));
        var ratesTask = fixedRates == null ? Feeds.Get("Currency") : Task.FromResult<Feed?>(fixedRates);
        var (page, offers) = await (client ?? Default).Lookup(target, stats, query, timeout.Token);
        cancel.ThrowIfCancellationRequested();
        if (page.Ids.Length == 0) throw new TradeUnavailable("На Trade нет совпадений");
        var rates = await ratesTask.WaitAsync(timeout.Token);
        var link = "https://www.pathofexile.com/trade2/search/poe2/" + Uri.EscapeDataString(League) + "/" + page.Id;
        Quote q;
        try { q = Estimate(target, page.Broadened ?? stats, offers, page.Total, rates, DateTimeOffset.UtcNow, fixedRates == null ? Exchange.Latest : null); }
        catch (TradeUnavailable e) { e.SearchUrl = link; throw; }
        if (page.Broadened != null)
        {
            q.Relaxed = true;
            q.Quick = q.QuickEx = null;
            q.Notice = "Мало точных лотов · расширенный поиск";
            if (q.Reason == "") q.Reason = "Сравнение с менее строгими фильтрами. Проверь цену вручную.";
        }
        q.Trade = link;
        if (target.Kind == "rare")
            q.Strict = Comparison.Link(Comparison.Query(target, stats, strict: true, live: true)!);
        return q;
    }

    // Only contemporaneous comparable asking prices enter the live estimate.
    // Unknown or stale currency rates never default to 1 chaos.
    static double Unit(string currency, Feed? feed)
    {
        if (currency == "chaos") return 1;
        if (feed == null || feed.Age.TotalHours > 4 || feed.Age.TotalMinutes < -5 || feed.Chaos <= 0) return 0;
        if (currency == feed.Json["core"]?["primary"]?.ToString()) return feed.Chaos;
        double rate = Feed.Read(feed.Json["core"]?["rates"]?[currency]);
        if (rate > 0) return feed.Chaos / rate;
        if (feed.Json["lines"] is not JsonArray) return 0;
        var line = feed.Lines.FirstOrDefault(l => l["id"]?.ToString() == currency);
        return Feed.Read(line?["primaryValue"]) * feed.Chaos;
    }
    static string Age(DateTimeOffset indexed, DateTimeOffset now)
    {
        var age = now - indexed;
        if (age.TotalMinutes < 1) return "сейчас";
        if (age.TotalHours < 1) return (int)age.TotalMinutes + " мин";
        if (age.TotalDays < 1) return (int)age.TotalHours + " ч";
        return (int)age.TotalDays + " д";
    }
    record Offer(Listing Row, double Price);
    static string DisplayUnit(string unit) => unit switch { "divine" => "div", "exalted" => "ex", "chaos" => "c", _ => unit };
    public static Quote Estimate(Item it, KeyStat[] stats, IEnumerable<Listing> raw, int total, Feed? feed, DateTimeOffset now, ExchangeBook? hourly = null)
    {
        var units = new Dictionary<string, double>();
        double Rate(string c)
        {
            if (!units.TryGetValue(c, out var v))
            {
                var rate = c is "divine" or "exalted" ? hourly?.Ratio(c, "chaos") ?? 0 : 0;
                units[c] = v = rate > 0 ? rate : Unit(c, feed);
            }
            return v;
        }
        var priced = raw.Where(l => l.Amount > 0 && !string.IsNullOrWhiteSpace(l.Seller) &&
            now - l.Indexed <= TimeSpan.FromDays(7) && l.Indexed <= now.AddMinutes(5))
            .Select(l => new Offer(l, l.Amount * Rate(l.Currency))).ToArray();
        var rows = priced.Where(p => p.Price > 0 && double.IsFinite(p.Price))
            .OrderBy(o => o.Price).DistinctBy(o => o.Row.Seller, StringComparer.OrdinalIgnoreCase).Take(10).ToArray();
        if (it.CraftBase && rows.Length is 1 or 2)
        {
            string OfferText(Offer o) => Num(o.Row.Amount) + " " + DisplayUnit(o.Row.Currency) +
                (o.Row.Currency == "chaos" ? "" : "   ≈   " + Price(o.Price)) + "   ·   " + Age(o.Row.Indexed, now);
            return new Quote
            {
                Live = true,
                Name = it.Name,
                Base = Crafting.BaseLine(it),
                Keys = stats,
                Source = "TRADE  ·  " + now.ToLocalTime().ToString("HH:mm:ss"),
                Notice = rows.Length == 1 ? "Только один продавец" : "Только два продавца",
                Details = string.Join("\n", rows.Select(OfferText)),
                Reason = "Слишком мало аналогов для оценки. Указаны цены объявлений. Проверь свойства и уровень вручную.",
                Foot = "Trade 2  ·  цены выкупа"
            };
        }
        if (rows.Length < 3) throw new TradeUnavailable(priced.Any(p => p.Price <= 0) ? "Не хватает курсов валют" :
            rows.Length == 0 ? "Нет свежих лотов" : "Меньше 3 продавцов на Trade")
        {
            Evidence = rows.Length == 0 ? "" : "На Trade только " + string.Join(" и ", rows.Select(o => Num(o.Row.Amount) + " " + DisplayUnit(o.Row.Currency))) + ". Перед продажей сравни вручную."
        };
        bool bait = false;
        // A single extreme ask, or two in a cluster far below the next sellers.
        for (int n = Math.Min(2, rows.Length - 4); n >= 1; n--)
        {
            if (rows[n].Price > rows[n - 1].Price * 2.7 && rows[n + 2].Price < rows[n].Price * 1.7)
            {
                rows = rows[n..]; bait = true; break;
            }
        }
        double[] prices = rows.Select(o => o.Price).ToArray();
        double At(double q)
        {
            double pos = q * (prices.Length - 1);
            int k = (int)pos;
            return prices[k] + (pos - k) * (prices[(int)Math.Ceiling(pos)] - prices[k]);
        }
        // This is the cheapest page, not a random sample of the entire market.
        // Price close to the competitive band, but above an isolated low listing.
        double low = At(.25), mid = At(.5), high = At(.75);
        double value = At(.4);
        // Avoid interpolating across a price jump above four independent,
        // near-identical asks for the same crafting base.
        if (it.CraftBase && prices.Length >= 5 && prices[3] <= prices[0] * 1.05 && prices[4] > prices[3] * 1.5)
            value = prices[3];
        double ex = Rate("exalted"), div = Rate("divine");
        int fresh = rows.Count(o => now - o.Row.Indexed <= TimeSpan.FromHours(36));
        bool extra = it.V("extra_sockets") > 0;
        bool expensive = div > 0 ? value >= div * .75 : value >= 10;
        bool spread = high / low > 1.8 || mid > low * 1.6 || At(.35) > At(.1) * 1.95;
        var details = rows.Take(5).Select(o =>
        {
            var rollText = string.Join(" / ", o.Row.Rolls.Select(v => v > 0 ? Num(v) : "–"));
            var unit = DisplayUnit(o.Row.Currency);
            return Num(o.Row.Amount) + " " + unit + "   ·   " + Age(o.Row.Indexed, now) + "   ·   " + (rollText.Length > 0 ? rollText : o.Row.Base);
        }).ToArray();
        string reason =
            it.CraftBase ? Crafting.Caution(it) :
            it.Kind == "unique" ? "Сравни вариант и роллы. Хороший экземпляр может стоить дороже." :
            it.Corrupt || it.Fractured || it.Special ? "Есть особые свойства. Сверь базу, раскол и осквернение." :
            it.PremiumBase || extra || it.Category == "Jewel" ? "Проверь ценность базы, гнёзд и сочетания свойств." :
            it.Unknown.Count > 0 ? "Свойство вне оценки · " + (it.Unknown[0].Length > 48 ? it.Unknown[0][..47] + "…" : it.Unknown[0]) :
            rows.Length < 7 ? "Мало разных продавцов. Проверь лоты перед продажей." :
            priced.Any(p => p.Price <= 0) ? "Часть цен в другой валюте пропущена." :
            fresh < 4 ? "Большинство лотов давно выставлены. Спрос неясен." :
            bait ? "Есть отрыв от самых дешёвых лотов. Они исключены из расчёта." :
            spread ? "Цены сильно различаются. Сверь аналоги до продажи." :
            expensive ? "Дорогая вещь. Проверь лучшие роллы и ту же базу." :
            it.Top.Count >= 3 || it.Level >= 82 && it.Labels.Count < 4 ? "Проверь редкие тиры и свободные места под крафт." :
            total >= 1500 ? "Слишком широкий рынок. Проверь ту же базу перед скидкой." :
            div <= 0 ? "Нет свежего курса божественной сферы. Сверь цену вручную." : "";
        var check = new Quote
        {
            Name = it.Name,
            Base = it.CraftBase ? Crafting.BaseLine(it) : it.Base,
            Source = "TRADE  ·  " + now.ToLocalTime().ToString("HH:mm:ss"),
            Live = true,
            Keys = stats,
            Value = value,
            Prices = prices,
            Examples = details,
            Reason = reason,
            Equivalent = div > 0 && value >= div * .75 ? Num(value / div) + " div" : ex > 0 ? Num(value / ex) + " ex" : "",
            Details = $"Продавцов в расчёте  {rows.Length}    ·    найдено {total:N0}",
            Status = "Половина выборки   " + Num(low) + " – " + Price(high),
            Extra = "Первые лоты    " + string.Join("   ·   ", rows.Take(4).Select(o => Num(o.Row.Amount) + " " + DisplayUnit(o.Row.Currency))),
            Foot = "Trade 2  ·  по цене выкупа" + (hourly != null ? "   /   курс GGG до " + hourly.Stamp.ToLocalTime().ToString("HH:mm") :
                feed != null && feed.Age.TotalHours <= 4 ? "    /    курс " + feed.Stamp.ToLocalTime().ToString("HH:mm") : "")
        };
        if (reason == "" && value >= 2)
        {
            double ask = Valuation.Quick(value);
            if (ask < value && ask >= low * .74 && ask <= mid && ask >= At(.1) * .74) check.Quick = ask;
        }
        else if (reason == "" && ex > 0)
        {
            double ask = Math.Floor(value / ex * .94);
            if (ask >= 1 && ask * ex >= Math.Max(low, value) * .8)
            {
                check.QuickEx = ask; check.Quick = ask * ex;
            }
        }
        return check;
    }
}
