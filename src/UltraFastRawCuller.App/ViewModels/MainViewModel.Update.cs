using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using UltraFastRawCuller.App.Infrastructure;
using UltraFastRawCuller.Core.Configuration;
using UltraFastRawCuller.Core.Updates;

namespace UltraFastRawCuller.App.ViewModels;

/// <summary>Update-Hinweis in der Seitenleiste.</summary>
public sealed partial class MainViewModel
{
    private UpdateInfo? _update;
    private bool _isUpdating;
    private double _updateProgress;

    public static Version AppVersion { get; } = typeof(MainViewModel).Assembly.GetName().Version ?? new Version(0, 0, 0);
    public string AppVersionText => "Pickly " + UpdateService.Format(AppVersion);

    public ICommand InstallUpdateCommand { get; private set; } = null!;
    public ICommand SkipUpdateCommand { get; private set; } = null!;
    public ICommand ShowUpdateNotesCommand { get; private set; } = null!;

    public bool HasUpdate => _update is not null;
    public string UpdateTitle => _update is null ? "" : $"Version {_update.VersionText} ist da";
    public string UpdateButtonText => _isUpdating
        ? _updateProgress > 0 ? $"Wird geladen … {_updateProgress:P0}" : "Wird geladen …"
        : _update?.CanInstall == true ? "Jetzt aktualisieren" : "Zum Download";
    public bool CanStartUpdate => !_isUpdating;

    private void InitializeUpdateCommands()
    {
        InstallUpdateCommand = new RelayCommand(() => _ = InstallUpdateAsync());
        SkipUpdateCommand = new RelayCommand(SkipUpdate);
        ShowUpdateNotesCommand = new RelayCommand(() => OpenWeb(_update?.PageUrl ?? UpdateService.ReleasesPage));
    }

    /// <summary>Beim Start: leise prüfen. Ohne Internet passiert einfach nichts.</summary>
    public async Task CheckForUpdatesOnStartAsync()
    {
        if (!_settings.CheckForUpdates)
            return;
        try
        {
            UpdateInfo? latest = await UpdateService.GetLatestAsync(AppVersion);
            if (latest is not null && UpdateService.IsNewer(latest.Version, AppVersion) &&
                latest.VersionText != _settings.SkippedVersion)
                OfferUpdate(latest);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Update-Prüfung nicht möglich: " + ex.Message);
        }
    }

    public void OfferUpdate(UpdateInfo update)
    {
        _update = update;
        RaiseUpdate();
    }

    private void SkipUpdate()
    {
        if (_update is null || _isUpdating)
            return;
        _settings.SkippedVersion = _update.VersionText;
        SettingsStore.Save(_settings);
        _update = null;
        RaiseUpdate();
        ShowToast("Diese Version wird übersprungen. Suchen geht jederzeit in den Einstellungen.");
    }

    public async Task InstallUpdateAsync()
    {
        if (_update is not { } update || _isUpdating)
            return;
        if (!update.CanInstall)
        {
            OpenWeb(update.PageUrl);
            return;
        }

        _isUpdating = true;
        _updateProgress = 0;
        RaiseUpdate();
        try
        {
            var progress = new Progress<double>(p =>
            {
                if (p - _updateProgress < 0.01 && p < 1)
                    return;
                _updateProgress = p;
                OnPropertyChanged(nameof(UpdateButtonText));
            });
            string installer = await UpdateService.DownloadAsync(update, AppVersion,
                Path.Combine(Path.GetTempPath(), "Pickly-Update"), progress);

            var start = new ProcessStartInfo(installer) { UseShellExecute = true };
            // Installiertes Pickly: still aktualisieren und danach neu starten.
            // Selbst gebaute/kopierte Version: der normale Installer mit seinen Fragen.
            if (File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe")))
                start.Arguments = "/SILENT /SUPPRESSMSGBOXES /NORESTART /PICKLYUPDATE=1";
            using Process? process = Process.Start(start);

            Application.Current.Shutdown(); // OnExit schreibt offene Bewertungen und Einstellungen
        }
        catch (Exception ex)
        {
            _isUpdating = false;
            RaiseUpdate();
            ShowToast("Update nicht möglich: " + ex.Message, "Zur Webseite", () => OpenWeb(update.PageUrl));
        }
    }

    private static void OpenWeb(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Debug.WriteLine(ex.Message); }
    }

    private void RaiseUpdate()
    {
        OnPropertyChanged(nameof(HasUpdate));
        OnPropertyChanged(nameof(UpdateTitle));
        OnPropertyChanged(nameof(UpdateButtonText));
        OnPropertyChanged(nameof(CanStartUpdate));
    }
}
