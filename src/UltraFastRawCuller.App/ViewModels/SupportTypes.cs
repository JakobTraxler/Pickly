using System.IO;
using UltraFastRawCuller.App.Infrastructure;
using UltraFastRawCuller.App.Models;

namespace UltraFastRawCuller.App.ViewModels;

public enum PhotoFilter
{
    All,
    Pick,
    Reject,
    Maybe,
    Unrated,
}

public enum PhotoSortMode
{
    FileName,
    CaptureTime,
    DateModified,
    FileSize,
}

public sealed record SortOption(string Name, PhotoSortMode Mode);

public sealed record Option<T>(string Name, T Value);

/// <summary>Eine Zeile im Galerie-Raster (Zeilen werden virtualisiert).</summary>
public sealed class GalleryRow
{
    public GalleryRow(IReadOnlyList<PhotoItem> items) => Items = items;
    public IReadOnlyList<PhotoItem> Items { get; }
}

/// <summary>Ein fester Platz in der Speed-Timeline. Beim Weiterschalten wird nur das Foto getauscht –
/// die Steuerelemente bleiben bestehen (kein Neuaufbau pro Tastendruck).</summary>
public sealed class TimelineSlot : ObservableObject
{
    private PhotoItem? _photo;
    private bool _isCurrent;

    public TimelineSlot(int offset) => Offset = offset;

    /// <summary>Abstand zum aktuellen Bild (-2 = vorletztes, 0 = aktuell, 1 = nächstes …).</summary>
    public int Offset { get; }

    public PhotoItem? Photo
    {
        get => _photo;
        set
        {
            if (Set(ref _photo, value))
                OnPropertyChanged(nameof(HasPhoto));
        }
    }

    public bool HasPhoto => _photo is not null;

    public bool IsCurrent
    {
        get => _isCurrent;
        set => Set(ref _isCurrent, value);
    }

    public bool IsPast => Offset < 0;
}

/// <summary>Ordner in Favoriten / Zuletzt verwendet.</summary>
public sealed class FolderEntry
{
    public FolderEntry(string path, string? displayName = null)
    {
        Path = path;
        string trimmed = path.TrimEnd('\\', '/');
        Name = System.IO.Path.GetFileName(trimmed);
        if (string.IsNullOrEmpty(Name))
            Name = trimmed;
        Name = displayName ?? Name;
        Parent = System.IO.Path.GetDirectoryName(trimmed) ?? "";
    }

    public string Path { get; }
    public string Name { get; }
    public string Parent { get; }
    public bool Exists => Directory.Exists(Path);
}
