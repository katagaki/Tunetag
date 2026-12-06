using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Tunetag.Browser;
using Tunetag.Engine;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;

namespace Tunetag.Inspector;

/// A tag of the file that the standard fields don't cover.
public sealed record ExtendedField(string Key, string Name, string Value);

/// Edits the tags of the selected files. Several files show the values they share,
/// and only the fields that were changed are written to them.
public sealed class InspectorView : Grid
{
    static readonly string[] TextFields =
    [
        "title", "artist", "album", "albumArtist", "year", "track", "trackTotal", "genre", "composer",
        "discNumber", "discTotal", "grouping", "bpm", "comment", "lyrics", "titleSortOrder", "artistSortOrder",
        "albumSortOrder", "albumArtistSortOrder", "composerSortOrder", "conductor", "publisher", "copyright", "encodedBy",
    ];
    static readonly string[] NumberFields = ["track", "trackTotal", "discNumber", "discTotal", "bpm"];
    static readonly TimeSpan SelectionDebounce = TimeSpan.FromMilliseconds(250);

    readonly EngineClient engine = EngineClient.Shared;
    readonly Func<IntPtr> windowHandle;

    List<FileItem> files = new();
    List<FileItem> loadedFiles = new();
    Dictionary<string, string?> tag = new();
    Dictionary<string, string?> loadedTag = new();
    Dictionary<string, string?> information = new();
    bool? compilation, loadedCompilation;
    byte[]? albumArt, loadedAlbumArt;
    bool albumArtRemoved;
    List<ExtendedField> extended = new(), loadedExtended = new();
    bool isLoading, isSaving, wasDirty, syncing;
    bool sortingExpanded, advancedExpanded;
    bool showsExtendedTags = Preferences.ShowExtendedTags;
    int generation;

    readonly StackPanel placeholder;
    readonly ProgressRing ring;
    readonly Grid form;
    readonly ScrollViewer scroller;
    readonly Button lookupButton, saveButton;
    readonly ProgressBar progress;
    readonly Grid actionBar;
    TextBlock? invalidNumbers;

    public event Action<IReadOnlyList<FileItem>>? Saved;
    public event Action<bool>? DirtyChanged;
    public event Action? StateChanged;

