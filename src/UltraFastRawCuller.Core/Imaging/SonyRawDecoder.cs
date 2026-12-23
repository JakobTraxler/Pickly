using System.Runtime.InteropServices;

namespace UltraFastRawCuller.Core.Imaging;

/// <summary>
/// Schnelle Entwicklung unkomprimierter Sony-ARW-Dateien in voller Auflösung – nur zum Beurteilen der Schärfe.
/// Rund zehnmal so schnell wie LibRaw, weil nur das Nötigste gerechnet wird. Komprimierte ARWs übernimmt LibRaw.
/// </summary>
internal static class SonyRawDecoder
{
    private sealed class RawIfd
    {
        public int Width, Height, Bits, Compression, Photometric;
        public long Offset, Bytes;
        public int CropX, CropY, CropWidth, CropHeight;
        public int Black = 512;
        public double GainR = 2, GainB = 1.5;
        public byte[] Cfa = { 0, 1, 1, 2 };
    }

    public static PixelImage? TryDecode(string path, PixelImage look)
    {
        using var r = new FileByteReader(path);
        if (FindRaw(r) is not { } raw || raw.Compression != 1 || raw.Bits is not (12 or 14 or 16) || raw.Photometric != 32803 ||
            raw.Width < 16 || raw.Height < 16 || raw.Width > 20000 || raw.Height > 20000 ||
            raw.Bytes != raw.Width * 2L * raw.Height || raw.Offset + raw.Bytes > r.Length)
            return null;

        int w = raw.Width, h = raw.Height;
        var data = new ushort[w * h];
        if (!r.Read(raw.Offset, MemoryMarshal.AsBytes(data.AsSpan())))
            return null;

        // Weißabgleich und Schwarzwert direkt auf den Sensordaten.
        const int max = 16383;
        int black = raw.Black;
        var tables = new ushort[4][];
        for (int c = 0; c < 4; c++)
        {
            double gain = raw.Cfa[c] switch { 0 => raw.GainR, 2 => raw.GainB, _ => 1.0 };
            tables[c] = new ushort[max + 1];
            for (int v = 0; v <= max; v++)
                tables[c][v] = (ushort)Math.Clamp((v - black) * gain, 0, max);
        }
        Parallel.For(0, h, y =>
        {
            Span<ushort> row = data.AsSpan(y * w, w);
            ushort[] even = tables[(y & 1) * 2], odd = tables[(y & 1) * 2 + 1];
            for (int x = 0; x + 1 < w; x += 2)
            {
                row[x] = even[Math.Min((int)row[x], max)];
                row[x + 1] = odd[Math.Min((int)row[x + 1], max)];
            }
        });

        // Tonwerte an die Kamera-Vorschau angleichen.
        int x0 = Math.Max(2, raw.CropX), y0 = Math.Max(2, raw.CropY);
        int outW = Math.Min(raw.CropWidth, w - x0 - 2), outH = Math.Min(raw.CropHeight, h - y0 - 2);
        var source = new[] { new long[max + 1], new long[max + 1], new long[max + 1] }; // B, G, R
        for (int y = y0; y < y0 + outH; y += 3)
        {
            for (int x = x0; x < x0 + outW; x += 3)
                source[2 - raw.Cfa[(y & 1) * 2 + (x & 1)]][data[y * w + x]]++;
        }
        long[][] target = ToneMatch.Histograms(look);
        byte[] lutB = ToneMatch.BuildLut(source[0], target[0]);
        byte[] lutG = ToneMatch.BuildLut(source[1], target[1]);
        byte[] lutR = ToneMatch.BuildLut(source[2], target[2]);

        // Farbinterpolation nach Malvar/He/Cutler (5×5, scharf und schnell).
        var result = new byte[outW * outH * 3];
        byte[] cfa = raw.Cfa;
        Parallel.For(0, outH, oy =>
        {
            int y = y0 + oy;
            ReadOnlySpan<ushort> m2 = data.AsSpan((y - 2) * w, w), m1 = data.AsSpan((y - 1) * w, w), c0 = data.AsSpan(y * w, w),
                p1 = data.AsSpan((y + 1) * w, w), p2 = data.AsSpan((y + 2) * w, w);
            Span<byte> o = result.AsSpan(oy * outW * 3, outW * 3);
            int rowBase = (y & 1) * 2;
            for (int ox = 0; ox < outW; ox++)
            {
                int x = x0 + ox;
                int c = c0[x];
                int cross = m1[x] + p1[x] + c0[x - 1] + c0[x + 1];
                int far = m2[x] + p2[x] + c0[x - 2] + c0[x + 2];
                int diagonal = m1[x - 1] + m1[x + 1] + p1[x - 1] + p1[x + 1];
                int color = cfa[rowBase + (x & 1)];
                int red, green, blue;
                if (color == 1)
                {
                    int horizontal = (10 * c + 8 * (c0[x - 1] + c0[x + 1]) - 2 * diagonal - 2 * (c0[x - 2] + c0[x + 2]) + m2[x] + p2[x]) >> 4;
                    int vertical = (10 * c + 8 * (m1[x] + p1[x]) - 2 * diagonal - 2 * (m2[x] + p2[x]) + c0[x - 2] + c0[x + 2]) >> 4;
                    green = c;
                    bool redRow = cfa[rowBase + ((x + 1) & 1)] == 0;
                    red = redRow ? horizontal : vertical;
                    blue = redRow ? vertical : horizontal;
                }
                else
                {
                    green = (4 * c + 2 * cross - far) >> 3;
                    int other = (12 * c + 4 * diagonal - 3 * far) >> 4;
                    red = color == 0 ? c : other;
                    blue = color == 0 ? other : c;
                }
                int i = ox * 3;
                o[i] = lutB[Math.Clamp(blue, 0, max)];
                o[i + 1] = lutG[Math.Clamp(green, 0, max)];
                o[i + 2] = lutR[Math.Clamp(red, 0, max)];
            }
        });
        return new PixelImage(result, outW, outH);
    }

