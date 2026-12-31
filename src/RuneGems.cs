using System.Net.Http;

namespace ChaosLens;

// These rewards are already cut. A currency quote for an uncut gem is unrelated.
internal sealed class RuneGems(TradeClient client, TradeCache cache)
{
    internal static readonly RuneGems Default = new(LiveMarket.Default, new(Path.Combine(Home, Slug, "reward-gems.json")));
    readonly Dictionary<string, DateTimeOffset> misses = new();
    long nextLookup;
    const int Batch = 6;
    internal static Item Target(RuneChoice c) => new()
    {
        Kind = "gem", Name = c.Skill, BaseEn = c.Skill,
        Category = c.Support ? "Support Skill Gem" : "Active Skill Gem", Level = c.Level
    };

    internal static JsonObject Query(Item gem)
    {
        var misc = new JsonObject { ["corrupted"] = new JsonObject { ["option"] = "false" } };
        // Zero means the recipe did not specify a level. It is not a level on Trade.
        if (gem.Level > 0) misc["gem_level"] = new JsonObject { ["min"] = gem.Level, ["max"] = gem.Level };
        return Query(gem.BaseEn, misc);
    }

    static JsonObject Query(string type, JsonObject misc) => new()
    {
        ["status"] = new JsonObject { ["option"] = "securable" },
        ["type"] = type,
        ["filters"] = new JsonObject
        {
            ["type_filters"] = new JsonObject { ["filters"] = new JsonObject
                { ["quality"] = new JsonObject { ["max"] = 0 } } },
            ["trade_filters"] = new JsonObject { ["filters"] = new JsonObject
                { ["collapse"] = new JsonObject { ["option"] = "true" } } },
            ["misc_filters"] = new JsonObject { ["filters"] = misc }
        }
    };

    internal static bool Matches(Item gem, JsonObject data)
    {
        if (!string.Equals(data["baseType"]?.ToString(), gem.BaseEn, StringComparison.OrdinalIgnoreCase) ||
            data["sockets"] is JsonArray { Count: > 2 } ||
            data["properties"] is not JsonArray props) return false;
        bool found = false;
        foreach (var prop in props.OfType<JsonObject>())
        {
            string? name = prop["name"]?.ToString();
            if (name is not ("Level" or "Quality")) continue;
            if (prop["values"] is not JsonArray { Count: > 0 } values ||
                values[0] is not JsonArray { Count: > 0 } pair) return false;
            var digits = Regex.Match(pair[0]?.ToString() ?? "", @"^\s*\+?(\d+)\b");
            if (!int.TryParse(digits.Groups[1].Value, out int value)) return false;
            if (name == "Quality") { if (value != 0) return false; }
            else if (value is < 1 or > 20 || gem.Level > 0 && value != gem.Level) return false;
            else found = true;
        }
        // Support gems have a category and can legitimately lack a Level property.
        return found || gem.Category == "Support Skill Gem" && gem.Level == 0;
    }

    internal async Task<(string Message, TradeProblem? Problem)> Fill(RewardRow[] rows, ExchangeBook? book, bool offline,
        Action<string> progress, CancellationToken cancel, Func<Task<Feed?>> rates)
    {
        var pending = new List<RuneChoice>();
        void SetPrice(string tag, double unit, int sellers, DateTimeOffset time, bool saved)
        {
            for (int i = 0; i < rows.Length; i++)
            {
                var r = rows[i];
                if (r.Choice.Tag != tag) continue;
                rows[i] = r with
                {
                    Unit = unit, Volume = sellers, Indirect = true, GemCached = saved,
                    Display = RewardPrices.Format(unit * r.Choice.Count, book),
                    Note = (saved ? "Кэш Trade 2" : "Trade 2") + $"  ·  {time.ToLocalTime():HH:mm}  ·  продавцов {sellers}\n" +
                        (r.Choice.Level == 0 && !r.Choice.Support ? "Уровень не указан. Сравнение по названию без фильтра уровня.\n" : "") +
                        "Выкуп без качества и осквернения. Продажа не подтверждена."
                };
            }
        }
        foreach (var c in rows.Select(r => r.Choice).Where(c => c.Skill != "" && !c.Uncertain && c.Count > 0)
                     .OrderBy(c => c.Band.IsEmpty).DistinctBy(c => c.Tag))
        {
            var now = DateTimeOffset.UtcNow;
            if (cache.Gem(Target(c), now) is { } saved)
                SetPrice(c.Tag, saved.Value, saved.Sellers, saved.Stamp, true);
            else lock (misses)
                if (misses.GetValueOrDefault(c.Tag) <= now) pending.Add(c);
        }
        if (pending.Count == 0) return ("", null);
        if (offline) return ("Для свежих цен камней нужен Trade 2.", null);
        int limit = Math.Min(Batch, pending.Count);
        Feed? feed = null;
        for (int i = 0; i < limit; i++)
        {
            progress($"Проверяю камни на Trade 2  ·  {i + 1} из {limit}");
            if (i == 0) feed = await rates().WaitAsync(cancel);
            // A scroll can supersede an unfinished scan. Keep the pacing across keypresses.
            long wait = Interlocked.Read(ref nextLookup) - Environment.TickCount64;
            if (wait > 0) await Task.Delay(TimeSpan.FromMilliseconds(wait), cancel);
            cancel.ThrowIfCancellationRequested();
            var gem = Target(pending[i]);
            try
            {
                Interlocked.Exchange(ref nextLookup, Environment.TickCount64 + 4000);
                var (page, offers) = await client.Lookup(gem, [], Query(gem), cancel);
                cancel.ThrowIfCancellationRequested();
                var now = DateTimeOffset.UtcNow;
                Quote? quote;
                try { quote = LiveMarket.Estimate(gem, [], offers, page.Total, feed, now, book); }
                catch (TradeUnavailable) { quote = null; }
                if (quote?.Value is > 0)
                {
                    cache.Store(gem, quote, now);
                    SetPrice(pending[i].Tag, quote.Value.Value, quote.Prices.Length, now, false);
                }
                else lock (misses) misses[pending[i].Tag] = now.AddMinutes(1);
            }
            catch (TradeUnavailable e) { return e.Problem == null ? (e.Message, null) : ("", e.Problem); }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            { return ("", new(TradeProblem.Timeout)); }
            catch (HttpRequestException) when (!cancel.IsCancellationRequested)
            { return ("", new(TradeProblem.Connection)); }
            catch (Exception e) when (!cancel.IsCancellationRequested &&
                e is JsonException or InvalidOperationException)
            { return ("Ошибка данных Trade 2.", null); }
        }
        return (pending.Count > limit ? "Повтори сканирование для остальных камней." : "", null);
    }
}
