using Tip.Core;

namespace Tip.Core.Tests;

/// <summary>
/// Runs the example script that the app installs, scripts/provider.ps1. It needs PowerShell, which every Windows has;
/// elsewhere the tests pass without running unless pwsh is on the PATH.
/// </summary>
public sealed class ExampleProviderTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "tip-example-" + Guid.NewGuid());
    private readonly Tipper? _tipper;

    public ExampleProviderTests()
    {
        var lookup = new SystemCommandLookup();
        if (lookup.FindOnPath("pwsh") is null && lookup.FindOnPath("powershell") is null)
        {
            return;
        }

        Directory.CreateDirectory(_folder);
        File.Copy(FindExample(), Path.Combine(_folder, "provider.ps1"));
        _tipper = new Tipper(new ProviderLocator(_folder, lookup), new NullLog(), TimeSpan.FromSeconds(60));
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static string FindExample()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "scripts", "provider.ps1");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("scripts/provider.ps1 not found above " + AppContext.BaseDirectory);
    }

    private sealed class NullLog : IScriptLog
    {
        public void Record(string command, string stdout, string stderr)
        {
        }

        public void Info(string message)
        {
        }

        public void Error(string message)
        {
        }
    }

    private async Task<IReadOnlyList<TipItem>> Tips(params string[] args) =>
        await _tipper!.MakeTipsAsync(args, continuous: args[0].StartsWith("--", StringComparison.Ordinal));

    [Fact]
    public async Task ConvertsATimestamp()
    {
        if (_tipper is null) return;

        var tips = await Tips("1577733633", "--bundle-identifier", "chrome.exe");

        Assert.Equal("30 Dec 2019 19:20:33.000 UTC", tips[0].Value);
    }

    [Fact]
    public async Task KeepsNonAsciiTextIntact()
    {
        if (_tipper is null) return;

        var tips = await Tips("it’s — done 🎉", "--bundle-identifier", "");

        var search = Assert.Single(tips, t => t.Type == TipType.Url);
        Assert.Equal("https://google.com/search?q=it%E2%80%99s%20%E2%80%94%20done%20%F0%9F%8E%89", search.Value);
    }

    [Fact]
    public async Task CountsWordsInTheSecondRunOfAnExecuteItem()
    {
        if (_tipper is null) return;

        var tips = await Tips("hello  big world", "--bundle-identifier", "notepad.exe");
        var execute = Assert.Single(tips, t => t.Type == TipType.Execute);

        var result = await Tips([.. execute.Args!]);

        Assert.Equal("3 words", Assert.Single(result).Label);
    }
}
