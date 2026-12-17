using System.ComponentModel;
using System.Globalization;
using System.Text;

namespace Tip.Core;

/// <summary>Makes the tooltip's items from the built-in tips, and runs the PowerShell ones when they're picked.</summary>
public sealed class BuiltInTipper
{
    /// <summary>
    /// The first argument of an execute item made by a built-in tip, followed by the tip's ID and the selected text.
    /// <see cref="Tipper"/> sees it and runs the tip instead of the provider script.
    /// </summary>
    public const string ExecuteArgument = "--tip-built-in";

    /// <summary>The environment variable that holds the selected text for a PowerShell tip.</summary>
    public const string InputVariable = "TIP_INPUT";

    private const int MaxLabelLength = 200;

    private readonly BuiltInTipStore _store;
    private readonly ICommandLookup _lookup;
    private readonly IScriptLog _log;
    private readonly TimeZoneInfo _localZone;
    private readonly CultureInfo? _culture;

    /// <param name="localZone">For tests. The system's time zone by default.</param>
    /// <param name="culture">For tests. How the person's Windows formats dates by default.</param>
    public BuiltInTipper(
        BuiltInTipStore store,
        ICommandLookup lookup,
        IScriptLog log,
        TimeZoneInfo? localZone = null,
        CultureInfo? culture = null)
    {
        _store = store;
        _lookup = lookup;
        _log = log;
        _localZone = localZone ?? TimeZoneInfo.Local;
        _culture = culture;
    }

    private CultureInfo Culture => _culture ?? CultureInfo.CurrentCulture;

    public static bool IsExecuteRun(IReadOnlyList<string> args) => args.Count == 3 && args[0] == ExecuteArgument;

    /// <summary>The items of the enabled built-in tips that match the selected text, in their order.</summary>
    public IReadOnlyList<TipItem> MakeTips(string selectedText)
    {
        var input = selectedText.Trim();
        var tips = new List<TipItem>();
        foreach (var tip in _store.Tips.Where(t => t.Enabled && t.Match.Matches(input)))
        {
            tips.AddRange(MakeTips(tip, input));
        }

        return tips;
    }

    private IEnumerable<TipItem> MakeTips(BuiltInTip tip, string input)
    {
        switch (tip.Kind)
        {
            case BuiltInTipKind.Text when tip.Id == BuiltInTip.UnixTimestampId:
                return ConvertTimestamp(tip, input);

            case BuiltInTipKind.Text when tip.Id == BuiltInTip.TextLengthId:
                // Characters as people count them: an emoji or an accented letter is one.
                var length = new StringInfo(input).LengthInTextElements.ToString(Culture);
                return [new TipItem { Type = TipType.Text, RawLabel = FillLabel(tip.Label, input, length), Value = length }];

            case BuiltInTipKind.Url when !string.IsNullOrEmpty(tip.Command):
                // Encode everything that has a meaning in a URL, so "a&b=c" stays one query value.
                var url = tip.Command.Replace("{input}", Uri.EscapeDataString(input), StringComparison.Ordinal);
                return [new TipItem { Type = TipType.Url, RawLabel = FillLabel(tip.Label, input, url), Value = url }];

            case BuiltInTipKind.Execute when !string.IsNullOrEmpty(tip.Command):
                // Show the tip's name, not the command. The command only runs once the item is picked.
                return
                [
                    new TipItem
                    {
                        Type = TipType.Execute,
                        RawLabel = FillLabel(tip.Name, input, null),
                        Args = [ExecuteArgument, tip.Id, input],
                    },
                ];

            case BuiltInTipKind.AiChat when !string.IsNullOrEmpty(tip.Command):
                // As on the Mac: the prompt has the selected text in it as it is. It goes to the agent on stdin, never
                // on a command line, so it can't run as a command.
                return
                [
                    new TipItem
                    {
                        Type = TipType.AiChat,
                        RawLabel = FillLabel(tip.Name, input, null),
                        Value = tip.Command.Replace("{input}", input, StringComparison.Ordinal),
                        Agent = string.IsNullOrEmpty(tip.Agent) ? "claude" : tip.Agent,
                        Folder = string.IsNullOrEmpty(tip.Folder) ? null : tip.Folder,
                        Model = string.IsNullOrEmpty(tip.Model) ? null : tip.Model,
                        Fast = tip.Fast,
                        PermissionMode = tip.PermissionMode,
                    },
                ];

            default:
                return [];
        }
    }

