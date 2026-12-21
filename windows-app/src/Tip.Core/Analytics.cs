using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;

namespace Tip.Core;

/// <summary>What every event says about the app and the PC. See PRIVACY_POLICY.</summary>
public sealed record AnalyticsSystemProps(
    [property: JsonPropertyName("isDebug")] bool IsDebug,
    [property: JsonPropertyName("locale")] string Locale,
    [property: JsonPropertyName("osName")] string OsName,
    [property: JsonPropertyName("osVersion")] string OsVersion,
    [property: JsonPropertyName("appVersion")] string AppVersion,
    [property: JsonPropertyName("appBuildNumber")] string AppBuildNumber,
    [property: JsonPropertyName("sdkVersion")] string SdkVersion)
{
    public static AnalyticsSystemProps ForThisPc(string appVersion, bool isDebug) => new(
        isDebug,
        CultureInfo.CurrentCulture.Name,
        "Windows",
        Environment.OSVersion.Version.ToString(),
        appVersion,
        "",
        $"tip-windows@{appVersion}");
}

/// <summary>
/// Sends anonymous usage events to our self-hosted Aptabase server, like the Mac app does with Aptabase's Swift SDK.
/// Aptabase's .NET SDK needs .NET MAUI, so this speaks its API (<c>POST /api/v0/event</c>) itself.
/// Without an app key, it sends nothing. Events are sent one at a time in the background, and dropped if sending fails.
/// </summary>
public sealed class Analytics : IAsyncDisposable
{
    public const string Host = "https://atb.superintendent.app";

    /// <summary>A new session starts after this long without an event, as in Aptabase's SDKs.</summary>
    public static readonly TimeSpan SessionTimeout = TimeSpan.FromHours(1);

    private readonly HttpClient? _http;
    private readonly AnalyticsSystemProps _system;
    private readonly IScriptLog _log;
    private readonly Func<DateTimeOffset> _now;
    private readonly Channel<EventBody> _queue = Channel.CreateUnbounded<EventBody>(new() { SingleReader = true });
    private readonly Task _sender = Task.CompletedTask;
    private readonly Lock _sessionLock = new();
    private string _sessionId = "";
    private DateTimeOffset _lastEvent = DateTimeOffset.MinValue;

    /// <param name="appKey">
    /// A self-hosted app key (<c>A-SH-...</c>), or null or empty to send nothing. Aptabase sends events for any other
    /// key to its own cloud, so those are refused.
    /// </param>
    public Analytics(
        string? appKey,
        AnalyticsSystemProps system,
        IScriptLog log,
        HttpMessageHandler? handler = null,
        Func<DateTimeOffset>? now = null)
    {
        _system = system;
        _log = log;
        _now = now ?? (() => DateTimeOffset.UtcNow);

        if (string.IsNullOrEmpty(appKey))
        {
            return;
        }

        if (!appKey.StartsWith("A-SH-", StringComparison.Ordinal))
        {
            log.Error("Analytics are off: the Aptabase app key isn't a self-hosted one (A-SH-...).");
            return;
        }

        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.BaseAddress = new Uri(Host);
        _http.Timeout = TimeSpan.FromSeconds(15);
        _http.DefaultRequestHeaders.Add("App-Key", appKey);
        _sender = Task.Run(SendAllAsync);
    }

    public bool IsEnabled => _http is not null;

    /// <param name="props">Only strings and numbers; never the selected text or anything else the person wrote.</param>
    public void Track(string eventName, IReadOnlyDictionary<string, object>? props = null)
    {
        if (_http is null)
        {
            return;
        }

        var now = _now();
        string sessionId;
        lock (_sessionLock)
        {
            if (now - _lastEvent > SessionTimeout)
            {
                _sessionId = NewSessionId(now);
            }

            _lastEvent = now;
            sessionId = _sessionId;
        }

        _queue.Writer.TryWrite(new EventBody(
            now.UtcDateTime.ToString("o", CultureInfo.InvariantCulture),
            sessionId,
            eventName,
            _system,
            props));
    }

    /// <summary>Sends what's waiting, for up to <paramref name="timeout"/>, then stops.</summary>
    public async Task FlushAndStopAsync(TimeSpan timeout)
    {
        _queue.Writer.TryComplete();
        await Task.WhenAny(_sender, Task.Delay(timeout)).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        await FlushAndStopAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        _http?.Dispose();
    }

    private async Task SendAllAsync()
    {
        await foreach (var body in _queue.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            try
            {
                using var response = await _http!.PostAsJsonAsync("/api/v0/event", body).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    _log.Error($"Analytics: the server answered {(int)response.StatusCode} to {body.EventName}.");
                }
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                // Best effort, as in Aptabase's SDKs: e.g. offline.
                _log.Info($"Analytics: couldn't send {body.EventName}: {e.Message}");
            }
        }
    }

    /// <summary>Seconds since 1970 and 8 random digits, as in Aptabase's SDKs. Nothing in it identifies the PC.</summary>
    private static string NewSessionId(DateTimeOffset now) =>
        (now.ToUnixTimeSeconds() * 100_000_000 + Random.Shared.NextInt64(0, 100_000_000))
            .ToString(CultureInfo.InvariantCulture);

    internal sealed record EventBody(
        [property: JsonPropertyName("timestamp")] string Timestamp,
        [property: JsonPropertyName("sessionId")] string SessionId,
        [property: JsonPropertyName("eventName")] string EventName,
        [property: JsonPropertyName("systemProps")] AnalyticsSystemProps SystemProps,
        [property: JsonPropertyName("props")] IReadOnlyDictionary<string, object>? Props);
}
