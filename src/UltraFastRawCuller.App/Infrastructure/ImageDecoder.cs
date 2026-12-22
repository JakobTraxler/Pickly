using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using UltraFastRawCuller.Core.Imaging;

namespace UltraFastRawCuller.App.Infrastructure;

/// <summary>
/// Dekodiert JPEG-Bytes mit dem Windows-eigenen Decoder (WIC). Mit DecodePixelWidth/-Height skaliert WIC
/// bereits beim Dekodieren (DCT-Skalierung 1/2, 1/4, 1/8) – deutlich schneller als dekodieren + verkleinern.
/// Läuft auf Worker-Threads; das Ergebnis ist eingefroren und threadübergreifend nutzbar.
/// </summary>
public static class ImageDecoder
{
    public static BitmapSource? Decode(PreviewJpeg jpeg, int maxLongSide)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        // Kein IgnoreImageCache: das gilt nur für UriSource und wirft bei StreamSource (WPF-Eigenheit).
        bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        bitmap.StreamSource = new MemoryStream(jpeg.Data, writable: false);

        int longSide = Math.Max(jpeg.Width, jpeg.Height);
        if (longSide > maxLongSide && maxLongSide > 0)
        {
            // Nur eine Seite setzen – das Seitenverhältnis bleibt erhalten.
            if (jpeg.Width >= jpeg.Height)
                bitmap.DecodePixelWidth = maxLongSide;
            else
                bitmap.DecodePixelHeight = maxLongSide;
        }

        bitmap.EndInit();
        bitmap.Freeze();

        BitmapSource result = ApplyOrientation(bitmap, jpeg.Orientation);
        return result;
    }

    /// <summary>EXIF-Orientierung anwenden. Gedrehte Bilder werden sofort in einen festen Puffer kopiert,
    /// damit die Drehung nicht beim Zeichnen auf dem UI-Thread passiert.</summary>
    private static BitmapSource ApplyOrientation(BitmapSource source, int orientation)
    {
        Transform? transform = orientation switch
        {
            2 => new ScaleTransform(-1, 1),
            3 => new RotateTransform(180),
            4 => new ScaleTransform(1, -1),
            5 => new TransformGroup { Children = { new RotateTransform(90), new ScaleTransform(-1, 1) } },
            6 => new RotateTransform(90),
            7 => new TransformGroup { Children = { new RotateTransform(270), new ScaleTransform(-1, 1) } },
            8 => new RotateTransform(270),
            _ => null,
        };

        if (transform is null)
            return source;

        var transformed = new TransformedBitmap(source, transform);
        var materialized = new WriteableBitmap(transformed);
        materialized.Freeze();
        return materialized;
    }
}
