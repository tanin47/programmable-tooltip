using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tip.Core.Chat;

/// <summary>Turns the lines a chat command prints into chat events.</summary>
public interface IChatOutputParser
{
    IReadOnlyList<ChatEvent> Parse(string line);
}

internal static class ChatJson
{
    public static JsonObject? Parse(string line)
    {
        var trimmed = line.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(trimmed) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The JSON object in what a command printed, even with other text around it, e.g. a byte order mark, a warning
    /// before it or an update notice after it.
    /// </summary>
    public static JsonObject? FindObject(string output)
    {
        var text = output.Replace("\uFEFF", "", StringComparison.Ordinal);
        if (Parse(text) is { } whole)
        {
            return whole;
        }

        var start = text.IndexOf('{', StringComparison.Ordinal);
        var end = text.LastIndexOf('}');
        if (start >= 0 && end > start && Parse(text[start..(end + 1)]) is { } inside)
        {
            return inside;
        }

        return text.Split('\n').Select(Parse).FirstOrDefault(line => line is not null);
    }
}

/// <summary>
/// The format a provider script prints for a chat: one JSON object per line.
/// <code>
/// {"type": "text", "value": "Part of the reply"}
/// {"type": "session", "value": "an ID to get back on the next turn"}
/// {"type": "error", "value": "What went wrong"}
/// {"type": "activity", "value": "Reading notes.txt"}
/// </code>
/// </summary>
public sealed class ProviderChatOutputParser : IChatOutputParser
{
    public IReadOnlyList<ChatEvent> Parse(string line)
    {
        var json = ChatJson.Parse(line);
        if (json is null)
        {
            // Show what isn't JSON instead of dropping it, so a script that prints plain text still shows something.
            return line.Trim().Length == 0 ? [] : [new ChatEvent.Text(line + "\n")];
        }

        var value = json.GetString("value") ?? "";
        return json.GetString("type") switch
        {
            "text" => [new ChatEvent.Text(value)],
            "session" => [new ChatEvent.Session(value)],
            "error" => [new ChatEvent.Error(value)],
            "activity" => [new ChatEvent.Activity(value)],
            _ => [],
        };
    }
}

/// <summary>Shows each line as it is, e.g. what a login prints.</summary>
public sealed class PlainTextOutputParser : IChatOutputParser
{
    public IReadOnlyList<ChatEvent> Parse(string line) => [new ChatEvent.Text(line + "\n")];
}

/// <summary><c>claude -p --output-format stream-json --verbose --include-partial-messages</c></summary>
public sealed class ClaudeChatOutputParser : IChatOutputParser
{
    private bool _hasText;

    /// <summary>
    /// Whether text deltas arrived for the current message. If they did, its full text in the <c>assistant</c> event
    /// is already shown.
    /// </summary>
    private bool _hasDeltasInMessage;

    public IReadOnlyList<ChatEvent> Parse(string line)
    {
        var json = ChatJson.Parse(line);
        if (json is null)
        {
            return [];
        }

        var events = new List<ChatEvent>();
        var type = json.GetString("type");

        if (type == "system" && json.GetString("subtype") == "init")
        {
            if (json.GetString("session_id") is { } session)
            {
                events.Add(new ChatEvent.Session(session));
            }

            if (json.GetNonEmptyString("model") is { } model)
            {
                events.Add(new ChatEvent.Model(model));
            }
        }

        switch (type)
        {
            case "stream_event":
                ParseStreamEvent(json.GetObject("event"), events);
                break;

            case "assistant":
                ParseAssistant(json.GetObject("message"), events);
                break;

            case "user":
                // The results of tool calls.
                foreach (var block in json.GetObject("message").GetObjects("content"))
                {
                    if (block.GetString("type") != "tool_result" || block.GetString("tool_use_id") is not { } id)
                    {
                        continue;
                    }

                    var output = block["content"] switch
                    {
                        JsonValue value when value.TryGetValue<string>(out var text) => text,
                        JsonArray parts => string.Join(
                            "\n",
                            parts.OfType<JsonObject>().Select(p => p.GetString("text")).OfType<string>()),
                        _ => "",
                    };
                    events.Add(new ChatEvent.ToolResult(
                        id,
                        ChatToolCall.Truncated(output),
                        block.GetBool("is_error") ?? false));
                }

                break;

            case "result":
                ParseResult(json, events);
                break;
        }

        return events;
    }

    private void ParseStreamEvent(JsonObject? streamEvent, List<ChatEvent> events)
    {
        switch (streamEvent.GetString("type"))
        {
            case "message_start":
                _hasDeltasInMessage = false;
                break;

            case "content_block_start":
                if (streamEvent.GetObject("content_block").GetString("type") == "text" && _hasText)
                {
                    events.Add(new ChatEvent.Text("\n\n"));
                }

                break;

            case "content_block_delta":
                var delta = streamEvent.GetObject("delta");
                if (delta.GetString("type") == "text_delta" && delta.GetString("text") is { } text)
                {
                    _hasText = true;
                    _hasDeltasInMessage = true;
                    events.Add(new ChatEvent.Text(text));
                }

                break;
        }
    }

