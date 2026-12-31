namespace ChaosLens;

public record RuneChoice(string Name, string Tag, int Count, bool Uncertain = false)
{
    internal System.Drawing.Rectangle Band { get; init; }
    internal string Skill { get; init; } = "";
    internal int Level { get; init; }
    internal bool Support { get; init; }
    internal bool Pile { get; init; }
    internal bool Recognized => !Uncertain && Tag != "" && (Count > 0 || Pile);
}
public record RewardRow(RuneChoice Choice, double Unit, bool Indirect, double Volume, bool Best = false)
{
    public double Total => Unit * Choice.Count;
    internal bool Tentative { get; init; }
    internal bool Marked => Best || Tentative;
    internal bool Thin => Volume < (Choice.Skill != "" ? 5 : 10);
    internal bool Backup { get; init; }
    internal bool GemCached { get; init; }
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
    static readonly Lazy<Dictionary<(string, bool), string>> Skills = new(() =>
        Lexicon.SkillNames.GroupBy(s => (Key(s), Lexicon.Item(s)[1] == "Support Skill Gem"))
            .Where(g => g.Select(s => Lexicon.Item(s)[0]).Distinct().Count() == 1)
            .ToDictionary(g => g.Key, g => g.First()));
    static readonly Regex SkillPrefix = new(
        @"^(?:(?:уровень\s*умения|(?:skill\s+)?level)\s*(?<level>[0-9]{1,2})|(?<support>поддержка|support)|умение|skill)\s*[:：.]?\s*(?<title>[^\d]+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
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
        var gem = SkillPrefix.Match(name);
        if (gem.Success)
        {
            bool support = gem.Groups["support"].Success;
            int level = 0;
            if (gem.Groups["level"].Success && (!int.TryParse(gem.Groups["level"].Value, out level) || level is < 1 or > 20))
                return null;
            string title = gem.Groups["title"].Value.Trim();
            if (Skills.Value.TryGetValue((Key(title), support), out var skill))
            {
                string english = Lexicon.Item(skill)[0];
                string display = level > 0 ? $"{skill} · ур. {level}" : (support ? "Поддержка · " : "Умение · ") + skill;
                string tag = support ? $"support:{english}" : $"gem:{english}:{level}";
                return new(display, tag, match.Success ? count : 1) { Skill = english, Level = level, Support = support };
            }
            return new(name, "", count, true);
        }
        string key = Key(name);
        // The panel specifies one pile but not the number of currency units in it.
        if (key is "грудаверизия" or "verisiumpile" or "pileofverisium")
            return new("Груда веризия", "verisium", 0) { Pile = true };
        if (Names.Value.TryGetValue(key, out var item)) return item with { Count = count };
        if (!key.Any(char.IsDigit))
        {
            var near = Names.Value.Where(p => !p.Key.Any(char.IsDigit) && Near(key, p.Key)).Select(p => p.Value)
                .DistinctBy(c => c.Tag).Take(2).ToArray();
            if (near.Length == 1) return near[0] with { Count = count, Uncertain = true };
        }
        return match.Success && name.Length >= 4 && name.Any(char.IsLetter) ? new(name, "", count, true) : null;
    }
    // At small scales the best contrast for letters can erase the quantity.
    // Require a dictionary hit plus two independent passes reading the same digits.
    internal static string? Consensus(List<RuneChoice> readings)
    {
        var exact = readings.FirstOrDefault(c => !c.Uncertain && c.Tag != "" && c.Count == 0 && !c.Pile && c.Skill == "");
        if (exact == null || readings.Any(c => c.Tag != "" && c.Tag != exact.Tag)) return null;
        var counts = readings.Where(c => c.Count > 0).Select(c => c.Count).ToArray();
        return counts.Length >= 2 && counts.All(n => n == counts[0]) ? $"{exact.Name} ({counts[0]})" : null;
    }

    internal static RuneChoice ReadChoice(string text) => Parse(text) ??
        new RuneChoice(string.IsNullOrWhiteSpace(text) ? "Не прочитано" : text, "", 0, true);

