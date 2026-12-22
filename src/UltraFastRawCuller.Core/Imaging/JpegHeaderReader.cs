namespace UltraFastRawCuller.Core.Imaging;

/// <summary>Größe, Typ und EXIF-Orientierung eines JPEG-Datenstroms.</summary>
public readonly record struct JpegHeader(int Width, int Height, bool IsLossless, int Orientation)
{
    public int LongSide => Math.Max(Width, Height);
}

/// <summary>
/// Liest nur die Marker-Köpfe eines JPEGs (SOF + optional EXIF-Orientierung), ohne zu dekodieren.
/// </summary>
internal static class JpegHeaderReader
{
    public static bool TryRead(IByteReader reader, long offset, long maxLength, out JpegHeader header)
    {
        header = default;
        long end = Math.Min(reader.Length, offset + Math.Max(4, maxLength));

        Span<byte> two = stackalloc byte[2];
        Span<byte> sof = stackalloc byte[5];
        Span<byte> exif = stackalloc byte[6];
        if (!reader.Read(offset, two) || two[0] != 0xFF || two[1] != 0xD8)
            return false;

        int orientation = 0;
        long pos = offset + 2;

        for (int guard = 0; guard < 256 && pos + 4 <= end; guard++)
        {
            if (!reader.Read(pos, two))
                return false;

            if (two[0] != 0xFF)
                return false;

            byte marker = two[1];
            if (marker == 0xFF) { pos++; continue; }                    // Füllbyte
            if (marker == 0xD8 || (marker >= 0xD0 && marker <= 0xD7) || marker == 0x01) { pos += 2; continue; }
            if (marker == 0xD9 || marker == 0xDA)                        // EOI / SOS vor SOF -> ungültig
                return false;

            if (!reader.TryU16(pos + 2, true, out ushort segLength) || segLength < 2)
                return false;

            bool isSof = marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC;
            if (isSof)
            {
                if (!reader.Read(pos + 4, sof))
                    return false;

                int height = (sof[1] << 8) | sof[2];
                int width = (sof[3] << 8) | sof[4];
                bool lossless = marker is 0xC3 or 0xC7 or 0xCB or 0xCF;
                if (width <= 0 || height <= 0)
                    return false;

                header = new JpegHeader(width, height, lossless, orientation);
                return true;
            }

            if (marker == 0xE1 && orientation == 0 && segLength > 14)
            {
                // APP1 "Exif\0\0" + TIFF-Block
                if (reader.Read(pos + 4, exif) &&
                    exif[0] == (byte)'E' && exif[1] == (byte)'x' && exif[2] == (byte)'i' && exif[3] == (byte)'f')
                {
                    var tiff = new SubByteReader(reader, pos + 10, segLength - 8);
                    orientation = TiffParser.ReadOrientation(tiff);
                }
            }

            pos += 2 + segLength;
        }

        return false;
    }
}
