using System.Windows.Input;
using System.Windows.Interop;
using Tip.App.Native;

namespace Tip.App;

/// <summary>A system-wide keyboard shortcut, registered with RegisterHotKey.</summary>
public sealed class HotkeyListener : IDisposable
{
    private const int HotkeyId = 0x7417;

    /// <summary>A message-only window that receives WM_HOTKEY.</summary>
    private readonly HwndSource _source;
    private bool _registered;

    public HotkeyListener(ModifierKeys modifiers, Key key)
    {
        Modifiers = modifiers;
        Key = key;

        var parameters = new HwndSourceParameters("ProgrammableTooltipHotkey")
        {
            ParentWindow = new IntPtr(-3), // HWND_MESSAGE
            WindowStyle = 0,
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    public event EventHandler? Pressed;

    public ModifierKeys Modifiers { get; }

    public Key Key { get; }

    /// <summary>For people, e.g. "Ctrl+Shift+7".</summary>
    public string DisplayName
    {
        get
        {
            var parts = new List<string>();
            if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
            parts.Add(Key is >= Key.D0 and <= Key.D9 ? ((int)(Key - Key.D0)).ToString() : Key.ToString());
            return string.Join("+", parts);
        }
    }

    /// <summary>False when another app already uses the shortcut.</summary>
    public bool Register()
    {
        uint modifiers = NativeMethods.MOD_NOREPEAT;
        if (Modifiers.HasFlag(ModifierKeys.Control)) modifiers |= NativeMethods.MOD_CONTROL;
        if (Modifiers.HasFlag(ModifierKeys.Alt)) modifiers |= NativeMethods.MOD_ALT;
        if (Modifiers.HasFlag(ModifierKeys.Shift)) modifiers |= NativeMethods.MOD_SHIFT;
        if (Modifiers.HasFlag(ModifierKeys.Windows)) modifiers |= NativeMethods.MOD_WIN;

        var virtualKey = (uint)KeyInterop.VirtualKeyFromKey(Key);
        _registered = NativeMethods.RegisterHotKey(_source.Handle, HotkeyId, modifiers, virtualKey);
        return _registered;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            Pressed?.Invoke(this, EventArgs.Empty);
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_registered)
        {
            NativeMethods.UnregisterHotKey(_source.Handle, HotkeyId);
            _registered = false;
        }

        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
