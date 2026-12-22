using System.Diagnostics;
using Microsoft.Win32;

namespace UltraFastRawCuller.Core.Integration;

public enum EditorKind
{
    None,
    LightroomDesktop,  // das „neue“ Lightroom (Cloud-basiert)
    LightroomClassic,
    Custom,
}

public sealed record EditorInfo(EditorKind Kind, string Path)
{
    public string DisplayName => Kind switch
    {
        EditorKind.LightroomDesktop => "Lightroom",
        EditorKind.LightroomClassic => "Lightroom Classic",
        EditorKind.Custom => System.IO.Path.GetFileNameWithoutExtension(Path),
        _ => "Kein Programm",
    };
}

/// <summary>
/// Erkennt Lightroom (neu bevorzugt, sonst Classic) oder ein eigenes Programm und übergibt Dateien.
/// Das neue Lightroom öffnet beim Übergeben von Dateien seinen Import-Dialog.
/// Lightroom Classic kann keine Bilddateien „öffnen“ – dort wird nur gestartet und der Ordner gezeigt.
/// </summary>
public static class EditorLauncher
{
    /// <summary>Windows-Grenze für die Kommandozeile liegt bei 32 767 Zeichen.</summary>
    private const int MaxCommandLine = 30_000;

    public static EditorInfo Detect(string? customPath)
    {
        if (!string.IsNullOrWhiteSpace(customPath) && File.Exists(customPath))
            return new EditorInfo(Classify(customPath), customPath);

        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string adobe = System.IO.Path.Combine(programFiles, "Adobe");

        // 1) Das neue Lightroom
        foreach (string candidate in new[]
                 {
                     System.IO.Path.Combine(adobe, "Adobe Lightroom CC", "lightroom.exe"),
                     System.IO.Path.Combine(adobe, "Adobe Lightroom", "lightroom.exe"),
                 })
        {
            if (File.Exists(candidate) && Classify(candidate) == EditorKind.LightroomDesktop)
                return new EditorInfo(EditorKind.LightroomDesktop, candidate);
        }

        // 2) Alle Adobe-Ordner mit „Lightroom“ im Namen durchsuchen
        try
        {
            if (Directory.Exists(adobe))
            {
                foreach (string dir in Directory.EnumerateDirectories(adobe, "*Lightroom*"))
                {
                    string exe = System.IO.Path.Combine(dir, "lightroom.exe");
                    if (File.Exists(exe) && Classify(exe) == EditorKind.LightroomDesktop)
                        return new EditorInfo(EditorKind.LightroomDesktop, exe);
                }
            }
        }
        catch
        {
            // Kein Zugriff -> weiter mit Registry.
        }

        // 3) App Paths in der Registry
        string? appPath = ReadAppPath("lightroom.exe");
        if (appPath is not null && File.Exists(appPath))
            return new EditorInfo(Classify(appPath), appPath);

        // 4) Lightroom Classic als letzte Option
        string classic = System.IO.Path.Combine(adobe, "Adobe Lightroom Classic", "Lightroom.exe");
        if (File.Exists(classic))
            return new EditorInfo(EditorKind.LightroomClassic, classic);

        return new EditorInfo(EditorKind.None, "");
    }

    private static EditorKind Classify(string exePath)
    {
        string full = exePath.ToLowerInvariant();
        if (!full.Contains("lightroom"))
            return EditorKind.Custom;
        if (full.Contains("classic"))
            return EditorKind.LightroomClassic;

        // Ordner „Adobe Lightroom“ kann auch das sehr alte Lightroom 6 sein – Produktname prüfen.
        try
        {
            string product = FileVersionInfo.GetVersionInfo(exePath).ProductName ?? "";
            if (product.Contains("Classic", StringComparison.OrdinalIgnoreCase))
                return EditorKind.LightroomClassic;
        }
        catch
        {
            // Ohne Versionsinfo gilt es als neues Lightroom.
        }
        return EditorKind.LightroomDesktop;
    }

    private static string? ReadAppPath(string exeName)
    {
        foreach (RegistryKey root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using RegistryKey? key = root.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exeName}");
                if (key?.GetValue(null) is string value && value.Length > 0)
                    return value.Trim('"');
            }
            catch
            {
                // Ignorieren.
            }
        }
        return null;
    }

    /// <summary>
    /// Übergibt die Dateien an das Programm. Passen nicht alle in die Kommandozeile, wird der Ordner übergeben.
    /// Liefert einen Hinweistext für die Oberfläche.
    /// </summary>
    public static string Open(EditorInfo editor, IReadOnlyList<string> files, string folder)
    {
        if (editor.Kind == EditorKind.None)
            throw new InvalidOperationException("Kein Lightroom gefunden. Bitte in den Einstellungen das Programm auswählen.");

        if (editor.Kind == EditorKind.LightroomClassic)
        {
            Process.Start(new ProcessStartInfo(editor.Path) { UseShellExecute = true });
            OpenInExplorer(folder);
            return "Lightroom Classic gestartet – bitte den Ordner dort importieren.";
        }

        var psi = new ProcessStartInfo(editor.Path) { UseShellExecute = false };
        int length = editor.Path.Length;
        var accepted = new List<string>();
        foreach (string file in files)
        {
            length += file.Length + 3;
            if (length > MaxCommandLine)
                break;
            accepted.Add(file);
        }

        if (files.Count > 0 && accepted.Count == files.Count)
        {
            foreach (string file in accepted)
                psi.ArgumentList.Add(file);
            Process.Start(psi);
            return $"{files.Count} Bild(er) an {editor.DisplayName} übergeben.";
        }

        psi.ArgumentList.Add(folder);
        Process.Start(psi);
        return files.Count == 0
            ? $"{editor.DisplayName} mit dem Ordner gestartet."
            : $"Zu viele Dateien für die Übergabe – der Ordner wurde an {editor.DisplayName} übergeben.";
    }

    public static void OpenInExplorer(string folder, string? selectFile = null)
    {
        if (selectFile is not null && File.Exists(selectFile))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{selectFile}\"") { UseShellExecute = true });
            return;
        }
        if (Directory.Exists(folder))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
    }
}
