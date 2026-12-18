using System.Diagnostics;
using System.Text;

namespace Tip.Core;

/// <summary>A program to run, with its arguments passed one by one, never through a shell.</summary>
public sealed record ScriptCommand(
    string FileName,
    IReadOnlyList<string> Arguments,
    IReadOnlyDictionary<string, string>? Environment = null,
    string? WorkingDirectory = null)
{
    /// <summary>The command for the log, with every argument quoted.</summary>
    public string Preview => string.Join(" ", new[] { FileName }.Concat(Arguments).Select(a => $"\"{a}\""));
}

public sealed record ScriptResult(int ExitCode, string Stdout, string Stderr);

public static class ScriptRunner
{
    /// <summary>How long to wait for the pipes to close after the script has exited.</summary>
    public static readonly TimeSpan DrainGracePeriod = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Runs the command and collects what it prints. stdout and stderr are read while it runs, so a script that prints
    /// more than a pipe holds doesn't block. Once it exits, the result is returned after at most
    /// <see cref="DrainGracePeriod"/>, so a background process it left behind, still holding the pipes, doesn't hold
    /// up the result. stdin is closed right away.
    /// </summary>
    /// <exception cref="TimeoutException">The script didn't exit in time. It and its children are killed.</exception>
    /// <exception cref="System.ComponentModel.Win32Exception">The program couldn't be started.</exception>
    public static async Task<ScriptResult> RunAsync(
        ScriptCommand command,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var startInfo = new ProcessStartInfo(command.FileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var argument in command.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        if (command.Environment is not null)
        {
            foreach (var (key, value) in command.Environment)
            {
                startInfo.Environment[key] = value;
            }
        }

        if (command.WorkingDirectory is not null)
        {
            startInfo.WorkingDirectory = command.WorkingDirectory;
        }

        using var process = new Process { StartInfo = startInfo };
        process.Start();
        process.StandardInput.Close();

        var stdout = new PipeReader(process.StandardOutput, "Script stdout");
        var stderr = new PipeReader(process.StandardError, "Script stderr");

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            KillQuietly(process);
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException($"The script didn't finish within {timeout.TotalSeconds:0.#}s.");
        }

        await Task.WhenAny(Task.WhenAll(stdout.Completion, stderr.Completion), Task.Delay(DrainGracePeriod))
            .ConfigureAwait(false);

        return new ScriptResult(process.ExitCode, stdout.Text, stderr.Text);
    }

    private static void KillQuietly(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // It has already exited.
        }
    }

    /// <summary>Reads everything written to a pipe, as it arrives.</summary>
    private sealed class PipeReader
    {
        private readonly StringBuilder _buffer = new();
        private readonly Lock _lock = new();

        public PipeReader(StreamReader reader, string name)
        {
            Completion = PipeThread.Start(name, () =>
            {
                var chunk = new char[4096];
                int read;
                while ((read = reader.Read(chunk)) > 0)
                {
                    lock (_lock)
                    {
                        _buffer.Append(chunk, 0, read);
                    }
                }
            });
        }

        public Task Completion { get; }

        /// <summary>What has been read so far.</summary>
        public string Text
        {
            get
            {
                lock (_lock)
                {
                    return _buffer.ToString();
                }
            }
        }
    }
}
