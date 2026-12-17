using Tip.Core.Chat;

namespace Tip.Core.Tests;

public class ChatOutputParserTests
{
    private static List<ChatEvent> ParseAll(IChatOutputParser parser, params string[] lines) =>
        lines.SelectMany(parser.Parse).ToList();

    [Fact]
    public void ProviderParsesEachType()
    {
        var events = ParseAll(
            new ProviderChatOutputParser(),
            """{"type": "session", "value": "s1"}""",
            """{"type": "activity", "value": "Reading notes.txt"}""",
            """{"type": "text", "value": "Hello"}""",
            """{"type": "error", "value": "Oops"}""",
            """{"type": "unknown", "value": "ignored"}""",
            "");

        Assert.Equal<ChatEvent>(
            [
                new ChatEvent.Session("s1"),
                new ChatEvent.Activity("Reading notes.txt"),
                new ChatEvent.Text("Hello"),
                new ChatEvent.Error("Oops"),
            ],
            events);
    }

    [Fact]
    public void ProviderShowsLinesThatArentJsonAsText()
    {
        Assert.Equal<ChatEvent>(
            [new ChatEvent.Text("plain text\n")],
            new ProviderChatOutputParser().Parse("plain text"));
    }

    [Fact]
    public void ClaudeStreamsTheReplyAndReportsTheSessionAndModel()
    {
        var events = ParseAll(
            new ClaudeChatOutputParser(),
            """{"type":"system","subtype":"init","session_id":"abc","model":"claude-opus-5-5"}""",
            """{"type":"stream_event","event":{"type":"message_start"}}""",
            """{"type":"stream_event","event":{"type":"content_block_start","content_block":{"type":"text"}}}""",
            """{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"Hel"}}}""",
            """{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"lo"}}}""",
            """{"type":"assistant","message":{"content":[{"type":"text","text":"Hello"}]}}""",
            """{"type":"result","session_id":"abc","is_error":false,"result":"Hello"}""");

        Assert.Equal<ChatEvent>(
            [
                new ChatEvent.Session("abc"),
                new ChatEvent.Model("claude-opus-5-5"),
                new ChatEvent.Text("Hel"),
                new ChatEvent.Text("lo"),
                new ChatEvent.Session("abc"),
            ],
            events);
    }

    [Fact]
    public void ClaudeSeparatesTextBlocks()
    {
        var events = ParseAll(
            new ClaudeChatOutputParser(),
            """{"type":"stream_event","event":{"type":"message_start"}}""",
            """{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"One"}}}""",
            """{"type":"stream_event","event":{"type":"message_start"}}""",
            """{"type":"stream_event","event":{"type":"content_block_start","content_block":{"type":"text"}}}""",
            """{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"text_delta","text":"Two"}}}""");

        Assert.Equal("One\n\nTwo", string.Concat(events.OfType<ChatEvent.Text>().Select(t => t.Value)));
    }

    [Fact]
    public void ClaudeWithoutPartialMessagesShowsTheFullText()
    {
        var events = ParseAll(
            new ClaudeChatOutputParser(),
            """{"type":"assistant","message":{"content":[{"type":"text","text":"First"}]}}""",
            """{"type":"assistant","message":{"content":[{"type":"text","text":"Second"}]}}""");

        Assert.Equal<ChatEvent>([new ChatEvent.Text("First"), new ChatEvent.Text("\n\nSecond")], events);
    }

    [Fact]
    public void ClaudeReportsToolCallsAndTheirResults()
    {
        var events = ParseAll(
            new ClaudeChatOutputParser(),
            """{"type":"assistant","message":{"content":[{"type":"tool_use","id":"t1","name":"Read","input":{"file_path":"C:\\Users\\me\\notes.txt"}}]}}""",
            """{"type":"assistant","message":{"content":[{"type":"tool_use","id":"t2","name":"Bash","input":{"command":"git status"}}]}}""",
            """{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"t1","content":"hello"}]}}""",
            """{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"t2","is_error":true,"content":[{"type":"text","text":"a"},{"type":"text","text":"b"}]}]}}""");

        Assert.Equal(new ChatEvent.Activity("Reading notes.txt"), events[0]);
        var read = Assert.IsType<ChatEvent.ToolCall>(events[1]).Call;
        Assert.Equal("t1", read.Id);
        Assert.Equal("Reading notes.txt", read.Summary);
        Assert.Contains("\"file_path\": \"C:\\\\Users\\\\me\\\\notes.txt\"", read.Input);

        Assert.Equal(new ChatEvent.Activity("Using Bash"), events[2]);
        Assert.Equal("git status", Assert.IsType<ChatEvent.ToolCall>(events[3]).Call.Input);

        Assert.Equal(new ChatEvent.ToolResult("t1", "hello", false), events[4]);
        Assert.Equal(new ChatEvent.ToolResult("t2", "a\nb", true), events[5]);
    }

