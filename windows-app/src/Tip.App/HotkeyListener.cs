using System.Windows.Interop;
using Tip.App.Native;
using Tip.Core;

namespace Tip.App;

/// <summary>A system-wide keyboard shortcut, registered with RegisterHotKey.</summary>
public sealed class HotkeyListener : IDisposable
{
    private const int HotkeyId = 0x7417;

    /// <summary>A message-only window that receives WM_HOTKEY.</summary>
    private readonly HwndSource _source;

    /// <summary>Whether <see cref="Current"/> is registered with Windows right now.</summary>
    private bool _registered;

    public HotkeyListener()
    {
        var parameters = new HwndSourceParameters("ProgrammableTooltipHotkey")
        {
            ParentWindow = new IntPtr(-3), // HWND_MESSAGE
            WindowStyle = 0,
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    public event EventHandler? Pressed;

    /// <summary>The shortcut Tip listens to, or null if none could be registered.</summary>
    public Shortcut? Current { get; private set; }

    /// <summary>
    /// Listens to <paramref name="shortcut"/> instead of the current one. If another app already uses it, keeps the
    /// current one and returns false.
    /// </summary>
    public bool TryRegister(Shortcut shortcut)
    {
        if (shortcut == Current && _registered)
        {
            return true;
        }

        Unregister();
        if (Register(shortcut))
        {
            Current = shortcut;
            return true;
        }

        if (Current is not null)
        {
            Register(Current);
        }

        return false;
    }

    /// <summary>
    /// Stops listening until <see cref="Resume"/>, e.g. while the person records a new shortcut, so that pressing the
    /// current one is recorded rather than opening the tooltip.
    /// </summary>
    public void Suspend() => Unregister();

    public void Resume()
    {
        if (Current is not null && !_registered)
        {
            Register(Current);
        }
    }

    private bool Register(Shortcut shortcut)
    {
        var modifiers = ShortcutKeys.HotkeyModifiers(shortcut) | NativeMethods.MOD_NOREPEAT;
        _registered = NativeMethods.RegisterHotKey(_source.Handle, HotkeyId, modifiers, ShortcutKeys.VirtualKey(shortcut));
        return _registered;
    }

    private void Unregister()
    {
        if (_registered)
        {
            NativeMethods.UnregisterHotKey(_source.Handle, HotkeyId);
            _registered = false;
        }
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
        Unregister();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
