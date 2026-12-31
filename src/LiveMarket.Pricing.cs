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
        int beforeFit = rows.Length;
        if (BuildValue.Equipment(it)) rows = MarketFit.Closest(rows, now);
        int weaker = beforeFit - rows.Length;
        if (it.Kind == "rare" && !it.IsWaystone && !secondary && !relaxed && stats.Length >= 3 &&
            !Comparison.ByDamage(stats) && !Comparison.OpenShield(it))
        {
            var closer = PreferCloseRolls(rows, stats, now);
            weaker += rows.Length - closer.Length;
            rows = closer;
        }
        ComparableLot Lot(Offer o) => new(Num(o.Row.Amount) + " " + DisplayUnit(o.Row.Currency),
            o.Row.Rolls.Select(v => v > 0 ? (double?)v : null).ToArray(), Age(o.Row.Indexed, now),
            o.Row.Level, o.Row.Base, o.Row.Advantage, o.Price, Fit: o.Row.Fit);
        string Upgrade(Offer o) => Num(o.Row.Amount) + " " + DisplayUnit(o.Row.Currency) + " · " + o.Row.Advantage +
            (o.Row.Level > 0 ? $" · ур. {o.Row.Level}" : "");
        var references = upgrades.Take(1).Concat(upgrades.OrderBy(o => o.Price)).Distinct().Take(3).ToArray();
        if (Comparison.BaseOnly(it, stats))
            return new Quote
            {
                Live = true, Name = it.Name, Base = Comparison.Caption(it), Keys = stats, Slots = it.Layout.Summary,
                ItemLevel = it.Level, Source = "TRADE  ·  " + now.ToLocalTime().ToString("HH:mm:ss"),
                Notice = "Только та же база и уровень", Lots = rows.Concat(upgrades).Take(10).Select(Lot).ToArray(),
                Reason = rows.Length + upgrades.Length > 0
                    ? "Не удалось выделить ключевые свойства. Цены базы в «Лотах» могут сильно отличаться от цены вещи."
                    : "Нет свежих цен для сравнения. Проверь объявления на Trade.",
                Foot = "Trade 2  ·  без оценки"
            };
        if (rows.Length < 3 && (rows.Length + upgrades.Length) > 0 &&
            (it.CraftBase || it.IsWaystone || it.Kind == "unique" || BuildValue.Equipment(it)))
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
                Slots = it.Layout.Summary,
                Lots = rows.Concat(upgrades).Take(6).Select(Lot).ToArray(),
                Reason = it.Fractured && rows.Length is 1 or 2
                    ? "Мало лотов с близкими свойствами и тем же расколом. Для оценки нужны хотя бы три продавца."
                    : rows.Length > 0 && upgrades.Any(o => o.Price < rows[0].Price)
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
        double? direct = relaxed && BuildValue.Equipment(it) ? MarketFit.DirectCompetition(rows, now) : null;
        for (int n = Math.Min(2, rows.Length - 4); direct == null && n >= 1; n--)
        {
            if (rows[n].Price > rows[n - 1].Price * 2.7 && rows[n + 2].Price < rows[n].Price * 1.7)
            {
                rows = rows[n..]; bait = true; break;
            }
        }
        var evidence = new TradeEvidence(rows, stats, now);
        var sample = evidence.Sample;
        var (value, guidance) = SaleReference(it, stats, rows, sample, now);
        if (direct is double cap && cap < value)
        {
            value = cap;
            guidance = "Два свежих лота из исходного поиска дешевле. Ориентир ограничен их ценой.";
        }
        double ex = rates.InChaos("exalted"), div = rates.InChaos("divine");
        bool extra = it.V("extra_sockets") > 0;
        bool expensive = div > 0 ? value >= div * .75 : value >= 10;
        string waystoneWarning = it.IsWaystone ? Waystones.Caution(it) : "";
        string reason =
            guidance != "" ? guidance :
            waystoneWarning != "" ? waystoneWarning :
            it.CraftBase ? Crafting.Caution(it, stats, rows) :
            Comparison.Variant(it) ? "Совпадают виды бонусов за гнездо. Сверь значения и число гнёзд перед продажей." :
            it.Kind == "unique" ? "Сравни вариант и роллы. Хороший экземпляр может стоить дороже." :
            it.Fractured && rows.Length < 5 ? "Мало продавцов с тем же расколом. Сверь цены в «Лотах» перед продажей." :
            weaker > 0 ? $"Исключено менее похожих лотов — {weaker}. Сверь оставшиеся предложения." :
            secondary && rows.Count(o => Matches(o) > 0) < 3 ? "Мало совпадений по дополнительным свойствам. Проверь ближайшие лоты." :
            upgrades.Length > 0 ? "Более сильные предметы показаны отдельно в «Лотах»." :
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
        var confidence = evidence.Rate(relaxed, bait, reason != "", guidance != "");
        string equivalent = div > 0 && value >= div * .75 ? Num(value / div) + " div" : ex > 0 ? Num(value / ex) + " ex" : "";
        // Prefer a usable whole-unit ask to a fractional exalt when the same
        // low-denomination offer occurs at least three times at our exact price.
        if (value < ex && rows.Where(o => Math.Abs(o.Price - value) < value * 1e-8 &&
                o.Row.Currency is "regal" or "alch" or "aug" or "transmute" &&
                o.Row.Amount == Math.Truncate(o.Row.Amount))
            .GroupBy(o => (o.Row.Amount, o.Row.Currency)).FirstOrDefault(g => g.Count() >= 3) is { } common)
            equivalent = Num(common.Key.Amount) + " " + DisplayUnit(common.Key.Currency);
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
            Slots = it.Layout.Summary,
            Lots = rows.Concat(references).Select(Lot).ToArray(),
            Reason = reason,
            MarketTotal = total,
            Details = sample.SamePrice ? $"Одна цена у {sample.Count} продавцов   ·   найдено {total:N0}" : "",
            Extra = sample.SamePrice ? "" : "Первые лоты    " + string.Join("   ·   ", rows.Take(4).Select(o => Num(o.Row.Amount) + " " + DisplayUnit(o.Row.Currency))),
            Foot = rates.Caption
        };
    }

    static Offer[] PreferCloseRolls(Offer[] rows, KeyStat[] stats, DateTimeOffset now)
    {
        // Trade's minimums are per property. A piece barely passing several
        // minimums can belong to a cheaper tier even if each roll qualifies.
        // Require independent, recent support before removing weaker rolls.
        if (rows.Length < 5) return rows;
        bool Close(Offer o) => now - o.Row.Indexed <= TimeSpan.FromHours(36) &&
            stats.Select((stat, i) => o.Row.Rolls.ElementAtOrDefault(i) / stat.Roll).All(r => r is >= .95 and <= 1.25);
        if (rows.Count(Close) < 3) return rows;
        return rows.Where(o => stats.Select((stat, i) => o.Row.Rolls.ElementAtOrDefault(i) / stat.Roll)
            .Count(r => r is > 0 and < .95) < 2).ToArray();
    }

    static (double, string) SaleReference(Item target, KeyStat[] keys, Offer[] rows, PriceSample sample, DateTimeOffset now)
    {
        double typical = sample.AskingPrice(target.CraftBase);
        if (BuildValue.Equipment(target)) typical = MarketFit.AskingPrice(rows, typical, now);
        if (Comparison.ManaPair(target) && keys.Any(k => k.Key == Comparison.Mana) && keys.Any(k => k.Key == Comparison.MaxMana))
            return (typical, "Учтены прибавка к мане и процент максимума маны. Сверь остальные свойства в «Лотах».");
        if (MarketFit.AmuletCompetition(target, keys, rows, now) is double competition && competition < typical)
            return (competition, "У трёх продавцов близкие цены. Следующая группа стоит как минимум вдвое дороже.");
        if (Comparison.CasterAccessory(target))
        {
            if (target.Explicit.Keys.Any(k => (Comparison.SpellRoll(k) || k == Comparison.ManaRegen) &&
                keys.All(s => s.Key != k)))
                return (typical, "Ориентир по части свойств. Полное сочетание может стоить дороже. Сверь лоты перед продажей.");
            // Craftable jewellery can have a long tail of ambitious listings.
            // Only match a cheaper equal-or-better competitor with a second
            // recent seller in the same band. Never cap on a lone cheap ask.
            if (keys.Any(k => k.TradeId == Comparison.EmptyPrefixes))
            {
                bool Meets(Offer offer, double ratio) => !keys.Where((k, i) =>
                    offer.Row.Rolls.ElementAtOrDefault(i) < k.Roll * (k.Exact ? 1 : ratio)).Any();
                var close = rows.Where(o => o.Row.Base == target.BaseEn && o.Row.Fit >= .80 &&
                    now - o.Row.Indexed <= TimeSpan.FromHours(36) && Meets(o, .95)).ToArray();
                for (int j = 1; j < close.Length; j++)
                {
                    var rival = close[j - 1];
                    if (rival.Price >= typical) break;
                    if (close[j].Price <= rival.Price * 1.65 && Meets(rival, 1))
                        return (rival.Price, "Из двух свежих аналогов взят более дешёвый. Ключевые свойства у него такие же или выше.");
                }
            }
        }
        if (BuildValue.Equipment(target) && keys.Length == 2 && keys.Any(k => k.TradeId == "@ilvl"))
            return (typical, "Ориентир по базе, уровню и одному свойству. Сравни другие бонусы вручную.");
        if (Crafting.DefenceWithLight(target))
            return (sample.Median, "Ориентир по базе, уровню и защите. «Точнее» добавит меткость и радиус обзора.");
        if (Comparison.ByDamage(keys) && keys.Count(k => k.Key.StartsWith("adds # to #")) == 2)
        {
            string warning = sample.Wide ? "Цены сильно расходятся, сверь лоты." :
                rows.Length < 5 ? "Мало аналогов, сверь лоты." : "Проверь остальные свойства.";
            return (typical, $"Сейчас {Num(target.Total)} урона/с. Учтены две стихии. {warning}");
        }
        if (Comparison.ByDamage(keys))
            return (typical, "Ориентир по той же базе, уровню и урону. Ценность отдельных свойств проверь вручную.");
        if (Comparison.OpenShield(target))
        {
            // Avoid inventing a price between tiers when similar craftable shields
            // are scarce. Choose an observed asking price near the median.
            return (rows[(rows.Length - 1) / 2].Price, sample.Wide
                ? "Два свободных места под крафт. Цены сильно расходятся, сверь лоты на той же базе."
                : "Учтены два свободных места под крафт. Сверь цену на той же базе.");
        }
        if (Comparison.DamageRing(target))
        {
            // Avoid an interpolated ask in an empty price band. Require at
            // least three separate sellers clustered just below the split.
            int i = (int)Math.Floor((rows.Length - 1) * .4);
            bool gap = i >= 2 && rows[i + 1].Price >= rows[i].Price * 2 &&
                rows[i].Price <= rows[i - 2].Price * 1.35;
            bool prefix = Comparison.OpenDamageRing(target);
            string note = prefix ? "Вероятно, свободен префикс. Сверь цену базы перед продажей." :
                gap ? "Между группами цен большой разрыв. Ориентир по ближайшей группе." : "";
            return (gap ? rows[i].Price : typical, note);
        }
        if (!Comparison.ManaRing(target) || keys.Length < 4 || !keys.Any(k => k.Key == Comparison.Mana) ||
            !keys.Any(k => k.Key == "# to intelligence") || target.Corrupt || target.Fractured || target.Special ||
            target.Unknown.Count > 0 || target.Top.Count > 0 || target.V("extra_sockets") > 0) return (typical, "");

        // A more valuable ring bounds a realistic asking price only if a second
        // independent, recent seller corroborates it. Never follow one low ask.
        bool Stronger(Offer offer)
        {
            if (offer.Row.Base != target.BaseEn || now - offer.Row.Indexed > TimeSpan.FromHours(36)) return false;
            int better = 0;
            for (int j = 0; j < keys.Length; j++)
            {
                double roll = offer.Row.Rolls.ElementAtOrDefault(j);
                if (roll < keys[j].Roll) return false;
                if (roll >= keys[j].Roll * 1.2) better++;
            }
            return better >= 2;
        }
        var rivals = rows.Where(o => o.Price < typical && Stronger(o)).ToArray();
        for (int j = 1; j < rivals.Length; j++)
            if (rivals[j].Price <= rivals[j - 1].Price * 1.5)
                return (rivals[j - 1].Price, "Два продавца предлагают кольца с более высокими показателями. Ориентир по их ценам.");
        return (typical, "");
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
