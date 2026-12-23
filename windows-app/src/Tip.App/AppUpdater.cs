using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using NetSparkleUpdater;
using NetSparkleUpdater.Configurations;
using NetSparkleUpdater.Enums;
using NetSparkleUpdater.Interfaces;
using NetSparkleUpdater.SignatureVerifiers;
using Tip.Core;

namespace Tip.App;

/// <summary>
/// Checks for and installs app updates with NetSparkle, like the Mac app does with Sparkle. Only a build made with
/// AUTO_UPDATE=true (the installers that the Release workflow builds) has it, so a debug build or a pull request's
/// installer never replaces itself with the release.
/// </summary>
/// <remarks>
/// Each release has one feed per architecture, <c>appcast-windows-&lt;arch&gt;.xml</c>, signed with the Ed25519 key
/// whose public half is below, as is each installer it lists. The installer runs silently once Tip has quit, and
/// Tip starts again after it.
/// </remarks>
internal sealed class AppUpdater : IDisposable
{
    /// <summary>The public half of the NETSPARKLE_PRIVATE_KEY secret. See "Windows updates" in DEVELOP.md.</summary>
    private const string PublicKey = "YB+Mt3XrHaeagUZXSYj75fAh90RRZQSpMYbmgtamUb8=";

    private readonly SparkleUpdater _sparkle;

    private AppUpdater(SparkleUpdater sparkle)
    {
        _sparkle = sparkle;
    }

    public static bool IsEnabled { get; } =
        typeof(App).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Any(a => a.Key == "AutoUpdate" && a.Value == "true");

    /// <returns>The updater, which checks now and then once a day; null if this build doesn't update itself.</returns>
    public static AppUpdater? Start(IScriptLog log)
    {
        if (!IsEnabled)
        {
            return null;
        }

        var arch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
        var feed = $"https://github.com/tanin47/programmable-tooltip/releases/latest/download/appcast-windows-{arch}.xml";
        var downloads = Path.Combine(AppPaths.DataFolder, "updates");
        var icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/app.ico"));

        // Made on the UI thread, so NetSparkle shows its windows on it.
        var sparkle = new SparkleUpdater(feed, new Ed25519Checker(SecurityMode.Strict, PublicKey))
        {
            UIFactory = new NetSparkleUpdater.UI.WPF.UIFactory(icon),
            LogWriter = new Logger(log),
            Configuration = new AlwaysCheck(new VersionInfo()),
            TmpDownloadFilePath = downloads,
            ClearOldInstallers = () => DeleteOldInstallers(downloads, log),
            // The Inno Setup installer, with no questions. It closes Tip if it's still running.
            CustomInstallerArguments = "/SILENT /SP- /SUPPRESSMSGBOXES /NORESTART",
            // The installer doesn't start Tip after a silent install. "start" so the script that ran the installer
            // doesn't wait for Tip to quit.
            RelaunchAfterUpdate = true,
            RelaunchAfterUpdateCommandPrefix = "start \"\" ",
            RestartExecutablePath = AppContext.BaseDirectory,
            RestartExecutableName = Path.GetFileName(Environment.ProcessPath) ?? "ProgrammableTooltip.exe",
        };

        // After a short pause, so the update window doesn't show up at the same time as Tip's own notification.
        _ = sparkle.StartLoop(doInitialCheck: true, forceInitialCheck: true);
        log.Info($"Checking for updates at {feed}.");
        return new AppUpdater(sparkle);
    }

    /// <summary>For the menu: shows that it's checking, and then the update or that Tip is up to date.</summary>
    public void CheckForUpdates() => _ = _sparkle.CheckForUpdatesAtUserRequest();

    public void Dispose()
    {
        _sparkle.StopLoop();
        _sparkle.Dispose();
    }

    private static void DeleteOldInstallers(string folder, IScriptLog log)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.Error($"Couldn't delete the old update installers in {folder}: {e.Message}");
        }
    }

    /// <summary>
    /// Always checks automatically, as the Mac app does. By default NetSparkle doesn't check on the first run, and
    /// turns the automatic check off if the CheckForUpdate value in the registry says so.
    /// </summary>
    private sealed class AlwaysCheck : RegistryConfiguration
    {
        public AlwaysCheck(IAssemblyAccessor version)
            : base(version)
        {
            AlwaysCheckForUpdates();
        }

        public override void Reload()
        {
            base.Reload();
            AlwaysCheckForUpdates();
        }

        private void AlwaysCheckForUpdates()
        {
            IsFirstRun = false;
            CheckForUpdate = true;
        }
    }

    /// <summary>
    /// The version NetSparkle compares with the feed's, and where it keeps skipped versions
    /// (HKCU\Software\Company\Product). NetSparkle reads these from the assembly's file by default, which a single-file
    /// app doesn't have.
    /// </summary>
    private sealed class VersionInfo : IAssemblyAccessor
    {
        private static readonly Assembly Assembly = typeof(App).Assembly;

        public string AssemblyCompany =>
            Assembly.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company ?? "Tanin Na Nakorn";

        public string AssemblyCopyright => Assembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright ?? "";

        public string AssemblyDescription => "";

        public string AssemblyTitle => AssemblyProduct;

        public string AssemblyProduct =>
            Assembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? "Programmable Tooltip";

        public string AssemblyVersion => Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }

    private sealed class Logger(IScriptLog log) : NetSparkleUpdater.Interfaces.ILogger
    {
        public void PrintMessage(string message, params object[]? arguments) =>
            log.Info("Updates: " + (arguments is { Length: > 0 } ? string.Format(message, arguments) : message));
    }
}
