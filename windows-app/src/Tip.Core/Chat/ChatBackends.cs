namespace Tip.Core.Chat;

/// <summary>Runs the turns of one chat.</summary>
public interface IChatBackend
{
    /// <summary>The message shown as the first one in the chat, before its reply.</summary>
    string? FirstMessage { get; }

    /// <summary>
    /// Runs one turn and streams what happens. <paramref name="message"/> is null for the first turn.
    /// <paramref name="session"/> is the last <c>session</c> event of the previous turns.
    /// <paramref name="permissions"/> only matter when <see cref="SupportsPermissions"/> is true.
    /// </summary>
    IAsyncEnumerable<ChatEvent> RunTurnAsync(
        string? message,
        string? session,
        ChatPermissions permissions,
        CancellationToken cancellationToken);

    /// <summary>
    /// Whether the agent can use tools that need your permission, so the chat offers permission modes and asks you to
    /// allow what the agent was refused.
    /// </summary>
    bool SupportsPermissions => false;

    /// <summary>The permission mode the chat starts in.</summary>
    ChatPermissionMode PermissionMode => ChatPermissionMode.Ask;

    /// <summary>The agent the chat runs, or null for a provider script's chat.</summary>
    ChatAgent? Agent => null;

    /// <summary>The model the chat asks for, or "" for the agent's default.</summary>
    string Model => "";

    /// <summary>Whether the chat asks for the agent's fast mode.</summary>
    bool Fast => false;

    /// <summary>Runs the agent's login, which opens the browser, and streams what it prints as text.</summary>
    IAsyncEnumerable<ChatEvent> RunLoginAsync(CancellationToken cancellationToken) =>
        ChatTurnRunner.Failed("This chat has nothing to log in to.");

    /// <summary>Which account the agent is logged in with, or null for a chat that has no agent.</summary>
    Task<ChatAccountStatus?> LoadAccountAsync(CancellationToken cancellationToken) =>
        Task.FromResult<ChatAccountStatus?>(null);
}

/// <summary>
/// A chat whose every turn is run by the provider script.
///
/// The first turn runs <c>provider &lt;args...&gt;</c>. Each later turn runs
/// <c>provider &lt;args...&gt; --chat-session &lt;session&gt; --chat-message &lt;message&gt;</c>.
/// </summary>
public sealed class ProviderScriptChatBackend(
    ProviderLocator locator,
    IReadOnlyList<string> args,
    string? firstMessage,
    IScriptLog log) : IChatBackend
{
    public string? FirstMessage => firstMessage;

    public IAsyncEnumerable<ChatEvent> RunTurnAsync(
        string? message,
        string? session,
        ChatPermissions permissions,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<string> arguments = message is null
            ? args
            : [.. args, "--chat-session", session ?? "", "--chat-message", message];

        return locator.Resolve(arguments) switch
        {
            ProviderResolution.Runnable runnable => ChatTurnRunner.RunAsync(
                runnable.Command,
                stdin: null,
                new ProviderChatOutputParser(),
                log,
                cancellationToken: cancellationToken),
            ProviderResolution.Unrunnable unrunnable => ChatTurnRunner.Failed(unrunnable.Reason),
            _ => ChatTurnRunner.Failed($"There's no provider script in {locator.Folder} to run this chat."),
        };
    }
}

/// <summary>An <c>ai_chat</c> item whose <c>agent</c> Tip doesn't know.</summary>
public sealed class UnknownAgentChatBackend(string agent) : IChatBackend
{
    public string? FirstMessage => null;

    public IAsyncEnumerable<ChatEvent> RunTurnAsync(
        string? message,
        string? session,
        ChatPermissions permissions,
        CancellationToken cancellationToken) =>
        ChatTurnRunner.Failed($"Tip doesn't know the agent \"{agent}\". Use \"claude\" or \"codex\".");
}

/// <summary>Makes the backend for an <c>ai_chat</c> item.</summary>
public sealed class ChatBackendFactory(
    ProviderLocator providerLocator,
    Func<AgentLocator> agentLocator,
    string defaultChatFolder,
    IScriptLog log)
{
    public IChatBackend Create(TipItem tip)
    {
        if (tip.Agent is { } agentName)
        {
            if (ChatAgents.FromName(agentName) is not { } agent)
            {
                return new UnknownAgentChatBackend(agentName);
            }

            return new AgentChatBackend(
                agent,
                agentLocator(),
                new AgentChatOptions(
                    Prompt: tip.Value ?? "",
                    Folder: tip.Folder ?? "",
                    Model: tip.Model ?? "",
                    Fast: tip.Fast ?? false,
                    PermissionMode: ChatPermissionModes.FromRawValue(tip.PermissionMode) ?? ChatPermissionMode.Ask),
                defaultChatFolder,
                log);
        }

        var firstMessage = string.IsNullOrEmpty(tip.Value) ? null : tip.Value;
        return new ProviderScriptChatBackend(providerLocator, tip.Args ?? [], firstMessage, log);
    }
}
