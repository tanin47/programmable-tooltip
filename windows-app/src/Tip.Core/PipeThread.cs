namespace Tip.Core;

/// <summary>
/// Reads a program's output on a thread of its own rather than the thread pool. After the program exits, Tip waits only
/// briefly for its output (<see cref="ScriptRunner.DrainGracePeriod"/>), so a background process it left behind can't
/// hold Tip up. On a busy machine, a reader waiting for a pool thread could miss that window and lose the output.
/// </summary>
internal static class PipeThread
{
    /// <summary>Runs <paramref name="read"/>, which reads until the pipe closes, and completes when it returns.</summary>
    public static Task Start(string name, Action read)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                read();
                completion.SetResult();
            }
            catch (Exception e)
            {
                // E.g. the pipe was closed while it read. What was read so far is kept.
                completion.SetException(e);
            }
        })
        {
            IsBackground = true,
            Name = name,
        };
        thread.Start();
        return completion.Task;
    }
}
