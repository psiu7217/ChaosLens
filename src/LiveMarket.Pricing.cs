namespace ChaosLens;

public static partial class LiveMarket
{
    static string Age(DateTimeOffset indexed, DateTimeOffset now)
    {
        var age = now - indexed;
        if (age.TotalMinutes < 1) return "сейчас";
        if (age.TotalHours < 1) return (int)age.TotalMinutes + " мин";
        if (age.TotalDays < 1) return (int)age.TotalHours + " ч";
        return (int)age.TotalDays + " д";
    }
    static string DisplayUnit(string unit) => unit switch { "divine" => "div", "exalted" => "ex", "chaos" => "c", _ => unit };
    public static Quote Estimate(Item it, KeyStat[] stats, IEnumerable<Listing> raw, int total, Feed? feed, DateTimeOffset now, ExchangeBook? hourly = null, bool relaxed = false)
    {
        var rates = new TradeRates(feed, hourly, now);
        var priced = raw.Where(l => l.Amount > 0 && !string.IsNullOrWhiteSpace(l.Seller) &&
            now - l.Indexed <= TimeSpan.FromDays(7) && l.Indexed <= now.AddMinutes(5))
            .Select(l => new Offer(l, l.Amount * rates.InChaos(l.Currency))).ToArray();
        var rows = priced.Where(p => p.Price > 0 && double.IsFinite(p.Price))
            .OrderBy(o => o.Row.Advantage != "").ThenBy(o => o.Price)
            .DistinctBy(o => o.Row.Seller, StringComparer.OrdinalIgnoreCase).Take(10).ToArray();
        // A utility suffix can break a tie, but must never outrank a whole tier
        // of spell levels. Keep upgraded examples separate from the price sample.
        int Matches(Offer offer) => stats.Where((s, j) => s.Secondary && j < offer.Row.Rolls.Length &&
            offer.Row.Rolls[j] >= s.Roll * .75).Count();
        bool secondary = stats.Any(s => s.Secondary);
        var upgrades = rows.Where(o => o.Row.Advantage != "").OrderByDescending(Matches).ToArray();
        rows = rows.Where(o => o.Row.Advantage == "").ToArray();
        if (secondary && rows.Length >= 3)
        {
            int floor = rows.Select(Matches).OrderDescending().ElementAt(2);
            if (floor > 0) rows = rows.Where(o => Matches(o) >= floor).ToArray();
        }
        ComparableLot Lot(Offer o) => new(Num(o.Row.Amount) + " " + DisplayUnit(o.Row.Currency),
            o.Row.Rolls.Select(v => v > 0 ? (double?)v : null).ToArray(), Age(o.Row.Indexed, now),
            o.Row.Level, o.Row.Base, o.Row.Advantage, o.Price);
        string Upgrade(Offer o) => Num(o.Row.Amount) + " " + DisplayUnit(o.Row.Currency) + " · " + o.Row.Advantage +
            (o.Row.Level > 0 ? $" · ур. {o.Row.Level}" : "");
        var references = upgrades.Take(1).Concat(upgrades.OrderBy(o => o.Price)).Distinct().Take(3).ToArray();
        if (rows.Length < 3 && (rows.Length + upgrades.Length) > 0 &&
            (it.CraftBase || it.IsWaystone || it.Kind == "unique" || Comparison.BaseMatters(it)))
        {
            string OfferText(Offer o) => Num(o.Row.Amount) + " " + DisplayUnit(o.Row.Currency) +
                (o.Row.Currency == "chaos" ? "" : "   ≈   " + Price(o.Price)) + "   ·   " + Age(o.Row.Indexed, now);
            return new Quote
            {
                Live = true,
                Name = it.Name,
                Base = Comparison.Caption(it),
                Keys = stats,
                Source = "TRADE  ·  " + now.ToLocalTime().ToString("HH:mm:ss"),
                Notice = rows.Length == 0 ? "Нет близких аналогов" : rows.Length == 1 ? "Один близкий лот · без оценки" : "Два близких лота · без оценки",
                Details = string.Join("\n", rows.Select(OfferText)),
                Extra = references.Length == 0 ? "" : "С дополнительными свойствами · вне оценки\n" + string.Join("\n", references.Select(Upgrade)),
                ItemLevel = it.Level,
                Lots = rows.Concat(upgrades).Take(6).Select(Lot).ToArray(),
                Reason = rows.Length > 0 && upgrades.Any(o => o.Price < rows[0].Price)
                    ? "Есть лоты с дополнительными бонусами дешевле. Близких аналогов мало, цена ненадёжна."
                    : "Слишком мало близких аналогов. Цены объявлений не подтверждают стоимость твоей вещи.",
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
        var evidence = new TradeEvidence(rows, stats, now);
        var sample = evidence.Sample;
        double value = sample.AskingPrice(it.CraftBase);
        double ex = rates.InChaos("exalted"), div = rates.InChaos("divine");
        bool extra = it.V("extra_sockets") > 0;
        bool expensive = div > 0 ? value >= div * .75 : value >= 10;
        string waystoneWarning = it.IsWaystone ? Waystones.Caution(it) : "";
        string reason =
            waystoneWarning != "" ? waystoneWarning :
            it.CraftBase ? Crafting.Caution(it) :
            Comparison.Variant(it) ? "Совпадают виды бонусов за гнездо. Сверь значения и число гнёзд перед продажей." :
            it.Kind == "unique" ? "Сравни вариант и роллы. Хороший экземпляр может стоить дороже." :
            secondary && rows.Count(o => Matches(o) > 0) < 3 ? "Мало совпадений по дополнительным свойствам. Проверь ближайшие лоты." :
            upgrades.Length > 0 ? "Предметы с дополнительными бонусами к урону или уровням вынесены отдельно в «Лоты»." :
            it.Corrupt || it.Fractured || it.Special ? "Есть особые свойства. Сверь базу, раскол и осквернение." :
            it.PremiumBase || extra || it.Category == "Jewel" ? "Проверь ценность базы, гнёзд и сочетания свойств." :
            it.Unknown.Count > 0 ? "Свойство вне оценки · " + (it.Unknown[0].Length > 48 ? it.Unknown[0][..47] + "…" : it.Unknown[0]) :
            rows.Length < 7 ? "Мало разных продавцов. Проверь лоты перед продажей." :
            priced.Any(p => p.Price <= 0) ? "Часть цен в другой валюте пропущена." :
            evidence.Fresh < 4 ? "Большинство лотов давно выставлены. Спрос неясен." :
            bait ? "Есть отрыв от самых дешёвых лотов. Они исключены из расчёта." :
            sample.Wide ? "Цены сильно различаются. Сверь аналоги до продажи." :
            expensive ? "Дорогая вещь. Проверь лучшие роллы и ту же базу." :
            !it.IsWaystone && (it.Top.Count >= 3 || it.Level >= 82 && it.Labels.Count < 4) ? "Проверь редкие тиры и свободные места под крафт." :
            total >= 1500 ? "Слишком широкий рынок. Проверь ту же базу перед скидкой." :
            div <= 0 ? "Нет свежего курса божественной сферы. Сверь цену вручную." : "";
        var confidence = evidence.Rate(relaxed, bait, reason != "");
        string equivalent = div > 0 && value >= div * .75 ? Num(value / div) + " div" : ex > 0 ? Num(value / ex) + " ex" : "";
        var faster = confidence.Score >= Confidence.High && !relaxed && reason == ""
            ? Faster(sample, value, ex) : null;
        var estimate = new ItemEstimate(PriceSource.Trade, value, sample, equivalent, confidence, faster);
        return new Quote
        {
            Name = it.Name,
            Base = Comparison.Caption(it),
            Source = "TRADE  ·  " + now.ToLocalTime().ToString("HH:mm:ss"),
            Live = true,
            Keys = stats,
            Estimate = estimate,
            Relaxed = relaxed,
            ItemLevel = it.Level,
            Lots = rows.Concat(references).Select(Lot).ToArray(),
            Reason = reason,
            MarketTotal = total,
            Details = sample.SamePrice ? $"Одна цена у {sample.Count} продавцов   ·   найдено {total:N0}" : "",
            Extra = sample.SamePrice ? "" : "Первые лоты    " + string.Join("   ·   ", rows.Take(4).Select(o => Num(o.Row.Amount) + " " + DisplayUnit(o.Row.Currency))),
            Foot = rates.Caption
        };
    }

    static SaleAsk? Faster(PriceSample sample, double value, double ex)
    {
        if (value >= 2)
        {
            double ask = Valuation.Quick(value);
            if (ask < value && ask >= sample.Low * .74 && ask <= sample.Median && ask >= sample.At(.1) * .74)
                return new(ask);
        }
        else if (ex > 0)
        {
            double ask = Math.Floor(value / ex * .94);
            if (ask >= 1 && ask * ex >= Math.Max(sample.Low, value) * .8)
                return new(ask * ex, ask);
        }
        return null;
    }
}
