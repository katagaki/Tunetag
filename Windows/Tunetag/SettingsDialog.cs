using System.Collections.ObjectModel;
using System.Reflection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Tunetag.Browser;

namespace Tunetag;

public static class SettingsDialog
{
    public static async Task Show(XamlRoot root)
    {
        var secondary = Themed.Brush("TextFillColorSecondaryBrush");
        var caption = (Style)Application.Current.Resources["CaptionTextBlockStyle"];
        var strong = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"];

        var general = new StackPanel { Spacing = 6, Padding = new Thickness(0, 12, 0, 0) };
        var start = new CheckBox { Content = Loc.T("Settings.StartWithPreviousSelection"), IsChecked = Preferences.StartWithPreviousSelection };
        start.Checked += (_, _) => Preferences.StartWithPreviousSelection = true;
        start.Unchecked += (_, _) => Preferences.StartWithPreviousSelection = false;
        general.Children.Add(new TextBlock { Text = Loc.T("Settings.OnLaunch").TrimEnd(':', '：'), Style = strong });
        general.Children.Add(start);
        general.Children.Add(new TextBlock { Text = Loc.T("Settings.StartWithPreviousSelection.Note"), Style = caption, Foreground = secondary, TextWrapping = TextWrapping.Wrap });

        var columns = new ObservableCollection<ListColumn>(ListColumn.Ordered);
        var hidden = Preferences.HiddenColumns.ToHashSet();
        var list = new ListView
        {
            CanReorderItems = true, AllowDrop = true, CanDragItems = true, SelectionMode = ListViewSelectionMode.None, Height = 300,
            BorderBrush = Themed.Brush("CardStrokeColorDefaultBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
        };
        var reset = new Button { Content = Loc.T("Settings.ListColumns.Reset") };

        void Store()
        {
            Preferences.SetColumns(columns.Select(c => c.Id), hidden);
            reset.IsEnabled = hidden.Count > 0 || !columns.SequenceEqual(ListColumn.All);
        }

        void Fill()
        {
            list.Items.Clear();
            foreach (var column in columns)
            {
                var box = new CheckBox { Content = column.Title, IsChecked = !hidden.Contains(column.Id), Tag = column };
                box.Checked += (_, _) =>
                {
                    hidden.Remove(column.Id);
                    Store();
                };
                // The last visible column can't be hidden, so the list always has one.
                box.Unchecked += (_, _) =>
                {
                    if (columns.Count - hidden.Count <= 1)
                    {
                        box.IsChecked = true;
                        return;
                    }
                    hidden.Add(column.Id);
                    Store();
                };
                list.Items.Add(box);
            }
        }

        list.DragItemsCompleted += (_, _) =>
        {
            columns = new ObservableCollection<ListColumn>(list.Items.OfType<CheckBox>().Select(box => (ListColumn)box.Tag));
            Store();
        };
        reset.Click += (_, _) =>
        {
            columns = new ObservableCollection<ListColumn>(ListColumn.All);
            hidden.Clear();
            Fill();
            Store();
        };
        Fill();
        reset.IsEnabled = hidden.Count > 0 || !columns.SequenceEqual(ListColumn.All);

        var view = new StackPanel { Spacing = 8, Padding = new Thickness(0, 12, 0, 0) };
        view.Children.Add(new TextBlock { Text = Loc.T("Settings.ListColumns").TrimEnd(':', '：'), Style = strong });
        view.Children.Add(list);
        view.Children.Add(new TextBlock { Text = Loc.T("Settings.ListColumns.Note"), Style = caption, Foreground = secondary, TextWrapping = TextWrapping.Wrap });
        view.Children.Add(reset);

        var selector = new SelectorBar { Margin = new Thickness(-12, 0, 0, 8) };
        selector.Items.Add(new SelectorBarItem { Text = Loc.T("Settings.General"), IsSelected = true });
        selector.Items.Add(new SelectorBarItem { Text = Loc.T("Settings.View") });
        var attributions = Attributions();
        if (attributions != null) selector.Items.Add(new SelectorBarItem { Text = Loc.T("More.Attributions") });
        var page = new ContentControl
        {
            Content = general,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
        };
        selector.SelectionChanged += (_, _) => page.Content = selector.Items.IndexOf(selector.SelectedItem) switch
        {
            0 => general,
            1 => view,
            _ => attributions,
        };
        var tabs = new Grid { Width = 500, Height = 470 };
        tabs.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        tabs.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(page, 1);
        tabs.Children.Add(selector);
        tabs.Children.Add(page);

        await Dialogs.Show(new ContentDialog
        {
            XamlRoot = root,
            Content = tabs,
            CloseButtonText = Loc.T("Shared.Done"),
            DefaultButton = ContentDialogButton.Close,
        });
    }

    /// What the app is built with on the left and the selected one's license on the right.
    static FrameworkElement? Attributions()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Licenses");
        var files = Directory.Exists(folder)
            ? Directory.GetFiles(folder, "*.txt").OrderBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase).ToList()
            : new List<string>();
        if (files.Count == 0) return null;

