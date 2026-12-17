namespace Tip.Core;

/// <summary>How to run the provider script, or why it can't be run.</summary>
public abstract record ProviderResolution
{
    /// <summary>There's no provider script. Tip shows no tips from it, and no error.</summary>
    public sealed record NotFound : ProviderResolution;

    public sealed record Runnable(string ScriptPath, ScriptCommand Command) : ProviderResolution;

    public sealed record Unrunnable(string ScriptPath, string Reason) : ProviderResolution;
}

/// <summary>
/// Finds the provider script in the provider folder and works out how to run it.
///
/// Windows has no <c>#!</c> line or execute bit, so the file name decides how the script runs: <c>provider.exe</c>
/// directly, and the others with the interpreter for their extension. <c>provider.script</c>, the Mac name, is run with
/// the interpreter named on its <c>#!</c> line, so a script written for the Mac can be copied over as is.
///
/// Batch files aren't supported on purpose: cmd.exe re-parses its command line, so selected text such as
/// <c>"&amp; del *</c> could run commands however the arguments are quoted.
/// </summary>
public sealed class ProviderLocator
{
    /// <summary>The provider script names, in the order they're looked for.</summary>
    public static readonly IReadOnlyList<string> ScriptNames =
    [
        "provider.exe",
        "provider.ps1",
        "provider.py",
        "provider.rb",
        "provider.js",
        "provider.script",
    ];

    private static readonly IReadOnlyList<string> BatchNames = ["provider.cmd", "provider.bat"];

    private readonly string _folder;
    private readonly ICommandLookup _lookup;

    public ProviderLocator(string folder, ICommandLookup lookup)
    {
        _folder = folder;
        _lookup = lookup;
    }

    public string Folder => _folder;

    public ProviderResolution Resolve(IReadOnlyList<string> args)
    {
        foreach (var name in ScriptNames)
        {
            var path = Path.Combine(_folder, name);
            if (_lookup.FileExists(path))
            {
                return Build(path, args);
            }
        }

        foreach (var name in BatchNames)
        {
            var path = Path.Combine(_folder, name);
            if (_lookup.FileExists(path))
            {
                return new ProviderResolution.Unrunnable(
                    path,
                    "Batch files can't be used as the provider script because cmd.exe could run parts of the "
                        + "selected text as commands. Use provider.ps1, provider.py or provider.exe instead.");
            }
        }

        return new ProviderResolution.NotFound();
    }

