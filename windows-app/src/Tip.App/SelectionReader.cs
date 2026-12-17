using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using Tip.App.Native;
using Tip.Core;

namespace Tip.App;

/// <summary>What was selected when the shortcut was pressed, and where.</summary>
/// <param name="Text">The selected text, or an empty string if nothing was selected.</param>
/// <param name="AppIdentifier">The app's executable name, e.g. <c>chrome.exe</c>, or null if unknown.</param>
/// <param name="SourceWindow">The window the person was using, to give the focus back to.</param>
/// <param name="Anchor">Where to show the tooltip, in physical screen pixels.</param>
public sealed record CapturedSelection(string Text, string? AppIdentifier, IntPtr SourceWindow, Rect Anchor);

/// <summary>
/// Reads the selected text in whatever app is in front.
///
/// Windows has nothing like the Mac's Services menu, so Tip asks UI Automation for the selection first, which works in
/// most apps and doesn't touch the clipboard. If that finds nothing, it presses Ctrl+C for the person, reads the
/// clipboard, and puts back what was on it before.
/// </summary>
public sealed class SelectionReader
{
    /// <summary>UI Automation calls into the other app, which may hang. Don't wait longer than this.</summary>
    private static readonly TimeSpan UiAutomationTimeout = TimeSpan.FromMilliseconds(700);

    /// <summary>How long the app has to put the copied text on the clipboard.</summary>
    private static readonly TimeSpan CopyTimeout = TimeSpan.FromMilliseconds(500);

    private readonly IScriptLog _log;

    public SelectionReader(IScriptLog log) => _log = log;

    /// <summary>Call on the UI thread: the clipboard needs an STA thread.</summary>
    public async Task<CapturedSelection> ReadAsync()
    {
        var window = NativeMethods.GetForegroundWindow();
        var app = AppIdentifierOf(window);

        var (text, selectionBounds) = await ReadWithUiAutomationAsync();
        var source = "UI Automation";
        if (string.IsNullOrEmpty(text))
        {
            text = await ReadWithClipboardAsync();
            source = "the clipboard";
        }

        _log.Info($"Read {text?.Length ?? 0} characters from {source} in {app ?? "an unknown app"}.");

        var anchor = selectionBounds ?? CaretBounds(window) ?? CursorBounds();
        return new CapturedSelection(text ?? "", app, window, anchor);
    }

