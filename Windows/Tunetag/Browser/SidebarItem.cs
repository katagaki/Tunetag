namespace Tunetag.Browser;

/// A folder in the sidebar, or the files a window opened on their own.
public sealed class SidebarItem
{
    public string? Folder { get; init; }
    public IReadOnlyList<string> Items { get; init; } = [];
    public bool IsRoot { get; init; }

    public string Title => Folder != null ? AudioFiles.DisplayName(Folder) : Loc.T("Sidebar.Files");
    public string Glyph => Folder != null ? "" : "";
}
