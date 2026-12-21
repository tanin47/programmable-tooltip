using System.Reflection;
using System.Windows;
using Tip.App.Chat;
using Tip.Core;
using Tip.Core.Chat;

namespace Tip.App;

public partial class App : Application
{
#if DEBUG
    /// <summary>A debug build doesn't touch starting at sign-in by itself, so it doesn't replace the installed app.</summary>
    private static readonly bool ManagesStartAtSignIn = false;
#else
    private static readonly bool ManagesStartAtSignIn = true;
#endif

    private Mutex? _singleInstance;
    private HotkeyListener? _hotkey;
    private TrayIcon? _tray;
    private SettingsService? _settings;
    private SettingsWindow? _settingsWindow;
    private BuiltInTipStore? _builtInTips;
    private FileScriptLog? _log;
    private Analytics? _analytics;
    private IDisposable? _crashReporting;
    private AppUpdater? _updater;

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

        _crashReporting = CrashReporting.Start();

        var log = _log = new FileScriptLog(AppPaths.LogFolder);
        log.Info($"Starting Programmable Tooltip {typeof(App).Assembly.GetName().Version}.");
        DispatcherUnhandledException += (_, args) =>
        {
            log.Error($"Unhandled: {args.Exception}");
            CrashReporting.Report(args.Exception);
            args.Handled = true;
        };

        var analytics = _analytics = StartAnalytics(log);
        analytics.Track("tip_started");

        var store = new SettingsStore(AppPaths.SettingsFile, log);
        var isFirstLaunch = !store.Exists;
        var hotkey = _hotkey = new HotkeyListener();
        var settings = _settings = new SettingsService(store, hotkey, log);
        var updater = _updater = AppUpdater.Start(log);
        var tray = _tray = new TrayIcon(log, () => OpenSettings(), updater is null ? null : updater.CheckForUpdates);
        settings.Changed += (_, _) => tray.ShowShortcut(hotkey.Current);

        var lookup = new SystemCommandLookup();
        var providerLocator = new ProviderLocator(AppPaths.ProviderFolder, lookup);
        var builtInTips = _builtInTips = new BuiltInTipStore(AppPaths.BuiltInTipsFile, log);
        var tipper = new Tipper(providerLocator, log, builtIn: new BuiltInTipper(builtInTips, lookup, log));

        // Look for the agents each time a chat opens, so one installed while Tip runs is found.
        var chats = new ChatBackendFactory(
            providerLocator,
            () => new AgentLocator(AgentSearchPaths.FromEnvironment(), new SystemAgentFiles()),
            AppPaths.ChatFolder,
            log);
        var controller = new TooltipController(
            tipper,
            new SelectionReader(log),
            log,
            () => hotkey.Current?.ToString() ?? "the shortcut",
            OpenSettings,
            tip => OpenChat(chats, tip),
            analytics);
        hotkey.Pressed += async (_, _) => await controller.OpenAsync();

        SetUpStartAtSignIn(isFirstLaunch);
        if (isFirstLaunch)
        {
            settings.Save();
        }

        var shortcut = settings.Current.Shortcut;
        if (hotkey.TryRegister(shortcut))
        {
            tray.ShowShortcut(shortcut);

            // Started by the person rather than at sign-in: show that it's running, since it has no window.
            if (!e.Args.Contains(StartAtSignIn.BackgroundArgument))
            {
                tray.ShowNotification(
                    "Programmable Tooltip is running",
                    $"Select text in any app and press {shortcut}.",
                    onClick: () => OpenSettings());
            }
        }
        else
        {
            log.Error($"{shortcut} is taken by another app.");
            tray.ShowShortcut(null);
            tray.ShowNotification(
                "The shortcut is taken",
                $"Another app already uses {shortcut}. Click here to choose another one.",
                warning: true,
                onClick: () => OpenSettings());
        }
    }

    /// <summary>
    /// Analytics are only sent by a build made with an Aptabase app key (APTABASE_APP_KEY at build time, kept in the
    /// assembly's metadata). Without one, every Track is a no-op. See PRIVACY_POLICY for what's sent.
    /// </summary>
    private static Analytics StartAnalytics(IScriptLog log)
    {
        var assembly = typeof(App).Assembly;
        var appKey = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "AptabaseAppKey")?.Value;
        var version = assembly.GetName().Version?.ToString(3) ?? "0.0.0";
#if DEBUG
        const bool isDebug = true;
#else
        const bool isDebug = false;
#endif
        return new Analytics(appKey, AnalyticsSystemProps.ForThisPc(version, isDebug), log);
    }

    /// <summary>
    /// On the first launch, start at sign-in from now on: Tip does nothing unless it's running. The person can turn
    /// that off in Settings or Task Manager.
    /// </summary>
    private void SetUpStartAtSignIn(bool isFirstLaunch)
    {
        if (!ManagesStartAtSignIn)
        {
            return;
        }

        try
        {
            if (isFirstLaunch)
            {
                StartAtSignIn.Enable();
                _log!.Info("Turned on starting at sign-in on the first launch.");
            }
            else
            {
                StartAtSignIn.UpdatePathIfEnabled();
            }
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            _log!.Error($"Couldn't set up starting at sign-in: {e.Message}");
        }
    }

    private void OpenSettings(SettingsTab tab = SettingsTab.General)
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(_settings!, _hotkey!, _builtInTips!, _log!);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }

        _settingsWindow.ShowTab(tab);
        _settingsWindow.Activate();
    }

    private void OpenChat(ChatBackendFactory chats, TipItem tip)
    {
        var window = new ChatWindow(new ChatConversation(tip.Label, chats.Create(tip)), _log!);
        window.Show();
        window.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _updater?.Dispose();
        _hotkey?.Dispose();
        _tray?.Dispose();
        _singleInstance?.Dispose();
        // Send what's waiting, but don't hold up exiting for long.
        _analytics?.FlushAndStopAsync(TimeSpan.FromSeconds(2)).GetAwaiter().GetResult();
        // Ends the session and sends what's waiting.
        _crashReporting?.Dispose();
        base.OnExit(e);
    }
}
