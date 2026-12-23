using System.IO;
using System.Windows.Media;
using UltraFastRawCuller.App.Infrastructure;
using UltraFastRawCuller.Core.Imaging;
using UltraFastRawCuller.Core.Models;
using UltraFastRawCuller.Core.Storage;

namespace UltraFastRawCuller.App.Models;

/// <summary>Ein Foto mit Anzeige-Zustand (Thumbnail/Vorschau), Auswahl und Bewertung.</summary>
public sealed class PhotoItem : ObservableObject
{
    private PhotoRating _rating;
    private bool _isSelected;
    private bool _isCurrent;
    private ImageSource? _thumbnail;
    private ImageSource? _preview;
    private ImageSource? _full;
    private PhotoMetadata? _meta;

    public PhotoItem(string filePath, string fileName, long fileSizeBytes, DateTime lastWriteTimeUtc, IReadOnlyList<string> companions)
    {
        FilePath = filePath;
        FileName = fileName;
        FileSizeBytes = fileSizeBytes;
        LastWriteTimeUtc = lastWriteTimeUtc;
        Companions = companions;
        Extension = Path.GetExtension(fileName).TrimStart('.').ToUpperInvariant();
        IsRaw = FileFormats.IsRaw(fileName);
        RatingKey = filePath;
    }

    /// <summary>
    /// Schlüssel für die gespeicherte Bewertung: normalerweise der Dateipfad. Auf Speicherkarten zusätzlich die
    /// Aufnahmezeit, weil die Kamera nach dem Formatieren dieselben Dateinamen neu vergeben kann.
    /// </summary>
    public string RatingKey { get; init; }

    public PhotoMetadata? Meta
    {
        get => _meta;
        set => Set(ref _meta, value);
    }

    // Serie (schnell nacheinander aufgenommen); 0 = keine
    public volatile int SeriesId;
    public int SeriesCount { get; private set; }
    public string SeriesBadge { get; private set; } = "";
    public bool HasSeries => SeriesCount > 1;

    public void SetSeries(int id, int index, int count)
    {
        if (SeriesId == id && SeriesCount == count && id == 0)
            return;
        SeriesId = id;
        SeriesCount = count;
        SeriesBadge = count > 1 ? $"{index}/{count}" : "";
        OnPropertyChanged(nameof(SeriesBadge));
        OnPropertyChanged(nameof(HasSeries));
    }

    /// <summary>Volle Auflösung – nur gesetzt, solange hineingezoomt ist.</summary>
    public ImageSource? Full
    {
        get => _full;
        set
        {
            if (Set(ref _full, value))
            {
                OnPropertyChanged(nameof(DisplayImage));
                OnPropertyChanged(nameof(IsFullLoaded));
            }
        }
    }

    public bool IsFullLoaded => _full is not null;

    public string FilePath { get; private set; }
    public string FileName { get; private set; }
    public long FileSizeBytes { get; }
    public DateTime LastWriteTimeUtc { get; }
    public IReadOnlyList<string> Companions { get; private set; }
    public string Extension { get; }
    public bool IsRaw { get; }

    /// <summary>„+JPG“ bei RAW+JPG, sonst leer.</summary>
    public string CompanionBadge
    {
        get
        {
            string? twin = Companions.Select(Path.GetExtension)
                .FirstOrDefault(e => FileFormats.IsSupported("x" + e));
            return twin is null ? "" : "+" + twin.TrimStart('.').ToUpperInvariant();
        }
    }

    /// <summary>Position in der aktuell gefilterten Übersicht (für Lade-Prioritäten, threadsicher lesbar).</summary>
    public volatile int GalleryIndex = -1;

    /// <summary>Lange Seite des geladenen Thumbnails in Pixeln (0 = keins).</summary>
    public int ThumbPixels;

    /// <summary>Position in der Speed-Modus-Reihenfolge.</summary>
    public volatile int SequenceIndex = -1;

    public FileGroup Group => new(FilePath, Companions);

    public PhotoRating Rating
    {
        get => _rating;
        set
        {
            if (Set(ref _rating, value))
                OnPropertyChanged(nameof(RatingLabel));
        }
    }

    public string RatingLabel => Rating switch
    {
        PhotoRating.Pick => "Passt",
        PhotoRating.Reject => "Raus",
        PhotoRating.Maybe => "Vielleicht",
        _ => "Unbewertet",
    };

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    /// <summary>Zuletzt im Speed-Modus angesehen (Markierung in der Übersicht).</summary>
    public bool IsCurrent
    {
        get => _isCurrent;
        set => Set(ref _isCurrent, value);
    }

    public ImageSource? Thumbnail
    {
        get => _thumbnail;
        set
        {
            if (Set(ref _thumbnail, value))
            {
                OnPropertyChanged(nameof(DisplayImage));
                OnPropertyChanged(nameof(SmallImage));
            }
        }
    }

    public ImageSource? Preview
    {
        get => _preview;
        set
        {
            if (Set(ref _preview, value))
            {
                OnPropertyChanged(nameof(DisplayImage));
                OnPropertyChanged(nameof(SmallImage));
                OnPropertyChanged(nameof(IsPreviewLoaded));
            }
        }
    }

    /// <summary>Großes Bild: Vorschau, sonst sofort das (hochskalierte) Thumbnail als Platzhalter.</summary>
    public ImageSource? DisplayImage => _full ?? _preview ?? _thumbnail;

    /// <summary>Kleines Bild für Timeline/Übersicht.</summary>
    public ImageSource? SmallImage => _thumbnail ?? _preview;

    public bool IsPreviewLoaded => _preview is not null;

    public void UpdateLocation(string newPath, IReadOnlyList<string> newCompanions)
    {
        FilePath = newPath;
        FileName = Path.GetFileName(newPath);
        Companions = newCompanions;
        OnPropertyChanged(nameof(FilePath));
        OnPropertyChanged(nameof(FileName));
        OnPropertyChanged(nameof(CompanionBadge));
    }
}
