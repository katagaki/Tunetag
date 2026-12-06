using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Tunetag;

public static class Dialogs
{
    public static async Task Alert(XamlRoot root, string title, string? message = null)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = message == null ? null : new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            CloseButtonText = Loc.T("Shared.OK"),
            DefaultButton = ContentDialogButton.Close,
        };
        await Show(dialog);
    }

    public static async Task<bool> Confirm(XamlRoot root, string title, string action)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Content = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = action,
            CloseButtonText = Loc.T("Shared.Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await Show(dialog) == ContentDialogResult.Primary;
    }

    /// Only one dialog can be open in a window at a time, so a second one is dropped.
    public static async Task<ContentDialogResult> Show(ContentDialog dialog)
    {
        try
        {
            return await dialog.ShowAsync();
        }
        catch
        {
            return ContentDialogResult.None;
        }
    }
}
