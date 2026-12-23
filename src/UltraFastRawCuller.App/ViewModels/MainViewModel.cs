using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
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

public sealed partial class MainViewModel : ObservableObject
{

    private readonly AppSettings _settings;
    private readonly RatingService _ratings;
    private readonly ImageLoader _loader;
    private readonly ImageCache _cache;
    private readonly RawPreviewService _previews;
    private readonly DispatcherTimer _toastTimer;

    // Daten
    private List<PhotoItem> _all = new();
    private List<PhotoItem> _filtered = new();
    private readonly Dictionary<string, PhotoItem> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<PhotoItem> _selection = new();
    private PhotoItem? _anchor;
    private int _loadVersion;

    // Übersicht
    private PhotoFilter _filter = PhotoFilter.All;
    private PhotoSortMode _sortMode;
    private int _columns = 4;
    private volatile int _visFirst = -1;
    private volatile int _visLast = -1;

    // Speed-Modus
    private volatile bool _isSpeed;
    private volatile int _focus;
    private volatile int _slotCount = 4;   // kommende Bilder in der Timeline
    private volatile int _pastSlots = 4;   // vergangene Bilder (gleich viele -> aktuelles Bild mittig)
    private List<PhotoItem> _sequence = new();
    private readonly HashSet<PhotoItem> _heldPreviews = new();
    private bool _isDone;
    private PhotoItem? _currentPhoto;
    private PhotoItem? _lastViewed;
    private double _zoom = 1.0;

    // Zähler
    private int _picks, _rejects, _maybes, _unrated;

    // Sonstiges
    private string _folderPath = "";
    private bool _isLoading;
    private string? _toastMessage;
    private string? _toastActionText;
    private Action? _toastAction;
    private bool _isToastVisible;
    private EditorInfo _editor;

    public MainViewModel(AppSettings settings, RatingService ratings, ImageLoader loader, ImageCache cache, RawPreviewService previews)
    {
        _settings = settings;
        _ratings = ratings;
        _loader = loader;
        _cache = cache;
        _previews = previews;
        _sortMode = Enum.TryParse(settings.SortMode, out PhotoSortMode sort) ? sort : PhotoSortMode.FileName;
        _editor = EditorLauncher.Detect(settings.EditorPath);

        _loader.Scorer = Score;
        _loader.LoadFailed += (file, message) =>
            ShowToast($"Bild konnte nicht geladen werden ({file}): {message} – Details in %LocalAppData%\\Pickly\\load-errors.log");
        ApplyImageSizes();

        foreach (string path in settings.Favorites)
            Favorites.Add(new FolderEntry(path));
        foreach (string path in settings.RecentFolders)
            Recents.Add(new FolderEntry(path));

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _toastTimer.Tick += (_, _) => HideToast();

        InitializeCommands();
    }

    // ================================================================== Eigenschaften

    public ObservableCollection<GalleryRow> GalleryRows { get; } = new();
    public ObservableCollection<TimelineSlot> TimelineSlots { get; } = new();
    public ObservableCollection<FolderEntry> Favorites { get; } = new();
    public ObservableCollection<FolderEntry> Recents { get; } = new();

    public AppSettings Settings => _settings;
#if AUTOMATION
    internal IReadOnlyList<PhotoItem> AllPhotos => _all;
#endif

    public string FolderPath
    {
        get => _folderPath;
        private set
        {
            if (Set(ref _folderPath, value))
            {
                OnPropertyChanged(nameof(FolderName));
                OnPropertyChanged(nameof(HasFolder));
                OnPropertyChanged(nameof(IsCurrentFavorite));
            }
        }
    }

    public string FolderName
    {
        get
        {
            if (string.IsNullOrEmpty(_folderPath))
                return "Kein Ordner geöffnet";
            string name = Path.GetFileName(_folderPath.TrimEnd('\\', '/'));
            return string.IsNullOrEmpty(name) ? _folderPath : name;
        }
    }

