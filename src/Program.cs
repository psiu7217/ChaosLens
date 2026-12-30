using System.Windows;

namespace ChaosLens;

class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        if (args.Length is 3 or 4 && args[0] == "--rune-preview")
        {
            var quote = Task.Run(async () =>
            {
                RuneChoice[]? previous = null;
                if (args.Length == 4)
                {
                    using var first = new System.Drawing.Bitmap(args[1]);
                    previous = await Runeshapes.ReadPage(first, CancellationToken.None);
                }
                using var frame = new System.Drawing.Bitmap(args[^2]);
                return await Runeshapes.Scan(frame, false, CancellationToken.None, previous);
            }).GetAwaiter().GetResult();
            var preview = new Card();
            preview.Paint(quote, "Shift+F3");
            preview.RenderFile(args[^1]);
            return 0;
        }
        if (args.Length == 3 && args[0] is "--preview" or "--live-preview")
        {
            var item = Item.Parse(File.ReadAllText(args[1]));
            var quote = Task.Run(() => Valuation.Check(item, args[0] == "--preview")).GetAwaiter().GetResult();
            var card = new Card();
            card.Paint(quote);
            card.RenderFile(args[2]);
            return 0;
        }
        using var mutex = new Mutex(true, @"Local\ChaosLens.PoE2", out bool owner);
        if (!owner) { MessageBox.Show("ChaosLens уже работает. Настройки доступны в трее.", "ChaosLens"); return 0; }
        if (args.Contains("--probe"))
        {
            var test = new WindowInteropHelperProbe();
            return test.Free() ? 0 : 1;
        }
        using var desktop = new Desktop();
        return app.Run();
    }

    class WindowInteropHelperProbe
    {
        public bool Free()
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(new Card()).EnsureHandle();
            bool ok = Windows.RegisterHotKey(hwnd, 14, 0x4000, 0x72);
            bool shift = Windows.RegisterHotKey(hwnd, 15, 0x4004, 0x72);
            if (ok) Windows.UnregisterHotKey(hwnd, 14);
            if (shift) Windows.UnregisterHotKey(hwnd, 15);
            return ok && shift;
        }
    }
}
