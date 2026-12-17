using Microsoft.Win32;

namespace Tip.App;

/// <summary>
/// Starting Tip when the person signs in, with the per-user Run key. That's where Task Manager's Startup apps page
/// looks too. When it's turned off there, Windows keeps the Run value and marks it disabled under StartupApproved.
/// </summary>
public static class StartAtSignIn
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "ProgrammableTooltip";

    /// <summary>Tells Tip it was started at sign-in, so it starts quietly.</summary>
    public const string BackgroundArgument = "--background";

    private static string Command => $"\"{Environment.ProcessPath}\" {BackgroundArgument}";

    public static bool IsEnabled
    {
        get
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunKey);
            return run?.GetValue(ValueName) is string && !IsDisabledInTaskManager();
        }
    }

    public static void Enable()
    {
        using (var run = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            run.SetValue(ValueName, Command);
        }

        // Clear a "disabled" mark from Task Manager, so turning it on here turns it on everywhere.
        DeleteApproval();
    }

    public static void Disable()
    {
        using (var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true))
        {
            run?.DeleteValue(ValueName, throwOnMissingValue: false);
        }

        DeleteApproval();
    }

    /// <summary>If the app has moved since it was turned on, or the command has changed, update it.</summary>
    public static void UpdatePathIfEnabled()
    {
        using var run = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (run?.GetValue(ValueName) is string command && command != Command)
        {
            run.SetValue(ValueName, Command);
        }
    }

    private static bool IsDisabledInTaskManager()
    {
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);

        // The first byte is even when it's enabled (e.g. 02) and odd when it's disabled (e.g. 03).
        return approved?.GetValue(ValueName) is byte[] { Length: > 0 } data && (data[0] & 1) == 1;
    }

    private static void DeleteApproval()
    {
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, writable: true);
        approved?.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
