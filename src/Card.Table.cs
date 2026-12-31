using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ChaosLens;

public partial class Card
{
    enum RowKind { Header, HistoryHeader, Own, Offer, History }
    record Column(string Label, int Width = 0, string? Hint = null, bool Numeric = false);
    record Cell(string Text, string? Hint = null);
    static string RollText(KeyStat key, double? value) =>
        value == null ? "—" : key.PresenceOnly ? "Да" : Num(value.Value) + (key.Label.EndsWith('%') ? "%" : "");

    void SetExpanded(bool open)
    {
        Visible(Examples, open);
        Chevron.RenderTransform = new RotateTransform(open ? 180 : 0);
        int outside = current.Lots.Count(l => l.Advantage != "");
        More.ToolTip = open ? "Свернуть таблицу" : outside == 0 ? "Показать таблицу" :
            $"Близких лотов — {current.Lots.Length - outside}. Вне оценки — {outside}.";
        if (open) More.BorderBrush = Ink("#D7AB69");
        else More.ClearValue(BorderBrushProperty);
    }

    void Toggle(object sender, RoutedEventArgs e)
    {
        bool open = Examples.Visibility != Visibility.Visible;
        if (open && DetailRows.Children.Count == 0)
        {
            if (current.Lots.Length > 0) ShowLots(current);
            else ShowHistory(current);
        }
        SetExpanded(open);
        OnResize?.Invoke();
        if (open)
        {
            // Keep the headings and the collapse button reachable even for a long list.
            BodyScroll.UpdateLayout();
            double controlsTop = Controls.TranslatePoint(new(0, 0), BodyScroll).Y + BodyScroll.VerticalOffset;
            BodyScroll.ScrollToVerticalOffset(Math.Clamp(controlsTop - 6, 0, BodyScroll.ScrollableHeight));
        }
    }

    static string ShortName(KeyStat key, int count)
    {
        var label = key.Label.TrimEnd('%', ' ');
        if (count < 2 || count <= 3 && label.Length <= 9 && !Comparison.PerSocket(key.Key)) return label;
        return label switch
        {
            "Здоровье" or "Здоровье ∑" => "Жизнь",
            "Раскол · Жизнь" => "Раскол",
            "Броня к стихиям" => "Стих.",
            "Реген. жизни/с" => "Рег./с",
            "Мана ∑" => "Мана",
            "Порог оглушения" => "Оглуш.",
            "Броня (20%)" => "Броня",
            "Урон/с (20%)" or "Урон/с" => "DPS",
            "Физ./с (20%)" or "Физ./с" => "Физ.",
            "Холод / удар" => "Холод",
            "Молния / удар" => "Молн.",
            "Огонь / удар" => "Огонь",
            "К уклонению" => "Уклон.",
            "Радиус обзора" => "Обзор",
            "Свободно свойств" => "Своб.",
            "Своб. префиксы" => "Преф.",
            "Своб. суффиксы" => "Суф.",
            "Редк. базы" => "База",
            "Макс. мана" => "Мана %",
            "Меткость" => "Метк.",
            "Интеллект ∑" => "Инт. ∑",
            "Все атрибуты" => "Атр.",
            "Эфф. маны чар" => "Эфф.",
            "Колд. выброс" => "Выброс",
            "Реген. маны" => "Реген.",
            "Скорость чар" => "Скор.",
            "Урон чар" => "Чары",
            "Редкость ∑" => "Редк.",
            "Молния к атакам" => "Молн.",
            "Холод к атакам" => "Холод",
            "Огонь к атакам" => "Огонь",
            "Физ. к атакам" => "Физ.",
            "Хаос к атакам" => "Хаос",
            "Урон хаосом" => "Хаос",
            "Урон огнём" => "Огонь",
            "Урон холодом" => "Холод",
            "Урон молнией" => "Молн.",
            "Стихии ∑" => count >= 5 ? "Стих." : "Стихии",
            "К шансу крита" => "Крит",
            "Мана за убийство" => "За уб.",
            "Разложение" => "Разл.",
            "Интеллект" => "Инт.",
            "Ловкость" => "Ловк.",
            "Доп. огонь" => "Огонь",
            "Доп. молния" => "Молн.",
            "Доп. холод" => "Холод",
            "Скорость" when count >= 4 => "Скор.",
            "Уклонение" => "Уклон.",
            "Энерг. щит" => "Щит",
            "Гнёзда" when count >= 4 => "Гн.",
            "Защита" when count >= 4 => "Защ.",
            "Редк. предметов" => "Редк.",
            "Редк. монстров" => "Мон.",
            "Эффективность" => "Эфф.",
            "Размер групп" => "Груп.",
            "Выпадение" => "Вып.",
            "Заряженная земля" => "Шок",
            "Пробитие" => "Проб.",
            _ when Comparison.PerSocket(key.Key) => label.Split(" / ")[0] switch
            {
                "Защита" => "Защ.¹", "Стихии" => "Стих.¹", "Реген." => "Рег.¹", "Редкость" => "Редк.¹",
                var name => name + "¹"
            },
            _ => label
        };
    }

