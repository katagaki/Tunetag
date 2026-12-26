using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Tunetag;

/// Theme brushes for views built in code, which follow the theme when it changes while the app is open.
public static class Themed
{
    static readonly Dictionary<string, SolidColorBrush> brushes = new();
    static ElementTheme theme = Application.Current.RequestedTheme == ApplicationTheme.Dark ? ElementTheme.Dark : ElementTheme.Light;

    public static Brush Brush(string key)
    {
        if (brushes.TryGetValue(key, out var brush)) return brush;
        if (Find(Application.Current.Resources, key) is not SolidColorBrush source) return (Brush)Application.Current.Resources[key];
        brush = new SolidColorBrush(source.Color) { Opacity = source.Opacity };
        brushes[key] = brush;
        return brush;
    }

    public static void Refresh(ElementTheme newTheme)
    {
        if (newTheme == theme || newTheme == ElementTheme.Default) return;
        theme = newTheme;
        foreach (var (key, brush) in brushes)
        {
            if (Find(Application.Current.Resources, key) is not SolidColorBrush source) continue;
            brush.Color = source.Color;
            brush.Opacity = source.Opacity;
        }
    }

    static object? Find(ResourceDictionary dictionary, string key)
    {
        foreach (var name in theme == ElementTheme.Dark ? new[] { "Dark", "Default" } : new[] { "Light" })
        {
            if (dictionary.ThemeDictionaries.TryGetValue(name, out var themed) && themed is ResourceDictionary values
                && values.TryGetValue(key, out var value)) return value;
        }
        for (var index = dictionary.MergedDictionaries.Count - 1; index >= 0; index--)
        {
            if (Find(dictionary.MergedDictionaries[index], key) is { } value) return value;
        }
        return null;
    }
}