    private static string? AppIdentifierOf(IntPtr window)
    {
        if (window == IntPtr.Zero)
        {
            return null;
        }

        NativeMethods.GetWindowThreadProcessId(window, out var processId);
        try
        {
            using var process = Process.GetProcessById((int)processId);
            return process.ProcessName + ".exe";
        }
        catch (ArgumentException)
        {
            return null; // It has exited.
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private async Task<(string? Text, Rect? Bounds)> ReadWithUiAutomationAsync()
    {
        // Off the UI thread: a UI Automation call can wait on the other app's UI thread, or on ours.
        var read = Task.Run(() =>
        {
            try
            {
                return ReadWithUiAutomation();
            }
            catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException
                or COMException or ArgumentException)
            {
                _log.Info($"UI Automation couldn't read the selection: {e.Message}");
                return (null, null);
            }
        });

        var finished = await Task.WhenAny(read, Task.Delay(UiAutomationTimeout));
        if (finished != read)
        {
            _log.Info("UI Automation timed out.");
            return (null, null);
        }

        return await read;
    }

    private static (string? Text, Rect? Bounds) ReadWithUiAutomation()
    {
        var element = AutomationElement.FocusedElement;
        if (element is null || !element.TryGetCurrentPattern(TextPattern.Pattern, out var pattern))
        {
            return (null, null);
        }

        var ranges = ((TextPattern)pattern).GetSelection();
        var text = string.Concat(ranges.Select(range => range.GetText(-1)));
        if (text.Length == 0)
        {
            return (null, null);
        }

        return (text, Bounds(ranges));
    }

    /// <summary>The selection's bounds on screen, if it's small enough to show the tooltip next to.</summary>
    private static Rect? Bounds(TextPatternRange[] ranges)
    {
        var rects = ranges.SelectMany(range => range.GetBoundingRectangles()).Where(r => !r.IsEmpty).ToList();
        if (rects.Count == 0)
        {
            return null;
        }

        var bounds = rects.Aggregate(Rect.Union);

        // A long selection can be taller than the screen, or partly scrolled out of view. Then the caret or the mouse
        // is a better place for the tooltip.
        return bounds.Height > 300 ? null : bounds;
    }

    private static Rect? CaretBounds(IntPtr window)
    {
        var thread = NativeMethods.GetWindowThreadProcessId(window, out _);
        var info = new NativeMethods.GUITHREADINFO { cbSize = Marshal.SizeOf<NativeMethods.GUITHREADINFO>() };
        if (!NativeMethods.GetGUIThreadInfo(thread, ref info) || info.hwndCaret == IntPtr.Zero)
        {
            return null;
        }

        var topLeft = new NativeMethods.POINT { X = info.rcCaret.Left, Y = info.rcCaret.Top };
        if (!NativeMethods.ClientToScreen(info.hwndCaret, ref topLeft))
        {
            return null;
        }

        var height = Math.Max(1, info.rcCaret.Bottom - info.rcCaret.Top);
        return new Rect(topLeft.X, topLeft.Y, 1, height);
    }

    private static Rect CursorBounds()
    {
        NativeMethods.GetCursorPos(out var point);
        return new Rect(point.X, point.Y, 16, 16);
    }

    private async Task<string?> ReadWithClipboardAsync()
    {
        var saved = SaveClipboard();
        var before = NativeMethods.GetClipboardSequenceNumber();

        await WaitForShortcutKeysToBeReleasedAsync();
        PressCtrlC();

        var deadline = DateTime.UtcNow + CopyTimeout;
        while (NativeMethods.GetClipboardSequenceNumber() == before && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        if (NativeMethods.GetClipboardSequenceNumber() == before)
        {
            return null; // Nothing was copied, so nothing was selected.
        }

        // Some apps put several formats on the clipboard one after another.
        await Task.Delay(50);

        var text = WithClipboard(() => Clipboard.ContainsText() ? Clipboard.GetText() : null);
        RestoreClipboard(saved);
        return text;
    }

    /// <summary>
    /// The person is still holding the shortcut when it fires. Pressing Ctrl+C while Shift is down would press
    /// Ctrl+Shift+C instead, which, for example, opens the inspector in Chrome. Ctrl being down doesn't matter.
    /// </summary>
    private static async Task WaitForShortcutKeysToBeReleasedAsync()
    {
        int[] keys = [NativeMethods.VK_SHIFT, NativeMethods.VK_MENU, NativeMethods.VK_LWIN, NativeMethods.VK_RWIN];
        var deadline = DateTime.UtcNow + TimeSpan.FromMilliseconds(600);
        while (keys.Any(NativeMethods.IsKeyDown) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(15);
        }
    }

    private void PressCtrlC()
    {
        var inputs = new List<NativeMethods.INPUT> { Key(NativeMethods.VK_CONTROL, up: false) };

        // If they're still held, let go of them for the app; it would see Ctrl+Shift+C otherwise. Ctrl is already down,
        // so letting go of Alt doesn't open the app's menu, nor letting go of Win the Start menu.
        foreach (var key in new[] { NativeMethods.VK_SHIFT, NativeMethods.VK_MENU, NativeMethods.VK_LWIN, NativeMethods.VK_RWIN })
        {
            if (NativeMethods.IsKeyDown(key))
            {
                inputs.Add(Key(key, up: true));
            }
        }

        inputs.Add(Key(NativeMethods.VK_C, up: false));
        inputs.Add(Key(NativeMethods.VK_C, up: true));
        inputs.Add(Key(NativeMethods.VK_CONTROL, up: true));

        var sent = NativeMethods.SendInput((uint)inputs.Count, [.. inputs], Marshal.SizeOf<NativeMethods.INPUT>());
        if (sent != inputs.Count)
        {
            // E.g. the app runs as administrator, and Windows doesn't let a normal app type into it.
            _log.Error($"Couldn't press Ctrl+C: error {Marshal.GetLastWin32Error()}.");
        }
    }

    private static NativeMethods.INPUT Key(ushort virtualKey, bool up) => new()
    {
        type = NativeMethods.INPUT_KEYBOARD,
        u = new NativeMethods.INPUTUNION
        {
            ki = new NativeMethods.KEYBDINPUT { wVk = virtualKey, dwFlags = up ? NativeMethods.KEYEVENTF_KEYUP : 0 },
        },
    };

    /// <summary>A copy of everything on the clipboard that can be read, or null if it's empty.</summary>
    private DataObject? SaveClipboard() => WithClipboard(() =>
    {
        var current = Clipboard.GetDataObject();
        var formats = current?.GetFormats(autoConvert: false) ?? [];
        if (current is null || formats.Length == 0)
        {
            return null;
        }

        var copy = new DataObject();
        foreach (var format in formats)
        {
            try
            {
                var data = current.GetData(format, autoConvert: false);
                if (data is not null)
                {
                    copy.SetData(format, data, autoConvert: false);
                }
            }
            catch (Exception e) when (e is COMException or OutOfMemoryException or ExternalException)
            {
                _log.Info($"Can't keep the clipboard's {format} data: {e.Message}");
            }
        }

        return copy;
    });

    private void RestoreClipboard(DataObject? saved) => WithClipboard(() =>
    {
        if (saved is null)
        {
            Clipboard.Clear();
        }
        else
        {
            Clipboard.SetDataObject(saved, copy: true);
        }

        return true;
    });

    /// <summary>Another app may have the clipboard open for a moment. Try a few times.</summary>
    private T? WithClipboard<T>(Func<T?> action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (COMException e) when (attempt < 5)
            {
                _log.Info($"The clipboard is busy ({e.Message}). Trying again.");
                Thread.Sleep(30);
            }
            catch (COMException e)
            {
                _log.Error($"Couldn't use the clipboard: {e.Message}");
                return default;
            }
        }
    }
}
