using System.Security.Cryptography;

namespace ChaosLens;

// One session per overlay. The dispatcher owns the active request and completed cards.
// The disk cache serves a different purpose: a conservative fallback if Trade fails.
internal sealed class PriceSession(Func<long>? clock = null)
{
    const long LifetimeMs = 60_000;
    const int Capacity = 64;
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

    // Re-read the tooltip on every key press. Only keep its fingerprint, including
    // rolls and unrecognised lines. A null input (OCR or offline) bypasses reuse.
    public Task<Quote> Start(string? description, Func<CancellationToken, Task<Quote>> lookup)
    {
        string? key = description == null ? null : Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(description.Replace("\r", "").Trim())));
        if (key != null && key == activeKey && pending is { IsCompleted: false }) return pending;

        Cancel();
        if (key != null)
        {
            long tick = now();
            foreach (var old in recent.Where(p => tick - p.Value.Checked >= LifetimeMs).Select(p => p.Key).ToArray())
                recent.Remove(old);
            if (recent.TryGetValue(key, out var saved)) return Task.FromResult(saved.Card.AsRecent());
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
            // A completed search with too few listings is still useful. A timeout,
            // site refusal or a local rate limit should not delay a later retry.
            if (key != null && (quote.Live || quote.HasSearchEvidence))
            {
                if (recent.Count >= Capacity) recent.Remove(recent.MinBy(p => p.Value.Checked).Key);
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
