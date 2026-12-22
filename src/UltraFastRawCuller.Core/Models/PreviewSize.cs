namespace UltraFastRawCuller.Core.Models;

/// <summary>Vorschauauflösung für das große Bild im Speed-Modus.</summary>
public enum PreviewSize
{
    Auto = 0,
    P480 = 1,
    P720 = 2,
    P1080 = 3,
    P1440 = 4,
}

public static class PreviewSizeHelper
{
    /// <summary>Lange Bildseite in Pixeln, auf die die Vorschau dekodiert wird.</summary>
    public static int ToLongSide(this PreviewSize size, double screenLongSidePixels) => size switch
    {
        PreviewSize.P480 => 854,
        PreviewSize.P720 => 1280,
        PreviewSize.P1080 => 1920,
        PreviewSize.P1440 => 2560,
        _ => (int)Math.Clamp(screenLongSidePixels, 1280, 2560),
    };
}
