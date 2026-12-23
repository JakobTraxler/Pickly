using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using UltraFastRawCuller.App.Infrastructure;
using UltraFastRawCuller.App.Models;
using UltraFastRawCuller.App.Themes;
using UltraFastRawCuller.App.Views;
using UltraFastRawCuller.Core.Configuration;
using UltraFastRawCuller.Core.Imaging;
using UltraFastRawCuller.Core.Integration;
using UltraFastRawCuller.Core.Models;
using UltraFastRawCuller.Core.Storage;

namespace UltraFastRawCuller.App.ViewModels;

public sealed partial class MainViewModel
{
    // ================================================================== Commands

    public ICommand BrowseFolderCommand { get; private set; } = null!;
    public ICommand OpenFolderCommand { get; private set; } = null!;
    public ICommand RefreshCommand { get; private set; } = null!;
    public ICommand ToggleFavoriteCommand { get; private set; } = null!;
    public ICommand RemoveRecentCommand { get; private set; } = null!;
    public ICommand OpenInExplorerCommand { get; private set; } = null!;
    public ICommand StartSpeedCommand { get; private set; } = null!;
    public ICommand ExitSpeedCommand { get; private set; } = null!;
    public ICommand RatePickCommand { get; private set; } = null!;
    public ICommand RateRejectCommand { get; private set; } = null!;
    public ICommand RateMaybeCommand { get; private set; } = null!;
    public ICommand StartMaybeRoundCommand { get; private set; } = null!;
    public ICommand ClearRatingCommand { get; private set; } = null!;
    public ICommand UndoCommand { get; private set; } = null!;
    public ICommand NextCommand { get; private set; } = null!;
    public ICommand PreviousCommand { get; private set; } = null!;
    public ICommand SlotClickCommand { get; private set; } = null!;
    public ICommand SelectAllCommand { get; private set; } = null!;
    public ICommand ClearSelectionCommand { get; private set; } = null!;
    public ICommand StartSpeedFromSelectionCommand { get; private set; } = null!;
    public ICommand DeleteSelectionCommand { get; private set; } = null!;
    public ICommand MovePicksCommand { get; private set; } = null!;
    public ICommand MoveRejectsCommand { get; private set; } = null!;
    public ICommand MoveSelectionCommand { get; private set; } = null!;
    public ICommand DeleteRejectsCommand { get; private set; } = null!;
    public ICommand ExportXmpCommand { get; private set; } = null!;
    public ICommand OpenInEditorCommand { get; private set; } = null!;
    public ICommand OpenSettingsCommand { get; private set; } = null!;
    public ICommand ToggleThemeCommand { get; private set; } = null!;
    public ICommand ToastActionCommand { get; private set; } = null!;
    public ICommand HideToastCommand { get; private set; } = null!;
    public ICommand BulkMoveCommand { get; private set; } = null!;
    public ICommand RestartSpeedCommand { get; private set; } = null!;

