using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace ChaosLens;

public partial class Card : Window
{
    Quote current = new();
    public Action? OnDismiss;
    public Card()
    {
        InitializeComponent();
        KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) HideCard(this, e); };
    }
    static void Visible(UIElement b, bool visible) => b.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    static void Set(TextBlock b, string s) { b.Text = s; Visible(b, s.Length > 0); }
    static Brush Ink(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;
    public void Paint(Quote q, string key = "F3")
    {
        current = q;
        Set(TitleText, q.Name);
        Set(BaseText, string.Join("    ·    ", new[] { q.Base, q.Source }.Where(s => s != "")));
        BaseText.Foreground = Ink(q.Live || q.Hourly && q.Notice == "" ? "#81DFC4" : "#ABC0C9");
        Set(Notice, q.Notice);
        Visible(RewardScroll, q.Rewards.Length > 0);
        RewardScroll.MaxHeight = Math.Clamp(SystemParameters.WorkArea.Height - 295, 164, 580);
        RewardScroll.ScrollToTop();
        Rewards.Children.Clear();
        foreach (var reward in q.Rewards) Rewards.Children.Add(RewardCell(reward));
        Set(Amount, q.Headline);
        Set(SideLabel, q.Quick != null ? "БЫСТРЕЕ" : q.Equivalent != "" ? "ЭКВИВАЛЕНТ" : "");
        Set(Side, q.Quick != null ? q.Offer : q.Equivalent);
        Set(Band, q.Status);
        Visible(PriceBox, q.Value != null && q.Rates.Length == 0);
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
            var s = new TextBlock { Text = k.Summary, FontSize = 12, Foreground = Ink("#C4DEE6"), TextTrimming = TextTrimming.CharacterEllipsis };
            Chips.Children.Add(new Border
            {
                Background = Ink("#1C2C34"),
                CornerRadius = new(5),
                Margin = new(0, 0, 6, 5),
                Padding = new(9, 5, 6, 5),
                Child = s,
                ToolTip = k.TradeId != "" ? k.Label + "   ≥ " + Num(q.Live ? Comparison.Minimum(k, q.Relaxed) : k.Min) : k.Label
            });
        }
        Visible(Chips, q.Keys.Length > 0);
        Visible(Warning, q.Caution);
        Set(Message, q.Reason);
        Set(Stamp, q.Foot != "" ? q.Foot : "Локальный расчёт  ·  не связано с GGG");
        Set(KeyTip, key);
        Visible(Browse, q.Trade != ""); Visible(Exact, q.Strict != "");
        Visible(Controls, q.Trade != "" || q.Examples.Length > 0);
        Visible(More, q.Examples.Length > 0);
        Visible(Examples, false); More.Content = q.Live ? "Лоты" : q.Keys.Length == 0 ? "История" : "Аналоги";
        Examples.Text = q.Live ? (q.Keys.Length > 0 ? "Цена · возраст · свойства по порядку" : "Цена · возраст · база") + "\n" + string.Join("\n", q.Examples) + "\nЦены объявлений. Продажа не подтверждена." :
            q.Hourly ? "Прямые обмены за 1 шт. по часам\n" + string.Join("\n", q.Examples) :
            q.Keys.Length == 0 ? "Первая котировка дня · UTC\n" + string.Join("\n", q.Examples) :
            "Ближайшие лоты · свойства в порядке выше\n" + string.Join("\n", q.Examples) + "\nЦены снимка в ex. Продажа не подтверждена.";
        Visible(Chart, q.Value != null && q.Prices.Length >= 4);
        Chart.Children.Clear();
        if (Chart.Visibility == Visibility.Visible) DrawChart(q.Prices, q.Value!.Value);
    }
    static FrameworkElement RewardCell(RewardRow row)
    {
        var choice = row.Choice;
        string count = choice.Count > 0 ? choice.Count.ToString() : "?";
        var cell = new StackPanel();
        cell.Children.Add(new TextBlock
        {
            Text = choice.Name + "  × " + count + (choice.Uncertain ? "  ?" : ""),
            FontWeight = FontWeights.SemiBold,
            Foreground = Ink("#ECF4F4"),
            TextWrapping = TextWrapping.Wrap,
            FontSize = 15
        });
        var amounts = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        var unit = new TextBlock
        {
            Text = row.Unit > 0 ? Price(row.Unit) + " / шт." : "Нет котировки",
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Ink("#A3BAC4")
        };
        DockPanel.SetDock(unit, Dock.Right);
        amounts.Children.Add(unit);
        amounts.Children.Add(new TextBlock
        {
            Text = row.Total > 0 ? "≈ " + Price(row.Total) + (row.Indirect ? " *" : "") : "Нет суммы",
            FontWeight = FontWeights.SemiBold,
            FontSize = 20,
            Foreground = Ink(row.Best ? "#82E2C3" : "#F5D49C")
        });
        cell.Children.Add(amounts);
        return new Border
        {
            Child = cell,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 9, 12, 10),
            Margin = new Thickness(0, 6, 0, 0),
            Background = Ink(row.Best ? "#163630" : "#192930"),
            BorderThickness = new Thickness(1),
            BorderBrush = Ink(row.Best ? "#55B89B" : "#29414D")
        };
    }
    static FrameworkElement RateCell(Rate rate, int count, bool hourly)
    {
        var cell = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        var value = new TextBlock
        {
            Text = Rate.Format(rate.Amount * count),
            FontSize = count == 1 ? 26 : 21,
            Foreground = Ink(count == 1 ? "#F2F9F9" : "#7FE3C3"),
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
            FontSize = 11,
            Foreground = Ink(rate.Id == "chaos" ? "#F7D59A" : rate.Id == "divine" ? "#85E0C6" : "#ADCCF2")
        });
        cell.ToolTip = hourly && !rate.Converted ? "В этой паре обменяли " + Rate.Format(rate.Units) + " шт. за час" : "Расчёт по курсам других пар";
        return cell;
    }
    void DrawChart(double[] data, double estimate)
    {
        double min = Math.Log(Math.Min(data.First(), estimate)), max = Math.Log(Math.Max(data.Last(), estimate));
        if (max - min < .1) { min -= .08; max += .08; }
        int Bin(double x) => (int)Math.Clamp(Math.Round((Math.Log(x) - min) / (max - min) * 37), 0, 37);
        int[] counts = new int[38];
        foreach (double p in data) counts[Bin(p)]++;
        for (int i = 0; i < 38; i++)
        {
            var h = counts[i] == 0 ? 2 : 5 + 16d * counts[i] / counts.Max();
            var bar = new Rectangle { Width = 7, Height = h, RadiusX = 1, RadiusY = 1, Fill = Ink(i == Bin(estimate) ? "#F4C582" : counts[i] > 0 ? "#6BD4BA" : "#36505A") };
            Canvas.SetLeft(bar, i * 9); Canvas.SetBottom(bar, 0); Chart.Children.Add(bar);
        }
        var mark = new Rectangle { Width = 2, Height = 23, Fill = Ink("#F4C582") };
        Canvas.SetLeft(mark, Bin(estimate) * 9 + 2); Chart.Children.Add(mark);
    }
    void Toggle(object sender, RoutedEventArgs e)
    {
        bool open = Examples.Visibility != Visibility.Visible;
        Visible(Examples, open); More.Content = open ? "Скрыть" : current.Live ? "Лоты" : current.Keys.Length == 0 ? "История" : "Аналоги";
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
        Panel.Measure(new Size(Width, double.PositiveInfinity));
        var size = Panel.DesiredSize;
        Panel.Arrange(new Rect(0, 0, Width, size.Height)); Panel.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Width, (int)Math.Ceiling(size.Height), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(Panel); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var s = File.Create(path); encoder.Save(s);
    }
}
