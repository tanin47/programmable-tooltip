using Tip.Core;

namespace Tip.Core.Tests;

public class ShortcutTests
{
    [Fact]
    public void DefaultIsCtrlShift7() => Assert.Equal("Ctrl+Shift+7", Shortcut.Default.ToString());

    [Theory]
    [InlineData("Ctrl+Shift+7", "Ctrl+Shift+7")]
    [InlineData("shift + ctrl + t", "Ctrl+Shift+T")]
    [InlineData("Win+Alt+Space", "Alt+Win+Space")]
    [InlineData("Ctrl+F12", "Ctrl+F12")]
    [InlineData("F13", "F13")]
    [InlineData("ctrl+pageup", "Ctrl+PageUp")]
    public void ParsesAndWritesTheSameWay(string text, string expected)
    {
        Assert.True(Shortcut.TryParse(text, out var shortcut));
        Assert.Equal(expected, shortcut.ToString());
        Assert.True(Shortcut.TryParse(shortcut.ToString(), out var again));
        Assert.Equal(shortcut, again);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Ctrl+7")]
    [InlineData("Hyper+7")]
    [InlineData("Ctrl+Shift")]
    [InlineData("Ctrl+Escape")]
    [InlineData("Ctrl+77")]
    public void RejectsWhatIsNotAShortcut(string? text) => Assert.False(Shortcut.TryParse(text, out _));

    [Theory]
    [InlineData("Ctrl+Shift+7", true)]
    [InlineData("Alt+T", true)]
    [InlineData("Win+Q", true)]
    [InlineData("F13", true)]
    [InlineData("Shift+F24", true)]
    [InlineData("7", false)]
    [InlineData("Shift+T", false)]
    [InlineData("F5", false)]
    [InlineData("Shift+F12", false)]
    public void NeedsAModifierUnlessItsASpareFunctionKey(string text, bool usable)
    {
        Assert.True(Shortcut.TryParse(text, out var shortcut));
        Assert.Equal(usable, shortcut.Problem is null);
    }

    [Fact]
    public void RejectsAnUnknownKey() => Assert.NotNull(new Shortcut(ShortcutModifiers.Ctrl, "Escape").Problem);
}
