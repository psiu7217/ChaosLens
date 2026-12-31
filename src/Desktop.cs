using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace ChaosLens;

internal static class Windows
{
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder title, int length);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr pos, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetStyle(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern int SetStyle(IntPtr hwnd, int index, int style);
    [StructLayout(LayoutKind.Sequential)]
    struct Input { public uint type; public Keyboard data; }
    [StructLayout(LayoutKind.Explicit, Size = 32)]
    struct Keyboard
    {
        [FieldOffset(0)] public ushort code;
        [FieldOffset(4)] public uint flags;
        [FieldOffset(16)] public IntPtr info;
    }
    public static bool Copy()
    {
        static Input Key(ushort code, bool up = false) => new() { type = 1, data = new() { code = code, flags = up ? 2u : 0 } };
        Input[] keys = [Key(17), Key(67), Key(67, true), Key(17, true)];
        return SendInput(4, keys, Marshal.SizeOf<Input>()) == 4;
    }
    public static void NoActivate(IntPtr hwnd, bool clickThrough = false) =>
        SetStyle(hwnd, -20, GetStyle(hwnd, -20) | 0x08000000 | 0x80 | (clickThrough ? 0x20 : 0));
    public static bool IsGame(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        var title = new StringBuilder(128);
        GetWindowText(hwnd, title, 128);
        if (!title.ToString().Equals("Path of Exile 2", StringComparison.OrdinalIgnoreCase)) return false;
        GetWindowThreadProcessId(hwnd, out var pid);
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName.StartsWith("PathOfExile", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }
}

internal sealed partial class Desktop : IDisposable
{
    const int Id = 0x434C;
    const int RuneId = Id + 1;
    readonly Card card = new();
    readonly RuneBadge badge = new();
    readonly IntPtr handle;
    readonly Forms.NotifyIcon tray;
    readonly Forms.ContextMenuStrip menu = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(160) };
    readonly string config = Path.Combine(Home, "settings.json");
    readonly TradeCache cache = new(Path.Combine(Home, Slug, "trade-cache.json"));
    readonly JsonSerializerOptions json = new() { WriteIndented = true };
    internal sealed record Settings(int Key = 3, bool Offline = false, bool Auto = true, bool AutoRunes = true,
        bool CheckUpdates = true, CardPosition? Position = null);
    Settings options = new();
    IntPtr focus;
    bool game, registered, failed, checking, gameCard, runeRegistered;
    int capturing;
    long deadline, nextCheck;
    int request;
    readonly PriceSession prices = new();
    Quote? last;
    RuneChoice[] previousPage = [];
    long pageExpiry;
    IntPtr pageWindow;
    System.Drawing.Size pageSize;
    string KeyName => "F" + options.Key;
    public Desktop()
    {
        Directory.CreateDirectory(Home);
        if (File.Exists(config)) try { options = JsonSerializer.Deserialize<Settings>(File.ReadAllText(config)) ?? new(); } catch { }
        if (options.Key is < 1 or > 11) options = new();
        handle = new WindowInteropHelper(card).EnsureHandle();
        Windows.NoActivate(handle);
        HwndSource.FromHwnd(handle).AddHook(OnMessage);
        card.OnDismiss = Cancel;
        card.OnRefreshPrice = RefreshPrice;
        card.OnResetPages = () =>
        {
            Cancel();
            previousPage = [];
            last = null;
            card.Hide();
        };
        card.OnMove = Move;
        card.OnResize = FitAtCurrentPosition;
        card.OnCheckUpdates = () => CheckUpdates(true);
        card.OnUpdate = InstallUpdate;
        tray = new Forms.NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application,
            Text = "ChaosLens  ·  " + KeyName,
            ContextMenuStrip = menu,
            Visible = true
        };
        tray.DoubleClick += (_, _) => Recall();
        menu.Opening += (_, _) => BuildMenu();
        AppUpdates.CleanUp();
        timer.Tick += (_, _) => Tick();
        timer.Start();
        State("waiting");
        Tick();
        if (!failed) Notify($"{KeyName} — Ctrl+C для вещи. Shift+{KeyName} — разовое чтение списка наград слева." +
            (options.AutoRunes ? $" Если вещь не скопирована слева, {KeyName} также проверяет список." : ""));
        _ = Task.Run(() => Lexicon.Item("Ring"));
    }
    void State(string status)
    {
        try { Save(Path.Combine(Home, "status.txt"), $"{DateTimeOffset.Now:O}  {KeyName}  {status}" + (runeRegistered ? "  Shift+" + KeyName + " ready" : "")); } catch { }
    }
    void BuildMenu()
    {
        menu.Items.Clear();
        menu.Items.Add("ChaosLens  " + AppUpdates.Current + "   /   " + League).Enabled = false;
        menu.Items.Add(registered ? KeyName + "  ·  готово" : failed ? KeyName + "  ·  занята, выбери другую" : KeyName + "  ·  ожидаю PoE 2").Enabled = false;
        menu.Items.Add("Shift+" + KeyName + (game && !runeRegistered ? "  ·  занята" : "  ·  сравнить рунотворческие награды")).Enabled = false;
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Последняя оценка", null, (_, _) => Recall());
        menu.Items.Add("Пример карточки", null, (_, _) => { Cancel(); Show(Card.Example(), false); });
        menu.Items.Add("Оценить предмет из буфера", null, (_, _) => Read(false));
        menu.Items.Add("Сбросить положение окна", null, (_, _) =>
        {
            options = options with { Position = null }; Store();
            if (card.IsVisible) PositionCard();
        }).Enabled = options.Position != null;
        var shortcuts = new Forms.ToolStripMenuItem("Клавиша оценки");
        foreach (int n in new[] { 2, 3, 4, 5, 6, 7, 9, 10, 11 })
        {
            var option = new Forms.ToolStripMenuItem("F" + n) { Checked = options.Key == n };
            option.Click += (_, _) => { Release(); options = options with { Key = n }; failed = false; Store(); }; shortcuts.DropDownItems.Add(option);
        }
        menu.Items.Add(shortcuts);
        var autoRunes = new Forms.ToolStripMenuItem("Читать список слева, если " + KeyName + " не скопировала вещь") { Checked = options.AutoRunes };
        autoRunes.Click += (_, _) => { options = options with { AutoRunes = !options.AutoRunes }; Store(); };
        menu.Items.Add(autoRunes);
        var offline = new Forms.ToolStripMenuItem("Работать офлайн") { Checked = options.Offline };
        offline.Click += (_, _) =>
        {
            Cancel(); card.Hide(); options = options with { Offline = !options.Offline }; Store();
            if (options.Offline) updateTask?.Cancel();
            nextUpdateCheck = 0;
            UpdateBanner();
        };
        menu.Items.Add(offline);
        var auto = new Forms.ToolStripMenuItem("Проверять базу раз в сутки") { Checked = options.Auto };
        auto.Click += (_, _) => { options = options with { Auto = !options.Auto }; Store(); };
        menu.Items.Add(auto);
        menu.Items.Add(checking ? "База обновляется…" : "Обновить базу редких вещей", null, (_, _) => Refresh(true)).Enabled = !checking && !options.Offline;
        AddUpdateMenu();
        menu.Items.Add("Инструкция", null, (_, _) =>
        {
            string path = Path.Combine(AppContext.BaseDirectory, "README.md");
            if (File.Exists(path)) Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { path } });
            else Recall();
        });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => Application.Current.Shutdown());
    }
    void Store()
    {
        try { Save(config, JsonSerializer.Serialize(options, json)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Notify("Не удалось сохранить настройки."); }
        tray.Text = "ChaosLens  ·  " + KeyName;
    }
    void Recall()
    {
        Cancel();
        var saved = last is { Live: true, RefreshItem: not null } ? last.AsRecent() : last;
        Show(saved ?? new Quote { Name = "ChaosLens  ·  " + KeyName, Base = "Оценка предметов для PoE 2", Details = "Наведи мышь на предмет и нажми " + KeyName + ". Игра скопирует описание в буфер обмена.", Extra = "Shift+" + KeyName + " сравнивает награды в списке слева. Независимый проект, не связан с GGG." }, false);
    }
    void Notify(string msg) => tray.ShowBalloonTip(4500, "ChaosLens", msg, Forms.ToolTipIcon.Info);
    async void Refresh(bool manual)
    {
        if (checking || options.Offline) return;
        checking = true;
        try
        {
            string msg = await Task.Run(Feeds.Update);
            if (manual) Notify(msg);
            if (!msg.StartsWith("Обновление недоступно")) Save(Path.Combine(Home, "checked.txt"), DateTimeOffset.UtcNow.ToString("O"));
        }
        catch { if (manual) Notify("Не удалось обновить базу."); }
        finally { checking = false; }
    }
    void Release()
    {
        if (runeRegistered) { Windows.UnregisterHotKey(handle, RuneId); runeRegistered = false; }
        if (registered) { Windows.UnregisterHotKey(handle, Id); State("waiting"); }
        registered = false;
    }
    void Tick()
    {
        long now = Environment.TickCount64;
        IntPtr active = Windows.GetForegroundWindow();
        if (focus != active) { focus = active; game = Windows.IsGame(focus); failed = false; }
        if (!game) Release();
        else if (!registered && !failed)
        {
            registered = Windows.RegisterHotKey(handle, Id, 0x4000, (uint)(0x6F + options.Key));
            runeRegistered = Windows.RegisterHotKey(handle, RuneId, 0x4004, (uint)(0x6F + options.Key));
            State(registered ? "ready" : "conflict");
            if (!runeRegistered) Notify("Shift+" + KeyName + " занята. Выбери другую клавишу в меню ChaosLens.");
            if (!registered) { failed = true; Notify(KeyName + " занята. Выбери другую клавишу в меню ChaosLens."); }
        }
        if (badge.IsVisible && (!card.IsVisible || !game || !badge.Current(active, now))) badge.Hide();
        if (updateStatusUntil != 0 && now >= updateStatusUntil) UpdateBanner();
        if (card.IsVisible)
        {
            if (card.UpdateTradeTimer(DateTimeOffset.UtcNow))
                deadline = Math.Max(deadline, now + 8000);
            if (card.IsMouseOver || card.Dragging || manualCheck) deadline = Math.Max(deadline, now + 8000);
            if (!card.Dragging && (now > deadline && !card.Pinned || gameCard && !game)) { card.Hide(); Cancel(); }
        }
        if (now > nextUpdateCheck && options.CheckUpdates && !options.Offline && updateTask == null) CheckUpdates(false);
        if (now > nextCheck && !checking && options.Auto && !options.Offline)
        {
            nextCheck = now + 3600000;
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(Path.Combine(Home, "checked.txt")) > TimeSpan.FromDays(1)) Refresh(false);
        }
    }
    IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == 0x312 && w.ToInt32() is Id or RuneId)
        {
            handled = true;
            bool runes = w.ToInt32() == RuneId;
            if ((runes ? runeRegistered : registered) && Windows.IsGame(Windows.GetForegroundWindow())) Read(true, runes);
        }
        return IntPtr.Zero;
    }
    void Cancel()
    {
        badge.Hide();
        request++;
        prices.Cancel();
    }
    async void Read(bool copy, bool runes = false)
    {
        if (capturing != 0) return;
        // Suppress older UI continuations immediately, but wait for the new
        // tooltip before cancelling a search that we may be about to reuse.
        int mine = ++request;
        capturing = mine;
        badge.Hide();
        if (card.IsVisible) card.Hide();
        try
        {
            var active = Windows.GetForegroundWindow();
            if (copy && !runes)
            {
                uint before = Windows.GetClipboardSequenceNumber();
                if (!Windows.IsGame(active) || Windows.GetForegroundWindow() != active || !Windows.Copy())
                    throw new InvalidDataException("Игра не приняла Ctrl+C. Проверь права запуска.");
                // Only watch the sequence number. Read the actual clipboard content once.
                for (int n = 0; n < 40 && Windows.GetClipboardSequenceNumber() == before; n++) await Task.Delay(18);
                if (Windows.GetClipboardSequenceNumber() == before)
                {
                    if (active != Windows.GetForegroundWindow() || mine != request) return;
                    if (!options.AutoRunes || !RuneReader.Area(active).Contains(Forms.Cursor.Position))
                        throw new InvalidDataException("Наведи на предмет. Для рунотворчества нажми Shift+" + KeyName + ".");
                    runes = true;
                }
                await Task.Delay(24);
                if (active != Windows.GetForegroundWindow()) return;
            }
            if (mine != request) return;
            // Read exactly one source: the new item text OR one panel image.
            System.Drawing.Rectangle panel = default;
            using var frame = runes ? RuneReader.Capture(active, out panel) : null;
            string? description = runes ? null : Clipboard.GetText(TextDataFormat.UnicodeText);
            var i = description == null ? null : Item.Parse(description);
            capturing = 0;
            bool offline = options.Offline;
            if (!runes || pageWindow != active || pageSize != panel.Size || Environment.TickCount64 >= pageExpiry)
                previousPage = [];
            var previous = previousPage;
            bool done = false, started = false;
            void SavePage(Quote page)
            {
                if (page.Rewards.Length == 0) return;
                previousPage = page.Rewards.Select(r => r.Choice).ToArray();
                pageWindow = active;
                pageSize = panel.Size;
                pageExpiry = Environment.TickCount64 + 120_000;
            }
            var progress = runes ? new Progress<Quote>(page =>
            {
                if (done || mine != request || active != Windows.GetForegroundWindow()) return;
                started = true;
                SavePage(page);
                Show(page, copy);
                deadline = Environment.TickCount64 + 25_000;
            }) : null;
            var calculation = prices.Start(description, token =>
                frame != null ? Runeshapes.Scan(frame, offline, token, previous, progress) : Valuation.Check(i!, offline, token, cache: cache), offline);
            if (await Task.WhenAny(calculation, Task.Delay(165)) != calculation && mine == request && !started)
                Show(runes ? new Quote { Name = "Рунотворчество", RunePanel = true, Details = "Сравниваю награды по курсам биржи…" } : new Quote { Name = i!.Name, Details = offline ? "Проверяю локальную базу…" : i.CanSearchTrade ? "Ищу похожие лоты на Trade 2…" : "Проверяю сводку обмена…" }, copy);
            var q = await calculation;
            done = true;
            if (mine != request || copy && active != Windows.GetForegroundWindow()) return;
            if (runes) SavePage(q);
            last = q;
            State(q.Reused ? "trade-cache" : q.Rewards.Length > 0 ? "runes" : q.Live ? "trade" : q.Hourly ? "exchange" : q.Value != null ? "snapshot" : "manual");
            Show(q, copy);
            if (runes && copy && q.Rewards.FirstOrDefault(r => r.Marked) is { } leader)
                PlaceBadge(active, panel, leader);
        }
        catch (OperationCanceledException) when (mine != request || runes) { }
        catch (Exception ex)
        {
            if (mine != request) return;
            prices.Cancel();
            State("no result");
            Show(new Quote { Name = "Нет оценки", RunePanel = runes, Reason = ex is InvalidDataException ? ex.Message : runes ? "Не удалось прочитать список. Проверь оконный режим и язык распознавания Windows." : "Не удалось прочитать данные. Проверь буфер и базу." }, copy);
        }
        finally { if (capturing == mine) capturing = 0; }
    }
    async void RefreshPrice(Quote cached)
    {
        if (options.Offline || !cached.CanRefresh) return;
        int mine = ++request;
        deadline = Environment.TickCount64 + 14000;
        Quote result;
        try
        {
            result = await prices.Refresh(cached, (item, token) => Valuation.Check(item, cancel: token, cache: cache));
        }
        catch (OperationCanceledException) when (mine != request) { return; }
        catch (Exception) { result = cached.RefreshFailed(TradeProblem.Unavailable, new(TradeProblem.Unavailable)); }
        if (mine != request || !card.IsVisible || options.Offline) return;
        last = result;
        State(result.Reused ? "trade-cache" : result.Live ? "trade" : "snapshot");
        Show(result, gameCard);
    }
    void Show(Quote q, bool fromGame)
    {
        gameCard = fromGame;
        deadline = Environment.TickCount64 + 14000;
        card.Paint(q, q.RunePanel ? "Shift+" + KeyName : KeyName, options.Offline);
        if (!card.Dragging) PositionCard();
    }
    public void Dispose()
    {
        updateTask?.Cancel();
        Cancel(); badge.Close(); timer.Stop(); Release(); State("stopped"); tray.Visible = false; tray.Dispose(); menu.Dispose();
    }
}
