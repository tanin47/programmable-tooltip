using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Tip.Core;
using Tip.Core.Chat;

namespace Tip.App;

/// <summary>One built-in tip in Settings. Every change is saved right away.</summary>
public sealed class BuiltInTipViewModel : INotifyPropertyChanged
{
    /// <summary>The match rules, in the order the drop-down shows them.</summary>
    public static IReadOnlyList<string> MatchKindNames { get; } =
        ["Every text", "Starts with", "Contains", "Matches the regular expression"];

    private static readonly MatchKind[] MatchKinds =
        [MatchKind.Every, MatchKind.StartsWith, MatchKind.Contains, MatchKind.Regex];

    /// <summary>The agents an AI chat tip can run, in the order the drop-down shows them.</summary>
    public static IReadOnlyList<string> AgentNames { get; } =
        [ChatAgent.Claude.DisplayName(), ChatAgent.Codex.DisplayName()];

    private static readonly ChatAgent[] Agents = [ChatAgent.Claude, ChatAgent.Codex];

    public static IReadOnlyList<string> PermissionModeNames { get; } =
        ChatPermissionModes.All.Select(m => m.DisplayName()).ToList();

    private readonly Action<BuiltInTip> _save;
    private readonly Func<AgentLocator>? _agents;
    private readonly IScriptLog? _log;
    private BuiltInTip _tip;
    private string _agentStatus = "";
    private bool _agentStatusIsProblem;
    private string? _installUrl;
    private int _agentStatusVersion;

