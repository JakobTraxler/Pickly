using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using UltraFastRawCuller.App.Controls;
using UltraFastRawCuller.App.ViewModels;
using UltraFastRawCuller.Core.Integration;

namespace UltraFastRawCuller.App.Views;

/// <summary>Seitenleiste: Favoriten, zuletzt verwendet, Ordnerbaum (lädt Unterordner erst beim Aufklappen).</summary>
public partial class SidebarView : UserControl
{
    private static readonly object Placeholder = new();
    private bool _suppressSelection;

    public SidebarView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (FolderTree.Items.Count == 0)
                BuildRoots();
        };
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    // ================================================================== Ordnerbaum

    private void BuildRoots()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var roots = new List<(string Path, string Name, string Icon, string Color)>
        {
            (Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Bilder", "image", "Pinkish"),
            (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Desktop", "monitor", "Blue"),
            (Path.Combine(profile, "Downloads"), "Downloads", "download", "Teal"),
        };

        string? oneDrive = Environment.GetEnvironmentVariable("OneDrive");
        if (!string.IsNullOrEmpty(oneDrive))
            roots.Add((oneDrive, "OneDrive", "layers", "Blue"));

        foreach ((string path, string name, string icon, string color) in roots)
        {
            if (Directory.Exists(path))
                FolderTree.Items.Add(CreateNode(path, name, icon, color));
        }

        foreach (DriveInfo drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady)
                    continue;
                string label = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                    ? drive.Name.TrimEnd('\\')
                    : $"{drive.VolumeLabel} ({drive.Name.TrimEnd('\\')})";
                string icon = drive.DriveType == DriveType.Removable ? "camera" : "drive";
                FolderTree.Items.Add(CreateNode(drive.RootDirectory.FullName, label, icon, "TextSecondary"));
            }
            catch
            {
                // Laufwerk nicht bereit.
            }
        }
    }

    private TreeViewItem CreateNode(string path, string name, string icon = "folder", string colorKey = "Amber")
    {
        var iconElement = new Icon { Kind = icon, Size = 16 };
        iconElement.SetResourceReference(Icon.ForegroundProperty, colorKey);

        var text = new TextBlock
        {
            Text = name,
            Margin = new Thickness(7, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(iconElement);
        header.Children.Add(text);

        var item = new TreeViewItem { Header = header, Tag = path, ToolTip = path };
        item.Items.Add(Placeholder);
        item.Expanded += OnNodeExpanded;
        item.ContextMenu = BuildFolderMenu(path);
        return item;
    }

    private async void OnNodeExpanded(object sender, RoutedEventArgs e)
    {
        if (sender is not TreeViewItem item || !ReferenceEquals(e.OriginalSource, item))
            return;
        if (item.Items.Count != 1 || item.Items[0] != Placeholder || item.Tag is not string path)
            return;

        List<string> children = await Task.Run(() => ListSubfolders(path));
        item.Items.Clear();
        foreach (string child in children)
            item.Items.Add(CreateNode(child, Path.GetFileName(child)));
    }

    private static List<string> ListSubfolders(string path)
    {
        try
        {
            return new DirectoryInfo(path)
                .EnumerateDirectories("*", new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
                })
                .Where(d => !d.Name.StartsWith('.') && !d.Name.StartsWith('$'))
                .Select(d => d.FullName)
                .OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch
        {
            return new List<string>();
        }
    }

    private void OnTreeSelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_suppressSelection || e.NewValue is not TreeViewItem { Tag: string path } || Vm is null)
            return;
        _ = Vm.LoadFolderAsync(path);
    }

    // ================================================================== Favoriten / Zuletzt

    private void OnFolderEntryClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source || FindAncestor<ButtonBase>(source) is not null)
            return; // Klick auf „entfernen“

        if (FindAncestor<ListBoxItem>(source)?.DataContext is FolderEntry entry && Vm is not null)
        {
            _ = Vm.LoadFolderAsync(entry.Path);
            ClearTreeSelection();
        }
    }

    private void ClearTreeSelection()
    {
        if (FolderTree.SelectedItem is TreeViewItem selected)
        {
            _suppressSelection = true;
            selected.IsSelected = false;
            _suppressSelection = false;
        }
    }

    protected override void OnPreviewMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseRightButtonUp(e);
        if (e.OriginalSource is DependencyObject source &&
            FindAncestor<ListBoxItem>(source)?.DataContext is FolderEntry entry)
        {
            ContextMenu menu = BuildFolderMenu(entry.Path);
            menu.PlacementTarget = this;
            menu.IsOpen = true;
            e.Handled = true;
        }
    }

    private ContextMenu BuildFolderMenu(string path)
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) =>
        {
            menu.Items.Clear();
            bool isFavorite = Vm?.IsFavorite(path) == true;
            menu.Items.Add(MenuItemFor("Öffnen", "folder-open", "Accent", () => _ = Vm?.LoadFolderAsync(path)));
            menu.Items.Add(MenuItemFor(isFavorite ? "Aus Favoriten entfernen" : "Als Favorit merken", "star", "Amber",
                () => Vm?.ToggleFavorite(path)));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuItemFor("Im Explorer öffnen", "external", "TextSecondary", () => EditorLauncher.OpenInExplorer(path)));
        };
        menu.Items.Add(new MenuItem()); // Platzhalter, damit das Menü öffnet
        return menu;
    }

    internal static MenuItem MenuItemFor(string header, string icon, string colorKey, Action action, string? gesture = null)
    {
        var iconElement = new Icon { Kind = icon, Size = 16 };
        iconElement.SetResourceReference(Icon.ForegroundProperty, colorKey);
        var item = new MenuItem { Header = header, Icon = iconElement, InputGestureText = gesture ?? "" };
        item.Click += (_, _) => action();
        return item;
    }

    internal static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
                return match;
            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
        return null;
    }
}
