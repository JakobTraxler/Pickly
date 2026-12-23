using UltraFastRawCuller.Core.Imaging;

namespace UltraFastRawCuller.Core.Storage;

/// <summary>Eine Bilddatei samt Begleitdateien (XMP, JPG-Zwilling bei RAW+JPG …).</summary>
public sealed record FileGroup(string MainPath, IReadOnlyList<string> Companions)
{
    public IEnumerable<string> AllFiles => Companions.Prepend(MainPath);
}

public sealed record MoveResult(string OldMainPath, string? NewMainPath, IReadOnlyList<string> NewCompanions, string? Error);

public enum CopyOutcome { Copied, AlreadyThere, Failed }

public sealed record CopyResult(string SourcePath, string? TargetPath, CopyOutcome Outcome, string? Error);

/// <summary>Ordner einlesen (RAW+JPG gruppieren) und Dateien gruppenweise verschieben.</summary>
public static class FileOrganizer
{
    public sealed record ScannedFile(string Path, string Name, long Size, DateTime LastWriteUtc, IReadOnlyList<string> Companions);

    /// <summary>
    /// Liest einen Ordner ein. Bei RAW+JPG wird das JPG zur Begleitdatei des RAWs (nur einmal in der Übersicht),
    /// ebenso XMP-Sidecars (<c>bild.xmp</c> und <c>bild.ARW.xmp</c>).
    /// </summary>
    /// <param name="recursive">Alle Unterordner mitlesen (Speicherkarte: DCIM\100MSDCF, 101MSDCF …).</param>
    public static List<ScannedFile> ScanFolder(string folder, bool groupRawJpeg = true, bool recursive = false)
    {
        List<ScannedFile> result = ScanSingleFolder(folder, groupRawJpeg);
        if (recursive)
        {
            foreach (string sub in Subfolders(folder))
                result.AddRange(ScanFolder(sub, groupRawJpeg, true));
        }
        return result;
    }

