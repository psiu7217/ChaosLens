namespace ChaosLens;

public record RuneChoice(string Name, string Tag, int Count, bool Uncertain = false)
{
    internal System.Drawing.Rectangle Band { get; init; }
}
public record RewardRow(RuneChoice Choice, double Unit, bool Indirect, double Volume, bool Best = false)
{
    public double Total => Unit * Choice.Count;
    internal bool Tentative { get; init; }
    internal bool Marked => Best || Tentative;
    internal bool Thin => Volume < 10;
    internal bool Backup { get; init; }
    internal DateTimeOffset? RuneStamp { get; init; }
    internal string Note { get; init; } = "";
    internal string Range { get; init; } = "";
    internal string Display { get; init; } = "";
}
public static class Runeshapes
{
    static string Key(string s) => Regex.Replace(Clean(s), @"[^\p{L}\d]", "");
    static readonly Lazy<Dictionary<string, RuneChoice>> Names = new(() =>
    {
        var dict = new Dictionary<string, RuneChoice>();
        foreach (var name in Lexicon.ExchangeNames)
        {
            string key = Key(name);
            var entry = Lexicon.Item(name);
            if (key.Length > 2) dict.TryAdd(key, new(name, entry[2], 0));
        }
        return dict;
    });
    static readonly Regex CountSuffix = new(@"^(?<title>.+?)\s*[\(（]\s*(?<n>[0-9]{1,3})\s*[\)）]\s*[.,]?$");
    // Tolerate a single OCR error in long names. Never correct a digit or silently
    // pick one of two different exchange items.
    static bool Near(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 1 || a.Length < 8) return false;
        int n = Math.Min(a.Length, b.Length), i = 0;
        while (i < n && a[i] == b[i]) i++;
        if (i == n) return true;
        return a.AsSpan(i + (a.Length >= b.Length ? 1 : 0)).SequenceEqual(b.AsSpan(i + (b.Length >= a.Length ? 1 : 0)));
    }
    public static RuneChoice? Parse(string label)
    {
        if (label.Length > 165) return null;
        string text = label.Trim();
        var match = CountSuffix.Match(text);
        int count = match.Success ? int.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture) : 0;
        string name = match.Success ? match.Groups["title"].Value.Trim() : Regex.Replace(text, @"\s+[\(（]?[IlОOоo][\)）]$", "").Trim();
        if (name.StartsWith("? ")) return new(name[2..], "", count, true);
        string key = Key(name);
        if (Names.Value.TryGetValue(key, out var item)) return item with { Count = count };
        if (!key.Any(char.IsDigit))
        {
            var near = Names.Value.Where(p => !p.Key.Any(char.IsDigit) && Near(key, p.Key)).Select(p => p.Value)
                .DistinctBy(c => c.Tag).Take(2).ToArray();
            if (near.Length == 1) return near[0] with { Count = count, Uncertain = true };
        }
        return match.Success && name.Length >= 4 && name.Any(char.IsLetter) ? new(name, "", count, true) : null;
    }
    public static async Task<Quote> Scan(System.Drawing.Bitmap frame, bool offline, CancellationToken cancel)
    {
        var lines = await RuneReader.Read(frame, cancel);
        var choices = lines.Select(l => (Parse(l.Text) ?? new RuneChoice("Не прочитано", "", 0, true))
            with { Band = l.Band }).ToArray();
        cancel.ThrowIfCancellationRequested();
        if (!choices.Any(c => c.Tag != "" || c.Count > 0)) return new Quote
        {
            Name = "Рунотворчество", RunePanel = true,
            Reason = "Не вижу названий наград. Открой список комбинаций слева, убери курсор с текста и повтори сканирование."
        };
        bool cached = Exchange.Latest is { Version: >= 2 };
        var book = await Exchange.Get(offline, cancel);
        cancel.ThrowIfCancellationRequested();
        var history = book == null ? [] : Exchange.Recent(book.End).ToArray();
        var rows = choices.Select(c => RewardPrices.For(c, book, history)).ToArray();
        // One shared category snapshot, never a request per row.
        if (choices.Any(RewardPrices.IsRune))
        {
            var feed = await Feeds.Get("Runes", offline, cacheMinutes: 60).WaitAsync(cancel);
            if (feed != null) rows = rows.Select(r => RewardPrices.Fill(r, feed, book)).ToArray();
        }
        cancel.ThrowIfCancellationRequested();
        return Summary(rows, book, offline, cached);
    }

    public static Quote Compare(RuneChoice[] choices, ExchangeBook? book, bool offline) =>
        Summary(choices.Select(c => RewardPrices.For(c, book, [])).ToArray(), book, offline, false);

    internal static Quote Summary(RewardRow[] rows, ExchangeBook? book, bool offline, bool cached)
    {
        if (!RewardPrices.Usable(book)) book = null;
        bool backup = rows.Any(r => r.Backup);
        var runeTime = rows.Select(r => r.RuneStamp).OfType<DateTimeOffset>().FirstOrDefault();
        bool runes = runeTime != default;
        bool mixed = rows.Any(r => r.RuneStamp == null && r.Unit > 0);
        bool oldRunes = runes && DateTimeOffset.UtcNow - runeTime > TimeSpan.FromHours(2);
        bool old = mixed && (book == null || book.End < Exchange.Boundary) || oldRunes;
        int known = rows.Count(r => r.Total > 0 && !r.Choice.Uncertain);
        var q = new Quote
        {
            Name = "Рунотворческие комбинации", RunePanel = true,
            Rewards = rows,
            Source = runes ? $"Кэш рун  ·  poe.ninja {runeTime.ToLocalTime():HH:mm}" +
                (mixed && book != null ? $"   ·   GGG {book.Stamp.ToLocalTime():HH:mm}" : "") :
                book == null ? "Биржа GGG" :
                (cached || offline ? "Кэш GGG" : "Биржа GGG") + "   ·   " + book.Period,
            Foot = "Стоимость наград  ·  без затрат на руны",
            Notice = offline ? "ОФЛАЙН  ·  локальная сводка" : old ? "РЕЗЕРВ  ·  прошлая сводка" : "",
            Hourly = book != null
        };
        if (book == null && !runes) q.Reason = "Нет сводки биржи. Проверь подключение или выключи офлайн-режим.";
        else if (known < rows.Length) q.Reason = $"Оценено {known} из {rows.Length}. Сверь названия, уровни и количество. Лидер не выбран.";
        else if (oldRunes || old && (!runes || book == null || Exchange.Boundary - book.End > 3600))
            q.Reason = "Прошлая сводка. За это время цены могли измениться.";
        else if (rows.Length == 1) q.Reason = "Прочитана одна награда. Проверь, видны ли остальные строки.";
        else if (rows.Length >= 2)
        {
            var order = rows.Select((r, i) => (r, i)).OrderByDescending(x => x.r.Total).ToArray();
            var first = order[0];
            double diff = first.r.Total - order[1].r.Total;
            bool close = diff <= order[1].r.Total * .03;
            bool approximate = close || old || rows.Any(r => r.Thin || r.Backup || r.Indirect);
            if (diff > 1e-8)
            {
                rows[first.i] = first.r with { Best = !approximate, Tentative = approximate };
                q.Details = $"◆  Строка {first.i + 1}  ·  " + (close ? "цены почти равны" : "дороже на " + RewardPrices.Format(diff, book));
            }
            else q.Details = "У нескольких вариантов одинаковая стоимость.";
            if (approximate)
                q.Reason = old || backup ? "Есть цены из резерва. Проверь курс перед выбором." :
                    rows.Any(r => r.Thin) ? "По части наград мало обменов. Цены приблизительные." :
                    rows.Any(r => r.Indirect) ? "Курсы пересчитаны через другие валюты. Подробности при наведении." :
                    "Разница меньше 3%. Проверь курс перед выбором.";
            if (diff > 1e-8 && first.r.Thin)
            {
                var liquid = order.Skip(1).FirstOrDefault(p => !p.r.Thin && !p.r.Backup);
                q.Details = $"◆  Строка {first.i + 1}  ·  мало обменов" +
                    (first.r.Range == "" ? "" : "  ·  " + first.r.Range);
                q.Reason = liquid.r == null ? "Мало обменов. Перед выбором проверь курс." :
                    $"Больше обменов у награды №{liquid.i + 1}  ·  {liquid.r.Display}";
            }
        }
        return q;
    }
}
