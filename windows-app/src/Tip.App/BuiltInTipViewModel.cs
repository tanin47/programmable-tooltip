using System.ComponentModel;
using System.Runtime.CompilerServices;
using Tip.Core;

namespace Tip.App;

/// <summary>One built-in tip in Settings. Every change is saved right away.</summary>
public sealed class BuiltInTipViewModel : INotifyPropertyChanged
{
    /// <summary>The match rules, in the order the drop-down shows them.</summary>
    public static IReadOnlyList<string> MatchKindNames { get; } =
        ["Every text", "Starts with", "Contains", "Matches the regular expression"];

    private static readonly MatchKind[] MatchKinds =
        [MatchKind.Every, MatchKind.StartsWith, MatchKind.Contains, MatchKind.Regex];

    private readonly Action<BuiltInTip> _save;
    private BuiltInTip _tip;

    public BuiltInTipViewModel(BuiltInTip tip, Action<BuiltInTip> save)
    {
        _tip = tip;
        _save = save;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public BuiltInTip Tip => _tip;

    public string Name
    {
        get => _tip.Name;
        set
        {
            // As on the Mac, a URL tip's label follows its name until it's changed on its own.
            var label = _tip.Label == _tip.Name ? value : _tip.Label;
            Update(_tip with { Name = value, Label = label }, nameof(Name), nameof(Label));
        }
    }

    public bool Enabled
    {
        get => _tip.Enabled;
        set => Update(_tip with { Enabled = value }, nameof(Enabled));
    }

    public int MatchKindIndex
    {
        get => Array.IndexOf(MatchKinds, _tip.Match.Kind);
        set
        {
            if (value >= 0)
            {
                Update(
                    _tip with { Match = _tip.Match with { Kind = MatchKinds[value] } },
                    nameof(MatchKindIndex),
                    nameof(ShowsMatchValue),
                    nameof(MatchProblem));
            }
        }
    }

    public string MatchValue
    {
        get => _tip.Match.Value ?? "";
        set => Update(_tip with { Match = _tip.Match with { Value = value } }, nameof(MatchValue), nameof(MatchProblem));
    }

    public bool ShowsMatchValue => _tip.Match.Kind != MatchKind.Every;

    public string? MatchProblem => _tip.Match.Problem;

    public string Command
    {
        get => _tip.Command ?? "";
        set => Update(_tip with { Command = value }, nameof(Command));
    }

    public string Label
    {
        get => _tip.Label;
        set => Update(_tip with { Label = value }, nameof(Label));
    }

    public bool IsExecute => _tip.Kind == BuiltInTipKind.Execute;

    public bool ShowsCommand => !_tip.IsPredefined;

    /// <summary>An execute tip shows its name instead.</summary>
    public bool ShowsLabel => _tip.Kind != BuiltInTipKind.Execute;

    public bool CanDelete => !_tip.IsPredefined;

    public string KindName => _tip.Kind switch
    {
        BuiltInTipKind.Url => "Open URL",
        BuiltInTipKind.Execute => "Run PowerShell",
        _ => "Built in",
    };

    public string CommandTitle => IsExecute ? "PowerShell command" : "URL";

    public string Explanation => _tip.Id switch
    {
        BuiltInTip.UnixTimestampId =>
            "Shows a Unix timestamp, in seconds or milliseconds, as a date and time in UTC and in your time zone. "
                + "Picking one copies it.",
        BuiltInTip.TextLengthId => "Shows how many characters the selected text has. Picking it copies the number.",
        _ when _tip.Kind == BuiltInTipKind.Url =>
            "Opens a URL. Put {input} where the selected text goes; Tip encodes it for the URL.",
        _ when IsExecute =>
            "Runs a PowerShell command when you pick it, and shows what it prints. Picking the result copies it.",
        _ => "",
    };

    public string CommandHelp => IsExecute
        ? "Use {input} for the selected text. Tip passes it in $env:TIP_INPUT, so the text is only ever a value and "
            + "can't run as a command. It works bare and in double quotes, but not in single quotes."
        : "For example, https://www.google.com/search?q={input}";

    public string LabelHelp => _tip.Kind == BuiltInTipKind.Url
        ? "What the tooltip shows. {input} is the selected text, and {output} the URL."
        : "What the tooltip shows. {input} is the selected text, and {output} the result.";

    private void Update(BuiltInTip tip, params string[] properties)
    {
        if (tip == _tip)
        {
            return;
        }

        _tip = tip;
        _save(tip);
        foreach (var property in properties)
        {
            OnPropertyChanged(property);
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
