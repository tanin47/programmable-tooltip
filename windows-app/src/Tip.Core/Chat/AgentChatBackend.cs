namespace Tip.Core.Chat;

/// <summary>What an AI chat item asks of the agent.</summary>
/// <param name="Prompt">The first message.</param>
/// <param name="Folder">The folder to run the agent in, or "" for Tip's own chat folder.</param>
/// <param name="Model">The model to use, or "" for the agent's default.</param>
/// <param name="Fast">Whether to ask for the agent's fast mode.</param>
/// <param name="PermissionMode">The permission mode the chat starts in, for Claude Code.</param>
public sealed record AgentChatOptions(
    string Prompt,
    string Folder,
    string Model,
    bool Fast,
    ChatPermissionMode PermissionMode);

/// <summary>
/// A chat with Claude Code or Codex, run directly. The message goes on stdin rather than the command line, which on
/// Windows holds only about 32,000 characters.
/// </summary>
public sealed class AgentChatBackend : IChatBackend
{
    /// <summary>How long to wait for you to log in in the browser.</summary>
    public static readonly TimeSpan LoginTimeout = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan AccountTimeout = TimeSpan.FromSeconds(20);

    private readonly ChatAgent _agent;
    private readonly AgentLocator _locator;
    private readonly AgentChatOptions _options;
    private readonly string _defaultFolder;
    private readonly IScriptLog _log;
    private readonly AgentInstall? _install;

    public AgentChatBackend(
        ChatAgent agent,
        AgentLocator locator,
        AgentChatOptions options,
        string defaultFolder,
        IScriptLog log)
    {
        _agent = agent;
        _locator = locator;
        _options = options;
        _defaultFolder = defaultFolder;
        _log = log;
        _install = locator.Find(agent);
        _log.Info(_install is null
            ? $"{agent.DisplayName()} isn't installed."
            : $"{agent.DisplayName()} found at {_install.Path}.");
    }

    public string? FirstMessage => _options.Prompt;

    public ChatAgent? Agent => _agent;

    /// <summary>Whether Tip found the agent.</summary>
    public bool IsInstalled => _install is not null;

    /// <summary>Only Claude Code can use tools that need your permission. Codex runs in its read-only sandbox.</summary>
    public bool SupportsPermissions => _agent == ChatAgent.Claude;

    public ChatPermissionMode PermissionMode => _options.PermissionMode;

    public string Model => _options.Model;

    public bool Fast => _options.Fast;

    public IAsyncEnumerable<ChatEvent> RunTurnAsync(
        string? message,
        string? session,
        ChatPermissions permissions,
        CancellationToken cancellationToken)
    {
        if (_install is null)
        {
            return ChatTurnRunner.Failed(_agent.NotInstalledMessage());
        }

        string? folder;
        try
        {
            folder = ResolveFolder();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ChatTurnRunner.Failed($"Tip couldn't create its chat folder, {_defaultFolder}: {e.Message}");
        }

        if (folder is null)
        {
            return ChatTurnRunner.Failed(
                $"The folder {_options.Folder} doesn't exist. Choose another one for this chat.");
        }

        var arguments = Arguments(_agent, _options, SupportsPermissions ? permissions : null, session);
        var parser = _agent == ChatAgent.Claude
            ? (IChatOutputParser)new ClaudeChatOutputParser()
            : new CodexChatOutputParser();

        return ChatTurnRunner.RunAsync(
            _install.Command(arguments, Environment, folder),
            stdin: message ?? _options.Prompt,
            parser,
            _log,
            cancellationToken: cancellationToken);
    }

    public IAsyncEnumerable<ChatEvent> RunLoginAsync(CancellationToken cancellationToken)
    {
        if (_install is null)
        {
            return ChatTurnRunner.Failed(_agent.NotInstalledMessage());
        }

        string[] arguments = _agent == ChatAgent.Claude ? ["auth", "login"] : ["login"];
        return ChatTurnRunner.RunAsync(
            _install.Command(arguments, Environment),
            stdin: null,
            new PlainTextOutputParser(),
            _log,
            reportsExitFailure: true,
            timeout: LoginTimeout,
            timeoutMessage: "Stopped waiting for the login after 5 minutes.",
            cancellationToken: cancellationToken);
    }

