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
using UltraFastRawCuller.App.Models;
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

    private static void Check(bool ok, string what, Action<string> log)
    {
        log((ok ? "OK      " : "FEHLER  ") + what);
        if (!ok)
            throw new InvalidOperationException(what);
    }

    private static async Task<bool> WaitFor(Func<bool> condition, int seconds = 15)
    {
        for (int i = 0; i < seconds * 10 && !condition(); i++)
            await Task.Delay(100);
        return condition();
    }

    private static void Press(MainViewModel vm, KeyAction? action, Key key = Key.None) => vm.HandleKey(action, key, ModifierKeys.None);

    private static async Task ShotsAsync(MainWindow window, MainViewModel vm, string folder, string output, Action<string> log)
    {
        Directory.CreateDirectory(output);
        window.WindowState = WindowState.Normal;
        window.Width = 1500;
        window.Height = 920;
        vm.ThumbnailSize = 215;
        vm.TimelineHeight = 110;
        await vm.LoadFolderAsync(folder);
        int total = vm.TotalCount;
        Check(total > 20, $"{total} Bilder geladen", log);
        Check(await WaitFor(() => vm.AllPhotos.All(p => p.Meta is not null)), "Aufnahmedaten gelesen", log);
        PhotoItem? burst = vm.AllPhotos.FirstOrDefault(p => p.SeriesCount >= 4);
        Check(burst is not null, "Serie erkannt", log);
        log($"Beispiel: {burst!.Meta!.ExposureText} {burst.Meta.ApertureText} {burst.Meta.IsoText} {burst.Meta.Camera}, Serie {burst.SeriesBadge}");
        await Task.Delay(2500);

        // ---- Sichten
        vm.StartSpeed();
        await Task.Delay(2000);
        KeyAction[] plan =
        {
            KeyAction.RatePick, KeyAction.RatePick, KeyAction.RateReject, KeyAction.RatePick, KeyAction.RateMaybe, KeyAction.RateReject,
            KeyAction.RatePick, KeyAction.RatePick, KeyAction.RateMaybe, KeyAction.RateReject,
        };
        foreach (KeyAction action in plan)
        {
            Press(vm, action);
            await Task.Delay(300);
        }
        Check(vm.PickCount == 5 && vm.RejectCount == 3 && vm.MaybeCount == 2, "Bewertungen per Taste", log);
        Check(await WaitFor(() => vm.CurrentPhoto?.IsPreviewLoaded == true && vm.HistogramBins is not null), "Vorschau und Histogramm", log);
        await Task.Delay(1000);
        await SaveAsync(window, vm, output, "sichten-hell");
        vm.ToggleThemeCommand.Execute(null);
        await SaveAsync(window, vm, output, "sichten-dunkel");

        // ---- Belichtungswarnung
        vm.NavigateTo(9);
        Press(vm, null, Key.J);
        Check(await WaitFor(() => vm.ClippingOverlay is not null), "Belichtungswarnung", log);
        await SaveAsync(window, vm, output, "belichtung");
        Press(vm, null, Key.J);

        // ---- Volle Auflösung (die ersten Testbilder enthalten echte Sensordaten)
        vm.NavigateTo(0);
        await WaitFor(() => vm.CurrentPhoto?.IsPreviewLoaded == true);
        await Task.Delay(500);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        window.Speed.LoupeDown();
        Check(await WaitFor(() => vm.CurrentPhoto?.IsFullLoaded == true), $"Volle Auflösung nach {watch.ElapsedMilliseconds} ms, Zoom {vm.ZoomFactor:0.0}", log);
        await SaveAsync(window, vm, output, "lupe");
        window.Speed.LoupeUp();
        Check(vm.ZoomFactor == 1.0 && vm.CurrentPhoto?.IsFullLoaded == false, "Lupe losgelassen", log);

        // ---- Serie vergleichen
        vm.NavigateToPhoto(burst);
        int picks = vm.PickCount, rejects = vm.RejectCount, unrated = vm.UnratedCount;
        Press(vm, null, Key.V);
        Check(vm.IsCompare && await WaitFor(() => vm.CompareItems.All(c => c.Photo.IsPreviewLoaded)), $"Vergleich mit {vm.CompareItems.Count} Bildern", log);
        Press(vm, KeyAction.Next);
        await SaveAsync(window, vm, output, "serie");
        List<PhotoItem> series = vm.AllPhotos.Where(p => p.SeriesId == burst.SeriesId).ToList();
        Press(vm, null, Key.Enter);
        Check(!vm.IsCompare && series.Count(p => p.Rating == PhotoRating.Pick) == 1 &&
              series.Count(p => p.Rating == PhotoRating.Reject) == series.Count - 1, "Bestes gewählt, Rest raus", log);
        Press(vm, KeyAction.Undo);
        Check(vm.PickCount == picks && vm.RejectCount == rejects && vm.UnratedCount == unrated, "Serie mit einem Strg+Z zurück", log);

        // ---- Übersicht
        vm.LeaveSpeed();
        await Task.Delay(1500);
        vm.ToggleThemeCommand.Execute(null);
        vm.ClearSelection();
        vm.Filter = PhotoFilter.Pick;
        await Task.Delay(1500);
        await SaveAsync(window, vm, output, "filter-passt");
        vm.Filter = PhotoFilter.All;

        // ---- Verschieben und zurück
        List<PhotoItem> good = vm.AllPhotos.Where(p => p.Rating == PhotoRating.Pick).ToList();
        string target = Path.Combine(folder, "Passt");
        await vm.MoveToFolderAsync(good, target, "Passt", true);
        Check(vm.TotalCount == total - 5 && Directory.GetFiles(target, "*.ARW").Length == 5, "5 Bilder verschoben", log);
        await Task.Delay(1500);
        vm.GalleryClick(vm.AllPhotos[7], ModifierKeys.None);
        await Task.Delay(1200);
        await SaveAsync(window, vm, output, "uebersicht-hell");
        await vm.LoadFolderAsync(target);
        Check(vm.TotalCount == 5 && vm.PickCount == 5 && vm.Recents.Count == 1, "Unterordner geöffnet, Bewertungen dabei", log);
        await Task.Delay(1200);
        await SaveAsync(window, vm, output, "unterordner");
        await vm.LoadFolderAsync(folder);
        vm.Undo();
        Check(await WaitFor(() => !vm.IsLoading && vm.TotalCount == total), "Verschieben zurückgenommen", log);
        Check(vm.PickCount == 5 && !Directory.Exists(target), "Bewertungen noch da, leerer Ordner weg", log);

        // ---- Sortieren nach Aufnahmezeit
        await WaitFor(() => vm.AllPhotos.All(p => p.Meta is not null));
        vm.SortMode = PhotoSortMode.CaptureTime;
        Check(vm.AllPhotos.Zip(vm.AllPhotos.Skip(1)).All(p => p.First.Meta!.CaptureTime <= p.Second.Meta!.CaptureTime), "Nach Aufnahmezeit sortiert", log);
        vm.SortMode = PhotoSortMode.FileName;

        // ---- Speicherkarte (nachgestellt mit einem Ordner)
        string card = @"C:\Testkarte\DCIM";
        vm.Cards.Add(new FolderEntry(card, "SONY (E:)"));
        await vm.LoadFolderAsync(card);
        Check(vm.IsCard && vm.TotalCount == 8, "Karte mit zwei Ordnern gelesen", log);
        string[] before = Directory.GetFiles(card, "*", SearchOption.AllDirectories);
        vm.StartSpeed();
        foreach (KeyAction action in new[] { KeyAction.RatePick, KeyAction.RateReject, KeyAction.RatePick })
            Press(vm, action);
        vm.LeaveSpeed();
        vm.Filter = PhotoFilter.Pick;
        await Task.Delay(1500);
        await SaveAsync(window, vm, output, "speicherkarte");
        string copy = @"C:\Fotos\Kopie";
        await vm.CopyToFolderAsync(vm.AllPhotos.Where(p => p.Rating == PhotoRating.Pick).ToList(), copy, true);
        Check(Directory.GetFiles(copy).Length == 2 && Directory.GetFiles(card, "*", SearchOption.AllDirectories).Length == before.Length,
            "2 Bilder kopiert, Karte unverändert", log);
        vm.Filter = PhotoFilter.All;
        await vm.LoadFolderAsync(copy);
        Check(!vm.IsCard && vm.TotalCount == 2 && vm.PickCount == 2, "Kopien samt Bewertung", log);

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
