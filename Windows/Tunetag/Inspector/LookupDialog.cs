using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Tunetag.Browser;
using Tunetag.Engine;

namespace Tunetag.Inspector;

/// Finds the files' album online by artist and album name, pairs the files with its tracks
/// and writes the chosen fields to them.
public static class LookupDialog
{
    static readonly Dictionary<string, string> FieldNames = new()
    {
        ["title"] = "Tag.Title", ["artist"] = "Tag.Artist", ["album"] = "Tag.Album", ["albumArtist"] = "Tag.AlbumArtist",
        ["year"] = "Tag.Year", ["track"] = "Tag.Track", ["disc"] = "Tag.Disc", ["genre"] = "Tag.Genre",
        ["albumArt"] = "OnlineLookup.AlbumArt", ["publisher"] = "Tag.Publisher", ["copyright"] = "Tag.Copyright",
        ["musicBrainzIDs"] = "OnlineLookup.MusicBrainzIDs",
    };

    /// Returns whether tags were written.
    public static async Task<bool> Show(XamlRoot root, List<FileItem> files, string artist, string album)
    {
        var engine = EngineClient.Shared;
        var applied = false;
        JsonNode? release = null;
        var matches = new List<(string Path, ComboBox Picker, List<string?> TrackIDs)>();
        var fieldBoxes = new List<(string Field, CheckBox Box)>();

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = Loc.T("OnlineLookup.Title"),
            PrimaryButtonText = Loc.T("OnlineLookup.Apply"),
            CloseButtonText = Loc.T("Shared.Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
        };
        dialog.Resources["ContentDialogMaxWidth"] = 600.0;

        var artistBox = new TextBox { Header = Loc.T("Tag.Artist"), Text = artist, IsSpellCheckEnabled = false };
        var albumBox = new TextBox { Header = Loc.T("Tag.Album"), Text = album, IsSpellCheckEnabled = false };
        var searchButton = new Button { Content = Loc.T("OnlineLookup.Search"), HorizontalAlignment = HorizontalAlignment.Right };
        var busy = new ProgressRing { IsActive = false, Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Left };
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Themed.Brush("SystemFillColorCriticalBrush"), Visibility = Visibility.Collapsed };
        var searchRow = new Grid();
        searchRow.Children.Add(busy);
        searchRow.Children.Add(searchButton);
        var searchPanel = new StackPanel { Spacing = 12 };
        searchPanel.Children.Add(new TextBlock
        {
            Text = Loc.T("OnlineLookup.NotRecognized.Description"), TextWrapping = TextWrapping.Wrap,
            Foreground = Themed.Brush("TextFillColorSecondaryBrush"),
        });
        searchPanel.Children.Add(artistBox);
        searchPanel.Children.Add(albumBox);
        searchPanel.Children.Add(message);
        searchPanel.Children.Add(searchRow);

        void UpdateSearch() =>
            searchButton.IsEnabled = !busy.IsActive && (artistBox.Text.Trim().Length > 0 || albumBox.Text.Trim().Length > 0);
        artistBox.TextChanged += (_, _) => UpdateSearch();
        albumBox.TextChanged += (_, _) => UpdateSearch();
        UpdateSearch();

