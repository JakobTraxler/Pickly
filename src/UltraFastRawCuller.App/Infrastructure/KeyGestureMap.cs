using System.Windows.Input;
using UltraFastRawCuller.Core.Configuration;
using KeyBinding = UltraFastRawCuller.Core.Configuration.KeyBinding;

namespace UltraFastRawCuller.App.Infrastructure;

/// <summary>Ordnet Tastendrücke anhand der konfigurierbaren Bindings Aktionen zu.</summary>
public sealed class KeyGestureMap
{
    private readonly Dictionary<(Key, ModifierKeys), KeyAction> _map = new();

    public KeyGestureMap(IEnumerable<KeyBinding> bindings)
    {
        foreach (KeyBinding binding in bindings)
        {
            if (Enum.TryParse(binding.Action, out KeyAction action) &&
                Enum.TryParse(binding.Key, true, out Key key))
            {
                _map.TryAdd((key, (ModifierKeys)binding.Modifiers), action);
            }
        }
    }

    public KeyAction? Match(KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        return _map.TryGetValue((key, e.KeyboardDevice.Modifiers), out KeyAction action) ? action : null;
    }

    public static string Format(string keyName, int modifiers)
    {
        var parts = new List<string>();
        var mods = (ModifierKeys)modifiers;
        if ((mods & ModifierKeys.Control) != 0) parts.Add("Strg");
        if ((mods & ModifierKeys.Alt) != 0) parts.Add("Alt");
        if ((mods & ModifierKeys.Shift) != 0) parts.Add("Umschalt");
        if ((mods & ModifierKeys.Windows) != 0) parts.Add("Win");
        parts.Add(keyName switch
        {
            "Right" => "→",
            "Left" => "←",
            "Up" => "↑",
            "Down" => "↓",
            "Space" => "Leertaste",
            "Escape" => "Esc",
            "Delete" => "Entf",
            "Back" => "Rücktaste",
            "Return" or "Enter" => "Enter",
            "OemPlus" => "+",
            "OemMinus" => "-",
            "OemComma" => ",",
            "OemPeriod" => ".",
            _ when keyName.Length == 2 && keyName[0] == 'D' && char.IsDigit(keyName[1]) => keyName[1..],
            _ => keyName,
        });
        return string.Join(" + ", parts);
    }
}
