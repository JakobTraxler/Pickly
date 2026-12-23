namespace UltraFastRawCuller.Core.Imaging;

/// <summary>Ein gültiges eingebettetes JPEG mit bekannter Größe.</summary>
public readonly record struct EmbeddedJpeg(long Offset, long Length, int Width, int Height)
{
    public int LongSide => Math.Max(Width, Height);
}

/// <summary>Alle eingebetteten Vorschauen einer RAW-Datei plus Orientierung.</summary>
public sealed class EmbeddedPreviewInfo
{
    public required IReadOnlyList<EmbeddedJpeg> Jpegs { get; init; }

    /// <summary>EXIF-Orientierung 1–8 (0 = unbekannt).</summary>
    public int Orientation { get; init; }

    public EmbeddedJpeg? Largest => Jpegs.Count == 0 ? null : Jpegs.MaxBy(j => (long)j.Width * j.Height);

    /// <summary>Kleinste Vorschau, die die Zielgröße erreicht – sonst die größte.</summary>
    public EmbeddedJpeg? Choose(int targetLongSide)
    {
        EmbeddedJpeg? best = null;
        foreach (EmbeddedJpeg j in Jpegs)
        {
            if (j.LongSide >= targetLongSide * 0.9 && (best is null || j.LongSide < best.Value.LongSide))
                best = j;
        }
        return best ?? Largest;
    }
}

/// <summary>
/// Findet die eingebetteten JPEG-Vorschauen in RAW-Dateien, ohne die RAW-Daten zu entwickeln.
/// Unterstützt TIFF-basierte Formate (ARW, CR2, NEF, DNG, PEF, SRW, ORF, RW2 …), Fujifilm RAF und Canon CR3.
/// </summary>
public static class EmbeddedJpegLocator
{
    private const long MaxJpegBytes = 96L * 1024 * 1024;

    // CR3: uuid-Box mit der PRVW-Vorschau (1620×1080) und uuid-Box mit den CMT-Metadaten.
    private static readonly byte[] Cr3PreviewUuid =
        { 0xea, 0xf4, 0x2b, 0x5e, 0x1c, 0x98, 0x4b, 0x88, 0xb9, 0xfb, 0xb7, 0xdc, 0x40, 0x6e, 0x4d, 0x16 };
    private static readonly byte[] Cr3MetaUuid =
        { 0x85, 0xc0, 0xb6, 0x87, 0x82, 0x0f, 0x11, 0xe0, 0x81, 0x11, 0xf4, 0xce, 0x46, 0x2b, 0x6a, 0x48 };

    public static EmbeddedPreviewInfo? Locate(string path)
    {
        try
        {
            using var reader = new FileByteReader(path);
            return Locate(reader);
        }
        catch
        {
            return null;
        }
    }

    internal static EmbeddedPreviewInfo? Locate(IByteReader reader)
    {
        var locations = new List<JpegLocation>();
        int orientation = 0;

        Span<byte> head = stackalloc byte[16];
        if (!reader.Read(0, head))
            return null;

        if (head.SequenceEqual("FUJIFILMCCD-RAW "u8))
        {
            if (reader.TryU32(84, true, out uint off) && reader.TryU32(88, true, out uint len))
                locations.Add(new JpegLocation(off, len));
        }
        else if (head[4] == (byte)'f' && head[5] == (byte)'t' && head[6] == (byte)'y' && head[7] == (byte)'p')
        {
            CollectIsoBmff(reader, locations, ref orientation);
        }
        else
        {
            TiffParser.Collect(reader, locations, ref orientation);
        }

        var jpegs = new List<EmbeddedJpeg>();
        var seen = new HashSet<long>();
        foreach (JpegLocation loc in locations)
        {
            if (loc.Offset <= 0 || loc.Length < 128 || loc.Length > MaxJpegBytes ||
                loc.Offset + loc.Length > reader.Length || !seen.Add(loc.Offset))
                continue;

            if (!JpegHeaderReader.TryRead(reader, loc.Offset, loc.Length, out JpegHeader header) || header.IsLossless)
                continue; // z. B. verlustfrei komprimierte RAW-Daten (CR2 IFD3, DNG) – kein Vorschaubild

            if (orientation == 0 && header.Orientation != 0)
                orientation = header.Orientation; // RAF: Orientierung steckt im JPEG selbst

            jpegs.Add(new EmbeddedJpeg(loc.Offset, loc.Length, header.Width, header.Height));
        }

        return new EmbeddedPreviewInfo { Jpegs = jpegs, Orientation = orientation };
    }

