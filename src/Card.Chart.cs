using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ChaosLens;

public partial class Card
{
    PriceDistribution? distribution;
    RateSample[] series = [];
    double? hover;

    void InitChart()
    {
        Chart.SizeChanged += (_, _) => DrawPlot();
        Chart.MouseMove += (_, e) => InspectChart(e.GetPosition(Chart).X);
        Chart.MouseLeave += (_, _) => InspectChart(null);
    }

    void SetPlot(Quote quote)
    {
        var estimate = quote.Estimate;
        distribution = estimate == null || estimate.Sample.SamePrice ? null :
            PriceDistribution.Create(estimate.Sample.Copy(), estimate.Chaos);
        series = quote.History;
        hover = null;
        Visible(Plot, distribution != null || series.Length >= 2);
        DrawPlot();
    }

    internal void InspectChart(double? x)
    {
        double width = Chart.ActualWidth;
        if (hover is double old && x is double next && width > 0)
        {
            if (distribution != null && (int)(old / width * PriceDistribution.Slots) == (int)(next / width * PriceDistribution.Slots)) return;
            if (distribution == null && Math.Abs(old - next) < 2) return;
        }
        hover = x;
        DrawPlot();
    }

    void DrawPlot()
    {
        Chart.Children.Clear();
        double w = Chart.ActualWidth, h = Chart.Height;
        if (w < 10 || Plot.Visibility != Visibility.Visible) return;
        void Line(double x1, double y1, double x2, double y2, string color, double width = 1)
        {
            Chart.Children.Add(new Line { X1 = x1, X2 = x2, Y1 = y1, Y2 = y2, Stroke = Ink(color), StrokeThickness = width, IsHitTestVisible = false });
        }
        void Shape(Shape shape, double x, double y)
        {
            shape.IsHitTestVisible = false;
            Canvas.SetLeft(shape, x); Canvas.SetTop(shape, y);
            Chart.Children.Add(shape);
        }
        for (int i = 1; i <= 3; i++)
        {
            var y = Math.Floor(h * i / 3) - .5;
            Line(0, y, w, y, i == 3 ? "#6B5434" : "#342C23");
        }
        if (distribution is { } d)
        {
            var selected = hover is double x ? d.Nearest(x / w) : null;
            bool atMarker = hover is double mx && (int)(mx / w * PriceDistribution.Slots) == d.Marker;
            if (atMarker && selected?.Index != d.Marker) selected = null;
            string caption = current.MarketTotal > d.Count ? $"Продавцов  {d.Count}   ·   найдено {current.MarketTotal:N0}" : $"Цены аналогов  ·  {d.Count}";
            ChartTitle.Text = selected?.Label ?? (atMarker ? "◆  Ваш предмет" : caption);
            ChartLegend.Text = selected == null ? (atMarker ? "В этой группе нет лотов" : "◆  Ваш предмет") :
                $"Лотов  {selected.Count} из {d.Count}   ·   {100d * selected.Count / d.Count:0.#}%";
            PlotLeft.Text = Num(d.Low);
            PlotRight.Text = Num(d.High);
            PlotCenter.Text = "Цена в хаосах";
            double step = w / PriceDistribution.Slots;
            int peak = d.Bins.Max(b => b.Count);
            foreach (var b in d.Bins)
            {
                double height = 4 + (h - 13) * b.Count / peak;
                bool active = b == selected;
                var fill = active || b.Index == d.Marker ?
                    new LinearGradientBrush(Color.FromRgb(255,224,144), Color.FromRgb(166,103,43), 90) :
                    new LinearGradientBrush(Color.FromRgb(144,205,180), Color.FromRgb(52,106,94), 90);
                Shape(new Rectangle { Fill = fill, Width = step - 3, Height = height, Opacity = active || selected == null ? 1 : .55 },
                    b.Index * step + 1.5, h - 1 - height);
            }
            double marker = (d.Marker + .5) * step;
            Line(marker, 5, marker, h, "#E4AF61");
            Shape(new Polygon { Points = new() { new(0,4), new(4,0), new(8,4), new(4,8) }, Fill = Ink("#FFD380") }, marker - 4, 0);
            if (selected != null)
            {
                double pos = (selected.Index + .5) * step;
                Line(pos, 0, pos, h, "#FFE4AE");
            }
        }
        else if (series.Length >= 2)
        {
            var first = series[0]; var last = series[^1];
            double min = series.Min(s => s.Rate.Amount), max = series.Max(s => s.Rate.Amount);
            string unit = last.Rate.Id switch { "chaos" => "хаос.", "divine" => "div", _ => "ex" };
            DateTime Local(RateSample s) => DateTimeOffset.FromUnixTimeSeconds(s.End).LocalDateTime;
            double X(RateSample s) => 4 + (w - 8) * (s.End - first.End) / (last.End - first.End);
            double Y(RateSample s) => min == max ? h / 2 : 5 + (h - 11) * (max - s.Rate.Amount) / (max - min);
            var active = hover is double mouse ? series.MinBy(s => Math.Abs(X(s) - mouse)) : null;
            double diff = 100 * (last.Rate.Amount / first.Rate.Amount - 1);
            ChartTitle.Text = active == null ? $"Курс за 1 шт.  ·  {unit}" : $"{Local(active):dd.MM  HH:mm}   ·   {Rate.Format(active.Rate.Amount)} {unit}";
            ChartLegend.Text = active == null ? $"{diff:+0.##;-0.##;0}%" : $"Объём  {Rate.Format(active.Rate.Units)} шт.";
            PlotLeft.Text = Local(first).ToString("dd.MM  HH:mm");
            PlotRight.Text = Local(last).ToString("dd.MM  HH:mm");
            PlotCenter.Text = "Конец часа";
            for (int i = 1; i < series.Length; i++)
            {
                var a = series[i - 1]; var b = series[i];
                if (b.End - a.End != 3600) continue;
                Line(X(a), Y(a), X(b), Y(b), "#80C8A6", 1.8);
            }
            if (active != null) Line(X(active), 0, X(active), h, "#C49554");
            foreach (var s in series)
            {
                double r = s == active ? 4 : 2.7;
                Shape(new Ellipse { Width = 2*r, Height = 2*r, Fill = Ink(s == active || s == last ? "#FFE09B" : "#8ECDB0") }, X(s) - r, Y(s) - r);
            }
        }
    }
}