    public bool HasFolder => !string.IsNullOrEmpty(_folderPath);
    public bool HasPhotos => _all.Count > 0;
    public bool ShowEmptyState => !HasPhotos && !IsLoading;
    public bool ShowNoMatches => HasPhotos && _filtered.Count == 0;

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (Set(ref _isLoading, value))
                OnPropertyChanged(nameof(ShowEmptyState));
        }
    }

    public bool IsCurrentFavorite => HasFolder && Favorites.Any(f => SamePath(f.Path, _folderPath));

    public PhotoFilter Filter
    {
        get => _filter;
        set
        {
            if (Set(ref _filter, value))
            {
                RebuildGallery();
                OnPropertyChanged(nameof(FilterAll));
                OnPropertyChanged(nameof(FilterPick));
                OnPropertyChanged(nameof(FilterReject));
                OnPropertyChanged(nameof(FilterMaybe));
                OnPropertyChanged(nameof(FilterUnrated));
                OnPropertyChanged(nameof(BulkActionText));
                OnPropertyChanged(nameof(ShowBulkPick));
                OnPropertyChanged(nameof(ShowBulkReject));
            }
        }
    }

    // RadioButton-Bindungen der Filterkarten
    public bool FilterAll { get => _filter == PhotoFilter.All; set { if (value) Filter = PhotoFilter.All; } }
    public bool FilterPick { get => _filter == PhotoFilter.Pick; set { if (value) Filter = PhotoFilter.Pick; } }
    public bool FilterReject { get => _filter == PhotoFilter.Reject; set { if (value) Filter = PhotoFilter.Reject; } }
    public bool FilterMaybe { get => _filter == PhotoFilter.Maybe; set { if (value) Filter = PhotoFilter.Maybe; } }
    public bool FilterUnrated { get => _filter == PhotoFilter.Unrated; set { if (value) Filter = PhotoFilter.Unrated; } }

    public PhotoSortMode SortMode
    {
        get => _sortMode;
        set
        {
            if (Set(ref _sortMode, value))
            {
                _settings.SortMode = value.ToString();
                ApplySort();
                RebuildGallery();
            }
        }
    }

    public IReadOnlyList<SortOption> SortOptions { get; } = new[]
    {
        new SortOption("Dateiname", PhotoSortMode.FileName),
        new SortOption("Aufnahmezeit", PhotoSortMode.CaptureTime),
        new SortOption("Änderungsdatum", PhotoSortMode.DateModified),
        new SortOption("Dateigröße", PhotoSortMode.FileSize),
    };

    public int ThumbnailSize
    {
        get => _settings.ThumbnailSize;
        set
        {
            int clamped = Math.Clamp(value, 120, 1000);
            if (_settings.ThumbnailSize == clamped)
                return;
            _settings.ThumbnailSize = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(CellWidth));
            OnPropertyChanged(nameof(CellImageHeight));
            OnPropertyChanged(nameof(RowHeight));
            OnThumbSizeChanged();
        }
    }

    public double CellWidth => _settings.ThumbnailSize;
    public double CellImageHeight => Math.Round(_settings.ThumbnailSize * 2.0 / 3.0);
    public double CellOuterWidth => CellWidth + 12;
    public double RowHeight => CellImageHeight + (ShowFileNames ? 34 : 8) + 12;
    public bool ShowFileNames => _settings.ShowFileNames;

    public int TimelineHeight
    {
        get => _settings.TimelineHeight;
        set
        {
            int clamped = Math.Clamp(value, 60, 400);
            if (_settings.TimelineHeight == clamped)
                return;
            _settings.TimelineHeight = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TimelineSlotWidth));
            OnThumbSizeChanged();
        }
    }

    public double TimelineSlotWidth => Math.Round(_settings.TimelineHeight * 1.5);

    // Zähler
    public int TotalCount => _all.Count;
    public int PickCount => _picks;
    public int RejectCount => _rejects;
    public int MaybeCount => _maybes;
    public bool HasMaybes => _maybes > 0;
    public int UnratedCount => _unrated;
    /// <summary>Endgültig entschieden (Vielleicht zählt als noch offen).</summary>
    public int RatedCount => _picks + _rejects;
    public double ProgressPercent => _all.Count == 0 ? 0 : 100.0 * RatedCount / _all.Count;
    public string ProgressText => _all.Count == 0 ? "" : _maybes > 0
        ? $"{RatedCount} von {_all.Count} entschieden · {_maybes} vielleicht"
        : $"{RatedCount} von {_all.Count} bewertet";
    public int SelectedCount => _selection.Count;
    public bool HasSelection => _selection.Count > 0;
    public string SelectionText => _selection.Count == 1 ? "1 Bild ausgewählt" : $"{_selection.Count} Bilder ausgewählt";

    public bool ShowBulkPick => _filter == PhotoFilter.Pick && _picks > 0;
    public bool ShowBulkReject => _filter == PhotoFilter.Reject && _rejects > 0 && !_isCard;
    public string BulkPickHint => _isCard
        ? "Fertig gesichtet? Kopiere nur die guten Bilder auf den PC. Die Speicherkarte bleibt unverändert."
        : "Fertig aussortiert? Verschiebe alle passenden Bilder samt JPG und XMP in einen Unterordner. Strg+Z holt sie zurück.";
    public string BulkActionText => _filter switch
    {
        PhotoFilter.Pick when _isCard => $"{FotoCount(_picks)} auf den PC kopieren",
        PhotoFilter.Pick => $"{FotoCount(_picks)} nach „{_settings.PickFolderName}“ verschieben",
        PhotoFilter.Reject => $"{FotoCount(_rejects)} nach „{_settings.RejectFolderName}“ verschieben",
        _ => "",
    };

    public static string FotoCount(int n) => n == 1 ? "1 Foto" : $"{n} Fotos";

    // Speed-Modus
    public bool IsSpeedMode => _isSpeed;
    public bool IsGalleryMode => !_isSpeed;

    public PhotoItem? CurrentPhoto
    {
        get => _currentPhoto;
        private set
        {
            if (ReferenceEquals(_currentPhoto, value))
                return;
            _currentPhoto = value;
            OnPropertyChanged();
            UpdateInfoPhoto();
        }
    }

    public string PositionText => _sequence.Count == 0 ? "" : $"{Math.Min(_focus + 1, _sequence.Count)} / {_sequence.Count}";

    public bool IsDone
    {
        get => _isDone;
        private set => Set(ref _isDone, value);
    }

    public double ZoomFactor
    {
        get => _zoom;
        set
        {
            if (!Set(ref _zoom, Math.Clamp(value, 1.0, 8.0)))
                return;
            if (_zoom > 1.0)
                _ = RequestFullAsync();
            else
                HideFull();
        }
    }

    public bool IsDarkTheme => ThemeManager.IsDark;

    // Lightroom
    public bool HasEditor => _editor.Kind != EditorKind.None;
    public string EditorButtonText => _editor.Kind switch
    {
        EditorKind.LightroomDesktop or EditorKind.LightroomClassic => "In Lightroom öffnen",
        EditorKind.Custom => $"In {_editor.DisplayName} öffnen",
        _ => "In Lightroom öffnen",
    };
    public string EditorToolTip => _editor.Kind == EditorKind.None
        ? "Lightroom wurde nicht gefunden – in den Einstellungen auswählen"
        : $"{_editor.DisplayName}: {_editor.Path}\nÜbergibt die Auswahl, sonst alle „Passt“-Bilder, sonst den Ordner.";

    // Toast
    public string? ToastMessage { get => _toastMessage; private set => Set(ref _toastMessage, value); }
    public string? ToastActionText { get => _toastActionText; private set => Set(ref _toastActionText, value); }
    public bool HasToastAction => _toastAction is not null;
    public bool IsToastVisible { get => _isToastVisible; private set => Set(ref _isToastVisible, value); }

    /// <summary>Kurzes Aufblinken im Speed-Modus nach einer Bewertung.</summary>
    public event Action<PhotoRating>? RatingFlash;

    /// <summary>Die Übersicht soll zu diesem Foto scrollen.</summary>
    public event Action<PhotoItem>? ScrollIntoViewRequested;

    // ================================================================== Lade-Prioritäten

    /// <summary>Priorität für einen Ladeauftrag (Worker-Thread!). Kleiner = wichtiger, null = verwerfen.</summary>
    private int? Score(PhotoItem photo, ImageKind kind)
    {
        if (_isSpeed)
        {
            int seq = photo.SequenceIndex;
            if (seq < 0)
                return null;
            int d = seq - _focus;

            if (kind == ImageKind.Preview)
            {
                if (_isCompare && photo.SeriesId == _compareSeries) return 0;
                if (d == 0) return 0;
                if (d > 0 && d <= _settings.PreloadAhead) return 2 * d;
                if (d < 0 && -d <= _settings.PreloadBack) return 3 + 4 * -d;
                return null;
            }

            if (d >= -_pastSlots - 1 && d <= _slotCount + 2)
                return 1 + 2 * Math.Abs(d);
            return null;
        }

        if (kind == ImageKind.Preview)
            return null;

        int g = photo.GalleryIndex;
        int first = _visFirst, last = _visLast;
        if (g < 0 || first < 0)
            return null;
        if (g >= first && g <= last)
            return 100 + (g - first);

        int cols = Math.Max(1, _columns);
        if (g >= first - cols * 2 && g < first)
            return 2000 + (first - g);
        if (g > last && g <= last + cols * 4)
            return 1000 + (g - last);
        return null;
    }

    private void ApplyImageSizes()
    {
        double dpi = 1.0;
        try
        {
            if (Application.Current?.MainWindow is { } window)
                dpi = System.Windows.Media.VisualTreeHelper.GetDpi(window).DpiScaleX;
        }
        catch
        {
            // Standard-DPI.
        }

        double thumbBox = Math.Max(_settings.ThumbnailSize, _settings.TimelineHeight * 1.5);
        _loader.ThumbLongSide = (int)Math.Clamp(Math.Round(thumbBox * dpi / 40.0) * 40, 200, 1600);

        double screenLong = Math.Max(SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight) * dpi;
        _loader.PreviewLongSide = _settings.PreviewSize.ToLongSide(screenLong);
    }

    private void OnThumbSizeChanged()
    {
        int before = _loader.ThumbLongSide;
        ApplyImageSizes();
        if (_loader.ThumbLongSide <= before)
            return; // kleiner reicht das vorhandene Bild

        // Größere Thumbnails nötig: Die alten bleiben sichtbar, bis die schärferen geladen sind
        // (der Lader erkennt zu kleine Bilder selbst). Angefordert werden nur die sichtbaren.
        RequestVisibleThumbnails();
        if (_isSpeed)
            UpdateSpeedWindow();
    }

    public void NotifyDpiChanged() => OnThumbSizeChanged();

    // ================================================================== Hilfen

    private static bool SamePath(string a, string b) =>
        string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    private Window? Owner => Application.Current?.MainWindow;

    public void ShowToast(string message, string? actionText = null, Action? action = null)
    {
        ToastMessage = message;
        _toastAction = action;
        ToastActionText = actionText;
        OnPropertyChanged(nameof(HasToastAction));
        IsToastVisible = true;
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(action is null ? 4 : 8);
        _toastTimer.Start();
    }

    private void HideToast()
    {
        _toastTimer.Stop();
        IsToastVisible = false;
    }

    private void RunToastAction()
    {
        Action? action = _toastAction;
        HideToast();
        action?.Invoke();
    }

    private void RaiseCounts()
    {
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(PickCount));
        OnPropertyChanged(nameof(RejectCount));
        OnPropertyChanged(nameof(MaybeCount));
        OnPropertyChanged(nameof(HasMaybes));
        OnPropertyChanged(nameof(UnratedCount));
        OnPropertyChanged(nameof(RatedCount));
        OnPropertyChanged(nameof(ProgressPercent));
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(ShowBulkPick));
        OnPropertyChanged(nameof(ShowBulkReject));
        OnPropertyChanged(nameof(BulkActionText));
        OnPropertyChanged(nameof(HasPhotos));
        OnPropertyChanged(nameof(IsInfoVisible));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowNoMatches));
    }

    private void RecountAll()
    {
        _picks = _rejects = _maybes = _unrated = 0;
        foreach (PhotoItem photo in _all)
            Count(photo.Rating, +1);
        RaiseCounts();
    }

    private void Count(PhotoRating rating, int delta)
    {
        switch (rating)
        {
            case PhotoRating.Pick: _picks += delta; break;
            case PhotoRating.Reject: _rejects += delta; break;
            case PhotoRating.Maybe: _maybes += delta; break;
            default: _unrated += delta; break;
        }
    }

    /// <summary>Bewertung setzen (inkl. Zähler), ohne Undo-Eintrag.</summary>
    private void SetRatingDirect(PhotoItem photo, PhotoRating rating)
    {
        if (photo.Rating == rating)
            return;
        Count(photo.Rating, -1);
        Count(rating, +1);
        photo.Rating = rating;
    }

    private void RaiseSelection()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectionText));
        UpdateInfoPhoto();
    }
}
