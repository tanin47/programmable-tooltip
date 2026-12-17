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

    /// <summary>Tip's own files, which people don't need to edit.</summary>
    public static string DataFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ProgrammableTooltip");

    public static string LogFolder { get; } = Path.Combine(DataFolder, "logs");

    public static string SettingsFile { get; } = Path.Combine(DataFolder, "settings.json");

    public static string BuiltInTipsFile { get; } = Path.Combine(DataFolder, "built-in-tips.json");

    /// <summary>Where an AI chat runs its agent when the chat names no folder.</summary>
    public static string ChatFolder { get; } = Path.Combine(DataFolder, "chat");

    public static void OpenFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
    }
}
