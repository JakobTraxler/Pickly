namespace UltraFastRawCuller.Core.Imaging;

public static class FileFormats
{
    public static readonly HashSet<string> RawExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".arw", ".srf", ".sr2", ".cr2", ".cr3", ".crw", ".nef", ".nrw", ".dng", ".raf", ".orf", ".rw2",
        ".pef", ".srw", ".raw", ".3fr", ".fff", ".rwl", ".dcr", ".kdc", ".mrw", ".x3f", ".iiq", ".erf", ".mos", ".mef",
    };

    public static readonly HashSet<string> JpegExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jpe",
    };

    public static readonly HashSet<string> OtherImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".tif", ".tiff", ".png", ".bmp", ".webp", ".heic", ".heif", ".hif",
    };

    /// <summary>Dateien, die beim Verschieben/Löschen eines RAWs mitgenommen werden (gleicher Name).</summary>
    public static readonly HashSet<string> CompanionExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".xmp", ".acr" /* Lightroom: Masken */, ".jpg", ".jpeg", ".heic", ".heif", ".hif", ".pp3", ".dop", ".on1",
    };

    public static bool IsRaw(string path) => RawExtensions.Contains(Path.GetExtension(path));

    public static bool IsJpeg(string path) => JpegExtensions.Contains(Path.GetExtension(path));

    public static bool IsSupported(string path)
    {
        string ext = Path.GetExtension(path);
        return RawExtensions.Contains(ext) || JpegExtensions.Contains(ext) || OtherImageExtensions.Contains(ext);
    }
}
