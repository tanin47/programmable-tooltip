namespace Tip.Core;

public static class TipActions
{
    /// <summary>The item to perform right away, without waiting for the person to pick it, if any.</summary>
    public static TipItem? AutoExecuteCandidate(IReadOnlyList<TipItem> tips)
    {
        var first = tips.Count > 0 ? tips[0] : null;
        return first is { AutoExecuteIfFirst: true, Type: TipType.Url or TipType.Execute } ? first : null;
    }

    /// <summary>
    /// Whether a <c>url</c> item's value may be opened. It must be an absolute URL with a scheme, such as
    /// <c>https://</c> or <c>idea://</c>. A file path, which Windows would happily run if it's a program, isn't one.
    /// </summary>
    public static bool IsOpenableUrl(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            return false;
        }

        // A single letter is a drive, e.g. C:\Windows\notepad.exe.
        return !uri.IsFile && !uri.IsUnc && uri.Scheme.Length > 1;
    }

    /// <summary>The provider script's arguments when the tooltip opens.</summary>
    public static IReadOnlyList<string> InitialArgs(string selectedText, string? appIdentifier) =>
        [selectedText, "--bundle-identifier", appIdentifier ?? ""];
}
