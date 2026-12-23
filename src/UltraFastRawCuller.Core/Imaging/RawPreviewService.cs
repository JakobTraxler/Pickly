using System.Collections.Concurrent;
using ImageMagick;
using UltraFastRawCuller.Core.Storage;

namespace UltraFastRawCuller.Core.Imaging;

/// <summary>JPEG-Bytes einer Vorschau samt Größe und Orientierung – dekodiert wird erst in der UI-Schicht (WIC).</summary>
public sealed class PreviewJpeg
{
    public required byte[] Data { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }

    /// <summary>EXIF-Orientierung 1–8 (0/1 = keine Drehung).</summary>
    public int Orientation { get; init; }

    /// <summary>true, wenn das Bild über die langsame LibRaw-Entwicklung entstand.</summary>
    public bool FromFallback { get; init; }
}

/// <summary>
/// Liefert für jede Bilddatei ein passendes JPEG:
/// 1. RAW → größtes passendes eingebettetes JPEG (Millisekunden, keine Entwicklung)
/// 2. JPEG → Datei direkt
/// 3. sonst/kein Vorschaubild → einmalige Entwicklung via LibRaw, Ergebnis im Festplatten-Cache
/// </summary>
public sealed class RawPreviewService
{
    private const int FallbackLongSide = 2560;

    private readonly DiskPreviewCache _diskCache;
    private readonly ConcurrentDictionary<string, EmbeddedPreviewInfo> _infoCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, object> _fallbackLocks = new(StringComparer.OrdinalIgnoreCase);

    public RawPreviewService(DiskPreviewCache diskCache)
    {
        _diskCache = diskCache;
    }

    public PreviewJpeg? GetPreview(string filePath, int targetLongSide, long modifiedTicks)
    {
        try
        {
            if (FileFormats.IsRaw(filePath))
            {
                EmbeddedPreviewInfo? info = GetInfo(filePath, modifiedTicks);
                EmbeddedJpeg? jpeg = info?.Choose(targetLongSide);

                // Vorschau gut genug? (Kleine 160-px-Thumbnails reichen nur für sehr kleine Ziele.)
                if (info is not null && jpeg is { } j && (j.LongSide >= targetLongSide * 0.6 || j.LongSide >= 1000))
                {
                    byte[]? data = ReadRange(filePath, j.Offset, j.Length);
                    if (data is not null)
                    {
                        return new PreviewJpeg
                        {
                            Data = data,
                            Width = j.Width,
                            Height = j.Height,
                            Orientation = info.Orientation,
                        };
                    }
                }

                return GetFallback(filePath, modifiedTicks);
            }

            if (FileFormats.IsJpeg(filePath))
            {
                byte[] data = File.ReadAllBytes(filePath);
                if (JpegHeaderReader.TryRead(new ArrayByteReader(data), 0, data.Length, out JpegHeader h))
                {
                    return new PreviewJpeg { Data = data, Width = h.Width, Height = h.Height, Orientation = h.Orientation };
                }
            }

            return GetFallback(filePath, modifiedTicks);
        }
        catch
        {
            return null; // Defekte/nicht unterstützte Datei -> Platzhalter
        }
    }

