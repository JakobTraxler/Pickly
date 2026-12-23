using System.ComponentModel;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using UltraFastRawCuller.App.Infrastructure;
using UltraFastRawCuller.App.Models;
using UltraFastRawCuller.Core.Imaging;
using UltraFastRawCuller.Core.Storage;

namespace UltraFastRawCuller.App.ViewModels;

/// <summary>Aufnahmedaten, Serien, Infospalte, Belichtungswarnung und volle Auflösung für die Lupe.</summary>
public sealed partial class MainViewModel
{
    private bool _resortPending;
    private PhotoItem? _infoPhoto;
    private ImageAnalysisResult? _analysis;
    private int _analysisVersion;

    // Volle Auflösung: immer nur ein Bild im Speicher (bis zu 170 MB)
    private readonly SemaphoreSlim _fullGate = new(1);
    private PhotoItem? _fullPhoto;
    private BitmapSource? _fullBitmap;
    private PhotoItem? _fullWanted;
    private string _fullStatus = "";

    public ICommand ToggleInfoCommand { get; private set; } = null!;
    public ICommand ToggleClippingCommand { get; private set; } = null!;

    private void InitializeDetailCommands()
    {
        ToggleInfoCommand = new RelayCommand(() => ShowInfoPanel = !ShowInfoPanel);
        ToggleClippingCommand = new RelayCommand(() => ShowClipping = !ShowClipping);
    }

    // ================================================================== Aufnahmedaten einlesen

    /// <summary>Liest die Aufnahmedaten aller Bilder im Hintergrund (wenige KB pro Datei).</summary>
    private async Task ScanMetadataAsync(List<PhotoItem> photos, int version)
    {
        List<(PhotoItem Photo, PhotoMetadata Meta)> found = await Task.Run(() =>
        {
            var list = new List<(PhotoItem, PhotoMetadata)>(photos.Count);
            foreach (PhotoItem photo in photos)
            {
                if (version != Volatile.Read(ref _loadVersion))
                    break;
                // „Nur online“-Dateien nicht anfassen: OneDrive würde sonst den ganzen Ordner herunterladen.
                if (!CloudFiles.IsOnlineOnly(photo.FilePath) && MetadataReader.Read(photo.FilePath) is { } meta)
                    list.Add((photo, meta));
            }
            return list;
        });
        if (version != _loadVersion)
            return;

        foreach ((PhotoItem photo, PhotoMetadata meta) in found)
            photo.Meta = meta;
        DetectSeries();

        if (_sortMode == PhotoSortMode.CaptureTime)
        {
            if (_isSpeed)
                _resortPending = true;
            else
            {
                ApplySort();
                RebuildGallery();
            }
        }
        RaiseInfo();
    }

    private void DetectSeries()
    {
        foreach (PhotoItem photo in _all)
            photo.SetSeries(0, 0, 0);
        var shots = new List<SeriesDetector.Shot>(_all.Count);
        for (int i = 0; i < _all.Count; i++)
        {
            if (_all[i].Meta is { CaptureTime: { } time } meta)
                shots.Add(new SeriesDetector.Shot(i, time, meta.Camera, _all[i].FileName));
        }
        int id = 0;
        foreach (List<int> group in SeriesDetector.Find(shots, _settings.SeriesGapSeconds + 0.05 * Math.Sign(_settings.SeriesGapSeconds)))
        {
            id++;
            for (int i = 0; i < group.Count; i++)
                _all[group[i]].SetSeries(id, i + 1, group.Count);
        }
        OnPropertyChanged(nameof(HasCurrentSeries));
    }

    /// <summary>Fehlende Aufnahmedaten eines einzelnen Bildes nachladen (z. B. Datei lag nur in der Cloud).</summary>
    private async Task EnsureMetadataAsync(PhotoItem photo)
    {
        if (photo.Meta is not null || (!photo.IsPreviewLoaded && CloudFiles.IsOnlineOnly(photo.FilePath)))
            return;
        PhotoMetadata? meta = await Task.Run(() => MetadataReader.Read(photo.FilePath));
        if (meta is null)
            return;
        photo.Meta ??= meta;
        if (ReferenceEquals(photo, _infoPhoto))
            RaiseInfo();
    }

