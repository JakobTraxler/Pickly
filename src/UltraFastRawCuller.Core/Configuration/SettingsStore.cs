using System.Text.Json;
using System.Text.Json.Serialization;

namespace UltraFastRawCuller.Core.Configuration;

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pickly");

    /// <summary>Datenordner der alten Version (UltraFast RAW Culler) – wird nur gelesen, nie verändert.</summary>
    public static string LegacyDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UltraFastRawCuller");

    public static string DefaultPath => Path.Combine(DefaultDirectory, "settings.json");

    private static string LegacyPath => Path.Combine(LegacyDirectory, "settings.json");

    public static AppSettings Load()
    {
        AppSettings? settings = TryRead(DefaultPath);

        if (settings is null)
        {
            // Erster Start von v2: passende Werte aus der alten Version übernehmen (nur lesen).
            settings = TryRead(LegacyPath);
            if (settings is not null)
            {
                settings.KeyBindings = KeyBinding.CreateDefaults();
                settings.Accent = new AppSettings().Accent;
                settings.Theme = ThemeMode.Light;
            }
        }

        settings ??= new AppSettings();
        settings.Normalize();
        return settings;
    }

    private static AppSettings? TryRead(string path)
    {
        try
        {
            if (!File.Exists(path))
                return null;
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Options);
        }
        catch
        {
            return null;
        }
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(DefaultDirectory);
            string tmp = DefaultPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
            File.Move(tmp, DefaultPath, overwrite: true);
        }
        catch
        {
            // Persistenz darf die Anwendung nicht blockieren.
        }
    }
}
