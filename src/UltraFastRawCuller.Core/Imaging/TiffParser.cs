namespace UltraFastRawCuller.Core.Imaging;

/// <summary>Fundstelle eines eingebetteten JPEGs innerhalb einer Datei.</summary>
public readonly record struct JpegLocation(long Offset, long Length);

/// <summary>
/// Minimaler TIFF/IFD-Parser für TIFF-basierte RAW-Formate (ARW, CR2, NEF, DNG, PEF, SRW, ORF, RW2, 3FR, ERF …).
/// Sammelt alle eingebetteten JPEG-Vorschauen (IFD-Kette + SubIFDs) und die Orientierung aus IFD0.
/// </summary>
internal static class TiffParser
{
    private const int MaxIfds = 64;
    private const int MaxEntries = 1024;

    public static bool TryReadHeader(IByteReader r, out bool bigEndian, out uint firstIfd)
    {
        bigEndian = false;
        firstIfd = 0;
        Span<byte> h = stackalloc byte[4];
        if (!r.Read(0, h))
            return false;

        if (h[0] == (byte)'I' && h[1] == (byte)'I') bigEndian = false;
        else if (h[0] == (byte)'M' && h[1] == (byte)'M') bigEndian = true;
        else return false;

        // Magic: 42 (TIFF), 0x4F52/0x5352 (ORF "RO"/"RS"), 0x55 (RW2) – nicht streng prüfen.
        return r.TryU32(4, bigEndian, out firstIfd) && firstIfd >= 8 && firstIfd < r.Length;
    }

    /// <summary>Nur die Orientierung aus IFD0 (z. B. EXIF-Block eines JPEGs oder CR3-CMT1).</summary>
    public static int ReadOrientation(IByteReader r)
    {
        if (!TryReadHeader(r, out bool be, out uint ifd0))
            return 0;
        if (!r.TryU16(ifd0, be, out ushort count) || count == 0 || count > MaxEntries)
            return 0;

        for (int i = 0; i < count; i++)
        {
            long entry = ifd0 + 2 + i * 12L;
            if (!r.TryU16(entry, be, out ushort tag))
                return 0;
            if (tag == 0x0112 && r.TryU16(entry + 8, be, out ushort value))
                return value is >= 1 and <= 8 ? value : 0;
        }
        return 0;
    }

    public static void Collect(IByteReader r, List<JpegLocation> found, ref int orientation)
    {
        if (!TryReadHeader(r, out bool be, out uint ifd0))
            return;

        var visited = new HashSet<long>();
        var queue = new Queue<(long Offset, bool IsIfd0)>();
        queue.Enqueue((ifd0, true));

        while (queue.Count > 0 && visited.Count < MaxIfds)
        {
            (long ifd, bool isIfd0) = queue.Dequeue();
            if (ifd <= 0 || ifd >= r.Length || !visited.Add(ifd))
                continue;

            if (!r.TryU16(ifd, be, out ushort count) || count == 0 || count > MaxEntries)
                continue;

            long jpegOffset = 0, jpegLength = 0, stripOffset = 0, stripLength = 0;
            int compression = 0;

            for (int i = 0; i < count; i++)
            {
                long entry = ifd + 2 + i * 12L;
                if (!r.TryU16(entry, be, out ushort tag) ||
                    !r.TryU16(entry + 2, be, out ushort type) ||
                    !r.TryU32(entry + 4, be, out uint itemCount))
                {
                    break;
                }

                switch (tag)
                {
                    case 0x0112 when isIfd0 && orientation == 0:
                        if (ReadScalar(r, entry, type, be) is long o && o is >= 1 and <= 8)
                            orientation = (int)o;
                        break;

                    case 0x0103:
                        compression = (int)(ReadScalar(r, entry, type, be) ?? 0);
                        break;

                    case 0x0201: // JPEGInterchangeFormat (+ Sony/Nikon/Pentax "PreviewImageStart")
                        jpegOffset = ReadScalar(r, entry, type, be) ?? 0;
                        break;

                    case 0x0202: // JPEGInterchangeFormatLength
                        jpegLength = ReadScalar(r, entry, type, be) ?? 0;
                        break;

                    case 0x0111 when itemCount == 1: // StripOffsets (CR2 IFD0, DNG-Vorschau-IFDs)
                        stripOffset = ReadScalar(r, entry, type, be) ?? 0;
                        break;

                    case 0x0117 when itemCount == 1: // StripByteCounts
                        stripLength = ReadScalar(r, entry, type, be) ?? 0;
                        break;

                    case 0x014A: // SubIFDs
                        foreach (long sub in ReadOffsets(r, entry, type, itemCount, be))
                            queue.Enqueue((sub, false));
                        break;

                    case 0x002E when type == 7 && itemCount > 1024: // Panasonic RW2 "JpgFromRaw"
                        if (r.TryU32(entry + 8, be, out uint rw2Offset))
                            found.Add(new JpegLocation(rw2Offset, itemCount));
                        break;
                }
            }

            if (jpegOffset > 0 && jpegLength > 0)
                found.Add(new JpegLocation(jpegOffset, jpegLength));

            if ((compression == 6 || compression == 7) && stripOffset > 0 && stripLength > 0)
                found.Add(new JpegLocation(stripOffset, stripLength));

            long next = ifd + 2 + count * 12L;
            if (r.TryU32(next, be, out uint nextIfd) && nextIfd != 0)
                queue.Enqueue((nextIfd, false));
        }
    }

    /// <summary>Liest einen einzelnen SHORT/LONG-Wert eines IFD-Eintrags.</summary>
    private static long? ReadScalar(IByteReader r, long entry, ushort type, bool be)
    {
        switch (type)
        {
            case 3: // SHORT
            case 8: // SSHORT
                return r.TryU16(entry + 8, be, out ushort s) ? s : null;
            case 4:  // LONG
            case 9:  // SLONG
            case 13: // IFD
                return r.TryU32(entry + 8, be, out uint l) ? l : null;
            case 1: // BYTE
            case 7: // UNDEFINED
                Span<byte> b = stackalloc byte[1];
                return r.Read(entry + 8, b) ? b[0] : null;
            default:
                return null;
        }
    }

    private static IEnumerable<long> ReadOffsets(IByteReader r, long entry, ushort type, uint count, bool be)
    {
        if (type is not (4 or 13) || count == 0 || count > 32)
            yield break;

        long dataPos;
        if (count == 1)
        {
            dataPos = entry + 8;
        }
        else
        {
            if (!r.TryU32(entry + 8, be, out uint ptr))
                yield break;
            dataPos = ptr;
        }

        for (int i = 0; i < count; i++)
        {
            if (r.TryU32(dataPos + i * 4L, be, out uint off) && off > 0)
                yield return off;
        }
    }
}
