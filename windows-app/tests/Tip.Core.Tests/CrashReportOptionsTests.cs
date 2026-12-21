using System.Text;
using System.Text.Json;
using Sentry;
using Sentry.Extensibility;
using Sentry.Protocol.Envelopes;
using Tip.Core;

namespace Tip.Core.Tests;

public class CrashReportOptionsTests
{
    [Theory]
    [InlineData("Hello World", "Aaaaa Aaaaa")]
    [InlineData("Error 404: not found!", "Aaaaa NNN: aaa aaaaa!")]
    [InlineData(@"C:\Users\Somchai\file_2.txt", @"A:\Aaaaa\Aaaaaaa\aaaa_N.aaa")]
    [InlineData("ไฟล์ไม่พบ", "uuuuuuuuu")]
    [InlineData("Ünïcödé ÀB", "Uauauau UA")]
    [InlineData("Straße Δx", "Aaaaua Ua")]
    [InlineData("٣ ① ²", "N N N")]
    [InlineData("😀 — “quote”\t\n", "😀 — “aaaaa”\t\n")]
    [InlineData("𝐀𝐛", "Uu")]
    [InlineData("", "")]
    public void MasksLettersAndDigitsButKeepsSymbols(string text, string expected) =>
        Assert.Equal(expected, CrashReportOptions.Mask(text));

    [Fact]
    public async Task ReportsAMaskedMessageWithTheTypeAndNoUserOrComputerName()
    {
        var transport = new RecordingTransport();
        var options = new SentryOptions();
        CrashReportOptions.Apply(options, "https://key@example.invalid/1", isDebug: false);
        options.Transport = transport;
        options.AutoSessionTracking = false;

        var client = new SentryClient(options);
        try
        {
            throw new InvalidOperationException("Can't read C:\\Users\\Somchai\\notes 2.txt");
        }
        catch (InvalidOperationException e)
        {
            client.CaptureException(e);
        }

        await client.FlushAsync(TimeSpan.FromSeconds(5));

        var envelope = Assert.Single(transport.Envelopes);
        Assert.DoesNotContain("Somchai", envelope);
        Assert.DoesNotContain("notes", envelope);
        Assert.DoesNotContain(Environment.MachineName, envelope, StringComparison.OrdinalIgnoreCase);

        // An envelope is a header line, then a header line and a JSON line for each item.
        var report = envelope.Split('\n')
            .Where(line => line.StartsWith('{'))
            .Select(line => JsonDocument.Parse(line).RootElement)
            .Single(item => item.TryGetProperty("exception", out _));
        var exception = report.GetProperty("exception").GetProperty("values")[0];
        Assert.Equal(@"Aaa'a aaaa A:\Aaaaa\Aaaaaaa\aaaaa N.aaa", exception.GetProperty("value").GetString());
        Assert.Equal("System.InvalidOperationException", exception.GetProperty("type").GetString());
        Assert.Contains(
            nameof(ReportsAMaskedMessageWithTheTypeAndNoUserOrComputerName),
            exception.GetProperty("stacktrace").GetRawText());
        Assert.Equal("direct", report.GetProperty("environment").GetString());
        Assert.Empty(report.GetProperty("user").EnumerateObject());
        Assert.False(report.TryGetProperty("server_name", out _));
    }

    private sealed class RecordingTransport : ITransport
    {
        public List<string> Envelopes { get; } = [];

        public async Task SendEnvelopeAsync(Envelope envelope, CancellationToken cancellationToken = default)
        {
            using var stream = new MemoryStream();
            await envelope.SerializeAsync(stream, null, cancellationToken);
            lock (Envelopes)
            {
                Envelopes.Add(Encoding.UTF8.GetString(stream.ToArray()));
            }
        }
    }
}
