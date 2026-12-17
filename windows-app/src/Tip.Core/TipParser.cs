using System.Text.Json;

namespace Tip.Core;

public sealed class MalformedOutputException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Parses what a provider script prints: one JSON array of items. Like the Mac app, an unknown <c>type</c> or a field
/// of the wrong JSON type makes the whole output invalid, and unknown fields are ignored.
/// </summary>
public static class TipParser
{
    public static IReadOnlyList<TipItem> Parse(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException e)
        {
            throw new MalformedOutputException($"Not valid JSON: {e.Message}", e);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array)
            {
                throw new MalformedOutputException($"Expected a JSON array, got {root.ValueKind}.");
            }

            var items = new List<TipItem>();
            var index = 0;
            foreach (var element in root.EnumerateArray())
            {
                items.Add(ParseItem(element, index));
                index++;
            }

            return items;
        }
    }

    private static TipItem ParseItem(JsonElement element, int index)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new MalformedOutputException($"Item {index} isn't a JSON object.");
        }

        var typeName = GetString(element, "type", index)
            ?? throw new MalformedOutputException($"Item {index} has no \"type\".");

        var type = typeName switch
        {
            "text" => TipType.Text,
            "url" => TipType.Url,
            "execute" => TipType.Execute,
            "ai_chat" => TipType.AiChat,
            _ => throw new MalformedOutputException($"Item {index} has an unknown type \"{typeName}\"."),
        };

        return new TipItem
        {
            Type = type,
            RawLabel = GetString(element, "label", index),
            Value = GetString(element, "value", index),
            Args = GetStringArray(element, "args", index),
            AutoExecuteIfFirst = GetBool(element, "autoExecuteIfFirst", index) ?? false,
            Agent = GetString(element, "agent", index),
            Folder = GetString(element, "folder", index),
            Model = GetString(element, "model", index),
            Fast = GetBool(element, "fast", index),
            PermissionMode = GetString(element, "permissionMode", index),
        };
    }

    private static string? GetString(JsonElement element, string name, int index)
    {
        if (!element.TryGetProperty(name, out var property) || property.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : throw new MalformedOutputException($"Item {index}: \"{name}\" must be a string.");
    }

    private static bool? GetBool(JsonElement element, string name, int index)
    {
        if (!element.TryGetProperty(name, out var property) || property.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return property.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw new MalformedOutputException($"Item {index}: \"{name}\" must be true or false."),
        };
    }

    private static List<string>? GetStringArray(JsonElement element, string name, int index)
    {
        if (!element.TryGetProperty(name, out var property) || property.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (property.ValueKind != JsonValueKind.Array)
        {
            throw new MalformedOutputException($"Item {index}: \"{name}\" must be an array of strings.");
        }

        return property.EnumerateArray()
            .Select(arg => arg.ValueKind == JsonValueKind.String
                ? arg.GetString()!
                : throw new MalformedOutputException($"Item {index}: \"{name}\" must be an array of strings."))
            .ToList();
    }
}