    /// <summary>
    /// Volle Auflösung zum Beurteilen der Schärfe. Reihenfolge: große Vorschau in der Datei (viele neuere Kameras),
    /// schneller Sony-Entwickler, sonst LibRaw (mehrere Sekunden). Liefert JPEG-Bytes ODER fertige Bildpunkte.
    /// </summary>
    /// <param name="look">Kleine Kamera-Vorschau als Vorbild für Helligkeit und Farben.</param>
    public (PreviewJpeg? Jpeg, PixelImage? Pixels) GetFullResolution(string filePath, long modifiedTicks, PixelImage look)
    {
        if (FileFormats.IsJpeg(filePath))
            return (GetPreview(filePath, int.MaxValue, modifiedTicks), null);

        int orientation = 1;
        if (FileFormats.IsRaw(filePath))
        {
            EmbeddedPreviewInfo? info = GetInfo(filePath, modifiedTicks);
            orientation = info?.Orientation ?? 1;
            if (info?.Largest is { LongSide: >= 4000 })
                return (GetPreview(filePath, int.MaxValue, modifiedTicks), null);

            if (filePath.EndsWith(".arw", StringComparison.OrdinalIgnoreCase) && SonyRawDecoder.TryDecode(filePath, look) is { } sony)
                return (null, sony with { Orientation = orientation });
        }

        using var image = new MagickImage(filePath);
        image.AutoOrient();
        image.Depth = 8;
        int width = (int)image.Width, height = (int)image.Height;
        using IPixelCollection<byte> pixels = image.GetPixels();
        if (pixels.ToByteArray(PixelMapping.BGR) is not { } bgr || bgr.Length != width * height * 3)
            return (null, null);
        var result = new PixelImage(bgr, width, height);
        if (FileFormats.IsRaw(filePath))
            ToneMatch.Apply(result, look);
        return (null, result);
    }

    /// <summary>Aufnahmeinfos für die Anzeige (Größe der eingebetteten Vorschau).</summary>
    public EmbeddedPreviewInfo? GetInfo(string filePath, long modifiedTicks)
    {
        string key = filePath + "|" + modifiedTicks;
        if (_infoCache.TryGetValue(key, out EmbeddedPreviewInfo? cached))
            return cached;

        EmbeddedPreviewInfo? info = EmbeddedJpegLocator.Locate(filePath);
        if (info is not null)
        {
            if (_infoCache.Count > 50_000)
                _infoCache.Clear();
            _infoCache[key] = info;
        }
        return info;
    }

    public void Forget(string filePath)
    {
        foreach (string key in _infoCache.Keys)
        {
            if (key.StartsWith(filePath + "|", StringComparison.OrdinalIgnoreCase))
                _infoCache.TryRemove(key, out _);
        }
    }

    private PreviewJpeg? GetFallback(string filePath, long modifiedTicks)
    {
        const string tag = "fallback-v2";

        if (_diskCache.TryGet(filePath, tag, modifiedTicks, out byte[]? cached) && cached is { Length: > 0 })
            return FromJpegBytes(cached);

        object gate = _fallbackLocks.GetOrAdd(filePath, _ => new object());
        lock (gate)
        {
            // Ein zweiter Auftrag (Thumbnail + Vorschau) hat inzwischen eventuell schon entwickelt.
            if (_diskCache.TryGet(filePath, tag, modifiedTicks, out cached) && cached is { Length: > 0 })
                return FromJpegBytes(cached);

            using var image = new MagickImage(filePath);
            image.AutoOrient();
            if (image.Width > FallbackLongSide || image.Height > FallbackLongSide)
            {
                image.Resize(new MagickGeometry(FallbackLongSide, FallbackLongSide) { IgnoreAspectRatio = false, Greater = true });
            }
            image.Depth = 8;
            image.Quality = 88;
            byte[] jpeg = image.ToByteArray(MagickFormat.Jpeg);
            _diskCache.Store(filePath, tag, modifiedTicks, jpeg);
            _fallbackLocks.TryRemove(filePath, out _);
            return FromJpegBytes(jpeg);
        }
    }

    private static PreviewJpeg? FromJpegBytes(byte[] data)
    {
        if (!JpegHeaderReader.TryRead(new ArrayByteReader(data), 0, data.Length, out JpegHeader h))
            return null;
        return new PreviewJpeg { Data = data, Width = h.Width, Height = h.Height, Orientation = 1, FromFallback = true };
    }

    private static byte[]? ReadRange(string path, long offset, long length)
    {
        using var reader = new FileByteReader(path);
        if (offset < 0 || offset + length > reader.Length)
            return null;

        var buffer = new byte[length];
        return reader.Read(offset, buffer) ? buffer : null;
    }
}
