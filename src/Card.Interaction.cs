using System.Windows;
using System.Windows.Input;
using Point = System.Drawing.Point;
using Forms = System.Windows.Forms;

namespace ChaosLens;

public partial class Card
{
    internal static Quote Example()
    {
        var item = new Item { Name = "Огненный след", Base = "Украшенные поножи", Kind = "rare", Level = 81 };
        KeyStat[] keys = [new("life", "Здоровье", 115, 0, ""), new("mana", "Мана", 152, 0, ""), new("speed", "Скорость %", 30, 0, "")];
        double[] prices = [2, 2.15, 2.45, 2.67, 2.67, 2.67, 2.75, 2.8, 3.1, 3.3];
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var rows = prices.Select((price, i) => new Listing($"demo{i}", price, "chaos", now.AddHours(-2 * i - 1),
            item.Base, [112 + i, 152 + i % 4, 30]) { Level = 79 + i % 4 });
        var feed = new Feed(JsonNode.Parse("""{"core":{"primary":"divine","rates":{"exalted":400,"chaos":20}}}""")!.AsObject(), now);
        var q = LiveMarket.Estimate(item, keys, rows, prices.Length, feed, now);
        q.Source = "Пример";
        q.Notice = "ДЕМО  ·  вымышленные цены";
        q.Details = "Перетащи окно за заголовок. Позиция сохранится.";
        q.Extra = "Наведи мышь на график или открой «Лоты», чтобы сравнить свойства.";
        q.Foot = "Демонстрация  ·  для оценки наведи на предмет";
        return q;
    }

    internal Action<Point, bool>? OnMove;
    internal Action? OnCheckUpdates;
    internal Action? OnUpdate;
    internal bool Pinned { get; private set; }
    internal bool ShowingRewards => current.Rewards.Length != 0;
    internal bool Dragging => Grip.IsMouseCaptured;
    Point dragStart, origin;
    bool moved;

    void InitInteraction()
    {
        CheckButton.ToolTip = $"Проверить обновления ChaosLens  ·  установлена {AppUpdates.Current}";
        Grip.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != 1) return;
            var pos = PointToScreen(new(0, 0));
            origin = new((int)pos.X, (int)pos.Y);
            dragStart = Forms.Cursor.Position;
            moved = false;
            e.Handled = Grip.CaptureMouse();
        };
        Grip.MouseMove += (_, e) =>
        {
            if (!Dragging) return;
            if (e.LeftButton != MouseButtonState.Pressed) { Grip.ReleaseMouseCapture(); return; }
            var p = Forms.Cursor.Position;
            int dx = p.X - dragStart.X, dy = p.Y - dragStart.Y;
            if (!moved && Math.Abs(dx) + Math.Abs(dy) < 4) return;
            moved = true;
            OnMove?.Invoke(new(origin.X + dx, origin.Y + dy), false);
        };
        Grip.MouseLeftButtonUp += (_, _) => Grip.ReleaseMouseCapture();
        Grip.LostMouseCapture += (_, _) =>
        {
            if (!moved || !IsVisible) return;
            moved = false;
            var p = PointToScreen(new(0, 0));
            OnMove?.Invoke(new((int)p.X, (int)p.Y), true);
        };
    }

    internal void LimitHeight(double maxHeight)
    {
        BodyScroll.MaxHeight = Math.Max(90, maxHeight - (UpdateBox.Visibility == Visibility.Visible ? 125 : 86));
    }

    void TogglePin(object sender, RoutedEventArgs e)
    {
        Pinned = !Pinned;
        Pin.ToolTip = Pinned ? "Включить автоматическое скрытие" : "Оставить окно открытым";
        if (Pinned)
        {
            Pin.Background = Ink("#653124");
            Pin.BorderBrush = Ink("#CE9957");
            Pin.Foreground = Ink("#FFE4A0");
        }
        else
        {
            Pin.ClearValue(BackgroundProperty);
            Pin.ClearValue(BorderBrushProperty);
            Pin.ClearValue(ForegroundProperty);
        }
    }

    internal void SetUpdate(Version? version, int progress, string? message = null, bool checking = false)
    {
        bool offer = version != null && message == null;
        Visible(UpdateBox, offer || message != null);
        Visible(UpdateButton, offer);
        CheckButton.IsEnabled = !checking && progress < 0;
        CheckButton.Opacity = CheckButton.IsEnabled ? 1 : .45;
        UpdateText.Text = version switch
        {
            null => message ?? "",
            _ when message != null => message,
            _ when progress < 0 => $"Доступна версия {version}",
            _ => $"Загрузка версии {version}   ·   {progress}%"
        };
        UpdateButton.IsEnabled = offer && progress < 0;
        UpdateButton.Content = progress < 0 ? "Обновить" : "Загрузка…";
        UpdateButton.ToolTip = "Скачать с GitHub, установить и перезапустить ChaosLens";
    }

    void CheckUpdatesClick(object sender, RoutedEventArgs e) => OnCheckUpdates?.Invoke();
    void UpdateClick(object sender, RoutedEventArgs e) => OnUpdate?.Invoke();
}
