using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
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
    public static Bitmap Capture(IntPtr hwnd)
    {
        var area = Area(hwnd);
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
        return r >= 166 && g >= 150 && b >= 99 && r >= g - 3 && r - b >= 12 && r - b <= 94;
    }
    public static List<Rectangle> Bands(byte[] pixels, int w, int h)
    {
        var bands = new List<Rectangle>();
        int start = -1, right = 0;
        for (int y = 0; y <= h; y++)
        {
            int length = 0, last = 0;
            if (y < h)
                for (int x = 0; x < w; x += 2)
                {
                    if (Parchment(pixels, (y * w + x) * 4)) { length += 2; last = x; }
                    if (x > h * .25 && x - last > h * .06) break;
                }
            if (length > h * .225 && last > h * .31 && length > last * .53)
            {
                if (start < 0) start = y;
                right = Math.Max(right, last);
            }
            else if (start >= 0)
            {
                int height = y - start;
                if (height >= right * .026 && height <= right * .096 && start > h * .075)
                    bands.Add(new Rectangle(0, start, right + 1, height));
                start = -1; right = 0;
            }
        }
        return bands;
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
    public static async Task<List<string>> Read(Bitmap bmp, CancellationToken cancel)
    {
        var data = Pixels(bmp);
        var regions = Bands(data, bmp.Width, bmp.Height);
        var engine = OcrEngine.TryCreateFromLanguage(new Language("ru-RU")) ?? OcrEngine.TryCreateFromLanguage(new Language("en-US"));
        if (engine == null) throw new InvalidDataException("В Windows не установлен язык распознавания текста.");
        var result = new List<string>();
        foreach (var band in regions.Take(24))
        {
            cancel.ThrowIfCancellationRequested();
            // Multiple contrast passes are local transforms of this one frame.
            string best = "";
            int bestScore = 0;
            foreach (var width in new[] { 1550, 1060, 1950, 1280 })
            {
                double scale = width / (double)band.Width;
                int w = (int)(width * .91) + 40, h = (int)(width * .075) + 32;
                var text = Enumerable.Repeat((byte)255, w * h).ToArray();
                int rightInk = 0, leftInk = 0;
                for (int y = 16; y < h - 16; y++)
                    for (int x = 20; x < w - 20; x++)
                    {
                        var fy = band.Top + (y - 16 - width * .004) / scale;
                        var fx = (x - 20 + width * .0774) / scale;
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
                        text[y * w + x] = (byte)Math.Clamp((bright - (width == 1550 ? 52 : width == 1280 ? 38 : 80)) * 3, 0, 255);
                        if (bright < 85 && x > w * .76) rightInk++;
                        if (bright < 85 && x < w * .21) leftInk++;
                    }
                if (rightInk < w * h * .001 || leftInk > w * h * .012) break;
                cancel.ThrowIfCancellationRequested();
                var label = await Recognize(engine, text, w, h);
                var parsed = Runeshapes.Parse(label);
                if (parsed == null) continue;
                int score = (parsed.Tag != "" ? 2 : 0) + (parsed.Count > 0 ? 1 : 0) + (parsed.Uncertain ? 0 : 1);
                if (score > bestScore) { bestScore = score; best = label; }
                if (score == 4) break;
            }
            if (bestScore > 0) result.Add(best);
        }
        return result;
    }
}