    private static RawIfd? FindRaw(IByteReader r)
    {
        if (!TiffParser.TryReadHeader(r, out bool be, out uint ifd0) || be || !r.TryU16(ifd0, be, out ushort count))
            return null;

        long sub = 0;
        bool sony = false;
        Span<byte> make = stackalloc byte[4];
        for (int i = 0; i < Math.Min((int)count, 200); i++)
        {
            long e = ifd0 + 2 + i * 12L;
            if (!r.TryU16(e, be, out ushort tag) || !r.TryU32(e + 4, be, out uint n) || !r.TryU32(e + 8, be, out uint value))
                return null;
            if (tag == 0x010F)
                sony = r.Read(value, make) && make.SequenceEqual("SONY"u8);
            else if (tag == 0x014A && n == 1)
                sub = value;
        }
        if (!sony || sub == 0 || !r.TryU16(sub, be, out count))
            return null;

        var raw = new RawIfd();
        for (int i = 0; i < Math.Min((int)count, 200); i++)
        {
            long e = sub + 2 + i * 12L;
            if (!r.TryU16(e, be, out ushort tag) || !r.TryU16(e + 2, be, out ushort type) || !r.TryU32(e + 4, be, out uint n) ||
                !r.TryU32(e + 8, be, out uint value))
                return null;
            int scalar = (int)(type == 3 ? value & 0xFFFF : value);
            switch (tag)
            {
                case 0x0100: raw.Width = scalar; break;
                case 0x0101: raw.Height = scalar; break;
                case 0x0102: raw.Bits = scalar; break;
                case 0x0103: raw.Compression = scalar; break;
                case 0x0106: raw.Photometric = scalar; break;
                case 0x0111 when n == 1: raw.Offset = value; break;
                case 0x0117 when n == 1: raw.Bytes = value; break;
                case 0x828E when n == 4:
                    raw.Cfa = new[] { (byte)value, (byte)(value >> 8), (byte)(value >> 16), (byte)(value >> 24) };
                    if (raw.Cfa.Any(c => c > 2))
                        return null;
                    break;
                case 0x7310 when n == 4 && r.TryU16(value, be, out ushort black): raw.Black = black; break;
                case 0x7313 when n == 4 && r.TryU16(value, be, out ushort wr) && r.TryU16(value + 2, be, out ushort wg) &&
                                 r.TryU16(value + 6, be, out ushort wb) && wg > 0 && wr > 0 && wb > 0:
                    raw.GainR = wr / (double)wg;
                    raw.GainB = wb / (double)wg;
                    break;
                case 0xC61F when n == 2 && r.TryU32(value, be, out uint cx) && r.TryU32(value + 4, be, out uint cy):
                    raw.CropX = (int)cx;
                    raw.CropY = (int)cy;
                    break;
                case 0xC620 when n == 2 && r.TryU32(value, be, out uint cw) && r.TryU32(value + 4, be, out uint ch):
                    raw.CropWidth = (int)cw;
                    raw.CropHeight = (int)ch;
                    break;
            }
        }
        if (raw.CropWidth <= 0 || raw.CropHeight <= 0)
        {
            raw.CropWidth = raw.Width;
            raw.CropHeight = raw.Height;
        }
        return raw;
    }
}
