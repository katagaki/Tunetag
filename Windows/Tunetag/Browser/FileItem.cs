using System.ComponentModel;
using System.Text.Json;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json.Nodes;
using Tunetag.Engine;
using Windows.Storage.Streams;

namespace Tunetag.Browser;

/// A column of the list view.
public sealed record ListColumn(string Id, string Property, string TitleKey, double Width, bool IsNumeric = false, bool IsDate = false)
{
    public static readonly IReadOnlyList<ListColumn> All =
    [
        new("fileName", nameof(FileItem.Name), "Column.FileName", 200),
        new("folder", nameof(FileItem.Folder), "Column.Folder", 200),
        new("title", nameof(FileItem.Title), "Tag.Title", 200),
        new("artist", nameof(FileItem.Artist), "Tag.Artist", 150),
        new("album", nameof(FileItem.Album), "Tag.Album", 200),
        new("albumArtist", nameof(FileItem.AlbumArtist), "Tag.AlbumArtist", 150),
        new("year", nameof(FileItem.Year), "Tag.Year", 70, IsNumeric: true),
        new("trackNumber", nameof(FileItem.TrackNumber), "Tag.Track", 70, IsNumeric: true),
        new("discNumber", nameof(FileItem.DiscNumber), "Tag.Disc", 70, IsNumeric: true),
        new("genre", nameof(FileItem.Genre), "Tag.Genre", 110),
        new("composer", nameof(FileItem.Composer), "Tag.Composer", 150),
        new("dateAdded", nameof(FileItem.DateAdded), "Column.DateAdded", 150, IsDate: true),
        new("dateModified", nameof(FileItem.DateModified), "Column.DateModified", 150, IsDate: true),
    ];

    public string Title => Loc.T(TitleKey);

    /// Every column, in the order chosen in Settings.
    public static List<ListColumn> Ordered
    {
        get
        {
            var stored = Preferences.ColumnOrder.Select(id => All.FirstOrDefault(c => c.Id == id)).OfType<ListColumn>().ToList();
            return stored.Concat(All.Where(c => !stored.Contains(c))).ToList();
        }
    }

    public static List<ListColumn> Visible => Ordered.Where(c => !Preferences.HiddenColumns.Contains(c.Id)).ToList();
}

/// A file in the browser, with the tag values the list shows once they've been read.
public sealed class FileItem : INotifyPropertyChanged
{
    static readonly PropertyChangedEventArgs Everything = new(null);
    static readonly PropertyChangedEventArgs ThumbnailChanged = new(nameof(Thumbnail));

    public string Name { get; }
    public string Path { get; }
    public string Folder { get; set; } = "";
    public string[] Components { get; }

    public string Title { get; private set; } = "";
    public string Artist { get; private set; } = "";
    public string Album { get; private set; } = "";
    public string AlbumArtist { get; private set; } = "";
    public string Year { get; private set; } = "";
    public string TrackNumber { get; private set; } = "";
    public string DiscNumber { get; private set; } = "";
    public string Genre { get; private set; } = "";
    public string Composer { get; private set; } = "";
    public string DateAdded { get; private set; } = "";
    public string DateModified { get; private set; } = "";
    public DateTime Added { get; private set; }
    public DateTime Modified { get; private set; }
    public bool IsLoaded { get; private set; }

    ImageSource? thumbnail;
    bool thumbnailRequested;

    public event PropertyChangedEventHandler? PropertyChanged;

    public FileItem(string path)
    {
        Path = path;
        Name = System.IO.Path.GetFileName(path);
        Components = path.Split(System.IO.Path.DirectorySeparatorChar);
    }

    public string Value(ListColumn column) => column.Id switch
    {
        "fileName" => Name,
        "folder" => Folder,
        "title" => Title,
        "artist" => Artist,
        "album" => Album,
        "albumArtist" => AlbumArtist,
        "year" => Year,
        "trackNumber" => TrackNumber,
        "discNumber" => DiscNumber,
        "genre" => Genre,
        "composer" => Composer,
        "dateAdded" => DateAdded,
        "dateModified" => DateModified,
        _ => "",
    };

    public DateTime Date(ListColumn column) => column.Id == "dateAdded" ? Added : Modified;

    /// Takes the tag values the engine read, or none for a file it couldn't read.
    public void Load(JsonElement summary)
    {
        string Text(string name) =>
            summary.ValueKind == JsonValueKind.Object && summary.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "";
        Title = Text("title");
        Artist = Text("artist");
        Album = Text("album");
        AlbumArtist = Text("albumArtist");
        Year = Text("year");
        TrackNumber = Text("trackNumber");
        DiscNumber = Text("discNumber");
        Genre = Text("genre");
        Composer = Text("composer");
        try
        {
            var info = new FileInfo(Path);
            Added = info.CreationTime;
            Modified = info.LastWriteTime;
            DateAdded = Added.ToString("g");
            DateModified = Modified.ToString("g");
        }
        catch
        {
            // The dates stay empty.
        }
        IsLoaded = true;
        PropertyChanged?.Invoke(this, Everything);
    }

    /// Forgets what was read, after the file has been saved.
    public void Invalidate()
    {
        IsLoaded = false;
        thumbnailRequested = false;
    }

    /// The file's album art, read the first time its tile is shown. Files without any keep the tile's placeholder.
    public ImageSource? Thumbnail
    {
        get
        {
            if (!thumbnailRequested)
            {
                thumbnailRequested = true;
                _ = LoadThumbnail();
            }
            return thumbnail;
        }
    }

    async Task LoadThumbnail()
    {
        ImageSource? loaded = null;
        try
        {
            var cover = await EngineClient.Shared.Call("cover", new JsonObject { ["path"] = Path });
            if (cover.Payload is { } data)
            {
                using var stream = new InMemoryRandomAccessStream();
                await stream.WriteAsync(data.AsBuffer());
                stream.Seek(0);
                var bitmap = new BitmapImage { DecodePixelWidth = 144 };
                await bitmap.SetSourceAsync(stream);
                loaded = bitmap;
            }
        }
        catch
        {
            // The tile keeps its placeholder.
        }
        if (ReferenceEquals(loaded, thumbnail)) return;
        thumbnail = loaded;
        PropertyChanged?.Invoke(this, ThumbnailChanged);
    }
}
