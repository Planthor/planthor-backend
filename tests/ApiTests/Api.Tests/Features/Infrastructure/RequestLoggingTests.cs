using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Api.Logging;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Xunit;

namespace Api.Tests.Features.Infrastructure;

/// <summary>Verifies that request logs never contain secrets outside Development.</summary>
/// <param name="factory">The API host with isolated MongoDB and PostgreSQL containers.</param>
public sealed class RequestLoggingTests(CustomWebApplicationFactory<Program> factory)
    : IClassFixture<CustomWebApplicationFactory<Program>>
{
    private const string Marker = "leak-marker";
    private const string WebhookPath = "/v1/Strava/webhook";

    private readonly CustomWebApplicationFactory<Program> _factory =
        factory ?? throw new ArgumentNullException(nameof(factory));

    /// <summary>
    /// In Production, the path and status code are logged but no part of the query string.
    /// </summary>
    [Fact]
    public async Task GetWebhook_InProduction_LogsPathWithoutQueryString()
    {
        // Arrange
        var sink = new CollectingSink();
        using var host = WithLogs("Production", sink);
        using var client = host.CreateClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        // Act
        using var response = await client.GetAsync(
            $"{WebhookPath}?hub.verify_token={Marker}&hub.challenge=c&hub.mode=subscribe",
            timeout.Token);
        await sink.WaitForAsync("Duration", timeout.Token);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains(sink.Events, log => log.Contains(WebhookPath, StringComparison.Ordinal));
        Assert.DoesNotContain(sink.Events, log => log.Contains(Marker, StringComparison.Ordinal));
    }

    /// <summary>In Production, request bodies are not logged.</summary>
    [Fact]
    public async Task PostWebhook_InProduction_DoesNotLogBody()
    {
        // Arrange
        var sink = new CollectingSink();
        using var host = WithLogs("Production", sink);
        using var client = host.CreateClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var content = new StringContent(
            $$"""{"object_type":"{{Marker}}"}""", Encoding.UTF8, "application/json");

        // Act
        using var response = await client.PostAsync(WebhookPath, content, timeout.Token);
        await sink.WaitForAsync("Duration", timeout.Token);

        // Assert
        Assert.DoesNotContain(sink.Events, log => log.Contains(Marker, StringComparison.Ordinal));
    }

    /// <summary>In Development, bodies stay in the logs for local debugging.</summary>
    [Fact]
    public async Task PostWebhook_InDevelopment_LogsBody()
    {
        // Arrange
        var sink = new CollectingSink();
        using var host = WithLogs("Development", sink);
        using var client = host.CreateClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var content = new StringContent(
            $$"""{"object_type":"{{Marker}}"}""", Encoding.UTF8, "application/json");

        // Act
        using var response = await client.PostAsync(WebhookPath, content, timeout.Token);
        await sink.WaitForAsync(Marker, timeout.Token);

        // Assert
        Assert.Contains(sink.Events, log => log.Contains(Marker, StringComparison.Ordinal));
    }

    // Same level rules as Program.cs, with a sink the test can read.
    private WebApplicationFactory<Program> WithLogs(string environment, CollectingSink sink) =>
        _factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            // Only appsettings.Development.json has one, and startup rejects a blank value.
            // The factory swaps in the container's MongoDB client afterwards.
            builder.UseSetting("ConnectionStrings:PlanthorDbContext", "mongodb://localhost");
            builder.ConfigureTestServices(services => services.AddSerilog(
                new LoggerConfiguration()
                    .SilenceFrameworkRequestLogs()
                    .WriteTo.Sink(sink)
                    .CreateLogger(),
                dispose: true));
        });

    private sealed class CollectingSink : ILogEventSink
    {
        private readonly ConcurrentQueue<string> _events = new();

        public string[] Events => [.. _events];

        // Message and properties: structured values leak as easily as the message text.
        public void Emit(LogEvent logEvent) => _events.Enqueue(
            $"{logEvent.RenderMessage(null)} "
            + string.Join(' ', logEvent.Properties.Select(p => $"{p.Key}={p.Value}")));

        // The response can reach the client before its log entry is written.
        public async Task WaitForAsync(string text, CancellationToken cancellationToken)
        {
            while (!Events.Any(log => log.Contains(text, StringComparison.Ordinal)))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
            }
        }
    }
}
