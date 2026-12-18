using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Tip.Core.Chat;

public enum ChatRole
{
    User,
    Assistant,
    Error,

    /// <summary>What Tip itself reports, e.g. the progress of a login.</summary>
    Status,

    /// <summary>What the agent was refused because it needs your permission, with buttons to allow or deny it.</summary>
    Permission,

    /// <summary>A tool call the agent made, e.g. running a command.</summary>
    Tool,
}

public enum PermissionAnswer
{
    Allowed,
    Denied,
}

/// <summary>Raises <see cref="PropertyChanged"/>, so the window can show changes.</summary>
public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Raise(name);
        return true;
    }

    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class ChatMessage(ChatRole role, string text) : Observable
{
    private string _text = text;
    private bool _needsLogin;
    private PermissionAnswer? _permissionAnswer;
    private ChatToolCall? _toolCall;

    public ChatRole Role { get; } = role;

    public string Text
    {
        get => _text;
        set => Set(ref _text, value);
    }

    /// <summary>For an error: it means you need to log in, so the chat offers a login button.</summary>
    public bool NeedsLogin
    {
        get => _needsLogin;
        set => Set(ref _needsLogin, value);
    }

    /// <summary>For a permission request: what the agent wants to do.</summary>
    public IReadOnlyList<ChatPermissionRequest> PermissionRequests { get; init; } = [];

    /// <summary>For a permission request: your answer, or null while it waits for one.</summary>
    public PermissionAnswer? PermissionAnswer
    {
        get => _permissionAnswer;
        set => Set(ref _permissionAnswer, value);
    }

    /// <summary>For a tool call: what the agent called and what it returned.</summary>
    public ChatToolCall? ToolCall
    {
        get => _toolCall;
        set => Set(ref _toolCall, value);
    }
}

/// <summary>
/// One chat: its messages, and the turns that add to them. Everything runs on the thread that calls it, so the window
/// can bind to it.
/// </summary>
public sealed class ChatConversation : Observable
{
    /// <summary>What Tip tells the agent after you allow what it asked for.</summary>
    public const string AllowedMessage = "I've allowed it. Go ahead.";

    private readonly IChatBackend _backend;
    private readonly List<string> _allowedRules = [];

    private string? _session;
    private CancellationTokenSource? _turn;

    /// <summary>The last turn's message and the session it started from, to run it again after a login.</summary>
    private (string? Message, string? Session) _lastTurn;

    private bool _isRunning;
    private bool _isLoggingIn;
    private string? _activity;
    private ChatAccountStatus? _account;
    private string? _reportedModel;
    private bool _isFastModeOff;
    private ChatPermissionMode _permissionMode;

    public ChatConversation(string title, IChatBackend backend)
    {
        Title = title;
        _backend = backend;
        _permissionMode = backend.PermissionMode;
        Messages.CollectionChanged += (_, _) => Raise(nameof(LoadingText));
    }

    public string Title { get; }

    public ObservableCollection<ChatMessage> Messages { get; } = [];

