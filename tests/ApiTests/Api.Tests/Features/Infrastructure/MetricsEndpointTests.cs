using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Api.Telemetry;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Api.Tests.Features.Infrastructure;

/// <summary>Verifies the Prometheus scrape endpoint and its opt-in/port restrictions.</summary>
/// <param name="factory">The API host with isolated MongoDB and PostgreSQL containers.</param>
public sealed class MetricsEndpointTests(CustomWebApplicationFactory<Program> factory)
    : IClassFixture<CustomWebApplicationFactory<Program>>
{
    private const string HttpServerMetric = "http_server_request_duration_seconds";

    private readonly CustomWebApplicationFactory<Program> _factory =
        factory ?? throw new ArgumentNullException(nameof(factory));

    /// <summary>
    /// With <c>Telemetry:MetricsPort</c> = 0 (development), /metrics is served and reports
    /// HTTP server metrics once a request has completed.
    /// </summary>
    [Fact]
    public async Task GetMetrics_WithMetricsOnAnyPort_ReturnsHttpServerMetrics()
    {
        // Arrange
        using var host = WithMetricsPort("0");
        using var client = host.CreateClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var cancellationToken = timeout.Token;
        using var warmUp = await client.GetAsync("/v1/healthz", cancellationToken);

        // Act
        var (status, body) = await ScrapeUntilContainsAsync(
            client, HttpServerMetric, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains(HttpServerMetric, body);
    }

    /// <summary>Without <c>Telemetry:MetricsPort</c>, the endpoint is not exposed at all.</summary>
    [Fact]
    public async Task GetMetrics_WithMetricsDisabled_ReturnsNotFound()
    {
        // Arrange
        using var host = WithMetricsPort("-1");
        using var client = host.CreateClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var cancellationToken = timeout.Token;

        // Act
        using var response = await client.GetAsync(
            TelemetryExtensions.MetricsPath, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>
    /// With a metrics port set, requests arriving on any other port (the test server's
    /// connection has no local port) get 404, so the public HTTP port never exposes metrics.
    /// </summary>
    [Fact]
    public async Task GetMetrics_OnOtherPortThanMetricsPort_ReturnsNotFound()
    {
        // Arrange
        using var host = WithMetricsPort("9464");
        using var client = host.CreateClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var cancellationToken = timeout.Token;

        // Act
        using var response = await client.GetAsync(
            TelemetryExtensions.MetricsPath, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private WebApplicationFactory<Program> WithMetricsPort(string port) =>
        _factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [TelemetryExtensions.MetricsPortKey] = port
                })));

    // A request's duration is recorded after its response is sent, so the first scrape
    // can miss it: poll until the metric shows up or the token cancels.
    private static async Task<(HttpStatusCode Status, string Body)> ScrapeUntilContainsAsync(
        HttpClient client, string metric, CancellationToken cancellationToken)
    {
        while (true)
        {
            using var response = await client.GetAsync(
                TelemetryExtensions.MetricsPath, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            if (response.StatusCode != HttpStatusCode.OK
                || body.Contains(metric, StringComparison.Ordinal))
            {
                return (response.StatusCode, body);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);
        }
    }
}
