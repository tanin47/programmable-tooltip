namespace Tip.Core;

[Flags]
public enum ShortcutModifiers
{
    None = 0,
    Ctrl = 1,
    Alt = 2,
    Shift = 4,
    Win = 8,
}

/// <summary>
/// A keyboard shortcut such as <c>Ctrl+Shift+7</c>, as people read and write it, and as it's saved in the settings.
/// The key is one of <see cref="KeyNames"/>; the app maps it to a Windows virtual key.
/// </summary>
public sealed record Shortcut(ShortcutModifiers Modifiers, string Key)
{
    public static readonly Shortcut Default = new(ShortcutModifiers.Ctrl | ShortcutModifiers.Shift, "7");

    /// <summary>The keys a shortcut can end with.</summary>
    public static readonly IReadOnlySet<string> KeyNames = new HashSet<string>(
        Enumerable.Range('A', 26).Select(c => ((char)c).ToString())
            .Concat(Enumerable.Range(0, 10).Select(n => n.ToString()))
            .Concat(Enumerable.Range(1, 24).Select(n => $"F{n}"))
            .Concat(["Space", "Insert", "Delete", "Home", "End", "PageUp", "PageDown", "Up", "Down", "Left", "Right"]),
        StringComparer.Ordinal);

    private static readonly (ShortcutModifiers Modifier, string Name)[] ModifierNames =
    [
        (ShortcutModifiers.Ctrl, "Ctrl"),
        (ShortcutModifiers.Alt, "Alt"),
        (ShortcutModifiers.Shift, "Shift"),
        (ShortcutModifiers.Win, "Win"),
    ];

    /// <summary>E.g. <c>Ctrl+Shift+7</c>, with the modifiers always in this order.</summary>
    public override string ToString() =>
        string.Join("+", ModifierNames.Where(m => Modifiers.HasFlag(m.Modifier)).Select(m => m.Name).Append(Key));

    /// <summary>Reads what <see cref="ToString"/> writes. Case and spaces don't matter.</summary>
    public static bool TryParse(string? text, out Shortcut shortcut)
    {
        shortcut = Default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = ShortcutModifiers.None;
        foreach (var part in parts[..^1])
        {
            var modifier = ModifierNames.FirstOrDefault(m => m.Name.Equals(part, StringComparison.OrdinalIgnoreCase));
            if (modifier.Name is null || modifiers.HasFlag(modifier.Modifier))
            {
                return false;
            }

            modifiers |= modifier.Modifier;
        }

        var key = KeyNames.FirstOrDefault(name => name.Equals(parts[^1], StringComparison.OrdinalIgnoreCase));
        if (key is null)
        {
            return false;
        }

        shortcut = new Shortcut(modifiers, key);
        return true;
    }

    /// <summary>Why this shortcut can't be used, or null if it can.</summary>
    public string? Problem
    {
        get
        {
            if (!KeyNames.Contains(Key))
            {
                return $"{Key} can't be used in a shortcut.";
            }

            // F13 to F24 aren't on most keyboards, so they're free to use alone, e.g. from a programmable keyboard.
            var isSpareKey = Key.StartsWith('F') && int.TryParse(Key[1..], out var number) && number >= 13;
            var hasModifier = (Modifiers & (ShortcutModifiers.Ctrl | ShortcutModifiers.Alt | ShortcutModifiers.Win)) != 0;
            if (!hasModifier && !isSpareKey)
            {
                // Without one, the shortcut would take the key away from typing in every app.
                return "Use Ctrl, Alt or Win in the shortcut.";
            }

            return null;
        }
    }
}
