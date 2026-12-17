using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Tip.Core;

namespace Tip.App;

public partial class App : Application
{
    /// <summary>The default shortcut. Cmd+7 on the Mac; Ctrl+Alt is avoided because it's AltGr on many keyboards.</summary>
    private const ModifierKeys ShortcutModifiers = ModifierKeys.Control | ModifierKeys.Shift;
    private const Key ShortcutKey = Key.D7;

    private Mutex? _singleInstance;
    private HotkeyListener? _hotkey;
    private TrayIcon? _tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(initiallyOwned: true, @"Local\tanin.tip.ProgrammableTooltip", out var isFirst);
        if (!isFirst)
        {
            MessageBox.Show(
                "Programmable Tooltip is already running. Look for its icon in the notification area.",
                "Programmable Tooltip",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        var log = new FileScriptLog(AppPaths.LogFolder);
        log.Info($"Starting Programmable Tooltip {typeof(App).Assembly.GetName().Version}.");
        DispatcherUnhandledException += (_, args) =>
        {
            log.Error($"Unhandled: {args.Exception}");
            args.Handled = true;
        };

        _hotkey = new HotkeyListener(ShortcutModifiers, ShortcutKey);
        _tray = new TrayIcon(_hotkey.DisplayName, log);

        var tipper = new Tipper(new ProviderLocator(AppPaths.ProviderFolder, new SystemCommandLookup()), log);
        var controller = new TooltipController(tipper, new SelectionReader(log), log, _hotkey.DisplayName);
        _hotkey.Pressed += async (_, _) => await controller.OpenAsync();

        if (_hotkey.Register())
        {
            _tray.ShowNotification(
                "Programmable Tooltip is running",
                $"Select text in any app and press {_hotkey.DisplayName}.");
        }
        else
        {
            log.Error($"{_hotkey.DisplayName} is taken by another app.");
            _tray.ShowNotification(
                "The shortcut is taken",
                $"Another app already uses {_hotkey.DisplayName}, so Programmable Tooltip can't open with it.",
                warning: true);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _hotkey?.Dispose();
        _tray?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
