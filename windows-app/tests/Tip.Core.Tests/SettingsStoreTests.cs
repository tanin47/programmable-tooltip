using Tip.Core;

namespace Tip.Core.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "tip-settings-" + Guid.NewGuid());
    private readonly List<string> _errors = [];

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private string SettingsPath => Path.Combine(_folder, "settings.json");

    private SettingsStore MakeStore() => new(SettingsPath, new ErrorLog(_errors));

    private sealed class ErrorLog(List<string> errors) : IScriptLog
    {
        public void Record(string command, string stdout, string stderr)
        {
        }

        public void Info(string message)
        {
        }

        public void Error(string message) => errors.Add(message);
    }

    [Fact]
    public void UsesTheDefaultsWithoutAFile()
    {
        var store = MakeStore();

        Assert.False(store.Exists);
        Assert.Equal(Shortcut.Default, store.Load().Shortcut);
    }

    [Fact]
    public void SavesAndLoadsTheShortcut()
    {
        var store = MakeStore();
        Assert.True(Shortcut.TryParse("Alt+Win+T", out var shortcut));

        store.Save(new AppSettings { Shortcut = shortcut });

        Assert.True(store.Exists);
        Assert.Equal(shortcut, MakeStore().Load().Shortcut);
        Assert.Contains("\"shortcut\": \"Alt+Win+T\"", File.ReadAllText(SettingsPath));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"shortcut": "Hyper+7"}""")]
    [InlineData("""{"shortcut": "Shift+T"}""")]
    [InlineData("""{"shortcut": 7}""")]
    public void FallsBackToTheDefaultForABrokenFile(string content)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(SettingsPath, content);

        Assert.Equal(Shortcut.Default, MakeStore().Load().Shortcut);
        Assert.NotEmpty(_errors);
    }

    [Fact]
    public void IgnoresUnknownFields()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(SettingsPath, """{"shortcut": "Ctrl+Alt+T", "theme": "dark"}""");

        Assert.Equal("Ctrl+Alt+T", MakeStore().Load().Shortcut.ToString());
        Assert.Empty(_errors);
    }
}
