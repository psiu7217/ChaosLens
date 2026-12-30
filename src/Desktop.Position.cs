using System.Drawing;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace ChaosLens;

// Physical offsets from the work area survive moves of a monitor on the virtual desktop.
internal sealed record CardPosition(string Display, int X, int Y)
{
    internal Point Resolve(Rectangle area, int width, int height) => new(
        area.Left + Math.Clamp(X, 0, Math.Max(0, area.Width - width)),
        area.Top + Math.Clamp(Y, 0, Math.Max(0, area.Height - height)));
}

internal sealed partial class Desktop
{
    void Place(int x, int y) => Windows.SetWindowPos(handle, new IntPtr(-1), x, y, 0, 0, 0x11);

    void Move(Point location, bool finished)
    {
        badge.Hide();
        if (!finished) { Place(location.X, location.Y); return; }
        var screen = Forms.Screen.FromHandle(handle);
        var area = screen.WorkingArea;
        var point = Fit(screen, new(screen.DeviceName, location.X - area.Left, location.Y - area.Top));
        options = options with { Position = new(screen.DeviceName, point.X - area.Left, point.Y - area.Top) };
        Store();
    }

    void PlaceBadge(IntPtr target, Rectangle panel, RewardRow leader)
    {
        if (card.Dragging || Windows.GetForegroundWindow() != target) return;
        var area = Forms.Screen.FromHandle(target).WorkingArea;
        var bounds = badge.Place(target, panel, leader, area);
        if (bounds.IsEmpty) return;
        // Only make room during this scan. Keep the saved card position intact.
        var p = card.PointToScreen(new(0, 0));
        var dpi = VisualTreeHelper.GetDpi(card);
        var current = new Rectangle((int)p.X, (int)p.Y, (int)Math.Ceiling(card.ActualWidth * dpi.DpiScaleX),
            (int)Math.Ceiling(card.ActualHeight * dpi.DpiScaleY));
        if (!bounds.IntersectsWith(current)) return;
        int right = bounds.Right + 6;
        if (right + current.Width <= area.Right) Place(right, current.Top);
        else if (bounds.Bottom + current.Height + 6 <= area.Bottom) Place(current.Left, bounds.Bottom + 6);
        else if (bounds.Top - current.Height - 6 >= area.Top) Place(current.Left, bounds.Top - current.Height - 6);
        else badge.Hide();
    }

    Point Fit(Forms.Screen screen, CardPosition position)
    {
        var area = screen.WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(card);
        int width = (int)Math.Ceiling(card.Width * dpi.DpiScaleX);
        int minVisibleHeight = Math.Min(area.Height, (int)Math.Ceiling(310 * dpi.DpiScaleY));
        int availableHeight = area.Height - Math.Clamp(position.Y, 0, area.Height - minVisibleHeight);
        card.LimitHeight(availableHeight / dpi.DpiScaleY);
        card.UpdateLayout();
        var point = position.Resolve(area, width, (int)Math.Ceiling(card.ActualHeight * dpi.DpiScaleY));
        Place(point.X, point.Y);
        return point;
    }

    void FitAtCurrentPosition()
    {
        var screen = Forms.Screen.FromHandle(handle);
        var point = card.PointToScreen(new(0, 0));
        Fit(screen, new(screen.DeviceName, (int)point.X - screen.WorkingArea.Left, (int)point.Y - screen.WorkingArea.Top));
    }

    void PositionCard()
    {
        var cursor = Forms.Cursor.Position;
        var saved = options.Position;
        var screen = Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == saved?.Display) ?? Forms.Screen.FromPoint(cursor);
        var area = screen.WorkingArea;
        if (Forms.Screen.FromHandle(handle).DeviceName != screen.DeviceName)
            Place(area.Left + 8, area.Top + 8);
        if (saved != null && !card.IsVisible)
        {
            var start = saved.Resolve(area, (int)card.Width, 120);
            Place(start.X, start.Y);
        }
        if (!card.IsVisible) card.Show();
        if (saved != null) { Fit(screen, saved); return; }
        var dpi = VisualTreeHelper.GetDpi(card);
        card.LimitHeight(area.Height / dpi.DpiScaleY);
        card.UpdateLayout();
        int x = !card.ShowingRewards && cursor.X > area.Left + area.Width / 2 ? 24 : area.Width - (int)(card.Width * dpi.DpiScaleX) - 24;
        int y = Math.Max(0, (area.Height - (int)(card.ActualHeight * dpi.DpiScaleY)) / 2 - 40);
        Fit(screen, new(screen.DeviceName, x, y));
    }
}
