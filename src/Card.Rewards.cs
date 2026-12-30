using System.Windows;
using System.Windows.Controls;

namespace ChaosLens;

public partial class Card
{
    internal Action? OnResetPages;
    void ResetRunes(object sender, RoutedEventArgs e) => OnResetPages?.Invoke();

    void ShowRewards(RewardRow[] rewards)
    {
        int first = Array.FindIndex(rewards, r => !r.Choice.Band.IsEmpty);
        int last = Array.FindLastIndex(rewards, r => !r.Choice.Band.IsEmpty);
        bool combined = first >= 0 && (first > 0 || last < rewards.Length - 1);
        Visible(PageBar, combined);
        PageText.Text = $"На экране  {first + 1}–{last + 1}  из  {rewards.Length}";
        int leader = Array.FindIndex(rewards, r => r.Marked);
        if (leader >= 0) PageText.Text += $"    ◆  №{leader + 1}" + (leader < first ? "  ↑" : leader > last ? "  ↓" : "");
        Rewards.Children.Add(RewardLine(null, 0));
        for (int i = 0; i < rewards.Length; i++)
        {
            var line = RewardLine(rewards[i], i + 1);
            if (combined && rewards[i].Choice.Band.IsEmpty && !rewards[i].Marked) line.Opacity = .7;
            Rewards.Children.Add(line);
        }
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
                Text = text, FontSize = heading || col == 3 && row?.Choice.Pile == true ? 12 : col == 3 ? 15 : 13,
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
            Cell(2, choice.Count > 0 ? choice.Count.ToString() : choice.Pile ? "—" : "?", "#CCBAA1");
            string price = choice.Pile && row.Unit > 0 ? row.Display :
                row.Total <= 0 ? "—" : row.Display != "" ? row.Display : Price(row.Total);
            if (choice.Skill != "" && choice.Level == 0 && !choice.Support && row.Total > 0) price = "≈ " + price;
            Cell(3, (marked ? "◆ " : "") + price, marked ? accent : "#F2D59E", true);
            hint = $"Строка {number}  ·  {choice.Name}\n" +
                (row.Unit > 0 ? Price(row.Unit) + " за шт." + (row.Total > 0 ? "   ·   всего " + Price(row.Total) : "") :
                choice.Tag == "" ? "Название не удалось сопоставить со справочником." : "Нет точной цены.") +
                (row.Note == "" ? "" : "\n" + row.Note) +
                (row.Thin && row.Unit > 0 && !row.Backup ? choice.Skill != "" ? "\nМало продавцов." : "\nМало обменов." : "") +
                (choice.Pile ? "\nКоличество веризия в груде не указано." :
                    choice.Uncertain || choice.Count <= 0 ? "\nПроверь название и количество." : "");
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