    private void ParseAssistant(JsonObject? message, List<ChatEvent> events)
    {
        var content = message.GetObjects("content").ToList();
        foreach (var block in content.Where(b => b.GetString("type") == "tool_use"))
        {
            if (block.GetString("name") is not { } name)
            {
                continue;
            }

            var input = block.GetObject("input") ?? [];
            events.Add(new ChatEvent.Activity(ChatActivity.Describe(name, input)));
            if (block.GetString("id") is { } id)
            {
                events.Add(new ChatEvent.ToolCall(ChatToolCall.FromClaude(id, name, input)));
            }
        }

        // An older Claude Code that doesn't stream partial messages.
        if (_hasDeltasInMessage)
        {
            return;
        }

        foreach (var block in content.Where(b => b.GetString("type") == "text"))
        {
            if (block.GetNonEmptyString("text") is { } text)
            {
                events.Add(new ChatEvent.Text(_hasText ? "\n\n" + text : text));
                _hasText = true;
            }
        }
    }

    private static void ParseResult(JsonObject json, List<ChatEvent> events)
    {
        if (json.GetString("session_id") is { } session)
        {
            events.Add(new ChatEvent.Session(session));
        }

        // The init event says fast mode is on when it's asked for. Only the result says whether it was used.
        if (json.GetString("fast_mode_state") == "off" && json.GetString("fast_mode_disabled_reason") is { } reason)
        {
            events.Add(new ChatEvent.FastModeOff(reason));
        }

        var requests = new List<ChatPermissionRequest>();
        foreach (var denial in json.GetObjects("permission_denials"))
        {
            if (denial.GetString("tool_name") is not { } tool)
            {
                continue;
            }

            var request = ChatPermissionRequest.FromClaude(tool, denial.GetObject("tool_input") ?? []);

            // The agent may have tried the same thing more than once.
            if (!requests.Any(r => r.Rule == request.Rule))
            {
                requests.Add(request);
            }
        }

        if (requests.Count > 0)
        {
            events.Add(new ChatEvent.PermissionRequests(requests));
        }

        if (json.GetBool("is_error") == true)
        {
            var errors = json["errors"] is JsonArray array
                ? string.Join("\n", array.Select(e => e is JsonValue v && v.TryGetValue<string>(out var s) ? s : null)
                    .OfType<string>())
                : null;
            var message = json.GetString("result")
                ?? errors
                ?? json.GetString("subtype")
                ?? "Claude Code failed.";
            events.Add(new ChatEvent.Error(message));
        }
    }
}

/// <summary><c>codex exec --json</c></summary>
public sealed class CodexChatOutputParser : IChatOutputParser
{
    private bool _hasText;

    public IReadOnlyList<ChatEvent> Parse(string line)
    {
        var json = ChatJson.Parse(line);
        if (json is null)
        {
            return [];
        }

        switch (json.GetString("type"))
        {
            case "thread.started":
                return json.GetString("thread_id") is { } thread ? [new ChatEvent.Session(thread)] : [];

            case "item.started":
                var started = json.GetObject("item");
                if (started.GetString("type") == "command_execution" && started.GetString("command") is { } command)
                {
                    var summary = ChatActivity.Running(command);
                    var events = new List<ChatEvent> { new ChatEvent.Activity(summary) };
                    if (started.GetString("id") is { } id)
                    {
                        events.Add(new ChatEvent.ToolCall(new ChatToolCall(id, summary, command)));
                    }

                    return events;
                }

                return [];

            case "item.completed":
                var item = json.GetObject("item");
                switch (item.GetString("type"))
                {
                    case "agent_message" when item.GetString("text") is { } text:
                        var reply = _hasText ? "\n\n" + text : text;
                        _hasText = true;
                        return [new ChatEvent.Text(reply)];

                    case "command_execution" when item.GetString("id") is { } id:
                        var failed = (item.GetInt("exit_code") ?? 0) != 0 || item.GetString("status") == "failed";
                        return
                        [
                            new ChatEvent.ToolResult(
                                id,
                                ChatToolCall.Truncated(item.GetString("aggregated_output") ?? ""),
                                failed),
                        ];
                }

                return [];

            case "turn.failed":
                return [new ChatEvent.Error(json.GetObject("error").GetString("message") ?? "Codex failed.")];

            case "error":
                return [new ChatEvent.Error(json.GetString("message") ?? "Codex failed.")];

            default:
                return [];
        }
    }
}
