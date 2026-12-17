using Tip.Core;

namespace Tip.Core.Tests;

public class ScriptRunnerTests
{
    /// <summary>A command for the system shell, only for tests with fixed commands.</summary>
    private static ScriptCommand Shell(string unix, string windows) =>
        OperatingSystem.IsWindows()
            ? new ScriptCommand("powershell", ["-NoProfile", "-NonInteractive", "-Command", windows])
            : new ScriptCommand("/bin/sh", ["-c", unix]);

    [Fact]
    public async Task CollectsStdoutStderrAndExitCode()
    {
        var result = await ScriptRunner.RunAsync(
            Shell("echo out; echo err 1>&2; exit 3", "Write-Output out; [Console]::Error.WriteLine('err'); exit 3"),
            TimeSpan.FromSeconds(30));

        Assert.Equal(3, result.ExitCode);
        Assert.Equal("out", result.Stdout.Trim());
        Assert.Equal("err", result.Stderr.Trim());
    }

    [Fact]
    public async Task PassesArgumentsUnchanged()
    {
        string[] tricky = ["hello world", "\"quoted\"", "a & b | c", "it’s 🎉", "", "-x", "back\\slash\\"];
        var python = new SystemCommandLookup().FindOnPath(OperatingSystem.IsWindows() ? "python" : "python3");
        Assert.NotNull(python);

        var result = await ScriptRunner.RunAsync(
            new ScriptCommand(
                python,
                ["-c", "import json, sys; print(json.dumps(sys.argv[1:]))", .. tricky],
                new Dictionary<string, string> { ["PYTHONUTF8"] = "1", ["PYTHONIOENCODING"] = "utf-8" }),
            TimeSpan.FromSeconds(30));

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(tricky, System.Text.Json.JsonSerializer.Deserialize<string[]>(result.Stdout));
    }

    [Fact]
    public async Task ReadsOutputLargerThanThePipeBuffer()
    {
        var result = await ScriptRunner.RunAsync(
            Shell(
                "i=0; while [ $i -lt 20000 ]; do echo 0123456789; i=$((i+1)); done",
                "1..20000 | ForEach-Object { '0123456789' }"),
            TimeSpan.FromSeconds(60));

        Assert.Equal(20000, result.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public async Task TimesOut()
    {
        await Assert.ThrowsAsync<TimeoutException>(() => ScriptRunner.RunAsync(
            Shell("sleep 30", "Start-Sleep -Seconds 30"),
            TimeSpan.FromMilliseconds(500)));
    }

    [Fact]
    public async Task DoesNotWaitForABackgroundProcessHoldingThePipes()
    {
        var started = DateTime.UtcNow;

        var result = await ScriptRunner.RunAsync(
            Shell(
                "sleep 20 & echo '[]'",
                "Start-Process -NoNewWindow powershell -ArgumentList '-Command','Start-Sleep 20'; Write-Output '[]'"),
            TimeSpan.FromSeconds(30));

        Assert.Equal("[]", result.Stdout.Trim());
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(15));
    }
}
