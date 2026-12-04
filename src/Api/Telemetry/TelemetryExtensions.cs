using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Api.Telemetry;

/// <summary>
/// Registers OpenTelemetry metrics and tracing for the API and exposes the Prometheus
/// scrape endpoint.
/// </summary>
/// <remarks>
/// Metrics are always collected and served at <see cref="MetricsPath"/> in Prometheus
/// format. When <c>Telemetry:MetricsPort</c> is set, the endpoint answers only on that
/// local port, so it is not reachable through the public ingress (which routes to the
/// HTTP port only). Traces and an OTLP copy of the metrics are exported only when the
/// standard <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> setting points at a collector.
/// </remarks>
public static class TelemetryExtensions
{
    /// <summary>
    /// Default <c>service.name</c> resource attribute; <c>OTEL_SERVICE_NAME</c> overrides it.
    /// </summary>
    public const string DefaultServiceName = "planthor-backend";

    /// <summary>Path of the Prometheus scrape endpoint.</summary>
    public const string MetricsPath = "/metrics";

    /// <summary>Configuration key of the port that serves <see cref="MetricsPath"/>.</summary>
    public const string MetricsPortKey = "Telemetry:MetricsPort";

    private const string HealthPath = "/v1/healthz";

    /// <summary>
    /// Adds OpenTelemetry metrics (ASP.NET Core, HttpClient, .NET runtime) with a Prometheus
    /// exporter, and OTLP tracing/metrics export when a collector endpoint is configured.
    /// </summary>
    /// <param name="builder">The web application builder to configure.</param>
    /// <returns>The same <paramref name="builder"/> for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="builder"/> is <see langword="null"/>.
    /// </exception>
    public static WebApplicationBuilder AddPlanthorTelemetry(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var configuration = builder.Configuration;
        var serviceName = configuration["OTEL_SERVICE_NAME"] is { Length: > 0 } name
            ? name
            : DefaultServiceName;
        var otlpEnabled = !string.IsNullOrWhiteSpace(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);

        var telemetry = builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(
                serviceName,
                serviceVersion: typeof(TelemetryExtensions).Assembly.GetName().Version?.ToString()))
            .WithMetrics(metrics =>
            {
                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    .AddPrometheusExporter();

                if (otlpEnabled)
                {
                    metrics.AddOtlpExporter();
                }
            });

        if (otlpEnabled)
        {
            telemetry.WithTracing(tracing => tracing
                .AddAspNetCoreInstrumentation(options =>
                    options.Filter = context => !IsInfrastructurePath(context.Request.Path))
                .AddHttpClientInstrumentation()
                .AddOtlpExporter());
        }

        return builder;
    }

    /// <summary>
    /// Serves the Prometheus scrape endpoint. Call it before HTTP logging so scrapes are not
    /// logged; when <c>Telemetry:MetricsPort</c> is set, only requests on that local port
    /// are answered and <see cref="MetricsPath"/> returns 404 on every other port.
    /// </summary>
    /// <param name="app">The application to add the endpoint to.</param>
    /// <returns>The same <paramref name="app"/> for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="app"/> is <see langword="null"/>.
    /// </exception>
    public static WebApplication UsePlanthorMetricsEndpoint(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var metricsPort = app.Configuration.GetValue<int?>(MetricsPortKey) ?? 0;

        // The local port, not the Host header: a client could send "Host: x:<port>"
        // through the ingress, but cannot change which port the request arrived on.
        app.UseOpenTelemetryPrometheusScrapingEndpoint(context =>
            context.Request.Path == MetricsPath
            && (metricsPort <= 0 || context.Connection.LocalPort == metricsPort));

        return app;
    }

    private static bool IsInfrastructurePath(PathString path) =>
        path.StartsWithSegments(HealthPath, StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments(MetricsPath, StringComparison.OrdinalIgnoreCase);
}
