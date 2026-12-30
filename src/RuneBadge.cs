using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Rectangle = System.Drawing.Rectangle;

namespace ChaosLens;

// A temporary, click-through label for the row captured on this keypress.
// No further screen reads. Discard its coordinates on move, focus loss or expiry.
internal sealed class RuneBadge : Window
{
    Rectangle panel;
    IntPtr target;
    long until;

    internal RuneBadge()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowActivated = false;
        ShowInTaskbar = false;
        IsHitTestVisible = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        UseLayoutRounding = true;
    }

    internal static Border Label(RewardRow row)
    {
        var accent = row.Best ? Color.FromRgb(143, 226, 176) : Color.FromRgb(255, 207, 123);
        var ink = new SolidColorBrush(accent);
        return new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(22, 18, 15)),
            CornerRadius = new(3),
            BorderBrush = ink,
            BorderThickness = new(2, 1, 1, 1),
            Padding = new(8, 4, 9, 5),
            Child = new TextBlock
            {
                Text = "◆  " + (row.Tentative ? "≈ " : "") + row.Display,
                FontFamily = new FontFamily("Segoe UI"), FontSize = 15, FontWeight = FontWeights.SemiBold,
                Foreground = ink
            }
        };
    }

    internal static Rectangle Bounds(Rectangle frame, Rectangle band, int w, int h) =>
        new(frame.X + band.Right + 6, frame.Y + band.Top + (band.Height - h) / 2, w, h);

    internal Rectangle Place(IntPtr game, Rectangle frame, RewardRow row, Rectangle work)
    {
        if (row.Choice.Band.IsEmpty || !row.Marked || row.Display == "") return Rectangle.Empty;
        target = game;
        panel = frame;
        until = Environment.TickCount64 + 10000;
        if (!Current(game, Environment.TickCount64)) return Rectangle.Empty;
        Content = Label(row);
        var handle = new WindowInteropHelper(this).EnsureHandle();
        Windows.NoActivate(handle, clickThrough: true);
        var start = Bounds(frame, row.Choice.Band, 0, 0);
        Windows.SetWindowPos(handle, new IntPtr(-1), start.X, start.Y, 0, 0, 0x11);
        Show();
        UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(this);
        var bounds = Bounds(frame, row.Choice.Band, (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY));
        if (!work.Contains(bounds)) { Hide(); return Rectangle.Empty; }
        Windows.SetWindowPos(handle, new IntPtr(-1), bounds.X, bounds.Y, 0, 0, 0x11);
        return bounds;
    }

    internal bool Current(IntPtr game, long tick)
    {
        if (game != target || tick >= until) return false;
        try { return RuneReader.Area(game) == panel; }
        catch (InvalidDataException) { return false; }
    }
}
