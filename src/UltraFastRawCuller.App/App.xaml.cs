using System.IO;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using UltraFastRawCuller.App.Infrastructure;
using UltraFastRawCuller.App.Themes;
using UltraFastRawCuller.App.ViewModels;
using UltraFastRawCuller.App.Views;
using UltraFastRawCuller.Core.Configuration;
using UltraFastRawCuller.Core.Imaging;
using UltraFastRawCuller.Core.Storage;

namespace UltraFastRawCuller.App;

public partial class App : Application
{
    public static AppSettings Settings { get; private set; } = new();

    /// <summary>Warum für diese Sitzung Software-Rendering aktiv ist (null = Grafikkarte).</summary>
    public static string? SoftwareRenderingReason { get; private set; }

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int virtualKey);

    private static bool IsShiftDown() => (GetKeyState(0x10) & 0x8000) != 0;

    private RatingStore? _ratingStore;
    private ImageLoader? _loader;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Start beschleunigen: JIT-Profil auf der Platte merken (Multicore-JIT).
        try
        {
            Directory.CreateDirectory(SettingsStore.DefaultDirectory);
            ProfileOptimization.SetProfileRoot(SettingsStore.DefaultDirectory);
            ProfileOptimization.StartProfile("startup.profile");
        }
        catch
        {
            // Optional.
        }

        RegisterExceptionHandlers();
        base.OnStartup(e);

        Settings = SettingsStore.Load();

        // GPU-Rendering ist Standard. Software-Rendering nur als Notlösung (z. B. weißes Fenster mit alten Treibern).
        // Notausgänge bei weißem Fenster (Grafiktreiber / zwei Grafikchips):
        //   Einstellung, Umschalt beim Start, Startparameter --software, oder keine Hardware-Beschleunigung verfügbar.
        if (Settings.SoftwareRendering)
            SoftwareRenderingReason = "settings";
        else if (IsShiftDown())
            SoftwareRenderingReason = "shift";
        else if (e.Args.Any(a => string.Equals(a, "--software", StringComparison.OrdinalIgnoreCase)))
            SoftwareRenderingReason = "argument";
        else if ((RenderCapability.Tier >> 16) == 0)
            SoftwareRenderingReason = "tier";

        if (SoftwareRenderingReason is not null)
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        ThemeManager.Apply(Settings.Theme, Settings.Accent);

        string dataDir = SettingsStore.DefaultDirectory;
        _ratingStore = new RatingStore(
            Path.Combine(dataDir, "ratings.db"),
            legacyDatabasePath: Path.Combine(SettingsStore.LegacyDirectory, "ratings.db"));
        var ratingService = new RatingService(_ratingStore);

        var previews = new RawPreviewService(new DiskPreviewCache());
        var cache = new ImageCache((long)Settings.RamCacheMb * 1024 * 1024);
        _loader = new ImageLoader(previews, cache, Dispatcher, Settings.ResolvedWorkerCount);

        var window = new MainWindow();
        MainWindow = window;
        var viewModel = new MainViewModel(Settings, ratingService, _loader, cache, previews);
        window.DataContext = viewModel;
        window.Show();

        if (SoftwareRenderingReason is "shift" or "argument" or "tier")
        {
            viewModel.ShowToast("Kompatibilitätsmodus aktiv (ohne Grafikkarte, etwas langsamer).",
                "Dauerhaft einschalten", () =>
                {
                    Settings.SoftwareRendering = true;
                    SettingsStore.Save(Settings);
                });
        }

        _ = viewModel.CheckForUpdatesOnStartAsync();
        _ = viewModel.RefreshCardsAsync();

#if AUTOMATION
        if (e.Args.Contains("--shots") || e.Args.Contains("--test-update"))
        {
            _ = DevTools.AutomationRunner.RunAsync(e.Args, window, viewModel);
            return;
        }
#endif

        // Letzten Ordner direkt wieder öffnen.
        string startFolder = e.Args.FirstOrDefault(Directory.Exists) ?? Settings.LastFolder;
        if (!string.IsNullOrEmpty(startFolder) && Directory.Exists(startFolder))
            _ = viewModel.LoadFolderAsync(startFolder);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { SettingsStore.Save(Settings); } catch { /* egal */ }
        _loader?.Dispose();
        _ratingStore?.Dispose(); // schreibt noch offene Bewertungen weg
        base.OnExit(e);
    }

    private void RegisterExceptionHandlers()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) => LogException(args.ExceptionObject as Exception);
        DispatcherUnhandledException += (_, args) =>
        {
            LogException(args.Exception);
            args.Handled = true; // App bleibt offen
            if (MainWindow?.DataContext is MainViewModel vm)
                vm.ShowToast("Unerwarteter Fehler: " + args.Exception.Message);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogException(args.Exception);
            args.SetObserved();
        };
    }

    private static void LogException(Exception? exception)
    {
        if (exception is null)
            return;
        try
        {
            string path = Path.Combine(SettingsStore.DefaultDirectory, "error.log");
            if (File.Exists(path) && new FileInfo(path).Length > 2_000_000)
                File.Delete(path);
            File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // Logging darf nie werfen.
        }
    }
}