    void ShowLots(Quote q)
    {
        // Crafting bases can already include @ilvl as a trade filter. Keep the
        // original indices when omitting it so the other rolls never shift.
        var stats = q.Keys.Select((key, index) => (key, index))
            .Where(s => !q.HasListings || s.key.TradeId != "@ilvl").ToArray();
        var columns = new List<Column> { new("Цена", q.HasListings ? 78 : 92, "Цена объявления") };
        if (q.HasListings)
        {
            columns.Add(new("Возраст", 62, "Сколько времени лот на рынке"));
            columns.Add(new("Ур.", 40, "Уровень предмета", true));
        }
        foreach (var (key, _) in stats)
            columns.Add(new(ShortName(key, stats.Length), 0, key.Summary, true));
        if (stats.Length == 0) columns.Add(new("База"));
        Header(columns);

        if (stats.Length > 0 || q.HasListings && q.ItemLevel > 0)
        {
            var yours = new List<Cell> { new("У вас", "Свойства оцениваемого предмета") };
            if (q.HasListings) yours.AddRange([new(""), new(q.ItemLevel > 0 ? q.ItemLevel.ToString() : "—")]);
            foreach (var (key, _) in stats) yours.Add(new(RollText(key, key.Roll), key.Summary));
            if (stats.Length == 0) yours.Add(new("—"));
            AddRow(columns, yours, RowKind.Own);
        }
        bool outside = false;
        foreach (var lot in q.Lots)
        {
            if (!outside && lot.Advantage != "")
            {
                DetailRows.Children.Add(new TextBlock
                {
                    Text = "Вне оценки  ·  дополнительные бонусы", FontSize = 12, FontWeight = FontWeights.SemiBold,
                    Foreground = Ink("#F0BB88"), Background = Ink("#38231C"), Padding = new(9, 5, 9, 5)
                });
                outside = true;
            }
            var tip = string.Join("  ·  ", new[] { lot.Base, lot.Price, lot.Chaos is double c && !lot.Price.EndsWith(" c") ? "≈ " + Price(c) : "" }.Where(x => x != ""));
            if (lot.Fit.HasValue) tip += $"\nСходство с предметом — {Math.Round(lot.Fit.Value * 100)}%. Учитываются база, свойства и места под крафт.";
            var cells = new List<Cell> { new(lot.Price, tip) };
            if (q.HasListings) cells.AddRange([new(lot.Age ?? "—"), new(lot.Level > 0 ? lot.Level.ToString() : "—")]);
            foreach (var (key, index) in stats)
            {
                var value = RollText(key, lot.Rolls.ElementAtOrDefault(index));
                cells.Add(new(value, key.Label.TrimEnd(' ', '%') + "  " + value + "   ·   у вас " + RollText(key, key.Roll)));
            }
            if (stats.Length == 0) cells.Add(new(lot.Base));
            AddRow(columns, cells, RowKind.Offer, lot.Advantage);
        }
        DetailNote.Text = (stats.Length > 1 && stats.Any(s => Comparison.PerSocket(s.key.Key)) ? "¹ За заполненное гнездо.\n" : "") +
            (q.Lots.Any(l => l.Fit.HasValue) ? "Наведи на цену, чтобы увидеть сходство.\n" : "") +
            (q.Live ? "Цены объявлений. Продажи не подтверждены." : q.HasListings ? "Наведи курсор на ячейку, чтобы увидеть подробности." : "Цены объявлений из снимка рынка в ex.");
    }

