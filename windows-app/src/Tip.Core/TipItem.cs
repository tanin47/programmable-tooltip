namespace Tip.Core;

public enum TipType
{
    /// <summary>A message from Tip itself, e.g. an error. When there is one, it's the only item shown.</summary>
    SpecialNotice,
    Text,
    Url,
    Execute,
    AiChat,
}

/// <summary>What picking a special notice does.</summary>
public enum NoticeAction
{
    None,
    OpenLog,
    /// <summary>Settings > Built-in Tips, e.g. when there are no tips at all.</summary>
    OpenBuiltInTipsSettings,

    /// <summary>Settings > Programmable Tips, e.g. when the provider script can't be run.</summary>
    OpenProgrammableTipsSettings,
}

/// <summary>One item in the tooltip. The fields follow the provider script contract in PROVIDER_SCRIPT.md.</summary>
public sealed record TipItem
{
    public required TipType Type { get; init; }

    /// <summary>The <c>label</c> the script printed, if any.</summary>
    public string? RawLabel { get; init; }

    public string? Value { get; init; }

    public IReadOnlyList<string>? Args { get; init; }

    public bool AutoExecuteIfFirst { get; init; }

    public string? Agent { get; init; }

    public string? Folder { get; init; }

    public string? Model { get; init; }

    public bool? Fast { get; init; }

    public string? PermissionMode { get; init; }

    public NoticeAction Notice { get; init; } = NoticeAction.None;

    /// <summary>What the tooltip shows. Defaults to <see cref="Value"/>, as for a <c>text</c> item.</summary>
    public string Label => RawLabel ?? Value ?? "";

    public static TipItem SpecialNotice(string label, NoticeAction notice = NoticeAction.None) =>
        new() { Type = TipType.SpecialNotice, RawLabel = label, Notice = notice };
}
