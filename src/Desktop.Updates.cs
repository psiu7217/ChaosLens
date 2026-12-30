using System.Windows;
using Forms = System.Windows.Forms;

namespace ChaosLens;

internal sealed partial class Desktop
{
    ReleaseInfo? available;
    CancellationTokenSource? updateTask;
    long nextUpdateCheck;
    int downloadPercent = -1;

    void AddUpdateMenu()
    {
        menu.Items.Add(new Forms.ToolStripSeparator());
        var automatic = new Forms.ToolStripMenuItem("Искать новые версии ChaosLens") { Checked = options.CheckUpdates };
        automatic.Click += (_, _) =>
        {
            options = options with { CheckUpdates = !options.CheckUpdates }; Store();
            if (!options.CheckUpdates && downloadPercent < 0) { updateTask?.Cancel(); available = null; UpdateBanner(); }
            nextUpdateCheck = 0;
        };
        menu.Items.Add(automatic);
        string label = downloadPercent >= 0 ? $"Загрузка  {downloadPercent}%  ·  отменить" :
            updateTask != null ? "Проверяю GitHub…" :
            available != null ? "Обновить до " + available.Version : "Проверить обновления ChaosLens";
        menu.Items.Add(label, null, (_, _) =>
        {
            if (downloadPercent >= 0) updateTask?.Cancel();
            else if (available != null) InstallUpdate();
            else CheckUpdates(true);
        }).Enabled = !options.Offline && (updateTask == null || downloadPercent >= 0);
    }

    void UpdateBanner()
    {
        card.SetUpdate(options.Offline ? null : available?.Version, downloadPercent);
        if (card.IsVisible && !card.Dragging) FitAtCurrentPosition();
    }

    async void CheckUpdates(bool manual)
    {
        if (updateTask != null || options.Offline) return;
        using var cts = new CancellationTokenSource();
        updateTask = cts;
        nextUpdateCheck = Environment.TickCount64 + 3_600_000;
        try
        {
            var release = await AppUpdates.Check(AppUpdates.Current, cts.Token);
            if (cts.IsCancellationRequested) return;
            nextUpdateCheck = Environment.TickCount64 + 12 * 3_600_000L;
            bool changed = release?.Version != available?.Version;
            available = release;
            if (changed) UpdateBanner();
            if (release != null && (manual || changed))
            {
                if (manual && !card.IsVisible) Recall();
                Notify($"Доступна версия {release.Version}. Нажми «Обновить» в карточке или в меню трея.");
            }
            else if (manual) Notify("Установлена последняя версия ChaosLens  " + AppUpdates.Current);
        }
        catch (Exception) { if (manual && !cts.IsCancellationRequested) Notify("Не удалось проверить релиз GitHub. Повтори позже."); }
        finally { updateTask = null; }
    }

    async void InstallUpdate()
    {
        if (updateTask != null || options.Offline || available is not { } release) return;
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        updateTask = cts;
        downloadPercent = 0;
        UpdateBanner();
        var progress = new Progress<int>(p =>
        {
            if (cts != updateTask) return;
            downloadPercent = p;
            card.SetUpdate(release.Version, p);
        });
        try
        {
            var path = await Task.Run(() => AppUpdates.Download(release, progress, cts.Token), cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            using var installer = Process.Start(new ProcessStartInfo(path, "/UPDATE") { UseShellExecute = true, WorkingDirectory = AppUpdates.Folder });
            if (installer == null) throw new IOException();
            Application.Current.Shutdown();
        }
        catch (Exception e)
        {
            Notify(e is OperationCanceledException ? "Загрузка обновления отменена." :
                "Не удалось загрузить, проверить или запустить установщик. Текущая версия продолжает работать.");
        }
        finally
        {
            downloadPercent = -1;
            updateTask = null;
            UpdateBanner();
        }
    }
}
