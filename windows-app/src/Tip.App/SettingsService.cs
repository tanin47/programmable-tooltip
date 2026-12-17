using Tip.Core;

namespace Tip.App;

/// <summary>The current settings. Changes take effect right away and are saved.</summary>
public sealed class SettingsService
{
    private readonly SettingsStore _store;
    private readonly HotkeyListener _hotkey;
    private readonly IScriptLog _log;

    public SettingsService(SettingsStore store, HotkeyListener hotkey, IScriptLog log)
    {
        _store = store;
        _hotkey = hotkey;
        _log = log;
        Current = store.Load();
    }

    public event EventHandler? Changed;

    public AppSettings Current { get; private set; }

    /// <summary>Why the shortcut can't be changed, or null if it was.</summary>
    public string? TryChangeShortcut(Shortcut shortcut)
    {
        if (shortcut.Problem is { } problem)
        {
            return problem;
        }

        if (!_hotkey.TryRegister(shortcut))
        {
            return $"Another app already uses {shortcut}. Try another shortcut.";
        }

        _log.Info($"The shortcut is now {shortcut}.");
        Update(Current with { Shortcut = shortcut });
        return null;
    }

    /// <summary>Saves the settings as they are, e.g. on the first launch.</summary>
    public void Save() => Update(Current);

    private void Update(AppSettings settings)
    {
        Current = settings;
        try
        {
            _store.Save(settings);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // It still applies until Tip quits.
            _log.Error($"Couldn't save the settings: {e.Message}");
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
