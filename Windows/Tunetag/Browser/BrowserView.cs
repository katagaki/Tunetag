using System.Diagnostics;
using System.Text.Json.Nodes;
using CommunityToolkit.WinUI.UI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Tunetag.Engine;

namespace Tunetag.Browser;

/// The files of the selected sidebar item, as a grid of tiles or a list with a column for each tag.
public sealed class BrowserView : Grid
{
    const string TileTemplate = """
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
            <StackPanel Width="104" Height="112" Spacing="4" Padding="0,6,0,0" ToolTipService.ToolTip="{Binding Name}">
                <Border Width="72" Height="72" CornerRadius="8" HorizontalAlignment="Center"
                        Background="{ThemeResource SubtleFillColorSecondaryBrush}">
                    <Grid>
                        <FontIcon Glyph="&#xEC4F;" FontSize="28" Foreground="{ThemeResource TextFillColorTertiaryBrush}" />
                        <Image Source="{Binding Thumbnail}" Stretch="UniformToFill" />
                    </Grid>
                </Border>
                <TextBlock Text="{Binding Name}" FontSize="12" TextAlignment="Center" TextWrapping="Wrap"
                           MaxLines="2" TextTrimming="CharacterEllipsis" Margin="2,0,2,0" />
            </StackPanel>
        </DataTemplate>
        """;

    const string SectionHeaderTemplate = """
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
            <Grid Margin="4,8,4,4">
                <Grid.RowDefinitions>
                    <RowDefinition Height="Auto" />
                    <RowDefinition Height="Auto" />
                </Grid.RowDefinitions>
                <StackPanel Orientation="Horizontal" Spacing="6" Margin="0,0,0,6">
                    <FontIcon Glyph="&#xE8B7;" FontSize="12" Foreground="{ThemeResource TextFillColorSecondaryBrush}" VerticalAlignment="Center" />
                    <TextBlock Text="{Binding Title}" FontSize="12" FontWeight="SemiBold"
                               Foreground="{ThemeResource TextFillColorSecondaryBrush}" TextTrimming="CharacterEllipsis" VerticalAlignment="Center" />
                </StackPanel>
                <Border Grid.Row="1" Height="1" Background="{ThemeResource DividerStrokeColorDefaultBrush}" />
            </Grid>
        </DataTemplate>
        """;

    sealed class BrowserSection(string title, string folderPath, List<FileItem> items)
    {
        public string Title { get; } = title;
        public string FolderPath { get; } = folderPath;
        public List<FileItem> Items { get; } = items;
    }

    /// Scans that finish sooner than this don't show the preparing indicator, so quick folders don't flicker.
    static readonly TimeSpan PreparingDelay = TimeSpan.FromSeconds(1);

    readonly EngineClient engine = EngineClient.Shared;
    readonly GridView grid;
    readonly DataGrid list;
    readonly CollectionViewSource gridGroups = new() { IsSourceGrouped = true, ItemsPath = new PropertyPath("Items") };
    readonly CollectionViewSource listGroups = new() { IsSourceGrouped = true, ItemsPath = new PropertyPath("Items") };
    readonly TextBlock emptyLabel;
    readonly StackPanel preparing;
    readonly Dictionary<string, FileItem> items = new(StringComparer.OrdinalIgnoreCase);

    string? currentFolder;
    bool showsSubfolders;
    bool isSectioned;
    List<FileItem> files = new();
    List<BrowserSection> sections = new();
    List<FileItem> selection = new();
    ListColumn? sortColumn;
    bool sortAscending = true;
    bool applyingSelection;
    string viewMode = Preferences.ViewMode;
    CancellationTokenSource? scan;
    int tagGeneration;

    /// The folder the window opened, which the Folder column shows paths relative to.
    public string? RootFolder { get; set; }

    public event Action<IReadOnlyList<FileItem>>? SelectionChanged;
    public event Action<bool>? HasHiddenSubfoldersChanged;

