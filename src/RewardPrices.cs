namespace ChaosLens;

// Compare the entire yield in chaos. Only the displayed denomination changes.
internal static class RewardPrices
{
    internal static bool Usable(ExchangeBook? book) =>
        book != null && Exchange.Boundary - book.End is >= 0 and <= 72 * 3600;

    internal static bool IsRune(RuneChoice c) => c.Tag.EndsWith("-rune") || c.Tag.Contains("-rune-");

    internal static string Format(double value, ExchangeBook? book)
    {
        if (value <= 0) return "—";
        double div = book?.Ratio("divine", "chaos") ?? 0;
        double ex = book?.Ratio("exalted", "chaos") ?? 0;
        if (div > 0 && value >= div) return Num(value / div) + " div";
        if (ex > 0 && Math.Round(value, 2) < 1) return Num(value / ex) + " ex";
        return Price(value);
    }

    internal static RewardRow For(RuneChoice choice, ExchangeBook? book, ExchangeBook[] history)
    {
        var empty = new RewardRow(choice, 0, false, 0);
        if (!Usable(book) || book == null || choice.Tag == "" || choice.Skill != "") return empty;
        if (choice.Tag == "chaos") return new(choice, 1, false, double.PositiveInfinity)
            { Display = Format(choice.Count, book), Note = "Сфера хаоса" };

        // A single chaos listing can dwarf dozens of trades in exalts.
        // Prefer the pair with the most traded items. For a thin pair, add
        // earlier observations in the same currency, never unpriced zeros.
        var routes = new Dictionary<string, (double Units, double Paid, int Hours)>();
        bool prior = false;
        foreach (var hour in history.Prepend(book))
        {
            if (hour.End > book.End || book.End - hour.End >= 6 * 3600 || !Usable(hour)) continue;
            foreach (var pair in Exchange.Rates(choice.Tag, hour).Where(p => !p.Converted && p.Units > 0))
            {
                double chaos = hour.Ratio(pair.Id, "chaos");
                if (chaos <= 0 || !double.IsFinite(pair.Amount * chaos) || pair.Amount <= 0) continue;
                var prev = routes.GetValueOrDefault(pair.Id);
                routes[pair.Id] = (prev.Units + pair.Units, prev.Paid + pair.Amount * chaos * pair.Units, prev.Hours + 1);
                prior |= hour.End < book.End;
            }
            if (routes.Values.Any(p => p.Units >= 10)) break;
        }
        if (routes.Count == 0) return empty;
        var (unit, best) = routes.OrderByDescending(p => p.Value.Units).ThenByDescending(p => p.Key == "chaos").First();
        double price = best.Paid / best.Units;
        bool spread = routes.Values.Any(p => Math.Abs(p.Paid / p.Units / price - 1) > .3);
        var current = Exchange.Rates(choice.Tag, book).Where(p => !p.Converted)
            .Select(p => p.Amount * book.Ratio(p.Id, "chaos")).Where(p => p > 0).Order().ToArray();
        string range = choice.Count > 0 && current.Length > 1 && current[^1] > current[0] * 1.5 ?
            Format(current[0] * choice.Count, book) + " – " + Format(current[^1] * choice.Count, book) : "";
        string name = unit switch { "chaos" => "хаосы", "divine" => "div", _ => "ex" };
        return new(choice, price, unit != "chaos" || spread, best.Units)
        {
            Display = choice.Pile ? Format(price, book) + "/шт." : Format(price * choice.Count, book),
            Backup = prior, Range = range,
            Note = $"Биржа GGG  ·  {name}  ·  {Num(best.Units)} шт.  ·  часов в расчёте {best.Hours}" +
                (range != "" ? "\nРазброс по валютам за всю награду  ·  " + range :
                    spread ? "\nКурсы в разных валютах заметно расходятся." : "") +
                (prior ? "\nИспользованы сохранённые часы за последние 6 ч." : "")
        };
    }

    internal static RewardRow Fill(RewardRow row, Feed feed, ExchangeBook? book)
    {
        if (!IsRune(row.Choice) || feed.Age.TotalHours is < 0 or > 24 || row.Unit > 0 && feed.Age.TotalHours > 2) return row;
        var line = feed.Lines.FirstOrDefault(l => l["id"]?.ToString() == row.Choice.Tag);
        double primary = Feed.Read(line?["primaryValue"]);
        double value = primary * feed.Chaos;
        if (value <= 0 || !double.IsFinite(value)) return row;
        return row with
        {
            Unit = value, Backup = feed.Age.TotalHours > 2, Indirect = true, RuneStamp = feed.Stamp,
            Volume = Feed.Read(line?["volumePrimaryValue"]) / primary,
            Display = Format(value * row.Choice.Count, book),
            Note = "Сводка рун poe.ninja  ·  " + LocalStamp(feed.Stamp) +
                (row.Unit > 0 ? "\nДля сверки по GGG за шт.  ·  " + Price(row.Unit) + "\n" + row.Note : "")
        };
    }
}
