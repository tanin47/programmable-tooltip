using Tip.Core;

namespace Tip.Core.Tests;

public class TipActionsTests
{
    [Theory]
    [InlineData("https://google.com/search?q=a", true)]
    [InlineData("http://localhost:8080", true)]
    [InlineData("idea://open?file=a.kt", true)]
    [InlineData("mailto:someone@example.com", true)]
    [InlineData(@"C:\Windows\System32\calc.exe", false)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData(@"\\server\share\run.exe", false)]
    [InlineData("calc.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OnlyOpensUrls(string? value, bool expected) => Assert.Equal(expected, TipActions.IsOpenableUrl(value));

    [Fact]
    public void AutoExecutesOnlyTheFirstUrlOrExecuteItem()
    {
        var url = new TipItem { Type = TipType.Url, Value = "https://a", AutoExecuteIfFirst = true };
        var text = new TipItem { Type = TipType.Text, Value = "a", AutoExecuteIfFirst = true };
        var plain = new TipItem { Type = TipType.Url, Value = "https://a" };

        Assert.Same(url, TipActions.AutoExecuteCandidate([url, text]));
        Assert.Null(TipActions.AutoExecuteCandidate([text, url]));
        Assert.Null(TipActions.AutoExecuteCandidate([plain]));
        Assert.Null(TipActions.AutoExecuteCandidate([]));
    }

    [Fact]
    public void PassesTheAppAsTheBundleIdentifier() =>
        Assert.Equal(["hi", "--bundle-identifier", "chrome.exe"], TipActions.InitialArgs("hi", "chrome.exe"));
}
