using UltraFastRawCuller.Core.Models;

namespace UltraFastRawCuller.Core.Configuration;

public enum EndOfFolderBehavior
{
    Stop = 0,
    Wrap = 1,
}

public enum ThemeMode
{
    Light = 0,
    Dark = 1,
    System = 2,
}

/// <summary>Alle Benutzer-Einstellungen (JSON unter %LocalAppData%\Pickly\settings.json).</summary>
public sealed class AppSettings
{
    // --- Performance ---
    public PreviewSize PreviewSize { get; set; } = PreviewSize.P720;
    public int RamCacheMb { get; set; } = 1024;
    public int PreloadAhead { get; set; } = 8;
    public int PreloadBack { get; set; } = 3;
    public int WorkerCount { get; set; } = 0; // 0 = automatisch
    public bool SoftwareRendering { get; set; } = false;

    // --- Oberfläche ---
    public ThemeMode Theme { get; set; } = ThemeMode.Light;
    public string Accent { get; set; } = "#277F54";

    /// <summary>Für einmalige Umstellungen gespeicherter Einstellungen.</summary>
    public int SettingsVersion { get; set; }
    public int TimelineHeight { get; set; } = 110;
    public int ThumbnailSize { get; set; } = 220;
    public bool ShowFileNames { get; set; } = true;
    public double SidebarWidth { get; set; } = 270;
    public double WindowWidth { get; set; } = 1500;
    public double WindowHeight { get; set; } = 920;
    public bool WindowMaximized { get; set; } = false;
    public string SortMode { get; set; } = "FileName";

    // --- Bedienung ---
    public List<KeyBinding> KeyBindings { get; set; } = KeyBinding.CreateDefaults();
    public bool AutoAdvance { get; set; } = true;
    public bool ConfirmDelete { get; set; } = true;
    public EndOfFolderBehavior EndOfFolderBehavior { get; set; } = EndOfFolderBehavior.Stop;

    // --- Anzeige beim Sichten ---
    public bool ShowInfoPanel { get; set; } = true;
    public bool ShowClipping { get; set; }
    /// <summary>Fotos, die höchstens so viele Sekunden auseinanderliegen, gehören zu einer Serie (0 = aus).</summary>
    public int SeriesGapSeconds { get; set; } = 2;

    // --- Speicherkarte ---
    /// <summary>Ordner, in dem beim letzten Kopieren der neue Ordner angelegt wurde.</summary>
    public string ImportRoot { get; set; } = "";

    // --- Updates ---
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>Vom Nutzer übersprungene Version, z. B. „2.2.0“.</summary>
    public string SkippedVersion { get; set; } = "";

    // --- Ordner ---
    public List<string> Favorites { get; set; } = new();
    public List<string> RecentFolders { get; set; } = new();
    public string LastFolder { get; set; } = "";

    // --- Aussortieren / Verschieben ---
    public string PickFolderName { get; set; } = "Passt";
    public string RejectFolderName { get; set; } = "Aussortiert";
    public bool MoveCompanions { get; set; } = true;

    // --- Lightroom / Bearbeitung ---
    /// <summary>Leer = automatisch erkennen.</summary>
    public string EditorPath { get; set; } = "";
    public int XmpPickRating { get; set; } = 5;

    public int ResolvedWorkerCount =>
        WorkerCount > 0
            ? Math.Clamp(WorkerCount, 1, 16)
            : Math.Clamp(Environment.ProcessorCount / 2, 2, 4);

    public KeyBinding? FindBinding(KeyAction action) =>
        KeyBindings.FirstOrDefault(b => string.Equals(b.Action, action.ToString(), StringComparison.Ordinal));

    public void SetBinding(KeyAction action, string key, int modifiers)
    {
        var existing = FindBinding(action);
        if (existing is not null)
        {
            existing.Key = key;
            existing.Modifiers = modifiers;
        }
        else
        {
            KeyBindings.Add(new KeyBinding { Action = action.ToString(), Key = key, Modifiers = modifiers });
        }
    }

    /// <summary>Fehlende Aktionen ergänzen, unbekannte entfernen (z. B. nach Updates).</summary>
    public void Normalize()
    {
        KeyBindings ??= new();
        var known = Enum.GetNames<KeyAction>().ToHashSet(StringComparer.Ordinal);
        KeyBindings.RemoveAll(b => b is null || !known.Contains(b.Action));
        foreach (KeyBinding def in KeyBinding.CreateDefaults())
        {
            if (!KeyBindings.Any(b => b.Action == def.Action))
                KeyBindings.Add(def);
        }

        Favorites ??= new();
        RecentFolders ??= new();
        LastFolder ??= "";
        EditorPath ??= "";
        ImportRoot ??= "";
        SeriesGapSeconds = Math.Clamp(SeriesGapSeconds, 0, 10);
        SkippedVersion ??= "";
        // einmalig: altes Standard-Gurkengrün (passte nicht zum Logo) -> Logo-Grün; danach frei wählbar
        if (SettingsVersion < 2 && Accent?.Equals("#4A8526", StringComparison.OrdinalIgnoreCase) == true)
            Accent = "#277F54";
        // Version 3: neue Tasten (↑/↓, P/X/U, S = Vielleicht) für bestehende Einstellungen ergänzen
        if (SettingsVersion < 3 && KeyBindings is { Count: > 0 })
            KeyBinding.AddMissingDefaults(KeyBindings);
        SettingsVersion = 3;
        Accent = string.IsNullOrWhiteSpace(Accent) ? "#277F54" : Accent;
        PickFolderName = string.IsNullOrWhiteSpace(PickFolderName) ? "Passt" : PickFolderName.Trim();
        RejectFolderName = string.IsNullOrWhiteSpace(RejectFolderName) ? "Aussortiert" : RejectFolderName.Trim();
        TimelineHeight = Math.Clamp(TimelineHeight, 60, 400);
        ThumbnailSize = Math.Clamp(ThumbnailSize, 120, 1000);
        RamCacheMb = Math.Clamp(RamCacheMb, 256, 16384);
        PreloadAhead = Math.Clamp(PreloadAhead, 1, 40);
        PreloadBack = Math.Clamp(PreloadBack, 0, 10);
        XmpPickRating = Math.Clamp(XmpPickRating, 1, 5);
        SidebarWidth = Math.Clamp(SidebarWidth, 200, 480);
    }
}
