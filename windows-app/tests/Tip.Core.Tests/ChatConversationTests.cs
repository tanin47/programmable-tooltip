using System.Runtime.CompilerServices;
using Tip.Core.Chat;

namespace Tip.Core.Tests;

public class ChatConversationTests
{
    /// <summary>Plays back the events given for each turn, and records how each turn was run.</summary>
    private sealed class FakeBackend : IChatBackend
    {
        public Queue<ChatEvent[]> Turns { get; } = new();

        public Queue<ChatEvent[]> Logins { get; } = new();

        public List<(string? Message, string? Session, ChatPermissions Permissions)> Runs { get; } = [];

        public string? FirstMessage { get; init; }

        public ChatAgent? Agent { get; init; }

        public bool SupportsPermissions { get; init; }

        public bool Fast { get; init; }

        public ChatAccountStatus? AccountStatus { get; init; }

        public async IAsyncEnumerable<ChatEvent> RunTurnAsync(
            string? message,
            string? session,
            ChatPermissions permissions,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Runs.Add((message, session, permissions));
            foreach (var chatEvent in Turns.Count > 0 ? Turns.Dequeue() : [])
            {
                await Task.Yield();
                yield return chatEvent;
            }
        }

        public async IAsyncEnumerable<ChatEvent> RunLoginAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (var chatEvent in Logins.Count > 0 ? Logins.Dequeue() : [])
            {
                await Task.Yield();
                yield return chatEvent;
            }
        }

        public Exception? AccountError { get; init; }

