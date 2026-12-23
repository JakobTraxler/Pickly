using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using UltraFastRawCuller.App.Models;
using UltraFastRawCuller.App.ViewModels;
using UltraFastRawCuller.Core.Integration;
using UltraFastRawCuller.Core.Models;

namespace UltraFastRawCuller.App.Views;

public partial class GalleryView : UserControl
{
    private ScrollViewer? _scroller;
    private MainViewModel? _vm;
    private readonly DispatcherTimer _visibleTimer;

    public GalleryView()
    {
        InitializeComponent();

        // Sichtbaren Bereich gebündelt melden (max. ~60× pro Sekunde, immer auch nach dem letzten Scroll-Ereignis).
        _visibleTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        _visibleTimer.Tick += (_, _) =>
        {
            _visibleTimer.Stop();
            ReportVisibleRows();
        };

        Loaded += (_, _) =>
        {
            _scroller ??= FindChild<ScrollViewer>(Rows);
            if (_scroller is not null)
            {
                _scroller.ScrollChanged -= OnScrollChanged;
                _scroller.ScrollChanged += OnScrollChanged;
            }
            UpdateColumns();
            ScheduleVisibleReport();
        };
        Rows.SizeChanged += (_, _) => UpdateColumns();
        Rows.PreviewMouseWheel += OnMouseWheel;
        DataContextChanged += (_, e) => Attach(e.NewValue as MainViewModel);
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
                ScheduleVisibleReport();
        };
    }

    public void FocusGallery() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Focus());

    private void Attach(MainViewModel? vm)
    {
        if (_vm is not null)
        {
            _vm.GalleryLayoutChanged -= ScheduleVisibleReport;
            _vm.ScrollIntoViewRequested -= ScrollIntoView;
            _vm.PropertyChanged -= OnVmPropertyChanged;
        }
        _vm = vm;
        if (_vm is not null)
        {
            _vm.GalleryLayoutChanged += ScheduleVisibleReport;
            _vm.ScrollIntoViewRequested += ScrollIntoView;
            _vm.PropertyChanged += OnVmPropertyChanged;
        }
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.ThumbnailSize) or nameof(MainViewModel.CellWidth))
            UpdateColumns();
        else if (e.PropertyName is nameof(MainViewModel.RowHeight))
            ScheduleVisibleReport();
    }

    // ================================================================== Spalten & sichtbarer Bereich

    private void UpdateColumns()
    {
        if (_vm is null || Rows.ActualWidth <= 0)
            return;
        double available = Rows.ActualWidth - Rows.Padding.Left - Rows.Padding.Right - 14; // Scrollleiste
        int columns = (int)Math.Floor(available / Math.Max(1, _vm.CellOuterWidth));
        _vm.SetColumnCount(Math.Max(1, columns));
        ScheduleVisibleReport();
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e) => ScheduleVisibleReport();

    private void ScheduleVisibleReport()
    {
        if (!_visibleTimer.IsEnabled)
            _visibleTimer.Start();
    }

    private void ReportVisibleRows()
    {
        if (_vm is null || !IsVisible)
            return;
        _scroller ??= FindChild<ScrollViewer>(Rows);
        if (_scroller is null)
            return;

        double rowHeight = Math.Max(1, _vm.RowHeight);
        double top = Math.Max(0, _scroller.VerticalOffset - Rows.Padding.Top);
        int first = (int)Math.Floor(top / rowHeight);
        int last = (int)Math.Floor((top + Math.Max(rowHeight, _scroller.ViewportHeight)) / rowHeight);
        _vm.SetVisibleRows(first, last);
    }

    private void ScrollIntoView(PhotoItem photo)
    {
        if (_vm is null || photo.GalleryIndex < 0)
            return;

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            _scroller ??= FindChild<ScrollViewer>(Rows);
            if (_scroller is null)
                return;

            int row = photo.GalleryIndex / Math.Max(1, _vm.ColumnCount);
            double rowTop = row * _vm.RowHeight;
            double rowBottom = rowTop + _vm.RowHeight;
            double viewTop = _scroller.VerticalOffset;
            double viewBottom = viewTop + _scroller.ViewportHeight;

            if (rowTop < viewTop)
                _scroller.ScrollToVerticalOffset(rowTop);
            else if (rowBottom > viewBottom)
                _scroller.ScrollToVerticalOffset(rowBottom - _scroller.ViewportHeight + Rows.Padding.Top + Rows.Padding.Bottom);
        });
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_vm is null)
            return;

        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            int step = Math.Max(20, (int)(_vm.ThumbnailSize * 0.12));
            _vm.ThumbnailSize += e.Delta > 0 ? step : -step; // Strg + Mausrad = Kachelgröße (proportional)
            e.Handled = true;
            return;
        }

        _scroller ??= FindChild<ScrollViewer>(Rows);
        if (_scroller is null)
            return;
        // Größere Schritte als Standard (48 px), damit große Kacheln flott scrollen.
        _scroller.ScrollToVerticalOffset(_scroller.VerticalOffset - e.Delta * (_vm.RowHeight / 240.0) * 1.1);
        e.Handled = true;
    }

    // ================================================================== Maus

    private void OnCellMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_vm is null || (sender as FrameworkElement)?.DataContext is not PhotoItem photo)
            return;

        Focus();
        if (e.ClickCount >= 2)
        {
            _vm.StartSpeedAt(photo); // Doppelklick: ab diesem Bild bewerten
        }
        else
        {
            _vm.GalleryClick(photo, Keyboard.Modifiers);
        }
        e.Handled = true;
    }

    private void OnCellRightClick(object sender, MouseButtonEventArgs e)
    {
        if (_vm is null || (sender as FrameworkElement)?.DataContext is not PhotoItem photo)
            return;

        _vm.EnsureSelectedForContext(photo);
        MainViewModel vm = _vm;
        int count = vm.SelectedCount;
        string suffix = count > 1 ? $" ({count})" : "";

        var menu = new ContextMenu { PlacementTarget = (UIElement)sender };
        menu.Items.Add(SidebarView.MenuItemFor("Passt" + suffix, "check", "Pick", () => vm.RateSelection(PhotoRating.Pick), "D / P"));
        menu.Items.Add(SidebarView.MenuItemFor("Raus" + suffix, "x", "Reject", () => vm.RateSelection(PhotoRating.Reject), "A / X"));
        menu.Items.Add(SidebarView.MenuItemFor("Vielleicht" + suffix, "maybe", "Maybe", () => vm.RateSelection(PhotoRating.Maybe), "S"));
        menu.Items.Add(SidebarView.MenuItemFor("Bewertung löschen" + suffix, "clear", "TextSecondary", () => vm.RateSelection(PhotoRating.Unrated), "Rücktaste"));
        menu.Items.Add(new Separator());
        menu.Items.Add(SidebarView.MenuItemFor("Ab hier bewerten", "bolt", "Accent", () => vm.StartSpeedAt(photo), "Doppelklick"));
        menu.Items.Add(SidebarView.MenuItemFor(vm.EditorButtonText, "external", "Blue",
            () => vm.OpenInEditorCommand.Execute(null)));
        menu.Items.Add(SidebarView.MenuItemFor("Im Explorer zeigen", "folder", "Teal", () => EditorLauncher.OpenInExplorer(vm.FolderPath, photo.FilePath)));
        menu.Items.Add(new Separator());
        menu.Items.Add(SidebarView.MenuItemFor((vm.IsCard ? "Auf den PC kopieren …" : "In Unterordner verschieben …") + suffix, vm.IsCard ? "download" : "folder-move", "Teal", () => vm.MoveSelectionCommand.Execute(null)));
        if (!vm.IsCard)
            menu.Items.Add(SidebarView.MenuItemFor("In den Papierkorb" + suffix, "trash", "Reject", () => vm.DeleteSelectionCommand.Execute(null), "Entf"));
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        if (_vm is null)
            return;
        MainViewModel vm = _vm;

        var menu = new ContextMenu { PlacementTarget = MoreButton, Placement = PlacementMode.Bottom };
        if (vm.IsCard)
        {
            menu.Items.Add(SidebarView.MenuItemFor($"{MainViewModel.FotoCount(vm.PickCount)} auf den PC kopieren …", "download", "Pick", () => vm.MovePicksCommand.Execute(null)));
            menu.Items.Add(new Separator());
        }
        else
        {
            menu.Items.Add(SidebarView.MenuItemFor($"{MainViewModel.FotoCount(vm.PickCount)} nach „{App.Settings.PickFolderName}“ verschieben …", "folder-move", "Pick", () => vm.MovePicksCommand.Execute(null)));
            menu.Items.Add(SidebarView.MenuItemFor($"{MainViewModel.FotoCount(vm.RejectCount)} nach „{App.Settings.RejectFolderName}“ verschieben …", "folder-move", "Reject", () => vm.MoveRejectsCommand.Execute(null)));
            menu.Items.Add(SidebarView.MenuItemFor($"{MainViewModel.FotoCount(vm.RejectCount)} „Raus“ in den Papierkorb …", "trash", "Reject", () => vm.DeleteRejectsCommand.Execute(null)));
            menu.Items.Add(new Separator());
            menu.Items.Add(SidebarView.MenuItemFor("Bewertungen als XMP schreiben", "tag", "Violet", () => vm.ExportXmpCommand.Execute(null)));
        }
        menu.Items.Add(SidebarView.MenuItemFor("Alle auswählen", "check-square", "Accent", vm.SelectAll, "Strg + A"));
        menu.Items.Add(SidebarView.MenuItemFor("Neu einlesen", "refresh", "TextSecondary", () => vm.RefreshCommand.Execute(null), "F5"));
        menu.IsOpen = true;
    }

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, i);
            if (child is T typed)
                return typed;
            if (FindChild<T>(child) is { } result)
                return result;
        }
        return null;
    }
}