    private void InitializeCommands()
    {
        InitializeUpdateCommands();
        InitializeDetailCommands();
        InitializeCompareCommands();
        InitializeCardCommands();
        BrowseFolderCommand = new RelayCommand(BrowseFolder);
        OpenFolderCommand = new RelayCommand<string>(p => { if (p is not null) _ = LoadFolderAsync(p); });
        RefreshCommand = new RelayCommand(() => _ = RefreshAsync());
        ToggleFavoriteCommand = new RelayCommand<string>(ToggleFavorite);
        RemoveRecentCommand = new RelayCommand<string>(p => { if (p is not null) RemoveRecent(p); });
        OpenInExplorerCommand = new RelayCommand(() => EditorLauncher.OpenInExplorer(FolderPath, (CurrentPhoto ?? SelectedInOrder().FirstOrDefault())?.FilePath));
        StartSpeedCommand = new RelayCommand(StartSpeed);
        ExitSpeedCommand = new RelayCommand(() => LeaveSpeed());
        RatePickCommand = new RelayCommand(() => RateCurrent(PhotoRating.Pick));
        RateRejectCommand = new RelayCommand(() => RateCurrent(PhotoRating.Reject));
        RateMaybeCommand = new RelayCommand(() => RateCurrent(PhotoRating.Maybe));
        StartMaybeRoundCommand = new RelayCommand(StartMaybeRound);
        ClearRatingCommand = new RelayCommand(() => RateCurrent(PhotoRating.Unrated));
        UndoCommand = new RelayCommand(Undo);
        NextCommand = new RelayCommand(Next);
        PreviousCommand = new RelayCommand(Previous);
        SlotClickCommand = new RelayCommand<TimelineSlot>(s => NavigateToPhoto(s?.Photo));
        SelectAllCommand = new RelayCommand(SelectAll);
        ClearSelectionCommand = new RelayCommand(ClearSelection);
        StartSpeedFromSelectionCommand = new RelayCommand(() =>
        {
            PhotoItem? first = SelectedInOrder().FirstOrDefault();
            if (first is not null) StartSpeedAt(first); else StartSpeed();
        });
        DeleteSelectionCommand = new RelayCommand(() => _ = DeletePhotosAsync(SelectedInOrder(), "Auswahl löschen"));
        MovePicksCommand = new RelayCommand(() => _ = MoveByRatingAsync(PhotoRating.Pick));
        MoveRejectsCommand = new RelayCommand(() => _ = MoveByRatingAsync(PhotoRating.Reject));
        MoveSelectionCommand = new RelayCommand(() => _ = MovePhotosAsync(SelectedInOrder(), "Auswahl", "Auswahl verschieben"));
        DeleteRejectsCommand = new RelayCommand(() =>
            _ = DeletePhotosAsync(_all.Where(p => p.Rating == PhotoRating.Reject).ToList(), "„Raus“ löschen"));
        ExportXmpCommand = new RelayCommand(() => _ = ExportXmpAsync());
        OpenInEditorCommand = new RelayCommand(OpenInEditor);
        OpenSettingsCommand = new RelayCommand(OpenSettings);
        ToggleThemeCommand = new RelayCommand(ToggleTheme);
        ToastActionCommand = new RelayCommand(RunToastAction);
        HideToastCommand = new RelayCommand(HideToast);
        BulkMoveCommand = new RelayCommand(() =>
        {
            if (_filter == PhotoFilter.Pick) _ = MoveByRatingAsync(PhotoRating.Pick);
            else if (_filter == PhotoFilter.Reject) _ = MoveByRatingAsync(PhotoRating.Reject);
        });
        RestartSpeedCommand = new RelayCommand(() => { if (_sequence.Count > 0) NavigateTo(0); });
    }

    // ================================================================== Tastatur

    /// <summary>Zentrale Tastenbehandlung (aus MainWindow). true = verarbeitet.</summary>
    public bool HandleKey(KeyAction? action, Key key, ModifierKeys modifiers)
    {
        if (key == Key.I && modifiers == ModifierKeys.None)
        {
            ShowInfoPanel = !ShowInfoPanel;
            return true;
        }
        if (_isCompare)
            return HandleCompareKey(action, key);

        if (_isSpeed)
        {
            switch (action)
            {
                case KeyAction.RatePick: RateCurrent(PhotoRating.Pick); return true;
                case KeyAction.RateReject: RateCurrent(PhotoRating.Reject); return true;
                case KeyAction.RateMaybe: RateCurrent(PhotoRating.Maybe); return true;
                case KeyAction.ClearRating: RateCurrent(PhotoRating.Unrated); return true;
                case KeyAction.Next: Next(); return true;
                case KeyAction.Previous: Previous(); return true;
                case KeyAction.Undo: Undo(); return true;
                case KeyAction.ExitSpeed:
                case KeyAction.ToggleSpeed: LeaveSpeed(); return true;
            }

            switch (key)
            {
                case Key.Delete: RateCurrent(PhotoRating.Reject); return true;
                case Key.V when modifiers == ModifierKeys.None: ToggleCompare(); return true;
                case Key.J when modifiers == ModifierKeys.None: ShowClipping = !ShowClipping; return true;
                case Key.Home: NavigateTo(0); return true;
                case Key.End: NavigateTo(_sequence.Count - 1); return true;
                case Key.Add or Key.OemPlus: ZoomIn(); return true;
                case Key.Subtract or Key.OemMinus: ZoomOut(); return true;
                case Key.D0 or Key.NumPad0: ZoomFactor = 1.0; return true;
            }
            return false;
        }

        // ----- Übersicht
        // Pfeiltasten bewegen hier die Auswahl – Bewerten mit ↑/↓ gibt es nur beim Sichten.
        if (key is Key.Up or Key.Down or Key.Left or Key.Right)
            action = null;

        switch (action)
        {
            case KeyAction.RatePick when HasSelection: RateSelection(PhotoRating.Pick); return true;
            case KeyAction.RateReject when HasSelection: RateSelection(PhotoRating.Reject); return true;
            case KeyAction.RateMaybe when HasSelection: RateSelection(PhotoRating.Maybe); return true;
            case KeyAction.ClearRating when HasSelection: RateSelection(PhotoRating.Unrated); return true;
            case KeyAction.Undo: Undo(); return true;
            case KeyAction.ToggleSpeed: StartSpeed(); return true;
            case KeyAction.ExitSpeed when HasSelection: ClearSelection(); return true;
        }

        bool shift = (modifiers & ModifierKeys.Shift) != 0;
        switch (key)
        {
            case Key.A when modifiers == ModifierKeys.Control: SelectAll(); return true;
            case Key.Delete when HasSelection: _ = DeletePhotosAsync(SelectedInOrder(), "Auswahl löschen"); return true;
            case Key.Enter:
                StartSpeedFromSelectionCommand.Execute(null);
                return true;
            case Key.Left: MoveCursor(-1, 0, shift); return true;
            case Key.Right: MoveCursor(1, 0, shift); return true;
            case Key.Up: MoveCursor(0, -1, shift); return true;
            case Key.Down: MoveCursor(0, 1, shift); return true;
            case Key.F5: _ = RefreshAsync(); return true;
        }
        return false;
    }

