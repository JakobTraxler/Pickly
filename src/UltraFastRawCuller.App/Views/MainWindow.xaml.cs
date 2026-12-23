using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using UltraFastRawCuller.App.Infrastructure;
using UltraFastRawCuller.App.ViewModels;
using UltraFastRawCuller.Core.Configuration;

namespace UltraFastRawCuller.App.Views;

public partial class MainWindow : Window
{
    private KeyGestureMap _keyMap;
    private MainViewModel? _vm;
    private bool _isFullscreen;
    private readonly RenderWatchdog _watchdog;
    private readonly System.Windows.Threading.DispatcherTimer _cardTimer = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private WindowState _stateBeforeFullscreen;

    public MainWindow()
    {
        InitializeComponent();
        _keyMap = new KeyGestureMap(App.Settings.KeyBindings);

        AppSettings s = App.Settings;
        Width = Math.Max(MinWidth, s.WindowWidth);
        Height = Math.Max(MinHeight, s.WindowHeight);
        if (s.WindowMaximized)
            WindowState = WindowState.Maximized;
        SidebarColumn.Width = new GridLength(s.SidebarWidth);

        DataContextChanged += (_, e) => Attach(e.NewValue as MainViewModel);
        SidebarSplitter.DragCompleted += (_, _) => App.Settings.SidebarWidth = SidebarColumn.ActualWidth;
        Loaded += (_, _) => _vm?.NotifyDpiChanged();
        SourceInitialized += (_, _) => (PresentationSource.FromVisual(this) as HwndSource)?.AddHook(OnWindowMessage);
        _cardTimer.Tick += (_, _) =>
        {
            _cardTimer.Stop();
            _ = _vm?.RefreshCardsAsync();
        };
        DpiChanged += (_, _) => _vm?.NotifyDpiChanged();
        Closing += OnClosing;

        // Automatische Erkennung „weißes Fenster“ -> Software-Rendering (ohne Zutun des Nutzers)
        _watchdog = new RenderWatchdog(this, () => Sidebar.Visibility == Visibility.Visible ? Sidebar.BrowseButton : null, OnWatchdogResult);
        ContentRendered += (_, _) => _watchdog.Start(TimeSpan.FromMilliseconds(1200));
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
        Closed += (_, _) => Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
    }