    internal static async Task<RuneChoice[]> ReadPage(System.Drawing.Bitmap frame, CancellationToken cancel)
    {
        var lines = await RuneReader.Read(frame, cancel);
        return lines.Select(l => ReadChoice(l.Text) with { Band = l.Band }).ToArray();
    }

    public static async Task<Quote> Scan(System.Drawing.Bitmap frame, bool offline, CancellationToken cancel,
        RuneChoice[]? previous = null, IProgress<Quote>? progress = null)
    {
        var choices = await ReadPage(frame, cancel);
        cancel.ThrowIfCancellationRequested();
        if (!choices.Any(c => c.Tag != "" || c.Count > 0)) return new Quote
        {
            Name = "Рунотворчество", RunePanel = true,
            Reason = "Не вижу названий наград. Открой список комбинаций слева, убери курсор с текста и повтори сканирование."
        };
        if (previous != null) choices = RunePages.Merge(previous, choices);
        if (progress != null && !offline)
            progress.Report(new Quote
            {
                RunePanel = true, Name = "Рунотворческие комбинации", Source = "Проверяю цены наград…",
                Rewards = choices.Select(c => new RewardRow(c, 0, false, 0)).ToArray()
            });
        bool cached = Exchange.Latest is { Version: >= 2 };
        var book = await Exchange.Get(offline, cancel);
        cancel.ThrowIfCancellationRequested();
        var history = book == null ? [] : Exchange.Recent(book.End).ToArray();
        var rows = choices.Select(c => RewardPrices.For(c, book, history)).ToArray();
        // One shared snapshot for all runes.
        if (choices.Any(RewardPrices.IsRune))
        {
            var feed = await Feeds.Get("Runes", offline, cacheMinutes: 60).WaitAsync(cancel);
            if (feed != null) rows = rows.Select(r => RewardPrices.Fill(r, feed, book)).ToArray();
        }
        cancel.ThrowIfCancellationRequested();
        string issue = "";
        TradeProblem? problem = null;
        if (choices.Any(c => c.Skill != ""))
        {
            void Update(string status)
            {
                if (progress == null) return;
                var partial = Summary(rows, book, offline, cached);
                partial.Reason = status;
                progress.Report(partial);
            }
            (issue, problem) = await RuneGems.Default.Fill(rows, book, offline, Update, cancel, () => Feeds.Get("Currency"));
        }
        cancel.ThrowIfCancellationRequested();
        var result = Summary(rows, book, offline, cached);
        result.Problem = problem;
        if (problem != null) result.Reason = $"Оценено {rows.Count(r => r.Total > 0 && !r.Choice.Uncertain)} из {rows.Length}. Часть цен камней недоступна.";
        if (issue != "") result.Reason = $"Оценено {rows.Count(r => r.Total > 0 && !r.Choice.Uncertain)} из {rows.Length}. " + issue;
        return result;
    }

    public static Quote Compare(RuneChoice[] choices, ExchangeBook? book, bool offline) =>
        Summary(choices.Select(c => RewardPrices.For(c, book, [])).ToArray(), book, offline, false);