    [Fact]
    public void ClaudeReportsPermissionDenialsOnce()
    {
        var events = new ClaudeChatOutputParser().Parse(
            """
            {"type":"result","session_id":"abc","permission_denials":[
              {"tool_name":"Bash","tool_input":{"command":"git push"}},
              {"tool_name":"Bash","tool_input":{"command":"git push"}},
              {"tool_name":"Edit","tool_input":{"file_path":"C:\\code\\app.cs"}},
              {"tool_name":"WebFetch","tool_input":{"url":"https://example.com/a"}},
              {"tool_name":"Task","tool_input":{}}
            ]}
            """.ReplaceLineEndings(""));

        var requests = Assert.IsType<ChatEvent.PermissionRequests>(events[1]).Requests;
        Assert.Equal(
            [
                new ChatPermissionRequest("Run this command", "git push", "Bash(git push)"),
                new ChatPermissionRequest("Change this file", @"C:\code\app.cs", "Edit(//c/code/app.cs)"),
                new ChatPermissionRequest("Open this web page", "https://example.com/a", "WebFetch(domain:example.com)"),
                new ChatPermissionRequest("Use Task", "", "Task"),
            ],
            requests);
    }

    [Theory]
    [InlineData("/Users/me/a.txt", "//Users/me/a.txt")]
    [InlineData(@"C:\Users\me\a.txt", "//c/Users/me/a.txt")]
    [InlineData("D:/code/a.txt", "//d/code/a.txt")]
    [InlineData("a.txt", null)]
    public void WritesPathsTheWayClaudeCodeRulesDo(string path, string? expected)
    {
        Assert.Equal(expected, ChatPermissionRequest.ClaudePermissionPath(path));
    }

    [Fact]
    public void ClaudeReportsErrorsAndFastModeOff()
    {
        var events = new ClaudeChatOutputParser().Parse(
            """{"type":"result","is_error":true,"result":"Not logged in · Please run /login","fast_mode_state":"off","fast_mode_disabled_reason":"extra_usage_disabled"}""");

        Assert.Equal<ChatEvent>(
            [
                new ChatEvent.FastModeOff("extra_usage_disabled"),
                new ChatEvent.Error("Not logged in · Please run /login"),
            ],
            events);
    }

    [Fact]
    public void ClaudeFallsBackToTheErrorList()
    {
        var events = new ClaudeChatOutputParser().Parse(
            """{"type":"result","is_error":true,"subtype":"error_during_execution","errors":["a","b"]}""");

        Assert.Equal<ChatEvent>([new ChatEvent.Error("a\nb")], events);
    }

    [Fact]
    public void CodexParsesTheThreadMessagesAndCommands()
    {
        var events = ParseAll(
            new CodexChatOutputParser(),
            """{"type":"thread.started","thread_id":"th1"}""",
            """{"type":"item.started","item":{"id":"c1","type":"command_execution","command":"dir"}}""",
            """{"type":"item.completed","item":{"id":"c1","type":"command_execution","aggregated_output":"x","exit_code":1}}""",
            """{"type":"item.completed","item":{"type":"agent_message","text":"One"}}""",
            """{"type":"item.completed","item":{"type":"agent_message","text":"Two"}}""",
            """{"type":"turn.failed","error":{"message":"Boom"}}""",
            """{"type":"error","message":"Bang"}""");

        Assert.Equal<ChatEvent>(
            [
                new ChatEvent.Session("th1"),
                new ChatEvent.Activity("Running dir"),
                new ChatEvent.ToolCall(new ChatToolCall("c1", "Running dir", "dir")),
                new ChatEvent.ToolResult("c1", "x", true),
                new ChatEvent.Text("One"),
                new ChatEvent.Text("\n\nTwo"),
                new ChatEvent.Error("Boom"),
                new ChatEvent.Error("Bang"),
            ],
            events);
    }

    [Fact]
    public void TruncatesLongToolOutput()
    {
        var output = ChatToolCall.Truncated(new string('a', ChatToolCall.MaxOutputLength + 10));
        Assert.Equal(ChatToolCall.MaxOutputLength + 2, output.Length);
        Assert.EndsWith("\n…", output);
    }
}
