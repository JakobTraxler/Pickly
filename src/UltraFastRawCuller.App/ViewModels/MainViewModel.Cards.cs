using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using UltraFastRawCuller.App.Infrastructure;
using UltraFastRawCuller.App.Models;
using UltraFastRawCuller.App.Views;
using UltraFastRawCuller.Core.Models;
using UltraFastRawCuller.Core.Storage;

namespace UltraFastRawCuller.App.ViewModels;

/// <summary>Speicherkarten: erkennen, direkt sichten, gute Bilder auf den PC kopieren. Auf der Karte wird nie etwas verändert.</summary>
public sealed partial class MainViewModel
{
    private const string CardIsReadOnly = "Auf der Speicherkarte verändert Pickly nichts. Kopiere die guten Bilder auf den PC und formatiere die Karte danach in der Kamera.";
    private bool _isCard;
    private bool _cardsKnown;
    private string? _busyText;
    private double _busyPercent;
    private CancellationTokenSource? _busyCancel;

    public ObservableCollection<FolderEntry> Cards { get; } = new();
    public ICommand CancelBusyCommand { get; private set; } = null!;

    /// <summary>Der geöffnete Ordner liegt auf einer Speicherkarte.</summary>
    public bool IsCard => _isCard;
    public bool IsNotCard => !_isCard;
    public string MoveSelectionText => _isCard ? "Auf den PC kopieren" : "Verschieben";

    public bool IsBusy => _busyText is not null;
    public string BusyText => _busyText ?? "";
    public double BusyPercent => _busyPercent;

    private void InitializeCardCommands() => CancelBusyCommand = new RelayCommand(() => _busyCancel?.Cancel());

    public async Task RefreshCardsAsync()
    {
        List<FolderEntry> found = await Task.Run(FindCards);
        List<FolderEntry> fresh = found.Where(f => !Cards.Any(c => SamePath(c.Path, f.Path))).ToList();
        if (fresh.Count == 0 && found.Count == Cards.Count)
        {
            _cardsKnown = true;
            return;
        }
        Cards.Clear();
        foreach (FolderEntry card in found)
            Cards.Add(card);

        if (_cardsKnown && fresh.Count > 0)
        {
            FolderEntry card = fresh[0];
            ShowToast($"Speicherkarte erkannt: {card.Name}", "Bilder ansehen", () => _ = LoadFolderAsync(card.Path));
        }
        _cardsKnown = true;
    }

