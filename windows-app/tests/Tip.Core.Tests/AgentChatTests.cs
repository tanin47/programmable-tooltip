using System.Text;
using Tip.Core.Chat;

namespace Tip.Core.Tests;

public class AgentChatTests
{
    private sealed class FakeFiles : IAgentFiles
    {
        public Dictionary<string, string> Files { get; } = [];

        public bool FileExists(string path) => Files.ContainsKey(path);

        public string? ReadAllText(string path) => Files.GetValueOrDefault(path);
    }

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "tip-agents");
    private static readonly string Home = Path.Combine(Root, "home");
    private static readonly string AppData = Path.Combine(Home, "AppData", "Roaming");
    private static readonly string Bin = Path.Combine(Root, "bin");

    private static AgentLocator Locator(FakeFiles files) =>
        new(new AgentSearchPaths([Bin], Home, AppData, Path.Combine(Home, "AppData", "Local")), files);

    [Fact]
    public void ReportsAnAgentThatIsntInstalled()
    {
        Assert.Null(Locator(new FakeFiles()).Find(ChatAgent.Claude));
    }

    [Fact]
    public void FindsAProgramOnThePath()
    {
        var files = new FakeFiles();
        var exe = Path.Combine(Bin, "codex.exe");
        files.Files[exe] = "";

        var install = Locator(files).Find(ChatAgent.Codex);

        Assert.Equal(new AgentInstall(exe, exe, []).Path, install?.Path);
        Assert.Equal(exe, install?.FileName);
        Assert.Empty(install!.PrefixArguments);
    }

    [Fact]
    public void FindsClaudeCodesNativeInstallOffThePath()
    {
        var files = new FakeFiles();
        var exe = Path.Combine(Home, ".local", "bin", "claude.exe");
        files.Files[exe] = "";

        Assert.Equal(exe, Locator(files).Find(ChatAgent.Claude)?.FileName);
    }

    [Fact]
    public void RunsAnNpmInstallWithNodeRatherThanItsCmdLauncher()
    {
        var files = new FakeFiles();
        var npm = Path.Combine(AppData, "npm");
        var package = Path.Combine(npm, "node_modules", "@openai", "codex");
        var script = Path.Combine(package, "bin", "codex.js");
        var node = Path.Combine(Bin, "node.exe");
        files.Files[Path.Combine(npm, "codex.cmd")] = "@echo off";
        files.Files[Path.Combine(package, "package.json")] = """{"bin": {"codex": "bin/codex.js"}}""";
        files.Files[script] = "";
        files.Files[node] = "";

        var install = Locator(files).Find(ChatAgent.Codex);

        Assert.NotNull(install);
        Assert.Equal(node, install.FileName);
        Assert.Equal([script], install.PrefixArguments);
        Assert.Equal(
            [script, "exec", "-"],
            install.Command(["exec", "-"]).Arguments);
    }

    [Fact]
    public void PrefersTheNodeNextToTheLauncher()
    {
        var files = new FakeFiles();
        var package = Path.Combine(Bin, "node_modules", "@anthropic-ai", "claude-code");
        files.Files[Path.Combine(Bin, "claude.cmd")] = "";
        files.Files[Path.Combine(package, "package.json")] = """{"bin": "cli.js"}""";
        files.Files[Path.Combine(package, "cli.js")] = "";
        files.Files[Path.Combine(Bin, "node.exe")] = "";

        Assert.Equal(Path.Combine(Bin, "node.exe"), Locator(files).Find(ChatAgent.Claude)?.FileName);
    }

    [Fact]
    public void DoesntRunACmdLauncherItCantSeeThrough()
    {
        var files = new FakeFiles();
        files.Files[Path.Combine(Bin, "claude.cmd")] = "";

        Assert.Null(Locator(files).Find(ChatAgent.Claude));
    }

    [Fact]
    public void ClaudeArgumentsForTheFirstTurn()
    {
        var arguments = AgentChatBackend.Arguments(
            ChatAgent.Claude,
            new AgentChatOptions("hi", "", "", false, ChatPermissionMode.Ask),
            ChatPermissions.Default,
            session: null);

        Assert.Equal(
            [
                "-p", "--output-format", "stream-json", "--verbose", "--include-partial-messages",
                "--tools", "Read,Grep,Glob,Skill,Bash,Edit,Write,WebFetch,WebSearch",
                "--permission-mode", "default",
                "--allowedTools", "Read,Grep,Glob,Skill", "Edit(~/.claude/plans/**)",
            ],
            arguments);
    }

    [Fact]
    public void ClaudeArgumentsWithEverything()
    {
        var arguments = AgentChatBackend.Arguments(
            ChatAgent.Claude,
            new AgentChatOptions("hi", "", "opus", true, ChatPermissionMode.Ask),
            new ChatPermissions(ChatPermissionMode.AcceptEdits, ["Bash(git status)"]),
            session: "s1");

        Assert.Equal(
            [
                "-p", "--output-format", "stream-json", "--verbose", "--include-partial-messages",
                "--tools", "Read,Grep,Glob,Skill,Bash,Edit,Write,WebFetch,WebSearch",
                "--model", "opus",
                "--settings", """{"fastMode":true}""",
                "--resume", "s1",
                "--permission-mode", "acceptEdits",
                "--allowedTools", "Read,Grep,Glob,Skill", "Edit(~/.claude/plans/**)", "Bash(git status)",
            ],
            arguments);
    }

    [Fact]
    public void CodexArguments()
    {
        var options = new AgentChatOptions("hi", "", "gpt-6", true, ChatPermissionMode.Ask);

        Assert.Equal(
            [
                "exec", "--json", "--skip-git-repo-check", "--model", "gpt-6", "-c", "service_tier=\"fast\"",
                "--sandbox", "read-only", "-",
            ],
            AgentChatBackend.Arguments(ChatAgent.Codex, options, null, session: null));

        Assert.Equal(
            [
                "exec", "resume", "--json", "--skip-git-repo-check", "--model", "gpt-6", "-c",
                "service_tier=\"fast\"", "-c", "sandbox_mode=\"read-only\"", "th1", "-",
            ],
            AgentChatBackend.Arguments(ChatAgent.Codex, options, null, session: "th1"));
    }

    [Theory]
    [InlineData("~", "HOME")]
    [InlineData("~/code", "HOME/code")]
    [InlineData(@"~\code", "HOME/code")]
    [InlineData(@"C:\code", @"C:\code")]
    public void ExpandsTheHomeFolder(string folder, string expected)
    {
        var home = Path.Combine(Root, "me");
        var result = AgentChatBackend.ExpandHome(folder, home);
        Assert.Equal(expected.StartsWith("HOME") ? Path.Combine(home, expected[4..].TrimStart('/')) : expected, result);
    }

    [Fact]
    public async Task ANotInstalledAgentSaysSoAndHowToInstallIt()
    {
        var backend = new AgentChatBackend(
            ChatAgent.Claude,
            Locator(new FakeFiles()),
            new AgentChatOptions("hi", "", "", false, ChatPermissionMode.Ask),
            Path.Combine(Root, "chat"),
            new TestLog());

        Assert.False(backend.IsInstalled);
        Assert.Equal(
            new ChatAccountStatus.NotInstalled(ChatAgent.Claude),
            await backend.LoadAccountAsync(CancellationToken.None));

        var events = new List<ChatEvent>();
        await foreach (var chatEvent in backend.RunTurnAsync(null, null, ChatPermissions.Default, default))
        {
            events.Add(chatEvent);
        }

        var error = Assert.IsType<ChatEvent.Error>(Assert.Single(events));
        Assert.Contains("Claude Code isn't installed", error.Message);
        Assert.Contains("https://claude.com/claude-code", error.Message);
    }

    [Fact]
    public void ParsesClaudesAccount()
    {
        Assert.Equal(
            new ChatAccountStatus.LoggedIn(new ChatAccount("me@example.com", "Max", null)),
            ChatAccountParser.ParseClaude(
                """{"loggedIn": true, "email": "me@example.com", "subscriptionType": "max", "authMethod": "claude.ai"}"""));
        Assert.Equal(
            new ChatAccountStatus.LoggedIn(new ChatAccount(null, null, "API key")),
            ChatAccountParser.ParseClaude("""{"loggedIn": true, "authMethod": "api_key"}"""));
        Assert.Equal(new ChatAccountStatus.LoggedOut(), ChatAccountParser.ParseClaude("""{"loggedIn": false}"""));
        Assert.Null(ChatAccountParser.ParseClaude("error"));
    }

    [Fact]
    public void ParsesCodexsAccount()
    {
        var claims = """{"email": "me@example.com", "https://api.openai.com/auth": {"chatgpt_plan_type": "plus"}}""";
        var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(claims)).TrimEnd('=').Replace('+', '-')
            .Replace('/', '_');
        var auth = $$"""{"tokens": {"id_token": "header.{{payload}}.signature", "access_token": "secret"} }""";

        Assert.Equal(
            new ChatAccountStatus.LoggedIn(new ChatAccount("me@example.com", "Plus", null)),
            ChatAccountParser.ParseCodex("Logged in using ChatGPT", auth));
        Assert.Equal(
            new ChatAccountStatus.LoggedIn(new ChatAccount(null, null, "API key")),
            ChatAccountParser.ParseCodex("Logged in using an API key - sk-***", null));
        Assert.Equal(new ChatAccountStatus.LoggedOut(), ChatAccountParser.ParseCodex("Not logged in", null));
        Assert.Null(ChatAccountParser.ParseCodex("something else", null));
    }

    [Fact]
    public void SummarizesTheAccount()
    {
        Assert.Equal("me@example.com · Pro", new ChatAccount("me@example.com", "Pro", null).Summary);
        Assert.Equal("API key", new ChatAccount(null, null, "API key").Summary);
        Assert.Equal("Logged in", new ChatAccount(null, null, null).Summary);
    }

    [Theory]
    [InlineData("Not logged in · Please run /login", true)]
    [InlineData("Invalid API key · Fix external API key", true)]
    [InlineData("unexpected status 401 Unauthorized", true)]
    [InlineData("The folder doesn't exist", false)]
    public void RecognizesLoginErrors(string message, bool expected)
    {
        Assert.Equal(expected, ChatAgent.Claude.IsLoginError(message));
    }

    [Fact]
    public void ListsCodexsModelsInItsOrder()
    {
        var models = ChatAgentInfo.ParseCodexModels(
            """
            {"models": [
              {"slug": "b", "display_name": "B", "priority": 2},
              {"slug": "hidden", "visibility": "hide", "priority": 0},
              {"slug": "a", "priority": 1}
            ]}
            """);

        Assert.Equal([new ChatModel("a", "a"), new ChatModel("b", "B")], models);
        Assert.Empty(ChatAgentInfo.ParseCodexModels("not json"));
        Assert.Empty(ChatAgentInfo.ParseCodexModels(null));
    }

    [Fact]
    public void ListsClaudesModelAliases()
    {
        var models = ChatAgentInfo.Models(ChatAgent.Claude, Locator(new FakeFiles()));

        Assert.Equal(["", "fable", "opus", "sonnet", "haiku"], models.Select(m => m.Id));
    }

    [Fact]
    public async Task TheAccountOfAnAgentThatIsntInstalled()
    {
        Assert.Equal(
            new ChatAccountStatus.NotInstalled(ChatAgent.Codex),
            await ChatAgentInfo.LoadAccountAsync(ChatAgent.Codex, Locator(new FakeFiles()), new TestLog()));
    }

    [Theory]
    [InlineData("\uFEFF{\"loggedIn\": true, \"email\": \"me@example.com\"}")]
    [InlineData("Warning: a newer version is available\n{\"loggedIn\": true, \"email\": \"me@example.com\"}\n")]
    [InlineData("{\n  \"loggedIn\": true,\n  \"email\": \"me@example.com\"\n}\r\nUpdate available!")]
    public void FindsClaudesAccountAmongOtherOutput(string output)
    {
        Assert.Equal(
            new ChatAccountStatus.LoggedIn(new ChatAccount("me@example.com", null, null)),
            ChatAccountParser.ParseClaude(output));
    }
}
