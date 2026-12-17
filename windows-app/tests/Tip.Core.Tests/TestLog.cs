using Tip.Core;

namespace Tip.Core.Tests;

/// <summary>Keeps what's logged, for tests to check.</summary>
internal sealed class TestLog : IScriptLog
{
    public List<string> Lines { get; } = [];

    public List<string> Errors { get; } = [];

    public void Record(string command, string stdout, string stderr) =>
        Lines.Add($"cmd={command} stdout={stdout} stderr={stderr}");

    public void Info(string message) => Lines.Add(message);

    public void Error(string message)
    {
        Lines.Add("ERROR " + message);
        Errors.Add(message);
    }
}
