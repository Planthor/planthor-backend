using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Api.Telemetry;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Api.Tests.Features.Infrastructure;

/// <summary>Verifies the Prometheus scrape endpoint and its port restriction.</summary>
/// <param name="factory">The API host with isolated MongoDB and PostgreSQL containers.</param>
public sealed class MetricsEndpointTests(CustomWebApplicationFactory<Program> factory)
    : IClassFixture<CustomWebApplicationFactory<Program>>
{
    /// <summary>Without a metrics port, /metrics is served with HTTP server metrics.</summary>
    [Fact]
    public async Task GetMetrics_WithoutMetricsPort_ReturnsPrometheusMetrics()
    {
        // Arrange
        using var client = factory.CreateClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var cancellationToken = timeout.Token;
        using var warmUp = await client.GetAsync("/v1/healthz", cancellationToken);

        // Act
        using var response = await client.GetAsync(
            TelemetryExtensions.MetricsPath, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("http_server_request_duration_seconds", body);
    }

    /// <summary>
    /// With a metrics port set, requests arriving on any other port (the test server's
    /// connection has no local port) get 404, so the public HTTP port never exposes metrics.
    /// </summary>
    [Fact]
    public async Task GetMetrics_OnOtherPortThanMetricsPort_ReturnsNotFound()
    {
        // Arrange
        using var restricted = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    [TelemetryExtensions.MetricsPortKey] = "9464"
                })));
        using var client = restricted.CreateClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var cancellationToken = timeout.Token;

        // Act
        using var response = await client.GetAsync(
            TelemetryExtensions.MetricsPath, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
