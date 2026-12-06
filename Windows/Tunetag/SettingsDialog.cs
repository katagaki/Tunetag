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
        var secondary = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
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
            BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"], BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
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
        var page = new ContentControl
        {
            Content = general,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Top,
        };
        selector.SelectionChanged += (_, _) => page.Content = selector.SelectedItem == selector.Items[0] ? general : view;
        var tabs = new Grid { Width = 420, Height = 470 };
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
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"], HorizontalAlignment = HorizontalAlignment.Center,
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
