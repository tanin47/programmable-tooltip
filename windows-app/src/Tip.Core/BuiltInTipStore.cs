using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tip.Core;

/// <summary>
/// The built-in tips, kept in <c>built-in-tips.json</c>. <see cref="Tips"/> is what the tooltip uses, so a change in
/// Settings shows up the next time the tooltip opens.
/// </summary>
public sealed class BuiltInTipStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        // Keeps URL templates and commands readable for people who edit the file.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _path;
    private readonly IScriptLog _log;
    private readonly Lock _lock = new();
    private IReadOnlyList<BuiltInTip> _tips;

    public BuiltInTipStore(string path, IScriptLog log)
    {
        _path = path;
        _log = log;
        _tips = Load();
    }

    public event EventHandler? Changed;

    public IReadOnlyList<BuiltInTip> Tips
    {
        get
        {
            lock (_lock)
            {
                return _tips;
            }
        }
    }

    /// <summary>Adds the tip, or replaces the one with the same ID, and saves.</summary>
    public void Save(BuiltInTip tip)
    {
        lock (_lock)
        {
            var index = _tips.ToList().FindIndex(t => t.Id == tip.Id);
            _tips = index < 0 ? [.. _tips, tip] : [.. _tips.Take(index), tip, .. _tips.Skip(index + 1)];
            Write();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Deletes the tip, unless it's predefined, and saves.</summary>
    public void Delete(string id)
    {
        lock (_lock)
        {
            _tips = _tips.Where(t => t.Id != id || t.IsPredefined).ToList();
            Write();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private IReadOnlyList<BuiltInTip> Load()
    {
        if (!File.Exists(_path))
        {
            _log.Info("No built-in tips yet. Starting with the default ones.");
            lock (_lock)
            {
                _tips = BuiltInTip.Defaults;
                Write();
            }

            return BuiltInTip.Defaults;
        }

        try
        {
            var file = JsonSerializer.Deserialize<TipsFile>(File.ReadAllText(_path), JsonOptions)
                ?? throw new JsonException("The file is empty.");
            var tips = file.Tips.Where(IsUsable).ToList();

            // The predefined tips can't be deleted. Put back any that went missing, e.g. from editing the file.
            foreach (var predefined in BuiltInTip.Defaults.Where(t => t.IsPredefined))
            {
                if (tips.All(t => t.Id != predefined.Id))
                {
                    tips.Add(predefined);
                }
            }

            return tips;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // Keep the broken file, so the person's tips aren't lost, and start again from the defaults.
            var backup = $"{_path}.broken-{DateTime.Now:yyyyMMdd-HHmmss}";
            _log.Error($"Couldn't read {_path}: {e.Message}. Moved it to {backup} and started from the default tips.");
            try
            {
                File.Move(_path, backup);
            }
            catch (IOException)
            {
                // Leave it; writing the defaults below replaces it.
            }

            lock (_lock)
            {
                _tips = BuiltInTip.Defaults;
                Write();
            }

            return BuiltInTip.Defaults;
        }
    }

    private bool IsUsable(BuiltInTip tip)
    {
        // A text tip is only usable when Tip knows how to work out its text.
        if (tip.Kind == BuiltInTipKind.Text && !tip.IsPredefined)
        {
            _log.Error($"Ignoring the built-in tip \"{tip.Name}\": Tip doesn't know how to make its text.");
            return false;
        }

        return true;
    }

    /// <summary>Call with the lock held.</summary>
    private void Write()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(new TipsFile { Tips = [.. _tips] }, JsonOptions));
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The change still applies until Tip quits.
            _log.Error($"Couldn't save the built-in tips: {e.Message}");
        }
    }

    private sealed class TipsFile
    {
        public int Version { get; set; } = 1;

        public List<BuiltInTip> Tips { get; set; } = [];
    }
}
