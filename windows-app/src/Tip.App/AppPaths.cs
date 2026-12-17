using System.Diagnostics;

namespace Tip.App;

public static class AppPaths
{
    /// <summary>
    /// Where the provider script lives. It's in the home folder, not in AppData, so it's easy to find and edit, and
    /// so a future MSIX (Microsoft Store) package, which redirects writes to AppData, sees the same folder.
    /// </summary>
    public static string ProviderFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".programmable-tooltip");

    public static string LogFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProgrammableTooltip", "logs");

    public static void OpenFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
    }
}