    private ProviderResolution Build(string path, IReadOnlyList<string> args)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension == ".exe")
        {
            return new ProviderResolution.Runnable(path, new ScriptCommand(path, [.. args], Environment, _folder));
        }

        var interpreter = extension switch
        {
            ".ps1" => new Interpreter("powershell", []),
            ".py" => new Interpreter("python", []),
            ".rb" => new Interpreter("ruby", []),
            ".js" => new Interpreter("node", []),
            _ => ReadShebang(path),
        };

        if (interpreter is null)
        {
            return new ProviderResolution.Unrunnable(
                path,
                $"{path} has no #! line, so Tip doesn't know what runs it. Start it with a line such as "
                    + "#!/usr/bin/env python3, or rename it to provider.ps1, provider.py, provider.rb or provider.js.");
        }

        return interpreter.Name switch
        {
            "powershell" or "pwsh" => BuildPowerShell(path, args),
            "python" or "python3" => BuildPython(path, interpreter.Arguments, args),
            _ => BuildGeneric(path, interpreter, args),
        };
    }

    /// <summary>PowerShell 7 if it's installed, otherwise Windows PowerShell 5.1, which every Windows has.</summary>
    public static string? FindPowerShell(ICommandLookup lookup) =>
        lookup.FindOnPath("pwsh") ?? lookup.FindOnPath("powershell");

    /// <summary>The options for running PowerShell without a profile, prompts or execution policy.</summary>
    public static readonly IReadOnlyList<string> PowerShellOptions =
        ["-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass"];

    private ProviderResolution BuildPowerShell(string path, IReadOnlyList<string> args)
    {
        var executable = FindPowerShell(_lookup);
        if (executable is null)
        {
            return InterpreterMissing(path, "PowerShell");
        }

        return new ProviderResolution.Runnable(
            path,
            new ScriptCommand(executable, [.. PowerShellOptions, "-File", path, .. args], Environment, _folder));
    }

    private ProviderResolution BuildPython(string path, IReadOnlyList<string> extra, IReadOnlyList<string> args)
    {
        // The py launcher comes with the python.org installer. Prefer it over python.exe, which on a fresh Windows is
        // the Microsoft Store placeholder that opens the Store instead of running anything.
        var launcher = _lookup.FindOnPath("py");
        if (launcher is not null)
        {
            return new ProviderResolution.Runnable(
                path,
                new ScriptCommand(launcher, ["-3", .. extra, path, .. args], Environment, _folder));
        }

        var python = _lookup.FindOnPath("python3") ?? _lookup.FindOnPath("python");
        if (python is null)
        {
            return InterpreterMissing(path, "Python");
        }

        return new ProviderResolution.Runnable(
            path,
            new ScriptCommand(python, [.. extra, path, .. args], Environment, _folder));
    }

    private ProviderResolution BuildGeneric(string path, Interpreter interpreter, IReadOnlyList<string> args)
    {
        var executable = _lookup.FindOnPath(interpreter.Name);
        if (executable is null)
        {
            return InterpreterMissing(path, interpreter.Name);
        }

        return new ProviderResolution.Runnable(
            path,
            new ScriptCommand(executable, [.. interpreter.Arguments, path, .. args], Environment, _folder));
    }

    private static ProviderResolution.Unrunnable InterpreterMissing(string path, string name) =>
        new(path, $"{path} needs {name}, but {name} isn't installed or isn't on the PATH.");

    /// <summary>Makes interpreters read and print UTF-8, whatever the system's code page is.</summary>
    private static readonly IReadOnlyDictionary<string, string> Environment = new Dictionary<string, string>
    {
        ["PYTHONUTF8"] = "1",
        ["PYTHONIOENCODING"] = "utf-8",
        ["RUBYOPT"] = "-EUTF-8",
    };

    /// <summary>
    /// Reads the interpreter from a <c>#!</c> line, for example <c>#!/usr/bin/env ruby</c> or
    /// <c>#!/usr/bin/python3 -u</c>. Only the program's name is kept, since its Unix path means nothing on Windows.
    /// </summary>
    internal Interpreter? ReadShebang(string path)
    {
        var line = _lookup.ReadFirstLine(path);
        if (line is null || !line.StartsWith("#!", StringComparison.Ordinal))
        {
            return null;
        }

        var tokens = line[2..].Split(' ', '\t').Where(t => t.Length > 0).ToList();
        if (tokens.Count > 0 && ProgramName(tokens[0]) == "env")
        {
            tokens.RemoveAt(0);
            while (tokens.Count > 0 && tokens[0].StartsWith('-'))
            {
                tokens.RemoveAt(0); // e.g. env -S
            }
        }

        if (tokens.Count == 0)
        {
            return null;
        }

        return new Interpreter(ProgramName(tokens[0]), tokens.Skip(1).ToList());
    }

    private static string ProgramName(string path)
    {
        var name = path.Replace('\\', '/').Split('/').Last();
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    internal sealed record Interpreter(string Name, IReadOnlyList<string> Arguments);
}

/// <summary>The file system and PATH lookups that <see cref="ProviderLocator"/> needs, so tests can fake them.</summary>
public interface ICommandLookup
{
    bool FileExists(string path);

    string? ReadFirstLine(string path);

    /// <summary>The full path of an executable on the PATH, like <c>where.exe</c> finds it, or null.</summary>
    string? FindOnPath(string name);
}

public sealed class SystemCommandLookup : ICommandLookup
{
    public bool FileExists(string path) => File.Exists(path);

    public string? ReadFirstLine(string path)
    {
        try
        {
            using var reader = new StreamReader(path);
            return reader.ReadLine()?.TrimEnd('\r');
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

    public string? FindOnPath(string name)
    {
        var path = System.Environment.GetEnvironmentVariable("PATH") ?? "";
        var extensions = OperatingSystem.IsWindows()
            ? (System.Environment.GetEnvironmentVariable("PATHEXT") ?? ".EXE").Split(';')
            : [""];

        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var extension in extensions)
            {
                // Only real programs. A .cmd or .bat shim would hand the arguments to cmd.exe; see ProviderLocator.
                if (OperatingSystem.IsWindows() && !extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var candidate = Path.Combine(directory.Trim('"'), name + extension);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }
}
