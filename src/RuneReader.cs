using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Windows.Graphics.Imaging;
using Windows.Globalization;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace ChaosLens;

// One manually requested frame of the game's recipe panel. No file, network or clipboard access.
public static class RuneReader
{
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd, out Bounds rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref Point point);
    [StructLayout(LayoutKind.Sequential)] struct Bounds { public int Left, Top, Right, Bottom; }
    public static Rectangle Area(IntPtr hwnd)
    {
        Point p = default;
        if (!GetClientRect(hwnd, out var rect) || !ClientToScreen(hwnd, ref p) || rect.Bottom < 400)
            throw new InvalidDataException("Не удалось определить положение окна PoE 2.");
        return new Rectangle(p.X, p.Y, Math.Min(rect.Right / 2, (int)(rect.Bottom * .82)), rect.Bottom);
    }
    public static Bitmap Capture(IntPtr hwnd, out Rectangle area)
    {
        area = Area(hwnd);
        var bmp = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb);
        try
        {
            using var g = Graphics.FromImage(bmp);
            if (Windows.GetForegroundWindow() != hwnd || !Windows.IsGame(hwnd)) throw new OperationCanceledException();
            g.CopyFromScreen(area.Location, Point.Empty, area.Size);
            return bmp;
        }
        catch { bmp.Dispose(); throw; }
    }

    static byte[] Pixels(Bitmap bmp)
    {
        var bits = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var data = new byte[bmp.Width * bmp.Height * 4];
            for (int y = 0; y < bmp.Height; y++) Marshal.Copy(bits.Scan0 + y * bits.Stride, data, y * bmp.Width * 4, bmp.Width * 4);
            return data;
        }
        finally { bmp.UnlockBits(bits); }
    }
    static bool Parchment(byte[] data, int pos)
    {
        int b = data[pos], g = data[pos + 1], r = data[pos + 2];
        return r >= 143 && g >= 126 && b >= 84 && r >= g - 3 && r - b >= 12 && r - b <= 94;
    }
    public static List<Rectangle> Bands(byte[] pixels, int w, int h)
    {
        var bands = new List<Rectangle>();
        // The aligned right edges of the parchment strips are much more stable
        // than the last light pixel (which may belong to the map or a tooltip).
        if (w < 100 || h < 100) return bands;
        int right = 0, peak = 0;
        bool Paper(int x, int y) => Parchment(pixels, (y * w + x) * 4);
        for (int x = Math.Max(20, h / 4); x < Math.Min(w - 6, h * .81); x++)
        {
            int votes = 0;
            for (int y = h / 14; y < h; y++)
                if (Paper(x, y) && !Paper(x + 1, y) && !Paper(x + 4, y) &&
                    Paper(x - 4, y) && Paper(x - 11, y) && Paper(x - x / 5, y)) votes++;
            if (votes > peak) { peak = votes; right = x + 1; }
        }
        if (peak < h * .014) return bands;
        // Parchment darkens towards the bottom. A brighter pass also
        // separates adjacent strips in the two-line version of the panel.
        foreach (bool bright in new[] { false, true })
        {
            int start = -1, last = -1;
            for (int y = h / 14; y <= h; y++)
            {
                int light = 0;
                if (y < h)
                    for (int x = right / 12; x < right; x += 2)
                        if (Paper(x, y) && (!bright || pixels[(y * w + x) * 4 + 1] >= 153)) light += 2;
                if (light > right * .43)
                {
                    if (start < 0) start = y;
                    last = y;
                }
                else if (start >= 0 && (y == h || y - last > right * .011))
                {
                    int height = last + 1 - start;
                    if (height >= right * .032 && height <= right * .096 &&
                        !bands.Any(b => b.Top < last && b.Bottom > start))
                        bands.Add(new Rectangle(0, start, right, height));
                    start = -1;
                }
            }
        }
        // On tall cards the icon strip and label can form one continuous
        // parchment region. Locate dark text near the aligned right edge too.
        int firstInk = -1, lastInk = -1;
        int half = Math.Max(6, (int)Math.Round(right * .031));
        for (int y = h / 14; y <= h; y++)
        {
            int ink = 0, light = 0;
            if (y < h)
                for (int x = right * 76 / 100; x < right * 99 / 100; x++)
                {
                    if (Paper(x, y)) light++;
                    if (pixels[(y * w + x) * 4 + 1] < (right < 400 ? 110 : 86)) ink++;
                }
            if (ink >= Math.Max(2, right * .008) && light > right * .08)
            {
                if (firstInk < 0) firstInk = y;
                lastInk = y;
            }
            else if (firstInk >= 0 && (y == h || y - lastInk > Math.Max(1, right * .003)))
            {
                int centre = (firstInk + lastInk) / 2;
                if (lastInk - firstInk >= right * .009 && lastInk - firstInk < right * .05 &&
                    centre >= half && centre + half < h &&
                    !bands.Any(b => Math.Abs(b.Top + b.Height / 2 - centre) < right * .047))
                    bands.Add(new(0, centre - half, right, 2 * half));
                firstInk = -1;
            }
        }
        return bands.OrderBy(b => b.Top).ToList();
    }

    // Some combinations use a row of icons followed by a separate label,
    // others put icons and text side by side. Find the blank gutter to the
    // left of the right-aligned name before checking for a clipped prefix.
    static int TextLeft(byte[] pixels, int stride, Rectangle band)
    {
        int w = band.Width, empty = 0, rightInk = -1;
        for (int x = (int)(w * .993); x >= w * .07; x--)
        {
            int ink = 0;
            for (int y = band.Top + band.Height / 6; y < band.Bottom - band.Height / 6; y++)
            {
                int pos = (y * stride + x) * 4;
                if (pixels[pos + 1] + pixels[pos + 2] < 194) ink++;
            }
            if (ink >= Math.Max(1, band.Height / 24))
            {
                if (rightInk < 0) rightInk = x;
                empty = 0;
            }
            else if (rightInk >= 0 && ++empty > w * .037)
                return rightInk < w * .89 || rightInk - x < w * .10 ? -1 : x + empty / 2;
        }
        return rightInk >= w * .89 ? (int)(w * .0774) : -1;
    }

    static async Task<string> Recognize(OcrEngine engine, byte[] pixels, int w, int h)
    {
        using var buffer = new DataWriter();
        buffer.WriteBytes(pixels);
        using var bmp = SoftwareBitmap.CreateCopyFromBuffer(buffer.DetachBuffer(), BitmapPixelFormat.Gray8, w, h);
        var result = await engine.RecognizeAsync(bmp);
        var words = result.Lines.SelectMany(x => x.Words).ToArray();
        if (words.Length == 0) return "";
        var label = string.Join(" ", result.Lines.Select(x => x.Text));
        int first = (int)words.Min(x => x.BoundingRect.Left);
        // A missing "Greater" or "Perfect" can leave a perfectly valid but
        // much cheaper item name. Check for ignored ink before the first word.
        int ink = 0;
        for (int y = h / 3; y < 2 * h / 3; y++)
            for (int x = 24; x < first - w * .02; x++)
                if (pixels[y * w + x] < 95) ink++;
        return ink > w * h * .0015 ? "? " + label : label;
    }
    // Only keep successful dictionary matches. The key covers the entire
    // processed name, tier and count. Coordinates always come from this frame.
    static readonly Dictionary<string, string> Known = new();
    readonly record struct Pass(int Width, int Black, int Gain = 3, double Sharpen = 0, bool Nearest = false, double Aspect = 1);
    static readonly Pass[] Normal = [new(1550, 52, Nearest: true), new(1060, 80), new(1950, 80), new(1280, 38)];
    static readonly Pass[] Small = [new(1060, 80), new(1280, 38), new(1550, 52, Nearest: true), new(950, 98),
        new(1950, 80), new(1210, 62), new(1320, 10, 2, .42), new(1250, 10, 2, .2), new(1230, 0, 2, .35), new(1500, 0, 2),
        // A wider rendering separates narrow, merged glyphs in the game's small font.
        new(1350, 55, 2, .4, Aspect: 1.22), new(1350, 55, 2, .4, Aspect: 1.66)];

    // Sharpen the green channel before interpolation on narrow, antialiased labels.
    static int Green(byte[] data, int k, int stride, double strength)
    {
        int c = data[k];
        if (strength == 0 || k < stride || k >= data.Length - stride) return c;
        int detail = 4 * c - data[k - 4] - data[k + 4] - data[k - stride] - data[k + stride];
        return (int)Math.Clamp(c + strength * detail, 0, 255);
    }
    public static async Task<List<(string Text, Rectangle Band)>> Read(Bitmap bmp, CancellationToken cancel)
    {
        var data = Pixels(bmp);
        var regions = Bands(data, bmp.Width, bmp.Height);
        var engine = OcrEngine.TryCreateFromLanguage(new Language("ru-RU")) ?? OcrEngine.TryCreateFromLanguage(new Language("en-US"));
        if (engine == null) throw new InvalidDataException("В Windows не установлен язык распознавания текста.");
        var result = new List<(string, Rectangle)>();
        foreach (var band in regions.Take(24))
        {
            cancel.ThrowIfCancellationRequested();
            int left = TextLeft(data, bmp.Width, band);
            if (left < 0) continue;
            // Multiple contrast passes are local transforms of this one frame.
            string best = "";
            int bestScore = 0;
            string? fingerprint = null;
            bool hasText = false;
            List<RuneChoice> readings = new();
            foreach (var pass in band.Width < 400 ? Small : Normal)
            {
                int width = pass.Width;
                double scale = width / (double)band.Width;
                int w = (int)((band.Width * .991 - left) * scale * pass.Aspect) + 40, h = (int)(width * .066) + 32;
                var text = Enumerable.Repeat((byte)255, w * h).ToArray();
                int rightInk = 0;
                for (int y = 16; y < h - 16; y++)
                    for (int x = 20; x < w - 20; x++)
                    {
                        var fy = band.Top + band.Height / 2.0 + (y - h / 2.0) / scale;
                        var fx = left + (x - 20) / (scale * pass.Aspect);
                        int py = Math.Clamp((int)fy, 0, bmp.Height - 1);
                        int px = (int)fx;
                        int i = (py * bmp.Width + px) * 4;
                        int bright = (data[i + 2] + data[i + 1]) / 2;
                        if (!pass.Nearest && py < bmp.Height - 1 && px < bmp.Width - 1)
                        {
                            double dx = fx - px, dy = fy - py;
                            int next = i + bmp.Width * 4;
                            int stride = bmp.Width * 4;
                            double top = Green(data, i + 1, stride, pass.Sharpen) * (1 - dx) + Green(data, i + 5, stride, pass.Sharpen) * dx;
                            double bottom = Green(data, next + 1, stride, pass.Sharpen) * (1 - dx) + Green(data, next + 5, stride, pass.Sharpen) * dx;
                            bright = (int)(top * (1 - dy) + bottom * dy);
                        }
                        text[y * w + x] = (byte)Math.Clamp((bright - pass.Black) * pass.Gain, 0, 255);
                        if (bright < 85 && x > w * .76) rightInk++;
                    }
                if (rightInk < w * h * .001) break;
                hasText = true;
                cancel.ThrowIfCancellationRequested();
                if (fingerprint == null)
                {
                    fingerprint = Convert.ToHexString(SHA256.HashData(text));
                    lock (Known)
                        if (Known.TryGetValue(fingerprint, out var saved)) { best = saved; break; }
                }
                var label = await Recognize(engine, text, w, h);
                var parsed = Runeshapes.Parse(label);
                if (parsed == null)
                {
                    // A new reward can be legible even when our catalogue has no entry.
                    if (best.Length == 0 && label.Length is >= 4 and <= 100 && label.Count(char.IsLetter) >= 4)
                        best = label;
                    continue;
                }
                readings.Add(parsed);
                int score = parsed.Recognized ? 4 :
                    (parsed.Tag != "" ? 2 : 0) + (parsed.Count > 0 ? 1 : 0) + (parsed.Uncertain ? 0 : 1);
                if (score > bestScore) { bestScore = score; best = label; }
                if (score == 4) break;
            }
            if (bestScore < 4 && Runeshapes.Consensus(readings) is { } consensus)
            {
                best = consensus;
                bestScore = 4;
            }
            if (bestScore == 4 && fingerprint != null)
                lock (Known)
                {
                    if (Known.Count >= 128) Known.Remove(Known.Keys.First());
                    Known[fingerprint] = best;
                }
            if (hasText) result.Add((best, band));
        }
        return result;
    }
}
