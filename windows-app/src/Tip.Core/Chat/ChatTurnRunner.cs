using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;

namespace Tip.Core.Chat;

/// <summary>Runs one turn of a chat: a command whose output lines become chat events as it prints them.</summary>
public static class ChatTurnRunner
{
    /// <summary>The most of stderr to show as an error.</summary>
    private const int MaxErrorLength = 2000;

    public const string NoReplyMessage = "The chat ended without a reply. Open the log to debug.";

    /// <summary>
    /// Runs <paramref name="command"/>, writes <paramref name="stdin"/> to it, and turns each line it prints on stdout
    /// into events as it arrives. The turn ends when the command exits. Cancelling stops the command and everything it
    /// started, and ends the events without an error.
    ///
    /// If nothing was shown, the turn ends with an error that explains why: what the command printed on stderr, or
    /// that it ended without a reply. With <paramref name="reportsExitFailure"/>, a command that exits with an error
    /// status always ends with an error, even after it printed something.
    /// </summary>
    /// <param name="timeout">How long it may run, e.g. for a login that waits for the browser. Null for no limit.</param>
    /// <param name="timeoutMessage">The error to show when it runs out of time.</param>
    public static async IAsyncEnumerable<ChatEvent> RunAsync(
        ScriptCommand command,
        string? stdin,
        IChatOutputParser parser,
        IScriptLog log,
        bool reportsExitFailure = false,
        TimeSpan? timeout = null,
        string? timeoutMessage = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        log.Info($"Chat run: {command.Preview}");

        var channel = Channel.CreateUnbounded<ChatEvent>(new UnboundedChannelOptions { SingleReader = true });
        var startError = Start(command, out var process);
        if (startError is not null)
        {
            log.Error($"Couldn't start {command.FileName}: {startError}");
            yield return new ChatEvent.Error($"Couldn't start {command.FileName}: {startError}");
            yield break;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await DriveAsync(
                    process!,
                    stdin,
                    parser,
                    log,
                    reportsExitFailure,
                    timeout,
                    timeoutMessage,
                    channel.Writer,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                log.Error($"The chat run failed: {e}");
                channel.Writer.TryWrite(new ChatEvent.Error($"The chat failed: {e.Message}"));
            }
            finally
            {
                channel.Writer.TryComplete();
            }
        });

        await foreach (var chatEvent in channel.Reader.ReadAllAsync())
        {
            yield return chatEvent;
        }
    }

    /// <summary>A turn that fails right away.</summary>
#pragma warning disable CS1998 // An async iterator that yields without awaiting.
    public static async IAsyncEnumerable<ChatEvent> Failed(string message)
#pragma warning restore CS1998
    {
        yield return new ChatEvent.Error(message);
    }

    private static string? Start(ScriptCommand command, out Process? process)
    {
        var startInfo = new ProcessStartInfo(command.FileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var argument in command.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (var (key, value) in command.Environment ?? new Dictionary<string, string>())
        {
            startInfo.Environment[key] = value;
        }

        if (command.WorkingDirectory is not null)
        {
            startInfo.WorkingDirectory = command.WorkingDirectory;
        }

        process = new Process { StartInfo = startInfo };
        try
        {
            process.Start();
            return null;
        }
        catch (Win32Exception e)
        {
            process.Dispose();
            process = null;
            return e.Message;
        }
    }

    private static async Task DriveAsync(
        Process process,
        string? stdin,
        IChatOutputParser parser,
        IScriptLog log,
        bool reportsExitFailure,
        TimeSpan? timeout,
        string? timeoutMessage,
        ChannelWriter<ChatEvent> writer,
        CancellationToken cancellationToken)
    {
        using var _ = process;
        var sawOutput = 0;

        var stdout = Task.Run(async () =>
        {
            string? line;
            while ((line = await process.StandardOutput.ReadLineAsync().ConfigureAwait(false)) is not null)
            {
                foreach (var chatEvent in parser.Parse(line))
                {
                    if (chatEvent.ShowsSomething)
                    {
                        Interlocked.Exchange(ref sawOutput, 1);
                    }

                    writer.TryWrite(chatEvent);
                }
            }
        });
        var stderrText = new StringBuilder();
        var stderr = Task.Run(async () =>
        {
            var chunk = new char[4096];
            int read;
            while ((read = await process.StandardError.ReadAsync(chunk).ConfigureAwait(false)) > 0)
            {
                lock (stderrText)
                {
                    stderrText.Append(chunk, 0, read);
                }
            }
        });

        try
        {
            if (!string.IsNullOrEmpty(stdin))
            {
                await process.StandardInput.WriteAsync(stdin).ConfigureAwait(false);
            }

            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // It exited before reading what it was given. Its output says why.
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (timeout is { } duration)
        {
            limit.CancelAfter(duration);
        }

        var cancelled = false;
        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            cancelled = cancellationToken.IsCancellationRequested;
            timedOut = !cancelled;
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // It has already exited.
            }
        }

        // A background process that it left behind can keep the pipes open, so don't wait for them for long.
        await Task.WhenAny(Task.WhenAll(stdout, stderr), Task.Delay(ScriptRunner.DrainGracePeriod))
            .ConfigureAwait(false);

        string errorText;
        lock (stderrText)
        {
            errorText = stderrText.ToString().Trim();
        }

        var exitCode = process.HasExited ? process.ExitCode : -1;
        var detail = errorText.Length > MaxErrorLength ? errorText[^MaxErrorLength..] : errorText;
        log.Info($"Chat run ended with status {exitCode}." + (detail.Length > 0 ? $" stderr: {detail}" : ""));

        var hadOutput = Volatile.Read(ref sawOutput) == 1;
        if (timedOut)
        {
            writer.TryWrite(new ChatEvent.Error(timeoutMessage ?? "It took too long, so Tip stopped it."));
        }
        else if (!cancelled && reportsExitFailure && hadOutput && exitCode != 0)
        {
            writer.TryWrite(new ChatEvent.Error(detail.Length > 0 ? detail : $"It failed with exit status {exitCode}."));
        }
        else if (!cancelled && !hadOutput)
        {
            // Nothing was shown, so explain why.
            writer.TryWrite(new ChatEvent.Error(
                detail.Length > 0 ? detail
                : exitCode != 0 ? $"It failed with exit status {exitCode}. Open the log to debug."
                : NoReplyMessage));
        }
    }
}
