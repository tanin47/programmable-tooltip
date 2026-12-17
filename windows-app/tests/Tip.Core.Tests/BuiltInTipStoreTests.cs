using Tip.Core;

namespace Tip.Core.Tests;

public sealed class BuiltInTipStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "tip-built-in-" + Guid.NewGuid());
    private readonly TestLog _log = new();

    public BuiltInTipStoreTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string FilePath => Path.Combine(_folder, "built-in-tips.json");

    private BuiltInTipStore MakeStore() => new(FilePath, _log);

    [Fact]
    public void StartsWithTheDefaultsAndSavesThem()
    {
        var store = MakeStore();

        Assert.Equal(BuiltInTip.Defaults, store.Tips);
        Assert.True(File.Exists(FilePath));
        Assert.Equal(BuiltInTip.Defaults, MakeStore().Tips);
    }

    [Fact]
    public void WritesReadableJson()
    {
        MakeStore();
        var json = File.ReadAllText(FilePath);

        Assert.Contains("\"kind\": \"url\"", json);
        Assert.Contains("\"command\": \"https://www.google.com/search?q={input}\"", json);
        Assert.Contains("\"kind\": \"regex\"", json);
        Assert.DoesNotContain("isPredefined", json);
    }

    [Fact]
    public void AddsChangesAndDeletesTips()
    {
        var store = MakeStore();
        var changes = 0;
        store.Changed += (_, _) => changes++;

        var tip = BuiltInTip.New(BuiltInTipKind.Url) with { Name = "JIRA", Match = new TipMatch(MatchKind.StartsWith, "PROJ-") };
        store.Save(tip);
        store.Save(tip with { Enabled = false });

        var reloaded = MakeStore().Tips;
        Assert.Equal(BuiltInTip.Defaults.Count + 1, reloaded.Count);
        Assert.Equal(tip with { Enabled = false }, reloaded[^1]);

        store.Delete(tip.Id);
        Assert.Equal(BuiltInTip.Defaults, MakeStore().Tips);
        Assert.Equal(3, changes);
    }

    [Fact]
    public void KeepsThePredefinedTips()
    {
        var store = MakeStore();

        store.Delete(BuiltInTip.TextLengthId);

        Assert.Contains(store.Tips, t => t.Id == BuiltInTip.TextLengthId);
    }

    [Fact]
    public void PutsBackPredefinedTipsMissingFromTheFile()
    {
        File.WriteAllText(FilePath, """{"version": 1, "tips": []}""");

        var ids = MakeStore().Tips.Select(t => t.Id).ToList();

        Assert.Equal([BuiltInTip.UnixTimestampId, BuiltInTip.TextLengthId], ids);
    }

    [Fact]
    public void KeepsABrokenFileAndStartsOver()
    {
        File.WriteAllText(FilePath, "{ not json");

        var store = MakeStore();

        Assert.Equal(BuiltInTip.Defaults, store.Tips);
        var backup = Assert.Single(Directory.GetFiles(_folder, "built-in-tips.json.broken-*"));
        Assert.Equal("{ not json", File.ReadAllText(backup));
        Assert.NotEmpty(_log.Errors);
    }

    [Fact]
    public void IgnoresATextTipThatIsNotPredefined()
    {
        File.WriteAllText(FilePath, """
            {"tips": [{"id": "mine", "name": "Mine", "kind": "text", "label": "x"}]}
            """);

        Assert.DoesNotContain(MakeStore().Tips, t => t.Id == "mine");
    }

    [Fact]
    public void SavesAiChatTips()
    {
        var tip = BuiltInTip.New(BuiltInTipKind.AiChat) with
        {
            Folder = @"C:\code",
            Model = "opus",
            Fast = true,
            PermissionMode = "plan",
        };
        MakeStore().Save(tip);

        Assert.Equal(tip, MakeStore().Tips.Single(t => t.Id == tip.Id));
        var json = File.ReadAllText(FilePath);
        Assert.Contains("\"kind\": \"aiChat\"", json);
        Assert.Contains("\"agent\": \"claude\"", json);

        // Other tips don't get the chat fields.
        Assert.DoesNotContain("\"fast\": false", json);
    }
}
