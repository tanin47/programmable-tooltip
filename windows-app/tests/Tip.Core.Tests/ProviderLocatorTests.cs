using Tip.Core;

namespace Tip.Core.Tests;

public class ProviderLocatorTests
{
    private const string Folder = "/home/me/.programmable-tooltip";

    private sealed class FakeLookup : ICommandLookup
    {
        public Dictionary<string, string> Files { get; } = [];

        public Dictionary<string, string> Programs { get; } = [];

        public bool FileExists(string path) => Files.ContainsKey(path);

        public string? ReadFirstLine(string path) =>
            Files.TryGetValue(path, out var content) ? content.Split('\n')[0] : null;

        public string? FindOnPath(string name) => Programs.GetValueOrDefault(name);
    }

    private static string InFolder(string name) => Path.Combine(Folder, name);

    private static readonly string[] Args = ["hello world", "--bundle-identifier", "chrome.exe"];

    [Fact]
    public void NotFoundWithoutAScript()
    {
        var locator = new ProviderLocator(Folder, new FakeLookup());
        Assert.IsType<ProviderResolution.NotFound>(locator.Resolve(Args));
    }

    [Fact]
    public void RunsAnExeDirectly()
    {
        var lookup = new FakeLookup();
        lookup.Files[InFolder("provider.exe")] = "";

        var runnable = Assert.IsType<ProviderResolution.Runnable>(new ProviderLocator(Folder, lookup).Resolve(Args));

        Assert.Equal(InFolder("provider.exe"), runnable.Command.FileName);
        Assert.Equal(Args, runnable.Command.Arguments);
    }

    [Fact]
    public void PrefersPowerShell7ForPs1()
    {
        var lookup = new FakeLookup();
        lookup.Files[InFolder("provider.ps1")] = "";
        lookup.Programs["pwsh"] = @"C:\pwsh\pwsh.exe";
        lookup.Programs["powershell"] = @"C:\Windows\powershell.exe";

        var runnable = Assert.IsType<ProviderResolution.Runnable>(new ProviderLocator(Folder, lookup).Resolve(Args));

        Assert.Equal(@"C:\pwsh\pwsh.exe", runnable.Command.FileName);
        Assert.Equal(
            ["-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File",
                InFolder("provider.ps1"), .. Args],
            runnable.Command.Arguments);
    }

    [Fact]
    public void FallsBackToWindowsPowerShell()
    {
        var lookup = new FakeLookup();
        lookup.Files[InFolder("provider.ps1")] = "";
        lookup.Programs["powershell"] = @"C:\Windows\powershell.exe";

        var runnable = Assert.IsType<ProviderResolution.Runnable>(new ProviderLocator(Folder, lookup).Resolve(Args));

        Assert.Equal(@"C:\Windows\powershell.exe", runnable.Command.FileName);
    }

    [Fact]
    public void PrefersThePyLauncherForPython()
    {
        var lookup = new FakeLookup();
        lookup.Files[InFolder("provider.py")] = "";
        lookup.Programs["py"] = @"C:\Windows\py.exe";
        lookup.Programs["python"] = @"C:\WindowsApps\python.exe";

        var runnable = Assert.IsType<ProviderResolution.Runnable>(new ProviderLocator(Folder, lookup).Resolve(Args));

        Assert.Equal(@"C:\Windows\py.exe", runnable.Command.FileName);
        Assert.Equal(["-3", InFolder("provider.py"), .. Args], runnable.Command.Arguments);
        Assert.Equal("1", runnable.Command.Environment!["PYTHONUTF8"]);
    }

    [Fact]
    public void ReadsTheInterpreterFromTheShebangOfAMacScript()
    {
        var lookup = new FakeLookup();
        lookup.Files[InFolder("provider.script")] = "#!/usr/bin/env ruby\nputs '[]'";
        lookup.Programs["ruby"] = @"C:\Ruby\bin\ruby.exe";

        var runnable = Assert.IsType<ProviderResolution.Runnable>(new ProviderLocator(Folder, lookup).Resolve(Args));

        Assert.Equal(@"C:\Ruby\bin\ruby.exe", runnable.Command.FileName);
        Assert.Equal([InFolder("provider.script"), .. Args], runnable.Command.Arguments);
    }

    [Fact]
    public void ShebangForPythonUsesThePyLauncher()
    {
        var lookup = new FakeLookup();
        lookup.Files[InFolder("provider.script")] = "#!/usr/bin/env -S python3 -u";
        lookup.Programs["py"] = @"C:\Windows\py.exe";

        var runnable = Assert.IsType<ProviderResolution.Runnable>(new ProviderLocator(Folder, lookup).Resolve(Args));

        Assert.Equal(@"C:\Windows\py.exe", runnable.Command.FileName);
        Assert.Equal(["-3", "-u", InFolder("provider.script"), .. Args], runnable.Command.Arguments);
    }

    [Theory]
    [InlineData("#!/usr/bin/env ruby", "ruby", new string[0])]
    [InlineData("#!/usr/bin/python3 -u", "python3", new[] { "-u" })]
    [InlineData("#! /bin/bash", "bash", new string[0])]
    [InlineData("#!/usr/bin/env -S node --no-warnings", "node", new[] { "--no-warnings" })]
    [InlineData(@"#!C:\Ruby\bin\ruby.exe", "ruby", new string[0])]
    public void ParsesShebangs(string line, string name, string[] arguments)
    {
        var lookup = new FakeLookup();
        lookup.Files["script"] = line;

        var interpreter = new ProviderLocator(Folder, lookup).ReadShebang("script");

        Assert.NotNull(interpreter);
        Assert.Equal(name, interpreter.Name);
        Assert.Equal(arguments, interpreter.Arguments);
    }

    [Fact]
    public void ExplainsAScriptWithoutAShebang()
    {
        var lookup = new FakeLookup();
        lookup.Files[InFolder("provider.script")] = "puts '[]'";

        var unrunnable = Assert.IsType<ProviderResolution.Unrunnable>(new ProviderLocator(Folder, lookup).Resolve(Args));

        Assert.Contains("#!", unrunnable.Reason);
    }

    [Fact]
    public void ExplainsAMissingInterpreter()
    {
        var lookup = new FakeLookup();
        lookup.Files[InFolder("provider.rb")] = "";

        var unrunnable = Assert.IsType<ProviderResolution.Unrunnable>(new ProviderLocator(Folder, lookup).Resolve(Args));

        Assert.Contains("ruby", unrunnable.Reason);
    }

    [Fact]
    public void RefusesBatchFiles()
    {
        var lookup = new FakeLookup();
        lookup.Files[InFolder("provider.cmd")] = "";

        var unrunnable = Assert.IsType<ProviderResolution.Unrunnable>(new ProviderLocator(Folder, lookup).Resolve(Args));

        Assert.Contains("Batch files", unrunnable.Reason);
    }

    [Fact]
    public void PicksTheFirstScriptInOrder()
    {
        var lookup = new FakeLookup();
        lookup.Files[InFolder("provider.py")] = "";
        lookup.Files[InFolder("provider.ps1")] = "";
        lookup.Programs["powershell"] = "powershell.exe";
        lookup.Programs["py"] = "py.exe";

        var runnable = Assert.IsType<ProviderResolution.Runnable>(new ProviderLocator(Folder, lookup).Resolve(Args));

        Assert.Equal(InFolder("provider.ps1"), runnable.ScriptPath);
    }
}
