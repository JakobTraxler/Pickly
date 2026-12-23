using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using UltraFastRawCuller.App.ViewModels;

namespace UltraFastRawCuller.App.Views;

/// <summary>Bilder einer Serie nebeneinander.</summary>
public partial class CompareView : UserControl
{
    public CompareView() => InitializeComponent();

    private void OnItemMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not MainViewModel vm || (sender as FrameworkElement)?.DataContext is not CompareItem item)
            return;
        vm.FocusCompare(item.Photo);
        if (e.ClickCount == 2)
            vm.CompareBestOfCommand.Execute(item);
        e.Handled = true;
    }
}