    public BrowserView()
    {
        grid = new GridView
        {
            SelectionMode = ListViewSelectionMode.Extended,
            ItemTemplate = (DataTemplate)XamlReader.Load(TileTemplate),
            Padding = new Thickness(12),
            IsItemClickEnabled = false,
        };
        grid.GroupStyle.Add(new GroupStyle
        {
            HeaderTemplate = (DataTemplate)XamlReader.Load(SectionHeaderTemplate),
            HidesIfEmpty = true,
        });
        grid.SelectionChanged += (_, _) => TakeSelection(grid.SelectedItems.OfType<FileItem>());
        grid.RightTapped += OnRightTapped;

        list = new DataGrid
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            SelectionMode = DataGridSelectionMode.Extended,
            GridLinesVisibility = DataGridGridLinesVisibility.None,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            CanUserSortColumns = true,
            CanUserResizeColumns = true,
            CanUserReorderColumns = false,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            AlternatingRowBackground = Themed.Brush("SubtleFillColorTertiaryBrush"),
        };
        var clear = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        list.Resources["DataGridColumnHeaderBackgroundBrush"] = clear;
        list.Resources["DataGridColumnHeaderBackgroundColor"] = Microsoft.UI.Colors.Transparent;
        list.Resources["DataGridRowSelectedBackgroundOpacity"] = 0.35;
        list.Resources["DataGridRowSelectedHoveredBackgroundOpacity"] = 0.45;
        list.Resources["DataGridRowSelectedUnfocusedBackgroundOpacity"] = 0.25;
        list.Resources["DataGridRowSelectedHoveredUnfocusedBackgroundOpacity"] = 0.3;
        list.SelectionChanged += (_, _) => TakeSelection(list.SelectedItems.OfType<FileItem>());
        list.Sorting += OnSorting;
        list.LoadingRowGroup += OnLoadingRowGroup;
        list.RightTapped += OnRightTapped;

