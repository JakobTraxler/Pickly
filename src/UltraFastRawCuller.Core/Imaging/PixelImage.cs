namespace UltraFastRawCuller.Core.Imaging;

/// <summary>Rohe Bildpunkte, 3 Byte pro Pixel (Blau, Grün, Rot), ohne Füllbytes.</summary>
public sealed record PixelImage(byte[] Bgr, int Width, int Height, int Orientation = 1)
{
    public int Stride => Width * 3;

    /// <summary>Aufrecht gedreht (EXIF-Orientierung) und mit 4 Byte pro Pixel – so zeichnet Windows am schnellsten.</summary>
    public (byte[] Bgrx, int Width, int Height) ToUprightBgrx()
    {
        int w = Width, h = Height;
        bool swap = Orientation is 5 or 6 or 7 or 8;
        int outW = swap ? h : w, outH = swap ? w : h;
        var result = new byte[outW * outH * 4];
        byte[] source = Bgr;
        int orientation = Orientation;
        const int block = 64;
        Parallel.For(0, (outH + block - 1) / block, b =>
        {
            for (int bx = 0; bx < outW; bx += block)
            {
                for (int y = b * block; y < Math.Min(outH, (b + 1) * block); y++)
                {
                    for (int x = bx; x < Math.Min(outW, bx + block); x++)
                    {
                        (int sx, int sy) = orientation switch
                        {
                            2 => (w - 1 - x, y),
                            3 => (w - 1 - x, h - 1 - y),
                            4 => (x, h - 1 - y),
                            5 => (y, x),
                            6 => (y, h - 1 - x),
                            7 => (w - 1 - y, h - 1 - x),
                            8 => (w - 1 - y, x),
                            _ => (x, y),
                        };
                        int i = (sy * w + sx) * 3, o = (y * outW + x) * 4;
                        result[o] = source[i];
                        result[o + 1] = source[i + 1];
                        result[o + 2] = source[i + 2];
                        result[o + 3] = 255;
                    }
                }
            }
        });
        return (result, outW, outH);
    }
}

/// <summary>
/// Passt Helligkeit und Farben eines entwickelten RAWs an die Vorschau der Kamera an (Histogramm-Abgleich je Kanal).
/// So sieht die volle Auflösung aus wie das Bild vorher, nur schärfer.
/// </summary>
internal static class ToneMatch
{
    /// <param name="source">Histogramm der Quelle (beliebig viele Stufen).</param>
    /// <param name="target">Histogramm des Vorbilds mit 256 Stufen.</param>
    public static byte[] BuildLut(long[] source, long[] target)
    {
        double sourceTotal = Math.Max(1, source.Sum()), targetTotal = Math.Max(1, target.Sum());
        var lut = new byte[source.Length];
        double sourceSum = 0, targetSum = target[0];
        int level = 0;
        for (int i = 0; i < source.Length; i++)
        {
            double middle = (sourceSum + source[i] * 0.5) / sourceTotal;
            sourceSum += source[i];
            while (level < 255 && targetSum / targetTotal < middle)
                targetSum += target[++level];
            lut[i] = (byte)level;
        }
        return lut;
    }

    /// <summary>Histogramme (B, G, R) eines Bildes.</summary>
    public static long[][] Histograms(PixelImage image)
    {
        var h = new[] { new long[256], new long[256], new long[256] };
        byte[] p = image.Bgr;
        for (int i = 0; i + 2 < p.Length; i += 3)
        {
            h[0][p[i]]++;
            h[1][p[i + 1]]++;
            h[2][p[i + 2]]++;
        }
        return h;
    }

    public static void Apply(PixelImage image, PixelImage look)
    {
        long[][] from = Histograms(image), to = Histograms(look);
        byte[][] lut = { BuildLut(from[0], to[0]), BuildLut(from[1], to[1]), BuildLut(from[2], to[2]) };
        byte[] p = image.Bgr;
        Parallel.For(0, image.Height, y =>
        {
            int end = (y + 1) * image.Stride;
            for (int i = y * image.Stride; i < end; i += 3)
            {
                p[i] = lut[0][p[i]];
                p[i + 1] = lut[1][p[i + 1]];
                p[i + 2] = lut[2][p[i + 2]];
            }
        });
    }
}
