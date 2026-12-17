using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Tip.Core;

public enum BuiltInTipKind
{
    /// <summary>Text that Tip works out itself: only the predefined tips, such as the text length.</summary>
    Text,

    /// <summary>Opens a URL made from a template.</summary>
    Url,

    /// <summary>Runs a PowerShell command when picked, and shows what it prints.</summary>
    Execute,

    /// <summary>Opens a chat with Claude Code or Codex, starting with a prompt made from a template.</summary>
    AiChat,
}

public enum MatchKind
{
    Every,
    StartsWith,
    Contains,
    Regex,
}

/// <summary>Which selected text a built-in tip shows up for.</summary>
public sealed record TipMatch(MatchKind Kind, string? Value = null)
{
    public static readonly TipMatch Every = new(MatchKind.Every);

    /// <summary>A regular expression that takes this long on one selection is treated as not matching.</summary>
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);

    public bool Matches(string input)
    {
        var value = Value ?? "";
        try
        {
            return Kind switch
            {
                MatchKind.Every => true,
                // As on the Mac: "starts with" ignores case, "contains" doesn't.
                MatchKind.StartsWith => input.StartsWith(value, StringComparison.CurrentCultureIgnoreCase),
                MatchKind.Contains => input.Contains(value, StringComparison.Ordinal),
                // Anywhere in the text, as on the Mac. Use ^ and $ to match the whole text.
                MatchKind.Regex => Regex.IsMatch(input, value, RegexOptions.None, RegexTimeout),
                _ => false,
            };
        }
        catch (Exception e) when (e is ArgumentException or RegexMatchTimeoutException)
        {
            return false; // An invalid or too slow regular expression. Settings shows why.
        }
    }

    /// <summary>Why the rule can't work, e.g. an invalid regular expression, or null if it's fine.</summary>
    [JsonIgnore]
    public string? Problem
    {
        get
        {
            if (Kind != MatchKind.Regex)
            {
                return null;
            }

            try
            {
                _ = new Regex(Value ?? "", RegexOptions.None, RegexTimeout);
                return null;
            }
            catch (ArgumentException e)
            {
                return $"This isn't a valid regular expression: {e.Message}";
            }
        }
    }
}

/// <summary>A tip made in Settings rather than by the provider script.</summary>
public sealed record BuiltInTip
{
    /// <summary>The predefined tips have the same IDs as on the Mac.</summary>
    public const string UnixTimestampId = "default_1";

    public const string TextLengthId = "default_3";

    public const string GoogleSearchId = "open_google_url";

    public const string PowerShellExampleId = "execute_powershell";

    public required string Id { get; init; }

    public required string Name { get; init; }

    public required BuiltInTipKind Kind { get; init; }

    public bool Enabled { get; init; } = true;

    public TipMatch Match { get; init; } = TipMatch.Every;

    /// <summary>
    /// The URL template for a URL tip, the PowerShell command for an execute tip, or the prompt for an AI chat tip.
    /// </summary>
    public string? Command { get; init; }

    /// <summary>For an AI chat tip: <c>claude</c> or <c>codex</c>, as in an <c>ai_chat</c> item's <c>agent</c>.</summary>
    public string? Agent { get; init; }

    /// <summary>For an AI chat tip: the folder to run the agent in. Null or empty for Tip's own chat folder.</summary>
    public string? Folder { get; init; }

    /// <summary>For an AI chat tip: the model to use. Null or empty for the agent's default.</summary>
    public string? Model { get; init; }

    /// <summary>For an AI chat tip: whether to ask for the agent's fast mode.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Fast { get; init; }

    /// <summary>
    /// For an AI chat tip with Claude Code: the permission mode the chat starts in, as in an <c>ai_chat</c> item's
    /// <c>permissionMode</c>, e.g. <c>default</c>.
    /// </summary>
    public string? PermissionMode { get; init; }

    /// <summary>
    /// What the tooltip shows for a text or URL tip. <c>{input}</c> is the selected text, and <c>{output}</c> the
    /// result, e.g. the URL. An execute tip shows its <see cref="Name"/> instead.
    /// </summary>
    public string Label { get; init; } = "";

    /// <summary>A tip that Tip works out itself, so it has no command to edit and can't be deleted.</summary>
    [JsonIgnore]
    public bool IsPredefined => Id is UnixTimestampId or TextLengthId;

    /// <summary>The tips a new installation starts with, as on the Mac.</summary>
    public static IReadOnlyList<BuiltInTip> Defaults { get; } =
    [
        new()
        {
            Id = UnixTimestampId,
            Name = "Convert Unix timestamp",
            Kind = BuiltInTipKind.Text,
            Match = new TipMatch(MatchKind.Regex, @"^\d[\d,\.]*$"),
            Label = "{output}",
        },
        new()
        {
            Id = GoogleSearchId,
            Name = "Search with Google",
            Kind = BuiltInTipKind.Url,
            Command = "https://www.google.com/search?q={input}",
            Label = "Search in Google",
        },
        new()
        {
            Id = TextLengthId,
            Name = "Text length",
            Kind = BuiltInTipKind.Text,
            Label = "Text length: {output}",
        },
        new()
        {
            Id = PowerShellExampleId,
            Name = "Run PowerShell",
            Kind = BuiltInTipKind.Execute,
            // Off until someone wants it: it would show up for every selection.
            Enabled = false,
            Command = "\"{input}\".ToUpper()",
        },
    ];

    /// <summary>The prompt a new AI chat tip starts with, as on the Mac.</summary>
    public const string DefaultChatPrompt =
        "Revise the text below so it's clear, concise and grammatically correct. Keep its meaning and tone. "
            + "Reply with only the revised text.\n\n{input}";

    /// <summary>A new tip of the kind the person chose to add.</summary>
    public static BuiltInTip New(BuiltInTipKind kind) => kind switch
    {
        BuiltInTipKind.Url => new()
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Open URL",
            Kind = BuiltInTipKind.Url,
            Command = "https://www.google.com/search?q={input}",
            Label = "Open URL",
        },
        BuiltInTipKind.Execute => new()
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Run PowerShell",
            Kind = BuiltInTipKind.Execute,
            Command = "curl.exe -sI {input}",
        },
        BuiltInTipKind.AiChat => new()
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Revise with AI",
            Kind = BuiltInTipKind.AiChat,
            Agent = "claude",
            Command = DefaultChatPrompt,
        },
        _ => throw new ArgumentException("Only URL, execute and AI chat tips can be added.", nameof(kind)),
    };
}
