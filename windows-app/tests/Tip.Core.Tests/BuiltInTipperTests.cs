using System.Globalization;
using Tip.Core;

namespace Tip.Core.Tests;

public sealed class BuiltInTipperTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "tip-built-in-tipper-" + Guid.NewGuid());
    private readonly TestLog _log = new();
    private readonly BuiltInTipStore _store;

    /// <summary>A fixed zone and culture, so the expected times don't depend on the machine.</summary>
    private static readonly TimeZoneInfo Bangkok =
        TimeZoneInfo.CreateCustomTimeZone("Test/Bangkok", TimeSpan.FromHours(7), "Bangkok", "Bangkok");

    public BuiltInTipperTests()
    {
        Directory.CreateDirectory(_folder);
        _store = new BuiltInTipStore(Path.Combine(_folder, "built-in-tips.json"), _log);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private BuiltInTipper MakeTipper() =>
        new(_store, new SystemCommandLookup(), _log, Bangkok, CultureInfo.InvariantCulture);

    /// <summary>Only the given tips, enabled.</summary>
    private void Use(params BuiltInTip[] tips)
    {
        foreach (var tip in _store.Tips)
        {
            _store.Save(tip with { Enabled = false });
        }

        foreach (var tip in tips)
        {
            _store.Save(tip with { Enabled = true });
        }
    }

    private static BuiltInTip Default(string id) => BuiltInTip.Defaults.Single(t => t.Id == id);

    [Fact]
    public void DefaultsShowTimestampSearchAndLengthForANumber()
    {
        var labels = MakeTipper().MakeTips("1577733633").Select(t => t.Label).ToList();

        Assert.Equal(
            [
                "Monday, 30 December 2019 19:20:33 UTC",
                "Tuesday, 31 December 2019 02:20:33 (UTC+07:00)",
                "Search in Google",
                "Text length: 10",
            ],
            labels);
    }

    [Theory]
    [InlineData("1577733633000")] // Milliseconds
    [InlineData("1,577,733,633")]
    [InlineData(" 1577733633\n")]
    public void ConvertsTimestampsInOtherForms(string input)
    {
        Use(Default(BuiltInTip.UnixTimestampId));

        var tips = MakeTipper().MakeTips(input);

        Assert.Equal("Monday, 30 December 2019 19:20:33 UTC", tips[0].Label);
        Assert.Equal(tips[0].Label, tips[0].Value);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("12abc")]
    [InlineData("99999999999999999999999")]
    public void IgnoresWhatIsNotATimestamp(string input)
    {
        Use(Default(BuiltInTip.UnixTimestampId));

        Assert.Empty(MakeTipper().MakeTips(input));
    }

    [Fact]
    public void CountsCharactersAsPeopleDo()
    {
        Use(Default(BuiltInTip.TextLengthId));

        var tip = Assert.Single(MakeTipper().MakeTips("café 👍🏽"));

        Assert.Equal("Text length: 6", tip.Label);
        Assert.Equal("6", tip.Value);
    }

    [Fact]
    public void EncodesTheSelectionInAUrl()
    {
        Use(BuiltInTip.New(BuiltInTipKind.Url) with
        {
            Command = "https://example.com/search?q={input}&lang=en",
            Label = "Search {input} at {output}",
        });

        var tip = Assert.Single(MakeTipper().MakeTips("a&b=c d/é"));

        Assert.Equal(TipType.Url, tip.Type);
        Assert.Equal("https://example.com/search?q=a%26b%3Dc%20d%2F%C3%A9&lang=en", tip.Value);
        Assert.Equal($"Search a&b=c d/é at {tip.Value}", tip.Label);
    }

    [Theory]
    [InlineData(MatchKind.Every, null, "anything", true)]
    [InlineData(MatchKind.StartsWith, "proj-", "PROJ-123", true)]
    [InlineData(MatchKind.StartsWith, "proj-", "my PROJ-123", false)]
    [InlineData(MatchKind.Contains, "error", "an error here", true)]
    [InlineData(MatchKind.Contains, "error", "an ERROR here", false)]
    [InlineData(MatchKind.Regex, @"\d{3}", "abc 123", true)]
    [InlineData(MatchKind.Regex, @"^\d{3}$", "abc 123", false)]
    [InlineData(MatchKind.Regex, "(unclosed", "(unclosed", false)]
    public void MatchesTheRule(MatchKind kind, string? value, string input, bool matches)
    {
        Use(BuiltInTip.New(BuiltInTipKind.Url) with { Match = new TipMatch(kind, value) });

        Assert.Equal(matches, MakeTipper().MakeTips(input).Count == 1);
    }

    [Fact]
    public void ExplainsAnInvalidRegex()
    {
        Assert.NotNull(new TipMatch(MatchKind.Regex, "(unclosed").Problem);
        Assert.Null(new TipMatch(MatchKind.Regex, "ok+").Problem);
        Assert.Null(new TipMatch(MatchKind.Contains, "(").Problem);
    }

    [Fact]
    public void LeavesOutDisabledTips()
    {
        Use();

        Assert.Empty(MakeTipper().MakeTips("1577733633"));
    }

    [Fact]
    public void OffersAnExecuteItemWithTheTipAndTheText()
    {
        var tip = BuiltInTip.New(BuiltInTipKind.Execute) with { Name = "Ping {input}" };
        Use(tip);

        var item = Assert.Single(MakeTipper().MakeTips(" example.com "));

        Assert.Equal(TipType.Execute, item.Type);
        Assert.Equal("Ping example.com", item.Label);
        Assert.Equal([BuiltInTipper.ExecuteArgument, tip.Id, "example.com"], item.Args);
        Assert.True(BuiltInTipper.IsExecuteRun(item.Args!));
    }

    [Fact]
    public void NeverPutsTheSelectedTextIntoTheCommand()
    {
        var command = BuiltInTipper.MakeCommand("pwsh", "Write-Output \"{input}\"", "\"; Remove-Item ~");

        var script = DecodeScript(command);
        Assert.EndsWith("Write-Output \"$env:TIP_INPUT\"", script);
        Assert.DoesNotContain("Remove-Item", script);
        Assert.Equal("\"; Remove-Item ~", command.Environment![BuiltInTipper.InputVariable]);
    }

    private static string DecodeScript(ScriptCommand command)
    {
        var index = command.Arguments.ToList().IndexOf("-EncodedCommand");
        return System.Text.Encoding.Unicode.GetString(Convert.FromBase64String(command.Arguments[index + 1]));
    }

    // The tests below run PowerShell. They pass without running where there's none, as in ExampleProviderTests.
    private static bool HasPowerShell => ProviderLocator.FindPowerShell(new SystemCommandLookup()) is not null;

    private async Task<IReadOnlyList<TipItem>> Run(string command, string input)
    {
        var tip = BuiltInTip.New(BuiltInTipKind.Execute) with { Command = command };
        Use(tip);
        return await MakeTipper().RunExecuteAsync(
            [BuiltInTipper.ExecuteArgument, tip.Id, input],
            TimeSpan.FromSeconds(60),
            CancellationToken.None);
    }

    [Fact]
    public async Task RunsTheCommandWithTheTextAsAValue()
    {
        if (!HasPowerShell) return;

        var tip = Assert.Single(await Run("Write-Output \"[{input}]\"", "\"; Write-Output pwned; \" it’s 🎉"));

        Assert.Equal(TipType.Text, tip.Type);
        Assert.Equal("[\"; Write-Output pwned; \" it’s 🎉]", tip.Value);
    }

    [Fact]
    public async Task ShowsEmptyOutput()
    {
        if (!HasPowerShell) return;

        var tip = Assert.Single(await Run("$null", "x"));

        Assert.Equal("<empty>", tip.Label);
    }

    [Fact]
    public async Task ShortensALongOutput()
    {
        if (!HasPowerShell) return;

        var tip = Assert.Single(await Run("'a' * 500", "x"));

        Assert.Equal(200, tip.Label.Length);
        Assert.EndsWith("...", tip.Label);
        Assert.Equal(500, tip.Value!.Length);
    }

    [Fact]
    public async Task ReportsAFailure()
    {
        if (!HasPowerShell) return;

        var tip = Assert.Single(await Run("Write-Error 'nope'; exit 3", "x"));

        Assert.Equal(TipType.SpecialNotice, tip.Type);
        Assert.Contains("exit status 3", tip.Label);
    }

    [Fact]
    public async Task ReportsADeletedTip()
    {
        var tips = await MakeTipper().RunExecuteAsync(
            [BuiltInTipper.ExecuteArgument, "gone", "x"],
            TimeSpan.FromSeconds(5),
            CancellationToken.None);

        Assert.Equal(TipType.SpecialNotice, Assert.Single(tips).Type);
    }

    [Fact]
    public void AnAiChatTipOpensAChatWithThePrompt()
    {
        Use(BuiltInTip.New(BuiltInTipKind.AiChat) with
        {
            Name = "Explain {input}",
            Command = "Explain this: {input}",
            Folder = "~/code",
            Model = "opus",
            Fast = true,
            PermissionMode = "acceptEdits",
        });

        var tip = Assert.Single(MakeTipper().MakeTips("  \"quoted\" & stuff \n"));

        Assert.Equal(TipType.AiChat, tip.Type);
        Assert.Equal("Explain \"quoted\" & stuff", tip.Label);
        Assert.Equal("Explain this: \"quoted\" & stuff", tip.Value);
        Assert.Equal("claude", tip.Agent);
        Assert.Equal("~/code", tip.Folder);
        Assert.Equal("opus", tip.Model);
        Assert.True(tip.Fast);
        Assert.Equal("acceptEdits", tip.PermissionMode);
    }

    [Fact]
    public void AnAiChatTipLeavesOutWhatItDoesntSet()
    {
        Use(BuiltInTip.New(BuiltInTipKind.AiChat) with { Agent = "codex", Folder = "", Model = "" });

        var tip = Assert.Single(MakeTipper().MakeTips("hello"));

        Assert.Equal("codex", tip.Agent);
        Assert.Null(tip.Folder);
        Assert.Null(tip.Model);
        Assert.False(tip.Fast);
        Assert.EndsWith("\n\nhello", tip.Value);
    }
}
