using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Tunetag.Browser;
using Tunetag.Inspector;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.Core;

namespace Tunetag;

public sealed partial class MainWindow : Window
{
    readonly BrowserView browser = new();
    readonly InspectorView inspector;
    Session? session;
    TextBox? lastTextBox;
    MenuFlyoutItem? saveItem, lookupItem;
    RadioMenuFlyoutItem? gridItem, listItem;
    ToggleMenuFlyoutItem? subfoldersItem, sidebarItem, inspectorItem, extendedTagsItem;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern uint GetDpiForWindow(IntPtr window);

    IntPtr Handle => WinRT.Interop.WindowNative.GetWindowHandle(this);

    void ApplyTheme()
    {
        Themed.Refresh(Root.ActualTheme);
        var dark = Root.ActualTheme == ElementTheme.Dark;
        var foreground = dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        var bar = AppWindow.TitleBar;
        bar.ButtonForegroundColor = foreground;
        bar.ButtonHoverForegroundColor = foreground;
        bar.ButtonPressedForegroundColor = foreground;
        bar.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(dark ? (byte)0x18 : (byte)0x12, foreground.R, foreground.G, foreground.B);
        bar.ButtonPressedBackgroundColor = Windows.UI.Color.FromArgb(dark ? (byte)0x10 : (byte)0x0A, foreground.R, foreground.G, foreground.B);
    }

