using System.Diagnostics;
using Tip.Core.Chat;

namespace Tip.Core.Tests;

public class ChatTurnRunnerTests
{
    private static string Python =>
        new SystemCommandLookup().FindOnPath(OperatingSystem.IsWindows() ? "python" : "python3")
            ?? throw new InvalidOperationException("These tests need Python.");

    private static ScriptCommand PythonCommand(string code) =>
        new(Python, ["-c", code], new Dictionary<string, string> { ["PYTHONUTF8"] = "1", ["PYTHONIOENCODING"] = "utf-8" });

    private static async Task<List<ChatEvent>> Collect(
        ScriptCommand command,
        string? stdin = null,
        bool reportsExitFailure = false,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var events = new List<ChatEvent>();
        await foreach (var chatEvent in ChatTurnRunner.RunAsync(
            command,
            stdin,
            new ProviderChatOutputParser(),
            new TestLog(),
            reportsExitFailure,
            timeout,
            "Too slow.",
            cancellationToken))
        {
            events.Add(chatEvent);
        }

        return events;
    }

    [Fact]
    public async Task StreamsEachLineAsItIsPrinted()
    {
        var events = await Collect(PythonCommand(
            """
            import json, sys
            print(json.dumps({"type": "session", "value": "s1"}), flush=True)
            print(json.dumps({"type": "text", "value": "Hello 🎉"}), flush=True)
            print("plain", end="")
            """));

        Assert.Equal<ChatEvent>(
            [new ChatEvent.Session("s1"), new ChatEvent.Text("Hello 🎉"), new ChatEvent.Text("plain\n")],
            events);
    }

    [Fact]
    public async Task PassesTheMessageOnStdin()
    {
        var message = "A long message with \"quotes\", & ampersands, ünïcödé\nand lines. " + new string('x', 50_000);
        var events = await Collect(
            PythonCommand(
                """
                import json, sys
                text = sys.stdin.read()
                print(json.dumps({"type": "text", "value": text}))
                """),
            stdin: message);

        Assert.Equal(message, Assert.IsType<ChatEvent.Text>(Assert.Single(events)).Value);
    }

    [Fact]
    public async Task ShowsStderrWhenNothingElseWasShown()
    {
        var events = await Collect(PythonCommand("import sys; sys.stderr.write('It broke'); sys.exit(2)"));

        Assert.Equal<ChatEvent>([new ChatEvent.Error("It broke")], events);
    }

    [Fact]
    public async Task SaysWhenThereWasNoReply()
    {
        var events = await Collect(PythonCommand("pass"));

        Assert.Equal<ChatEvent>([new ChatEvent.Error(ChatTurnRunner.NoReplyMessage)], events);
    }

    [Fact]
    public async Task ReportsAFailedExitAfterOutputOnlyWhenAsked()
    {
        const string Code = "import sys; print('working'); sys.stderr.write('failed'); sys.exit(1)";

        Assert.Equal<ChatEvent>([new ChatEvent.Text("working\n")], await Collect(PythonCommand(Code)));
        Assert.Equal<ChatEvent>(
            [new ChatEvent.Text("working\n"), new ChatEvent.Error("failed")],
            await Collect(PythonCommand(Code), reportsExitFailure: true));
    }

    [Fact]
    public async Task ReportsAProgramThatCantStart()
    {
        var events = await Collect(new ScriptCommand(Path.Combine(Path.GetTempPath(), "no-such-agent-xyz"), []));

        Assert.StartsWith("Couldn't start", Assert.IsType<ChatEvent.Error>(Assert.Single(events)).Message);
    }

    [Fact]
    public async Task StopsWhenCancelledWithoutAnError()
    {
        using var cancellation = new CancellationTokenSource();
        var stopwatch = Stopwatch.StartNew();
        var events = new List<ChatEvent>();
        await foreach (var chatEvent in ChatTurnRunner.RunAsync(
            PythonCommand("import time\nprint('started', flush=True)\ntime.sleep(30)"),
            null,
            new ProviderChatOutputParser(),
            new TestLog(),
            cancellationToken: cancellation.Token))
        {
            events.Add(chatEvent);
            cancellation.Cancel();
        }

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10));
        Assert.Equal<ChatEvent>([new ChatEvent.Text("started\n")], events);
    }

    [Fact]
    public async Task StopsAfterTheTimeout()
    {
        var events = await Collect(
            PythonCommand("import time\ntime.sleep(30)"),
            timeout: TimeSpan.FromMilliseconds(500));

        Assert.Equal<ChatEvent>([new ChatEvent.Error("Too slow.")], events);
    }

    [Fact]
    public async Task ProviderScriptChatsPassTheSessionAndMessage()
    {
        var folder = Directory.CreateTempSubdirectory("tip-chat-").FullName;
        try
        {
            File.WriteAllText(
                Path.Combine(folder, "provider.py"),
                """
                import json, sys
                print(json.dumps({"type": "session", "value": "s1"}))
                print(json.dumps({"type": "text", "value": json.dumps(sys.argv[1:])}))
                """);
            var backend = new ProviderScriptChatBackend(
                new ProviderLocator(folder, new SystemCommandLookup()),
                ["--revise", "a & b"],
                "Revise: a & b",
                new TestLog());
            var chat = new ChatConversation("Revise", backend);

            await chat.StartAsync();
            Assert.Equal("Revise: a & b", chat.Messages[0].Text);
            Assert.Equal("""["--revise", "a & b"]""", chat.Messages[1].Text);

            chat.Send("Shorter \"please\"");
            for (var i = 0; i < 500 && chat.IsRunning; i++)
            {
                await Task.Delay(20);
            }

            Assert.Equal(
                """["--revise", "a & b", "--chat-session", "s1", "--chat-message", "Shorter \"please\""]""",
                chat.Messages[^1].Text);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void ChatBackendFactoryPicksTheBackend()
    {
        var factory = new ChatBackendFactory(
            new ProviderLocator(Path.GetTempPath(), new SystemCommandLookup()),
            () => new AgentLocator(new AgentSearchPaths([], "", "", ""), new SystemAgentFiles()),
            Path.GetTempPath(),
            new TestLog());

        Assert.IsType<ProviderScriptChatBackend>(
            factory.Create(new TipItem { Type = TipType.AiChat, Args = ["x"] }));
        Assert.IsType<UnknownAgentChatBackend>(
            factory.Create(new TipItem { Type = TipType.AiChat, Agent = "gemini" }));

        var claude = Assert.IsType<AgentChatBackend>(factory.Create(new TipItem
        {
            Type = TipType.AiChat,
            Agent = "claude",
            Value = "hi",
            PermissionMode = "plan",
            Model = "opus",
        }));
        IChatBackend backend = claude;
        Assert.Equal(ChatPermissionMode.Plan, backend.PermissionMode);
        Assert.Equal("opus", backend.Model);
        Assert.Equal("hi", backend.FirstMessage);
        Assert.True(backend.SupportsPermissions);
    }
}
