using System.Runtime.InteropServices;
using Tunetag.Engine;

namespace Tunetag;

/// What a window shows: one folder, or files and folders chosen together.
public sealed class Session
{
    public string? Folder { get; private init; }
    public IReadOnlyList<string> Items { get; private init; } = [];

    /// One folder opens as a folder; anything else opens as files.
    public static Session? From(IEnumerable<string> paths)
    {
        var existing = paths.Where(path => Directory.Exists(path) || File.Exists(path)).ToList();
        if (existing.Count == 1 && Directory.Exists(existing[0])) return new Session { Folder = existing[0] };
        var items = existing.Where(path => Directory.Exists(path) || AudioFiles.IsSupported(path)).ToList();
        return items.Count == 0 ? null : new Session { Items = items };
    }

    public IReadOnlyList<string> Opened => Folder != null ? (string[])[Folder] : Items;

    public string Title
    {
        get
        {
            if (Folder != null) return AudioFiles.DisplayName(Folder);
            if (Items.Any(Directory.Exists)) return Loc.T("Sidebar.Files");
            return Items.Count == 1 ? Path.GetFileName(Items[0]) : Loc.T("Window.FileCount", Items.Count);
        }
    }
}

public static class AudioFiles
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int StrCmpLogicalW(string first, string second);

    static HashSet<string> extensions = new(StringComparer.OrdinalIgnoreCase);
    static Task? loading;

    public static IReadOnlyCollection<string> Extensions => extensions;
    public static bool CanRecognize { get; private set; }
    public static IReadOnlyList<string> LookupFields { get; private set; } = [];
    public static IReadOnlyList<string> DefaultLookupFields { get; private set; } = [];

    /// Asks the engine which files it reads, once.
    public static Task Load() => loading ??= LoadInfo();

    static async Task LoadInfo()
    {
        var info = await EngineClient.Shared.Call("info");
        if (!info.Ok) return;
        extensions = info.Result.GetProperty("extensions").EnumerateArray().Select(e => e.GetString()!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        CanRecognize = info.Result.GetProperty("canRecognize").GetBoolean();
        LookupFields = info.Result.GetProperty("lookupFields").EnumerateArray().Select(e => e.GetString()!).ToList();
        DefaultLookupFields = info.Result.GetProperty("defaultLookupFields").EnumerateArray().Select(e => e.GetString()!).ToList();
    }

    public static bool IsSupported(string path) =>
        !Directory.Exists(path) && extensions.Contains(Path.GetExtension(path).TrimStart('.'));

    public static string DisplayName(string folder)
    {
        var name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return name.Length > 0 ? name : folder;
    }

    public static int Compare(string first, string second) => StrCmpLogicalW(first, second);

    public static List<string> Subfolders(string folder)
    {
        try
        {
            var folders = new DirectoryInfo(folder).EnumerateDirectories().Where(IsVisible).Select(d => d.FullName).ToList();
            folders.Sort((a, b) => Compare(Path.GetFileName(a), Path.GetFileName(b)));
            return folders;
        }
        catch
        {
            return new();
        }
    }

    /// The audio files in a folder, a folder's own files before the files in its subfolders.
    public static List<string> InFolder(string folder, bool includingSubfolders, CancellationToken cancellation)
    {
        var files = new List<string>();
        Collect(new DirectoryInfo(folder), includingSubfolders, files, cancellation);
        var keyed = files.Select(path => (path, parts: path.Split(Path.DirectorySeparatorChar))).ToList();
        keyed.Sort((a, b) => PathOrder(a.parts, b.parts));
        return keyed.Select(item => item.path).ToList();
    }

    /// The audio files of a session's items, listing the folders among them.
    public static List<string> InItems(IEnumerable<string> items, bool includingSubfolders, CancellationToken cancellation) =>
        items.SelectMany(item => Directory.Exists(item) ? InFolder(item, includingSubfolders, cancellation) : [item]).ToList();

    static void Collect(DirectoryInfo folder, bool includingSubfolders, List<string> files, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        try
        {
            foreach (var entry in folder.EnumerateFileSystemInfos())
            {
                if (!IsVisible(entry)) continue;
                if (entry is DirectoryInfo subfolder)
                {
                    if (includingSubfolders) Collect(subfolder, true, files, cancellation);
                }
                else if (extensions.Contains(entry.Extension.TrimStart('.')))
                {
                    files.Add(entry.FullName);
                }
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // A folder that can't be read has no files to show.
        }
    }

    static bool IsVisible(FileSystemInfo entry) =>
        (entry.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0 && !entry.Name.StartsWith('.');

    /// Orders paths, given as their components, by folder one component at a time and then by file name.
    public static int PathOrder(string[] first, string[] second)
    {
        var folders = Math.Min(first.Length, second.Length) - 1;
        for (var index = 0; index < folders; index++)
        {
            var order = Compare(first[index], second[index]);
            if (order != 0) return order;
        }
        if (first.Length != second.Length) return first.Length < second.Length ? -1 : 1;
        return Compare(first[^1], second[^1]);
    }
}
