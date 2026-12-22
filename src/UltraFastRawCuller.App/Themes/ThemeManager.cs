using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using UltraFastRawCuller.Core.Configuration;

namespace UltraFastRawCuller.App.Themes;

/// <summary>
/// Farbschema im Stil von Quittly: ruhige helle Fläche, weiße Karten, eine Akzentfarbe (Standard: Grün des Pickly-Logos).
/// Alle Farben sind DynamicResources und werden zur Laufzeit ausgetauscht (Hell/Dunkel ohne Neustart).
/// </summary>
public static class ThemeManager
{
    public const string DefaultAccent = "#277F54"; // Grün aus dem Logo

    public static readonly (string Name, string Hex)[] AccentSchemes =
    {
        ("Pickly", "#277F54"),
        ("Orange", "#E74011"),
        ("Blau", "#2563EB"),
        ("Gurke", "#4A8526"),
        ("Petrol", "#0F766E"),
        ("Violett", "#7C3AED"),
        ("Rot", "#DC2626"),
        ("Pink", "#DB2777"),
        ("Bernstein", "#D97706"),
        ("Graphit", "#374151"),
    };

    public static bool IsDark { get; private set; }

    public static event EventHandler? ThemeChanged;

    public static void Apply(ThemeMode mode, string? accentHex)
    {
        bool dark = mode switch
        {
            ThemeMode.Dark => true,
            ThemeMode.System => SystemUsesDarkTheme(),
            _ => false,
        };
        IsDark = dark;

        Color accent = ParseColor(accentHex) ?? ParseColor(DefaultAccent)!.Value;
        Color baseSurface = dark ? Hex("#1e2128") : Colors.White;

        var p = new Dictionary<string, Color>
        {
            // Flächen
            ["WindowBg"] = dark ? Hex("#15171c") : Hex("#f6f7f9"),
            ["SidebarBg"] = dark ? Hex("#1e2128") : Hex("#ffffff"),
            ["SurfaceBg"] = baseSurface,
            ["SurfaceAltBg"] = dark ? Hex("#23262e") : Hex("#fafbfc"),
            ["HoverBg"] = dark ? Hex("#2a2e37") : Hex("#f3f4f6"),
            ["PressedBg"] = dark ? Hex("#323742") : Hex("#eceef2"),
            ["SegBg"] = dark ? Hex("#2c303a") : Hex("#eef0f3"),
            ["ImageBg"] = dark ? Hex("#262a32") : Hex("#eef0f3"),

            // Rahmen
            ["BorderSubtle"] = dark ? Hex("#323742") : Hex("#eceef2"),
            ["BorderDefault"] = dark ? Hex("#3b404c") : Hex("#dfe2e7"),
            ["BorderStrong"] = dark ? Hex("#565c69") : Hex("#c9cdd4"),

            // Schrift
            ["TextStrong"] = dark ? Hex("#f3f4f6") : Hex("#111827"),
            ["TextPrimary"] = dark ? Hex("#e5e7eb") : Hex("#1f2937"),
            ["TextBody"] = dark ? Hex("#d1d5db") : Hex("#374151"),
            ["TextSecondary"] = dark ? Hex("#a0a8b6") : Hex("#6b7280"),
            ["TextMuted"] = dark ? Hex("#8b93a1") : Hex("#9ca3af"),

            // Akzent
            ["Accent"] = accent,
            ["AccentHover"] = dark ? Mix(accent, 0.85, Colors.White) : Mix(accent, 0.89, Colors.Black),
            ["AccentText"] = dark ? Mix(accent, 0.55, Colors.White) : Mix(accent, 0.8, Colors.Black),
            ["AccentSoft"] = dark ? Mix(accent, 0.20, baseSurface) : Mix(accent, 0.08, Colors.White),
            ["AccentSoftStrong"] = dark ? Mix(accent, 0.28, baseSurface) : Mix(accent, 0.14, Colors.White),
            ["AccentBorderSoft"] = dark ? Mix(accent, 0.45, baseSurface) : Mix(accent, 0.26, Colors.White),

            // Bewertungen & Zusatzfarben (wie in Quittly)
            ["Pick"] = Hex("#059669"),
            ["PickHover"] = Hex("#047857"),
            ["PickSoft"] = dark ? Hex("#10302a") : Hex("#ecfdf5"),
            ["PickText"] = dark ? Hex("#34d399") : Hex("#047857"),
            ["Reject"] = Hex("#dc2626"),
            ["RejectHover"] = Hex("#b91c1c"),
            ["RejectSoft"] = dark ? Hex("#3a1d20") : Hex("#fef2f2"),
            ["RejectText"] = dark ? Hex("#f87171") : Hex("#b91c1c"),
            ["Maybe"] = Hex("#d97706"),
            ["MaybeHover"] = Hex("#b45309"),
            ["MaybeSoft"] = dark ? Hex("#3a2a12") : Hex("#fffbeb"),
            ["MaybeText"] = dark ? Hex("#fbbf24") : Hex("#b45309"),
            ["Unrated"] = dark ? Hex("#6b7280") : Hex("#9ca3af"),
            ["Amber"] = Hex("#d97706"),
            ["Blue"] = Hex("#2563eb"),
            ["Teal"] = dark ? Hex("#2dd4bf") : Hex("#0f766e"),
            ["Violet"] = Hex("#7c3aed"),
            ["Pinkish"] = Hex("#db2777"),

            // Aktuelles Bild in der Timeline: hell = kräftiges Auswahl-Blau (keine Verwechslung mit Passt/Passt nicht),
            // dunkel = Akzentfarbe mit Leuchten
            ["TimelineCurrent"] = dark ? Mix(accent, 0.6, Colors.White) : Hex("#2563eb"),
            ["TimelineGlow"] = dark ? Color.FromArgb(0x8C, Mix(accent, 0.6, Colors.White).R, Mix(accent, 0.6, Colors.White).G, Mix(accent, 0.6, Colors.White).B) : Color.FromArgb(0x66, 0x25, 0x63, 0xeb),

            // Speed-Modus: Bildfläche immer dunkel (neutral fürs Beurteilen)
            ["SpeedBg"] = dark ? Hex("#0e1014") : Hex("#16181d"),
            ["SpeedText"] = Hex("#e5e7eb"),
            ["SpeedMuted"] = Hex("#9ca3af"),

            // Sonstiges
            ["ScrollThumb"] = dark ? Hex("#4a505c") : Hex("#d3d7dd"),
            ["ScrollThumbHover"] = dark ? Hex("#6b7280") : Hex("#aab0b9"),
            ["ToastBg"] = dark ? Hex("#2a2e37") : Hex("#111827"),
            ["ToastText"] = Hex("#f9fafb"),
            ["Overlay"] = Color.FromArgb(0x66, 0, 0, 0),
            ["LrBg"] = Hex("#001e36"),
            ["LrFg"] = Hex("#31a8ff"),
        };

        ResourceDictionary resources = Application.Current.Resources;
        foreach ((string key, Color color) in p)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            resources[key] = brush;
            resources[key + "Color"] = color;
        }

        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    public static bool SystemUsesDarkTheme()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch
        {
            return false;
        }
    }

    public static Color? ParseColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return null;
        try
        {
            return (Color)ColorConverter.ConvertFromString(hex.Trim());
        }
        catch
        {
            return null;
        }
    }

    private static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    /// <summary>Mischt <paramref name="a"/> (Anteil t) mit <paramref name="b"/>.</summary>
    public static Color Mix(Color a, double t, Color b) => Color.FromRgb(
        (byte)Math.Round(a.R * t + b.R * (1 - t)),
        (byte)Math.Round(a.G * t + b.G * (1 - t)),
        (byte)Math.Round(a.B * t + b.B * (1 - t)));
}