    private IEnumerable<TipItem> ConvertTimestamp(BuiltInTip tip, string input)
    {
        if (!double.TryParse(input.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            || double.IsNaN(seconds)
            || double.IsInfinity(seconds))
        {
            return [];
        }

        // As on the Mac: a number this big is in milliseconds.
        if (seconds > 1_000_000_000_000)
        {
            seconds /= 1000;
        }

        DateTimeOffset utc;
        try
        {
            utc = DateTimeOffset.FromUnixTimeMilliseconds(checked((long)Math.Round(seconds * 1000)));
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or OverflowException)
        {
            return []; // Beyond the years 1 to 9999.
        }

        var local = TimeZoneInfo.ConvertTime(utc, _localZone);
        var offset = local.Offset;
        var sign = offset < TimeSpan.Zero ? "-" : "+";

        string[] times =
        [
            $"{Format(utc)} UTC",
            $"{Format(local)} (UTC{sign}{offset:hh\\:mm})",
        ];
        return times.Select(time => new TipItem { Type = TipType.Text, RawLabel = FillLabel(tip.Label, input, time), Value = time });
    }

    /// <summary>The long date and time, as set in Windows.</summary>
    private string Format(DateTimeOffset time) =>
        $"{time.ToString("D", Culture)} {time.ToString("T", Culture)}";

    private static string FillLabel(string template, string input, string? output)
    {
        var label = template.Replace("{input}", input, StringComparison.Ordinal);
        return output is null ? label : label.Replace("{output}", output, StringComparison.Ordinal);
    }

    /// <summary>
    /// Runs the PowerShell tip that an execute item came from, and shows what it prints.
    ///
    /// The selected text never becomes part of the command: <c>{input}</c> is replaced with <c>$env:TIP_INPUT</c>,
    /// so selected text such as <c>; Remove-Item ~</c> is only ever a value, never code.
    /// </summary>
    public async Task<IReadOnlyList<TipItem>> RunExecuteAsync(
        IReadOnlyList<string> args,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var (id, input) = (args[1], args[2]);
        var tip = _store.Tips.FirstOrDefault(t => t.Id == id && t.Kind == BuiltInTipKind.Execute);
        if (tip?.Command is null)
        {
            return [TipItem.SpecialNotice("This tip no longer exists. It was deleted or changed in Settings.")];
        }

        var powerShell = ProviderLocator.FindPowerShell(_lookup);
        if (powerShell is null)
        {
            return [TipItem.SpecialNotice("PowerShell isn't installed or isn't on the PATH.", NoticeAction.OpenLog)];
        }

        var command = MakeCommand(powerShell, tip.Command, input);
        _log.Info($"Run the built-in tip \"{tip.Name}\": {tip.Command}");

        ScriptResult result;
        try
        {
            result = await ScriptRunner.RunAsync(command, timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            _log.Error($"The built-in tip \"{tip.Name}\" timed out.");
            return
            [
                TipItem.SpecialNotice(
                    $"\"{tip.Name}\" didn't finish within {timeout.TotalSeconds:0.#}s.",
                    NoticeAction.OpenLog),
            ];
        }
        catch (Win32Exception e)
        {
            _log.Error($"Couldn't start PowerShell: {e.Message}");
            return [TipItem.SpecialNotice($"Couldn't start PowerShell: {e.Message}", NoticeAction.OpenLog)];
        }

        _log.Record($"{tip.Command}  ({InputVariable}={input})", result.Stdout, result.Stderr);

        var output = result.Stdout.Trim();
        if (output.Length == 0)
        {
            if (result.ExitCode != 0 || result.Stderr.Trim().Length > 0)
            {
                return
                [
                    TipItem.SpecialNotice(
                        $"\"{tip.Name}\" failed with exit status {result.ExitCode}. Open the log to see its error.",
                        NoticeAction.OpenLog),
                ];
            }

            return [new TipItem { Type = TipType.Text, RawLabel = "<empty>", Value = "" }];
        }

        var label = output.Length > MaxLabelLength ? output[..(MaxLabelLength - 3)] + "..." : output;
        return [new TipItem { Type = TipType.Text, RawLabel = label, Value = output }];
    }

    internal static ScriptCommand MakeCommand(string powerShell, string command, string input)
    {
        // Print UTF-8, so text such as an emoji reaches Tip intact, whichever PowerShell it is.
        var script = "[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false\n"
            + "$ProgressPreference = 'SilentlyContinue'\n"
            + command.Replace("{input}", $"$env:{InputVariable}", StringComparison.Ordinal);

        // -EncodedCommand takes the script as Base64 UTF-16, so nothing in it needs quoting.
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        return new ScriptCommand(
            powerShell,
            [.. ProviderLocator.PowerShellOptions, "-EncodedCommand", encoded],
            new Dictionary<string, string> { [InputVariable] = input });
    }
}
