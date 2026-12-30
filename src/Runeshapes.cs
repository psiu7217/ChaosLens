namespace ChaosLens;

public record RuneChoice(string Name, string Tag, int Count, bool Uncertain = false);
public record RewardRow(RuneChoice Choice, double Unit, bool Indirect, double Volume, bool Best = false)
{
    public double Total => Unit * Choice.Count;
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
        var choices = lines.Select(Parse).OfType<RuneChoice>().ToArray();
        cancel.ThrowIfCancellationRequested();
        if (choices.Length == 0) return new Quote { Name = "Рунотворчество", Reason = "Не вижу названий наград. Открой список комбинаций слева, убери курсор с текста и повтори сканирование." };
        var book = await Exchange.Get(offline, cancel);
        cancel.ThrowIfCancellationRequested();
        return Compare(choices, book, offline);
    }

    public static Quote Compare(RuneChoice[] choices, ExchangeBook? book, bool offline)
    {
        if (book != null && (book.End > Exchange.Boundary || Exchange.Boundary - book.End > 72 * 3600)) book = null;
        var rows = choices.Select(choice =>
        {
            if (book == null || choice.Tag == "") return new RewardRow(choice, 0, false, 0);
            if (choice.Tag == "chaos") return new RewardRow(choice, 1, false, double.PositiveInfinity);
            var rate = Exchange.Rates(choice.Tag, book).FirstOrDefault(x => x.Id == "chaos");
            return new RewardRow(choice, rate?.Amount ?? 0, rate?.Converted ?? false, rate?.Units ?? 0);
        }).ToArray();
        var q = new Quote
        {
            Name = "Рунотворческие комбинации",
            Rewards = rows,
            Source = book == null ? "Биржа GGG" : "Биржа GGG   ·   " + book.Period,
            Foot = "Стоимость наград  ·  средний курс за час",
            Notice = offline ? "ОФЛАЙН  ·  локальная сводка" : book != null && book.End < Exchange.Boundary ? "РЕЗЕРВ  ·  прошлая сводка" : "",
            Hourly = book != null
        };
        bool low = rows.Any(r => r.Volume < 10 && !r.Indirect);
        bool missing = rows.Any(r => r.Unit <= 0 || r.Choice.Count == 0);
        if (book == null) q.Reason = "Нет сводки биржи. Проверь подключение или выключи офлайн-режим.";
        else if (missing || rows.Any(r => r.Choice.Uncertain)) q.Reason = "Проверь названия и количество. Для части наград нет точного результата.";
        else if (book.End < Exchange.Boundary) q.Reason = "Прошлая сводка. За это время цены могли измениться.";
        else if (rows.Any(r => r.Indirect)) q.Reason = "Звёздочкой отмечен пересчёт через другую валюту. Прямых обменов на хаосы не было.";
        else if (low) q.Reason = "По одной из наград мало обменов. Перед выбором проверь курс.";
        else if (rows.Length >= 2)
        {
            var order = rows.Select((r, i) => (r, i)).OrderByDescending(x => x.r.Total).ToArray();
            double diff = order[0].r.Total - order[1].r.Total;
            if (diff > order[1].r.Total * .03)
            {
                rows[order[0].i] = order[0].r with { Best = true };
                q.Details = "Разница с ближайшим вариантом   +" + Price(diff);
            }
            else q.Details = "Стоимость вариантов близкая.";
        }
        if (rows.Length == 1 && q.Reason == "") q.Reason = "Прочитана одна награда. Проверь, видны ли остальные строки.";
        return q;
    }
}
