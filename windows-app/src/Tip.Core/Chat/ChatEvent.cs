using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tip.Core.Chat;

/// <summary>Something that happened during one turn of a chat.</summary>
public abstract record ChatEvent
{
    /// <summary>More of the reply. It's added to what has arrived so far.</summary>
    public sealed record Text(string Value) : ChatEvent;

    /// <summary>What identifies the conversation, to be passed back on the next turn.</summary>
    public sealed record Session(string Value) : ChatEvent;

    /// <summary>The turn failed.</summary>
    public sealed record Error(string Message) : ChatEvent;

    /// <summary>What the agent is doing, e.g. reading a file, shown until more of the reply arrives.</summary>
    public sealed record Activity(string Value) : ChatEvent;

    /// <summary>The model the agent runs, e.g. "claude-opus-5-5".</summary>
    public sealed record Model(string Value) : ChatEvent;

    /// <summary>The agent didn't use fast mode. The reason is the agent's own, e.g. "extra_usage_disabled".</summary>
    public sealed record FastModeOff(string Reason) : ChatEvent;

    /// <summary>The agent wanted to use tools that need your permission, and was refused because nobody could answer.</summary>
    public sealed record PermissionRequests(IReadOnlyList<ChatPermissionRequest> Requests) : ChatEvent
    {
        public bool Equals(PermissionRequests? other) => other is not null && Requests.SequenceEqual(other.Requests);

        public override int GetHashCode() => Requests.Count;
    }

    /// <summary>The agent called a tool, e.g. ran a command.</summary>
    public sealed record ToolCall(ChatToolCall Call) : ChatEvent;

    /// <summary>What a tool call returned. <c>Id</c> is the tool call's.</summary>
    public sealed record ToolResult(string Id, string Output, bool IsError) : ChatEvent;

    /// <summary>Whether the event shows something in the chat, so the turn didn't end without a reply.</summary>
    public bool ShowsSomething => this is Text or Error or PermissionRequests;
}

/// <summary>A tool call the agent made, shown in the chat.</summary>
/// <param name="Summary">What the agent did, e.g. "Running git status".</param>
/// <param name="Input">The tool's input, e.g. the command, or the input as JSON.</param>
/// <param name="Output">What the tool returned, or null while it runs.</param>
public sealed record ChatToolCall(string Id, string Summary, string Input, string? Output = null, bool IsError = false)
{
    /// <summary>The most of a tool's output to keep, so a huge file read doesn't slow the chat down.</summary>
    public const int MaxOutputLength = 20_000;

    private static readonly JsonSerializerOptions PrettyJson = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>From a Claude Code <c>tool_use</c> block.</summary>
    public static ChatToolCall FromClaude(string id, string tool, JsonObject input)
    {
        var text = tool == "Bash" && input.GetString("command") is { } command
            ? command
            : SortedJson(input);
        return new ChatToolCall(id, ChatActivity.Describe(tool, input), text);
    }

    public static string Truncated(string output) =>
        output.Length <= MaxOutputLength ? output : output[..MaxOutputLength] + "\n…";

    private static string SortedJson(JsonObject input)
    {
        var sorted = new JsonObject();
        foreach (var (key, value) in input.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            sorted[key] = value?.DeepClone();
        }

        return sorted.ToJsonString(PrettyJson);
    }
}

/// <summary>A tool call that Claude Code refused because it needs your permission, e.g. running a command.</summary>
/// <param name="Summary">What the agent wants to do, e.g. "Run this command".</param>
/// <param name="Detail">The command, file or web page, or "" when there's nothing more to show.</param>
/// <param name="Rule">The Claude Code permission rule that allows this call, e.g. <c>Bash(git status)</c>.</param>
public sealed record ChatPermissionRequest(string Summary, string Detail, string Rule)
{
    /// <summary>From an entry of <c>permission_denials</c> in Claude Code's <c>result</c> event.</summary>
    public static ChatPermissionRequest FromClaude(string tool, JsonObject input)
    {
        switch (tool)
        {
            case "Bash":
                var command = input.GetNonEmptyString("command") ?? "";
                return new ChatPermissionRequest("Run this command", command, $"Bash({command})");

            case "Edit" or "Write" or "MultiEdit" or "NotebookEdit":
                var path = input.GetNonEmptyString("file_path") ?? input.GetNonEmptyString("notebook_path") ?? "";
                var absolute = ClaudePermissionPath(path);
                return new ChatPermissionRequest(
                    "Change this file",
                    path,
                    absolute is null ? tool : $"Edit({absolute})");

            case "WebFetch":
                var url = input.GetNonEmptyString("url") ?? "";
                var rule = Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host.Length > 0
                    ? $"WebFetch(domain:{uri.Host})"
                    : tool;
                return new ChatPermissionRequest("Open this web page", url, rule);

            default:
                return new ChatPermissionRequest($"Use {tool}", "", tool);
        }
    }

    /// <summary>
    /// An absolute path as a Claude Code permission rule writes it, or null for a relative path. An absolute path
    /// starts with <c>//</c> there, and a Windows path is written the POSIX way: <c>C:\Users\me</c> is
    /// <c>//c/Users/me</c>.
    /// </summary>
    internal static string? ClaudePermissionPath(string path)
    {
        if (path.StartsWith('/'))
        {
            return "/" + path;
        }

        if (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/')
        {
            return "//" + char.ToLowerInvariant(path[0]) + "/" + path[3..].Replace('\\', '/');
        }

        return null;
    }
}

/// <summary>Describes a tool call for the chat's activity line, e.g. "Reading notes.txt".</summary>
public static class ChatActivity
{
    public static string Describe(string tool, JsonObject input) => tool switch
    {
        "Read" => $"Reading {FileName(input.GetNonEmptyString("file_path") ?? "")}",
        "Grep" => $"Searching for {input.GetNonEmptyString("pattern") ?? ""}",
        "Glob" => $"Finding files: {input.GetNonEmptyString("pattern") ?? ""}",
        "Skill" => $"Using the {input.GetNonEmptyString("skill") ?? input.GetNonEmptyString("name") ?? ""} skill",
        _ => $"Using {tool}",
    };

    public static string Running(string command) => $"Running {command}";

    /// <summary>The last part of a Windows or POSIX path.</summary>
    private static string FileName(string path) => path.Replace('\\', '/').Split('/').Last();
}

internal static class JsonObjectExtensions
{
    public static string? GetString(this JsonObject? obj, string key) =>
        obj?[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    public static string? GetNonEmptyString(this JsonObject? obj, string key) =>
        obj.GetString(key) is { Length: > 0 } text ? text : null;

    public static bool? GetBool(this JsonObject? obj, string key) =>
        obj?[key] is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : null;

    public static int? GetInt(this JsonObject? obj, string key) =>
        obj?[key] is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;

    public static JsonObject? GetObject(this JsonObject? obj, string key) => obj?[key] as JsonObject;

    public static IEnumerable<JsonObject> GetObjects(this JsonObject? obj, string key) =>
        obj?[key] is JsonArray array ? array.OfType<JsonObject>() : [];
}
