using System.Windows;
using System.Windows.Input;
using UltraFastRawCuller.App.ViewModels;

namespace UltraFastRawCuller.App.Views;

public partial class SettingsWindow : Window
{
    private bool _capturing;

    public SettingsWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is SettingsViewModel vm)
                vm.CaptureRequested += (_, _) => _capturing = true;
        };
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (_capturing && DataContext is SettingsViewModel vm)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (vm.CompleteCapture(key, Keyboard.Modifiers))
                _capturing = false;
            e.Handled = true; // Taste nicht an Buttons weitergeben
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    private void OnSave(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
