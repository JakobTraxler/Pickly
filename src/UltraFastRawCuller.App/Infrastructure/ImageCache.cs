using System.Windows.Media.Imaging;

namespace UltraFastRawCuller.App.Infrastructure;

/// <summary>
/// LRU-Cache für dekodierte, eingefrorene Bilder – byte-genau begrenzt.
/// Wird ein Eintrag verdrängt, meldet der Cache das (damit auch die Referenz am Foto freigegeben wird
/// und der Speicher wirklich frei ist).
/// </summary>
public sealed class ImageCache
{
    private sealed class Entry
    {
        public required string Key;
        public required BitmapSource Image;
        public required long SizeBytes;
        public required object? Tag;
        public LinkedListNode<Entry>? Node;
    }

    private const long MinBytes = 128L * 1024 * 1024;

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<Entry> _lru = new();
    private readonly object _gate = new();
    private long _currentBytes;
    private long _maxBytes;

    public ImageCache(long maxBytes) => _maxBytes = Math.Max(MinBytes, maxBytes);

    /// <summary>Wird außerhalb der Sperre aufgerufen: (Schlüssel, Bild, Tag).</summary>
    public event Action<string, BitmapSource, object?>? Evicted;

    public BitmapSource? Get(string key)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out Entry? entry))
                return null;
            _lru.Remove(entry.Node!);
            _lru.AddFirst(entry.Node!);
            return entry.Image;
        }
    }

    public void Set(string key, BitmapSource image, object? tag)
    {
        List<Entry>? evicted;
        lock (_gate)
        {
            if (_entries.Remove(key, out Entry? old))
            {
                _lru.Remove(old.Node!);
                _currentBytes -= old.SizeBytes;
            }

            var entry = new Entry { Key = key, Image = image, SizeBytes = EstimateSize(image), Tag = tag };
            entry.Node = _lru.AddFirst(entry);
            _entries[key] = entry;
            _currentBytes += entry.SizeBytes;
            evicted = TrimLocked();
        }
        RaiseEvicted(evicted);
    }

    public void Remove(string key)
    {
        lock (_gate)
        {
            if (_entries.Remove(key, out Entry? old))
            {
                _lru.Remove(old.Node!);
                _currentBytes -= old.SizeBytes;
            }
        }
    }

    public void SetMaxBytes(long maxBytes)
    {
        List<Entry>? evicted;
        lock (_gate)
        {
            _maxBytes = Math.Max(MinBytes, maxBytes);
            evicted = TrimLocked();
        }
        RaiseEvicted(evicted);
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            _lru.Clear();
            _currentBytes = 0;
        }
    }

    public long CurrentBytes
    {
        get { lock (_gate) return _currentBytes; }
    }

    private List<Entry>? TrimLocked()
    {
        List<Entry>? evicted = null;
        while (_currentBytes > _maxBytes && _lru.Last is { } last)
        {
            Entry entry = last.Value;
            _lru.RemoveLast();
            _entries.Remove(entry.Key);
            _currentBytes -= entry.SizeBytes;
            (evicted ??= new List<Entry>()).Add(entry);
        }
        return evicted;
    }

    private void RaiseEvicted(List<Entry>? evicted)
    {
        if (evicted is null || Evicted is null)
            return;
        foreach (Entry entry in evicted)
            Evicted(entry.Key, entry.Image, entry.Tag);
    }

    private static long EstimateSize(BitmapSource image) =>
        (long)image.PixelWidth * image.PixelHeight * Math.Max(1, (image.Format.BitsPerPixel + 7) / 8) + 4096;
}