    /// <summary>A turn, or a login, is running.</summary>
    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (Set(ref _isRunning, value))
            {
                Raise(nameof(LoadingText));
            }
        }
    }

    /// <summary>The agent's login is running, waiting for you to finish it in the browser.</summary>
    public bool IsLoggingIn
    {
        get => _isLoggingIn;
        private set
        {
            if (Set(ref _isLoggingIn, value))
            {
                Raise(nameof(LoadingText));
            }
        }
    }

    /// <summary>What the agent is doing right now, e.g. "Reading notes.txt", while a turn runs.</summary>
    public string? Activity
    {
        get => _activity;
        private set
        {
            if (Set(ref _activity, value))
            {
                Raise(nameof(LoadingText));
            }
        }
    }

    /// <summary>The account the agent is logged in with. Null while Tip checks it, and for a chat with no agent.</summary>
    public ChatAccountStatus? Account
    {
        get => _account;
        private set
        {
            if (Set(ref _account, value))
            {
                Raise(nameof(AccountSummary));
            }
        }
    }

    /// <summary>E.g. "Claude Code: you@example.com · Pro".</summary>
    public string AccountSummary =>
        Agent is { } agent ? $"{agent.DisplayName()}: {Account?.Summary ?? "Checking the account…"}" : "";

    /// <summary>The model the agent reported, e.g. "claude-opus-5-5". Null until it reports one.</summary>
    public string? ReportedModel
    {
        get => _reportedModel;
        private set
        {
            if (Set(ref _reportedModel, value))
            {
                Raise(nameof(ModelName));
            }
        }
    }

    /// <summary>The model to show: the one the agent reported, else the one the chat asks for.</summary>
    public string ModelName => ReportedModel ?? (_backend.Model.Length == 0 ? "Default model" : _backend.Model);

    /// <summary>Whether the chat asks for fast mode.</summary>
    public bool AsksForFastMode => _backend.Fast;

    /// <summary>Fast mode was asked for, but the agent didn't use it.</summary>
    public bool IsFastModeOff
    {
        get => _isFastModeOff;
        private set => Set(ref _isFastModeOff, value);
    }

    /// <summary>What the agent may do without asking. It applies from the next turn.</summary>
    public ChatPermissionMode PermissionMode
    {
        get => _permissionMode;
        set => Set(ref _permissionMode, value);
    }

    /// <summary>Whether the chat offers permission modes and asks you to allow what the agent was refused.</summary>
    public bool SupportsPermissions => _backend.SupportsPermissions;

    /// <summary>The agent this chat runs, for the bar that shows its account and model. Null for a provider script's chat.</summary>
    public ChatAgent? Agent => _backend.Agent;

    /// <summary>What the loading line under the messages says while a turn runs, or null to hide it.</summary>
    public string? LoadingText
    {
        get
        {
            if (!IsRunning || IsLoggingIn)
            {
                return null;
            }

            var last = Messages.Count > 0 ? Messages[^1] : null;
            return last?.Role switch
            {
                // The reply is streaming. A provider script may still report what it's doing.
                ChatRole.Assistant => Activity,

                // A running tool call shows its own progress.
                ChatRole.Tool => last.ToolCall?.Output is null ? null : "Thinking…",
                _ => Activity ?? "Thinking…",
            };
        }
    }

    public bool CanSend(string input) => !IsRunning && input.Trim().Length > 0;

    /// <summary>Shows the first message, checks the account and runs the first turn.</summary>
    public Task StartAsync()
    {
        if (Messages.Count > 0 || IsRunning)
        {
            return Task.CompletedTask;
        }

        if (!string.IsNullOrEmpty(_backend.FirstMessage))
        {
            Messages.Add(new ChatMessage(ChatRole.User, _backend.FirstMessage));
        }

        _ = LoadAccountAsync();
        return RunAsync(null);
    }

    /// <summary>Checks which account the agent is logged in with.</summary>
    public async Task LoadAccountAsync()
    {
        if (Agent is null)
        {
            return;
        }

        Account = null;
        try
        {
            Account = await _backend.LoadAccountAsync(CancellationToken.None);
        }
        catch (Exception e)
        {
            // Nothing awaits this, so without this the bar would say it's checking forever.
            Account = new ChatAccountStatus.Unknown($"Can't tell which account is logged in: {e.Message}");
        }
    }

    /// <summary>Sends what you typed. Returns false, and does nothing, if it can't be sent now.</summary>
    public bool Send(string input)
    {
        if (!CanSend(input))
        {
            return false;
        }

        var message = input.Trim();
        Messages.Add(new ChatMessage(ChatRole.User, message));
        _ = RunAsync(message);
        return true;
    }

    /// <summary>Runs the agent's login, then runs the turn that failed again.</summary>
    public async Task LogInAsync()
    {
        if (IsRunning || Agent is not { } agent)
        {
            return;
        }

        foreach (var message in Messages)
        {
            message.NeedsLogin = false;
        }

        Messages.Add(new ChatMessage(
            ChatRole.Status,
            $"Logging in to {agent.DisplayName()}. Finish logging in in your browser."));

        var turn = _turn = new CancellationTokenSource();
        IsRunning = true;
        IsLoggingIn = true;
        var failed = false;
        var output = "";
        await foreach (var chatEvent in _backend.RunLoginAsync(turn.Token))
        {
            switch (chatEvent)
            {
                case ChatEvent.Text text:
                    output += text.Value;
                    ShowLoginOutput(output);
                    break;
                case ChatEvent.Error error:
                    failed = true;
                    Messages.Add(new ChatMessage(ChatRole.Error, error.Message) { NeedsLogin = true });
                    break;
            }
        }

        var cancelled = turn.IsCancellationRequested;
        IsLoggingIn = false;
        IsRunning = false;
        _turn = null;

        if (!failed && !cancelled)
        {
            Messages.Add(new ChatMessage(ChatRole.Status, $"Logged in to {agent.DisplayName()}. Trying again…"));
            _ = LoadAccountAsync();
            _session = _lastTurn.Session;
            await RunAsync(_lastTurn.Message);
        }
    }

    /// <summary>Shows what the login prints, e.g. the URL to open if the browser didn't open, under the login's status.</summary>
    private void ShowLoginOutput(string output)
    {
        var text = output.Trim();
        if (text.Length == 0)
        {
            return;
        }

        if (Messages.Count >= 2 && Messages[^1].Role == ChatRole.Status && Messages[^2].Role == ChatRole.Status)
        {
            Messages[^1].Text = text;
        }
        else
        {
            Messages.Add(new ChatMessage(ChatRole.Status, text));
        }
    }

    /// <summary>Stops the turn or login that's running.</summary>
    public void Stop() => _turn?.Cancel();

    /// <summary>Allows what the agent asked for in <paramref name="message"/>, and lets it carry on.</summary>
    public Task AllowAsync(ChatMessage message)
    {
        if (IsRunning || !Messages.Contains(message) || message.PermissionAnswer is not null)
        {
            return Task.CompletedTask;
        }

        message.PermissionAnswer = Chat.PermissionAnswer.Allowed;
        foreach (var request in message.PermissionRequests)
        {
            if (!_allowedRules.Contains(request.Rule))
            {
                _allowedRules.Add(request.Rule);
            }
        }

        return RunAsync(AllowedMessage);
    }

    /// <summary>Denies what the agent asked for in <paramref name="message"/>. You can reply to say what to do instead.</summary>
    public void Deny(ChatMessage message)
    {
        if (Messages.Contains(message) && message.PermissionAnswer is null)
        {
            message.PermissionAnswer = Chat.PermissionAnswer.Denied;
        }
    }

    private async Task RunAsync(string? message)
    {
        var turn = _turn = new CancellationTokenSource();
        IsRunning = true;
        _lastTurn = (message, _session);
        var permissions = new ChatPermissions(PermissionMode, [.. _allowedRules]);

        await foreach (var chatEvent in _backend.RunTurnAsync(message, _session, permissions, turn.Token))
        {
            Apply(chatEvent);
        }

        IsRunning = false;
        Activity = null;
        if (_turn == turn)
        {
            _turn = null;
        }
    }

    internal void Apply(ChatEvent chatEvent)
    {
        switch (chatEvent)
        {
            case ChatEvent.Activity activity:
                Activity = activity.Value;
                break;

            case ChatEvent.Model model:
                ReportedModel = model.Value;
                break;

            case ChatEvent.FastModeOff fastModeOff:
                if (!_backend.Fast || IsFastModeOff)
                {
                    return;
                }

                IsFastModeOff = true;
                Messages.Add(new ChatMessage(
                    ChatRole.Status,
                    fastModeOff.Reason == "extra_usage_disabled"
                        ? "Fast mode is off for this chat because extra usage isn't turned on for your account."
                        : $"Fast mode is off for this chat ({fastModeOff.Reason})."));
                break;

            case ChatEvent.ToolCall toolCall:
                // An agent may report the same call again.
                if (Messages.Any(m => m.ToolCall?.Id == toolCall.Call.Id))
                {
                    return;
                }

                Messages.Add(new ChatMessage(ChatRole.Tool, "") { ToolCall = toolCall.Call });
                break;

            case ChatEvent.ToolResult result:
                var called = Messages.LastOrDefault(m => m.ToolCall?.Id == result.Id);
                if (called?.ToolCall is { } call)
                {
                    called.ToolCall = call with { Output = result.Output, IsError = result.IsError };
                    Raise(nameof(LoadingText));
                }

                break;

            case ChatEvent.PermissionRequests requests:
                Messages.Add(new ChatMessage(ChatRole.Permission, "") { PermissionRequests = requests.Requests });
                break;

            case ChatEvent.Session session:
                if (session.Value.Length > 0)
                {
                    _session = session.Value;
                }

                break;

            case ChatEvent.Text text:
                Activity = null;
                if (Messages.Count > 0 && Messages[^1].Role == ChatRole.Assistant)
                {
                    Messages[^1].Text += text.Value;
                }
                else if (text.Value.Trim().Length > 0)
                {
                    // After a tool call, the reply carries on in a new message, without the space that separated it
                    // from the text before the call.
                    Messages.Add(new ChatMessage(ChatRole.Assistant, text.Value.TrimStart()));
                }

                break;

            case ChatEvent.Error error:
                // An agent can report the same failure twice, e.g. Codex's `error` and `turn.failed`.
                if (Messages.Count > 0 && Messages[^1].Role == ChatRole.Error && Messages[^1].Text == error.Message)
                {
                    return;
                }

                var needsLogin = Agent?.IsLoginError(error.Message) ?? false;
                var replacement = new ChatMessage(ChatRole.Error, error.Message) { NeedsLogin = needsLogin };

                // Claude Code sends some failures, such as "Not logged in", as the reply and then again as the error.
                if (Messages.Count > 0 && Messages[^1].Role == ChatRole.Assistant
                    && Messages[^1].Text.Trim() == error.Message.Trim())
                {
                    Messages[^1] = replacement;
                    return;
                }

                Messages.Add(replacement);
                break;
        }
    }
}
