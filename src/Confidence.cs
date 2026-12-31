namespace ChaosLens;

// This scores the quality of the current comparison. Listings have no
// confirmed sale price or time, so this is not a probability of selling.
internal sealed record Confidence(int Score, string Hint)
{
    internal const int High = 75;
    internal string Label => Score >= High ? "Высокая" : Score >= 50 ? "Средняя" : "Низкая";
}

internal sealed record Offer(Listing Row, double Price);

// Keep listing metadata and converted prices paired until the last filter.
internal sealed class TradeEvidence(Offer[] offers, KeyStat[] keys, DateTimeOffset now)
{
    internal PriceSample Sample { get; } = new(offers.Select(o => o.Price));
    internal int Fresh { get; } = offers.Count(o => now - o.Row.Indexed <= TimeSpan.FromHours(36));

    internal Confidence Rate(bool relaxed, bool excluded, bool caution, bool indicative = false)
    {
        int n = Sample.Count;
        // A missing roll is not proof of similarity. Presence-only map hazards
        // and boolean modifiers require presence, not a numeric threshold.
        bool Similar(Listing listing, int index)
        {
            double roll = listing.Rolls.ElementAtOrDefault(index);
            var stat = keys[index];
            if (roll <= 0) return false;
            if (stat.PresenceOnly) return true;
            if (stat.TradeId == "@ilvl") return roll >= stat.Roll;
            return roll >= stat.Roll * .8 && roll <= stat.Roll * 1.25;
        }
        int possible = n * keys.Length;
        int matched = offers.Sum(o => Enumerable.Range(0, keys.Length).Count(i => Similar(o.Row, i)));
        double similarity = possible > 0 ? (double)matched / possible : 0;
        var fits = offers.Where(o => o.Row.Fit.HasValue).Select(o => o.Row.Fit!.Value).ToArray();
        double meanFit = fits.Length > 0 ? fits.Average() : 1;
        similarity = Math.Min(similarity, meanFit);
        double agreement = Math.Clamp(1 - Math.Log(Sample.High / Sample.Low) / Math.Log(2) - (double)Sample.Outlying / n, 0, 1);
        // 30 points for independent sellers, 25 for price agreement, 20 for
        // recency and 25 for similarity. A huge uninspected search adds none.
        double points = 3 * Math.Min(10, n) + 25 * agreement + 20d * Fresh / n + 25 * similarity;
        int cap = Sample.SamePrice ? 100 : 99;
        string why = "";
        void Limit(int ceiling, string note)
        {
            if (ceiling >= cap) return;
            cap = ceiling;
            why = note;
        }
        if (n < 7) Limit(n < 5 ? 49 : 69, "Мало разных продавцов.");
        if (Fresh < 4 || Fresh * 2 < n) Limit(49, "Мало свежих предложений.");
        if (keys.Length < 3) Limit(69, "Мало свойств для сравнения.");
        if (keys.Length == 2 && keys.Any(k => k.TradeId == "@ilvl")) Limit(49, "Учтено одно свойство и уровень предмета.");
        if (similarity < .85) Limit(similarity < .6 ? 49 : 69, "Часть свойств не совпала или неизвестна.");
        if (meanFit < .75) Limit(49, "Аналоги заметно отличаются по свойствам или свободным местам.");
        if (Sample.Wide) Limit(49, "Цены сильно различаются.");
        if (Sample.Outlying >= 2) Limit(69, "Несколько цен далеки от медианы.");
        if (excluded) Limit(59, "Исключены аномально дешёвые лоты.");
        if (relaxed) Limit(49, "Пришлось расширить поиск.");
        if (indicative)
        {
            points *= .7;
            Limit(59, "Ориентир по косвенным признакам. Сравни лоты перед продажей.");
        }
        if (caution) Limit(69, "Есть предупреждение на карточке.");
        int score = Math.Clamp((int)Math.Floor(points), 1, cap);
        string hint = string.Join("\n", new[]
        {
            $"Качество сравнения  ·  {score}%",
            $"Продавцов в расчёте — {n}. За 36 ч — {Fresh}.",
            Sample.Describe(),
            fits.Length > 0 ? $"Среднее сходство с предметом — {Math.Round(meanFit * 100)}%." : "",
            possible > 0 ? $"Близких значений свойств — {matched} из {possible}." : "Нет значений для сверки.",
            why, "Даже 100% не гарантируют продажу."
        }.Where(line => line != ""));
        return new(score, hint);
    }
}
