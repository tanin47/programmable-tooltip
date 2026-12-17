using Tip.Core;

namespace Tip.Core.Tests;

public class TipParserTests
{
    [Fact]
    public void ParsesEveryItemType()
    {
        var tips = TipParser.Parse("""
            [
              {"type": "text", "value": "Some text"},
              {"type": "url", "label": "Go to JIRA", "value": "https://jira/JIRA-1", "autoExecuteIfFirst": true},
              {"type": "execute", "label": "Run", "args": ["--execute", "x"]},
              {"type": "ai_chat", "label": "Revise", "agent": "claude", "model": "opus", "fast": true, "value": "hi"}
            ]
            """);

        Assert.Equal(4, tips.Count);

        Assert.Equal(TipType.Text, tips[0].Type);
        Assert.Equal("Some text", tips[0].Label);
        Assert.Null(tips[0].RawLabel);

        Assert.Equal(TipType.Url, tips[1].Type);
        Assert.Equal("Go to JIRA", tips[1].Label);
        Assert.True(tips[1].AutoExecuteIfFirst);

        Assert.Equal(TipType.Execute, tips[2].Type);
        Assert.Equal(["--execute", "x"], tips[2].Args);

        Assert.Equal(TipType.AiChat, tips[3].Type);
        Assert.Equal("claude", tips[3].Agent);
        Assert.Equal("opus", tips[3].Model);
        Assert.True(tips[3].Fast);
    }

    [Fact]
    public void ParsesEmptyArray() => Assert.Empty(TipParser.Parse("[]"));

    [Fact]
    public void IgnoresUnknownFields()
    {
        var tips = TipParser.Parse("""[{"type": "text", "value": "a", "color": "red"}]""");
        Assert.Single(tips);
    }

    [Fact]
    public void KeepsNonAsciiText()
    {
        var tips = TipParser.Parse("""[{"type": "text", "value": "it’s — done… 🎉"}]""");
        Assert.Equal("it’s — done… 🎉", tips[0].Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""[{"type": "text", "value": "a"},]""")]
    [InlineData("""{"type": "text", "value": "a"}""")]
    [InlineData("""["text"]""")]
    [InlineData("""[{"value": "a"}]""")]
    [InlineData("""[{"type": "unknown", "value": "a"}]""")]
    [InlineData("""[{"type": "text", "value": 1}]""")]
    [InlineData("""[{"type": "execute", "label": "a", "args": "--x"}]""")]
    [InlineData("""[{"type": "execute", "label": "a", "args": [1]}]""")]
    [InlineData("""[{"type": "url", "label": "a", "value": "b", "autoExecuteIfFirst": "yes"}]""")]
    public void RejectsMalformedOutput(string json) =>
        Assert.Throws<MalformedOutputException>(() => TipParser.Parse(json));
}
