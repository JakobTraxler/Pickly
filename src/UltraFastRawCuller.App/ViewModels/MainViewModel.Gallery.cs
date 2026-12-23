using System.IO;
using System.Windows.Input;
using UltraFastRawCuller.App.Infrastructure;
using UltraFastRawCuller.App.Models;
using UltraFastRawCuller.Core.Models;
using UltraFastRawCuller.Core.Storage;

namespace UltraFastRawCuller.App.ViewModels;

public sealed partial class MainViewModel
{
    // ================================================================== Ordner laden

    public async Task LoadFolderAsync(string folder, PhotoItem? keepFocusOn = null)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            ShowToast("Ordner nicht gefunden.");
            return;
        }

        int version = ++_loadVersion;
        if (_isSpeed)
            LeaveSpeed(scrollToLast: false);

        FolderPath = folder;
        bool card = IsOnCard(folder);
        if (_isCard != card)
        {
            _isCard = card;
            OnPropertyChanged(nameof(IsCard));
            OnPropertyChanged(nameof(IsNotCard));
            OnPropertyChanged(nameof(MoveSelectionText));
        }
        OnPropertyChanged(nameof(BulkPickHint));
        IsLoading = true;
        InfoPhoto = null;
        ReleaseFull();
        _resortPending = false;
        _loader.Reset();
        _cache.Clear();
        _heldPreviews.Clear();
        _selection.Clear();
        _anchor = null;
        _lastViewed = null;
        _ratings.ClearUndo();
        _all = new List<PhotoItem>();
        _filtered = new List<PhotoItem>();
        _byPath.Clear();
        GalleryRows.Clear();
        RecountAll();
        RaiseSelection();

        (List<FileOrganizer.ScannedFile> files, Dictionary<string, PhotoRating> ratings) = await Task.Run(() =>
        {
            List<FileOrganizer.ScannedFile> scanned = FileOrganizer.ScanFolder(folder, recursive: card && IsCardRoot(folder));
            var stored = new Dictionary<string, PhotoRating>(StringComparer.OrdinalIgnoreCase);
            foreach (string directory in scanned.Select(f => Path.GetDirectoryName(f.Path) ?? folder).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                foreach ((string key, PhotoRating rating) in _ratings.LoadFolder(directory))
                    stored[key] = rating;
            }
            return (scanned, stored);
        });

        if (version != _loadVersion)
            return; // inzwischen anderer Ordner gewählt

        var photos = new List<PhotoItem>(files.Count);
        foreach (FileOrganizer.ScannedFile file in files)
        {
            string key = card ? $"{file.Path}|{file.LastWriteUtc.Ticks}" : file.Path;
            var photo = new PhotoItem(file.Path, file.Name, file.Size, file.LastWriteUtc, file.Companions) { RatingKey = key };
            if (ratings.TryGetValue(key, out PhotoRating rating))
                photo.Rating = rating;
            photos.Add(photo);
            _byPath[key] = photo;
        }

        _all = photos;
        ApplySort();
        RecountAll();
        IsLoading = false;
        RebuildGallery();
        if (!card)
        {
            AddRecent(folder);
            _settings.LastFolder = folder;
        }
        FolderLoaded?.Invoke(folder);
        _ = ScanMetadataAsync(photos.ToList(), version);

        if (photos.Count == 0)
            ShowToast("In diesem Ordner sind keine unterstützten Bilder.");
    }

    public Task RefreshAsync() => HasFolder ? LoadFolderAsync(FolderPath) : Task.CompletedTask;

    /// <summary>Ein Ordner wurde fertig geladen (Pfad) – die Seitenleiste markiert ihn.</summary>
    public event Action<string>? FolderLoaded;

    /// <summary>In diesem Ordner sind Unterordner dazugekommen oder verschwunden.</summary>
    public event Action<string>? FoldersChanged;

    private void AddRecent(string folder)
    {
        // Unterordner eines schon gemerkten Ordners erscheinen dort zum Aufklappen, nicht als eigener Eintrag.
        if (_settings.RecentFolders.Any(p => folder.StartsWith(p.TrimEnd('\\', '/') + "\\", StringComparison.OrdinalIgnoreCase)))
            return;

        _settings.RecentFolders.RemoveAll(p => SamePath(p, folder));
        _settings.RecentFolders.Insert(0, folder);
        if (_settings.RecentFolders.Count > 6)
            _settings.RecentFolders.RemoveRange(6, _settings.RecentFolders.Count - 6);

        Recents.Clear();
        foreach (string path in _settings.RecentFolders)
            Recents.Add(new FolderEntry(path));
        OnPropertyChanged(nameof(IsCurrentFavorite));
    }

    public void ToggleFavorite(string? folder)
    {
        folder ??= FolderPath;
        if (string.IsNullOrEmpty(folder))
            return;

        FolderEntry? existing = Favorites.FirstOrDefault(f => SamePath(f.Path, folder));
        if (existing is not null)
        {
            Favorites.Remove(existing);
            _settings.Favorites.RemoveAll(p => SamePath(p, folder));
        }
        else
        {
            Favorites.Add(new FolderEntry(folder));
            _settings.Favorites.Add(folder);
        }
        OnPropertyChanged(nameof(IsCurrentFavorite));
    }

    public bool IsFavorite(string folder) => Favorites.Any(f => SamePath(f.Path, folder));

    public void RemoveRecent(string folder)
    {
        _settings.RecentFolders.RemoveAll(p => SamePath(p, folder));
        FolderEntry? entry = Recents.FirstOrDefault(r => SamePath(r.Path, folder));
        if (entry is not null)
            Recents.Remove(entry);
    }

    // ================================================================== Sortieren & Filtern

    private void ApplySort()
    {
        Comparison<PhotoItem> comparison = _sortMode switch
        {
            PhotoSortMode.DateModified => static (a, b) =>
            {
                int c = a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc);
                return c != 0 ? c : string.Compare(a.FileName, b.FileName, StringComparison.OrdinalIgnoreCase);
            },
            PhotoSortMode.CaptureTime => static (a, b) =>
            {
                int c = (a.Meta?.CaptureTime ?? a.LastWriteTimeUtc.ToLocalTime()).CompareTo(b.Meta?.CaptureTime ?? b.LastWriteTimeUtc.ToLocalTime());
                return c != 0 ? c : NaturalCompare(a.FileName, b.FileName);
            },
            PhotoSortMode.FileSize => static (a, b) => b.FileSizeBytes.CompareTo(a.FileSizeBytes),
            _ => static (a, b) => NaturalCompare(a.FileName, b.FileName),
        };
        _all.Sort(comparison);
    }

    /// <summary>„IMG_9.jpg“ vor „IMG_10.jpg“.</summary>
    private static int NaturalCompare(string a, string b)
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
            {
                int si = i, sj = j;
                while (i < a.Length && char.IsDigit(a[i])) i++;
                while (j < b.Length && char.IsDigit(b[j])) j++;
                ReadOnlySpan<char> na = a.AsSpan(si, i - si).TrimStart('0');
                ReadOnlySpan<char> nb = b.AsSpan(sj, j - sj).TrimStart('0');
                if (na.Length != nb.Length)
                    return na.Length.CompareTo(nb.Length);
                int cmp = na.CompareTo(nb, StringComparison.Ordinal);
                if (cmp != 0)
                    return cmp;
            }
            else
            {
                int cmp = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
                if (cmp != 0)
                    return cmp;
                i++;
                j++;
            }
        }
        return (a.Length - i).CompareTo(b.Length - j);
    }

    private bool Matches(PhotoItem photo) => _filter switch
    {
        PhotoFilter.Pick => photo.Rating == PhotoRating.Pick,
        PhotoFilter.Reject => photo.Rating == PhotoRating.Reject,
        PhotoFilter.Maybe => photo.Rating == PhotoRating.Maybe,
        PhotoFilter.Unrated => photo.Rating == PhotoRating.Unrated,
        _ => true,
    };

    public void SetColumnCount(int columns)
    {
        columns = Math.Max(1, columns);
        if (_columns == columns)
            return;
        _columns = columns;
        RebuildRows();
    }

    public int ColumnCount => _columns;

    /// <summary>Filter neu anwenden und Zeilen aufbauen.</summary>
    private void RebuildGallery()
    {
        foreach (PhotoItem photo in _filtered)
            photo.GalleryIndex = -1;

        _filtered = _all.Where(Matches).ToList();
        for (int i = 0; i < _filtered.Count; i++)
            _filtered[i].GalleryIndex = i;

        // Ausgewählte, die herausgefiltert wurden, abwählen.
        foreach (PhotoItem hidden in _selection.Where(p => p.GalleryIndex < 0).ToList())
        {
            hidden.IsSelected = false;
            _selection.Remove(hidden);
        }
        RaiseSelection();

        RebuildRows();
        OnPropertyChanged(nameof(ShowNoMatches));
        OnPropertyChanged(nameof(VisibleCount));
    }

    public int VisibleCount => _filtered.Count;

    private void RebuildRows()
    {
        int cols = Math.Max(1, _columns);
        var rows = new List<GalleryRow>((_filtered.Count + cols - 1) / cols);
        for (int i = 0; i < _filtered.Count; i += cols)
            rows.Add(new GalleryRow(_filtered.GetRange(i, Math.Min(cols, _filtered.Count - i))));

        GalleryRows.Clear();
        foreach (GalleryRow row in rows)
            GalleryRows.Add(row);

        GalleryLayoutChanged?.Invoke();
    }

    /// <summary>Die Übersicht soll ihre sichtbaren Zeilen neu melden (nach Neuaufbau).</summary>
    public event Action? GalleryLayoutChanged;

    /// <summary>Von der Ansicht gemeldet: sichtbarer Zeilenbereich.</summary>
    public void SetVisibleRows(int firstRow, int lastRow)
    {
        int cols = Math.Max(1, _columns);
        _visFirst = Math.Max(0, firstRow * cols);
        _visLast = Math.Min(_filtered.Count - 1, (lastRow + 1) * cols - 1);
        RequestVisibleThumbnails();
    }

    private void RequestVisibleThumbnails()
    {
        if (_isSpeed || _visFirst < 0 || _filtered.Count == 0)
            return;

        int cols = Math.Max(1, _columns);
        int from = Math.Max(0, _visFirst - cols * 2);
        int to = Math.Min(_filtered.Count - 1, _visLast + cols * 4);
        for (int i = from; i <= to; i++)
            _loader.Request(_filtered[i], ImageKind.Thumb);
    }

    public int IndexInGallery(PhotoItem photo) => photo.GalleryIndex;

    // ================================================================== Auswahl

    /// <summary>Klick in der Übersicht: normal = nur dieses, Strg = umschalten, Umschalt = Bereich.</summary>
    public void GalleryClick(PhotoItem photo, ModifierKeys modifiers)
    {
        bool ctrl = (modifiers & ModifierKeys.Control) != 0;
        bool shift = (modifiers & ModifierKeys.Shift) != 0;

        if (shift && _anchor is not null && _anchor.GalleryIndex >= 0)
        {
            if (!ctrl)
                ClearSelectionInternal();
            int a = _anchor.GalleryIndex, b = photo.GalleryIndex;
            for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++)
                SelectInternal(_filtered[i], true);
        }
        else if (ctrl)
        {
            SelectInternal(photo, !photo.IsSelected);
            _anchor = photo;
        }
        else
        {
            ClearSelectionInternal();
            SelectInternal(photo, true);
            _anchor = photo;
        }
        RaiseSelection();
    }

    /// <summary>Rechtsklick: wenn das Bild nicht ausgewählt ist, wird es zur einzigen Auswahl.</summary>
    public void EnsureSelectedForContext(PhotoItem photo)
    {
        if (photo.IsSelected)
            return;
        ClearSelectionInternal();
        SelectInternal(photo, true);
        _anchor = photo;
        RaiseSelection();
    }

    /// <summary>Pfeiltasten in der Übersicht.</summary>
    public void MoveCursor(int dx, int dy, bool extend)
    {
        if (_filtered.Count == 0)
            return;

        int cols = Math.Max(1, _columns);
        int current = _anchor?.GalleryIndex ?? -1;
        int target = current < 0 ? 0 : Math.Clamp(current + dx + dy * cols, 0, _filtered.Count - 1);
        PhotoItem photo = _filtered[target];

        if (extend && _anchor is not null)
        {
            SelectInternal(photo, true);
            _anchor = photo;
        }
        else
        {
            ClearSelectionInternal();
            SelectInternal(photo, true);
            _anchor = photo;
        }
        RaiseSelection();
        ScrollIntoViewRequested?.Invoke(photo);
    }

    public void SelectAll()
    {
        foreach (PhotoItem photo in _filtered)
            SelectInternal(photo, true);
        RaiseSelection();
    }

    public void ClearSelection()
    {
        ClearSelectionInternal();
        RaiseSelection();
    }

    private void SelectInternal(PhotoItem photo, bool selected)
    {
        photo.IsSelected = selected;
        if (selected)
            _selection.Add(photo);
        else
            _selection.Remove(photo);
    }

    private void ClearSelectionInternal()
    {
        foreach (PhotoItem photo in _selection)
            photo.IsSelected = false;
        _selection.Clear();
    }

    /// <summary>Ausgewählte in Anzeigereihenfolge.</summary>
    private List<PhotoItem> SelectedInOrder() =>
        _selection.OrderBy(p => p.GalleryIndex < 0 ? int.MaxValue : p.GalleryIndex).ToList();

    // ================================================================== Bewerten in der Übersicht

    public void RateSelection(PhotoRating rating)
    {
        List<PhotoItem> targets = SelectedInOrder();
        if (targets.Count == 0)
            return;

        var changes = new List<RatingChange>();
        foreach (PhotoItem photo in targets)
        {
            if (photo.Rating == rating)
                continue;
            changes.Add(new RatingChange(photo.RatingKey, photo.Rating, rating));
            SetRatingDirect(photo, rating);
        }
        _ratings.Apply(changes);
        RaiseCounts();

        if (changes.Count > 0)
        {
            string what = rating switch
            {
                PhotoRating.Pick => "als „Passt“ markiert",
                PhotoRating.Reject => "als „Raus“ markiert",
                PhotoRating.Maybe => "als „Vielleicht“ markiert",
                _ => "zurückgesetzt",
            };
            ShowToast($"{changes.Count} Bild(er) {what}.", "Rückgängig", Undo);
        }

        if (_filter != PhotoFilter.All)
            RebuildGallery();
    }
}
