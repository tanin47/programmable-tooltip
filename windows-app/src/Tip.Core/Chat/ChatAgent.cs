namespace Tip.Core.Chat;

/// <summary>An AI agent that Tip can chat with: a command-line agent you install yourself.</summary>
public enum ChatAgent
{
    Claude,
    Codex,
}

public static class ChatAgents
{
    /// <summary>The agent for an <c>ai_chat</c> item's <c>agent</c>, e.g. "claude", or null if Tip doesn't know it.</summary>
    public static ChatAgent? FromName(string name) => name switch
    {
        "claude" => ChatAgent.Claude,
        "codex" => ChatAgent.Codex,
        _ => null,
    };

    public static string DisplayName(this ChatAgent agent) => agent switch
    {
        ChatAgent.Claude => "Claude Code",
        _ => "Codex",
    };

    /// <summary>The name of its program, e.g. <c>claude</c>.</summary>
    public static string CommandName(this ChatAgent agent) => agent switch
    {
        ChatAgent.Claude => "claude",
        _ => "codex",
    };

    /// <summary>The npm package that installs it, for finding its JavaScript file behind npm's .cmd launcher.</summary>
    public static string NpmPackage(this ChatAgent agent) => agent switch
    {
        ChatAgent.Claude => "@anthropic-ai/claude-code",
        _ => "@openai/codex",
    };

    public static string InstallUrl(this ChatAgent agent) => agent switch
    {
        ChatAgent.Claude => "https://claude.com/claude-code",
        _ => "https://developers.openai.com/codex",
    };

    /// <summary>What the chat says when Tip can't find the agent.</summary>
    public static string NotInstalledMessage(this ChatAgent agent) =>
        $"{agent.DisplayName()} isn't installed, or Tip can't find it. Install it from {agent.InstallUrl()}, "
            + "then open the chat again.";

    /// <summary>Whether an error from this agent means you need to log in.</summary>
    public static bool IsLoginError(this ChatAgent agent, string message)
    {
        var text = message.ToLowerInvariant();
        string[] hints =
        [
            "not logged in", "/login", "log in", "login", "invalid api key", "oauth token", "authentication_error",
            "unauthorized", "401",
        ];
        return hints.Any(text.Contains);
    }
}

/// <summary>Claude Code's permission modes, which decide what it may do without asking you.</summary>
public enum ChatPermissionMode
{
    Ask,
    AcceptEdits,
    Plan,
    Auto,
    BypassPermissions,
}

public static class ChatPermissionModes
{
    public static IReadOnlyList<ChatPermissionMode> All { get; } = Enum.GetValues<ChatPermissionMode>();

    /// <summary>What Claude Code's <c>--permission-mode</c> calls it, which is also the <c>permissionMode</c> of an item.</summary>
    public static string RawValue(this ChatPermissionMode mode) => mode switch
    {
        ChatPermissionMode.Ask => "default",
        ChatPermissionMode.AcceptEdits => "acceptEdits",
        ChatPermissionMode.Plan => "plan",
        ChatPermissionMode.Auto => "auto",
        _ => "bypassPermissions",
    };

    public static ChatPermissionMode? FromRawValue(string? value) =>
        All.Cast<ChatPermissionMode?>().FirstOrDefault(m => m!.Value.RawValue() == value);

    public static string DisplayName(this ChatPermissionMode mode) => mode switch
    {
        ChatPermissionMode.Ask => "Ask first",
        ChatPermissionMode.AcceptEdits => "Accept edits",
        ChatPermissionMode.Plan => "Plan",
        ChatPermissionMode.Auto => "Auto",
        _ => "Bypass permissions",
    };

    public static string Explanation(this ChatPermissionMode mode) => mode switch
    {
        ChatPermissionMode.Ask => "Asks before it runs a command, changes a file or opens a web page.",
        ChatPermissionMode.AcceptEdits =>
            "Changes files in the folder without asking. Asks before it runs other commands.",
        ChatPermissionMode.Plan => "Only reads and replies with a plan. Doesn't change files or run commands.",
        ChatPermissionMode.Auto => "Does what Claude Code judges safe without asking, and asks about the rest.",
        _ => "Runs commands and changes files without asking. Use it only in a folder you trust it with.",
    };
}

/// <summary>What the agent may do in a turn.</summary>
/// <param name="AllowedRules">Claude Code permission rules you allowed in this chat, e.g. <c>Bash(git status)</c>.</param>
public sealed record ChatPermissions(ChatPermissionMode Mode, IReadOnlyList<string> AllowedRules)
{
    public static ChatPermissions Default { get; } = new(ChatPermissionMode.Ask, []);
}
