using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tip.Core;

/// <summary>The settings that Tip keeps in its own file.</summary>
public sealed record AppSettings
{
    public Shortcut Shortcut { get; init; } = Shortcut.Default;
}

/// <summary>
/// Reads and writes <c>settings.json</c>. Starting at sign-in isn't in it: Windows keeps that in the registry, where
/// Task Manager can turn it off too.
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        // Keeps "Ctrl+Shift+7" readable instead of "Ctrl\u002BShift\u002B7", for people who edit the file.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _path;
    private readonly IScriptLog _log;

    public SettingsStore(string path, IScriptLog log)
    {
        _path = path;
        _log = log;
    }

    /// <summary>False until the settings are saved for the first time, i.e. on the first launch.</summary>
    public bool Exists => File.Exists(_path);

    /// <summary>The saved settings. Anything missing or unreadable is left at its default.</summary>
    public AppSettings Load()
    {
        if (!File.Exists(_path))
        {
            return new AppSettings();
        }

        try
        {
            var file = JsonSerializer.Deserialize<SettingsFile>(File.ReadAllText(_path), JsonOptions);
            var settings = new AppSettings();

            if (file?.Shortcut is not null)
            {
                if (Shortcut.TryParse(file.Shortcut, out var shortcut) && shortcut.Problem is null)
                {
                    settings = settings with { Shortcut = shortcut };
                }
                else
                {
                    _log.Error($"Ignoring the shortcut \"{file.Shortcut}\" in {_path}: it isn't a valid shortcut.");
                }
            }

            return settings;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            _log.Error($"Couldn't read {_path}, so the defaults are used: {e.Message}");
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var file = new SettingsFile { Shortcut = settings.Shortcut.ToString() };

        // Write and rename, so a crash halfway doesn't leave a broken file.
        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(file, JsonOptions));
        File.Move(temporary, _path, overwrite: true);
    }

    private sealed class SettingsFile
    {
        [JsonPropertyName("shortcut")]
        public string? Shortcut { get; set; }
    }
}
