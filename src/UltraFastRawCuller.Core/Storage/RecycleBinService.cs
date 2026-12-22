using System.Runtime.InteropServices;

namespace UltraFastRawCuller.Core.Storage;

/// <summary>Sicheres Löschen über die Windows-Shell (Papierkorb).</summary>
public static class RecycleBinService
{
    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOERRORUI = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT fileOp);

    /// <summary>Verschiebt Dateien in den Windows-Papierkorb. Gibt die Anzahl gelöschter Dateien zurück.</summary>
    public static int DeleteToRecycleBin(IEnumerable<string> paths)
    {
        List<string> files = paths
            .Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (files.Count == 0)
            return 0;

        string from = string.Join('\0', files) + '\0';
        var operation = new SHFILEOPSTRUCT
        {
            hwnd = IntPtr.Zero,
            wFunc = FO_DELETE,
            pFrom = from,
            pTo = "",
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI,
            fAnyOperationsAborted = false,
            hNameMappings = IntPtr.Zero,
            lpszProgressTitle = "Pickly",
        };

        int result = SHFileOperation(ref operation);
        if (result != 0 || operation.fAnyOperationsAborted)
            return 0;

        return files.Count(p => !File.Exists(p));
    }

    /// <summary>Endgültiges Löschen (ohne Papierkorb). Nur nach ausdrücklicher Bestätigung verwenden.</summary>
    public static int DeletePermanently(IEnumerable<string> paths)
    {
        int count = 0;
        foreach (string path in paths)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                    count++;
                }
            }
            catch
            {
                // Datei ggf. gesperrt -> überspringen.
            }
        }
        return count;
    }
}
