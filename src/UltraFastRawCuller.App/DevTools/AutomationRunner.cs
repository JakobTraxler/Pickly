#if AUTOMATION
// Nur für die automatischen Prüfungen auf GitHub (Build mit -p:Automation=true), nie im normalen Programm:
//   --shots <Fotoordner> <Zielordner>   bedient das echte Programm und speichert Screenshots
//   --test-update                       nimmt das angebotene Update an
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using UltraFastRawCuller.App.ViewModels;
using UltraFastRawCuller.App.Views;
using UltraFastRawCuller.Core.Configuration;
using UltraFastRawCuller.Core.Models;

namespace UltraFastRawCuller.App.DevTools;

public static class AutomationRunner
{
    public static async Task RunAsync(string[] args, MainWindow window, MainViewModel vm)
    {
        string log = Path.Combine(SettingsStore.DefaultDirectory, "automation.log");
        void Log(string text) => File.AppendAllText(log, $"{DateTime.Now:HH:mm:ss} {text}{Environment.NewLine}");
        try
        {
            Log($"Version {MainViewModel.AppVersion}, Argumente: {string.Join(" ", args)}");
            if (args.Contains("--test-update"))
            {
                for (int i = 0; i < 40 && !vm.HasUpdate; i++)
                    await Task.Delay(500);
                Log(vm.HasUpdate ? vm.UpdateTitle : "KEIN UPDATE GEFUNDEN");
                await vm.InstallUpdateAsync();
                Log("Installer gestartet: " + vm.ToastMessage);
                return;
            }

            int at = Array.IndexOf(args, "--shots");
            await ShotsAsync(window, vm, args[at + 1], args[at + 2], Log);
            Log("FERTIG");
            Application.Current.Shutdown(0);
        }
        catch (Exception ex)
        {
            Log("FEHLER " + ex);
            Application.Current.Shutdown(3);
        }
    }

    private static async Task ShotsAsync(MainWindow window, MainViewModel vm, string folder, string output, Action<string> log)
    {
        Directory.CreateDirectory(output);
        window.WindowState = WindowState.Normal;
        window.Width = 1500;
        window.Height = 920;
        vm.ThumbnailSize = 250;
        vm.TimelineHeight = 120;
        await vm.LoadFolderAsync(folder);
        await Task.Delay(4000);
        if (vm.TotalCount == 0)
            throw new InvalidOperationException("Keine Bilder geladen");

        vm.StartSpeed();
        await Task.Delay(2500);
        KeyAction[] plan =
        {
            KeyAction.RatePick, KeyAction.RatePick, KeyAction.RateReject, KeyAction.RatePick, KeyAction.RateMaybe, KeyAction.RateReject,
            KeyAction.RatePick, KeyAction.RatePick, KeyAction.RateMaybe, KeyAction.RateReject,
        };
        foreach (KeyAction action in plan)
        {
            vm.HandleKey(action, Key.None, ModifierKeys.None);
            await Task.Delay(300);
        }
        log($"Passt {vm.PickCount}, Raus {vm.RejectCount}, Vielleicht {vm.MaybeCount}, offen {vm.UnratedCount}");
        if (vm.PickCount != 5 || vm.RejectCount != 3 || vm.MaybeCount != 2)
            throw new InvalidOperationException("Bewertungen stimmen nicht");
        if (vm.CurrentPhoto?.IsPreviewLoaded != true)
            throw new InvalidOperationException("Vorschau nicht geladen");

        await Task.Delay(1500);
        await SaveAsync(window, vm, output, "sichten-hell");
        vm.ToggleThemeCommand.Execute(null);
        await SaveAsync(window, vm, output, "sichten-dunkel");

        vm.LeaveSpeed();
        await Task.Delay(1500);
        vm.ToggleThemeCommand.Execute(null);
        vm.ClearSelection();
        vm.Filter = PhotoFilter.Pick;
        await Task.Delay(1500);
        await SaveAsync(window, vm, output, "filter-passt");
        vm.Filter = PhotoFilter.All; // Filterwechsel springt wieder nach oben
        await Task.Delay(1500);
        await SaveAsync(window, vm, output, "uebersicht-hell");
        vm.ToggleThemeCommand.Execute(null);
        await SaveAsync(window, vm, output, "uebersicht-dunkel");
        vm.ToggleThemeCommand.Execute(null);

        vm.OfferUpdate(new Core.Updates.UpdateInfo(new Version(9, 9, 9), "", Core.Updates.UpdateService.ReleasesPage,
            "Pickly-Setup.exe", "https://example.invalid", 1, new string('0', 64)));
        await Task.Delay(500);
        await SaveAsync(window, vm, output, "update-hinweis");

        var settings = new SettingsWindow { DataContext = new SettingsViewModel(App.Settings), Owner = window };
        settings.Show();
        await SaveAsync(settings, vm, output, "einstellungen");
        settings.Close();
    }

    private static async Task SaveAsync(Window window, MainViewModel vm, string output, string name)
    {
        vm.HideToastCommand.Execute(null);
        await Task.Delay(900);
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        var content = (FrameworkElement)window.Content;
        int width = (int)content.ActualWidth, height = (int)content.ActualHeight;
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var background = new DrawingVisual();
        using (DrawingContext dc = background.RenderOpen())
            dc.DrawRectangle(window.Background, null, new Rect(0, 0, width, height));
        bitmap.Render(background);
        bitmap.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        await using FileStream file = File.Create(Path.Combine(output, name + ".png"));
        encoder.Save(file);
    }
}
#endif
