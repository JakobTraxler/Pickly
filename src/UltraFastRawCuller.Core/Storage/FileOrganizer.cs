using UltraFastRawCuller.Core.Imaging;

namespace UltraFastRawCuller.Core.Storage;

/// <summary>Eine Bilddatei samt Begleitdateien (XMP, JPG-Zwilling bei RAW+JPG …).</summary>
public sealed record FileGroup(string MainPath, IReadOnlyList<string> Companions)
{
    public IEnumerable<string> AllFiles => Companions.Prepend(MainPath);
}

public sealed record MoveResult(string OldMainPath, string? NewMainPath, IReadOnlyList<string> NewCompanions, string? Error);

/// <summary>Ordner einlesen (RAW+JPG gruppieren) und Dateien gruppenweise verschieben.</summary>
public static class FileOrganizer
{
    public sealed record ScannedFile(string Path, string Name, long Size, DateTime LastWriteUtc, IReadOnlyList<string> Companions);

    /// <summary>
    /// Liest einen Ordner ein. Bei RAW+JPG wird das JPG zur Begleitdatei des RAWs (nur einmal in der Übersicht),
    /// ebenso XMP-Sidecars (<c>bild.xmp</c> und <c>bild.ARW.xmp</c>).
    /// </summary>
    public static List<ScannedFile> ScanFolder(string folder, bool groupRawJpeg = true)
    {
        var all = new List<FileInfo>();
        try
        {
            foreach (FileInfo info in new DirectoryInfo(folder).EnumerateFiles("*", new EnumerationOptions
            {
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
                RecurseSubdirectories = false,
            }))
            {
                all.Add(info);
            }
        }
        catch
        {
            return new List<ScannedFile>();
        }

        // Gruppieren nach Basisname (ohne Erweiterung; "bild.ARW.xmp" -> "bild").
        var byBase = new Dictionary<string, List<FileInfo>>(StringComparer.OrdinalIgnoreCase);
        foreach (FileInfo f in all)
        {
            string baseName = BaseName(f.Name);
            if (!byBase.TryGetValue(baseName, out List<FileInfo>? list))
                byBase[baseName] = list = new List<FileInfo>(2);
            list.Add(f);
        }

        var result = new List<ScannedFile>(all.Count);
        foreach (List<FileInfo> group in byBase.Values)
        {
            List<FileInfo> raws = group.Where(f => FileFormats.IsRaw(f.Name)).ToList();
            List<FileInfo> images = group.Where(f => FileFormats.IsSupported(f.Name)).ToList();
            if (images.Count == 0)
                continue;

            if (groupRawJpeg && raws.Count >= 1)
            {
                // RAW(s) sind die Hauptdateien, alles andere mit gleichem Namen wandert mit.
                foreach (FileInfo raw in raws)
                {
                    List<string> companions = group
                        .Where(f => !ReferenceEquals(f, raw) && !FileFormats.IsRaw(f.Name) &&
                                    FileFormats.CompanionExtensions.Contains(Path.GetExtension(f.Name)))
                        .Select(f => f.FullName)
                        .ToList();
                    result.Add(new ScannedFile(raw.FullName, raw.Name, raw.Length, raw.LastWriteTimeUtc, companions));
                }

                // z. B. TIFF/PNG mit gleichem Namen bleiben eigene Einträge.
                foreach (FileInfo img in images.Where(f => !FileFormats.IsRaw(f.Name) &&
                                                          !FileFormats.CompanionExtensions.Contains(Path.GetExtension(f.Name))))
                {
                    result.Add(new ScannedFile(img.FullName, img.Name, img.Length, img.LastWriteTimeUtc, Array.Empty<string>()));
                }
            }
            else
            {
                foreach (FileInfo img in images)
                {
                    List<string> companions = group
                        .Where(f => IsSidecarOf(f.Name, img.Name))
                        .Select(f => f.FullName)
                        .ToList();
                    result.Add(new ScannedFile(img.FullName, img.Name, img.Length, img.LastWriteTimeUtc, companions));
                }
            }
        }

        return result;
    }

    private static bool IsSidecarOf(string candidate, string image)
    {
        if (!candidate.EndsWith(".xmp", StringComparison.OrdinalIgnoreCase))
            return false;
        return string.Equals(Path.GetFileNameWithoutExtension(candidate), Path.GetFileNameWithoutExtension(image), StringComparison.OrdinalIgnoreCase)
               || string.Equals(Path.GetFileNameWithoutExtension(candidate), image, StringComparison.OrdinalIgnoreCase);
    }

    private static string BaseName(string fileName)
    {
        string name = Path.GetFileNameWithoutExtension(fileName);
        // "bild.ARW.xmp" -> "bild"
        if (fileName.EndsWith(".xmp", StringComparison.OrdinalIgnoreCase) && Path.HasExtension(name))
        {
            string inner = Path.GetExtension(name);
            if (FileFormats.IsSupported("x" + inner))
                name = Path.GetFileNameWithoutExtension(name);
        }
        return name;
    }

    /// <summary>Verschiebt eine Dateigruppe in einen Zielordner. Bei Namenskonflikt: „name (2).ext“ für alle Dateien der Gruppe.</summary>
    public static MoveResult MoveGroup(FileGroup group, string targetFolder)
    {
        try
        {
            Directory.CreateDirectory(targetFolder);
            List<string> files = group.AllFiles.Where(File.Exists).ToList();
            if (!files.Contains(group.MainPath))
                return new MoveResult(group.MainPath, null, Array.Empty<string>(), "Datei nicht gefunden");

            string suffix = "";
            for (int n = 2; n < 1000 && files.Any(f => File.Exists(Target(f, targetFolder, suffix))); n++)
                suffix = $" ({n})";

            string? newMain = null;
            var newCompanions = new List<string>();
            foreach (string file in files)
            {
                string target = Target(file, targetFolder, suffix);
                File.Move(file, target);
                if (string.Equals(file, group.MainPath, StringComparison.OrdinalIgnoreCase))
                    newMain = target;
                else
                    newCompanions.Add(target);
            }

            return new MoveResult(group.MainPath, newMain, newCompanions, null);
        }
        catch (Exception ex)
        {
            return new MoveResult(group.MainPath, null, Array.Empty<string>(), ex.Message);
        }
    }

    private static string Target(string file, string folder, string suffix)
    {
        string name = Path.GetFileName(file);
        if (suffix.Length > 0)
        {
            int dot = name.IndexOf('.');
            name = dot < 0 ? name + suffix : name[..dot] + suffix + name[dot..];
        }
        return Path.Combine(folder, name);
    }

    /// <summary>Ungültige Zeichen aus einem Ordnernamen entfernen.</summary>
    public static string SanitizeFolderName(string name)
    {
        // Feste Windows-Liste (unabhängig vom Betriebssystem, auf dem der Code läuft).
        const string invalid = "<>:\"/\\|?*";
        var chars = name.Select(c => c < 32 || invalid.Contains(c) ? '_' : c).ToArray();
        name = new string(chars);
        name = name.Trim().TrimEnd('.');
        return name.Length == 0 ? "Auswahl" : name;
    }
}
