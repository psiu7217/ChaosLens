namespace ChaosLens;

public partial class Card
{
    int remaining;
    bool retryAllowed;
    string retryKey = "";

    void ShowTradeAlert(string key, bool offline)
    {
        remaining = 0;
        retryKey = key;
        retryAllowed = current.CanRefresh && !offline;
        RetryTrade.IsEnabled = false;
        RetryTrade.Content = "Повторить";
        Visible(TradeAlert, current.Problem != null);
        if (current.Problem == null) return;
        remaining = -1;
        UpdateTradeTimer(DateTimeOffset.UtcNow);
    }

    // Desktop's existing UI tick drives just the visible card. No network
    // calls, new timers, or repaint of the price chart on each second.
    internal bool UpdateTradeTimer(DateTimeOffset now)
    {
        if (remaining == 0 || current.Problem is not { } problem) return false;
        int seconds = problem.SecondsLeft(now);
        if (seconds == remaining) return false;
        bool initial = remaining < 0;
        remaining = seconds;
        if (seconds > 0)
        {
            string minutes = $"{seconds / 60 % 60:00}:{seconds % 60:00}";
            WaitTime.Text = seconds >= 3600 ? $"{seconds / 3600:00}:{minutes}" : minutes;
            if (!initial) return false;
            WaitBox.ToolTip = "Следующий запрос после " + problem.RetryAt!.Value.ToLocalTime().ToString("HH:mm:ss") +
                "\nЗакрепи окно булавкой, чтобы видеть отсчёт.";
        }
        bool done = seconds == 0 && problem.RetryAt != null;
        bool retry = seconds == 0 && retryAllowed;
        Visible(WaitBox, seconds > 0);
        Visible(RetryTrade, retry);
        RetryTrade.IsEnabled = retry;
        TradeError.Text = done ? "Пауза Trade закончилась" : problem.Title;
        TradeError.Foreground = Ink(done ? "#9EE4C2" : "#FFB187");
        TradeAlert.BorderBrush = Ink(done ? "#65AD95" : "#CE7644");
        TradeAlert.Background = Ink(done ? "#142821" : "#2B1B16");
        TradeHint.Text = done ? $"Можно снова нажать {retryKey}." :
            current.RunePanel ? "Не все камни удалось оценить." :
            current.Live && !current.Reused ? "Показаны лоты первого поиска." :
            current.Estimate?.Source == PriceSource.Model ? "Показана оценка по снимку рынка." :
            current.Value != null ? "Показана сохранённая цена." :
            current.HasListings ? "Показаны прошлые объявления." : "В кэше нет цены этого предмета.";
        return done && !initial;
    }
}
