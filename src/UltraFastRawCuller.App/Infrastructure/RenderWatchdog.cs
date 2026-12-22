using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace UltraFastRawCuller.App.Infrastructure;

/// <summary>
/// Erkennt das „weiße Fenster“ (Grafiktreiber zeichnet nichts, typisch bei Laptops mit zwei Grafikchips)
/// und schaltet dann automatisch auf Software-Rendering um.
///
/// Prinzip: An einer Stelle, an der sicher eine Akzentfläche liegt (Button „Ordner öffnen“), wird die
/// tatsächlich auf dem Bildschirm sichtbare Farbe gelesen. Ist dort keine Akzentfarbe, obwohl Pickly im
/// Vordergrund ist, wird umgeschaltet. Nur wenn die Farbe danach erscheint, gilt das Problem als erkannt.
/// </summary>
public sealed class RenderWatchdog
{
    private const int Tolerance = 70;
    private const int Attempts = 4;

    private readonly Window _window;
    private readonly Func<FrameworkElement?> _probe;
    private readonly Action<bool> _onResult;
    private readonly DispatcherTimer _timer;
    private int _failures;
    private int _checks;
    private bool _switched;

    /// <param name="probe">Element mit Akzent-Hintergrund (links mittig wird gemessen).</param>
    /// <param name="onResult">true = Problem erkannt und durch Software-Rendering behoben.</param>
    public RenderWatchdog(Window window, Func<FrameworkElement?> probe, Action<bool> onResult)
    {
        _window = window;
        _probe = probe;
        _onResult = onResult;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(900) };
        _timer.Tick += (_, _) => Check();
    }

    /// <summary>Prüfung starten (nach dem Start bzw. nach dem Aufwachen aus dem Standby).</summary>
    public void Start(TimeSpan delay)
    {
        if (IsSoftware())
            return; // schon im Kompatibilitätsmodus
        _failures = 0;
        _checks = 0;
        _switched = false;
        _timer.Stop();
        _timer.Interval = delay;
        _timer.Start();
    }

    private void Check()
    {
        _timer.Interval = TimeSpan.FromMilliseconds(900);
        if (++_checks > 12)
        {
            _timer.Stop(); // nie im Vordergrund/sichtbar gewesen -> aufgeben
            return;
        }

        bool? visible = AccentVisible();
        if (visible is null)
            return; // gerade nicht messbar (verdeckt, minimiert, Seitenleiste aus) -> später nochmal

        if (_switched)
        {
            _timer.Stop();
            if (visible == true)
            {
                _onResult(true); // Umschalten hat geholfen
            }
            else
            {
                SetSoftware(false); // war wohl etwas anderes -> zurück zur Grafikkarte
                _onResult(false);
            }
            return;
        }

        if (visible == true)
        {
            _timer.Stop(); // alles gut
            return;
        }

        if (++_failures >= Attempts)
        {
            SetSoftware(true);
            _switched = true;
        }
    }

    /// <summary>true/false = Akzentfarbe sichtbar ja/nein, null = gerade nicht messbar.</summary>
    private bool? AccentVisible()
    {
        if (!_window.IsVisible || _window.WindowState == WindowState.Minimized)
            return null;

        IntPtr hwnd = new WindowInteropHelper(_window).Handle;
        if (hwnd == IntPtr.Zero || GetForegroundWindow() != hwnd)
            return null;

        FrameworkElement? probe = _probe();
        if (probe is null || !probe.IsVisible || probe.ActualWidth < 20 || probe.ActualHeight < 10)
            return null;

        if (Application.Current.Resources["AccentColor"] is not Color accent)
            return null;
        Color hover = Application.Current.Resources["AccentHoverColor"] is Color h ? h : accent;

        IntPtr dc = GetDC(IntPtr.Zero);
        if (dc == IntPtr.Zero)
            return null;
        try
        {
            int matches = 0;
            foreach (double fy in new[] { 0.3, 0.5, 0.7 })
            {
                Point screen = probe.PointToScreen(new Point(6, probe.ActualHeight * fy));
                uint pixel = GetPixel(dc, (int)screen.X, (int)screen.Y);
                if (pixel == 0xFFFFFFFF)
                    return null; // außerhalb des Bildschirms
                byte r = (byte)(pixel & 0xFF), g = (byte)((pixel >> 8) & 0xFF), b = (byte)((pixel >> 16) & 0xFF);
                if (Near(r, g, b, accent) || Near(r, g, b, hover))
                    matches++;
            }
            return matches >= 2;
        }
        catch
        {
            return null;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, dc);
        }
    }

    private static bool Near(byte r, byte g, byte b, Color c) =>
        Math.Abs(r - c.R) + Math.Abs(g - c.G) + Math.Abs(b - c.B) <= Tolerance;

    private bool IsSoftware() =>
        RenderOptions.ProcessRenderMode == RenderMode.SoftwareOnly ||
        (PresentationSource.FromVisual(_window) as HwndSource)?.CompositionTarget?.RenderMode == RenderMode.SoftwareOnly;

    private void SetSoftware(bool software)
    {
        if (PresentationSource.FromVisual(_window) is HwndSource { CompositionTarget: { } target })
        {
            target.RenderMode = software ? RenderMode.SoftwareOnly : RenderMode.Default;
            _window.InvalidateVisual();
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);

    [DllImport("gdi32.dll")]
    private static extern uint GetPixel(IntPtr dc, int x, int y);
}
