using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace UltraFastRawCuller.App.Infrastructure;

/// <param name="Bins">Je 64 Stufen, 0..1: Rot, Grün, Blau.</param>
/// <param name="Overlay">Rot = überbelichtet, Blau = zu dunkel; null, wenn nicht angefordert.</param>
public sealed record ImageAnalysisResult(double[][] Bins, BitmapSource? Overlay, double HighPercent, double LowPercent);

/// <summary>Histogramm und Über-/Unterbelichtung aus der Vorschau (läuft auf Worker-Threads, wenige Millisekunden).</summary>
public static class ImageAnalysis
{
    private const int High = 252, Low = 3;

    public static ImageAnalysisResult Analyze(BitmapSource source, bool withOverlay)
    {
        BitmapSource bgr = source.Format == PixelFormats.Bgr32 || source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgr32, null, 0);
        int w = bgr.PixelWidth, h = bgr.PixelHeight;
        var pixels = new int[w * h];
        bgr.CopyPixels(pixels, w * 4, 0);

        var counts = new[] { new int[64], new int[64], new int[64] };
        int[] r = counts[0], g = counts[1], b = counts[2];
        int[]? mask = withOverlay ? new int[pixels.Length] : null;
        int high = 0, low = 0;
        for (int i = 0; i < pixels.Length; i++)
        {
            int p = pixels[i];
            int red = (p >> 16) & 255, green = (p >> 8) & 255, blue = p & 255;
            r[red >> 2]++;
            g[green >> 2]++;
            b[blue >> 2]++;
            if (red >= High && green >= High && blue >= High)
            {
                high++;
                if (mask is not null)
                    mask[i] = unchecked((int)0xD8FF2A2A);
            }
            else if (red <= Low && green <= Low && blue <= Low)
            {
                low++;
                if (mask is not null)
                    mask[i] = unchecked((int)0xD82A6BFF);
            }
        }

        BitmapSource? overlay = null;
        if (mask is not null)
        {
            overlay = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, mask, w * 4);
            overlay.Freeze();
        }

        // Randstufen nicht die ganze Skala bestimmen lassen, sonst wird der Rest flach.
        double max = Math.Max(1, counts.Max(c => c.Skip(1).Take(62).Max()));
        double[][] bins = counts.Select(c => c.Select(v => Math.Min(1.0, v / max)).ToArray()).ToArray();
        double total = Math.Max(1, pixels.Length);
        return new ImageAnalysisResult(bins, overlay, 100 * high / total, 100 * low / total);
    }
}
