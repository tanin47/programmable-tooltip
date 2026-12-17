using System.ComponentModel;

namespace Tip.Core;

/// <summary>Keeps the last provider run, so the person can see what went wrong.</summary>
public interface IScriptLog
{
    void Record(string command, string stdout, string stderr);

    void Info(string message);

    void Error(string message);
}

/// <summary>Produces the items for the tooltip by running the provider script.</summary>
public sealed class Tipper
{
    /// <summary>How long the provider script may take, as on the Mac.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    private readonly ProviderLocator _locator;
    private readonly IScriptLog _log;
    private readonly TimeSpan _timeout;

    public Tipper(ProviderLocator locator, IScriptLog log, TimeSpan? timeout = null)
    {
        _locator = locator;
        _log = log;
        _timeout = timeout ?? DefaultTimeout;
    }

    /// <summary>
    /// The items for the tooltip. If anything goes wrong, a single special notice that explains it.
    /// </summary>
    /// <param name="args">The provider script's arguments.</param>
    /// <param name="continuous">
    /// True when this run comes from picking an <c>execute</c> item. Then an empty result means "close the tooltip"
    /// rather than "No tips".
    /// </param>
    public async Task<IReadOnlyList<TipItem>> MakeTipsAsync(
        IReadOnlyList<string> args,
        bool continuous,
        CancellationToken cancellationToken = default)
    {
        var tips = await RunProviderAsync(args, cancellationToken).ConfigureAwait(false);

        var notice = tips.FirstOrDefault(t => t.Type == TipType.SpecialNotice);
        if (notice is not null)
        {
            return [notice];
        }

        // TODO: AI chat isn't on Windows yet. Hide those items rather than show ones that do nothing.
        tips = tips.Where(t => t.Type != TipType.AiChat).ToList();

        if (tips.Count == 0 && !continuous)
        {
            return
            [
                TipItem.SpecialNotice(
                    $"No tips. Put a provider script in {_locator.Folder} to make your own.",
                    NoticeAction.OpenProviderFolder),
            ];
        }

        return tips;
    }

    private async Task<IReadOnlyList<TipItem>> RunProviderAsync(
        IReadOnlyList<string> args,
        CancellationToken cancellationToken)
    {
        switch (_locator.Resolve(args))
        {
            case ProviderResolution.NotFound:
                _log.Info($"No provider script in {_locator.Folder}.");
                return [];

            case ProviderResolution.Unrunnable unrunnable:
                _log.Error(unrunnable.Reason);
                return [TipItem.SpecialNotice(unrunnable.Reason, NoticeAction.OpenProviderFolder)];

            case ProviderResolution.Runnable runnable:
                return await RunAsync(runnable.Command, cancellationToken).ConfigureAwait(false);

            default:
                throw new InvalidOperationException("Unknown provider resolution.");
        }
    }

    private async Task<IReadOnlyList<TipItem>> RunAsync(ScriptCommand command, CancellationToken cancellationToken)
    {
        _log.Info($"Run: {command.Preview}");

        ScriptResult result;
        try
        {
            result = await ScriptRunner.RunAsync(command, _timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _log.Record(command.Preview, "", "");
            _log.Error("The provider script timed out.");
            return
            [
                TipItem.SpecialNotice(
                    $"The provider script didn't finish within {_timeout.TotalSeconds:0.#}s. Please try again, or "
                        + "open the log to debug.",
                    NoticeAction.OpenLog),
            ];
        }
        catch (Win32Exception e)
        {
            _log.Error($"Couldn't start {command.FileName}: {e.Message}");
            return
            [
                TipItem.SpecialNotice(
                    $"Couldn't start the provider script: {e.Message}. Open the log to debug.",
                    NoticeAction.OpenLog),
            ];
        }

        _log.Record(command.Preview, result.Stdout, result.Stderr);

        if (result.ExitCode != 0)
        {
            _log.Error($"The provider script exited with status {result.ExitCode}.");
            return
            [
                TipItem.SpecialNotice(
                    $"The provider script failed with exit status {result.ExitCode}. Open the log to debug.",
                    NoticeAction.OpenLog),
            ];
        }

        if (string.IsNullOrWhiteSpace(result.Stdout))
        {
            _log.Error("The provider script printed nothing.");
            return
            [
                TipItem.SpecialNotice(
                    "The provider script printed nothing. It must print a JSON array, [] if it has no tips. "
                        + "Open the log to debug.",
                    NoticeAction.OpenLog),
            ];
        }

        try
        {
            var tips = TipParser.Parse(result.Stdout);
            _log.Info($"Parsed {tips.Count} items.");
            return tips;
        }
        catch (MalformedOutputException e)
        {
            _log.Error($"Malformed JSON: {e.Message}");
            return
            [
                TipItem.SpecialNotice(
                    "Malformed JSON returned from the provider script. Open the log to debug.",
                    NoticeAction.OpenLog),
            ];
        }
    }
}