    // ================================================================== Ordner wählen

    private void BrowseFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Ordner mit Fotos auswählen",
            InitialDirectory = HasFolder ? FolderPath : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (dialog.ShowDialog(Owner) == true && !string.IsNullOrEmpty(dialog.FolderName))
            _ = LoadFolderAsync(dialog.FolderName);
    }

    // ================================================================== Verschieben

    private Task MoveByRatingAsync(PhotoRating rating)
    {
        List<PhotoItem> photos = _all.Where(p => p.Rating == rating).ToList();
        string defaultName = rating == PhotoRating.Pick ? _settings.PickFolderName : _settings.RejectFolderName;
        string label = rating == PhotoRating.Pick ? "„Passt“" : "„Raus“";
        return MovePhotosAsync(photos, defaultName, $"Alle {label}-Bilder verschieben", rating);
    }

    private async Task MovePhotosAsync(List<PhotoItem> photos, string defaultName, string title, PhotoRating? rememberFor = null)
    {
        if (photos.Count == 0)
        {
            ShowToast("Keine passenden Bilder vorhanden.");
            return;
        }
        if (_isCard)
        {
            await CopyToPcAsync(photos);
            return;
        }
        if (_isSpeed)
            LeaveSpeed(scrollToLast: false);

        int companionCount = photos.Sum(p => p.Companions.Count);
        DialogResultData? answer = Dialogs.AskText(Owner, title,
            $"{photos.Count} Bild(er) werden in einen Unterordner von „{FolderName}“ verschoben.",
            "Name des Unterordners", defaultName,
            companionCount > 0 ? $"Zugehörige Dateien mitnehmen ({companionCount} × JPG/XMP)" : null,
            _settings.MoveCompanions, "Verschieben", "folder-move");
        if (answer is null)
            return;

        string name = FileOrganizer.SanitizeFolderName(answer.Text);
        string target = Path.Combine(FolderPath, name);
        bool withCompanions = answer.Checked;
        if (companionCount > 0)
            _settings.MoveCompanions = withCompanions;
        if (rememberFor == PhotoRating.Pick)
            _settings.PickFolderName = name;
        else if (rememberFor == PhotoRating.Reject)
            _settings.RejectFolderName = name;

        await MoveToFolderAsync(photos, target, name, withCompanions);
    }

    internal async Task MoveToFolderAsync(List<PhotoItem> photos, string target, string name, bool withCompanions)
    {
        string source = FolderPath;
        bool targetExisted = Directory.Exists(target);
        IsLoading = true;
        List<(PhotoItem Photo, MoveResult Result)> results = await Task.Run(() =>
            photos.Select(photo =>
            {
                var group = withCompanions ? photo.Group : new FileGroup(photo.FilePath, Array.Empty<string>());
                return (photo, FileOrganizer.MoveGroup(group, target));
            }).ToList());
        IsLoading = false;

        var files = new List<(string Old, string New)>();
        int moved = 0;
        string? firstError = null;
        foreach ((PhotoItem photo, MoveResult result) in results)
        {
            if (result.NewMainPath is null)
            {
                firstError ??= $"{photo.FileName}: {result.Error}";
                continue;
            }
            moved++;
            files.Add((result.OldMainPath, result.NewMainPath));
            _ratings.NotifyMoved(result.OldMainPath, result.NewMainPath);
            RemovePhoto(photo);
        }

        if (files.Count > 0)
        {
            _ratings.RecordMove(new MoveStep(source, target, !targetExisted, files));
            FoldersChanged?.Invoke(source);
        }
        RecountAll();
        RebuildGallery();
        OnPropertyChanged(nameof(BulkActionText));

        string message = $"{FotoCount(moved)} nach „{name}“ verschoben. Strg+Z macht es rückgängig.";
        if (firstError is not null)
            message += $" {results.Count - moved} fehlgeschlagen ({firstError}).";
        ShowToast(message, "Ordner öffnen", () => _ = LoadFolderAsync(target));
    }

    private async Task UndoMoveAsync(MoveStep step)
    {
        if (_isSpeed)
            LeaveSpeed(scrollToLast: false);
        string targetName = Path.GetFileName(step.TargetFolder);
        // Im selben Ordner sofort zurück; woanders lieber nachfragen, das Verschieben kann länger her sein.
        if (!SamePath(FolderPath, step.SourceFolder) &&
            !Dialogs.Confirm(Owner, "Verschieben rückgängig machen",
                $"{FotoCount(step.Files.Count)} aus „{targetName}“ zurück nach „{Path.GetFileName(step.SourceFolder)}“ verschieben?",
                "Zurückverschieben", icon: "undo"))
            return;

        _ratings.DropMoveUndo();
        IsLoading = true;
        List<(string Old, string New, string? Error)> results = await Task.Run(() =>
        {
            var list = step.Files.Select(f => (f.Old, f.New, FileOrganizer.MoveBack(f.New, f.Old))).ToList();
            if (step.TargetCreated)
            {
                try
                {
                    if (Directory.Exists(step.TargetFolder) && !Directory.EnumerateFileSystemEntries(step.TargetFolder).Any())
                        Directory.Delete(step.TargetFolder);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Leerer Ordner bleibt eben stehen.
                }
            }
            return list;
        });
        IsLoading = false;

        foreach ((string old, string moved, string? error) in results)
        {
            if (error is null)
                _ratings.NotifyMoved(moved, old);
        }
        FoldersChanged?.Invoke(step.SourceFolder);
        if (SamePath(FolderPath, step.SourceFolder) || SamePath(FolderPath, step.TargetFolder))
            await LoadFolderAsync(step.SourceFolder);

        int failed = results.Count(r => r.Error is not null);
        string message = $"{FotoCount(results.Count - failed)} zurück verschoben.";
        if (failed > 0)
            message += $" {failed} nicht möglich ({results.First(r => r.Error is not null).Error}).";
        ShowToast(message);
    }

    private void RemovePhoto(PhotoItem photo)
    {
        _cache.Remove(ImageLoader.KeyFor(photo, ImageKind.Thumb));
        _cache.Remove(ImageLoader.KeyFor(photo, ImageKind.Preview));
        _previews.Forget(photo.FilePath);
        _byPath.Remove(photo.RatingKey);
        _all.Remove(photo);
        _selection.Remove(photo);
        _heldPreviews.Remove(photo);
        if (ReferenceEquals(_anchor, photo)) _anchor = null;
        if (ReferenceEquals(_lastViewed, photo)) _lastViewed = null;
        photo.Thumbnail = null;
        photo.Preview = null;
        photo.GalleryIndex = -1;
        photo.SequenceIndex = -1;
    }

    // ================================================================== Löschen

    private async Task DeletePhotosAsync(List<PhotoItem> photos, string title)
    {
        if (photos.Count == 0)
        {
            ShowToast("Keine Bilder zum Löschen.");
            return;
        }
        if (_isCard)
        {
            ShowToast(CardIsReadOnly);
            return;
        }

        int companions = photos.Sum(p => p.Companions.Count);
        if (_settings.ConfirmDelete)
        {
            string extra = companions > 0 ? $" (inkl. {companions} zugehöriger JPG/XMP-Dateien)" : "";
            bool ok = Dialogs.Confirm(Owner, title,
                $"{photos.Count} Bild(er){extra} in den Windows-Papierkorb verschieben?",
                "In den Papierkorb", danger: true, icon: "trash");
            if (!ok)
                return;
        }

        if (_isSpeed)
            LeaveSpeed(scrollToLast: false);

        IsLoading = true;
        List<string> files = photos.SelectMany(p => p.Group.AllFiles).ToList();
        await Task.Run(() => RecycleBinService.DeleteToRecycleBin(files));
        IsLoading = false;

        int deleted = 0;
        foreach (PhotoItem photo in photos)
        {
            if (File.Exists(photo.FilePath))
                continue;
            deleted++;
            _ratings.NotifyDeleted(photo.FilePath);
            RemovePhoto(photo);
        }

        RecountAll();
        RebuildGallery();
        ShowToast(deleted == photos.Count
            ? $"{deleted} Bild(er) in den Papierkorb verschoben."
            : $"{deleted} von {photos.Count} Bild(ern) gelöscht – einige Dateien waren gesperrt.");
    }

    // ================================================================== XMP & Lightroom

    private async Task ExportXmpAsync()
    {
        if (_isCard)
        {
            ShowToast(CardIsReadOnly);
            return;
        }
        List<PhotoItem> rated = _all.Where(p => p.IsRaw && p.Rating != PhotoRating.Unrated).ToList();
        if (rated.Count == 0)
        {
            ShowToast("Keine bewerteten RAW-Dateien für den XMP-Export.");
            return;
        }

        int stars = _settings.XmpPickRating;
        int errors = await Task.Run(() =>
        {
            int failed = 0;
            foreach (PhotoItem photo in rated)
            {
                try { XmpSidecarWriter.Write(photo.FilePath, photo.Rating, stars); }
                catch { failed++; }
            }
            return failed;
        });

        ShowToast(errors == 0
            ? $"{rated.Count} XMP-Datei(en) geschrieben (bestehende nur ergänzt)."
            : $"{rated.Count - errors} XMP-Datei(en) geschrieben, {errors} fehlgeschlagen.");
    }

    private void OpenInEditor()
    {
        _editor = EditorLauncher.Detect(_settings.EditorPath);
        RaiseEditor();
        if (_editor.Kind == EditorKind.None)
        {
            ShowToast("Lightroom wurde nicht gefunden.", "Programm wählen", OpenSettings);
            return;
        }

        List<PhotoItem> photos;
        if (_isSpeed && CurrentPhoto is not null)
            photos = new List<PhotoItem> { CurrentPhoto };
        else if (HasSelection)
            photos = SelectedInOrder();
        else if (_picks > 0)
            photos = _all.Where(p => p.Rating == PhotoRating.Pick).ToList();
        else
            photos = _filtered.ToList();

        try
        {
            string message = EditorLauncher.Open(_editor, photos.Select(p => p.FilePath).ToList(), FolderPath);
            ShowToast(message);
        }
        catch (Exception ex)
        {
            ShowToast("Konnte nicht gestartet werden: " + ex.Message, "Einstellungen", OpenSettings);
        }
    }

    private void RaiseEditor()
    {
        OnPropertyChanged(nameof(HasEditor));
        OnPropertyChanged(nameof(EditorButtonText));
        OnPropertyChanged(nameof(EditorToolTip));
    }

    // ================================================================== Einstellungen & Theme

    private void ToggleTheme()
    {
        _settings.Theme = ThemeManager.IsDark ? ThemeMode.Light : ThemeMode.Dark;
        ThemeManager.Apply(_settings.Theme, _settings.Accent);
        OnPropertyChanged(nameof(IsDarkTheme));
        SettingsStore.Save(_settings);
    }

    private void OpenSettings()
    {
        var viewModel = new SettingsViewModel(_settings, OfferUpdate);
        var window = new SettingsWindow { DataContext = viewModel, Owner = Owner };
        if (window.ShowDialog() != true)
            return; // Abbrechen: es wurde nur an einer Kopie gearbeitet

        viewModel.Commit();
        SettingsStore.Save(_settings);
        ThemeManager.Apply(_settings.Theme, _settings.Accent);
        OnPropertyChanged(nameof(IsDarkTheme));
        _cache.SetMaxBytes((long)_settings.RamCacheMb * 1024 * 1024);
        _editor = EditorLauncher.Detect(_settings.EditorPath);
        RaiseEditor();

        int oldPreview = _loader.PreviewLongSide;
        ApplyImageSizes();
        if (_loader.PreviewLongSide != oldPreview)
        {
            foreach (PhotoItem photo in _all)
            {
                _cache.Remove(ImageLoader.KeyFor(photo, ImageKind.Preview));
                photo.Preview = null;
            }
        }

        OnPropertyChanged(nameof(ShowFileNames));
        OnPropertyChanged(nameof(RowHeight));
        OnPropertyChanged(nameof(ThumbnailSize));
        OnPropertyChanged(nameof(CellWidth));
        OnPropertyChanged(nameof(CellImageHeight));
        OnPropertyChanged(nameof(TimelineHeight));
        OnPropertyChanged(nameof(TimelineSlotWidth));
        OnPropertyChanged(nameof(BulkActionText));
        SettingsApplied?.Invoke();
        DetectSeries();
        OnThumbSizeChanged();
    }

    /// <summary>Einstellungen geändert (z. B. Tastenkürzel neu laden).</summary>
    public event Action? SettingsApplied;
}
