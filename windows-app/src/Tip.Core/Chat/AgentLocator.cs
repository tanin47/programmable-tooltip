using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tip.Core.Chat;

/// <summary>How to run an installed agent: a program and the arguments that go before the agent's own.</summary>
/// <param name="Path">Where the agent was found, to show you.</param>
public sealed record AgentInstall(string Path, string FileName, IReadOnlyList<string> PrefixArguments)
{
    public ScriptCommand Command(
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environment = null,
        string? workingDirectory = null) =>
        new(FileName, [.. PrefixArguments, .. arguments], environment, workingDirectory);
}

/// <summary>The folders to look for agents in.</summary>
/// <param name="PathFolders">The folders on the PATH.</param>
/// <param name="UserProfile">e.g. <c>C:\Users\me</c>.</param>
/// <param name="AppData">e.g. <c>C:\Users\me\AppData\Roaming</c>, where npm installs global packages.</param>
/// <param name="LocalAppData">e.g. <c>C:\Users\me\AppData\Local</c>.</param>
public sealed record AgentSearchPaths(
    IReadOnlyList<string> PathFolders,
    string UserProfile,
    string AppData,
    string LocalAppData)
{
    /// <summary>
    /// The PATH of this process, and the user's and the machine's as they are now. An agent installed after Tip started
    /// is only on the latter, since a running process keeps the PATH it started with.
    /// </summary>
    public static AgentSearchPaths FromEnvironment()
    {
        var paths = new List<string> { Environment.GetEnvironmentVariable("PATH") ?? "" };
        if (OperatingSystem.IsWindows())
        {
            paths.Add(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? "");
            paths.Add(Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine) ?? "");
        }

        var folders = paths
            .SelectMany(p => p.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            .Select(f => Environment.ExpandEnvironmentVariables(f.Trim().Trim('"')))
            .Where(f => f.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new AgentSearchPaths(
            folders,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    }

    /// <summary>The PATH to give an agent, so it finds what it needs, e.g. Git, even if it was installed after Tip started.</summary>
    public string PathVariable => string.Join(Path.PathSeparator, PathFolders);

    /// <summary>Where the installers put agents, looked in after the PATH.</summary>
    public IEnumerable<string> InstallFolders =>
        [
            Path.Combine(UserProfile, ".local", "bin"), // Claude Code's native installer
            Path.Combine(AppData, "npm"), // npm install -g
            Path.Combine(LocalAppData, "Microsoft", "WinGet", "Links"), // winget
            Path.Combine(UserProfile, "scoop", "shims"), // Scoop
            Path.Combine(UserProfile, ".bun", "bin"), // bun install -g
        ];
}

/// <summary>The file reads that <see cref="AgentLocator"/> needs, so tests can fake them.</summary>
public interface IAgentFiles
{
    bool FileExists(string path);

    string? ReadAllText(string path);
}

public sealed class SystemAgentFiles : IAgentFiles
{
    public bool FileExists(string path) => File.Exists(path);

    public string? ReadAllText(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>
/// Finds Claude Code or Codex. You install them yourself; Tip only finds them.
///
/// A real program (<c>claude.exe</c>) is run directly. npm installs only a <c>claude.cmd</c> launcher, and running a
/// .cmd hands the arguments to cmd.exe, which could run parts of them as commands. So for an npm install, Tip runs
/// <c>node</c> with the package's JavaScript file, as the launcher would.
/// </summary>
public sealed class AgentLocator(AgentSearchPaths paths, IAgentFiles files)
{
    public AgentSearchPaths Paths => paths;

    /// <summary>How to run the agent, or null if it isn't installed.</summary>
    public AgentInstall? Find(ChatAgent agent)
    {
        var folders = paths.PathFolders.Concat(paths.InstallFolders).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var name = agent.CommandName();

        foreach (var folder in folders)
        {
            var exe = Path.Combine(folder, name + ".exe");
            if (files.FileExists(exe))
            {
                return new AgentInstall(exe, exe, []);
            }
        }

        foreach (var folder in folders)
        {
            if (files.FileExists(Path.Combine(folder, name + ".cmd")) && FindNpmInstall(agent, folder) is { } install)
            {
                return install;
            }
        }

        return null;
    }

    /// <summary>The program behind npm's launcher in <paramref name="folder"/>, from the package's <c>bin</c>.</summary>
    private AgentInstall? FindNpmInstall(ChatAgent agent, string folder)
    {
        var package = Path.Combine([folder, "node_modules", .. agent.NpmPackage().Split('/')]);
        var manifest = files.ReadAllText(Path.Combine(package, "package.json"));
        if (manifest is null || BinPath(manifest, agent.CommandName()) is not { } bin)
        {
            return null;
        }

        var target = Path.GetFullPath(Path.Combine(package, bin.Replace('/', Path.DirectorySeparatorChar)));
        if (!files.FileExists(target))
        {
            return null;
        }

        if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return new AgentInstall(target, target, []);
        }

        // npm's launcher prefers a node.exe next to it, then the one on the PATH.
        var node = new[] { folder }.Concat(paths.PathFolders)
            .Select(f => Path.Combine(f, "node.exe"))
            .FirstOrDefault(files.FileExists);
        return node is null ? null : new AgentInstall(target, node, [target]);
    }

    /// <summary>The file a package.json's <c>bin</c> names for <paramref name="command"/>.</summary>
    internal static string? BinPath(string manifest, string command)
    {
        try
        {
            return JsonNode.Parse(manifest)?["bin"] switch
            {
                JsonValue value when value.TryGetValue<string>(out var path) => path,
                JsonObject bins => bins.GetString(command),
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
