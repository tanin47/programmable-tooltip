using Tip.Core;

namespace Tip.Core.Tests;

/// <summary>Runs real provider scripts, written in Python since it's on every CI runner.</summary>
public sealed class TipperTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "tip-tests-" + Guid.NewGuid());
    private readonly MemoryLog _log = new();

    public TipperTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private sealed class MemoryLog : IScriptLog
    {
        public List<string> Lines { get; } = [];

        public void Record(string command, string stdout, string stderr) =>
            Lines.Add($"cmd={command} stdout={stdout} stderr={stderr}");

        public void Info(string message) => Lines.Add(message);

        public void Error(string message) => Lines.Add("ERROR " + message);
    }

    private Tipper MakeTipper(string pythonSource, TimeSpan? timeout = null)
    {
        File.WriteAllText(Path.Combine(_folder, "provider.py"), pythonSource);
        return new Tipper(new ProviderLocator(_folder, new SystemCommandLookup()), _log, timeout);
    }

    private static readonly string[] Args = ["it’s 🎉", "--bundle-identifier", "notepad.exe"];

    [Fact]
    public async Task ReturnsTheScriptsItemsAndPassesTheArguments()
    {
        var tipper = MakeTipper("""
            import json, sys
            print(json.dumps([{"type": "text", "value": "|".join(sys.argv[1:])}]))
            """);

        var tips = await tipper.MakeTipsAsync(Args, continuous: false);

        Assert.Equal("it’s 🎉|--bundle-identifier|notepad.exe", Assert.Single(tips).Value);
    }

    [Fact]
    public async Task SaysNoTipsWithoutAScript()
    {
        var tipper = new Tipper(new ProviderLocator(_folder, new SystemCommandLookup()), _log);

        var tip = Assert.Single(await tipper.MakeTipsAsync(Args, continuous: false));

        Assert.Equal(TipType.SpecialNotice, tip.Type);
        Assert.Equal(NoticeAction.OpenBuiltInTipsSettings, tip.Notice);
    }

    [Fact]
    public async Task SendsAScriptThatCannotRunToTheProgrammableTipsSettings()
    {
        File.WriteAllText(Path.Combine(_folder, "provider.cmd"), "@echo []");
        var tipper = new Tipper(new ProviderLocator(_folder, new SystemCommandLookup()), _log);

        var tip = Assert.Single(await tipper.MakeTipsAsync(Args, continuous: false));

        Assert.Equal(NoticeAction.OpenProgrammableTipsSettings, tip.Notice);
        Assert.Contains("Batch files", tip.Label);
    }

    [Fact]
    public async Task ReturnsNothingForAnEmptyContinuousRun()
    {
        var tipper = MakeTipper("print('[]')");

        Assert.Empty(await tipper.MakeTipsAsync(["--next"], continuous: true));
    }

    [Theory]
    [InlineData("print('[{\"type\": \"text\",}]')", "Malformed JSON")]
    [InlineData("import sys; sys.exit(2)", "exit status 2")]
    [InlineData("pass", "printed nothing")]
    public async Task TurnsFailuresIntoANotice(string source, string expected)
    {
        var tipper = MakeTipper(source);

        var tip = Assert.Single(await tipper.MakeTipsAsync(Args, continuous: false));

        Assert.Equal(TipType.SpecialNotice, tip.Type);
        Assert.Equal(NoticeAction.OpenLog, tip.Notice);
        Assert.Contains(expected, tip.Label);
    }

    [Fact]
    public async Task TimesOut()
    {
        var tipper = MakeTipper("import time; time.sleep(30)", TimeSpan.FromSeconds(1));

        var tip = Assert.Single(await tipper.MakeTipsAsync(Args, continuous: false));

        Assert.Contains("didn't finish", tip.Label);
    }

    [Fact]
    public async Task LogsStderr()
    {
        var tipper = MakeTipper("import sys; print('debugging', file=sys.stderr); print('[]')");

        await tipper.MakeTipsAsync(Args, continuous: false);

        Assert.Contains(_log.Lines, line => line.Contains("stderr=debugging"));
    }

    [Fact]
    public async Task ShowsAiChatItems()
    {
        var tipper = MakeTipper("""
            import json
            print(json.dumps([
                {"type": "ai_chat", "label": "Chat", "agent": "claude", "value": "hi"},
                {"type": "text", "value": "a"},
            ]))
            """);

        var tips = await tipper.MakeTipsAsync(Args, continuous: false);

        Assert.Equal([TipType.AiChat, TipType.Text], tips.Select(t => t.Type));
    }

    private Tipper MakeTipperWithBuiltIns(string pythonSource, params BuiltInTip[] builtIns)
    {
        File.WriteAllText(Path.Combine(_folder, "provider.py"), pythonSource);
        var store = new BuiltInTipStore(Path.Combine(_folder, "built-in-tips.json"), _log);
        foreach (var tip in store.Tips)
        {
            store.Save(tip with { Enabled = false });
        }

        foreach (var tip in builtIns)
        {
            store.Save(tip with { Enabled = true });
        }

        var lookup = new SystemCommandLookup();
        return new Tipper(
            new ProviderLocator(_folder, lookup),
            _log,
            builtIn: new BuiltInTipper(store, lookup, _log));
    }

    [Fact]
    public async Task PutsTheBuiltInTipsBeforeTheScriptsTips()
    {
        var tipper = MakeTipperWithBuiltIns(
            """print('[{"type": "text", "value": "from the script"}]')""",
            BuiltInTip.Defaults.Single(t => t.Id == BuiltInTip.TextLengthId));

        var labels = (await tipper.MakeTipsAsync(Args, continuous: false)).Select(t => t.Label);

        Assert.Equal(["Text length: 6", "from the script"], labels);
    }

    [Fact]
    public async Task LeavesTheBuiltInTipsOutOfAnExecuteItemsRun()
    {
        var tipper = MakeTipperWithBuiltIns(
            "print('[]')",
            BuiltInTip.Defaults.Single(t => t.Id == BuiltInTip.TextLengthId));

        Assert.Empty(await tipper.MakeTipsAsync(["--next", "x"], continuous: true));
    }

    [Fact]
    public async Task ShowsOnlyTheScriptsNoticeWhenItFails()
    {
        var tipper = MakeTipperWithBuiltIns(
            "import sys; sys.exit(1)",
            BuiltInTip.Defaults.Single(t => t.Id == BuiltInTip.TextLengthId));

        var tip = Assert.Single(await tipper.MakeTipsAsync(Args, continuous: false));

        Assert.Equal(TipType.SpecialNotice, tip.Type);
    }

    [Fact]
    public async Task DoesNotRunTheScriptForABuiltInExecuteItem()
    {
        // The script would fail the test if it ran.
        var tipper = MakeTipperWithBuiltIns("import sys; sys.exit(1)");

        var tip = Assert.Single(await tipper.MakeTipsAsync(
            [BuiltInTipper.ExecuteArgument, "deleted-tip", "x"],
            continuous: true));

        Assert.Contains("no longer exists", tip.Label);
    }
}
