namespace ChaosLens;

// Align a contiguous viewport, including when returning to an earlier page.
// Never collapse duplicates inside a page or resolve a tie by guessing.
internal static class RunePages
{
    internal static RuneChoice[] Merge(RuneChoice[] previous, RuneChoice[] page)
    {
        if (previous.Length < 2 || page.Length < 2) return page;

        static bool Known(RuneChoice c) => !c.Uncertain && c.Tag != "" && c.Count > 0;
        static bool Same(RuneChoice a, RuneChoice b) => a.Tag == b.Tag && a.Count == b.Count;
        var matches = new List<(int Offset, int Score)>();
        for (int offset = 2 - page.Length; offset < previous.Length - 1; offset++)
        {
            int score = 0, consecutive = 0;
            bool pair = false, conflict = false;
            for (int j = 0; j < page.Length; j++)
            {
                int i = j + offset;
                if (i < 0 || i >= previous.Length) continue;
                var a = previous[i];
                var b = page[j];
                if (!Known(a) || !Known(b)) { consecutive = 0; continue; }
                if (!Same(a, b)) { conflict = true; break; }
                score++;
                if (++consecutive >= 2 && !Same(page[j - 1], b)) pair = true;
            }
            if (!conflict && pair) matches.Add((offset, score));
        }
        if (matches.Count == 0) return page;
        var best = matches.MaxBy(m => m.Score);
        if (matches.Count(m => m.Score == best.Score) != 1) return page;
        int start = Math.Min(0, best.Offset), end = Math.Max(previous.Length, best.Offset + page.Length);
        var combined = new RuneChoice[end - start];
        for (int i = start; i < end; i++)
        {
            int j = i - best.Offset;
            combined[i - start] = j >= 0 && j < page.Length ? page[j] : previous[i] with { Band = default };
        }
        return combined;
    }
}
