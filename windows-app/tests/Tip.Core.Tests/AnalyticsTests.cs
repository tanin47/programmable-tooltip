using System.Net;
using System.Text.Json;
using Tip.Core;

namespace Tip.Core.Tests;

public class AnalyticsTests
{
    private static readonly AnalyticsSystemProps System = new(false, "en-US", "Windows", "10.0.26100.0", "5.2.2", "", "tip-windows@5.2.2");

    [Fact]
    public async Task SendsEventsToTheSelfHostedServer()
    {
        var server = new RecordingHandler();
        await using (var analytics = new Analytics("A-SH-123", System, new TestLog(), server))
        {
            analytics.Track("tip_started");
            analytics.Track("tip_process_succeeded", new Dictionary<string, object> { ["items"] = 3 });
        }

        Assert.Equal(2, server.Requests.Count);
        var (request, body) = server.Requests[1];
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://atb.superintendent.app/api/v0/event", request.RequestUri!.ToString());
        Assert.Equal("A-SH-123", request.Headers.GetValues("App-Key").Single());

        var json = JsonDocument.Parse(body).RootElement;
        Assert.Equal("tip_process_succeeded", json.GetProperty("eventName").GetString());
        Assert.Equal(3, json.GetProperty("props").GetProperty("items").GetInt32());
        Assert.True(DateTimeOffset.TryParse(json.GetProperty("timestamp").GetString(), out _));
        Assert.Matches("^[0-9]+$", json.GetProperty("sessionId").GetString());
        var system = json.GetProperty("systemProps");
        Assert.Equal("Windows", system.GetProperty("osName").GetString());
        Assert.Equal("5.2.2", system.GetProperty("appVersion").GetString());
        Assert.Equal("en-US", system.GetProperty("locale").GetString());
        Assert.False(system.GetProperty("isDebug").GetBoolean());
        Assert.Equal("tip-windows@5.2.2", system.GetProperty("sdkVersion").GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task SendsNothingWithoutAKey(string? appKey)
    {
        var server = new RecordingHandler();
        await using (var analytics = new Analytics(appKey, System, new TestLog(), server))
        {
            analytics.Track("tip_started");
            Assert.False(analytics.IsEnabled);
        }

        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task RefusesAKeyForAptabasesCloud()
    {
        var server = new RecordingHandler();
        var log = new TestLog();
        await using (var analytics = new Analytics("A-EU-123", System, log, server))
        {
            analytics.Track("tip_started");
            Assert.False(analytics.IsEnabled);
        }

        Assert.Empty(server.Requests);
        Assert.Contains(log.Errors, e => e.Contains("self-hosted"));
    }

    [Fact]
    public async Task StartsANewSessionAfterAnHourWithoutEvents()
    {
        var server = new RecordingHandler();
        var now = new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
        await using (var analytics = new Analytics("A-SH-123", System, new TestLog(), server, () => now))
        {
            analytics.Track("a");
            now += TimeSpan.FromMinutes(59);
            analytics.Track("b");
            now += TimeSpan.FromMinutes(59);
            analytics.Track("c");
            now += TimeSpan.FromMinutes(61);
            analytics.Track("d");
        }

        var sessions = server.Requests
            .Select(r => JsonDocument.Parse(r.Body).RootElement.GetProperty("sessionId").GetString())
            .ToList();
        Assert.Equal(sessions[0], sessions[1]);
        Assert.Equal(sessions[0], sessions[2]);
        Assert.NotEqual(sessions[0], sessions[3]);
    }

    [Fact]
    public async Task KeepsGoingWhenTheServerFails()
    {
        var server = new RecordingHandler { Status = HttpStatusCode.InternalServerError };
        var log = new TestLog();
        await using (var analytics = new Analytics("A-SH-123", System, log, server))
        {
            analytics.Track("a");
            analytics.Track("b");
        }

        Assert.Equal(2, server.Requests.Count);
        Assert.Equal(2, log.Errors.Count);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;

        public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            lock (Requests)
            {
                Requests.Add((request, body));
            }

            return new HttpResponseMessage(Status);
        }
    }
}
