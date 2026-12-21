using System.Globalization;
using System.Text;
using Sentry;

namespace Tip.Core;

/// <summary>
/// How the app sets up Sentry's SDK, like the Mac app: only crashes, errors and session counts, nothing personal, and
/// error messages masked. Reports go to whatever server the DSN names (Sentry, or a Sentry-compatible one such as
/// GlitchTip). See PRIVACY_POLICY for what's sent.
/// </summary>
public static class CrashReportOptions
{
    public static void Apply(SentryOptions options, string dsn, bool isDebug)
    {
        options.Dsn = dsn;
        options.Environment = isDebug ? "debug" : "direct";

        // A desktop app has one user, so one scope for the whole app.
        options.IsGlobalModeEnabled = true;

        // Only crashes and errors: no tracing, no personal data, and no breadcrumbs that could hold the selected text,
        // URLs or provider script output.
        options.SendDefaultPii = false;
        options.TracesSampleRate = 0;
        options.MaxBreadcrumbs = 0;
        options.CaptureFailedRequests = false;
        options.SetBeforeSend(Scrub);
    }

    /// <summary>
    /// Removes the user and the computer's name, and masks every error message, which could hold the selected text,
    /// a file path or the provider script's output. The kind of error and the stack trace stay, since they're the
    /// app's own code.
    /// </summary>
    internal static SentryEvent Scrub(SentryEvent e)
    {
        e.User = new SentryUser();
        e.ServerName = null;

        if (e.Message is { } message)
        {
            e.Message = new SentryMessage
            {
                Message = MaskOrNull(message.Message),
                Formatted = MaskOrNull(message.Formatted),
            };
        }

        foreach (var exception in e.SentryExceptions ?? [])
        {
            exception.Value = MaskOrNull(exception.Value);
            if (exception.Mechanism?.Data is { } data)
            {
                foreach (var key in data.Keys.ToList())
                {
                    data[key] = Mask(System.Convert.ToString(data[key], CultureInfo.InvariantCulture) ?? "");
                }
            }
        }

        return e;
    }

    /// <summary>
    /// Keeps a message's shape but not its words: an ASCII letter becomes <c>A</c> or <c>a</c>, any digit or number
    /// <c>N</c>, and any other letter <c>U</c> if it's uppercase, else <c>u</c> (including letters with no case, such as
    /// Thai or Chinese, and the marks that go with them). Symbols, punctuation and whitespace stay as they are.
    /// For example, <c>Can't open C:\Users\Somchai\ไฟล์ 2.txt</c> becomes <c>Aaa'a aaaa A:\Aaaaa\Aaaaaaa\uuuu N.aaa</c>.
    /// The Mac app does the same (<c>CrashReportMasking</c> in <c>TipAppDelegate.swift</c>); keep the two alike.
    /// </summary>
    public static string Mask(string text)
    {
        var masked = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            masked.Append(MaskRune(rune));
        }

        return masked.ToString();
    }

    private static string? MaskOrNull(string? text) => text is null ? null : Mask(text);

    private static string MaskRune(Rune rune)
    {
        if (Rune.IsNumber(rune))
        {
            return "N";
        }

        if (rune.IsAscii)
        {
            return Rune.IsLetter(rune) ? (Rune.IsUpper(rune) ? "A" : "a") : rune.ToString();
        }

        var category = Rune.GetUnicodeCategory(rune);
        var isLetterOrMark = Rune.IsLetter(rune)
            || category is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
                or UnicodeCategory.EnclosingMark;
        if (!isLetterOrMark)
        {
            return rune.ToString();
        }

        return Rune.IsUpper(rune) || category == UnicodeCategory.TitlecaseLetter ? "U" : "u";
    }
}
