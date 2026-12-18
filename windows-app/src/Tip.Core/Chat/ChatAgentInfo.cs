using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tip.Core.Chat;

/// <summary>A model you can pick for an AI chat tip.</summary>
/// <param name="Id">What Tip passes to the agent's <c>--model</c>. "" for the agent's default model.</param>
public sealed record ChatModel(string Id, string Name)
{
    public static ChatModel Default { get; } = new("", "Default model");
}

/// <summary>Asks the agents which account they're logged in with and which models they offer.</summary>
public static class ChatAgentInfo
{
    private static readonly TimeSpan AccountTimeout = TimeSpan.FromSeconds(20);

    private const string UnknownAccount = "Can't tell which account is logged in";

    /// <summary>Which account <paramref name="agent"/> is logged in with, or that it isn't installed.</summary>
    public static async Task<ChatAccountStatus> LoadAccountAsync(
        ChatAgent agent,
        AgentLocator locator,
        IScriptLog log,
        CancellationToken cancellationToken = default)
    {
        if (locator.Find(agent) is not { } install)
        {
            return new ChatAccountStatus.NotInstalled(agent);
        }

        string[] arguments = agent == ChatAgent.Claude ? ["auth", "status", "--json"] : ["login", "status"];
        ScriptResult result;
        try
        {
            result = await ScriptRunner.RunAsync(
                install.Command(arguments, AgentEnvironment(locator)),
                AccountTimeout,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.Error($"Couldn't check the {agent.DisplayName()} account with {install.Path}: {e.Message}");
            return new ChatAccountStatus.Unknown(UnknownAccount);
        }

        // Codex prints its login status on stderr.
        var status = agent == ChatAgent.Claude
            ? ChatAccountParser.ParseClaude(result.Stdout)
            : ChatAccountParser.ParseCodex(result.Stdout + "\n" + result.Stderr, ReadCodexFile(locator, "auth.json"));
        if (status is not null)
        {
            log.Info($"{agent.DisplayName()} account: {status.GetType().Name}.");
            return status;
        }

        // Keep what it printed, to see why. It's the account's status, not its tokens.
        log.Error(
            $"Couldn't read the {agent.DisplayName()} account from {install.Path} (exit status {result.ExitCode}). "
                + $"stdout: {Preview(result.Stdout)} stderr: {Preview(result.Stderr)}");
        var detail = result.Stderr.Trim();
        return new ChatAccountStatus.Unknown(detail.Length > 0 ? Preview(detail) : UnknownAccount);
    }

    private static string Preview(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length <= 500 ? trimmed : trimmed[..500] + "…";
    }

    /// <summary>The models to pick from for <paramref name="agent"/>, starting with the agent's default.</summary>
    public static IReadOnlyList<ChatModel> Models(ChatAgent agent, AgentLocator locator)
    {
        if (agent == ChatAgent.Claude)
        {
            // Claude Code's aliases always pick the latest model of each kind.
            return
            [
                ChatModel.Default,
                new("fable", "Fable"),
                new("opus", "Opus"),
                new("sonnet", "Sonnet"),
                new("haiku", "Haiku"),
            ];
        }

        return [ChatModel.Default, .. ParseCodexModels(ReadCodexFile(locator, "models_cache.json"))];
    }

    /// <summary>The models in Codex's cache of the models your account can use, in Codex's order.</summary>
    public static IReadOnlyList<ChatModel> ParseCodexModels(string? json)
    {
        if (json is null)
        {
            return [];
        }

        try
        {
            return JsonNode.Parse(json).AsObjectOrNull().GetObjects("models")
                .Where(m => (m.GetString("visibility") ?? "list") == "list")
                .OrderBy(m => m.GetInt("priority") ?? int.MaxValue)
                .Select(m => m.GetNonEmptyString("slug") is { } slug
                    ? new ChatModel(slug, m.GetNonEmptyString("display_name") ?? slug)
                    : null)
                .OfType<ChatModel>()
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>The PATH as it is now, so the agent finds what it needs even if it was installed after Tip started.</summary>
    internal static Dictionary<string, string> AgentEnvironment(AgentLocator locator) =>
        new() { ["PATH"] = locator.Paths.PathVariable };

    /// <summary>A file in Codex's folder, <c>%CODEX_HOME%</c> or <c>~\.codex</c>.</summary>
    private static string? ReadCodexFile(AgentLocator locator, string name)
    {
        var home = Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } codexHome
            ? codexHome
            : Path.Combine(locator.Paths.UserProfile, ".codex");
        try
        {
            return File.ReadAllText(Path.Combine(home, name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static JsonObject? AsObjectOrNull(this JsonNode? node) => node as JsonObject;
}
