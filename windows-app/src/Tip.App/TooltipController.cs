using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using Tip.App.Native;
using Tip.Core;

namespace Tip.App;

/// <summary>Opens the tooltip when the shortcut is pressed, and does what the picked item asks.</summary>
public sealed class TooltipController
{
    private readonly Tipper _tipper;
    private readonly SelectionReader _reader;
    private readonly IScriptLog _log;
    private readonly Func<string> _shortcutName;
    private readonly Action<SettingsTab> _openSettings;
    private readonly Action<TipItem> _openChat;
    private readonly Analytics _analytics;

    private TooltipWindow? _window;
    private CapturedSelection? _selection;
    private CancellationTokenSource? _run;
    private bool _reading;

    public TooltipController(
        Tipper tipper,
        SelectionReader reader,
        IScriptLog log,
        Func<string> shortcutName,
        Action<SettingsTab> openSettings,
        Action<TipItem> openChat,
        Analytics analytics)
    {
        _tipper = tipper;
        _reader = reader;
        _log = log;
        _shortcutName = shortcutName;
        _openSettings = openSettings;
        _openChat = openChat;
        _analytics = analytics;
    }

    public async Task OpenAsync()
    {
        // Pressing the shortcut again while the selection is being read would read it twice, and could press Ctrl+C
        // while the first read restores the clipboard.
        if (_reading)
        {
            return;
        }

        _window?.CloseBy(TooltipCloseReason.Replaced);

        CapturedSelection selection;
        _reading = true;
        try
        {
            selection = await _reader.ReadAsync();
        }
        finally
        {
            _reading = false;
        }

        var window = new TooltipWindow(selection.Anchor);
        window.Picked += async (_, tip) => await PickAsync(window, tip);
        window.Closed += (_, _) => OnClosed(window);

        _selection = selection;
        _window = window;
        window.Show();
        window.Activate();
        NativeMethods.SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(window).Handle);

        if (selection.Text.Length == 0)
        {
            window.ShowTips(
            [
                TipItem.SpecialNotice($"Select some text first, then press {_shortcutName()}."),
            ]);
            return;
        }

        await RunAsync(window, TipActions.InitialArgs(selection.Text, selection.AppIdentifier), continuous: false);
    }

    private async Task RunAsync(TooltipWindow window, IReadOnlyList<string> args, bool continuous)
    {
        _run?.Cancel();
        var run = _run = new CancellationTokenSource();

        window.ShowLoading();
        _analytics.Track("tip_process_started");
        IReadOnlyList<TipItem> tips;
        try
        {
            tips = await _tipper.MakeTipsAsync(args, continuous, run.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (IsFailure(tips))
        {
            _analytics.Track("tip_process_failed");
        }
        else
        {
            _analytics.Track("tip_process_succeeded", new Dictionary<string, object> { ["items"] = TipCount(tips) });
        }

        if (run.IsCancellationRequested || window.CloseReason is not null)
        {
            return;
        }

        if (tips.Count == 0)
        {
            // An execute item printed []: it's done.
            window.CloseBy(TooltipCloseReason.Dismissed);
            return;
        }

        var auto = TipActions.AutoExecuteCandidate(tips);
        if (auto is not null)
        {
            _log.Info($"Auto-executing \"{auto.Label}\".");
            await PickAsync(window, auto);
            return;
        }

        window.ShowTips(tips);
    }

    /// <summary>The provider script couldn't run or failed: Tipper shows that as the only item, a notice.</summary>
    private static bool IsFailure(IReadOnlyList<TipItem> tips) =>
        tips is [{ Type: TipType.SpecialNotice, Notice: NoticeAction.OpenLog or NoticeAction.OpenProgrammableTipsSettings }];

    /// <summary>"No tips" is a notice too, but it's 0 tips, not a failure.</summary>
    private static int TipCount(IReadOnlyList<TipItem> tips) =>
        tips.Count(t => t.Type != TipType.SpecialNotice);

    private async Task PickAsync(TooltipWindow window, TipItem tip)
    {
        switch (tip.Type)
        {
            case TipType.Text:
                CopyToClipboard(window, tip.Value ?? "");
                break;

            case TipType.Url:
                OpenUrl(window, tip.Value);
                break;

            case TipType.Execute:
                await RunAsync(window, tip.Args ?? [], continuous: true);
                break;

            case TipType.SpecialNotice:
                switch (tip.Notice)
                {
                    case NoticeAction.OpenLog:
                        AppPaths.OpenFolder(AppPaths.LogFolder);
                        break;
                    case NoticeAction.OpenBuiltInTipsSettings:
                        _openSettings(SettingsTab.BuiltInTips);
                        break;
                    case NoticeAction.OpenProgrammableTipsSettings:
                        _openSettings(SettingsTab.ProgrammableTips);
                        break;
                }

                window.CloseBy(TooltipCloseReason.Done);
                break;

            case TipType.AiChat:
                window.CloseBy(TooltipCloseReason.Done);
                _openChat(tip);
                break;
        }
    }

    private void CopyToClipboard(TooltipWindow window, string value)
    {
        try
        {
            Clipboard.SetDataObject(value, copy: true);
            window.ShowStatus("Copied to the clipboard.");
        }
        catch (COMException e)
        {
            _log.Error($"Couldn't copy: {e.Message}");
            window.ShowStatus("Couldn't copy. The clipboard is busy; please try again.");
        }
    }

    private void OpenUrl(TooltipWindow window, string? url)
    {
        if (!TipActions.IsOpenableUrl(url))
        {
            _log.Error($"Not opening \"{url}\": it isn't a URL.");
            window.ShowStatus("Tip only opens URLs, such as https://…");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(url!) { UseShellExecute = true })?.Dispose();
            window.CloseBy(TooltipCloseReason.Done);
        }
        catch (Win32Exception e)
        {
            _log.Error($"Couldn't open {url}: {e.Message}");
            window.ShowStatus($"No app opens this URL: {e.Message}");
        }
    }

    private void OnClosed(TooltipWindow window)
    {
        if (_window != window)
        {
            return;
        }

        _run?.Cancel();
        _window = null;

        if (window.CloseReason == TooltipCloseReason.Dismissed && _selection is { } selection)
        {
            NativeMethods.SetForegroundWindow(selection.SourceWindow);
        }
    }
}
