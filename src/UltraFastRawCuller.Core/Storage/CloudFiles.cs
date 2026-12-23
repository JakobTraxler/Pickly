namespace UltraFastRawCuller.Core.Storage;

public static class CloudFiles
{
    // FILE_ATTRIBUTE_OFFLINE, RECALL_ON_OPEN, RECALL_ON_DATA_ACCESS
    private const int CloudMask = 0x1000 | 0x40000 | 0x400000;

    /// <summary>
    /// true, wenn die Datei nur in der Cloud liegt (OneDrive „Nur online“). Schon ein kurzes Lesen würde sie ganz
    /// herunterladen – deshalb werden solche Dateien nie ungefragt im Hintergrund gelesen.
    /// </summary>
    public static bool IsOnlineOnly(string path)
    {
        try { return ((int)File.GetAttributes(path) & CloudMask) != 0; }
        catch { return true; }
    }
}