    void ShowHistory(Quote q)
    {
        if (q.Hours.Length > 0)
        {
            var units = q.Hours.SelectMany(h => h.Rates).DistinctBy(r => r.Id).ToArray();
            var columns = new List<Column> { new("Период", 142, "Местное время") };
            foreach (var unit in units) columns.Add(new(unit.Label, Numeric: true));
            Header(columns, history: true);
            foreach (var hour in q.Hours)
            {
                var cells = new List<Cell> { new(hour.Period) };
                foreach (var unit in units)
                {
                    var r = hour.Rates.FirstOrDefault(x => x.Id == unit.Id);
                    cells.Add(r == null ? new("—", "Нет прямых обменов") :
                        new(Rate.Format(r.Amount), "Объём за час  ·  " + Rate.Format(r.Units) + " шт."));
                }
                AddRow(columns, cells, RowKind.History);
            }
            DetailNote.Text = "Прямые обмены за 1 шт.  ·  местное время";
        }
        else
        {
            Column[] columns = [new("Дата (UTC)", 142), new("Цена", Numeric: true)];
            Header(columns, history: true);
            foreach (var day in q.Daily)
                AddRow(columns, [new(day.Date), new(Price(day.Price))], RowKind.History);
            DetailNote.Text = "Первая сохранённая котировка за день";
        }
    }

    void Header(IReadOnlyList<Column> columns, bool history = false) =>
        AddRow(columns, columns.Select(c => new Cell(c.Label)).ToArray(), history ? RowKind.HistoryHeader : RowKind.Header);

    void AddRow(IReadOnlyList<Column> columns, IReadOnlyList<Cell> cells, RowKind kind, string note = "")
    {
        bool header = kind is RowKind.Header or RowKind.HistoryHeader;
        bool history = kind is RowKind.History or RowKind.HistoryHeader;
        bool own = kind == RowKind.Own;
        var grid = new Grid { MinHeight = 28 };
        var border = new Border
        {
            Child = grid, BorderThickness = new(0, 0, 0, header || own ? 1 : 0),
            BorderBrush = Ink(own ? "#385346" : "#795936"),
            Background = Ink(header ? "#35291F" : own ? "#182D26" : DetailRows.Children.Count % 2 == 0 ? "#211E1B" : "#191715")
        };
        if (!header && !own)
        {
            var normal = border.Background;
            border.MouseEnter += (_, _) => border.Background = Ink("#3A3025");
            border.MouseLeave += (_, _) => border.Background = normal;
        }
        for (int i = 0; i < columns.Count; i++)
        {
            var col = columns[i];
            var cell = cells[i];
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = col.Width == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(col.Width)
            });
            bool price = kind == RowKind.Offer && i == 0;
            var text = new TextBlock
            {
                Text = cell.Text,
                Foreground = Ink(header ? "#E3C38E" : cell.Text == "—" ? "#998D7C" : own ? "#ACE3C5" :
                    price || history && i > 0 ? "#FFE0A0" : col.Numeric ? "#EFE4D1" : "#C7BBA8"),
                FontWeight = price ? FontWeights.Bold : header || own || history && i > 0 ? FontWeights.SemiBold : FontWeights.Normal,
                FontSize = header ? 12 : price ? 14 : 13,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = history && i > 0 ? TextAlignment.Right : col.Numeric ? TextAlignment.Center : TextAlignment.Left,
                TextTrimming = header ? TextTrimming.CharacterEllipsis : TextTrimming.None,
                TextWrapping = !header && !col.Numeric ? TextWrapping.Wrap : TextWrapping.NoWrap
            };
            FrameworkElement content = col.Numeric && !header
                ? new Viewbox { Child = text, StretchDirection = StretchDirection.DownOnly,
                    HorizontalAlignment = history ? HorizontalAlignment.Right : HorizontalAlignment.Center }
                : text;
            content.Margin = new(i == 0 ? 9 : 2, 4, history && i > 0 ? 10 : 2, 4);
            content.ToolTip = cell.Hint ?? col.Hint;
            ToolTipService.SetInitialShowDelay(content, 200);
            Grid.SetColumn(content, i);
            grid.Children.Add(content);
        }
        if (note != "")
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var bonus = new TextBlock
            {
                Text = note, FontSize = 12, TextWrapping = TextWrapping.Wrap,
                Foreground = Ink("#EFBA87"), Margin = new(9, 0, 9, 5)
            };
            Grid.SetColumnSpan(bonus, columns.Count);
            Grid.SetRow(bonus, 1);
            grid.Children.Add(bonus);
        }
        DetailRows.Children.Add(border);
    }
}
