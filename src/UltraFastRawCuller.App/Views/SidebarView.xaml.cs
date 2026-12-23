using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using UltraFastRawCuller.App.Controls;
using UltraFastRawCuller.App.ViewModels;
using UltraFastRawCuller.Core.Integration;
using UltraFastRawCuller.Core.Storage;

namespace UltraFastRawCuller.App.Views;

/// <summary>
/// Seitenleiste: Speicherkarten, Favoriten, zuletzt verwendet und Ordnerbaum. Alle Einträge lassen sich aufklappen,
/// wenn es Unterordner gibt (z. B. „Passt“); Unterordner werden erst beim Aufklappen gelesen.
/// </summary>
public partial class SidebarView : UserControl
{
    private static readonly object Placeholder = new();
    private bool _suppressSelection;
    private MainViewModel? _vm;

    public SidebarView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) => Attach(e.NewValue as MainViewModel);
        Loaded += (_, _) =>
        {
            if (FolderTree.Items.Count == 0)
                BuildRoots();
        };
    }

    private IEnumerable<TreeView> Trees => new[] { RecentTree, FavoritesTree, CardTree, FolderTree };

    private void Attach(MainViewModel? vm)
    {
        if (_vm is not null)
            return; // es gibt genau ein ViewModel pro Fenster
        _vm = vm;
        if (vm is null)
            return;

        Bind(vm.Cards, CardTree, "camera", "Teal", null);
        Bind(vm.Favorites, FavoritesTree, "star", "Amber", vm.ToggleFavorite);
        Bind(vm.Recents, RecentTree, "clock", "Blue", vm.RemoveRecent);
        vm.FolderLoaded += OnFolderLoaded;
        vm.FoldersChanged += OnFoldersChanged;
    }

    // ================================================================== Listen als aufklappbare Bäume

    private void Bind(ObservableCollection<FolderEntry> entries, TreeView tree, string icon, string color, Action<string>? remove)
    {
        // Die Listen werden mit Clear + Add neu gefüllt: erst abgleichen, wenn alles drin ist.
        bool pending = false;
        entries.CollectionChanged += (_, _) =>
        {
            if (pending)
                return;
            pending = true;
            Dispatcher.BeginInvoke(() =>
            {
                pending = false;
                Sync();
            });
        };
        Sync();

        // Vorhandene Einträge wiederverwenden: So bleiben sie aufgeklappt, wenn sich nur die Reihenfolge ändert.
        void Sync()
        {
            var known = tree.Items.OfType<TreeViewItem>().ToDictionary(i => (string)i.Tag, StringComparer.OrdinalIgnoreCase);
            List<TreeViewItem> wanted = entries
                .Select(e => known.TryGetValue(e.Path, out TreeViewItem? item) ? item : CreateRoot(e, icon, color, remove)).ToList();
            if (wanted.SequenceEqual(tree.Items.OfType<TreeViewItem>()))
                return;
            _suppressSelection = true;
            tree.Items.Clear();
            foreach (TreeViewItem item in wanted)
                tree.Items.Add(item);
            _suppressSelection = false;
        }
    }

    private TreeViewItem CreateRoot(FolderEntry entry, string icon, string color, Action<string>? remove)
    {
        TreeViewItem item = CreateNode(entry.Path, entry.Name, icon, color, hasChildren: false, remove);
        _ = UpdateExpanderAsync(item);
        return item;
    }

    /// <summary>Pfeil zum Aufklappen nur zeigen, wenn es Unterordner gibt.</summary>
    private static async Task UpdateExpanderAsync(TreeViewItem item)
    {
        string path = (string)item.Tag;
        bool has = await Task.Run(() => FileOrganizer.Subfolders(path).Count > 0);
        if (has && item.Items.Count == 0)
            item.Items.Add(Placeholder);
        else if (!has)
            item.Items.Clear();
    }

    private async void OnFolderLoaded(string folder)
    {
        await Dispatcher.InvokeAsync(() => { }); // erst den Listenabgleich abwarten
        // Eintrag in „Zuletzt“/„Favoriten“ aufklappen, damit „Passt“ & Co. gleich sichtbar sind.
        TreeViewItem? root = FindNode(RecentTree, folder) ?? FindNode(FavoritesTree, folder);
        if (root is not null)
        {
            if (!root.IsExpanded)
                await UpdateExpanderAsync(root);
            root.IsExpanded = true;
        }
        Highlight(folder);
    }

    private async void OnFoldersChanged(string folder)
    {
        await Dispatcher.InvokeAsync(() => { });
        foreach (TreeView tree in Trees)
        {
            if (FindNode(tree, folder) is not { } node)
                continue;
            if (node.IsExpanded)
                await FillAsync(node);
            else
            {
                node.Items.Clear();
                await UpdateExpanderAsync(node);
                if (!ReferenceEquals(tree, FolderTree))
                    node.IsExpanded = true; // neuer Unterordner: gleich zeigen
            }
        }
        if (_vm is { HasFolder: true })
            Highlight(_vm.FolderPath);
    }

    /// <summary>Den geöffneten Ordner markieren, ohne ihn noch einmal zu laden.</summary>
    private void Highlight(string folder)
    {
        _suppressSelection = true;
        TreeViewItem? target = null;
        foreach (TreeView tree in Trees)
        {
            if (tree.SelectedItem is TreeViewItem selected)
            {
                if (target is null && SamePath((string)selected.Tag, folder))
                    target = selected;
                else
                    selected.IsSelected = false;
            }
        }
        if (target is null && Trees.Where(t => !ReferenceEquals(t, FolderTree)).Select(t => FindNode(t, folder)).FirstOrDefault(n => n is not null) is { } node)
            node.IsSelected = true;
        _suppressSelection = false;
    }

    private static TreeViewItem? FindNode(ItemsControl parent, string folder)
    {
        foreach (TreeViewItem item in parent.Items.OfType<TreeViewItem>())
        {
            if (SamePath((string)item.Tag, folder))
                return item;
            if (FindNode(item, folder) is { } inner)
                return inner;
        }
        return null;
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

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
                FolderTree.Items.Add(CreateNode(path, name, icon, color, hasChildren: true));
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
                FolderTree.Items.Add(CreateNode(drive.RootDirectory.FullName, label, icon, "TextSecondary", hasChildren: true));
            }
            catch
            {
                // Laufwerk nicht bereit.
            }
        }
    }

    private TreeViewItem CreateNode(string path, string name, string icon, string colorKey, bool hasChildren, Action<string>? remove = null)
    {
        var iconElement = new Icon { Kind = icon, Size = 16, Filled = icon == "star" };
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
        if (hasChildren)
            item.Items.Add(Placeholder);
        item.Expanded += OnNodeExpanded;
        item.ContextMenu = BuildFolderMenu(path, remove);
        return item;
    }

    private async void OnNodeExpanded(object sender, RoutedEventArgs e)
    {
        if (sender is TreeViewItem item && ReferenceEquals(e.OriginalSource, item) &&
            item.Items.Count == 1 && item.Items[0] == Placeholder)
            await FillAsync(item);
    }

    /// <summary>Unterordner einlesen; schon vorhandene Knoten bleiben (und bleiben aufgeklappt).</summary>
    private async Task FillAsync(TreeViewItem item)
    {
        string path = (string)item.Tag;
        List<(string Path, bool HasChildren)> children = await Task.Run(() =>
            FileOrganizer.Subfolders(path).Select(p => (p, FileOrganizer.Subfolders(p).Count > 0)).ToList());

        var known = item.Items.OfType<TreeViewItem>().ToDictionary(i => (string)i.Tag, StringComparer.OrdinalIgnoreCase);
        List<TreeViewItem> wanted = children.Select(c => known.TryGetValue(c.Path, out TreeViewItem? node)
            ? node
            : CreateNode(c.Path, Path.GetFileName(c.Path), "folder", "Amber", c.HasChildren)).ToList();
        _suppressSelection = true;
        item.Items.Clear();
        foreach (TreeViewItem child in wanted)
            item.Items.Add(child);
        _suppressSelection = false;
        if (_vm is { HasFolder: true, IsLoading: false })
            Highlight(_vm.FolderPath);
    }

    private void OnTreeSelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_suppressSelection || e.NewValue is not TreeViewItem { Tag: string path } || _vm is null)
            return;

        // Es gibt vier Bäume, aber nur eine Auswahl.
        _suppressSelection = true;
        foreach (TreeView tree in Trees)
        {
            if (!ReferenceEquals(tree, sender) && tree.SelectedItem is TreeViewItem other)
                other.IsSelected = false;
        }
        _suppressSelection = false;
        _ = _vm.LoadFolderAsync(path);
    }

    private ContextMenu BuildFolderMenu(string path, Action<string>? remove)
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) =>
        {
            menu.Items.Clear();
            bool isFavorite = _vm?.IsFavorite(path) == true;
            menu.Items.Add(MenuItemFor("Öffnen", "folder-open", "Accent", () => _ = _vm?.LoadFolderAsync(path)));
            menu.Items.Add(MenuItemFor(isFavorite ? "Aus Favoriten entfernen" : "Als Favorit merken", "star", "Amber",
                () => _vm?.ToggleFavorite(path)));
            if (remove is not null && _vm?.Recents.Any(r => SamePath(r.Path, path)) == true && !isFavorite)
                menu.Items.Add(MenuItemFor("Aus der Liste entfernen", "x", "TextSecondary", () => remove(path)));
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

    /// <summary>Die Bäume haben keine eigene Bildlaufleiste: Mausrad an die Seitenleiste weitergeben.</summary>
    private void OnTreeMouseWheel(object sender, MouseWheelEventArgs e)
    {
        Scroller.ScrollToVerticalOffset(Scroller.VerticalOffset - e.Delta / 2.0);
        e.Handled = true;
    }
}