    /// <summary>Windows meldet neue/entfernte Laufwerke – kurz warten, dann nach Speicherkarten sehen.</summary>
    private IntPtr OnWindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int deviceChange = 0x0219;
        if (message == deviceChange)
        {
            _cardTimer.Stop();
            _cardTimer.Start();
        }
        return IntPtr.Zero;
    }

    private void OnPowerModeChanged(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode == Microsoft.Win32.PowerModes.Resume)
            Dispatcher.BeginInvoke(() => _watchdog.Start(TimeSpan.FromSeconds(2)));
    }

    private void OnWatchdogResult(bool fixedBySoftware)
    {
        if (!fixedBySoftware)
            return;
        App.Settings.SoftwareRendering = true;
        SettingsStore.Save(App.Settings);
        _vm?.ShowToast("Grafikproblem erkannt – Pickly läuft jetzt im Kompatibilitätsmodus (ohne Grafikkarte). " +
                       "Umschalten jederzeit mit Strg+Umschalt+R oder in den Einstellungen.");
    }

    private void Attach(MainViewModel? vm)
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.SettingsApplied -= OnSettingsApplied;
        }
        _vm = vm;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnVmPropertyChanged;
            _vm.SettingsApplied += OnSettingsApplied;
        }
    }

    private void OnSettingsApplied() => _keyMap = new KeyGestureMap(App.Settings.KeyBindings);

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.IsSpeedMode) || _vm is null)
            return;

        // Im Speed-Modus Seitenleiste ausblenden -> maximale Bildfläche.
        if (_vm.IsSpeedMode)
        {
            App.Settings.SidebarWidth = SidebarColumn.ActualWidth > 0 ? SidebarColumn.ActualWidth : App.Settings.SidebarWidth;
            SidebarColumn.Width = new GridLength(0);
            SidebarSplitter.Visibility = Visibility.Collapsed;
            Sidebar.Visibility = Visibility.Collapsed;
            Speed.FocusImage();
        }
        else
        {
            SidebarColumn.Width = new GridLength(App.Settings.SidebarWidth);
            SidebarSplitter.Visibility = Visibility.Visible;
            Sidebar.Visibility = Visibility.Visible;
            Gallery.FocusGallery();
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (_vm is null || e.Handled)
            return;

        // Strg + Umschalt + R: Rendering sofort umschalten (Rettung bei weißem Fenster – geht auch „blind“).
        if (e.Key == Key.R && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            ToggleRenderMode();
            e.Handled = true;
            return;
        }

        // Beim Tippen in Textfeldern nichts abfangen.
        if (Keyboard.FocusedElement is TextBox or ComboBox or ComboBoxItem or MenuItem)
            return;

        // Im Ordnerbaum / in den Favoriten bleiben die Pfeiltasten dort.
        if (Keyboard.FocusedElement is TreeViewItem or ListBoxItem &&
            e.Key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Enter)
            return;

        // Beim Sichten: Z halten = Lupe, kurz tippen = Zoom an/aus (Strg+Z bleibt Rückgängig)
        if (_vm.IsSpeedMode && !_vm.IsCompare && e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (!e.IsRepeat)
                Speed.LoupeDown();
            e.Handled = true;
            return;
        }

        KeyAction? action = _keyMap.Match(e);
        if (action == KeyAction.ToggleFullscreen)
        {
            ToggleFullscreen();
            e.Handled = true;
            return;
        }

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (_vm.HandleKey(action, key, Keyboard.Modifiers))
            e.Handled = true;
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e);
        if (e.Key == Key.Z && _vm?.IsSpeedMode == true)
        {
            Speed.LoupeUp();
            e.Handled = true;
        }
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        Speed.CancelLoupe();
    }

    private void ToggleRenderMode()
    {
        if (PresentationSource.FromVisual(this) is not HwndSource source || source.CompositionTarget is null)
            return;

        bool toSoftware = source.CompositionTarget.RenderMode != RenderMode.SoftwareOnly;
        source.CompositionTarget.RenderMode = toSoftware ? RenderMode.SoftwareOnly : RenderMode.Default;
        App.Settings.SoftwareRendering = toSoftware;
        SettingsStore.Save(App.Settings);
        InvalidateVisual();

        _vm?.ShowToast(toSoftware
            ? "Kompatibilitätsmodus eingeschaltet (ohne Grafikkarte) – bleibt auch beim nächsten Start aktiv. Strg+Umschalt+R schaltet zurück."
            : "Grafikkarten-Rendering wieder eingeschaltet. Strg+Umschalt+R schaltet zurück.");
    }

    private void ToggleFullscreen()
    {
        if (_isFullscreen)
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = _stateBeforeFullscreen;
            _isFullscreen = false;
        }
        else
        {
            _stateBeforeFullscreen = WindowState;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Normal; // nötig, damit Maximized die Taskleiste überdeckt
            WindowState = WindowState.Maximized;
            _isFullscreen = true;
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_vm is { IsBusy: true } && !Dialogs.Confirm(this, "Pickly beenden", "Es werden gerade Bilder kopiert. Trotzdem beenden? Der Rest wird dann nicht kopiert.", "Beenden", danger: true))
        {
            e.Cancel = true;
            return;
        }

        AppSettings s = App.Settings;
        s.WindowMaximized = WindowState == WindowState.Maximized && !_isFullscreen;
        if (WindowState == WindowState.Normal)
        {
            s.WindowWidth = ActualWidth;
            s.WindowHeight = ActualHeight;
        }
        if (SidebarColumn.ActualWidth > 0)
            s.SidebarWidth = SidebarColumn.ActualWidth;
        SettingsStore.Save(s);
    }
}