        public Task<ChatAccountStatus?> LoadAccountAsync(CancellationToken cancellationToken) =>
            AccountError is null ? Task.FromResult(AccountStatus) : Task.FromException<ChatAccountStatus?>(AccountError);
    }

    private static ChatAccountStatus LoggedIn => new ChatAccountStatus.LoggedIn(new ChatAccount("me@x.com", null, null));

    private static async Task WaitUntilIdle(ChatConversation chat)
    {
        for (var i = 0; i < 200 && chat.IsRunning; i++)
        {
            await Task.Delay(10);
        }

        Assert.False(chat.IsRunning);
    }

    [Fact]
    public async Task ShowsTheFirstMessageAndStreamsTheReply()
    {
        var backend = new FakeBackend { FirstMessage = "Revise this" };
        backend.Turns.Enqueue(
        [
            new ChatEvent.Session("s1"),
            new ChatEvent.Activity("Reading notes.txt"),
            new ChatEvent.Text("Hel"),
            new ChatEvent.Text("lo"),
        ]);
        var chat = new ChatConversation("Revise", backend);

        await chat.StartAsync();

        Assert.Equal([ChatRole.User, ChatRole.Assistant], chat.Messages.Select(m => m.Role));
        Assert.Equal("Revise this", chat.Messages[0].Text);
        Assert.Equal("Hello", chat.Messages[1].Text);
        Assert.Null(chat.Activity);
        Assert.False(chat.IsRunning);
        Assert.Equal((null, null), (backend.Runs[0].Message, backend.Runs[0].Session));
    }

    [Fact]
    public async Task SendsRepliesWithTheSession()
    {
        var backend = new FakeBackend();
        backend.Turns.Enqueue([new ChatEvent.Session("s1"), new ChatEvent.Text("Hi")]);
        backend.Turns.Enqueue([new ChatEvent.Text("Sure")]);
        var chat = new ChatConversation("Chat", backend);
        await chat.StartAsync();

        Assert.False(chat.Send("   "));
        Assert.True(chat.Send("  More please \n"));
        await WaitUntilIdle(chat);

        Assert.Equal(("More please", "s1"), (backend.Runs[1].Message, backend.Runs[1].Session));
        Assert.Equal(["Hi", "More please", "Sure"], chat.Messages.Select(m => m.Text));
    }

    [Fact]
    public async Task ShowsToolCallsAndCarriesOnTheReplyAfterThem()
    {
        var backend = new FakeBackend();
        backend.Turns.Enqueue(
        [
            new ChatEvent.Text("Let me look. "),
            new ChatEvent.ToolCall(new ChatToolCall("t1", "Running dir", "dir")),
            new ChatEvent.ToolCall(new ChatToolCall("t1", "Running dir", "dir")),
            new ChatEvent.ToolResult("t1", "a.txt", false),
            new ChatEvent.Text("\n\nFound it."),
        ]);
        var chat = new ChatConversation("Chat", backend);

        await chat.StartAsync();

        Assert.Equal([ChatRole.Assistant, ChatRole.Tool, ChatRole.Assistant], chat.Messages.Select(m => m.Role));
        Assert.Equal("a.txt", chat.Messages[1].ToolCall?.Output);
        Assert.Equal("Found it.", chat.Messages[2].Text);
    }

    [Fact]
    public async Task AllowingAPermissionRunsTheNextTurnWithIt()
    {
        var backend = new FakeBackend { SupportsPermissions = true, Agent = ChatAgent.Claude };
        var request = new ChatPermissionRequest("Run this command", "git push", "Bash(git push)");
        backend.Turns.Enqueue([new ChatEvent.PermissionRequests([request])]);
        backend.Turns.Enqueue([new ChatEvent.Text("Pushed.")]);
        var chat = new ChatConversation("Chat", backend);
        await chat.StartAsync();

        var permission = Assert.Single(chat.Messages, m => m.Role == ChatRole.Permission);
        chat.PermissionMode = ChatPermissionMode.AcceptEdits;
        await chat.AllowAsync(permission);

        Assert.Equal(PermissionAnswer.Allowed, permission.PermissionAnswer);
        Assert.Equal(ChatConversation.AllowedMessage, backend.Runs[1].Message);
        Assert.Equal(["Bash(git push)"], backend.Runs[1].Permissions.AllowedRules);
        Assert.Equal(ChatPermissionMode.AcceptEdits, backend.Runs[1].Permissions.Mode);

        // Answered already.
        await chat.AllowAsync(permission);
        Assert.Equal(2, backend.Runs.Count);
    }

    [Fact]
    public async Task DenyingAPermissionRunsNothing()
    {
        var backend = new FakeBackend { SupportsPermissions = true };
        backend.Turns.Enqueue([new ChatEvent.PermissionRequests([new ChatPermissionRequest("Use Task", "", "Task")])]);
        var chat = new ChatConversation("Chat", backend);
        await chat.StartAsync();

        var permission = chat.Messages.Single();
        chat.Deny(permission);

        Assert.Equal(PermissionAnswer.Denied, permission.PermissionAnswer);
        Assert.Single(backend.Runs);
    }

    [Fact]
    public async Task OffersALoginAndRunsTheTurnAgainAfterIt()
    {
        var backend = new FakeBackend { Agent = ChatAgent.Claude, AccountStatus = LoggedIn };
        backend.Turns.Enqueue(
        [
            new ChatEvent.Session("s1"),
            new ChatEvent.Text("Not logged in · Please run /login"),
            new ChatEvent.Error("Not logged in · Please run /login"),
        ]);
        backend.Turns.Enqueue([new ChatEvent.Text("Hello")]);
        backend.Logins.Enqueue([new ChatEvent.Text("Opening the browser…\n")]);
        var chat = new ChatConversation("Chat", backend);
        await chat.StartAsync();

        // The reply that repeats the error is replaced by it.
        var error = Assert.Single(chat.Messages);
        Assert.Equal(ChatRole.Error, error.Role);
        Assert.True(error.NeedsLogin);

        await chat.LogInAsync();

        Assert.False(error.NeedsLogin);
        Assert.Equal(
            [ChatRole.Error, ChatRole.Status, ChatRole.Status, ChatRole.Status, ChatRole.Assistant],
            chat.Messages.Select(m => m.Role));
        Assert.Equal("Opening the browser…", chat.Messages[2].Text);
        Assert.Equal((null, null), (backend.Runs[1].Message, backend.Runs[1].Session));
        Assert.Equal("Hello", chat.Messages[^1].Text);
    }

    [Fact]
    public async Task ShowsTheAccountAndModel()
    {
        var backend = new FakeBackend { Agent = ChatAgent.Claude, AccountStatus = LoggedIn };
        backend.Turns.Enqueue([new ChatEvent.Model("claude-opus-5-5"), new ChatEvent.Text("Hi")]);
        var chat = new ChatConversation("Chat", backend);
        Assert.Equal("Default model", chat.ModelName);
        Assert.Equal("Claude Code: Checking the account…", chat.AccountSummary);

        await chat.StartAsync();

        Assert.Equal("claude-opus-5-5", chat.ModelName);
        Assert.Equal("Claude Code: me@x.com", chat.AccountSummary);
    }

    [Fact]
    public async Task SaysWhenFastModeWasntUsedOnlyIfItWasAskedFor()
    {
        var asked = new FakeBackend { Fast = true };
        asked.Turns.Enqueue([new ChatEvent.FastModeOff("extra_usage_disabled"), new ChatEvent.FastModeOff("x")]);
        var chat = new ChatConversation("Chat", asked);
        await chat.StartAsync();
        Assert.True(chat.IsFastModeOff);
        Assert.Contains("extra usage", Assert.Single(chat.Messages).Text);

        var notAsked = new FakeBackend();
        notAsked.Turns.Enqueue([new ChatEvent.FastModeOff("x"), new ChatEvent.Text("Hi")]);
        var other = new ChatConversation("Chat", notAsked);
        await other.StartAsync();
        Assert.False(other.IsFastModeOff);
        Assert.Single(other.Messages);
    }

    [Fact]
    public async Task ShowsARepeatedErrorOnce()
    {
        var backend = new FakeBackend();
        backend.Turns.Enqueue([new ChatEvent.Error("Boom"), new ChatEvent.Error("Boom")]);
        var chat = new ChatConversation("Chat", backend);

        await chat.StartAsync();

        Assert.Equal("Boom", Assert.Single(chat.Messages).Text);
        Assert.False(chat.Messages[0].NeedsLogin);
    }

    [Fact]
    public void TheLoadingLineFollowsTheTurn()
    {
        var chat = new ChatConversation("Chat", new FakeBackend());
        Assert.Null(chat.LoadingText);

        chat.Messages.Add(new ChatMessage(ChatRole.User, "hi"));
        typeof(ChatConversation).GetProperty(nameof(ChatConversation.IsRunning))!.SetValue(chat, true);
        Assert.Equal("Thinking…", chat.LoadingText);

        chat.Apply(new ChatEvent.Activity("Reading a.txt"));
        Assert.Equal("Reading a.txt", chat.LoadingText);

        chat.Apply(new ChatEvent.ToolCall(new ChatToolCall("t1", "Running dir", "dir")));
        Assert.Null(chat.LoadingText);

        chat.Apply(new ChatEvent.ToolResult("t1", "", false));
        Assert.Equal("Thinking…", chat.LoadingText);

        chat.Apply(new ChatEvent.Text("Done"));
        Assert.Null(chat.LoadingText);
    }

    [Fact]
    public async Task SaysWhyWhenTheAccountCheckFails()
    {
        var chat = new ChatConversation(
            "Chat",
            new FakeBackend { Agent = ChatAgent.Claude, AccountError = new InvalidOperationException("Boom") });

        await chat.LoadAccountAsync();

        Assert.Equal("Claude Code: Can't tell which account is logged in: Boom", chat.AccountSummary);
    }
}