    /// <summary>Canon CR3 (ISO-Base-Media-Container).</summary>
    private static void CollectIsoBmff(IByteReader r, List<JpegLocation> found, ref int orientation)
    {
        foreach ((long start, long size, uint type, long payload) in Boxes(r, 0, r.Length))
        {
            if (type == FourCc("moov"))
            {
                foreach ((long cStart, long cSize, uint cType, long cPayload) in Boxes(r, payload, start + size))
                {
                    if (cType == FourCc("uuid") && UuidEquals(r, cPayload, Cr3MetaUuid))
                    {
                        foreach ((long mStart, long mSize, uint mType, long mPayload) in Boxes(r, cPayload + 16, cStart + cSize))
                        {
                            if (mType == FourCc("CMT1") && orientation == 0)
                                orientation = TiffParser.ReadOrientation(new SubByteReader(r, mPayload, mStart + mSize - mPayload));
                        }
                    }
                }
            }
            else if (type == FourCc("uuid") && UuidEquals(r, payload, Cr3PreviewUuid))
            {
                // Inhalt: 8 Bytes, dann Box "PRVW" mit kleinem Kopf und dem JPEG.
                long end = start + size;
                long jpegStart = FindSoi(r, payload + 16, Math.Min(end, payload + 16 + 256));
                if (jpegStart > 0)
                    found.Add(new JpegLocation(jpegStart, end - jpegStart));
            }
        }
    }

    /// <summary>Metadaten-Blöcke einer CR3-Datei (CMT1 = Kamera, CMT2 = EXIF), jeweils ein eigener TIFF-Block.</summary>
    internal static List<IByteReader> Cr3MetadataBlocks(IByteReader r)
    {
        var blocks = new List<IByteReader>();
        foreach ((long start, long size, uint type, long payload) in Boxes(r, 0, r.Length))
        {
            if (type != FourCc("moov"))
                continue;
            foreach ((long cStart, long cSize, uint cType, long cPayload) in Boxes(r, payload, start + size))
            {
                if (cType != FourCc("uuid") || !UuidEquals(r, cPayload, Cr3MetaUuid))
                    continue;
                foreach ((long mStart, long mSize, uint mType, long mPayload) in Boxes(r, cPayload + 16, cStart + cSize))
                {
                    if (mType == FourCc("CMT1") || mType == FourCc("CMT2"))
                        blocks.Add(new SubByteReader(r, mPayload, mStart + mSize - mPayload));
                }
            }
            break;
        }
        return blocks;
    }

    private static IEnumerable<(long Start, long Size, uint Type, long Payload)> Boxes(IByteReader r, long from, long to)
    {
        long pos = from;
        for (int guard = 0; guard < 4096 && pos + 8 <= to; guard++)
        {
            if (!r.TryU32(pos, true, out uint size32) || !r.TryU32(pos + 4, true, out uint type))
                yield break;

            long size = size32;
            long header = 8;
            if (size32 == 1)
            {
                if (!r.TryU64BigEndian(pos + 8, out ulong size64))
                    yield break;
                size = (long)size64;
                header = 16;
            }
            else if (size32 == 0)
            {
                size = to - pos;
            }

            if (size < header || pos + size > to)
                yield break;

            yield return (pos, size, type, pos + header);
            pos += size;
        }
    }

    private static long FindSoi(IByteReader r, long from, long to)
    {
        Span<byte> b = stackalloc byte[3];
        for (long p = from; p + 3 <= to; p++)
        {
            if (r.Read(p, b) && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
                return p;
        }
        return -1;
    }

    private static bool UuidEquals(IByteReader r, long pos, byte[] uuid)
    {
        Span<byte> b = stackalloc byte[16];
        return r.Read(pos, b) && b.SequenceEqual(uuid);
    }

    private static uint FourCc(string s) =>
        ((uint)s[0] << 24) | ((uint)s[1] << 16) | ((uint)s[2] << 8) | s[3];
}
