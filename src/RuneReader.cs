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
            foreach (var width in band.Width < 400 ? new[] { 1060, 1280, 1550, 950, 1950, 1210 } : new[] { 1550, 1060, 1950, 1280 })
            {
                double scale = width / (double)band.Width;
                int w = (int)((band.Width * .991 - left) * scale) + 40, h = (int)(width * .066) + 32;
                var text = Enumerable.Repeat((byte)255, w * h).ToArray();
                int rightInk = 0;
                for (int y = 16; y < h - 16; y++)
                    for (int x = 20; x < w - 20; x++)
                    {
                        var fy = band.Top + band.Height / 2.0 + (y - h / 2.0) / scale;
                        var fx = left + (x - 20) / scale;
                        int py = Math.Clamp((int)fy, 0, bmp.Height - 1);
                        int px = (int)fx;
                        int i = (py * bmp.Width + px) * 4;
                        int bright = (data[i + 2] + data[i + 1]) / 2;
                        if (width != 1550 && py < bmp.Height - 1 && px < bmp.Width - 1)
                        {
                            double dx = fx - px, dy = fy - py;
                            int next = i + bmp.Width * 4;
                            bright = (int)((data[i + 1] * (1 - dx) + data[i + 5] * dx) * (1 - dy) + (data[next + 1] * (1 - dx) + data[next + 5] * dx) * dy);
                        }
                        int floor = width switch { 1550 => 52, 1280 => 38, 950 => 98, 1210 => 62, _ => 80 };
                        text[y * w + x] = (byte)Math.Clamp((bright - floor) * 3, 0, 255);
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
                if (parsed == null) continue;
                int score = (parsed.Tag != "" ? 2 : 0) + (parsed.Count > 0 ? 1 : 0) + (parsed.Uncertain ? 0 : 1);
                if (score > bestScore) { bestScore = score; best = label; }
                if (score == 4)
                {
                    lock (Known)
                    {
                        if (Known.Count >= 128) Known.Remove(Known.Keys.First());
                        Known[fingerprint] = best;
                    }
                    break;
                }
            }
            if (hasText) result.Add((best, band));
        }
        return result;
    }
}