    public async Task<ChatAccountStatus?> LoadAccountAsync(CancellationToken cancellationToken)
    {
        if (_install is null)
        {
            return new ChatAccountStatus.NotInstalled(_agent);
        }

        string[] arguments = _agent == ChatAgent.Claude ? ["auth", "status", "--json"] : ["login", "status"];
        ScriptResult result;
        try
        {
            result = await ScriptRunner.RunAsync(
                _install.Command(arguments, Environment),
                AccountTimeout,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is TimeoutException or System.ComponentModel.Win32Exception)
        {
            _log.Error($"Couldn't check the {_agent.DisplayName()} account: {e.Message}");
            return new ChatAccountStatus.Unknown("Can't tell which account is logged in");
        }

        var status = _agent == ChatAgent.Claude
            ? ChatAccountParser.ParseClaude(result.Stdout)
            : ChatAccountParser.ParseCodex(result.Stdout + "\n" + result.Stderr, ReadCodexAuth());
        if (status is not null)
        {
            return status;
        }

        var detail = result.Stderr.Trim();
        return new ChatAccountStatus.Unknown(detail.Length > 0 ? detail : "Can't tell which account is logged in");
    }

    /// <summary>The arguments for one turn, after the agent's program.</summary>
    /// <param name="permissions">What Claude Code may do, or null for Codex.</param>
    public static IReadOnlyList<string> Arguments(
        ChatAgent agent,
        AgentChatOptions options,
        ChatPermissions? permissions,
        string? session)
    {
        var arguments = new List<string>();
        if (agent == ChatAgent.Claude)
        {
            // Claude Code reads files, searches and uses skills without asking. It needs your permission to run
            // commands, change files and open web pages.
            arguments.AddRange(["-p", "--output-format", "stream-json", "--verbose", "--include-partial-messages"]);
            arguments.AddRange(["--tools", "Read,Grep,Glob,Skill,Bash,Edit,Write,WebFetch,WebSearch"]);
            if (options.Model.Length > 0)
            {
                arguments.AddRange(["--model", options.Model]);
            }

            if (options.Fast)
            {
                arguments.AddRange(["--settings", """{"fastMode":true}"""]);
            }

            if (!string.IsNullOrEmpty(session))
            {
                arguments.AddRange(["--resume", session]);
            }

            // Nobody can answer a permission prompt here, so Claude Code refuses what needs one and lists it in its
            // result. Tip asks you, and runs the next turn with what you allowed. Plan mode saves its plan in
            // ~/.claude/plans. --allowedTools takes every argument after it, so it goes last; the message is on stdin.
            permissions ??= ChatPermissions.Default;
            arguments.AddRange(["--permission-mode", permissions.Mode.RawValue()]);
            arguments.AddRange(["--allowedTools", "Read,Grep,Glob,Skill", "Edit(~/.claude/plans/**)"]);
            arguments.AddRange(permissions.AllowedRules);
            return arguments;
        }

        // Codex reads the message from stdin when it's "-".
        arguments.Add("exec");
        if (!string.IsNullOrEmpty(session))
        {
            arguments.Add("resume");
        }

        arguments.AddRange(["--json", "--skip-git-repo-check"]);
        if (options.Model.Length > 0)
        {
            arguments.AddRange(["--model", options.Model]);
        }

        if (options.Fast)
        {
            arguments.AddRange(["-c", "service_tier=\"fast\""]);
        }

        if (!string.IsNullOrEmpty(session))
        {
            arguments.AddRange(["-c", "sandbox_mode=\"read-only\"", session, "-"]);
        }
        else
        {
            arguments.AddRange(["--sandbox", "read-only", "-"]);
        }

        return arguments;
    }

    /// <summary>
    /// The folder to run the agent in. Both agents look up a session by the folder it was started in, so a chat always
    /// runs in the same one. Null when the item's folder doesn't exist.
    /// </summary>
    private string? ResolveFolder()
    {
        if (_options.Folder.Length == 0)
        {
            Directory.CreateDirectory(_defaultFolder);
            return _defaultFolder;
        }

        var folder = ExpandHome(_options.Folder, _locator.Paths.UserProfile);
        return Directory.Exists(folder) ? folder : null;
    }

    /// <summary><c>~</c> and <c>~/...</c> are in your home folder, as on the Mac.</summary>
    internal static string ExpandHome(string folder, string home)
    {
        if (folder == "~")
        {
            return home;
        }

        return folder.StartsWith("~/", StringComparison.Ordinal) || folder.StartsWith("~\\", StringComparison.Ordinal)
            ? Path.Combine(home, folder[2..])
            : folder;
    }

    /// <summary>The PATH as it is now, so the agent finds what it needs even if it was installed after Tip started.</summary>
    private Dictionary<string, string> Environment => new() { ["PATH"] = _locator.Paths.PathVariable };

    private string? ReadCodexAuth()
    {
        var home = System.Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } codexHome
            ? codexHome
            : Path.Combine(_locator.Paths.UserProfile, ".codex");
        try
        {
            return File.ReadAllText(Path.Combine(home, "auth.json"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
