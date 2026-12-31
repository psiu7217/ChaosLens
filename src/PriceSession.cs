using System.Security.Cryptography;

namespace ChaosLens;

// One session per overlay. The dispatcher owns the active request and completed cards.
// The disk cache serves a different purpose: a conservative fallback if Trade fails.
internal sealed class PriceSession(Func<long>? clock = null)
{
    const long LifetimeMs = 60_000;
    const int Capacity = 64;
    // Refilling a flask or charm changes its text, not its market filters.
    static readonly Regex ChargeCount = new(@"^(?:Содержит зарядов: *\d+|Currently (?:has|holds) \d+ Charges)\.? *$",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);
    readonly Func<long> now = clock ?? (() => Environment.TickCount64);
    readonly Dictionary<string, (long Checked, Quote Card)> recent = new();
    CancellationTokenSource? active;
    string? activeKey;
    Task<Quote>? pending;

    public void Cancel()
    {
        active?.Cancel();
        active = null;
        pending = null;
        activeKey = null;
    }

    // Keep a fingerprint and the parsed item, never the clipboard text.
    public Task<Quote> Start(string? description, Func<CancellationToken, Task<Quote>> lookup, bool offline = false)
    {
        string? key = description == null ? null : Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(ChargeCount.Replace(description.Replace("\r", "").Trim(), ""))));
        // Keep the key for a later explicit refresh if the user goes back online.
        return Begin(key, lookup, bypassRecent: offline);
    }

    public Task<Quote> Refresh(Quote card, Func<Item, CancellationToken, Task<Quote>> lookup)
    {
        if (!card.CanRefresh || card.RefreshItem is not { } item) throw new InvalidOperationException();
        return Begin(card.SessionKey, async token =>
        {
            var result = await lookup(item, token);
            return result.Live || result.HasSearchEvidence || card.Value == null && !card.HasListings
                ? result : card.RefreshFailed(result.Notice, result.Problem);
        }, bypassRecent: true);
    }

    Task<Quote> Begin(string? key, Func<CancellationToken, Task<Quote>> lookup, bool bypassRecent)
    {
        if (key != null && key == activeKey && pending is { IsCompleted: false }) return pending;

        Cancel();
        if (key != null)
        {
            long tick = now();
            foreach (var old in recent.Where(p => tick - p.Value.Checked >= LifetimeMs).Select(p => p.Key).ToArray())
                recent.Remove(old);
            // A short cooldown can end before the minute cache expires. The
            // next explicit F3 must then work just like the retry button.
            if (!bypassRecent && recent.TryGetValue(key, out var saved) &&
                (saved.Card.Problem?.RetryAt is not { } end || end > DateTimeOffset.UtcNow))
                return Task.FromResult(saved.Card.AsRecent());
        }
        activeKey = key;
        active = new CancellationTokenSource();
        return pending = Run(key, lookup, active);
    }

    async Task<Quote> Run(string? key, Func<CancellationToken, Task<Quote>> lookup, CancellationTokenSource source)
    {
        try
        {
            var quote = await Task.Run(() => lookup(source.Token), source.Token);
            source.Token.ThrowIfCancellationRequested();
            quote.SessionKey = key;
            // A failed manual refresh keeps the original price and its TTL.
            // Reopening that card must not lose the active countdown.
            if (key != null && quote.Reused && quote.Problem != null && recent.TryGetValue(key, out var original))
                recent[key] = (original.Checked, quote);
            // A completed search with too few listings is still useful. A timeout,
            // site refusal or a local rate limit should not delay a later retry.
            if (key != null && !quote.Reused && (quote.Live || quote.HasSearchEvidence))
            {
                if (recent.Count >= Capacity && !recent.ContainsKey(key)) recent.Remove(recent.MinBy(p => p.Value.Checked).Key);
                recent[key] = (now(), quote);
            }
            return quote;
        }
        finally
        {
            if (active == source)
            {
                active = null;
                activeKey = null;
                pending = null;
            }
            source.Dispose();
        }
    }
}
