using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace UltraFastRawCuller.Core.Updates;

/// <summary>Eine auf GitHub veröffentlichte Version.</summary>
public sealed record UpdateInfo(
    Version Version, string Notes, string PageUrl, string InstallerName, string InstallerUrl, long InstallerSize, string Sha256)
{
    public string VersionText => UpdateService.Format(Version);

    /// <summary>Nur mit bekannter Prüfsumme wird direkt aus Pickly installiert, sonst nur die Webseite geöffnet.</summary>
    public bool CanInstall => InstallerUrl.Length > 0 && Sha256.Length == 64;
}

/// <summary>
/// Updates über die GitHub-Releases von Pickly: prüfen und herunterladen.
/// Übertragen werden keine Daten über den Nutzer oder seine Bilder, nur eine normale Abfrage der neuesten Version.
/// </summary>
public static class UpdateService
{
    public const string Repository = "JakobTraxler/Pickly";
    public const string ReleasesPage = "https://github.com/" + Repository + "/releases";
    private const string LatestApi = "https://api.github.com/repos/" + Repository + "/releases/latest";
    private const string DownloadPrefix = "https://github.com/" + Repository + "/releases/download/";

    /// <summary>Neueste Version abfragen. null = es gibt noch kein Release. Wirft bei Netzwerkfehlern.</summary>
    public static async Task<UpdateInfo?> GetLatestAsync(Version current, CancellationToken token = default)
    {
        using HttpClient client = CreateClient(current);
        client.Timeout = TimeSpan.FromSeconds(12);
        using HttpResponseMessage response = await client.GetAsync(LatestApi, token).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
    }

    /// <summary>Antwort der GitHub-API auswerten. null = Entwurf/Vorabversion oder keine lesbare Versionsnummer.</summary>
    public static UpdateInfo? Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        if (IsTrue(root, "draft") || IsTrue(root, "prerelease") || ParseVersion(Text(root, "tag_name")) is not { } version)
            return null;

        string name = "", url = "", sha = "";
        long size = 0;
        if (root.TryGetProperty("assets", out JsonElement assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement asset in assets.EnumerateArray())
            {
                string file = Text(asset, "name"), link = Text(asset, "browser_download_url");
                if (!file.StartsWith("Pickly-Setup", StringComparison.OrdinalIgnoreCase) ||
                    !file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                    file.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 ||
                    !link.StartsWith(DownloadPrefix, StringComparison.OrdinalIgnoreCase))
                    continue;
                name = file;
                url = link;
                size = asset.TryGetProperty("size", out JsonElement s) && s.TryGetInt64(out long n) ? n : 0;
                string digest = Text(asset, "digest");
                sha = digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..].ToLowerInvariant() : "";
                break;
            }
        }

        string page = Text(root, "html_url");
        if (!page.StartsWith(ReleasesPage, StringComparison.OrdinalIgnoreCase))
            page = ReleasesPage;
        return new UpdateInfo(version, Text(root, "body"), page, name, url, size, sha);
    }

    /// <summary>„v2.1.0“ → 2.1.0; null, wenn es keine Versionsnummer ist.</summary>
    public static Version? ParseVersion(string? text)
    {
        text = (text ?? "").Trim().TrimStart('v', 'V');
        return Version.TryParse(text, out Version? v) ? Normalize(v) : null;
    }

    public static bool IsNewer(Version remote, Version local) => Normalize(remote) > Normalize(local);

    public static string Format(Version v) => Normalize(v).ToString(3);

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    /// <summary>
    /// Installer laden und prüfen. Die Datei wird erst nach bestandener SHA-256-Prüfung unter ihrem endgültigen Namen abgelegt.
    /// </summary>
    public static async Task<string> DownloadAsync(UpdateInfo update, Version current, string targetDirectory,
        IProgress<double>? progress = null, CancellationToken token = default)
    {
        if (!update.CanInstall)
            throw new InvalidOperationException("Zu dieser Version gibt es keinen geprüften Installer.");

        Directory.CreateDirectory(targetDirectory);
        foreach (string old in Directory.GetFiles(targetDirectory, "Pickly-Setup*"))
        {
            try { File.Delete(old); } catch (IOException) { /* noch in Benutzung */ } catch (UnauthorizedAccessException) { }
        }

        string target = Path.Combine(targetDirectory, update.InstallerName);
        string partial = target + ".part";
        using HttpClient client = CreateClient(current);
        client.Timeout = Timeout.InfiniteTimeSpan;
        try
        {
            using HttpResponseMessage response = await client
                .GetAsync(update.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? update.InstallerSize;

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (Stream source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false))
            await using (var file = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[128 * 1024];
                long done = 0;
                while (true)
                {
                    // Bricht ab, wenn 60 Sekunden lang nichts mehr kommt (statt ewig zu hängen).
                    using var stall = CancellationTokenSource.CreateLinkedTokenSource(token);
                    stall.CancelAfter(TimeSpan.FromSeconds(60));
                    int read = await source.ReadAsync(buffer, stall.Token).ConfigureAwait(false);
                    if (read == 0)
                        break;
                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                    done += read;
                    if (total > 0)
                        progress?.Report(Math.Min(1.0, (double)done / total));
                }
            }

            string actual = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            if (actual != update.Sha256)
                throw new InvalidDataException("Die heruntergeladene Datei ist beschädigt (Prüfsumme stimmt nicht).");
            File.Move(partial, target, overwrite: true);
            return target;
        }
        catch
        {
            try { File.Delete(partial); } catch (IOException) { }
            throw;
        }
    }

    private static HttpClient CreateClient(Version current)
    {
        var client = new HttpClient();
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"Pickly/{Format(current)}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        client.DefaultRequestHeaders.Accept.ParseAdd("*/*;q=0.5");
        return client;
    }

    private static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static bool IsTrue(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.True;
}
