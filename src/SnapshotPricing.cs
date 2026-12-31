namespace ChaosLens;

// Local historical examples are not current buyouts. They can provide a
// reference price, never a confidence percentage or a suggested discount.
internal static class SnapshotPricing
{
    internal const string FractureWarning = "Снимок не различает расколотые и обычные свойства. Нужны лоты с тем же расколом.";
    // A broad distribution can still have a clear group near the estimate.
    // Require corroboration by the median and reject a second strong, pricier band.
    static double? Cluster(double[] sorted, double model)
    {
        if (sorted.Length < 10) return null;
        double med = PriceSample.Quantile(sorted, .5);
        if (med > model * 1.65 || model > med * 1.65) return null;
        var groups = sorted.Distinct().Select(p => sorted.Where(x => x >= p && x <= p * 1.6).ToArray())
            .Select(g => (Size: g.Length, Mid: PriceSample.Quantile(g, .5))).ToArray();
        var best = groups.Where(g => g.Size >= Math.Max(5, Math.Ceiling(sorted.Length * .25)) &&
                g.Mid >= model * .72 && g.Mid <= model * 1.33 && g.Mid >= med * .72 && g.Mid <= med * 1.3)
            .OrderByDescending(g => g.Size).ThenBy(g => Math.Abs(Math.Log(g.Mid / model))).FirstOrDefault();
        return best.Size == 0 || groups.Any(g => g.Mid >= best.Mid * 1.8 && g.Size >= best.Size * .85) ? null : best.Mid;
    }
    internal static void Rare(Item i, Quote q, Evidence e, Feed? rates)
    {
        if (i.Fractured) { q.Reason = FractureWarning; return; }
        bool recent = rates != null && rates.Age.TotalMinutes is >= -5 and <= 240 && rates.Ex > 0 && rates.Chaos > 0;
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
        var sample = new PriceSample(e.Neighbours.Select(ConvertAsk));
        var a = sample.Copy();
        q.Lots = e.Lots.Select(l => l.SnapshotEx is double exAsk ? l with { Chaos = ConvertAsk(exAsk) } : l).ToArray();
        q.Source = "Снимок StashSage"; q.Status = "Ориентир по снимку рынка";
        q.Foot = "StashSage  ·  " + LocalStamp(e.Stamp) + "   /   " + (recent ? "курс poe.ninja" : "курс снимка");
        q.Details = a.Length > 0 ? $"Аналоги из снимка  ·  {a.Length} из {e.Total:N0}" : "Нет близких аналогов";
        q.Extra = "Курс расчёта  ·  1 хаос = " + Num(ex) + " ex";
        if (e.Covered < 2 || e.Outside || !double.IsFinite(model) || model <= 0)
        {
            q.Reason = e.Outside ? "Свойство выше диапазона базы. Проверь дорогие аналоги." : "Слишком мало совпавших свойств.";
            q.Extra = ""; return;
        }
        double med = a.Length > 0 ? sample.Median : model;
        // Compare with the lower quartile of a sufficiently large, similar group.
        // High unsold asks can be overrepresented. Never take the lowest as a guide.
        double? cluster = Cluster(a, model);
        double anchor = cluster ?? (a.Length >= 8 ? sample.Low : med);
        double ratio = Math.Max(model / anchor, anchor / model);
        double value = a.Length < 4 ? model : Math.Exp(.45 * Math.Log(model) + .55 * Math.Log(anchor));
        var age = DateTimeOffset.UtcNow - e.Stamp;
        if (age.TotalDays > 10 || age.TotalMinutes < -30)
        {
            q.Reason = "Нужна свежая база. Обнови через меню в трее.";
            q.Details = q.Extra = ""; q.Lots = []; return;
        }
        if (a.Length >= 4 && ratio > 1.8)
        {
            q.Reason = "Прогноз и цены похожих лотов сильно расходятся. Сверь цену на Trade.";
            q.Extra = sample.Describe();
            return;
        }
        q.Estimate = new(PriceSource.Model, value, sample,
            recent && value >= rates!.Chaos ? Num(value / rates.Chaos) + " div" : Num(value * ex) + " ex");
        q.Reason =
            i.Corrupt || i.Special ? "Особые свойства или осквернение. Сравни отдельно." :
            i.PremiumBase || i.V("extra_sockets") > 0 ? "Сама база или лишнее гнездо могут стоить дороже." :
            i.Unknown.Count > 0 ? "Не учтено: " + Short(i.Unknown[0]) :
            e.Covered < q.Keys.Length ? "Модель не учитывает часть ключевых свойств." :
            age.TotalDays > 3 ? "Снимок старше трёх дней. Обнови базу в трее." :
            a.Length < 8 ? "Мало близких аналогов. Не снижай цену без проверки." :
            cluster == null && (sample.High / sample.Low > 3 || sample.At(.4) / sample.At(.12) > 1.85) ? "Большой разброс. Проверь лоты перед продажей." :
            i.Top.Count >= 3 || i.Category == "Jewel" || i.Level >= 82 && i.Labels.Count < 4 ? "Проверь высокие тиры и потенциал крафта." :
            !recent || drift > .3 ? "Курс устарел или сильно изменился. Проверь перед продажей." :
            value * ex >= e.DivineInEx * .75 ? "Дорогая вещь. Перепроверь цену в божественных сферах." :
            "";
    }
    static string Short(string s) => s.Length > 57 ? s[..55] + "…" : s;
}