    public InspectorView(Func<IntPtr> windowHandle)
    {
        this.windowHandle = windowHandle;

        placeholder = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24) };
        placeholder.Children.Add(new FontIcon { Glyph = "", FontSize = 40, Foreground = BrushOf("TextFillColorTertiaryBrush"), Margin = new Thickness(0, 0, 0, 6) });
        placeholder.Children.Add(new TextBlock { Text = Loc.T("Inspector.NoSelection"), Style = StyleOf("SubtitleTextBlockStyle"), HorizontalAlignment = HorizontalAlignment.Center });
        placeholder.Children.Add(new TextBlock
        {
            Text = Loc.T("Inspector.NoSelection.Description"), Foreground = BrushOf("TextFillColorSecondaryBrush"),
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
        });

        ring = new ProgressRing { IsActive = true, Width = 28, Height = 28, Visibility = Visibility.Collapsed };

        form = new Grid { Visibility = Visibility.Collapsed };
        form.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        form.Children.Add(scroller);

        lookupButton = BarButton(new FontIcon { Glyph = "", FontSize = 15 }, Loc.T("OnlineLookup.Title"));
        lookupButton.Click += (_, _) => RequestOnlineLookup();
        var tokensButton = BarButton(new TextBlock { Text = "{ }", FontFamily = new FontFamily("Consolas"), FontSize = 13, Margin = new Thickness(0, -2, 0, 0) }, Loc.T("TagEditor.Tokens.Title"));
        tokensButton.Flyout = TokensFlyout();
        var moreButton = BarButton(new FontIcon { Glyph = "", FontSize = 15 }, Loc.T("TagEditor.MoreActions"));
        var removeAll = new MenuFlyoutItem { Text = Loc.T("TagEditor.RemoveAllTags"), Icon = new FontIcon { Glyph = "" } };
        removeAll.Click += async (_, _) =>
        {
            if (await Dialogs.Confirm(XamlRoot, Loc.T("TagEditor.RemoveAllTags.Confirm"), Loc.T("TagEditor.RemoveAllTags"))) RemoveAllTags();
        };
        var moreMenu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Top };
        moreMenu.Items.Add(removeAll);
        moreButton.Flyout = moreMenu;
        progress = new ProgressBar { Width = 80, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        saveButton = new Button { Content = Loc.T("Shared.Save"), Style = StyleOf("AccentButtonStyle"), MinWidth = 72 };
        saveButton.Click += (_, _) => Save();

        actionBar = new Grid
        {
            Padding = new Thickness(12, 10, 12, 10), ColumnSpacing = 6,
            BorderBrush = BrushOf("DividerStrokeColorDefaultBrush"), BorderThickness = new Thickness(0, 1, 0, 0),
        };
        for (var index = 0; index < 6; index++)
            actionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = index == 3 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        var column = 0;
        foreach (var element in new FrameworkElement[] { lookupButton, tokensButton, moreButton, new Border(), progress, saveButton })
        {
            SetColumn(element, column++);
            actionBar.Children.Add(element);
        }
        SetRow(actionBar, 1);
        form.Children.Add(actionBar);

        Children.Add(placeholder);
        Children.Add(ring);
        Children.Add(form);

        Preferences.ShowExtendedTagsChanged += OnShowExtendedTagsChanged;
        Unloaded += (_, _) => Preferences.ShowExtendedTagsChanged -= OnShowExtendedTagsChanged;
    }

    // MARK: - State

    public bool IsBatchEditing => loadedFiles.Count > 1;

    public bool IsDirty =>
        loadedFiles.Count > 0 && (TextFields.Any(IsChanged) || compilation != loadedCompilation || albumArtRemoved ||
                                  !ReferenceEquals(albumArt, loadedAlbumArt) || !extended.SequenceEqual(loadedExtended));

    public bool CanEditExtendedTags => showsExtendedTags && loadedFiles.Count == 1;

    public bool HasValidNumbers => NumberFields.All(name => (tag.GetValueOrDefault(name) ?? "").All(char.IsAsciiDigit));

    public bool CanSave => IsDirty && !isLoading && !isSaving && HasValidNumbers && loadedFiles.SequenceEqual(files);

    public bool CanLookUpOnline => loadedFiles.Count > 0 && !isLoading && !isSaving && loadedFiles.SequenceEqual(files);

    bool IsChanged(string name) => Normalized(tag.GetValueOrDefault(name)) != Normalized(loadedTag.GetValueOrDefault(name));

    /// Text boxes end lines with a carriage return, whatever the file used.
    static string? Normalized(string? text) => text?.Replace("\r\n", "\n").Replace('\r', '\n');

    void OnShowExtendedTagsChanged()
    {
        showsExtendedTags = Preferences.ShowExtendedTags;
        // Hidden edits would be saved without being seen, so drop them
        if (!showsExtendedTags) extended = loadedExtended.ToList();
        if (loadedFiles.Count > 0) BuildForm();
        Changed();
    }

    void Changed()
    {
        saveButton.IsEnabled = CanSave;
        lookupButton.IsEnabled = CanLookUpOnline;
        if (invalidNumbers != null) invalidNumbers.Visibility = HasValidNumbers ? Visibility.Collapsed : Visibility.Visible;
        var dirty = IsDirty;
        if (dirty != wasDirty)
        {
            wasDirty = dirty;
            DirtyChanged?.Invoke(dirty);
        }
        StateChanged?.Invoke();
    }

    void UpdateVisibility()
    {
        placeholder.Visibility = files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ring.Visibility = files.Count > 0 && loadedFiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        form.Visibility = files.Count > 0 && loadedFiles.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var busy = isLoading || isSaving;
        scroller.IsEnabled = !busy;
        scroller.Opacity = isLoading ? 0.5 : 1;
        foreach (var child in actionBar.Children.OfType<Control>()) child.IsEnabled = !busy;
        progress.Visibility = isSaving ? Visibility.Visible : Visibility.Collapsed;
        Changed();
    }

    // MARK: - Loading

    public async void Select(IReadOnlyList<FileItem> newFiles)
    {
        if (newFiles.SequenceEqual(files)) return;
        var current = ++generation;
        files = newFiles.ToList();
        if (files.Count == 0)
        {
            isLoading = false;
            Show(new(), null, null, new(), new(), new());
            return;
        }
        isLoading = true;
        UpdateVisibility();
        await Task.Delay(SelectionDebounce);
        if (current != generation) return;
        await Load(files, current);
    }

    async Task Load(List<FileItem> filesToLoad, int current)
    {
        var paths = new JsonArray();
        foreach (var file in filesToLoad) paths.Add(file.Path);
        var result = await engine.Call("read", new JsonObject { ["paths"] = paths });
        if (current != generation) return;

        var values = new Dictionary<string, string?>();
        var details = new Dictionary<string, string?>();
        bool? isCompilation = null;
        var fields = new List<ExtendedField>();
        if (result.Ok && result.Result.GetProperty("found").GetBoolean())
        {
            foreach (var property in result.Result.GetProperty("tag").EnumerateObject())
            {
                if (property.Name == "isCompilation")
                {
                    isCompilation = property.Value.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null };
                }
                else
                {
                    var text = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null;
                    if (TextFields.Contains(property.Name)) values[property.Name] = text;
                    else details[property.Name] = text;
                }
            }
            foreach (var field in result.Result.GetProperty("extended").EnumerateArray())
            {
                fields.Add(new ExtendedField(field.GetProperty("key").GetString()!, field.GetProperty("name").GetString()!,
                                             field.GetProperty("value").GetString() ?? ""));
            }
        }
        isLoading = false;
        Show(values, isCompilation, result.Payload, fields, details, filesToLoad);
    }

    void Show(Dictionary<string, string?> newTag, bool? newCompilation, byte[]? newAlbumArt, List<ExtendedField> newExtended,
              Dictionary<string, string?> newInformation, List<FileItem> newFiles)
    {
        loadedFiles = newFiles.ToList();
        loadedTag = newTag;
        tag = new Dictionary<string, string?>(newTag);
        loadedCompilation = compilation = newCompilation;
        loadedAlbumArt = albumArt = newAlbumArt;
        albumArtRemoved = false;
        loadedExtended = newExtended;
        extended = newExtended.ToList();
        information = newInformation;
        if (loadedFiles.Count > 0) BuildForm();
        UpdateVisibility();
    }

    // MARK: - Saving

    public async void Save()
    {
        if (!CanSave) return;
        var savingFiles = files.ToList();
        var values = new JsonObject();
        foreach (var name in TextFields)
        {
            if (IsChanged(name) && tag.GetValueOrDefault(name) is { } text) values[name] = Normalized(text);
        }
        if (compilation != loadedCompilation && compilation is { } flag) values["isCompilation"] = flag;
        var properties = !extended.SequenceEqual(loadedExtended) ? ExtendedPropertyChanges() : new();
        var art = !ReferenceEquals(albumArt, loadedAlbumArt) && albumArt != null ? await SanitizedImage(albumArt) : null;
        var removingArt = albumArtRemoved;

        BeginWriting(savingFiles.Count);
        var unsupported = new HashSet<string>();
        var allSaved = true;
        // The engine runs a few requests at once, so the files are saved a few at a time.
        await Task.WhenAll(savingFiles.Select(async file =>
        {
            var request = new JsonObject
            {
                ["path"] = file.Path,
                ["tag"] = values.DeepClone(),
                ["albumArtRemoved"] = removingArt,
                ["properties"] = JsonSerializer.SerializeToNode(properties),
            };
            var result = await engine.Call("save", request, art);
            var saved = result.Ok && result.Result.GetProperty("saved").GetBoolean();
            allSaved = allSaved && saved;
            if (saved)
            {
                foreach (var key in result.Result.GetProperty("unsupported").EnumerateArray()) unsupported.Add(key.GetString()!);
            }
            progress.Value += 1;
        }));
        await FinishWriting(savingFiles);
        if (!allSaved)
        {
            await Dialogs.Alert(XamlRoot, Loc.T("TagEditor.SaveFailed.Message"));
        }
        else if (loadedFiles.SequenceEqual(savingFiles))
        {
            await ReportUnsupportedKeys(properties);
        }
    }

    /// Every extended property's new values, where an empty list removes a property that was deleted.
    Dictionary<string, List<string>> ExtendedPropertyChanges()
    {
        var changes = new Dictionary<string, List<string>>();
        foreach (var field in loadedExtended) changes[field.Key] = new();
        foreach (var field in extended.Where(field => field.Value.Length > 0))
        {
            if (!changes.TryGetValue(field.Key, out var list)) changes[field.Key] = list = new();
            list.Add(field.Value);
        }
        return changes;
    }

    /// Lists the saved properties that didn't come back when the file was read again.
    async Task ReportUnsupportedKeys(Dictionary<string, List<string>> properties)
    {
        var loadedKeys = loadedExtended.Select(field => field.Key).ToHashSet();
        var missing = properties.Where(pair => pair.Value.Count > 0 && !loadedKeys.Contains(pair.Key)).Select(pair => pair.Key).ToList();
        if (missing.Count == 0) return;
        var names = new List<string>();
        foreach (var key in missing)
        {
            var result = await engine.Call("tagKey", new JsonObject { ["name"] = key });
            names.Add(result.Ok ? result.Result.GetProperty("name").GetString() ?? key : key);
        }
        names.Sort(AudioFiles.Compare);
        await Dialogs.Alert(XamlRoot, Loc.T("ExtendedTags.Unsupported"), string.Join(", ", names));
    }

    public async void RemoveAllTags()
    {
        if (loadedFiles.Count == 0 || isLoading || isSaving) return;
        var removingFiles = loadedFiles.ToList();
        BeginWriting(removingFiles.Count);
        var allRemoved = true;
        foreach (var file in removingFiles)
        {
            var result = await engine.Call("removeAllTags", new JsonObject { ["path"] = file.Path });
            allRemoved = allRemoved && result.Ok && result.Result.GetProperty("removed").GetBoolean();
            progress.Value += 1;
        }
        await FinishWriting(removingFiles);
        if (!allRemoved) await Dialogs.Alert(XamlRoot, Loc.T("TagEditor.RemoveAllTags.Failed"));
    }

    void BeginWriting(int count)
    {
        isSaving = true;
        progress.Maximum = Math.Max(count, 1);
        progress.Value = 0;
        UpdateVisibility();
    }

    /// Reads the files that were written again, so tokens show as the values they became.
    async Task FinishWriting(List<FileItem> writtenFiles)
    {
        Saved?.Invoke(writtenFiles);
        if (writtenFiles.SequenceEqual(files)) await Load(writtenFiles, ++generation);
        isSaving = false;
        UpdateVisibility();
    }

    public void ReloadAfterOnlineLookup(List<FileItem> writtenFiles) => _ = FinishWriting(writtenFiles);

    public async void RequestOnlineLookup()
    {
        if (!CanLookUpOnline) return;
        if (IsDirty)
        {
            await Dialogs.Alert(XamlRoot, Loc.T("OnlineLookup.SaveFirst"));
            return;
        }
        var lookupFiles = loadedFiles.ToList();
        var artist = tag.GetValueOrDefault("albumArtist") ?? tag.GetValueOrDefault("artist") ?? "";
        if (await LookupDialog.Show(XamlRoot, lookupFiles, artist, tag.GetValueOrDefault("album") ?? "")) ReloadAfterOnlineLookup(lookupFiles);
    }

    // MARK: - Album art

    /// Album art is written as PNG, whatever the chosen image was.
    static async Task<byte[]?> SanitizedImage(byte[] data)
    {
        try
        {
            using var input = new InMemoryRandomAccessStream();
            await input.WriteAsync(data.AsBuffer());
            input.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(input);
            using var bitmap = await decoder.GetSoftwareBitmapAsync();
            using var output = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
            encoder.SetSoftwareBitmap(bitmap);
            await encoder.FlushAsync();
            var bytes = new byte[output.Size];
            output.Seek(0);
            await output.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
            return bytes;
        }
        catch
        {
            return null;
        }
    }

    static async Task<ImageSource?> ImageFrom(byte[] data)
    {
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(data.AsBuffer());
            stream.Seek(0);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    async Task<bool> SetAlbumArt(StorageFile file)
    {
        try
        {
            var data = await File.ReadAllBytesAsync(file.Path);
            if (await ImageFrom(data) == null) return false;
            albumArt = data;
            albumArtRemoved = false;
            BuildForm();
            Changed();
            return true;
        }
        catch
        {
            return false;
        }
    }

    FrameworkElement AlbumArtHeader()
    {
        var generic = ActualTheme == ElementTheme.Dark ? "AlbumGenericDark.svg" : "AlbumGeneric.svg";
        var image = new Image
        {
            Stretch = Stretch.UniformToFill,
            Source = new SvgImageSource(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", generic))),
        };
        if (albumArt is { } data) _ = ShowArt();
        async Task ShowArt()
        {
            if (await ImageFrom(data) is { } source) image.Source = source;
        }

        var frame = new Border
        {
            Width = 180, Height = 180, CornerRadius = new CornerRadius(10), Child = image, AllowDrop = true,
            BorderBrush = BrushOf("ControlStrokeColorDefaultBrush"), BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        frame.DragOver += (_, e) =>
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems)) e.AcceptedOperation = DataPackageOperation.Copy;
            e.Handled = true;
        };
        frame.Drop += async (_, e) =>
        {
            e.Handled = true;
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            var dropped = await e.DataView.GetStorageItemsAsync();
            if (dropped.OfType<StorageFile>().FirstOrDefault() is { } file) await SetAlbumArt(file);
        };

        var choose = new Button { Content = Loc.T("Inspector.ChooseAlbumArt") };
        choose.Click += async (_, _) =>
        {
            var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.PicturesLibrary };
            foreach (var extension in new[] { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".heic" }) picker.FileTypeFilter.Add(extension);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, windowHandle());
            if (await picker.PickSingleFileAsync() is { } file) await SetAlbumArt(file);
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center };
        buttons.Children.Add(choose);
        if (albumArt != null)
        {
            var remove = new Button { Content = Loc.T("Inspector.RemoveAlbumArt") };
            ToolTipService.SetToolTip(remove, Loc.T("TagEditor.RemoveAlbumArt"));
            remove.Click += (_, _) =>
            {
                albumArt = null;
                albumArtRemoved = true;
                BuildForm();
                Changed();
            };
            buttons.Children.Add(remove);
        }

        var title = new TextBlock
        {
            Text = IsBatchEditing ? Loc.T("Window.FileCount", loadedFiles.Count) : loadedFiles.FirstOrDefault()?.Name ?? "",
            Style = StyleOf("BodyStrongTextBlockStyle"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
            MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis, IsTextSelectionEnabled = true,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var header = new StackPanel { Spacing = 12, Margin = new Thickness(0, 8, 0, 4) };
        header.Children.Add(frame);
        header.Children.Add(buttons);
        header.Children.Add(title);
        return header;
    }

    // MARK: - Form

    void BuildForm()
    {
        var offset = scroller.VerticalOffset;
        var batch = IsBatchEditing;
        var content = new StackPanel { Spacing = 8, Padding = new Thickness(16, 8, 16, 16) };
        content.Children.Add(AlbumArtHeader());

        content.Children.Add(Section(Loc.T("TagEditor.Section.Track"),
            Field("Tag.Title", "title"), Field("Tag.Artist", "artist"), Field("Tag.Composer", "composer"),
            Field("Tag.Conductor", "conductor"), Field("Tag.Genre", "genre"), Field("Tag.Grouping", "grouping"),
            Field("Tag.BPM", "bpm")));

        var numbers = new Grid { ColumnSpacing = 16 };
        numbers.ColumnDefinitions.Add(new ColumnDefinition());
        numbers.ColumnDefinitions.Add(new ColumnDefinition());
        var track = NumberPair("Tag.Track", "track", "trackTotal");
        var disc = NumberPair("Tag.Disc", "discNumber", "discTotal");
        SetColumn(disc, 1);
        numbers.Children.Add(track);
        numbers.Children.Add(disc);
        content.Children.Add(Section(Loc.T("Tag.Album"),
            Field("Tag.Album", "album"), Field("Tag.AlbumArtist", "albumArtist"), Field("Tag.Year", "year"), numbers, CompilationRow()));
        invalidNumbers = Footer(Loc.T("TagEditor.InvalidNumber.Message"));
        invalidNumbers.Foreground = BrushOf("SystemFillColorCriticalBrush");
        content.Children.Add(invalidNumbers);

        content.Children.Add(Section(Loc.T("TagEditor.Section.Publishing"),
            Field("Tag.Publisher", "publisher"), Field("Tag.Copyright", "copyright"), Field("Tag.EncodedBy", "encodedBy")));
        content.Children.Add(Section(Loc.T("TagEditor.Section.CommentLyrics"),
            Field("Tag.Comment", "comment", multiline: true), Field("Tag.Lyrics", "lyrics", multiline: true)));

        content.Children.Add(CollapsibleHeader(Loc.T("TagEditor.Section.Sorting"), sortingExpanded, expanded => sortingExpanded = expanded));
        if (sortingExpanded)
        {
            content.Children.Add(Card(
                Field("Tag.SortTitle", "titleSortOrder"), Field("Tag.SortArtist", "artistSortOrder"),
                Field("Tag.SortAlbum", "albumSortOrder"), Field("Tag.SortAlbumArtist", "albumArtistSortOrder"),
                Field("Tag.SortComposer", "composerSortOrder")));
            content.Children.Add(Footer(Loc.T("TagEditor.Section.Sorting.Footer")));
        }

        if (CanEditExtendedTags)
        {
            // Lists identifiers and ReplayGain too, so the read-only section isn't needed
            content.Children.Add(ExtendedTagsSection());
        }
        else if (!batch && (HasIdentifiers || HasReplayGain))
        {
            content.Children.Add(CollapsibleHeader(Loc.T("TagEditor.Section.AdvancedInformation"), advancedExpanded, expanded => advancedExpanded = expanded));
            if (advancedExpanded)
            {
                var rows = new List<FrameworkElement>();
                if (HasIdentifiers)
                {
                    rows.Add(InformationRow("Tag.ISRC", "isrc"));
                    rows.Add(InformationRow("Tag.ReleaseID", "musicBrainzReleaseID"));
                    rows.Add(InformationRow("Tag.RecordingID", "musicBrainzRecordingID"));
                }
                if (HasReplayGain)
                {
                    rows.Add(InformationRow("Tag.TrackGain", "replayGainTrackGain"));
                    rows.Add(InformationRow("Tag.TrackPeak", "replayGainTrackPeak"));
                    rows.Add(InformationRow("Tag.AlbumGain", "replayGainAlbumGain"));
                    rows.Add(InformationRow("Tag.AlbumPeak", "replayGainAlbumPeak"));
                }
                content.Children.Add(Card(rows.ToArray()));
                if (HasIdentifiers) content.Children.Add(Footer(Loc.T("TagEditor.Section.Identifiers.Footer")));
            }
        }

        scroller.Content = content;
        scroller.UpdateLayout();
        scroller.ChangeView(null, offset, null, true);
    }

    bool HasIdentifiers => new[] { "isrc", "musicBrainzReleaseID", "musicBrainzRecordingID" }.Any(name => !string.IsNullOrEmpty(information.GetValueOrDefault(name)));
    bool HasReplayGain => information.Keys.Where(name => name.StartsWith("replayGain")).Any(name => !string.IsNullOrEmpty(information[name]));

    FrameworkElement Section(string title, params FrameworkElement[] rows)
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(SectionTitle(title));
        panel.Children.Add(Card(rows));
        return panel;
    }

    static TextBlock SectionTitle(string title) => new()
    {
        Text = title, Style = StyleOf("BodyStrongTextBlockStyle"), Margin = new Thickness(4, 10, 0, 0),
    };

    static Border Card(params FrameworkElement[] rows)
    {
        var panel = new StackPanel { Spacing = 10 };
        foreach (var row in rows) panel.Children.Add(row);
        return new Border
        {
            Child = panel, Padding = new Thickness(12, 10, 12, 12), CornerRadius = new CornerRadius(8),
            Background = BrushOf("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = BrushOf("CardStrokeColorDefaultBrush"), BorderThickness = new Thickness(1),
        };
    }

    static TextBlock Footer(string text) => new()
    {
        Text = text, Style = StyleOf("CaptionTextBlockStyle"), Foreground = BrushOf("TextFillColorSecondaryBrush"),
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0, 4, 0),
    };

    FrameworkElement CollapsibleHeader(string title, bool expanded, Action<bool> toggle)
    {
        var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        label.Children.Add(new TextBlock { Text = title, Style = StyleOf("BodyStrongTextBlockStyle") });
        label.Children.Add(new FontIcon { Glyph = expanded ? "" : "", FontSize = 10, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button
        {
            Content = label, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
            Padding = new Thickness(4, 4, 8, 4), Margin = new Thickness(0, 6, 0, 0),
        };
        button.Click += (_, _) =>
        {
            toggle(!expanded);
            BuildForm();
        };
        return button;
    }

    /// A value that's kept as it is while it's null: typing nothing into a field that says Keep doesn't clear it.
    TextBox Box(string name, string? placeholderText = null)
    {
        var batch = IsBatchEditing;
        var box = new TextBox { Text = tag.GetValueOrDefault(name) ?? "", IsSpellCheckEnabled = false };
        void ShowPlaceholder() => box.PlaceholderText = batch && tag.GetValueOrDefault(name) == null ? Loc.T("BatchEdit.Keep") : placeholderText ?? "";
        ShowPlaceholder();
        box.TextChanged += (_, _) =>
        {
            if (syncing) return;
            if (tag.GetValueOrDefault(name) == null && box.Text.Length == 0) return;
            tag[name] = box.Text;
            ShowPlaceholder();
            (box.Tag as Action)?.Invoke();
            Changed();
        };
        return box;
    }

    /// The button beside a field that puts it back to keeping each file's own value.
    Button DontChangeButton(TextBox box, params string[] names)
    {
        var button = new Button
        {
            Content = new FontIcon { Glyph = "", FontSize = 12 }, Padding = new Thickness(6), VerticalAlignment = VerticalAlignment.Bottom,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
        };
        ToolTipService.SetToolTip(button, Loc.T("BatchEdit.DontChange"));
        void Update()
        {
            var kept = tag.GetValueOrDefault(names[0]) == null;
            button.Opacity = kept ? 0 : 1;
            button.IsHitTestVisible = !kept;
        }
        Update();
        box.Tag = (Action)Update;
        button.Click += (_, _) =>
        {
            tag[names[0]] = null;
            syncing = true;
            box.Text = "";
            syncing = false;
            box.PlaceholderText = Loc.T("BatchEdit.Keep");
            Update();
            Changed();
        };
        return button;
    }

    FrameworkElement Field(string titleKey, string name, bool multiline = false)
    {
        var box = Box(name);
        box.Header = Caption(Loc.T(titleKey));
        if (multiline)
        {
            box.AcceptsReturn = true;
            box.TextWrapping = TextWrapping.Wrap;
            box.MaxHeight = 170;
            ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        }
        if (!IsBatchEditing) return box;
        var row = new Grid { ColumnSpacing = 4 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var button = DontChangeButton(box, name);
        SetColumn(button, 1);
        row.Children.Add(box);
        row.Children.Add(button);
        return row;
    }

    static TextBlock Caption(string text) => new()
    {
        Text = text, Style = StyleOf("CaptionTextBlockStyle"), Foreground = BrushOf("TextFillColorSecondaryBrush"),
    };

    FrameworkElement NumberPair(string titleKey, string numberName, string totalName)
    {
        var number = Box(numberName);
        var total = Box(totalName, Loc.T("Tag.Total"));
        number.MinWidth = total.MinWidth = 0;
        var row = new Grid { ColumnSpacing = 6 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        var slash = new TextBlock { Text = "/", Foreground = BrushOf("TextFillColorTertiaryBrush"), VerticalAlignment = VerticalAlignment.Center };
        SetColumn(slash, 1);
        SetColumn(total, 2);
        row.Children.Add(number);
        row.Children.Add(slash);
        row.Children.Add(total);
        if (IsBatchEditing)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var button = DontChangeButton(number, numberName);
            SetColumn(button, 3);
            row.Children.Add(button);
        }
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(Caption(Loc.T(titleKey)));
        panel.Children.Add(row);
        return panel;
    }

    FrameworkElement CompilationRow()
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = Loc.T("Tag.Compilation"), VerticalAlignment = VerticalAlignment.Center });
        FrameworkElement control;
        if (IsBatchEditing)
        {
            var picker = new ComboBox { MinWidth = 110 };
            picker.Items.Add(Loc.T("BatchEdit.Keep"));
            picker.Items.Add(Loc.T("Shared.Yes"));
            picker.Items.Add(Loc.T("Shared.No"));
            picker.SelectedIndex = compilation switch { true => 1, false => 2, _ => 0 };
            picker.SelectionChanged += (_, _) =>
            {
                compilation = picker.SelectedIndex switch { 1 => true, 2 => false, _ => null };
                Changed();
            };
            control = picker;
        }
        else
        {
            var toggle = new ToggleSwitch { IsOn = compilation ?? false, OnContent = "", OffContent = "", MinWidth = 0, Margin = new Thickness(0, -4, -8, -4) };
            toggle.Toggled += (_, _) =>
            {
                compilation = toggle.IsOn;
                Changed();
            };
            control = toggle;
        }
        SetColumn(control, 1);
        row.Children.Add(control);
        return row;
    }

    FrameworkElement InformationRow(string titleKey, string name)
    {
        var panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(Caption(Loc.T(titleKey)));
        panel.Children.Add(new TextBlock { Text = information.GetValueOrDefault(name) ?? "", IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap });
        return panel;
    }

    // MARK: - Extended tags

    FrameworkElement ExtendedTagsSection()
    {
        var rows = new List<FrameworkElement>();
        if (extended.Count == 0) rows.Add(new TextBlock { Text = Loc.T("ExtendedTags.Empty"), Foreground = BrushOf("TextFillColorSecondaryBrush") });
        for (var index = 0; index < extended.Count; index++) rows.Add(ExtendedFieldRow(index));

        var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        label.Children.Add(new FontIcon { Glyph = "", FontSize = 12 });
        label.Children.Add(new TextBlock { Text = Loc.T("ExtendedTags.AddField") });
        var add = new HyperlinkButton { Content = label, Padding = new Thickness(6, 4, 8, 4), Margin = new Thickness(-6, 0, 0, -4) };
        add.Click += (_, _) => AddFieldFlyout().ShowAt(add);
        rows.Add(add);
        return Section(Loc.T("TagEditor.ExtendedTags"), rows.ToArray());
    }

    FrameworkElement ExtendedFieldRow(int index)
    {
        var field = extended[index];
        var box = new TextBox
        {
            Text = field.Value, Header = Caption(field.Name), IsSpellCheckEnabled = false,
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 170,
        };
        ToolTipService.SetToolTip(box, field.Key);
        box.TextChanged += (_, _) =>
        {
            extended[index] = extended[index] with { Value = Normalized(box.Text) ?? "" };
            Changed();
        };
        var remove = new Button
        {
            Content = new FontIcon { Glyph = "", FontSize = 12 }, Padding = new Thickness(6), VerticalAlignment = VerticalAlignment.Bottom,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
        };
        ToolTipService.SetToolTip(remove, Loc.T("Inspector.RemoveField"));
        remove.Click += (_, _) =>
        {
            extended.RemoveAt(index);
            BuildForm();
            Changed();
        };
        var row = new Grid { ColumnSpacing = 4 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        SetColumn(remove, 1);
        row.Children.Add(box);
        row.Children.Add(remove);
        return row;
    }

    Flyout AddFieldFlyout()
    {
        var flyout = new Flyout();
        var name = new TextBox { PlaceholderText = Loc.T("ExtendedTags.FieldName"), IsSpellCheckEnabled = false };
        var value = new TextBox { PlaceholderText = Loc.T("ExtendedTags.Value"), IsSpellCheckEnabled = false };
        var cancel = new Button { Content = Loc.T("Shared.Cancel") };
        var add = new Button { Content = Loc.T("Shared.Add"), Style = StyleOf("AccentButtonStyle"), IsEnabled = false };
        string key = "", displayName = "";
        // Fields the standard editor covers are left to it, so the two don't overwrite each other.
        name.TextChanged += async (_, _) =>
        {
            var typed = name.Text;
            var result = await engine.Call("tagKey", new JsonObject { ["name"] = typed });
            if (typed != name.Text || !result.Ok) return;
            key = result.Result.GetProperty("key").GetString() ?? "";
            displayName = result.Result.GetProperty("name").GetString() ?? key;
            add.IsEnabled = key.Length > 0 && !result.Result.GetProperty("isEditorKey").GetBoolean();
        };
        cancel.Click += (_, _) => flyout.Hide();
        add.Click += (_, _) =>
        {
            flyout.Hide();
            extended.Add(new ExtendedField(key, displayName, value.Text));
            BuildForm();
            Changed();
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(add);
        var panel = new StackPanel { Spacing = 12, Width = 260 };
        panel.Children.Add(new TextBlock { Text = Loc.T("ExtendedTags.AddField"), Style = StyleOf("BodyStrongTextBlockStyle") });
        panel.Children.Add(name);
        panel.Children.Add(value);
        panel.Children.Add(buttons);
        flyout.Content = panel;
        return flyout;
    }

    // MARK: - Action bar

    static Button BarButton(UIElement content, string tip)
    {
        var button = new Button
        {
            Content = content, Width = 34, Height = 32, Padding = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
        };
        ToolTipService.SetToolTip(button, tip);
        return button;
    }

    static Flyout TokensFlyout()
    {
        var panel = new StackPanel { Spacing = 12, Width = 320 };
        panel.Children.Add(new TextBlock { Text = Loc.T("TagEditor.Tokens.Title"), Style = StyleOf("BodyStrongTextBlockStyle") });
        foreach (var (name, descriptionKey) in new[]
        {
            ("FILENAME", "TagEditor.Tokens.Filename.Description"),
            ("SPLITFRONT", "TagEditor.Tokens.SplitFront.Description"),
            ("SPLITBACK", "TagEditor.Tokens.SplitBack.Description"),
        })
        {
            var token = $"%{name}%";
            var text = new StackPanel { Spacing = 2 };
            text.Children.Add(new TextBlock { Text = token, FontFamily = new FontFamily("Consolas"), FontWeight = Microsoft.UI.Text.FontWeights.Bold, IsTextSelectionEnabled = true });
            text.Children.Add(new TextBlock
            {
                Text = Loc.T(descriptionKey), Style = StyleOf("CaptionTextBlockStyle"), Foreground = BrushOf("TextFillColorSecondaryBrush"),
                TextWrapping = TextWrapping.Wrap,
            });
            var icon = new FontIcon { Glyph = "", FontSize = 14 };
            var copy = new Button
            {
                Content = icon, Padding = new Thickness(8), VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), BorderThickness = new Thickness(0),
            };
            ToolTipService.SetToolTip(copy, Loc.T("Menu.Copy"));
            copy.Click += async (_, _) =>
            {
                var package = new DataPackage();
                package.SetText(token);
                Clipboard.SetContent(package);
                icon.Glyph = "";
                await Task.Delay(1000);
                icon.Glyph = "";
            };
            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            SetColumn(copy, 1);
            row.Children.Add(text);
            row.Children.Add(copy);
            panel.Children.Add(row);
        }
        return new Flyout { Content = panel, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Top };
    }

    static Brush BrushOf(string key) => (Brush)Application.Current.Resources[key];
    static Style StyleOf(string key) => (Style)Application.Current.Resources[key];
}
