namespace Tip.Core;

/// <summary>
/// Writes the last provider run to <c>cmd.txt</c>, <c>stdout.txt</c> and <c>stderr.txt</c>, as the Mac app does, and
/// everything else to <c>tip.log</c>, all in one folder.
/// </summary>
public sealed class FileScriptLog : IScriptLog
{
    /// <summary>tip.log starts over once it's bigger than this.</summary>
    private const long MaxLogBytes = 1_000_000;

    private readonly string _folder;
    private readonly Lock _lock = new();

    public FileScriptLog(string folder)
    {
        _folder = folder;
        Directory.CreateDirectory(folder);
    }

    public string Folder => _folder;

    public string LogFile => Path.Combine(_folder, "tip.log");

    public void Record(string command, string stdout, string stderr)
    {
        lock (_lock)
        {
            File.WriteAllText(Path.Combine(_folder, "cmd.txt"), command);
            File.WriteAllText(Path.Combine(_folder, "stdout.txt"), stdout);
            File.WriteAllText(Path.Combine(_folder, "stderr.txt"), stderr);
        }

        Info($"stdout: {Preview(stdout)}");
        Info($"stderr: {Preview(stderr)}");
    }

    public void Info(string message) => Append("INFO", message);

    public void Error(string message) => Append("ERROR", message);

    private void Append(string level, string message)
    {
        lock (_lock)
        {
            try
            {
                var file = new FileInfo(LogFile);
                if (file.Exists && file.Length > MaxLogBytes)
                {
                    file.Delete();
                }

                File.AppendAllText(LogFile, $"{DateTimeOffset.Now:O} {level} {message}{System.Environment.NewLine}");
            }
            catch (IOException)
            {
                // Logging must never take the app down.
            }
        }
    }

    private static string Preview(string text) => text.Length <= 500 ? text : text[..500] + "…";
}
