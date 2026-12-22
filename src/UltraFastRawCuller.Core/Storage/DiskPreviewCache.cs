using System.Security.Cryptography;
using System.Text;

namespace UltraFastRawCuller.Core.Storage;

/// <summary>
/// Festplatten-Cache für Vorschauen, die per LibRaw entwickelt werden mussten
/// (nur RAWs ohne brauchbares eingebettetes JPEG). Wird automatisch auf eine Maximalgröße begrenzt.
/// </summary>
public sealed class DiskPreviewCache
{
    private const long MaxBytes = 2L * 1024 * 1024 * 1024;
    private readonly string _directory;

    public DiskPreviewCache(string? directory = null)
    {
        _directory = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Pickly", "preview-cache");
        try
        {
            Directory.CreateDirectory(_directory);
        }
        catch
        {
            // Cache ist optional.
        }

        _ = Task.Run(Prune);
    }

    public bool TryGet(string filePath, string sizeTag, long modifiedTicks, out byte[]? jpegBytes)
    {
        string cacheFile = GetCachePath(filePath, sizeTag, modifiedTicks);
        try
        {
            if (File.Exists(cacheFile))
            {
                byte[] data = File.ReadAllBytes(cacheFile);
                if (data.Length > 0)
                {
                    jpegBytes = data;
                    return true;
                }
            }
        }
        catch
        {
            // Bei Lesefehlern einfach neu entwickeln.
        }

        jpegBytes = null;
        return false;
    }

    public void Store(string filePath, string sizeTag, long modifiedTicks, byte[] jpegBytes)
    {
        try
        {
            string target = GetCachePath(filePath, sizeTag, modifiedTicks);
            string tmp = target + ".tmp";
            File.WriteAllBytes(tmp, jpegBytes);
            File.Move(tmp, target, overwrite: true);
        }
        catch
        {
            // Optional.
        }
    }

    private void Prune()
    {
        try
        {
            var files = new DirectoryInfo(_directory).GetFiles("*.jpg");
            long total = files.Sum(f => f.Length);
            if (total <= MaxBytes)
                return;

            foreach (FileInfo file in files.OrderBy(f => f.LastAccessTimeUtc))
            {
                if (total <= MaxBytes * 0.8)
                    break;
                total -= file.Length;
                try { file.Delete(); } catch { /* in Benutzung */ }
            }
        }
        catch
        {
            // Aufräumen ist unkritisch.
        }
    }

    private string GetCachePath(string filePath, string sizeTag, long modifiedTicks)
    {
        string key = filePath.ToUpperInvariant() + "|" + sizeTag + "|" + modifiedTicks;
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return Path.Combine(_directory, Convert.ToHexString(hash) + ".jpg");
    }
}
