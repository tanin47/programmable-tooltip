using System.Reflection;
using Sentry;
using Tip.Core;

namespace Tip.App;

/// <summary>
/// Reports crashes and errors with Sentry's SDK, like the Mac app, set up by <see cref="CrashReportOptions"/>. Only a
/// build made with a DSN (SENTRY_DSN at build time, kept in the assembly's metadata) reports anything.
/// </summary>
internal static class CrashReporting
{
    public static bool IsEnabled { get; private set; }

    /// <returns>What to dispose on exit, which sends what's waiting; null without a DSN.</returns>
    public static IDisposable? Start()
    {
        var dsn = typeof(App).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "SentryDSN")?.Value;
        if (string.IsNullOrEmpty(dsn))
        {
            return null;
        }

#if DEBUG
        const bool isDebug = true;
#else
        const bool isDebug = false;
#endif
        IsEnabled = true;
        return SentrySdk.Init(options => CrashReportOptions.Apply(options, dsn, isDebug));
    }

    /// <summary>An exception the app caught at the top, so it keeps running, but that's still a bug to report.</summary>
    public static void Report(Exception exception)
    {
        if (IsEnabled)
        {
            SentrySdk.CaptureException(exception);
        }
    }
}
