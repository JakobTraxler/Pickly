namespace UltraFastRawCuller.Core.Configuration;

/// <summary>Benennbare Aktionen, denen Tastenkürzel zugeordnet werden.</summary>
public enum KeyAction
{
    RatePick,
    RateReject,
    RateMaybe,
    ClearRating,
    Next,
    Previous,
    Undo,
    ToggleSpeed,
    ExitSpeed,
    ToggleFullscreen,
}

/// <summary>Serialisierbare Tastenzuordnung. <see cref="Key"/> ist der Name eines WPF-<c>Key</c>-Werts,
/// <see cref="Modifiers"/> der int-Wert von WPF-<c>ModifierKeys</c> (None=0, Alt=1, Control=2, Shift=4, Windows=8).</summary>
public sealed class KeyBinding
{
    public string Action { get; set; } = "";
    public string Key { get; set; } = "";
    public int Modifiers { get; set; }

    public static List<KeyBinding> CreateDefaults() => new()
    {
        // Eine Hand auf den Pfeiltasten: ↑ Passt, ↓ Raus, ← → blättern
        new KeyBinding { Action = nameof(KeyAction.RatePick), Key = "Up" },
        new KeyBinding { Action = nameof(KeyAction.RateReject), Key = "Down" },
        // Alternative für die linke Hand
        new KeyBinding { Action = nameof(KeyAction.RatePick), Key = "D" },
        new KeyBinding { Action = nameof(KeyAction.RateReject), Key = "A" },
        new KeyBinding { Action = nameof(KeyAction.RateMaybe), Key = "S" },
        // wie in Lightroom
        new KeyBinding { Action = nameof(KeyAction.RatePick), Key = "P" },
        new KeyBinding { Action = nameof(KeyAction.RateReject), Key = "X" },
        new KeyBinding { Action = nameof(KeyAction.ClearRating), Key = "U" },
        new KeyBinding { Action = nameof(KeyAction.ClearRating), Key = "Back" },
        new KeyBinding { Action = nameof(KeyAction.Next), Key = "Right" },
        new KeyBinding { Action = nameof(KeyAction.Previous), Key = "Left" },
        new KeyBinding { Action = nameof(KeyAction.Undo), Key = "Z", Modifiers = 2 },
        new KeyBinding { Action = nameof(KeyAction.ToggleSpeed), Key = "Space" },
        new KeyBinding { Action = nameof(KeyAction.ExitSpeed), Key = "Escape" },
        new KeyBinding { Action = nameof(KeyAction.ToggleFullscreen), Key = "F11" },
    };

    /// <summary>Ergänzt neue Standardtasten in gespeicherten Zuordnungen, ohne Belegungen des Nutzers zu überschreiben.</summary>
    public static void AddMissingDefaults(List<KeyBinding> bindings)
    {
        foreach (KeyBinding def in CreateDefaults())
        {
            bool keyTaken = bindings.Any(b => string.Equals(b.Key, def.Key, StringComparison.OrdinalIgnoreCase) && b.Modifiers == def.Modifiers);
            if (!keyTaken)
                bindings.Add(def);
        }
    }
}