    /// <param name="agents">Finds Claude Code and Codex, for an AI chat tip's account and models.</param>
    public BuiltInTipViewModel(
        BuiltInTip tip,
        Action<BuiltInTip> save,
        Func<AgentLocator>? agents = null,
        IScriptLog? log = null)
    {
        _tip = tip;
        _save = save;
        _agents = agents;
        _log = log;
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

    public bool IsAiChat => _tip.Kind == BuiltInTipKind.AiChat;

    /// <summary>A PowerShell command or a prompt can have more than one line.</summary>
    public bool IsMultiline => IsExecute || IsAiChat;

    public bool ShowsCommand => !_tip.IsPredefined;

    /// <summary>An execute or AI chat tip shows its name instead.</summary>
    public bool ShowsLabel => !IsMultiline;

    /// <summary>The agent of an AI chat tip. Claude Code unless it says otherwise, as on the Mac.</summary>
    public ChatAgent Agent => ChatAgents.FromName(_tip.Agent ?? "") ?? ChatAgent.Claude;

    public int AgentIndex
    {
        get => Array.IndexOf(Agents, Agent);
        set
        {
            if (value < 0 || Agents[value] == Agent)
            {
                return;
            }

            // The agents' models have different names, so go back to the new agent's default.
            Update(
                _tip with { Agent = Agents[value].CommandName(), Model = "" },
                nameof(AgentIndex),
                nameof(ShowsPermissionMode),
                nameof(ModelId));
            LoadAgentDetails();
        }
    }

    /// <summary>The models to pick from. Keeps the chosen one, even if the agent no longer lists it.</summary>
    public ObservableCollection<ChatModel> Models { get; } = [];

    public string ModelId
    {
        get => _tip.Model ?? "";
        set
        {
            // The drop-down sets null while its list is replaced.
            if (value is not null)
            {
                Update(_tip with { Model = value }, nameof(ModelId));
            }
        }
    }

    public bool Fast
    {
        get => _tip.Fast;
        set => Update(_tip with { Fast = value }, nameof(Fast));
    }

    /// <summary>Only Claude Code has permission modes. Codex runs in its read-only sandbox.</summary>
    public bool ShowsPermissionMode => Agent == ChatAgent.Claude;

    private ChatPermissionMode PermissionMode =>
        ChatPermissionModes.FromRawValue(_tip.PermissionMode) ?? ChatPermissionMode.Ask;

    public int PermissionModeIndex
    {
        get => ChatPermissionModes.All.ToList().IndexOf(PermissionMode);
        set
        {
            if (value >= 0)
            {
                Update(
                    _tip with { PermissionMode = ChatPermissionModes.All[value].RawValue() },
                    nameof(PermissionModeIndex),
                    nameof(PermissionModeHelp));
            }
        }
    }

    public string PermissionModeHelp =>
        $"{PermissionMode.Explanation()} When Claude Code needs your permission, the chat asks you. You can switch "
            + "the mode in the chat.";

    /// <summary>The folder the agent runs in, or "" for Tip's own chat folder.</summary>
    public string Folder
    {
        get => _tip.Folder ?? "";
        set => Update(
            _tip with { Folder = value },
            nameof(Folder),
            nameof(FolderText),
            nameof(HasFolder),
            nameof(FolderHelp));
    }

    public bool HasFolder => Folder.Length > 0;

    public string FolderText => HasFolder ? Folder : "Tip's own chat folder";

    public string FolderHelp => HasFolder
        ? "Claude Code and Codex run in this folder and can read the CLAUDE.md, AGENTS.md, skills and files in it. "
            + "Codex can't change your files."
        : "The agent runs in a folder of Tip's own. Choose a folder, such as a project, to let Claude Code and Codex "
            + "work with the CLAUDE.md, AGENTS.md, skills and files in it.";

    /// <summary>Whether the agent is installed and which account it's logged in with.</summary>
    public string AgentStatus
    {
        get => _agentStatus;
        private set => SetField(ref _agentStatus, value);
    }

    public bool AgentStatusIsProblem
    {
        get => _agentStatusIsProblem;
        private set => SetField(ref _agentStatusIsProblem, value);
    }

    /// <summary>Where to install the agent, when Tip can't find it. Null otherwise.</summary>
    public string? InstallUrl
    {
        get => _installUrl;
        private set
        {
            if (SetField(ref _installUrl, value))
            {
                OnPropertyChanged(nameof(ShowsInstallUrl));
            }
        }
    }

    public bool ShowsInstallUrl => InstallUrl is not null;

    /// <summary>
    /// Looks for the agent, and checks its account and models. It runs the agent, so it's done when the tip is shown,
    /// not for every tip in the list.
    /// </summary>
    public async void LoadAgentDetails()
    {
        if (!IsAiChat || _agents is null || _log is null)
        {
            return;
        }

        var version = ++_agentStatusVersion;
        var agent = Agent;
        var locator = _agents();

        var models = ChatAgentInfo.Models(agent, locator).ToList();
        if (ModelId.Length > 0 && models.All(m => m.Id != ModelId))
        {
            models.Add(new ChatModel(ModelId, ModelId));
        }

        Models.Clear();
        foreach (var model in models)
        {
            Models.Add(model);
        }

        // Put the selection back, since replacing the list clears it.
        OnPropertyChanged(nameof(ModelId));

        AgentStatus = $"Checking {agent.DisplayName()}…";
        AgentStatusIsProblem = false;
        InstallUrl = null;

        ChatAccountStatus status;
        try
        {
            status = await ChatAgentInfo.LoadAccountAsync(agent, locator, _log);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            status = new ChatAccountStatus.Unknown(e.Message);
        }

        // The agent was changed, or another tip was shown, while it checked.
        if (version != _agentStatusVersion)
        {
            return;
        }

        (AgentStatus, AgentStatusIsProblem, InstallUrl) = status switch
        {
            ChatAccountStatus.NotInstalled =>
                ($"{agent.DisplayName()} isn't installed, or Tip can't find it. Install it, then pick this tip.", true,
                    agent.InstallUrl()),
            ChatAccountStatus.LoggedIn loggedIn => ($"Logged in: {loggedIn.Account.Summary}", false, null),
            ChatAccountStatus.LoggedOut => ("Not logged in. The chat offers to log you in.", true, null),
            _ => (status.Summary, false, (string?)null),
        };
    }

    /// <summary>Stops a check that's running from showing its result, e.g. when another tip is shown.</summary>
    public void ForgetAgentDetails() => _agentStatusVersion++;

    public bool CanDelete => !_tip.IsPredefined;

    public string KindName => _tip.Kind switch
    {
        BuiltInTipKind.Url => "Open URL",
        BuiltInTipKind.Execute => "Run PowerShell",
        BuiltInTipKind.AiChat => "AI chat",
        _ => "Built in",
    };

    public string CommandTitle => _tip.Kind switch
    {
        BuiltInTipKind.Execute => "PowerShell command",
        BuiltInTipKind.AiChat => "Prompt",
        _ => "URL",
    };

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
        _ when IsAiChat =>
            "Opens a chat with Claude Code or Codex installed on your PC. The chat starts with the prompt below, and "
                + "you can keep chatting about the reply.",
        _ => "",
    };

    public string CommandHelp => _tip.Kind switch
    {
        BuiltInTipKind.Execute =>
            "Use {input} for the selected text. Tip passes it in $env:TIP_INPUT, so the text is only ever a value and "
                + "can't run as a command. It works bare and in double quotes, but not in single quotes.",
        BuiltInTipKind.AiChat =>
            "Use {input} for the selected text. The prompt, including the selected text, goes to the agent you "
                + "picked, which sends it to its online service.",
        _ => "For example, https://www.google.com/search?q={input}",
    };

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

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? property = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(property);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