    /// <summary>Sichtbare Unterordner, alphabetisch. Nicht lesbare Ordner ergeben eine leere Liste.</summary>
    public static List<string> Subfolders(string folder)
    {
        try
        {
            return new DirectoryInfo(folder)
                .EnumerateDirectories("*", new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
                })
                .Where(d => !d.Name.StartsWith('.') && !d.Name.StartsWith('$'))
                .Select(d => d.FullName)
                .OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    private static List<ScannedFile> ScanSingleFolder(string folder, bool groupRawJpeg)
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

            // Alles oder nichts: Klemmt eine Datei der Gruppe, gehen die schon verschobenen wieder zurück.
            var done = new List<(string From, string To)>();
            try
            {
                foreach (string file in files)
                {
                    string target = Target(file, targetFolder, suffix);
                    File.Move(file, target);
                    done.Add((file, target));
                }
            }
            catch
            {
                foreach ((string from, string to) in Enumerable.Reverse(done))
                {
                    try { File.Move(to, from); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
                throw;
            }

            string newMain = done.First(d => string.Equals(d.From, group.MainPath, StringComparison.OrdinalIgnoreCase)).To;
            return new MoveResult(group.MainPath, newMain, done.Select(d => d.To).Where(t => t != newMain).ToList(), null);
        }
        catch (Exception ex)
        {
            return new MoveResult(group.MainPath, null, Array.Empty<string>(), ex.Message);
        }
    }

    /// <summary>
    /// Verschieben zurücknehmen: Bild samt aller Begleitdateien, die jetzt daneben liegen (auch inzwischen von
    /// Lightroom neu angelegte XMP/ACR). Überschreibt nie etwas. Liefert eine Fehlermeldung oder null.
    /// </summary>
    public static string? MoveBack(string currentMain, string originalMain)
    {
        try
        {
            if (!File.Exists(currentMain))
                return "Datei nicht mehr vorhanden";
            if (File.Exists(originalMain))
                return "Am alten Ort liegt schon eine Datei mit diesem Namen";

            string folder = Path.GetDirectoryName(currentMain)!, oldFolder = Path.GetDirectoryName(originalMain)!;
            Directory.CreateDirectory(oldFolder);
            string currentBase = Path.GetFileNameWithoutExtension(currentMain), oldBase = Path.GetFileNameWithoutExtension(originalMain);
            List<string> companions = Directory.GetFiles(folder)
                .Where(f => !string.Equals(f, currentMain, StringComparison.OrdinalIgnoreCase) &&
                            FileFormats.CompanionExtensions.Contains(Path.GetExtension(f)) &&
                            string.Equals(BaseName(Path.GetFileName(f)), currentBase, StringComparison.OrdinalIgnoreCase))
                .ToList();

            File.Move(currentMain, originalMain);
            foreach (string file in companions)
            {
                string target = Path.Combine(oldFolder, oldBase + Path.GetFileName(file)[currentBase.Length..]);
                if (!File.Exists(target))
                {
                    try { File.Move(file, target); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// Kopiert eine Dateigruppe (Speicherkarte → PC). Erst unter vorläufigem Namen, dann Größe prüfen, dann umbenennen –
    /// so bleibt nie eine halbe Datei unter dem richtigen Namen liegen. Schon vorhandene gleiche Dateien werden übersprungen.
    /// </summary>
    public static CopyResult CopyGroup(FileGroup group, string targetFolder, Action<long>? copied = null, CancellationToken token = default)
    {
        try
        {
            Directory.CreateDirectory(targetFolder);
            List<string> files = group.AllFiles.Where(File.Exists).ToList();
            if (!files.Contains(group.MainPath))
                return new CopyResult(group.MainPath, null, CopyOutcome.Failed, "Datei nicht gefunden");

            string suffix = "";
            for (int n = 2; n < 1000; n++)
            {
                string main = Target(group.MainPath, targetFolder, suffix);
                if (File.Exists(main) && SameFile(group.MainPath, main))
                {
                    copied?.Invoke(files.Sum(f => new FileInfo(f).Length));
                    return new CopyResult(group.MainPath, main, CopyOutcome.AlreadyThere, null);
                }
                if (!files.Any(f => File.Exists(Target(f, targetFolder, suffix))))
                    break;
                suffix = $" ({n})";
            }

            foreach (string file in files)
                CopyVerified(file, Target(file, targetFolder, suffix), copied, token);
            return new CopyResult(group.MainPath, Target(group.MainPath, targetFolder, suffix), CopyOutcome.Copied, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new CopyResult(group.MainPath, null, CopyOutcome.Failed, ex.Message);
        }
    }

    private static bool SameFile(string a, string b)
    {
        FileInfo x = new(a), y = new(b);
        // Speicherkarten (FAT/exFAT) runden die Zeit auf bis zu 2 Sekunden.
        return x.Length == y.Length && Math.Abs((x.LastWriteTimeUtc - y.LastWriteTimeUtc).TotalSeconds) <= 2.5;
    }

    private static void CopyVerified(string source, string target, Action<long>? copied, CancellationToken token)
    {
        string partial = target + ".pickly-teil";
        var info = new FileInfo(source);
        try
        {
            long total = 0;
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan))
            using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 1))
            {
                var buffer = new byte[4 * 1024 * 1024];
                int read;
                while ((read = input.Read(buffer)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    output.Write(buffer, 0, read);
                    total += read;
                    copied?.Invoke(read);
                }
                output.Flush(flushToDisk: true);
            }
            if (total != info.Length || new FileInfo(partial).Length != info.Length)
                throw new IOException("Kopie ist unvollständig");
            File.SetLastWriteTimeUtc(partial, info.LastWriteTimeUtc);
            File.Move(partial, target);
        }
        catch
        {
            try { File.Delete(partial); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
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
