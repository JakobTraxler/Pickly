using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using UltraFastRawCuller.App.Models;
using UltraFastRawCuller.Core.Configuration;
using UltraFastRawCuller.Core.Imaging;

namespace UltraFastRawCuller.App.Infrastructure;

public enum ImageKind
{
    Thumb,
    Preview,
}

/// <summary>
/// Hintergrund-Lader mit dynamischen Prioritäten:
/// Die Priorität wird erst beim Abholen eines Auftrags berechnet (über <see cref="Scorer"/>) – so zählt immer
/// die aktuelle Position. Aufträge, die nicht mehr gebraucht werden (weggescrollt/weitergeklickt), werden verworfen.
/// </summary>
public sealed class ImageLoader : IDisposable
{
    private sealed class Job
    {
        public required PhotoItem Photo;
        public required ImageKind Kind;
        public required string Key;
        public required int Generation;
    }

    private readonly RawPreviewService _previews;
    private readonly ImageCache _cache;
    private readonly Dispatcher _dispatcher;
    private readonly Dictionary<string, Job> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _running = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private readonly SemaphoreSlim _signal = new(0);
    private readonly List<Thread> _workers = new();
    private volatile bool _disposed;
    private int _generation;
    private int _errorCount;

    /// <summary>Ein Bild konnte nicht geladen werden (Dateiname, Meldung) – auf dem UI-Thread.</summary>
    public event Action<string, string>? LoadFailed;

    public ImageLoader(RawPreviewService previews, ImageCache cache, Dispatcher dispatcher, int workerCount)
    {
        _previews = previews;
        _cache = cache;
        _dispatcher = dispatcher;
        _cache.Evicted += OnEvicted;

        for (int i = 0; i < Math.Max(1, workerCount); i++)
        {
            var thread = new Thread(WorkerLoop) { IsBackground = true, Name = "ImageWorker" + i };
            _workers.Add(thread);
            thread.Start();
        }
    }

    /// <summary>
    /// Liefert die aktuelle Priorität (kleiner = wichtiger) oder null, wenn der Auftrag verworfen werden soll.
    /// Wird auf Worker-Threads aufgerufen – darf nur threadsichere Werte lesen.
    /// </summary>
    public Func<PhotoItem, ImageKind, int?>? Scorer { get; set; }

    /// <summary>Lange Bildseite der Thumbnails / Vorschauen in Pixeln.</summary>
    public int ThumbLongSide { get; set; } = 360;
    public int PreviewLongSide { get; set; } = 1280;

    public static string KeyFor(PhotoItem photo, ImageKind kind) =>
        (kind == ImageKind.Thumb ? "T|" : "P|") + photo.FilePath;

    /// <summary>Bild anfordern (UI-Thread). Liegt es im Cache, wird es sofort gesetzt.</summary>
    public void Request(PhotoItem photo, ImageKind kind)
    {
        if (_disposed)
            return;
        if (kind == ImageKind.Preview && photo.Preview is not null)
            return;
        if (kind == ImageKind.Thumb && photo.Thumbnail is not null && photo.ThumbPixels >= ThumbLongSide * 0.9)
            return; // vorhandenes Thumbnail ist groß genug

        string key = KeyFor(photo, kind);
        BitmapSource? cached = _cache.Get(key);
        if (cached is not null && (kind == ImageKind.Preview || LongSide(cached) >= ThumbLongSide * 0.9))
        {
            Assign(photo, kind, cached);
            return;
        }

        lock (_gate)
        {
            if (_pending.ContainsKey(key) || _running.Contains(key))
                return;
            _pending[key] = new Job { Photo = photo, Kind = kind, Key = key, Generation = _generation };
        }
        _signal.Release();
    }

