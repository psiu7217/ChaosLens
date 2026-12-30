using System.Windows;
using System.Windows.Controls;

namespace ChaosLens;

public partial class Card
{
    void ShowRewards(RewardRow[] rewards)
    {
        Rewards.Children.Add(RewardLine(null, 0));
        for (int i = 0; i < rewards.Length; i++)
            Rewards.Children.Add(RewardLine(rewards[i], i + 1));
    }

    static FrameworkElement RewardLine(RewardRow? row, int number)
    {
        bool marked = row?.Marked == true, heading = row == null;
        string accent = row?.Best == true ? "#ABE7C1" : "#FFDB8F";
        var line = new Grid();
        foreach (int width in new[] { 28, 0, 38, 93 })
            line.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = width == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(width)
            });
        void Cell(int col, string text, string color, bool bold = false)
        {
            var label = new TextBlock
            {
                Text = text, FontSize = heading ? 12 : col == 3 ? 15 : 13,
                Foreground = Ink(heading ? "#D5B37B" : color),
                FontWeight = bold || marked || heading ? FontWeights.SemiBold : FontWeights.Normal,
                TextAlignment = col == 3 ? TextAlignment.Right : col == 1 ? TextAlignment.Left : TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap
            };
            Grid.SetColumn(label, col);
            line.Children.Add(label);
        }
        string? hint = null;
        if (row == null)
        {
            Cell(0, "№", ""); Cell(1, "Награда", ""); Cell(2, "Шт.", ""); Cell(3, "Стоимость", "");
        }
        else
        {
            var choice = row.Choice;
            Cell(0, number.ToString(), marked ? accent : "#B8A48B");
            Cell(1, choice.Name + (choice.Uncertain ? "  ?" : ""), marked ? accent : "#E8DAC1");
            Cell(2, choice.Count > 0 ? choice.Count.ToString() : "?", "#CCBAA1");
            string price = row.Total <= 0 ? "—" : row.Display != "" ? row.Display : Price(row.Total);
            Cell(3, (marked ? "◆ " : "") + price, marked ? accent : "#F2D59E", true);
            hint = $"Строка {number}  ·  {choice.Name}\n" +
                (row.Unit > 0 ? Price(row.Unit) + " за шт." + (row.Total > 0 ? "   ·   всего " + Price(row.Total) : "") :
                choice.Tag == "" ? "Не распознано название." : "Нет точной цены.") +
                (row.Note == "" ? "" : "\n" + row.Note) +
                (row.Thin && row.Unit > 0 && !row.Backup ? "\nМало обменов." : "") +
                (choice.Uncertain || choice.Count <= 0 ? "\nПроверь название и количество." : "");
        }
        return new Border
        {
            Child = line, Padding = new Thickness(3, 5, 9, 5), ToolTip = hint,
            BorderThickness = marked ? new Thickness(2, 1, 1, 1) : new Thickness(0, 0, 0, 1),
            BorderBrush = Ink(marked ? row?.Best == true ? "#609D75" : "#AD8042" : "#423525"),
            Background = Ink(marked ? row?.Best == true ? "#163025" : "#3C2C17" :
                heading ? "#2D241D" : number % 2 == 0 ? "#1F1B18" : "#171513")
        };
    }
}
