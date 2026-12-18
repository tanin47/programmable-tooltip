using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tip.Core.Chat;

/// <summary>The account an agent is logged in with.</summary>
/// <param name="Email">The email of the account, when the agent knows it.</param>
/// <param name="Plan">The plan, e.g. "Pro".</param>
/// <param name="Method">How the agent logs in when there's no email to show, e.g. "API key".</param>
public sealed record ChatAccount(string? Email, string? Plan, string? Method)
{
    /// <summary>E.g. "you@example.com · Pro".</summary>
    public string Summary
    {
        get
        {
            var parts = new[] { Email ?? Method, Plan }.Where(p => !string.IsNullOrEmpty(p)).ToList();
            return parts.Count == 0 ? "Logged in" : string.Join(" · ", parts);
        }
    }
}

/// <summary>Whether an agent is logged in, and with which account.</summary>
public abstract record ChatAccountStatus
{
    public sealed record LoggedIn(ChatAccount Account) : ChatAccountStatus;

    public sealed record LoggedOut : ChatAccountStatus;

    /// <summary>The agent isn't installed, or Tip can't find it.</summary>
    public sealed record NotInstalled(ChatAgent Agent) : ChatAccountStatus;

    /// <summary>Tip can't tell. The message says why.</summary>
    public sealed record Unknown(string Message) : ChatAccountStatus;

    /// <summary>E.g. "you@example.com · Pro", or "Not logged in".</summary>
    public string Summary => this switch
    {
        LoggedIn loggedIn => loggedIn.Account.Summary,
        LoggedOut => "Not logged in",
        NotInstalled notInstalled => "Not installed",
        Unknown unknown => unknown.Message,
        _ => "",
    };
}

/// <summary>Reads what the agents print about the account they're logged in with.</summary>
public static class ChatAccountParser
{
    public const string ApiKey = "API key";

    /// <summary><c>claude auth status --json</c></summary>
    public static ChatAccountStatus? ParseClaude(string output)
    {
        var json = ChatJson.FindObject(output);
        if (json.GetBool("loggedIn") is not { } loggedIn)
        {
            return null;
        }

        if (!loggedIn)
        {
            return new ChatAccountStatus.LoggedOut();
        }

        var email = json.GetNonEmptyString("email");
        var plan = Capitalized(json.GetNonEmptyString("subscriptionType"));
        string? method = null;
        if (email is null)
        {
            method = json.GetNonEmptyString("authMethod") switch
            {
                "claude.ai" => "Claude.ai",
                { } other when other.Contains("key", StringComparison.OrdinalIgnoreCase) => ApiKey,
                { } other => other,
                null => null,
            };
        }

        return new ChatAccountStatus.LoggedIn(new ChatAccount(email, plan, method));
    }

    /// <summary>
    /// <c>codex login status</c>, and the claims of the ID token in Codex's <c>auth.json</c>, which hold the email and
    /// the plan. Only the claims are read, never the tokens themselves.
    /// </summary>
    public static ChatAccountStatus? ParseCodex(string status, string? authJson)
    {
        var text = status.ToLowerInvariant();
        if (text.Contains("not logged in"))
        {
            return new ChatAccountStatus.LoggedOut();
        }

        if (!text.Contains("logged in"))
        {
            return null;
        }

        var claims = IdTokenClaims(authJson);
        var email = claims.GetNonEmptyString("email");
        var plan = Capitalized(claims.GetObject("https://api.openai.com/auth").GetNonEmptyString("chatgpt_plan_type"));
        string? method = null;
        if (email is null)
        {
            method = text.Contains("api key") ? ApiKey : "ChatGPT";
        }

        return new ChatAccountStatus.LoggedIn(new ChatAccount(email, plan, method));
    }

    private static JsonObject? IdTokenClaims(string? authJson)
    {
        if (authJson is null)
        {
            return null;
        }

        try
        {
            var token = JsonNode.Parse(authJson)?["tokens"]?["id_token"]?.GetValue<string>();
            var parts = token?.Split('.');
            if (parts is not { Length: >= 2 })
            {
                return null;
            }

            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload += new string('=', (4 - payload.Length % 4) % 4);
            return JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload))) as JsonObject;
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string? Capitalized(string? text) =>
        text is null ? null : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text.ToLowerInvariant());
}
