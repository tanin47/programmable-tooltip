using System.Diagnostics;
using System.Reflection;
using Tip.Core;

namespace Tip.App;

/// <summary>The provider script on disk: finding it, installing the example, and opening it to edit.</summary>
public static class ProviderScriptFiles
{
    public const string ExampleName = "provider.ps1";

    /// <summary>The provider script Tip would run, if there's one.</summary>
    public static string? Existing() =>
        ProviderLocator.ScriptNames
            .Select(name => Path.Combine(AppPaths.ProviderFolder, name))
            .FirstOrDefault(File.Exists);

    /// <summary>Copies the example script into the provider folder and returns its path.</summary>
    /// <exception cref="InvalidOperationException">There's a provider script already. It's never replaced.</exception>
    public static string InstallExample()
    {
        if (Existing() is { } existing)
        {
            throw new InvalidOperationException($"There's a provider script already: {existing}");
        }

        Directory.CreateDirectory(AppPaths.ProviderFolder);
        var destination = Path.Combine(AppPaths.ProviderFolder, ExampleName);
        using var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("Tip.App.ExampleProvider.ps1")!;
        using var file = new FileStream(destination, FileMode.CreateNew);
        source.CopyTo(file);
        return destination;
    }

    /// <summary>
    /// Opens the script in Notepad. Not with the file's default app: for a .py or .js file, that runs it.
    /// </summary>
    public static void OpenInEditor(string path)
    {
        var startInfo = new ProcessStartInfo("notepad.exe") { UseShellExecute = false };
        startInfo.ArgumentList.Add(path);
        Process.Start(startInfo)?.Dispose();
    }

    public static bool CanEdit(string path) =>
        !Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase);
}