    private static List<FolderEntry> FindCards()
    {
        var result = new List<FolderEntry>();
        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Removable || !drive.IsReady)
                    continue;
                string dcim = Path.Combine(drive.RootDirectory.FullName, "DCIM");
                if (!Directory.Exists(dcim))
                    continue;
                string letter = drive.Name.TrimEnd('\\');
                result.Add(new FolderEntry(dcim, string.IsNullOrWhiteSpace(drive.VolumeLabel) ? $"Karte ({letter})" : $"{drive.VolumeLabel} ({letter})"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Karte wird gerade eingelegt/entfernt.
            }
        }
        return result;
    }

    /// <summary>Liegt der Ordner auf einem Wechseldatenträger mit DCIM-Ordner (Kamera-Karte)?</summary>
    private static bool IsOnCard(string folder)
    {
#if AUTOMATION
        if (folder.Contains("Testkarte", StringComparison.Ordinal))
            return true;
#endif
        try
        {
            string? root = Path.GetPathRoot(folder);
            return !string.IsNullOrEmpty(root) && !root.StartsWith(@"\\", StringComparison.Ordinal) &&
                   new DriveInfo(root).DriveType == DriveType.Removable && Directory.Exists(Path.Combine(root, "DCIM"));
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsCardRoot(string folder) =>
        string.Equals(Path.GetFileName(folder.TrimEnd('\\', '/')), "DCIM", StringComparison.OrdinalIgnoreCase);

    // ================================================================== Kopieren

    private async Task CopyToPcAsync(List<PhotoItem> photos)
    {
        if (photos.Count == 0)
        {
            ShowToast("Keine passenden Bilder zum Kopieren.");
            return;
        }
        if (IsBusy)
        {
            ShowToast("Es wird gerade noch kopiert.");
            return;
        }
        if (_isSpeed)
            LeaveSpeed(scrollToLast: false);

        string root = Directory.Exists(_settings.ImportRoot)
            ? _settings.ImportRoot
            : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        DateTime day = photos.Min(p => p.Meta?.CaptureTime ?? p.LastWriteTimeUtc.ToLocalTime());
        int companions = photos.Sum(p => p.Companions.Count);
        DialogResultData? answer = Dialogs.AskFolder(Owner, "Auf den PC kopieren",
            $"{FotoCount(photos.Count)} von der Speicherkarte kopieren. Die Karte bleibt unverändert.",
            "Zielordner", Path.Combine(root, day.ToString("yyyy-MM-dd")),
            companions > 0 ? $"Zugehörige Dateien mitnehmen ({companions} × JPG/XMP)" : null, _settings.MoveCompanions, "Kopieren");
        if (answer is not null)
            await CopyToFolderAsync(photos, answer.Text, answer.Checked);
    }

    internal async Task CopyToFolderAsync(List<PhotoItem> photos, string target, bool withCompanions)
    {
        if (!Path.IsPathFullyQualified(target) || IsOnCard(target))
        {
            ShowToast("Bitte einen Ordner auf dem PC angeben, z. B. C:\\Bilder\\Shooting.");
            return;
        }

        List<(FileGroup Group, PhotoRating Rating)> jobs = photos
            .Select(p => (withCompanions ? p.Group : new FileGroup(p.FilePath, Array.Empty<string>()), p.Rating)).ToList();
        _busyCancel = new CancellationTokenSource();
        CancellationToken token = _busyCancel.Token;
        SetBusy($"Kopiere {FotoCount(photos.Count)} …", 0);
        var progress = new Progress<(int Index, double Percent)>(p =>
        {
            if (IsBusy)
                SetBusy($"Kopiere {p.Index} von {jobs.Count} …", p.Percent);
        });

        var results = new List<CopyResult>();
        string? error = null;
        bool cancelled = false;
        try
        {
            await Task.Run(() =>
            {
                long total = jobs.Sum(j => j.Group.AllFiles.Where(File.Exists).Sum(f => new FileInfo(f).Length));
                long free = new DriveInfo(Path.GetPathRoot(target)!).AvailableFreeSpace;
                if (total > free)
                    throw new IOException($"Zu wenig Platz: {total / 1e9:0.0} GB nötig, {free / 1e9:0.0} GB frei");

                long done = 0, lastReport = 0;
                for (int i = 0; i < jobs.Count; i++)
                {
                    int index = i + 1;
                    results.Add(FileOrganizer.CopyGroup(jobs[i].Group, target, n =>
                    {
                        done += n;
                        if (Environment.TickCount64 - lastReport < 100)
                            return;
                        lastReport = Environment.TickCount64;
                        ((IProgress<(int, double)>)progress).Report((index, 100.0 * done / Math.Max(1, total)));
                    }, token));
                }
            });
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }
        finally
        {
            _busyCancel.Dispose();
            _busyCancel = null;
            SetBusy(null, 0);
        }

        int ok = 0, there = 0;
        for (int i = 0; i < results.Count; i++)
        {
            if (results[i].TargetPath is not { } copy)
            {
                error ??= $"{Path.GetFileName(results[i].SourcePath)}: {results[i].Error}";
                continue;
            }
            if (results[i].Outcome == CopyOutcome.Copied) ok++; else there++;
            _ratings.StoreOnly(copy, jobs[i].Rating); // Bewertung kommt mit
        }

        if (ok + there > 0)
        {
            _settings.ImportRoot = Path.GetDirectoryName(target.TrimEnd('\\', '/')) ?? target;
            FoldersChanged?.Invoke(_settings.ImportRoot);
        }
        string message = $"{FotoCount(ok)} kopiert";
        if (there > 0) message += $", {there} schon vorhanden";
        if (cancelled) message += " (abgebrochen)";
        if (error is not null) message += $". Problem: {error}";
        if (ok + there > 0)
            ShowToast(message + ".", "Ordner öffnen", () => _ = LoadFolderAsync(target));
        else
            ShowToast(message + ".");
    }

    private void SetBusy(string? text, double percent)
    {
        _busyText = text;
        _busyPercent = percent;
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(BusyText));
        OnPropertyChanged(nameof(BusyPercent));
    }
}