        emptyLabel = new TextBlock
        {
            Text = Loc.T("Browser.Empty"),
            Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"],
            Foreground = Themed.Brush("TextFillColorSecondaryBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        preparing = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        preparing.Children.Add(new ProgressRing { IsActive = true, Width = 16, Height = 16 });
        preparing.Children.Add(new TextBlock
        {
            Text = Loc.T("Browser.Preparing"),
            Foreground = Themed.Brush("TextFillColorSecondaryBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        });

        Children.Add(grid);
        Children.Add(list);
        Children.Add(emptyLabel);
        Children.Add(preparing);

        RebuildColumns();
        Preferences.ColumnsChanged += RebuildColumns;
        Unloaded += (_, _) => Preferences.ColumnsChanged -= RebuildColumns;
        UpdateVisibleView();
    }

    public string ViewMode
    {
        get => viewMode;
        set
        {
            if (viewMode == value) return;
            viewMode = value;
            Preferences.ViewMode = value;
            UpdateVisibleView();
            ApplySelection();
        }
    }

    public IReadOnlyList<FileItem> Selection => selection;

    public void SelectAll()
    {
        selection = files.ToList();
        ApplySelection();
        SelectionChanged?.Invoke(selection);
    }

    public void FocusFiles() => (viewMode == "grid" ? (Control)grid : list).Focus(FocusState.Programmatic);

    // MARK: - Files

    /// Lists a sidebar item's files in the background. Showing another item cancels the scan,
    /// and a scan that runs long shows a preparing indicator.
    /// Reloading the same item keeps the files that are still there selected.
    public async void Show(SidebarItem item, bool keepingSelection = false)
    {
        scan?.Cancel();
        var cancellation = scan = new CancellationTokenSource();
        var includingSubfolders = Preferences.IncludeSubfolders;
        currentFolder = item.Folder;
        var selectedPaths = keepingSelection ? selection.Select(file => file.Path).ToHashSet(StringComparer.OrdinalIgnoreCase) : new();
        if (!keepingSelection) ShowFiles(new(), includingSubfolders, selectedPaths);
        emptyLabel.Visibility = Visibility.Collapsed;
        _ = ShowPreparingAfterDelay(cancellation.Token);

        List<string> paths;
        bool hasHiddenSubfolders;
        try
        {
            (paths, hasHiddenSubfolders) = await Task.Run(() =>
            {
                var found = item.Folder != null
                    ? AudioFiles.InFolder(item.Folder, includingSubfolders, cancellation.Token)
                    : AudioFiles.InItems(item.Items, includingSubfolders, cancellation.Token);
                var hidden = !includingSubfolders && item.Folder != null && AudioFiles.Subfolders(item.Folder).Count > 0;
                return (found, hidden);
            });
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (cancellation.IsCancellationRequested) return;
        cancellation.Cancel();
        preparing.Visibility = Visibility.Collapsed;
        ShowFiles(paths.Select(Item).ToList(), includingSubfolders, selectedPaths);
        HasHiddenSubfoldersChanged?.Invoke(hasHiddenSubfolders);
    }

    FileItem Item(string path)
    {
        if (!items.TryGetValue(path, out var item))
        {
            item = new FileItem(path);
            items[path] = item;
        }
        item.Folder = FolderPath(path);
        return item;
    }

    /// The file's folder, starting from the opened folder's name, or the full path for files opened on their own.
    string FolderPath(string path)
    {
        var folder = Path.GetDirectoryName(path) ?? "";
        if (RootFolder == null) return folder;
        var root = RootFolder.TrimEnd(Path.DirectorySeparatorChar);
        if (!folder.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return folder;
        return AudioFiles.DisplayName(root) + folder[root.Length..];
    }

    void ShowFiles(List<FileItem> newFiles, bool includingSubfolders, HashSet<string> selectedPaths)
    {
        showsSubfolders = includingSubfolders;
        files = newFiles;
        RebuildSections();
        selection = files.Where(file => selectedPaths.Contains(file.Path)).ToList();
        ReloadViews();
        emptyLabel.Visibility = files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LoadTags();
        SelectionChanged?.Invoke(selection);
    }

    void RebuildSections()
    {
        if (!showsSubfolders || files.Count == 0)
        {
            sections = new();
            isSectioned = false;
            SortFiles(files);
            return;
        }

        var grouped = new Dictionary<string, List<FileItem>>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            var folder = (Path.GetDirectoryName(file.Path) ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!grouped.TryGetValue(folder, out var list)) grouped[folder] = list = new();
            list.Add(file);
        }

        var orderedFolders = grouped.Keys
            .Select(folder => (folder, parts: folder.Split(Path.DirectorySeparatorChar).Append("").ToArray()))
            .ToList();
        orderedFolders.Sort((a, b) => AudioFiles.PathOrder(a.parts, b.parts));

        var flattened = new List<FileItem>(files.Count);
        var builtSections = new List<BrowserSection>(orderedFolders.Count);
        foreach (var (folder, _) in orderedFolders)
        {
            var groupFiles = grouped[folder];
            SortFiles(groupFiles);
            flattened.AddRange(groupFiles);
            builtSections.Add(new BrowserSection(SectionTitle(folder), folder, groupFiles));
        }

        files = flattened;
        sections = builtSections;
        var currentNorm = currentFolder?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        isSectioned = builtSections.Count > 1 ||
                      (builtSections.Count == 1 && !string.Equals(builtSections[0].FolderPath, currentNorm, StringComparison.OrdinalIgnoreCase));
    }

    string SectionTitle(string folder)
    {
        var normFolder = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normCurrent = currentFolder?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (normCurrent != null && string.Equals(normFolder, normCurrent, StringComparison.OrdinalIgnoreCase))
            return AudioFiles.DisplayName(normFolder);
        var baseFolder = (currentFolder ?? RootFolder)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (baseFolder != null)
        {
            var prefix = baseFolder + Path.DirectorySeparatorChar;
            if (normFolder.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return string.Join(" / ", normFolder[prefix.Length..].Split(Path.DirectorySeparatorChar));
        }
        return AudioFiles.DisplayName(normFolder);
    }

    void OnLoadingRowGroup(object? sender, DataGridRowGroupHeaderEventArgs e)
    {
        if (e.RowGroupHeader.CollectionViewGroup?.Group is not BrowserSection section) return;
        e.RowGroupHeader.PropertyName = "";
        e.RowGroupHeader.PropertyNameVisibility = Visibility.Collapsed;
        e.RowGroupHeader.PropertyValue = section.Title;
        e.RowGroupHeader.ItemCountVisibility = Visibility.Collapsed;
    }

    void ReloadViews()
    {
        applyingSelection = true;
        if (isSectioned)
        {
            gridGroups.Source = sections;
            listGroups.Source = sections;
            grid.ItemsSource = gridGroups.View;
            list.ItemsSource = listGroups.View;
        }
        else
        {
            grid.ItemsSource = files;
            list.ItemsSource = files;
        }
        applyingSelection = false;
        ApplySelection();
    }

    async Task ShowPreparingAfterDelay(CancellationToken cancellation)
    {
        try
        {
            await Task.Delay(PreparingDelay, cancellation);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        preparing.Visibility = Visibility.Visible;
    }

    // MARK: - Tags

    /// Reads the tags of the files that haven't been read, a few at a time so the list fills in as it goes.
    async void LoadTags()
    {
        var generation = ++tagGeneration;
        var missing = files.Where(file => !file.IsLoaded).ToList();
        for (var start = 0; start < missing.Count; start += 24)
        {
            var chunk = missing.Skip(start).Take(24).ToList();
            var paths = new JsonArray();
            foreach (var file in chunk) paths.Add(file.Path);
            var result = await engine.Call("summaries", new JsonObject { ["paths"] = paths });
            if (generation != tagGeneration) return;
            if (!result.Ok) continue;
            var index = 0;
            foreach (var summary in result.Result.GetProperty("items").EnumerateArray()) chunk[index++].Load(summary);
        }
        // A list sorted by a tag column is sorted again once the values have all arrived.
        if (missing.Count > 0 && sortColumn != null && sortColumn.Id != "fileName" && sortColumn.Id != "folder") ResortKeepingSelection();
    }

    public void RefreshTags(IEnumerable<FileItem> saved)
    {
        foreach (var file in saved)
        {
            file.Invalidate();
            _ = file.Thumbnail;
        }
        LoadTags();
    }

    // MARK: - Columns and sorting

    void RebuildColumns()
    {
        list.Columns.Clear();
        foreach (var column in ListColumn.Visible)
        {
            var gridColumn = new DataGridTextColumn
            {
                Header = column.Title,
                Tag = column,
                Binding = new Binding { Path = new PropertyPath(column.Property) },
                Width = new DataGridLength(column.Width),
                MinWidth = 44,
                CanUserSort = true,
            };
            if (column.IsNumeric)
            {
                var style = new Style(typeof(TextBlock));
                style.Setters.Add(new Setter(HorizontalAlignmentProperty, HorizontalAlignment.Right));
                style.Setters.Add(new Setter(MarginProperty, new Thickness(12, 0, 12, 0)));
                style.Setters.Add(new Setter(VerticalAlignmentProperty, VerticalAlignment.Center));
                gridColumn.ElementStyle = style;
            }
            if (column == sortColumn) gridColumn.SortDirection = sortAscending ? DataGridSortDirection.Ascending : DataGridSortDirection.Descending;
            list.Columns.Add(gridColumn);
        }
        if (sortColumn != null && !ListColumn.Visible.Contains(sortColumn)) sortColumn = null;
    }

    void OnSorting(object? sender, DataGridColumnEventArgs e)
    {
        if (e.Column.Tag is not ListColumn column) return;
        sortAscending = column != sortColumn || !sortAscending;
        sortColumn = column;
        foreach (var other in list.Columns) other.SortDirection = null;
        e.Column.SortDirection = sortAscending ? DataGridSortDirection.Ascending : DataGridSortDirection.Descending;
        ResortKeepingSelection();
    }

    /// Sorts by the clicked column. Sorting by folder orders by folder, then file name,
    /// and ties in other columns fall back to that order too.
    void SortFiles(List<FileItem> target)
    {
        if (sortColumn is not { } column) return;
        target.Sort((first, second) =>
        {
            var order = 0;
            if (column.IsDate) order = first.Date(column).CompareTo(second.Date(column));
            else if (column.Id != "folder") order = AudioFiles.Compare(first.Value(column), second.Value(column));
            if (order == 0) order = AudioFiles.PathOrder(first.Components, second.Components);
            return sortAscending ? order : -order;
        });
    }

    void ResortKeepingSelection()
    {
        RebuildSections();
        files = files.ToList();
        ReloadViews();
    }

    // MARK: - Selection

    /// Records a selection made in the view that's showing.
    void TakeSelection(IEnumerable<FileItem> selected)
    {
        if (applyingSelection) return;
        var chosen = selected.ToHashSet();
        var newSelection = files.Where(chosen.Contains).ToList();
        if (newSelection.SequenceEqual(selection)) return;
        selection = newSelection;
        SelectionChanged?.Invoke(selection);
    }

    /// Selects the same files in the view that's showing, so switching views keeps what's selected.
    void ApplySelection()
    {
        applyingSelection = true;
        try
        {
            if (viewMode == "grid")
            {
                grid.SelectedItems.Clear();
                foreach (var file in selection) grid.SelectedItems.Add(file);
            }
            else
            {
                list.SelectedItems.Clear();
                foreach (var file in selection) list.SelectedItems.Add(file);
            }
        }
        finally
        {
            applyingSelection = false;
        }
    }

    void UpdateVisibleView()
    {
        grid.Visibility = viewMode == "grid" ? Visibility.Visible : Visibility.Collapsed;
        list.Visibility = viewMode == "list" ? Visibility.Visible : Visibility.Collapsed;
    }

    // MARK: - Context menu

    /// Right-clicking outside the selection acts on the clicked file alone, as File Explorer does.
    void OnRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        var clicked = (e.OriginalSource as FrameworkElement)?.DataContext as FileItem;
        var targets = clicked != null && !selection.Contains(clicked) ? new List<FileItem> { clicked } : selection.ToList();
        var show = new MenuFlyoutItem
        {
            Text = Loc.T("Windows.ShowInExplorer"),
            Icon = new FontIcon { Glyph = "" },
            IsEnabled = targets.Count > 0,
        };
        show.Click += (_, _) => ShowInExplorer(targets);
        var menu = new MenuFlyout();
        menu.Items.Add(show);
        menu.ShowAt((UIElement)sender, e.GetPosition((UIElement)sender));
        e.Handled = true;
    }

    static void ShowInExplorer(List<FileItem> targets)
    {
        if (targets.Count == 0) return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{targets[0].Path}\"") { UseShellExecute = true });
        }
        catch
        {
            // There's nothing to show then.
        }
    }
}