    internal static Quote Summary(RewardRow[] rows, ExchangeBook? book, bool offline, bool cached)
    {
        if (!RewardPrices.Usable(book)) book = null;
        bool backup = rows.Any(r => r.Backup);
        var runeTime = rows.Select(r => r.RuneStamp).OfType<DateTimeOffset>().FirstOrDefault();
        bool runes = runeTime != default;
        bool gems = rows.Any(r => r.Choice.Skill != "");
        bool mixed = rows.Any(r => r.Choice.Skill == "" && r.RuneStamp == null && r.Unit > 0);
        rows = rows.Select(r => r with { Best = false, Tentative = false }).ToArray();
        bool oldRunes = runes && DateTimeOffset.UtcNow - runeTime > TimeSpan.FromHours(2);
        bool old = mixed && (book == null || book.End < Exchange.Boundary) || oldRunes;
        int known = rows.Count(r => r.Total > 0 && !r.Choice.Uncertain);
        int piles = rows.Count(r => r.Choice.Pile);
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
        if (gems)
        {
            bool saved = rows.Where(r => r.Choice.Skill != "").All(r => r.GemCached);
            q.Source = string.Join("   ·   ", new[] { saved ? "Камни из кэша Trade 2" : "Камни по выкупу Trade 2",
                runes ? $"Руны poe.ninja {runeTime.ToLocalTime():HH:mm}" : "", mixed ? "GGG" : "" }.Where(s => s != ""));
            q.Foot = "Цены наград  ·  без затрат на руны";
        }
        if (book == null && !runes && !gems) q.Reason = "Нет сводки биржи. Проверь подключение или выключи офлайн-режим.";
        else if (rows.Any(r => r.Choice.Skill != "" && r.Total <= 0))
            q.Reason = $"Оценено {known} из {rows.Length}. По части камней мало свежих лотов или нет курса. Лидер не выбран.";
        else if (known + piles < rows.Length) q.Reason = $"Оценено {known} из {rows.Length}. Сверь названия, уровни и количество. Лидер не выбран.";
        else if (oldRunes || old && (!runes || book == null || Exchange.Boundary - book.End > 3600))
            q.Reason = "Прошлая сводка. За это время цены могли измениться.";
        else if (piles > 0) ComparePile(q, rows, old || backup);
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
                    gems ? "Для камней указаны цены объявлений. Продажа не подтверждена." :
                    rows.Any(r => r.Thin) ? "По части наград мало обменов. Цены приблизительные." :
                    rows.Any(r => r.Indirect) ? "Курсы пересчитаны через другие валюты. Подробности при наведении." :
                    "Разница меньше 3%. Проверь курс перед выбором.";
            if (diff > 1e-8 && first.r.Thin && !gems)
            {
                var liquid = order.Skip(1).FirstOrDefault(p => !p.r.Thin && !p.r.Backup);
                q.Details = $"◆  Строка {first.i + 1}  ·  мало обменов" +
                    (first.r.Range == "" ? "" : "  ·  " + first.r.Range);
                q.Reason = liquid.r == null ? "Мало обменов. Перед выбором проверь курс." :
                    $"Больше обменов у награды №{liquid.i + 1}  ·  {liquid.r.Display}";
            }
        }
        int leader = Array.FindIndex(rows, r => r.Marked);
        int visible = Array.FindIndex(rows, r => !r.Choice.Band.IsEmpty);
        if (leader >= 0 && visible >= 0 && rows[leader].Choice.Band.IsEmpty)
            q.Details = $"◆  №{leader + 1}  ·  {rows[leader].Display}  ·  " +
                (leader < visible ? "прокрути вверх" : "прокрути вниз");
        return q;
    }

    // A pile cannot compete on its single-unit price. Compare complete rewards
    // separately, then express their value as a break-even quantity.
    static void ComparePile(Quote q, RewardRow[] rows, bool stale)
    {
        var pile = rows.First(r => r.Choice.Pile);
        var priced = rows.Select((r, i) => (r, i)).Where(x => x.r.Total > 0).OrderByDescending(x => x.r.Total).ToArray();
        q.Reason = pile.Unit > 0 ? "Размер груды неизвестен. Показан курс за штуку." : "Размер груды и курс веризия неизвестны.";
        if (stale) { q.Reason = "Прошлая сводка. Обнови цены перед выбором."; return; }
        if (priced.Length == 0) return;
        var (top, index) = priced[0];
        bool tie = priced.Length > 1 && top.Total - priced[1].r.Total <= 1e-8;
        if (tie) q.Details = "Среди оценённых наград несколько равных по цене.";
        else if (priced.Length > 1)
        {
            rows[index] = top with { Tentative = true };
            q.Details = $"◆  №{index + 1}  ·  дороже остальных с известной ценой";
        }
        if (pile.Unit <= 0) return;
        double required = Math.Floor(top.Total / pile.Unit + 1e-9) + 1;
        string reference = tie ? "лучших наград" : $"№{index + 1}";
        q.Reason = $"Размер груды неизвестен. Чтобы она была дороже {reference}, нужно от {required:N0} шт. веризия.";
    }
}