        var detailPanel = new StackPanel { Spacing = 12 };
        var content = new ScrollViewer { Content = searchPanel, Width = 520, MaxHeight = 520, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 16, 0) };
        dialog.Content = content;

        void UpdateApply() =>
            dialog.IsPrimaryButtonEnabled = release != null && fieldBoxes.Any(f => f.Box.IsChecked == true) &&
                                            matches.Any(m => m.TrackIDs[Math.Max(m.Picker.SelectedIndex, 0)] != null);

        void Fail(string text)
        {
            message.Text = text;
            message.Visibility = Visibility.Visible;
        }

        async Task Search()
        {
            var artistText = artistBox.Text.Trim();
            var albumText = albumBox.Text.Trim();
            if ((artistText.Length == 0 && albumText.Length == 0) || busy.IsActive) return;
            busy.IsActive = true;
            searchButton.IsEnabled = false;
            message.Visibility = Visibility.Collapsed;
            try
            {
                var found = await engine.Call("lookupSearch", new JsonObject { ["artist"] = artistText, ["album"] = albumText });
                if (!found.Ok)
                {
                    Fail(Loc.T("OnlineLookup.SearchFailed"));
                    return;
                }
                if (found.Result.GetProperty("release").ValueKind != JsonValueKind.Object)
                {
                    Fail(Loc.T("OnlineLookup.NoMatch"));
                    return;
                }
                var paths = new JsonArray();
                foreach (var file in files) paths.Add(file.Path);
                var foundRelease = JsonNode.Parse(found.Result.GetProperty("release").GetRawText())!;
                var detail = await engine.Call("lookupDetail", new JsonObject { ["release"] = foundRelease.DeepClone(), ["paths"] = paths });
                if (!detail.Ok)
                {
                    Fail(Loc.T("OnlineLookup.LoadFailed"));
                    return;
                }
                release = foundRelease;
                ShowDetail(detail.Result);
            }
            finally
            {
                busy.IsActive = false;
                UpdateSearch();
            }
        }

        void ShowDetail(JsonElement detail)
        {
            detailPanel.Children.Clear();
            matches.Clear();
            fieldBoxes.Clear();
            var info = detail.GetProperty("release");
            string? Text(string name) => info.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

            var back = new HyperlinkButton { Content = Loc.T("OnlineLookup.SearchByName"), Padding = new Thickness(4, 2, 4, 2), Margin = new Thickness(-4, 0, 0, 0) };
            back.Click += (_, _) =>
            {
                release = null;
                content.Content = searchPanel;
                UpdateApply();
            };
            detailPanel.Children.Add(back);

            var generic = dialog.ActualTheme == ElementTheme.Dark ? "AlbumGenericDark.svg" : "AlbumGeneric.svg";
            var artImage = new Image
            {
                Source = new SvgImageSource(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", generic))),
                Stretch = Stretch.UniformToFill,
            };
            if (Text("thumbnailURL") is { } thumbnail) artImage.Source = new BitmapImage(new Uri(thumbnail));
            var artwork = new Border
            {
                Width = 80, Height = 80, CornerRadius = new CornerRadius(6),
                Background = Themed.Brush("SubtleFillColorSecondaryBrush"),
                Child = artImage,
            };
            var genre = detail.TryGetProperty("genre", out var genreValue) ? genreValue.GetString() : null;
            var subtitle = string.Join(" · ", new[] { Text("year"), genre, Text("sourceName") }.Where(part => !string.IsNullOrEmpty(part)));
            var titles = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            titles.Children.Add(new TextBlock { Text = Text("title") ?? "", Style = StyleOf("BodyStrongTextBlockStyle"), TextWrapping = TextWrapping.Wrap, MaxLines = 3 });
            titles.Children.Add(new TextBlock { Text = Text("artist") ?? "", Foreground = Themed.Brush("TextFillColorSecondaryBrush"), TextWrapping = TextWrapping.Wrap, MaxLines = 2 });
            titles.Children.Add(new TextBlock { Text = subtitle, Style = StyleOf("CaptionTextBlockStyle"), Foreground = Themed.Brush("TextFillColorSecondaryBrush") });
            var header = new Grid { ColumnSpacing = 14 };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(titles, 1);
            header.Children.Add(artwork);
            header.Children.Add(titles);
            detailPanel.Children.Add(header);

            var tracks = detail.GetProperty("tracks").EnumerateArray().ToList();
            var multipleDiscs = tracks.Select(track => track.GetProperty("disc").GetInt32()).Distinct().Count() > 1;
            var labels = new List<string> { Loc.T("BatchEdit.DontChange") };
            var ids = new List<string?> { null };
            foreach (var track in tracks)
            {
                var number = multipleDiscs ? $"{track.GetProperty("disc").GetInt32()}-{track.GetProperty("number").GetInt32()}" : $"{track.GetProperty("number").GetInt32()}";
                labels.Add($"{number}. {track.GetProperty("title").GetString()}");
                ids.Add(track.GetProperty("id").GetString());
            }

            detailPanel.Children.Add(new TextBlock { Text = Loc.T("OnlineLookup.Matches"), Style = StyleOf("BodyStrongTextBlockStyle"), Margin = new Thickness(0, 6, 0, 0) });
            foreach (var match in detail.GetProperty("matches").EnumerateArray())
            {
                var trackID = match.GetProperty("trackID").ValueKind == JsonValueKind.String ? match.GetProperty("trackID").GetString() : null;
                var picker = new ComboBox { ItemsSource = labels, HorizontalAlignment = HorizontalAlignment.Stretch, SelectedIndex = Math.Max(ids.IndexOf(trackID), 0) };
                picker.SelectionChanged += (_, _) => UpdateApply();
                var row = new StackPanel { Spacing = 2 };
                row.Children.Add(new TextBlock
                {
                    Text = match.GetProperty("filename").GetString() ?? "", Style = StyleOf("CaptionTextBlockStyle"),
                    Foreground = Themed.Brush("TextFillColorSecondaryBrush"), TextTrimming = TextTrimming.CharacterEllipsis,
                });
                row.Children.Add(picker);
                detailPanel.Children.Add(row);
                matches.Add((match.GetProperty("path").GetString()!, picker, ids));
            }
            detailPanel.Children.Add(new TextBlock
            {
                Text = Loc.T("OnlineLookup.Matches.Footer"), Style = StyleOf("CaptionTextBlockStyle"),
                Foreground = Themed.Brush("TextFillColorSecondaryBrush"), TextWrapping = TextWrapping.Wrap,
            });

            detailPanel.Children.Add(new TextBlock { Text = Loc.T("OnlineLookup.Fields"), Style = StyleOf("BodyStrongTextBlockStyle"), Margin = new Thickness(0, 6, 0, 0) });
            var chosen = (Preferences.LookupFields ?? AudioFiles.DefaultLookupFields).ToHashSet();
            var fields = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 250, MaximumRowsOrColumns = 2 };
            foreach (var field in detail.GetProperty("fields").EnumerateArray().Select(f => f.GetString()!))
            {
                var box = new CheckBox { Content = Loc.T(FieldNames.GetValueOrDefault(field, field)), IsChecked = chosen.Contains(field) };
                void Changed()
                {
                    var stored = (Preferences.LookupFields ?? AudioFiles.DefaultLookupFields).ToHashSet();
                    if (box.IsChecked == true) stored.Add(field); else stored.Remove(field);
                    Preferences.LookupFields = stored.Order().ToList();
                    UpdateApply();
                }
                box.Checked += (_, _) => Changed();
                box.Unchecked += (_, _) => Changed();
                fields.Children.Add(box);
                fieldBoxes.Add((field, box));
            }
            detailPanel.Children.Add(fields);
            content.Content = detailPanel;
            UpdateApply();
        }

        searchButton.Click += async (_, _) => await Search();
        artistBox.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                e.Handled = true;
                albumBox.Focus(FocusState.Programmatic);
            }
        };
        albumBox.KeyDown += async (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                e.Handled = true;
                await Search();
            }
        };

        dialog.PrimaryButtonClick += async (_, e) =>
        {
            if (release == null) return;
            var deferral = e.GetDeferral();
            dialog.IsPrimaryButtonEnabled = false;
            var pairs = new JsonArray();
            foreach (var (path, picker, trackIDs) in matches)
            {
                if (trackIDs[Math.Max(picker.SelectedIndex, 0)] is { } trackID) pairs.Add(new JsonObject { ["path"] = path, ["trackID"] = trackID });
            }
            var chosen = new JsonArray();
            foreach (var (field, box) in fieldBoxes.Where(f => f.Box.IsChecked == true)) chosen.Add(field);
            var result = await engine.Call("lookupApply", new JsonObject { ["release"] = release.DeepClone(), ["fields"] = chosen, ["pairs"] = pairs });
            if (result.Ok && result.Result.GetProperty("applied").GetBoolean())
            {
                applied = true;
            }
            else
            {
                e.Cancel = true;
                detailPanel.Children.Insert(0, new TextBlock
                {
                    Text = Loc.T("TagEditor.SaveFailed.Message"), Foreground = Themed.Brush("SystemFillColorCriticalBrush"), TextWrapping = TextWrapping.Wrap,
                });
                UpdateApply();
            }
            deferral.Complete();
        };

        await Dialogs.Show(dialog);
        return applied;
    }

    static Style StyleOf(string key) => (Style)Application.Current.Resources[key];
}
