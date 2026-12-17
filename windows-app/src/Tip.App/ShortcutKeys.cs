using System.Windows.Input;
using Tip.App.Native;
using Tip.Core;

namespace Tip.App;

/// <summary>Converts between <see cref="Shortcut"/> and WPF's and Win32's keys.</summary>
public static class ShortcutKeys
{
    public static uint VirtualKey(Shortcut shortcut) => (uint)KeyInterop.VirtualKeyFromKey(ToKey(shortcut.Key));

    public static uint HotkeyModifiers(Shortcut shortcut)
    {
        uint modifiers = 0;
        if (shortcut.Modifiers.HasFlag(ShortcutModifiers.Ctrl)) modifiers |= NativeMethods.MOD_CONTROL;
        if (shortcut.Modifiers.HasFlag(ShortcutModifiers.Alt)) modifiers |= NativeMethods.MOD_ALT;
        if (shortcut.Modifiers.HasFlag(ShortcutModifiers.Shift)) modifiers |= NativeMethods.MOD_SHIFT;
        if (shortcut.Modifiers.HasFlag(ShortcutModifiers.Win)) modifiers |= NativeMethods.MOD_WIN;
        return modifiers;
    }

    /// <summary>The modifiers held down right now, e.g. while the person records a shortcut.</summary>
    public static ShortcutModifiers CurrentModifiers()
    {
        var held = Keyboard.Modifiers;
        var modifiers = ShortcutModifiers.None;
        if (held.HasFlag(ModifierKeys.Control)) modifiers |= ShortcutModifiers.Ctrl;
        if (held.HasFlag(ModifierKeys.Alt)) modifiers |= ShortcutModifiers.Alt;
        if (held.HasFlag(ModifierKeys.Shift)) modifiers |= ShortcutModifiers.Shift;
        if (held.HasFlag(ModifierKeys.Windows)) modifiers |= ShortcutModifiers.Win;
        return modifiers;
    }

    /// <summary>The key a key press is about. With Alt down, WPF reports it as <see cref="Key.System"/>.</summary>
    public static Key PressedKey(KeyEventArgs e) => e.Key switch
    {
        Key.System => e.SystemKey,
        Key.ImeProcessed => e.ImeProcessedKey,
        _ => e.Key,
    };

    public static bool IsModifier(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    /// <summary>The name of a key in <see cref="Shortcut.KeyNames"/>, or null if it can't be in a shortcut.</summary>
    public static string? KeyName(Key key)
    {
        var name = key switch
        {
            >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
            Key.Prior => "PageUp",
            Key.Next => "PageDown",
            _ => key.ToString(),
        };
        return Shortcut.KeyNames.Contains(name) ? name : null;
    }

    private static Key ToKey(string name) =>
        name.Length == 1 && char.IsAsciiDigit(name[0]) ? Key.D0 + (name[0] - '0') : Enum.Parse<Key>(name);
}
