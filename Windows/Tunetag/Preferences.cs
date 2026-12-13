using System.Text.Json;

namespace Tunetag;

/// The app's settings, kept as JSON in the user's local application data.
public static class Preferences
{
    sealed class Values
    {
        public bool StartWithPreviousSelection { get; set; }
        public string ViewMode { get; set; } = "grid";
        public bool IncludeSubfolders { get; set; }
        public bool HasSeenIncludeSubfoldersTip { get; set; }
        public bool ShowExtendedTags { get; set; }
        public List<string> ColumnOrder { get; set; } = new();
        public List<string> HiddenColumns { get; set; } = new();
        public List<string> LastOpened { get; set; } = new();
        public List<string>? LookupFields { get; set; }
    }

    static Values values = new();
    static readonly string file = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tunetag", "settings.json");

    public static event Action? IncludeSubfoldersChanged;
    public static event Action? ShowExtendedTagsChanged;
    public static event Action? ColumnsChanged;

    public static void Load()
    {
        try
        {
            values = JsonSerializer.Deserialize<Values>(File.ReadAllText(file)) ?? new();
        }
        catch
        {
            values = new();
        }
    }

    static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(values));
        }
        catch
        {
            // The settings last until the app closes then.
        }
    }

    public static bool StartWithPreviousSelection
    {
        get => values.StartWithPreviousSelection;
        set { values.StartWithPreviousSelection = value; Save(); }
    }

    public static string ViewMode
    {
        get => values.ViewMode;
        set { values.ViewMode = value; Save(); }
    }

    /// Whether a folder shows the audio files in its subfolders too.
    public static bool IncludeSubfolders
    {
        get => values.IncludeSubfolders;
        set { values.IncludeSubfolders = value; Save(); IncludeSubfoldersChanged?.Invoke(); }
    }

    public static bool HasSeenIncludeSubfoldersTip
    {
        get => values.HasSeenIncludeSubfoldersTip;
        set { values.HasSeenIncludeSubfoldersTip = value; Save(); }
    }

    /// Whether the inspector lists the file's other tags below the standard fields.
    public static bool ShowExtendedTags
    {
        get => values.ShowExtendedTags;
        set { values.ShowExtendedTags = value; Save(); ShowExtendedTagsChanged?.Invoke(); }
    }

    public static IReadOnlyList<string> LastOpened
    {
        get => values.LastOpened;
        set { values.LastOpened = value.ToList(); Save(); }
    }

    public static IReadOnlyList<string>? LookupFields
    {
        get => values.LookupFields;
        set { values.LookupFields = value?.ToList(); Save(); }
    }

    public static IReadOnlyList<string> ColumnOrder => values.ColumnOrder;
    public static IReadOnlyList<string> HiddenColumns => values.HiddenColumns;

    public static void SetColumns(IEnumerable<string> order, IEnumerable<string> hidden)
    {
        values.ColumnOrder = order.ToList();
        values.HiddenColumns = hidden.ToList();
        Save();
        ColumnsChanged?.Invoke();
    }
}