    /// <summary>Alle offenen Aufträge verwerfen (z. B. Ordnerwechsel, andere Bildgröße).</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _pending.Clear();
            _generation++;
        }
    }

    public int PendingCount
    {
        get { lock (_gate) return _pending.Count; }
    }

    private void WorkerLoop()
    {
        while (!_disposed)
        {
            _signal.Wait();
            if (_disposed)
                return;

            Job? job = TakeBestJob();
            if (job is null)
                continue;

            try
            {
                Process(job);
            }
            catch (Exception ex)
            {
                ReportError(job.Photo.FilePath, ex.GetType().Name + ": " + ex.Message, ex);
            }
            finally
            {
                lock (_gate)
                    _running.Remove(job.Key);
            }
        }
    }

    private Job? TakeBestJob()
    {
        Func<PhotoItem, ImageKind, int?>? scorer = Scorer;
        lock (_gate)
        {
            Job? best = null;
            int bestScore = int.MaxValue;
            List<string>? drop = null;

            foreach (Job job in _pending.Values)
            {
                int? score = scorer?.Invoke(job.Photo, job.Kind) ?? 0;
                if (score is null)
                {
                    (drop ??= new List<string>()).Add(job.Key);
                    continue;
                }
                if (score.Value < bestScore)
                {
                    bestScore = score.Value;
                    best = job;
                }
            }

            if (drop is not null)
            {
                foreach (string key in drop)
                    _pending.Remove(key);
            }

            if (best is not null)
            {
                _pending.Remove(best.Key);
                _running.Add(best.Key);
            }
            return best;
        }
    }

    private void Process(Job job)
    {
        int longSide = job.Kind == ImageKind.Thumb ? ThumbLongSide : PreviewLongSide;
        PhotoItem photo = job.Photo;

        PreviewJpeg? jpeg = _previews.GetPreview(photo.FilePath, longSide, photo.LastWriteTimeUtc.Ticks);
        if (jpeg is null)
        {
            ReportError(photo.FilePath, "Keine Vorschau gefunden (Datei defekt oder Format nicht unterstützt)", null);
            return;
        }
        if (job.Generation != Volatile.Read(ref _generation))
            return;

        BitmapSource? bitmap = ImageDecoder.Decode(jpeg, longSide);
        if (bitmap is null || job.Generation != Volatile.Read(ref _generation))
            return;

        _cache.Set(job.Key, bitmap, photo);
        int effective = LongSide(bitmap) >= longSide * 0.9 ? LongSide(bitmap) : longSide; // Quelle war kleiner

        DispatcherPriority priority = job.Kind == ImageKind.Preview ? DispatcherPriority.Send : DispatcherPriority.Normal;
        _dispatcher.BeginInvoke(priority, () =>
        {
            // Nur setzen, wenn das Foto noch derselben Datei entspricht (z. B. nicht verschoben).
            if (string.Equals(KeyFor(photo, job.Kind), job.Key, StringComparison.OrdinalIgnoreCase))
                Assign(photo, job.Kind, bitmap, effective);
        });
    }

    /// <summary>Fehler protokollieren (max. 200 pro Sitzung) und die Oberfläche einmal informieren.</summary>
    private void ReportError(string path, string message, Exception? ex)
    {
        int count = Interlocked.Increment(ref _errorCount);
        if (count > 200)
            return;

        try
        {
            Directory.CreateDirectory(SettingsStore.DefaultDirectory);
            string log = Path.Combine(SettingsStore.DefaultDirectory, "load-errors.log");
            if (count == 1 && File.Exists(log) && new FileInfo(log).Length > 1_000_000)
                File.Delete(log);
            File.AppendAllText(log, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {path}{Environment.NewLine}  {message}{Environment.NewLine}" +
                                    (ex is null ? "" : $"  {ex}{Environment.NewLine}") + Environment.NewLine);
        }
        catch
        {
            // Logging darf nie stören.
        }

        if (count == 1)
            _dispatcher.BeginInvoke(DispatcherPriority.Normal, () => LoadFailed?.Invoke(Path.GetFileName(path), message));
    }

    private static int LongSide(BitmapSource bitmap) => Math.Max(bitmap.PixelWidth, bitmap.PixelHeight);

    /// <param name="effectivePixels">Für Thumbnails: als wie groß das Bild gilt. Ist die Quelle kleiner als
    /// angefordert, zählt die angeforderte Größe – sonst würde endlos neu geladen.</param>
    private static void Assign(PhotoItem photo, ImageKind kind, BitmapSource bitmap, int effectivePixels = 0)
    {
        if (kind == ImageKind.Thumb)
        {
            photo.ThumbPixels = Math.Max(LongSide(bitmap), effectivePixels);
            photo.Thumbnail = bitmap;
        }
        else
        {
            photo.Preview = bitmap;
        }
    }

    private void OnEvicted(string key, BitmapSource image, object? tag)
    {
        if (tag is not PhotoItem photo)
            return;

        _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (key.StartsWith("T|", StringComparison.Ordinal) && ReferenceEquals(photo.Thumbnail, image))
            {
                photo.Thumbnail = null;
                photo.ThumbPixels = 0;
            }
            else if (key.StartsWith("P|", StringComparison.Ordinal) && ReferenceEquals(photo.Preview, image))
                photo.Preview = null;
        });
    }

    public void Dispose()
    {
        _disposed = true;
        _signal.Release(_workers.Count * 2);
        foreach (Thread worker in _workers)
            worker.Join(1500);
        _cache.Evicted -= OnEvicted;
    }
}