        var license = new TextBlock
        {
            FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 11, TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true, Margin = new Thickness(12),
        };
        var scroller = new ScrollViewer { Content = license };
        var names = new ListView { SelectionMode = ListViewSelectionMode.Single };
        foreach (var file in files) names.Items.Add(Path.GetFileNameWithoutExtension(file));
        names.SelectionChanged += (_, _) =>
        {
            if (names.SelectedIndex < 0) return;
            try
            {
                license.Text = File.ReadAllText(files[names.SelectedIndex]);
            }
            catch
            {
                license.Text = "";
            }
            scroller.ChangeView(null, 0, null, true);
        };
        names.SelectedIndex = 0;

        Border Well(FrameworkElement child) => new()
        {
            Child = child, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1),
            Background = Themed.Brush("CardBackgroundFillColorDefaultBrush"), BorderBrush = Themed.Brush("CardStrokeColorDefaultBrush"),
        };
        var panes = new Grid { ColumnSpacing = 10, RowSpacing = 8, Padding = new Thickness(0, 4, 0, 0) };
        panes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(216) });
        panes.ColumnDefinitions.Add(new ColumnDefinition());
        panes.RowDefinitions.Add(new RowDefinition());
        panes.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var text = Well(scroller);
        Grid.SetColumn(text, 1);
        var source = new HyperlinkButton
        {
            Content = Loc.T("More.GitHub"), NavigateUri = new Uri("https://github.com/katagaki/Tunetag"), HorizontalAlignment = HorizontalAlignment.Right,
        };
        Grid.SetRow(source, 1);
        Grid.SetColumnSpan(source, 2);
        panes.Children.Add(Well(names));
        panes.Children.Add(text);
        panes.Children.Add(source);
        return panes;
    }

    public static async Task ShowAbout(XamlRoot root)
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        var panel = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Width = 280 };
        panel.Children.Add(new Image
        {
            Source = new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "Tunetag.png"))),
            Width = 72, Height = 72, Margin = new Thickness(0, 4, 0, 4),
        });
        panel.Children.Add(new TextBlock { Text = "Tunetag", Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"], HorizontalAlignment = HorizontalAlignment.Center });
        panel.Children.Add(new TextBlock
        {
            Text = version == null ? "" : $"{version.Major}.{version.Minor}.{version.Build}",
            Foreground = Themed.Brush("TextFillColorSecondaryBrush"), HorizontalAlignment = HorizontalAlignment.Center,
        });
        panel.Children.Add(new HyperlinkButton
        {
            Content = Loc.T("More.GitHub"), NavigateUri = new Uri("https://github.com/katagaki/Tunetag"), HorizontalAlignment = HorizontalAlignment.Center,
        });
        await Dialogs.Show(new ContentDialog
        {
            XamlRoot = root,
            Content = panel,
            CloseButtonText = Loc.T("Shared.OK"),
            DefaultButton = ContentDialogButton.Close,
        });
    }
}
