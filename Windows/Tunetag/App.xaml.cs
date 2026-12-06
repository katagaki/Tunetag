using Microsoft.UI.Xaml;

namespace Tunetag;

public partial class App : Application
{
    static readonly List<MainWindow> windows = new();

    public App()
    {
#if DEBUG
        var log = Path.Combine(Path.GetTempPath(), "Tunetag-crash.txt");
        File.Delete(log);
        AppDomain.CurrentDomain.FirstChanceException += (_, e) => File.AppendAllText(log, $"{e.Exception}\n\n");
        UnhandledException += (_, e) => File.AppendAllText(log, $"Unhandled: {e.Message}\n{e.Exception}\n\n");
#endif
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Loc.Load();
        Preferences.Load();
        var paths = Environment.GetCommandLineArgs().Skip(1).Where(argument => !argument.StartsWith("--")).ToList();
        if (paths.Count == 0 && Preferences.StartWithPreviousSelection) paths = Preferences.LastOpened.ToList();
        OpenWindow(paths);
    }

    /// Opens a window on files or a folder, or on the welcome screen without any.
    public static void OpenWindow(IReadOnlyList<string> paths)
    {
        var window = new MainWindow(paths, windows.LastOrDefault());
        windows.Add(window);
        window.Closed += (_, _) => windows.Remove(window);
        window.Activate();
    }
}