    public MainWindow(IReadOnlyList<string> paths, MainWindow? front)
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragRegion);
        AppWindow.TitleBar.PreferredHeightOption = Microsoft.UI.Windowing.TitleBarHeightOption.Tall;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Tunetag.ico"));
        var scale = GetDpiForWindow(Handle) / 96.0;
        AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(1180 * scale), (int)(720 * scale)));
        // Later windows cascade from the front one.
        if (front != null)
        {
            var offset = (int)(24 * scale);
            AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(
                front.AppWindow.Position.X + offset, front.AppWindow.Position.Y + offset, front.AppWindow.Size.Width, front.AppWindow.Size.Height));
        }

        inspector = new InspectorView(() => Handle);
        BrowserHost.Child = browser;
        InspectorHost.Child = inspector;

        Root.ActualThemeChanged += (_, _) => ApplyTheme();
        ApplyTheme();
        TitleBarArea.SizeChanged += (_, _) => PlaceTitle();
        TitleStack.SizeChanged += (_, _) => PlaceTitle();
        BuildMenus();
        BuildToolbar();

        browser.SelectionChanged += files => inspector.Select(files);
        browser.HasHiddenSubfoldersChanged += OnHasHiddenSubfoldersChanged;
        inspector.Saved += files => browser.RefreshTags(files);
        inspector.DirtyChanged += dirty => DirtyDot.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
        inspector.StateChanged += UpdateMenus;
        Preferences.IncludeSubfoldersChanged += OnIncludeSubfoldersChanged;
        Preferences.ShowExtendedTagsChanged += UpdateMenus;
        Closed += (_, _) =>
        {
            Preferences.IncludeSubfoldersChanged -= OnIncludeSubfoldersChanged;
            Preferences.ShowExtendedTagsChanged -= UpdateMenus;
        };

        Tree.ItemInvoked += (_, e) =>
        {
            if (e.InvokedItem is TreeViewNode node) ShowNode(node);
        };
        Tree.Expanding += (_, e) => LoadChildren(e.Node);

        Root.PreviewKeyDown += OnKeyDown;
        Root.GotFocus += (_, e) =>
        {
            if (e.OriginalSource is TextBox box) lastTextBox = box;
        };
        Root.DragOver += (_, e) =>
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems)) e.AcceptedOperation = DataPackageOperation.Copy;
        };
        Root.Drop += OnDrop;

        WelcomeTitle.Text = Loc.T("Welcome.Title");
        WelcomeText.Text = Loc.T("Welcome.Message");
        WelcomeFilesButton.Content = Loc.T("Windows.OpenFiles");
        WelcomeFolderButton.Content = Loc.T("Windows.OpenFolder");
        WelcomeFilesButton.Click += (_, _) => OpenFiles();
        WelcomeFolderButton.Click += (_, _) => OpenFolder();

        IncludeSubfoldersTip.Title = Loc.T("Tip.IncludeSubfolders.Title");
        IncludeSubfoldersTip.Subtitle = Loc.T("Tip.IncludeSubfolders.Message");
        IncludeSubfoldersTip.Closed += (_, _) => Preferences.HasSeenIncludeSubfoldersTip = true;

        ShowSession(null);
        _ = Start(paths);
    }

    async Task Start(IReadOnlyList<string> paths)
    {
        await AudioFiles.Load();
        if (paths.Count > 0 && Session.From(paths) is { } opened) ShowSession(opened);
    }

    // MARK: - Sessions

    /// Shows a session in this window, in place of the current one, or the welcome screen without one.
    void ShowSession(Session? newSession)
    {
        session = newSession;
        var title = session?.Title ?? "Tunetag";
        Title = title;
        TitleText.Text = title;
        SubtitleText.Text = "";
        DirtyDot.Visibility = Visibility.Collapsed;
        IncludeSubfoldersTip.IsOpen = false;
        Welcome.Visibility = session == null ? Visibility.Visible : Visibility.Collapsed;
        Panes.Visibility = Toolbar.Visibility = session == null ? Visibility.Collapsed : Visibility.Visible;
        Tree.RootNodes.Clear();
        inspector.Select([]);
        if (session == null)
        {
            UpdateMenus();
            return;
        }

        browser.RootFolder = session.Folder;
        var root = new TreeViewNode
        {
            Content = new SidebarItem { Folder = session.Folder, Items = session.Items, IsRoot = true },
            HasUnrealizedChildren = session.Folder != null,
        };
        Tree.RootNodes.Add(root);
        // Files opened on their own have no folders to move between.
        SetSidebarVisible(session.Folder != null);
        if (session.Folder != null)
        {
            LoadChildren(root);
            root.IsExpanded = true;
        }
        Tree.SelectedNode = root;
        ShowNode(root);
        UpdateMenus();
    }

    void ShowNode(TreeViewNode node, bool keepingSelection = false)
    {
        if (node.Content is not SidebarItem item) return;
        browser.Show(item, keepingSelection);
        SubtitleText.Text = item.IsRoot ? "" : item.Title;
    }

    /// Lists a folder's subfolders the first time it's opened.
    static void LoadChildren(TreeViewNode node)
    {
        if (!node.HasUnrealizedChildren || node.Content is not SidebarItem { Folder: { } folder }) return;
        node.HasUnrealizedChildren = false;
        foreach (var subfolder in AudioFiles.Subfolders(folder))
        {
            node.Children.Add(new TreeViewNode
            {
                Content = new SidebarItem { Folder = subfolder },
                HasUnrealizedChildren = AudioFiles.Subfolders(subfolder).Count > 0,
            });
        }
    }

    void OnIncludeSubfoldersChanged()
    {
        if (Preferences.IncludeSubfolders)
        {
            Preferences.HasSeenIncludeSubfoldersTip = true;
            IncludeSubfoldersTip.IsOpen = false;
        }
        if (Tree.SelectedNode is { } node) ShowNode(node, keepingSelection: true);
        UpdateMenus();
    }

    void OnHasHiddenSubfoldersChanged(bool hasHiddenSubfolders)
    {
        if (hasHiddenSubfolders && !Preferences.IncludeSubfolders && !Preferences.HasSeenIncludeSubfoldersTip && Toolbar.Visibility == Visibility.Visible)
        {
            IncludeSubfoldersTip.IsOpen = true;
        }
        else if (!hasHiddenSubfolders)
        {
            IncludeSubfoldersTip.IsOpen = false;
        }
    }

    /// Opens what was chosen: here if the window shows nothing yet or was asked to, otherwise in a new window.
    async void Open(IReadOnlyList<string> paths, bool inThisWindow = false)
    {
        if (paths.Count == 0) return;
        if (Session.From(paths) is not { } opened)
        {
            await Dialogs.Alert(Root.XamlRoot, Loc.T("Alert.NoAudioFiles.Title"), Loc.T("Alert.NoAudioFiles.Message"));
            return;
        }
        Preferences.LastOpened = paths;
        if (session == null || inThisWindow) ShowSession(opened);
        else App.OpenWindow(paths);
    }

    async void OpenFiles()
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary };
        foreach (var extension in AudioFiles.Extensions) picker.FileTypeFilter.Add("." + extension);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Handle);
        var files = await picker.PickMultipleFilesAsync();
        Open(files.Select(file => file.Path).ToList());
    }

    async void OpenFolder()
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary };
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, Handle);
        if (await picker.PickSingleFolderAsync() is { } folder) Open((string[])[folder.Path]);
    }

    async void OnDrop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var paths = (await e.DataView.GetStorageItemsAsync()).Select(item => item.Path)
            .Where(path => Directory.Exists(path) || AudioFiles.IsSupported(path)).ToList();
        if (paths.Count == 0) return;
        if (session == null)
        {
            Open(paths);
            return;
        }
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = paths.Count == 1 ? Loc.T("Drop.Title.One", Path.GetFileName(paths[0])) : Loc.T("Drop.Title.Many", paths.Count),
            Content = new TextBlock { Text = Loc.T(inspector.IsDirty ? "Drop.Message.Unsaved" : "Drop.Message"), TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = Loc.T("Drop.NewWindow"),
            SecondaryButtonText = Loc.T("Drop.ThisWindow"),
            CloseButtonText = Loc.T("Shared.Cancel"),
            DefaultButton = ContentDialogButton.Primary,
        };
        var choice = await Dialogs.Show(dialog);
        if (choice == ContentDialogResult.Primary) Open(paths);
        else if (choice == ContentDialogResult.Secondary) Open(paths, inThisWindow: true);
    }

    // MARK: - Menus and toolbar

    static MenuFlyoutItem Item(string label, Action action, string? shortcut = null)
    {
        var item = new MenuFlyoutItem { Text = label };
        if (shortcut != null) item.KeyboardAcceleratorTextOverride = shortcut;
        item.Click += (_, _) => action();
        return item;
    }

    static ToggleMenuFlyoutItem Toggle(string label, Action action, string? shortcut = null)
    {
        var item = new ToggleMenuFlyoutItem { Text = label };
        if (shortcut != null) item.KeyboardAcceleratorTextOverride = shortcut;
        item.Click += (_, _) => action();
        return item;
    }

    void BuildMenus()
    {
        var file = new MenuBarItem { Title = Loc.T("Menu.File") };
        file.Items.Add(Item(Loc.T("Windows.OpenFiles"), OpenFiles, "Ctrl+O"));
        file.Items.Add(Item(Loc.T("Windows.OpenFolder"), OpenFolder, "Ctrl+Shift+O"));
        file.Items.Add(new MenuFlyoutSeparator());
        file.Items.Add(saveItem = Item(Loc.T("Menu.Save"), inspector.Save, "Ctrl+S"));
        file.Items.Add(new MenuFlyoutSeparator());
        file.Items.Add(lookupItem = Item(Loc.T("OnlineLookup.Title"), LookUpOnline, "Ctrl+Shift+L"));
        file.Items.Add(new MenuFlyoutSeparator());
        file.Items.Add(Item(Loc.T("Menu.Settings"), () => _ = SettingsDialog.Show(Root.XamlRoot), "Ctrl+,"));
        file.Items.Add(new MenuFlyoutSeparator());
        file.Items.Add(Item(Loc.T("Menu.Close"), Close, "Ctrl+W"));
        file.Items.Add(Item(Loc.T("Windows.Exit"), () => Application.Current.Exit(), "Alt+F4"));

        var edit = new MenuBarItem { Title = Loc.T("Menu.Edit") };
        edit.Items.Add(Item(Loc.T("Menu.Undo"), () => WithTextBox(box => box.Undo()), "Ctrl+Z"));
        edit.Items.Add(Item(Loc.T("Menu.Redo"), () => WithTextBox(box => box.Redo()), "Ctrl+Y"));
        edit.Items.Add(new MenuFlyoutSeparator());
        edit.Items.Add(Item(Loc.T("Menu.Cut"), () => WithTextBox(box => box.CutSelectionToClipboard()), "Ctrl+X"));
        edit.Items.Add(Item(Loc.T("Menu.Copy"), () => WithTextBox(box => box.CopySelectionToClipboard()), "Ctrl+C"));
        edit.Items.Add(Item(Loc.T("Menu.Paste"), () => WithTextBox(box => box.PasteFromClipboard()), "Ctrl+V"));
        edit.Items.Add(Item(Loc.T("Menu.SelectAll"), SelectAll, "Ctrl+A"));

        var view = new MenuBarItem { Title = Loc.T("Menu.View") };
        gridItem = new RadioMenuFlyoutItem { Text = Loc.T("ViewMode.Grid"), GroupName = "ViewMode", KeyboardAcceleratorTextOverride = "Ctrl+1" };
        listItem = new RadioMenuFlyoutItem { Text = Loc.T("ViewMode.List"), GroupName = "ViewMode", KeyboardAcceleratorTextOverride = "Ctrl+2" };
        gridItem.Click += (_, _) => SetViewMode("grid");
        listItem.Click += (_, _) => SetViewMode("list");
        view.Items.Add(gridItem);
        view.Items.Add(listItem);
        view.Items.Add(new MenuFlyoutSeparator());
        view.Items.Add(subfoldersItem = Toggle(Loc.T("Menu.IncludeSubfolders"), () => Preferences.IncludeSubfolders = !Preferences.IncludeSubfolders));
        view.Items.Add(new MenuFlyoutSeparator());
        view.Items.Add(sidebarItem = Toggle(Loc.T("Menu.ShowSidebar"), () => SetSidebarVisible(SidebarHost.Visibility != Visibility.Visible), "Ctrl+B"));
        view.Items.Add(inspectorItem = Toggle(Loc.T("Menu.ShowInspector"), () => SetInspectorVisible(InspectorHost.Visibility != Visibility.Visible), "Ctrl+I"));
        view.Items.Add(extendedTagsItem = Toggle(Loc.T("Menu.ShowExtendedTags"), () => Preferences.ShowExtendedTags = !Preferences.ShowExtendedTags));

        var help = new MenuBarItem { Title = Loc.T("Windows.Help") };
        help.Items.Add(Item(Loc.T("Menu.About", "Tunetag"), () => _ = SettingsDialog.ShowAbout(Root.XamlRoot)));

        foreach (var menu in new[] { file, edit, view, help }) Menu.Items.Add(menu);
    }

    void BuildToolbar()
    {
        ToolTipService.SetToolTip(SidebarButton, Loc.T("Menu.ShowSidebar"));
        ToolTipService.SetToolTip(IncludeSubfoldersButton, Loc.T("Menu.IncludeSubfolders"));
        ToolTipService.SetToolTip(GridButton, Loc.T("ViewMode.Grid"));
        ToolTipService.SetToolTip(ListButton, Loc.T("ViewMode.List"));
        ToolTipService.SetToolTip(TagsButton, Loc.T("TagEditor.ExtendedTags"));
        ToolTipService.SetToolTip(InspectorButton, Loc.T("Menu.ShowInspector"));
        TagsToggle.Text = Loc.T("Menu.ShowExtendedTags");
        TagsToggle.Click += (_, _) => Preferences.ShowExtendedTags = !Preferences.ShowExtendedTags;
        SidebarButton.Click += (_, _) => SetSidebarVisible(SidebarButton.IsChecked == true);
        IncludeSubfoldersButton.Click += (_, _) => Preferences.IncludeSubfolders = IncludeSubfoldersButton.IsChecked == true;
        InspectorButton.Click += (_, _) => SetInspectorVisible(InspectorButton.IsChecked == true);
        GridButton.Click += (_, _) => SetViewMode("grid");
        ListButton.Click += (_, _) => SetViewMode("list");
        SetInspectorVisible(true);
    }

    void UpdateMenus()
    {
        var open = session != null;
        saveItem!.IsEnabled = inspector.CanSave;
        lookupItem!.IsEnabled = inspector.CanLookUpOnline;
        gridItem!.IsChecked = browser.ViewMode == "grid";
        listItem!.IsChecked = browser.ViewMode == "list";
        GridButton.IsChecked = browser.ViewMode == "grid";
        ListButton.IsChecked = browser.ViewMode == "list";
        subfoldersItem!.IsChecked = Preferences.IncludeSubfolders;
        IncludeSubfoldersButton.IsChecked = Preferences.IncludeSubfolders;
        extendedTagsItem!.IsChecked = TagsToggle.IsChecked = Preferences.ShowExtendedTags;
        var sidebarVisible = SidebarHost.Visibility == Visibility.Visible;
        var inspectorVisible = InspectorHost.Visibility == Visibility.Visible;
        sidebarItem!.IsChecked = sidebarVisible;
        SidebarButton.IsChecked = sidebarVisible;
        inspectorItem!.IsChecked = inspectorVisible;
        InspectorButton.IsChecked = inspectorVisible;
        foreach (var item in new MenuFlyoutItem[] { gridItem, listItem, subfoldersItem, sidebarItem, inspectorItem, extendedTagsItem }) item.IsEnabled = open;
    }

    void SetViewMode(string mode)
    {
        browser.ViewMode = mode;
        UpdateMenus();
    }

    void SetSidebarVisible(bool visible)
    {
        SidebarHost.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        BrowserHost.CornerRadius = new CornerRadius(visible ? 8 : 0, 8, 0, 0);
        BrowserHost.BorderThickness = new Thickness(visible ? 1 : 0, 1, 1, 0);
        UpdateMenus();
    }

    void SetInspectorVisible(bool visible)
    {
        InspectorHost.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        UpdateMenus();
    }

    void LookUpOnline()
    {
        if (!inspector.CanLookUpOnline) return;
        SetInspectorVisible(true);
        inspector.RequestOnlineLookup();
    }

    /// Menus take the focus from the field being edited, so editing commands go to the last one that had it.
    void WithTextBox(Action<TextBox> action)
    {
        if (lastTextBox is not { IsLoaded: true } box) return;
        box.Focus(FocusState.Programmatic);
        action(box);
    }

    void SelectAll()
    {
        if (FocusManager.GetFocusedElement(Root.XamlRoot) is TextBox box)
        {
            box.SelectAll();
            return;
        }
        browser.SelectAll();
        browser.FocusFiles();
    }

    /// Shortcuts are handled here, since a menu's own accelerators don't fire while a text box has the focus.
    void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        static bool Down(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
        if (!Down(VirtualKey.Control) || Down(VirtualKey.Menu)) return;
        var shift = Down(VirtualKey.Shift);
        Action? action = (e.Key, shift) switch
        {
            (VirtualKey.O, false) => OpenFiles,
            (VirtualKey.O, true) => OpenFolder,
            (VirtualKey.S, false) => inspector.Save,
            (VirtualKey.L, true) => LookUpOnline,
            (VirtualKey.W, false) => Close,
            (VirtualKey.Number1, false) when session != null => () => SetViewMode("grid"),
            (VirtualKey.Number2, false) when session != null => () => SetViewMode("list"),
            (VirtualKey.B, false) when session != null => () => SetSidebarVisible(SidebarHost.Visibility != Visibility.Visible),
            (VirtualKey.I, false) when session != null => () => SetInspectorVisible(InspectorHost.Visibility != Visibility.Visible),
            ((VirtualKey)188, false) => () => _ = SettingsDialog.Show(Root.XamlRoot),
            (VirtualKey.A, false) when FocusManager.GetFocusedElement(Root.XamlRoot) is not TextBox && session != null => SelectAll,
            _ => null,
        };
        if (action == null) return;
        e.Handled = true;
        action();
    }

    /// Centres the title on the window, or beside the menus when they'd overlap.
    void PlaceTitle()
    {
        var menuEnd = Menu.ActualOffset.X + Menu.ActualWidth + 12;
        var centred = (TitleBarArea.ActualWidth - TitleStack.ActualWidth) / 2;
        if (centred >= menuEnd)
        {
            TitleStack.HorizontalAlignment = HorizontalAlignment.Center;
            TitleStack.Margin = new Thickness(12, 0, 12, 0);
        }
        else
        {
            TitleStack.HorizontalAlignment = HorizontalAlignment.Left;
            TitleStack.Margin = new Thickness(menuEnd, 0, 150, 0);
        }
    }
}