    // ================================================================== Infospalte

    public bool ShowInfoPanel
    {
        get => _settings.ShowInfoPanel;
        set
        {
            if (_settings.ShowInfoPanel == value)
                return;
            _settings.ShowInfoPanel = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsInfoVisible));
            RefreshAnalysis();
        }
    }

    public bool IsInfoVisible => _settings.ShowInfoPanel && HasPhotos;

    public PhotoItem? InfoPhoto
    {
        get => _infoPhoto;
        private set
        {
            if (ReferenceEquals(_infoPhoto, value))
                return;
            if (_infoPhoto is not null)
                _infoPhoto.PropertyChanged -= OnInfoPhotoChanged;
            _infoPhoto = value;
            if (value is not null)
            {
                value.PropertyChanged += OnInfoPhotoChanged;
                _ = EnsureMetadataAsync(value);
            }
            Analysis = null;
            RaiseInfo();
            RefreshAnalysis();
        }
    }

    public bool HasInfoPhoto => _infoPhoto is not null;
    public string InfoFileText => _infoPhoto is null ? "" :
        $"{_infoPhoto.Extension} · {_infoPhoto.FileSizeBytes / 1024.0 / 1024.0:0.#} MB{(_infoPhoto.CompanionBadge.Length > 0 ? " · " + _infoPhoto.CompanionBadge : "")}";

    private void UpdateInfoPhoto() => InfoPhoto =
        _isCompare ? CompareItems.FirstOrDefault(c => c.IsFocused)?.Photo
        : _isSpeed ? CurrentPhoto
        : _selection.Count == 1 ? _selection.First() : null;

    private void OnInfoPhotoChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PhotoItem.IsPreviewLoaded) && _infoPhoto?.IsPreviewLoaded == true)
        {
            RefreshAnalysis();
            _ = EnsureMetadataAsync(_infoPhoto);
        }
        else if (e.PropertyName == nameof(PhotoItem.Thumbnail) && _analysis is null)
            RefreshAnalysis();
    }

    private void RaiseInfo()
    {
        OnPropertyChanged(nameof(InfoPhoto));
        OnPropertyChanged(nameof(HasInfoPhoto));
        OnPropertyChanged(nameof(InfoFileText));
        OnPropertyChanged(nameof(HasCurrentSeries));
    }

    // ================================================================== Histogramm & Belichtungswarnung

    public ImageAnalysisResult? Analysis
    {
        get => _analysis;
        private set
        {
            if (Set(ref _analysis, value))
            {
                OnPropertyChanged(nameof(HistogramBins));
                OnPropertyChanged(nameof(ClippingOverlay));
                OnPropertyChanged(nameof(ClippingText));
            }
        }
    }

    public double[][]? HistogramBins => _analysis?.Bins;
    public BitmapSource? ClippingOverlay => ShowClipping && _isSpeed ? _analysis?.Overlay : null;
    public string ClippingText => _analysis is null ? "" :
        $"Überbelichtet {_analysis.HighPercent:0.0} % · zu dunkel {_analysis.LowPercent:0.0} %";

    public bool ShowClipping
    {
        get => _settings.ShowClipping;
        set
        {
            if (_settings.ShowClipping == value)
                return;
            _settings.ShowClipping = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ClippingOverlay));
            RefreshAnalysis();
        }
    }

    private async void RefreshAnalysis()
    {
        int version = ++_analysisVersion;
        bool overlay = _isSpeed && ShowClipping;
        if (!overlay && !IsInfoVisible)
            return;
        if ((_infoPhoto?.Preview ?? _infoPhoto?.Thumbnail) is not BitmapSource source)
            return;
        try
        {
            ImageAnalysisResult result = await Task.Run(() => ImageAnalysis.Analyze(source, overlay));
            if (version == _analysisVersion)
                Analysis = result;
        }
        catch (Exception)
        {
            // Nur eine Zusatzanzeige: ohne Histogramm weiter.
        }
    }

    // ================================================================== Volle Auflösung (Lupe / Zoom)

    /// <summary>Text neben der Zoom-Anzeige.</summary>
    public string FullStatus { get => _fullStatus; private set => Set(ref _fullStatus, value); }

    /// <summary>Lange Bildseite in voller Auflösung, soweit bekannt (für 100-%-Ansicht).</summary>
    public int FullLongSide => CurrentPhoto?.Meta is { } m ? Math.Max(m.Width, m.Height) : 0;

    /// <summary>Beim Hineinzoomen das aktuelle Bild in echter Auflösung laden.</summary>
    private async Task RequestFullAsync()
    {
        if (!_isSpeed || _isCompare || CurrentPhoto is not { } photo)
            return;
        if (ReferenceEquals(_fullPhoto, photo) && _fullBitmap is not null)
        {
            photo.Full = _fullBitmap;
            FullStatus = "volle Auflösung";
            return;
        }
        if (ReferenceEquals(_fullWanted, photo) || (photo.Preview ?? photo.Thumbnail) is not BitmapSource look)
            return;

        _fullWanted = photo;
        FullStatus = "volle Auflösung lädt …";
        string path = photo.FilePath;
        long ticks = photo.LastWriteTimeUtc.Ticks;
        BitmapSource? bitmap = null;
        await _fullGate.WaitAsync();
        try
        {
            if (!ReferenceEquals(_fullWanted, photo))
                return; // inzwischen weitergeblättert
            _fullBitmap = null;
            _fullPhoto = null;
            bitmap = await Task.Run(() => LoadFull(path, ticks, look));
        }
        catch (Exception)
        {
            bitmap = null;
        }
        finally
        {
            _fullGate.Release();
        }

        if (!ReferenceEquals(_fullWanted, photo))
            return;
        _fullWanted = null;
        if (bitmap is null)
        {
            FullStatus = "nur Vorschau-Auflösung";
            return;
        }
        _fullPhoto = photo;
        _fullBitmap = bitmap;
        if (ZoomFactor > 1.0 && ReferenceEquals(CurrentPhoto, photo))
        {
            photo.Full = bitmap;
            FullStatus = "volle Auflösung";
        }
    }

    private BitmapSource? LoadFull(string path, long ticks, BitmapSource look)
    {
        var bgr = new FormatConvertedBitmap(look, PixelFormats.Bgr24, null, 0);
        int w = bgr.PixelWidth, h = bgr.PixelHeight;
        // WIC will Zeilen auf 4 Byte ausgerichtet nicht zwingend – Schrittweite genau w·3.
        var bytes = new byte[w * 3 * h];
        bgr.CopyPixels(bytes, w * 3, 0);

        (PreviewJpeg? jpeg, PixelImage? pixels) = _previews.GetFullResolution(path, ticks, new PixelImage(bytes, w, h));
        if (jpeg is not null)
            return Math.Max(jpeg.Width, jpeg.Height) > Math.Max(w, h) * 1.1 ? ImageDecoder.Decode(jpeg, 0) : null;
        if (pixels is null || Math.Max(pixels.Width, pixels.Height) <= Math.Max(w, h) * 1.1)
            return null;
        (byte[] data, int width, int height) = pixels.ToUprightBgrx();
        BitmapSource bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, data, width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Zurück zur normalen Ansicht: Das große Bild bleibt für erneutes Zoomen im Speicher.</summary>
    private void HideFull()
    {
        if (_fullPhoto is not null)
            _fullPhoto.Full = null;
        FullStatus = "";
    }

    /// <summary>Speicher freigeben (anderes Bild, Sichten beendet).</summary>
    private void ReleaseFull()
    {
        HideFull();
        _fullWanted = null;
        _fullPhoto = null;
        _fullBitmap = null;
    }
}
