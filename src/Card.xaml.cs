using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ChaosLens;

public partial class Card : Window
{
    Quote current = new();
    public Action? OnDismiss;
    internal Action<Quote>? OnRefreshPrice;
    void RequestPrice(object sender, RoutedEventArgs e)
    {
        if (!RefreshPrice.IsEnabled || !current.CanRefresh || OnRefreshPrice == null) return;
        RefreshPrice.IsEnabled = false;
        RefreshPrice.Content = "Обновляю…";
        OnRefreshPrice(current);
    }
    internal Action? OnResize;
    public Card()
    {
        InitializeComponent();
        InitInteraction();
        InitChart();
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) HideCard(this, e); };
    }
    static void Visible(UIElement b, bool visible) => b.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    static void Set(TextBlock b, string s) { b.Text = s; Visible(b, s.Length > 0); }
    static Brush Ink(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    public void Paint(Quote q, string key = "F3", bool offline = false)
    {
        current = q;
        Set(TitleText, q.Name);
        // Keep a short suffix on the same line without shrinking very long names indefinitely.
        TitleText.FontSize = 21;
        TitleText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        if (TitleText.DesiredSize.Width > Width - 48)
            TitleText.FontSize = Math.Max(18, Math.Floor(21 * (Width - 48) / TitleText.DesiredSize.Width));
        Visible(CacheRow, q.CanRefresh);
        CacheText.Text = q.Source != "" ? q.Source : "Кэш поиска Trade";
        RefreshPrice.Content = "Обновить цену";
        RefreshPrice.IsEnabled = q.CanRefresh && !offline;
        RefreshPrice.ToolTip = offline ? "Для обновления выключи офлайн-режим в трее." :
            "Заново запросить лоты Trade 2 для этого предмета. Буфер обмена не используется.";
        Set(BaseText, q.CanRefresh ? q.Base : string.Join("    ·    ", new[] { q.Base, q.Source }.Where(s => s != "")));
        if (!q.CanRefresh && q.Live && q.Base.Length > 0 && q.Source.Length > 0)
        {
            BaseText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (BaseText.DesiredSize.Width > Width - 48) BaseText.Text = q.Base + "\n" + q.Source;
        }
        BaseText.Foreground = Ink(q.Reused ? "#EBC482" : q.Live || q.Hourly && q.Notice == "" ? "#91D8B5" : "#CCB89A");
        BaseText.ToolTip = q.Reused ? "Повторная оценка из памяти. Через минуту после проверки F3 снова запросит Trade." : null;
        Set(Notice, q.Notice);
        Visible(Rewards, q.Rewards.Length > 0);
        BodyScroll.ScrollToTop();
        Rewards.Children.Clear();
        foreach (var reward in q.Rewards) Rewards.Children.Add(RewardCell(reward));
        Set(Amount, q.Headline);
        Set(SideLabel, q.Quick != null ? "БЫСТРЕЕ" : q.Equivalent != "" ? "ЭКВИВАЛЕНТ" : "");
        Set(Side, q.Quick != null ? q.Offer : q.Equivalent);
        Set(Band, q.Status);
        ShowConfidence(q.Estimate?.Confidence);
        Visible(PriceBox, q.Estimate != null);
        Visible(ExchangeBox, q.Rates.Length > 0);
        Visible(StackPanelRates, q.Stack > 1);
        StackLabel.Text = "СТОПКА  ×  " + q.Stack;
        UnitRates.Children.Clear();
        StackRates.Children.Clear();
        foreach (var rate in q.Rates)
        {
            UnitRates.Children.Add(RateCell(rate, 1, q.Hourly));
            if (q.Stack > 1) StackRates.Children.Add(RateCell(rate, q.Stack, q.Hourly));
        }
        Set(Summary, q.Details);
        Set(Extra, q.Extra);
        Chips.Children.Clear();
        foreach (var k in q.Keys)
        {
            if (k.TradeId == "@ilvl" && Comparison.ByDamage(q.Keys)) continue;
            var stat = new DockPanel();
            var number = new TextBlock
            {
                Text = RollText(k, k.Roll), FontWeight = FontWeights.SemiBold,
                Foreground = Ink(k.Secondary ? "#A1DABF" : "#FFDE9F"), Margin = new(6, 0, 0, 0)
            };
            DockPanel.SetDock(number, Dock.Right);
            stat.Children.Add(number);
            stat.Children.Add(new TextBlock
            {
                Text = (k.Secondary ? "◇ " : "") + k.Label.TrimEnd('%', ' '), FontSize = 13,
                Foreground = Ink(k.Secondary ? "#B7D7CA" : "#DAC9B2"), VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Chips.Children.Add(new Border
            {
                Background = Ink("#24201D"),
                BorderBrush = Ink("#413526"), BorderThickness = new(1),
                Margin = new(0, 0, 6, 5),
                Padding = new(9, 4, 9, 4),
                Child = stat,
                ToolTip = k.Hint ?? (q.Estimate?.Source == PriceSource.Model ? k.Summary + " · свойство для сравнения со снимком" :
                    k.Secondary ? k.Summary + " · дополнительное сходство, в строгом поиске обязательно" :
                    k.TradeId != "" ? k.Label + "   ≥ " + Num(Comparison.Minimum(k, q.Relaxed)) : k.Label)
            });
        }
        Visible(Chips, q.Keys.Length > 0);
        Visible(Warning, q.Caution);
        Set(Message, q.Reason);
        Stamp.ToolTip = q.Foot.Length > 0 ? q.Foot : null;
        Set(Stamp, q.Foot != "" ? q.Foot : "Локальный расчёт  ·  не связано с GGG");
        Set(KeyTip, key);
        Visible(Browse, q.Trade != ""); Visible(Exact, q.Strict != "");
        Exact.Content = q.WiderLink ? "Шире  ↗" : Comparison.ByDamage(q.Keys) || q.Keys.Any(k => k.Combined || k.Secondary || Comparison.PerSocket(k.Key)) ? "Точнее  ↗" : "Та же база  ↗";
        Exact.ToolTip = q.WiderLink ? "Сохранить виды бонусов за гнездо и расширить диапазон значений" :
            q.Keys.Any(k => k.Secondary) ? "На той же базе с обязательными свойствами ◇ и полным минимумом уровня предмета" : "Сравнить на той же базе с более близкими роллами";
        Visible(Controls, q.Trade != "" || q.Strict != "" || q.DetailCount > 0);
        Visible(More, q.DetailCount > 0);
        DetailRows.Children.Clear();
        SetExpanded(false);
        MoreLabel.Text = q.Lots.Length == 0 ? "История" : q.HasListings ? "Лоты" : "Аналоги";
        int outside = q.Lots.Count(l => l.Advantage != "");
        MoreCount.Text = outside > 0 && outside < q.DetailCount ? $"{q.DetailCount - outside} + {outside}" : q.DetailCount.ToString();
        More.Margin = new(q.Trade == "" && q.Strict == "" ? 0 : 7, 0, 0, 0);
        SetPlot(q);
    }
    void ShowConfidence(Confidence? rating)
    {
        Visible(ConfidenceRow, rating != null);
        ConfidenceRow.ToolTip = rating?.Hint;
        if (rating == null) { ConfidenceText.Text = ""; return; }
        var color = Ink(rating.Score switch
        {
            >= 90 => "#87E5AE", >= Confidence.High => "#ACDB97",
            >= 60 => "#F2CE7F", >= 50 => "#F5AB65", >= 35 => "#FF9376", _ => "#FF7974"
        });
        ConfidenceText.Text = $"{rating.Label}  ·  {rating.Score}%";
        ConfidenceText.Foreground = ConfidenceFill.Background = color;
        ConfidenceScale.ScaleX = rating.Score / 100d;
    }

    static FrameworkElement RewardCell(RewardRow row)
    {
        var choice = row.Choice;
        string count = choice.Count > 0 ? choice.Count.ToString() : "?";
        var cell = new StackPanel();
        cell.Children.Add(new TextBlock
        {
            Text = (row.Best ? "◆  " : "") + choice.Name + "  × " + count + (choice.Uncertain ? "  ?" : ""),
            FontWeight = FontWeights.SemiBold,
            Foreground = Ink("#F8E8CE"),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 15
        });
        var amounts = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        var unit = new TextBlock
        {
            Text = row.Unit > 0 ? Price(row.Unit) + " / шт." : "Нет котировки",
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Ink("#C7B79E")
        };
        DockPanel.SetDock(unit, Dock.Right);
        amounts.Children.Add(unit);
        amounts.Children.Add(new TextBlock
        {
            Text = row.Total > 0 ? "≈ " + Price(row.Total) + (row.Indirect ? " *" : "") : "Нет суммы",
            FontWeight = FontWeights.SemiBold,
            FontSize = 22,
            Foreground = Ink(row.Best ? "#9DE3B1" : "#F5D49C")
        });
        cell.Children.Add(amounts);
        return new Border
        {
            Child = cell,
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(12, 9, 12, 10),
            Margin = new Thickness(0, 6, 0, 0),
            Background = Ink(row.Best ? "#15291E" : "#211D19"),
            BorderThickness = new Thickness(1),
            BorderBrush = Ink(row.Best ? "#659668" : "#604927")
        };
    }
    static FrameworkElement RateCell(Rate rate, int count, bool hourly)
    {
        var cell = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        var value = new TextBlock
        {
            Text = Rate.Format(rate.Amount * count),
            FontSize = count == 1 ? 28 : 22,
            Foreground = Ink(count == 1 ? "#FFE3A7" : "#97D7B3"),
            FontWeight = FontWeights.SemiBold
        };
        cell.Children.Add(new Viewbox
        {
            Child = value,
            StretchDirection = StretchDirection.DownOnly,
            HorizontalAlignment = HorizontalAlignment.Left,
            MaxHeight = count == 1 ? 37 : 30
        });
        cell.Children.Add(new TextBlock
        {
            Text = rate.Label + (hourly && rate.Converted ? " *" : ""),
            FontWeight = FontWeights.Bold,
            FontSize = 12,
            Foreground = Ink(rate.Id == "chaos" ? "#F7D59A" : rate.Id == "divine" ? "#C9BCFF" : "#ADCCF2")
        });
        cell.ToolTip = hourly && !rate.Converted ? "В этой паре обменяли " + Rate.Format(rate.Units) + " шт. за час" : "Расчёт по курсам других пар";
        return cell;
    }
    void HideCard(object sender, RoutedEventArgs e) { OnDismiss?.Invoke(); Hide(); }
    void OpenWide(object sender, RoutedEventArgs e) => Go(current.Trade);
    void OpenStrict(object sender, RoutedEventArgs e) => Go(current.Strict);
    void Go(string url)
    {
        if (!url.StartsWith("https://www.pathofexile.com/trade2/search/poe2/")) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); Hide(); }
        catch { Visible(Warning, true); Set(Message, "Не удалось открыть браузер."); }
    }
    public void RenderFile(string path)
    {
        Panel.Width = Width;
        Panel.Measure(new Size(Width, double.PositiveInfinity));
        var size = Panel.DesiredSize;
        Panel.Arrange(new Rect(0, 0, Width, size.Height)); Panel.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Width, (int)Math.Ceiling(Panel.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(Panel); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var s = File.Create(path); encoder.Save(s);
    }
}
